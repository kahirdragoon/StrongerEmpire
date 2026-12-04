using HarmonyLib;
using RimWorld;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Verse;

namespace StrongerEmpire.HarmonyPatches;

// Vanilla drops removed implants in two places: SpawnThingsFromHediffs (remove part, replace part)
// and Recipe_RemoveImplant. Both call GenSpawn.Spawn(hediff.def.spawnThingOnRemoved, ...) directly,
// so swap that call for one that also gets the hediff and biocodes the drop.
[HarmonyPatch]
public static class Patch_BiocodedImplants_Drop
{
    private static readonly MethodInfo spawn = AccessTools.Method(typeof(GenSpawn), nameof(GenSpawn.Spawn), [typeof(ThingDef), typeof(IntVec3), typeof(Map), typeof(WipeMode)]);
    private static readonly MethodInfo spawnImplant = AccessTools.Method(typeof(BiocodedImplants), nameof(BiocodedImplants.SpawnImplant));
    private static readonly FieldInfo hediffDef = AccessTools.Field(typeof(Hediff), nameof(Hediff.def));
    private static readonly FieldInfo spawnThingOnRemoved = AccessTools.Field(typeof(HediffDef), nameof(HediffDef.spawnThingOnRemoved));

    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MedicalRecipesUtility), nameof(MedicalRecipesUtility.SpawnThingsFromHediffs));
        yield return AccessTools.Method(typeof(Recipe_RemoveImplant), nameof(Recipe_RemoveImplant.ApplyOnPawn));
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        List<CodeInstruction> codes = instructions.ToList();
        bool patched = false;

        for (int i = 0; i < codes.Count; i++)
        {
            if (!codes[i].Calls(spawn))
                continue;

            // The spawned def is loaded as: ldloc hediff, ldfld Hediff.def, ldfld HediffDef.spawnThingOnRemoved
            int j = codes.FindLastIndex(i, x => x.LoadsField(spawnThingOnRemoved));
            if (j < 2 || !codes[j - 1].LoadsField(hediffDef) || !codes[j - 2].IsLdloc())
                continue;

            codes.Insert(i, new CodeInstruction(codes[j - 2].opcode, codes[j - 2].operand).MoveLabelsFrom(codes[i]));
            i++;
            codes[i].opcode = OpCodes.Call;
            codes[i].operand = spawnImplant;
            patched = true;
        }

        if (!patched)
            Log.Error($"[{Initialize.ModName}] Could not find the implant spawn in {original.DeclaringType.Name}.{original.Name}, implants removed there won't be biocoded.");

        return codes;
    }
}

// Runs last so implants added by other GeneratePawn postfixes count as generated too
[HarmonyPatch(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), [typeof(PawnGenerationRequest)])]
public static class Patch_PawnGenerator_GeneratePawn_BiocodeImplants
{
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(Pawn __result)
    {
        BiocodedImplants.Notify_PawnGenerated(__result);
    }
}

// Every surgery bill runs its recipe worker from here, so this also covers modded install recipes
[HarmonyPatch(typeof(Bill_Medical), nameof(Bill_Medical.Notify_IterationCompleted))]
public static class Patch_Bill_Medical_Notify_IterationCompleted
{
    public static void Prefix(Bill_Medical __instance, List<Thing> ingredients, out (Pawn pawn, HashSet<Hediff> hediffs) __state)
    {
        __state = default;
        if (ingredients?.Any(CompBiocodable.IsBiocoded) != true)
            return;

        // The bill is deleted at the end of the original, so get the pawn now
        Pawn pawn = __instance.GiverPawn;
        __state = (pawn, [.. pawn.health.hediffSet.hediffs]);
    }

    public static void Postfix(List<Thing> ingredients, (Pawn pawn, HashSet<Hediff> hediffs) __state)
    {
        if (__state.pawn != null)
            BiocodedImplants.Notify_SurgeryDone(__state.pawn, ingredients, __state.hediffs);
    }
}

// The surgery menu is built in a delegate inside HealthCardUtility.DrawMedOperationsTab that hides surgeries missing an implant,
// but checks ingredients without the patient. Pass the patient along so implants biocoded to someone else count as missing.
[HarmonyPatch]
public static class Patch_HealthCardUtility_SurgeryMenu
{
    private static readonly MethodInfo missingIngredients = AccessTools.Method(typeof(RecipeDef), nameof(RecipeDef.PotentiallyMissingIngredients));
    private static readonly MethodInfo missingIngredientsFor = AccessTools.Method(typeof(BiocodedImplants), nameof(BiocodedImplants.PotentiallyMissingIngredientsFor));

    public static IEnumerable<MethodBase> TargetMethods()
    {
        return typeof(HealthCardUtility).GetNestedTypes(AccessTools.all)
            .SelectMany(AccessTools.GetDeclaredMethods)
            .Where(x => x.Name.Contains("DrawMedOperationsTab") && PatchProcessor.GetOriginalInstructions(x).Any(c => c.Calls(missingIngredients)))
            .Cast<MethodBase>();
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        List<CodeInstruction> codes = instructions.ToList();

        // The patient is a field of the closure the delegate lives in
        FieldInfo pawnField = codes.Select(x => x.operand).OfType<FieldInfo>().FirstOrDefault(x => x.FieldType == typeof(Pawn) && x.Name == "pawn");
        int index = codes.FindIndex(x => x.Calls(missingIngredients));

        if (pawnField == null || pawnField.IsStatic || pawnField.DeclaringType != original.DeclaringType || original.IsStatic || index < 0)
        {
            Log.Error($"[{Initialize.ModName}] Could not patch the surgery menu in {original.DeclaringType.Name}.{original.Name}, surgeries using implants biocoded to others will still show up.");
            return codes;
        }

        codes[index].opcode = OpCodes.Call;
        codes[index].operand = missingIngredientsFor;
        codes.InsertRange(index, [new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, pawnField)]);
        return codes;
    }
}

// Surgery picks its ingredients through Bill.IsFixedOrAllowedIngredient, so this keeps biocoded implants out of anyone but their owner
[HarmonyPatch(typeof(Bill), nameof(Bill.IsFixedOrAllowedIngredient), [typeof(Thing)])]
public static class Patch_Bill_IsFixedOrAllowedIngredient
{
    public static void Postfix(Bill __instance, Thing thing, ref bool __result)
    {
        if (__result && __instance is Bill_Medical bill && CompBiocodable.IsBiocoded(thing) && !CompBiocodable.IsBiocodedFor(thing, bill.GiverPawn))
            __result = false;
    }
}
