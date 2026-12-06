using RimWorld;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace StrongerEmpire;

/// <summary>
/// Put on a PawnKindDef: implants pawns of this kind are generated with drop biocoded to them when removed.
/// </summary>
public class BiocodedImplantsExtension : DefModExtension
{
    public float biocodeImplantChance;
}

/// <summary>
/// Tracks which of the pawn's implant hediffs are biocoded. Kept on the pawn instead of its kind because
/// joining the player (recruiting, enslaving) or being sold to a trader replaces the pawn's kindDef.
/// </summary>
public class CompBiocodeImplants : ThingComp
{
    // Hediff loadIDs
    private HashSet<int> biocodedHediffs = [];

    public bool IsBiocoded(Hediff hediff) => biocodedHediffs.Contains(hediff.loadID);

    public void SetBiocoded(Hediff hediff) => biocodedHediffs.Add(hediff.loadID);

    public override void PostExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            List<Hediff> hediffs = (parent as Pawn)?.health?.hediffSet?.hediffs;
            if (hediffs == null)
                return;


            biocodedHediffs.RemoveWhere(id => !hediffs.Any(x => x.loadID == id));

            // Don't write an empty node for every humanlike pawn
            if (biocodedHediffs.Count == 0)
                return;
        }

        Scribe_Collections.Look(ref biocodedHediffs, "biocodedHediffs", LookMode.Value);
        biocodedHediffs ??= [];
    }
}

public static class BiocodedImplants
{
    internal static void AddComps()
    {
        // Implants have no CompBiocodable in vanilla. Give it to every item a hediff drops on removal,
        // skipping stackables because CompBiocodable doesn't prevent coded and uncoded items from merging.
        foreach (ThingDef def in DefDatabase<HediffDef>.AllDefsListForReading.Select(x => x.spawnThingOnRemoved).Where(x => x != null).Distinct())
        {
            if (def.stackLimit > 1 || !typeof(ThingWithComps).IsAssignableFrom(def.thingClass) || def.HasComp<CompBiocodable>())
                continue;

            def.comps.Add(new CompProperties_Biocodable());
        }

        // Corpse defs share the race's RaceProperties, so check the thing class too
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading.Where(x => x.race?.Humanlike == true && typeof(Pawn).IsAssignableFrom(x.thingClass)))
        {
            if (!def.HasComp<CompBiocodeImplants>())
                def.comps.Add(new CompProperties(typeof(CompBiocodeImplants)));
        }
    }

    internal static void Notify_PawnGenerated(Pawn pawn)
    {
        if (!StrongerEmpireMod.settings.enableBiocodedImplants)
            return;

        float chance = pawn?.kindDef?.GetModExtension<BiocodedImplantsExtension>()?.biocodeImplantChance ?? 0f;
        if (chance <= 0f || pawn.GetComp<CompBiocodeImplants>() is not CompBiocodeImplants comp)
            return;

        foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
        {
            if (hediff.def.spawnThingOnRemoved?.HasComp<CompBiocodable>() == true && Rand.Chance(chance))
                comp.SetBiocoded(hediff);
        }
    }

    // A biocoded implant can only be used in surgery on its owner, so the hediff it becomes is biocoded again
    internal static void Notify_SurgeryDone(Pawn pawn, List<Thing> ingredients, HashSet<Hediff> hediffsBefore)
    {
        if (pawn.GetComp<CompBiocodeImplants>() is not CompBiocodeImplants comp)
            return;

        foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
        {
            if (!hediffsBefore.Contains(hediff) && ingredients.Any(x => x.def == hediff.def.spawnThingOnRemoved && CompBiocodable.IsBiocodedFor(x, pawn)))
                comp.SetBiocoded(hediff);
        }
    }

    // Called in place of RecipeDef.PotentiallyMissingIngredients in the surgery menu. Vanilla checks ingredients without
    // knowing the patient, so implants biocoded to someone else count as available and the surgery shows up but can't start.
    // Adding their def to the missing list makes the menu hide the surgery like for any other missing implant.
    public static IEnumerable<ThingDef> PotentiallyMissingIngredientsFor(RecipeDef recipe, Pawn billDoer, Map map, Pawn patient)
    {
        IEnumerable<ThingDef> missing = recipe.PotentiallyMissingIngredients(billDoer, map);
        if (patient == null || map == null)
            return missing;

        List<ThingDef> result = missing.ToList();
        List<Thing> things = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);

        foreach (IngredientCount ingredient in recipe.ingredients)
        {
            Thing blocked = null;
            bool usable = false;

            foreach (Thing thing in things)
            {
                if ((billDoer != null && thing.IsForbidden(billDoer)) || thing.Position.Fogged(map)
                    || !(ingredient.IsFixedIngredient || recipe.fixedIngredientFilter.Allows(thing)) || !ingredient.filter.Allows(thing))
                    continue;

                if (CompBiocodable.IsBiocoded(thing) && !CompBiocodable.IsBiocodedFor(thing, patient))
                {
                    blocked ??= thing;
                    continue;
                }

                usable = true;
                break;
            }

            if (!usable && blocked != null && !result.Contains(blocked.def))
                result.Add(blocked.def);
        }

        return result;
    }

    // Called in place of GenSpawn.Spawn(ThingDef, IntVec3, Map, WipeMode) where vanilla drops removed implants
    public static Thing SpawnImplant(ThingDef def, IntVec3 loc, Map map, WipeMode wipeMode, Hediff hediff)
    {
        Thing thing = GenSpawn.Spawn(def, loc, map, wipeMode);
        Pawn pawn = hediff.pawn;

        // Name is required by CompBiocodable.CodeFor
        if (pawn?.Name != null && pawn.GetComp<CompBiocodeImplants>()?.IsBiocoded(hediff) == true
            && thing.TryGetComp<CompBiocodable>() is CompBiocodable comp && !comp.Biocoded)
            comp.CodeFor(pawn);

        return thing;
    }
}
