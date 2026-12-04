using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace StrongerEmpire
{
    public class CompProperties_JumpPackAI : CompProperties
    {
        public float meleeEngageRadius = 3f;   // skip engage jump if already this close to target
        public float rangedEscapeRadius = 3f;  // any enemy within this radius triggers a ranged escape jump
        public float minJumpGain = 3f;         // engage jump must land this many cells further than running would get in the same time

        public CompProperties_JumpPackAI() => compClass = typeof(CompJumpPackAI);
    }

    public class CompJumpPackAI : ThingComp
    {
        private static readonly List<Thing> tmpHostiles = [];
        private CompProperties_JumpPackAI Props => (CompProperties_JumpPackAI)props;

        public override void CompTick()
        {
            if (!parent.IsHashIntervalTick(120)) return;
            if (!StrongerEmpireMod.settings.enableJumpPackAI) return;

            Pawn wearer = ((Apparel)parent).Wearer;
            if (wearer == null || wearer.Dead || wearer.Downed || wearer.IsColonist || !wearer.Spawned) return;
            if (wearer.CurJobDef == JobDefOf.CastJump) return;
            if (wearer.carryTracker?.CarriedThing is Pawn) return;
            if (wearer.GetLord()?.CurLordToil is LordToil_DoOpportunisticTaskOrCover) return;

            CompApparelVerbOwner verbOwner = parent.TryGetComp<CompApparelVerbOwner>();
            if (verbOwner == null || !verbOwner.CanBeUsed(out _)) return;

            Verb jumpVerb = verbOwner.VerbTracker.PrimaryVerb;
            if (jumpVerb == null) return;

            Job job;
            if (IsFleeing(wearer))
                job = TryGetJumpAwayJob(wearer, jumpVerb);
            else if (wearer.equipment?.Primary?.def?.IsRangedWeapon == true)
                job = TryGetEscapeJob(wearer, jumpVerb);
            else
                job = TryGetEngageJob(wearer, jumpVerb);

            if (job == null) return;
            wearer.jobs.StartJob(job, JobCondition.InterruptForced, null, false);
        }

        private static bool IsFleeing(Pawn pawn)
        {
            JobDef curJobDef = pawn.CurJob?.def;
            return curJobDef == JobDefOf.Flee
                || curJobDef == JobDefOf.FleeAndCower
                || curJobDef == JobDefOf.FleeAndCowerShort
                || pawn.MentalState?.def == MentalStateDefOf.PanicFlee
                || pawn.MentalState?.def == MentalStateDefOf.PanicFleeFire;
        }

        private Job TryGetEscapeJob(Pawn pawn, Verb jumpVerb)
        {
            bool anyNearby = false;
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(
                pawn.Position, pawn.Map, Props.rangedEscapeRadius, false))
            {
                if (t is Pawn p && !p.Dead && !p.Downed && p.HostileTo(pawn))
                {
                    anyNearby = true;
                    break;
                }
            }
            if (!anyNearby) return null;

            return TryGetJumpAwayJob(pawn, jumpVerb);
        }

        private Job TryGetEngageJob(Pawn pawn, Verb jumpVerb)
        {
            float range = jumpVerb.EffectiveRange;

            Thing target = GetChaseTarget(pawn);
            if (target == null) return null;
            if (pawn.Position.DistanceTo(target.Position) <= Props.meleeEngageRadius) return null;

            // A jump costs warmup + flight time. Aim where a moving target will be when we land,
            // not where it is now, otherwise a fleeing target is already gone by then.
            IntVec3 aim = target.Position;
            for (int i = 0; i < 2; i++)
            {
                float seconds = JumpDurationSeconds(jumpVerb, pawn.Position.DistanceTo(aim));
                aim = PredictPosition(target, seconds);
            }

            IntVec3 dest = FindLandingCell(pawn, aim, range);
            if (!dest.IsValid) return null;

            // Only jump if it beats running there: otherwise the warmup stop makes the pawn slower.
            float jumpDist = pawn.Position.DistanceTo(dest);
            float runDist = pawn.GetStatValue(StatDefOf.MoveSpeed) * JumpDurationSeconds(jumpVerb, jumpDist);
            if (jumpDist - runDist < Props.minJumpGain) return null;

            Job job = JobMaker.MakeJob(JobDefOf.CastJump, dest);
            job.verbToUse = jumpVerb;
            return job;
        }

        // Only jump while the pawn is running toward the enemy pawn or turret it is melee attacking.
        // Any other job (moving to a position, breaching, attacking a door, carrying...) is left alone.
        private static Thing GetChaseTarget(Pawn pawn)
        {
            Job curJob = pawn.CurJob;
            if (curJob == null || curJob.def != JobDefOf.AttackMelee) return null;
            if (pawn.pather == null || !pawn.pather.Moving) return null;

            Thing target = curJob.targetA.Thing;
            if (target == null || !target.Spawned || target.Map != pawn.Map) return null;
            if (target is Pawn p)
            {
                if (p.Dead || p.Downed) return null;
            }
            else if (target is not Building_Turret)
            {
                return null;
            }
            if (!target.HostileTo(pawn)) return null;
            return target;
        }

        private static float JumpDurationSeconds(Verb jumpVerb, float distance)
        {
            PawnFlyerProperties flyer = ThingDefOf.PawnFlyer.pawnFlyer;
            float flight = flyer == null ? 0.5f : Mathf.Max(distance / flyer.flightSpeed, flyer.flightDurationMin);
            return jumpVerb.verbProps.warmupTime + flight;
        }

        private static IntVec3 PredictPosition(Thing target, float seconds)
        {
            if (target is not Pawn p || p.pather == null || !p.pather.Moving) return target.Position;
            PawnPath path = p.pather.curPath;
            if (path == null || !path.Found || path.NodesLeftCount <= 0) return target.Position;

            int ahead = Mathf.RoundToInt(p.GetStatValue(StatDefOf.MoveSpeed) * seconds);
            ahead = Mathf.Clamp(ahead, 0, path.NodesLeftCount - 1);
            return path.Peek(ahead);
        }

        private static IntVec3 FindLandingCell(Pawn pawn, IntVec3 aim, float range)
        {
            Map map = pawn.Map;

            // Out of jump range: aim at the farthest point along the line toward the target.
            if (pawn.Position.DistanceTo(aim) > range - 1f)
            {
                Vector3 from = pawn.Position.ToVector3Shifted();
                Vector3 dir = (aim.ToVector3Shifted() - from).normalized;
                aim = (from + dir * (range - 1.5f)).ToIntVec3();
            }

            int num = GenRadial.NumCellsInRadius(2.9f);
            for (int i = 0; i < num; i++)
            {
                IntVec3 c = aim + GenRadial.RadialPattern[i];
                if (!c.InBounds(map)) continue;
                if (c.GetFirstPawn(map) != null) continue;
                if (c.GetEdifice(map) != null) continue; // e.g. the turret itself (mini-turrets are pass-through)
                if (!JumpUtility.ValidJumpTarget(pawn, map, c)) continue;
                if (!JumpUtility.CanHitTargetFrom(pawn, pawn.Position, c, range)) continue;
                if (!pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                return c;
            }
            return IntVec3.Invalid;
        }

        private static Job TryGetJumpAwayJob(Pawn pawn, Verb jumpVerb)
        {
            float range = jumpVerb.EffectiveRange;

            tmpHostiles.Clear();
            tmpHostiles.AddRange(
                pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn)
                    .Where(a => !a.ThreatDisabled(pawn))
                    .Select(a => a.Thing));

            IntVec3 dest = CellFinderLoose.GetFallbackDest(
                pawn, tmpHostiles, range, 5f, 5f,
                validator: c =>
                    JumpUtility.ValidJumpTarget(pawn, pawn.Map, c) &&
                    JumpUtility.CanHitTargetFrom(pawn, pawn.Position, c, range));

            tmpHostiles.Clear();
            if (!dest.IsValid) return null;

            Job job = JobMaker.MakeJob(JobDefOf.CastJump, dest);
            job.verbToUse = jumpVerb;
            return job;
        }
    }
}
