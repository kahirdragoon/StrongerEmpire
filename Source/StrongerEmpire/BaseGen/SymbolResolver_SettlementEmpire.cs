using RimWorld;
using RimWorld.BaseGen;
using RimWorld.Planet;

namespace StrongerEmpire;

public class SymbolResolver_SettlementEmpire : SymbolResolver
{
    public override bool CanResolve(ResolveParams rp)
    {
        return rp.faction.def == FactionDefOf.Empire
            && !BaseGen_GlobalSettingsEmpire.EmpireSettlementResolved
            && base.CanResolve(rp);
    }

    public override void Resolve(ResolveParams rp)
    {
        // Only real Empire settlements get more defenders. Outposts and quest sites keep their own points
        // (they set settlementPawnGroupPoints, pawnGroupMakerParams or sitePart).
        if (rp.settlementPawnGroupPoints == null
            && rp.pawnGroupMakerParams == null
            && rp.sitePart == null
            && BaseGen.globalSettings.map?.Parent is Settlement)
        {
            rp.settlementPawnGroupPoints = SymbolResolver_Settlement.DefaultPawnsPoints.RandomInRange
                * StrongerEmpireMod.settings.settlementDefenderPointsMultiplier;
        }

        BaseGen.symbolStack.Push("settlement", rp);
        BaseGen_GlobalSettingsEmpire.EmpireSettlementResolved = true;
        BaseGen.symbolStack.Push("empire_cannondefense", rp);
    }
}
