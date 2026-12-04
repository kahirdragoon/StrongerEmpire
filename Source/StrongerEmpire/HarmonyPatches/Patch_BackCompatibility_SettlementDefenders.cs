using HarmonyLib;
using System;
using System.Xml;
using Verse;

namespace StrongerEmpire;

/// <summary>
/// The cheaper "*_Settlement" defender pawnkinds were removed. Pawns in old saves that still reference them
/// are loaded with the regular pawnkind instead (e.g. Empire_Fighter_Trooper_Settlement -> Empire_Fighter_Trooper).
/// </summary>
[HarmonyPatch(typeof(BackCompatibility), nameof(BackCompatibility.BackCompatibleDefName))]
public static class Patch_BackCompatibility_SettlementDefenders
{
    private const string RemovedSuffix = "_Settlement";

    [HarmonyPostfix]
    public static void Postfix(Type defType, string defName, ref string __result)
    {
        if (defType != typeof(PawnKindDef)
            || __result == null
            || !__result.EndsWith(RemovedSuffix)
            || DefDatabase<PawnKindDef>.GetNamedSilentFail(__result) != null)
            return;

        var regularDefName = __result.Substring(0, __result.Length - RemovedSuffix.Length);
        if (DefDatabase<PawnKindDef>.GetNamedSilentFail(regularDefName) != null)
            __result = regularDefName;
    }
}
