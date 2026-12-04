using HarmonyLib;
using RimWorld;
using Verse;

namespace StrongerEmpire
{
    // KidnapAIUtility.TryFindGoodKidnapVictim assumes kidnapper.Map is non-null.
    // When a pawn is mid-flight inside a PawnFlyer (from our jump pack AI), Map returns null,
    // causing a NullReferenceException in both LordToilTick and UpdateAllDuties/GotoToil paths.
    [HarmonyPatch(typeof(KidnapAIUtility), nameof(KidnapAIUtility.TryFindGoodKidnapVictim))]
    public static class Patch_KidnapAIUtility_NullMapGuard
    {
        public static bool Prefix(Pawn kidnapper, ref Pawn victim, ref bool __result)
        {
            if (kidnapper.Map != null) return true;
            victim = null;
            __result = false;
            return false;
        }
    }
}
