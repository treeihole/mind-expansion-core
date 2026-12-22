using RimWorld;
using Verse;
using Verse.AI;

namespace MindExpansion
{
    public static class MindExpansionLucidRules
    {
        public static bool IsAllowedWhileLucid(Pawn pawn, Job job)
        {
            if (pawn == null || job == null || job.def == null)
            {
                return true;
            }

            if (IsSafeStationaryJob(job.def))
            {
                return true;
            }

            if (IsMovementJob(job.def))
            {
                return false;
            }

            return IsTargetNear(pawn, job.targetA)
                && IsTargetNear(pawn, job.targetB)
                && IsTargetNear(pawn, job.targetC);
        }

        private static bool IsSafeStationaryJob(JobDef def)
        {
            return def == JobDefOf.Wait
                || def == JobDefOf.Wait_MaintainPosture
                || def == JobDefOf.Wait_Asleep
                || def == JobDefOf.Wait_Downed
                || def == JobDefOf.Wait_AsleepDormancy
                || def == JobDefOf.Wait_SafeTemperature
                || def == JobDefOf.Wait_WithSleeping
                || def == JobDefOf.Wait_Combat
                || def == JobDefOf.LayDown
                || def == JobDefOf.LayDownAwake
                || def == JobDefOf.LayDownResting
                || def == JobDefOf.Deathrest;
        }

        private static bool IsMovementJob(JobDef def)
        {
            if (def == JobDefOf.Goto
                || def == JobDefOf.GotoWander
                || def == JobDefOf.Wait_Wander
                || def == JobDefOf.GotoSafeTemperature
                || def == JobDefOf.GotoOxygenatedArea
                || def == JobDefOf.GotoPatrolDest
                || def == JobDefOf.GotoShip
                || def == JobDefOf.GotoMindControlled
                || def == JobDefOf.GotoAndBeSociallyActive
                || def == JobDefOf.Flee
                || def == JobDefOf.FleeAndCower
                || def == JobDefOf.FleeAndCowerShort
                || def == JobDefOf.RevenantWander)
            {
                return true;
            }

            string defName = def.defName ?? string.Empty;
            return defName.IndexOf("Goto", System.StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("Wander", System.StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("Flee", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTargetNear(Pawn pawn, LocalTargetInfo target)
        {
            if (!target.IsValid)
            {
                return true;
            }

            IntVec3 destination = target.Cell;
            Thing thing = target.Thing;
            if (thing != null && thing.Spawned && pawn.Map != null)
            {
                IntVec3 interaction = thing.InteractionCell;
                if (interaction.x >= 0
                    && interaction.z >= 0
                    && interaction.x < pawn.Map.Size.x
                    && interaction.z < pawn.Map.Size.z)
                {
                    destination = interaction;
                }
            }

            int dx = destination.x - pawn.Position.x;
            int dz = destination.z - pawn.Position.z;
            return dx * dx + dz * dz <= 2;
        }
    }
}
