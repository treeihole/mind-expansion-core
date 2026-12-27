using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    /// <summary>
    /// Pure rules for the unified experience settlement. Keeping the maths side-effect free
    /// makes the QA harness and reviewers able to reproduce every number from the pre-event
    /// state without touching live pawns.
    /// </summary>
    public static class MindExpansionExperienceRules
    {
        public const int RecentHistoryLimit = 48;
        public const int RecentHistoryTtlTicks = 7 * MindExpansionRules.TicksPerDay;
        public const int SameSourceWindowTicks = 5 * MindExpansionRules.TicksPerDay;
        public const int DedupeLimit = 48;
        public const int DedupeTtlTicks = 2 * MindExpansionRules.TicksPerDay;
        public const int SocialImpressionLimit = 24;
        public const int WitnessImpressionTtlTicks = 2 * MindExpansionRules.TicksPerDay;
        public const int GuideImpressionTtlTicks = 5 * MindExpansionRules.TicksPerDay;
        public const float MaxIntensity = 3f;
        public const float MinIntensity = 0.25f;

        // Single settle caps. They are applied before the daily caps in Comp_MindExpansion.
        public const float EventCapShame = 8f;
        public const float EventCapCorruption = 6f;
        public const float EventCapBrainwashing = 5f;

        // Positive growth allowed per game day, shared by every source of the same axis.
        public const float DailyCapShame = 12f;
        public const float DailyCapCorruption = 10f;
        public const float DailyCapBrainwashing = 10f;

        /// <summary>
        /// Computes the raw deltas for one experience from the pre-event state only. Temperament
        /// growth multipliers are applied here exactly once; callers must not go through AddAxis.
        /// </summary>
        public static void ComputeRawDeltas(
            MindExpansionExperienceKind kind,
            float intensity,
            bool isPublic,
            bool guided,
            float guidanceStrength,
            bool hasPartner,
            float opinion,
            bool isLover,
            float shameBefore,
            float corruptionBefore,
            float brainwashingBefore,
            int priorSourceCount,
            MindExpansionTemperament temperament,
            out float shameDelta,
            out float corruptionDelta,
            out float brainwashingDelta)
        {
            shameBefore = MindExpansionRules.SanitizeAxis(shameBefore);
            corruptionBefore = MindExpansionRules.SanitizeAxis(corruptionBefore);
            brainwashingBefore = MindExpansionRules.SanitizeAxis(brainwashingBefore);
            if (!MindExpansionRules.IsFinite(intensity) || intensity <= 0f)
            {
                intensity = 1f;
            }

            intensity = Mathf.Clamp(intensity, MinIntensity, MaxIntensity);
            priorSourceCount = Mathf.Max(0, priorSourceCount);
            float acceptance = Mathf.Clamp01(corruptionBefore / 85f);
            float guidanceStability = Mathf.Clamp01(brainwashingBefore / 75f);
            float familiarity = Mathf.Clamp01(priorSourceCount / 6f);

            float warmth = 0f;
            float warmPos = 0f;
            float warmNeg = 0f;
            if (hasPartner)
            {
                warmth = Mathf.Clamp(opinion / 100f, -0.6f, 0.7f);
                if (isLover)
                {
                    warmth = Mathf.Clamp(warmth + 0.25f, -0.6f, 0.85f);
                }

                warmPos = Mathf.Max(warmth, 0f);
                warmNeg = Mathf.Max(-warmth, 0f);
            }

            float shameBase;
            float corruptionBase;
            float brainwashingBase = 0f;

            switch (kind)
            {
                case MindExpansionExperienceKind.SoloIntimate:
                    shameBase = 2.8f * (1f - 1.25f * acceptance);
                    shameBase *= 1f - 0.30f * familiarity;
                    if (isPublic)
                    {
                        shameBase *= 1.7f - 0.7f * acceptance;
                    }

                    if (guided)
                    {
                        shameBase *= 0.55f;
                    }

                    corruptionBase = 1.15f * (0.75f + 0.45f * acceptance);
                    if (isPublic)
                    {
                        corruptionBase *= 1.10f;
                    }

                    if (guided)
                    {
                        corruptionBase *= 0.8f;
                        brainwashingBase = 2.4f * guidanceStrength;
                    }

                    break;

                case MindExpansionExperienceKind.ConsensualPartner:
                    shameBase = 2.4f
                        * (1f - 1.15f * acceptance)
                        * (1f - 0.35f * warmPos + 0.35f * warmNeg);
                    if (isPublic)
                    {
                        shameBase *= 1.8f - 0.75f * acceptance;
                    }

                    if (guided)
                    {
                        shameBase *= 0.5f;
                    }

                    corruptionBase = 1.5f
                        * (0.75f + 0.45f * acceptance + 0.30f * warmPos);
                    if (isPublic)
                    {
                        corruptionBase *= 1.12f;
                    }

                    if (guided)
                    {
                        corruptionBase *= 0.8f;
                        brainwashingBase = 2.8f * guidanceStrength;
                    }

                    break;

                case MindExpansionExperienceKind.PublicExposure:
                    shameBase = 5.5f * (1f - 1.15f * acceptance);
                    corruptionBase = 2.2f * (0.65f + 0.55f * acceptance);
                    if (guided)
                    {
                        shameBase *= 0.5f;
                        corruptionBase *= 0.8f;
                        brainwashingBase = 2.6f * guidanceStrength;
                    }

                    break;

                case MindExpansionExperienceKind.GuidedCognitive:
                    shameBase = -2.0f * (0.6f + 0.4f * (1f - acceptance));
                    corruptionBase = 0.9f * (0.6f + 0.4f * (1f - acceptance));
                    brainwashingBase = 3.4f * Mathf.Max(guidanceStrength, 0.75f);
                    break;

                default:
                    shameBase = 2.0f * (1f - 0.9f * acceptance) * (1f - 0.25f * familiarity);
                    if (isPublic)
                    {
                        shameBase *= 1.5f;
                    }

                    corruptionBase = 1.1f * (0.7f + 0.5f * acceptance);
                    if (guided)
                    {
                        shameBase *= 0.6f;
                        corruptionBase *= 0.85f;
                        brainwashingBase = 2.6f * guidanceStrength;
                    }

                    break;
            }

            // Same-source diminishing: repeating one source is still meaningful, but its
            // marginal weight falls off and never reaches zero.
            float shameDiminish = Mathf.Clamp(1f / (1f + 0.20f * priorSourceCount), 0.35f, 1f);
            float corruptionDiminish = Mathf.Clamp(1f / (1f + 0.10f * priorSourceCount), 0.5f, 1f);
            float brainwashingDiminish = Mathf.Clamp(1f / (1f + 0.15f * priorSourceCount), 0.45f, 1f);
            shameBase *= shameDiminish;
            corruptionBase *= corruptionDiminish;
            if (brainwashingBase > 0f)
            {
                brainwashingBase *= brainwashingDiminish;
                brainwashingBase *= Mathf.Clamp(1f - 0.55f * guidanceStability, 0.40f, 1f);
            }

            shameBase *= intensity;
            corruptionBase *= intensity;
            brainwashingBase *= intensity;

            // Temperament growth multiplier: applied exactly once, only to positive growth.
            if (shameBase > 0f)
            {
                shameBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Shame);
            }

            if (corruptionBase > 0f)
            {
                corruptionBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Corruption);
            }

            if (brainwashingBase > 0f)
            {
                brainwashingBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Brainwashing);
            }

            shameDelta = Mathf.Clamp(shameBase, -4f, EventCapShame);
            corruptionDelta = Mathf.Clamp(corruptionBase, -2f, EventCapCorruption);
            brainwashingDelta = Mathf.Clamp(brainwashingBase, -2f, EventCapBrainwashing);
        }

        /// <summary>
        /// Validates a request and resolves optional public/private split intensity shares.
        /// When both shares are 0, returns useMixedShares=false and preserves exact legacy
        /// validation and clamping on req.Intensity. When either share is positive, validates
        /// that the request is a compatible non-guided structured experience with non-contradictory
        /// public/private evidence, then clamps the combined total once to [MinIntensity, MaxIntensity]
        /// and scales both shares proportionally.
        /// </summary>
        public static bool TryValidateAndScaleExperienceShares(
            MindExpansionExperienceRequest req,
            out bool useMixedShares,
            out float effectiveIntensity,
            out float appliedPublicShare,
            out float appliedPrivateShare)
        {
            useMixedShares = false;
            effectiveIntensity = 0f;
            appliedPublicShare = 0f;
            appliedPrivateShare = 0f;

            if (req == null
                || req.ExperienceKind < MindExpansionExperienceKind.SoloIntimate
                || req.ExperienceKind > MindExpansionExperienceKind.ExternalStructured)
            {
                return false;
            }

            if (!MindExpansionRules.IsFinite(req.PublicShareIntensity)
                || req.PublicShareIntensity < 0f
                || !MindExpansionRules.IsFinite(req.PrivateShareIntensity)
                || req.PrivateShareIntensity < 0f)
            {
                return false;
            }

            bool hasSplitShares = req.PublicShareIntensity > 0f || req.PrivateShareIntensity > 0f;
            if (!hasSplitShares)
            {
                if (!MindExpansionRules.IsFinite(req.Intensity) || req.Intensity <= 0f)
                {
                    return false;
                }

                effectiveIntensity = Mathf.Clamp(req.Intensity, MinIntensity, MaxIntensity);
                return true;
            }

            if (!MindExpansionRules.IsFinite(req.Intensity) || req.Intensity < 0f)
            {
                return false;
            }

            // Split shares are strictly for non-guided structured public/private settlement.
            if ((req.ExperienceKind != MindExpansionExperienceKind.ExternalStructured
                    && req.ExperienceKind != MindExpansionExperienceKind.PublicExposure)
                || req.HasCognitiveGuidanceEvidence)
            {
                return false;
            }

            // Reject contradictory public/private evidence rather than silently reinterpreting.
            if (req.PublicShareIntensity <= 0f)
            {
                if (req.IsPublicOrWitnessed
                    || req.ExperienceKind == MindExpansionExperienceKind.PublicExposure
                    || req.WitnessPawn != null)
                {
                    return false;
                }
            }
            else
            {
                if (!req.IsPublicOrWitnessed
                    && req.ExperienceKind != MindExpansionExperienceKind.PublicExposure)
                {
                    return false;
                }
            }

            float rawSum = req.PublicShareIntensity + req.PrivateShareIntensity;
            if (!MindExpansionRules.IsFinite(rawSum) || rawSum <= 0f)
            {
                return false;
            }

            effectiveIntensity = Mathf.Clamp(rawSum, MinIntensity, MaxIntensity);
            float scale = effectiveIntensity / rawSum;
            appliedPublicShare = req.PublicShareIntensity * scale;
            appliedPrivateShare = req.PrivateShareIntensity * scale;
            useMixedShares = true;
            return true;
        }

        /// <summary>
        /// Computes raw deltas for one structured experience containing public and/or private
        /// shares from the same pre-event state. Total intensity is clamped once to
        /// [MinIntensity, MaxIntensity] and distributed proportionally; diminishing, temperament
        /// growth multipliers, and single-event caps are each applied exactly once.
        /// </summary>
        public static void ComputeMixedRawDeltas(
            float publicShare,
            float privateShare,
            bool guided,
            float guidanceStrength,
            float shameBefore,
            float corruptionBefore,
            float brainwashingBefore,
            int priorSourceCount,
            MindExpansionTemperament temperament,
            out float shameDelta,
            out float corruptionDelta,
            out float brainwashingDelta)
        {
            shameDelta = 0f;
            corruptionDelta = 0f;
            brainwashingDelta = 0f;

            if (!MindExpansionRules.IsFinite(publicShare) || publicShare < 0f
                || !MindExpansionRules.IsFinite(privateShare) || privateShare < 0f)
            {
                return;
            }

            float rawSum = publicShare + privateShare;
            if (!MindExpansionRules.IsFinite(rawSum) || rawSum <= 0f)
            {
                return;
            }

            float effectiveTotal = Mathf.Clamp(rawSum, MinIntensity, MaxIntensity);
            float scale = effectiveTotal / rawSum;
            float appliedPublic = publicShare * scale;
            float appliedPrivate = privateShare * scale;

            shameBefore = MindExpansionRules.SanitizeAxis(shameBefore);
            corruptionBefore = MindExpansionRules.SanitizeAxis(corruptionBefore);
            brainwashingBefore = MindExpansionRules.SanitizeAxis(brainwashingBefore);
            priorSourceCount = Mathf.Max(0, priorSourceCount);

            float acceptance = Mathf.Clamp01(corruptionBefore / 85f);
            float guidanceStability = Mathf.Clamp01(brainwashingBefore / 75f);
            float familiarity = Mathf.Clamp01(priorSourceCount / 6f);

            float pubShameUnit = 0f;
            float pubCorrUnit = 0f;
            float pubBrainUnit = 0f;
            if (appliedPublic > 0f)
            {
                pubShameUnit = 5.5f * (1f - 1.15f * acceptance);
                pubCorrUnit = 2.2f * (0.65f + 0.55f * acceptance);
                if (guided)
                {
                    pubShameUnit *= 0.5f;
                    pubCorrUnit *= 0.8f;
                    pubBrainUnit = 2.6f * guidanceStrength;
                }
            }

            float privShameUnit = 0f;
            float privCorrUnit = 0f;
            float privBrainUnit = 0f;
            if (appliedPrivate > 0f)
            {
                privShameUnit = 2.0f * (1f - 0.9f * acceptance) * (1f - 0.25f * familiarity);
                privCorrUnit = 1.1f * (0.7f + 0.5f * acceptance);
                if (guided)
                {
                    privShameUnit *= 0.6f;
                    privCorrUnit *= 0.85f;
                    privBrainUnit = 2.6f * guidanceStrength;
                }
            }

            float shameBase = appliedPublic * pubShameUnit + appliedPrivate * privShameUnit;
            float corruptionBase = appliedPublic * pubCorrUnit + appliedPrivate * privCorrUnit;
            float brainwashingBase = appliedPublic * pubBrainUnit + appliedPrivate * privBrainUnit;

            float shameDiminish = Mathf.Clamp(1f / (1f + 0.20f * priorSourceCount), 0.35f, 1f);
            float corruptionDiminish = Mathf.Clamp(1f / (1f + 0.10f * priorSourceCount), 0.5f, 1f);
            float brainwashingDiminish = Mathf.Clamp(1f / (1f + 0.15f * priorSourceCount), 0.45f, 1f);
            shameBase *= shameDiminish;
            corruptionBase *= corruptionDiminish;
            if (brainwashingBase > 0f)
            {
                brainwashingBase *= brainwashingDiminish;
                brainwashingBase *= Mathf.Clamp(1f - 0.55f * guidanceStability, 0.40f, 1f);
            }

            if (shameBase > 0f)
            {
                shameBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Shame);
            }

            if (corruptionBase > 0f)
            {
                corruptionBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Corruption);
            }

            if (brainwashingBase > 0f)
            {
                brainwashingBase *= MindExpansionTemperamentRules.GrowthMultiplier(
                    temperament,
                    MindExpansionAxis.Brainwashing);
            }

            shameDelta = Mathf.Clamp(shameBase, -4f, EventCapShame);
            corruptionDelta = Mathf.Clamp(corruptionBase, -2f, EventCapCorruption);
            brainwashingDelta = Mathf.Clamp(brainwashingBase, -2f, EventCapBrainwashing);
        }

        /// <summary>
        /// Picks the time limited memory that matches the psychological background of this
        /// experience. It never returns a permanent ThoughtWorker thought.
        /// </summary>
        public static string SelectMemoryDefName(
            MindExpansionExperienceRequest req,
            bool isPublic,
            bool guided,
            float shameBefore,
            float corruptionBefore,
            float brainwashingBefore,
            float shameDelta,
            out int stage)
        {
            stage = 0;
            bool highGuidance = guided || brainwashingBefore >= 50f;
            bool publicEvent = isPublic
                || (req != null && req.ExperienceKind == MindExpansionExperienceKind.PublicExposure);

            if (publicEvent)
            {
                if (highGuidance)
                {
                    stage = 2;
                }
                else if (corruptionBefore >= 25f)
                {
                    stage = 1;
                }
                else
                {
                    stage = 0;
                }

                return MindExpansionDefNames.MemExposedAftermath;
            }

            if (highGuidance)
            {
                return MindExpansionDefNames.MemGuidedCalm;
            }

            if (corruptionBefore >= 25f)
            {
                return MindExpansionDefNames.MemSecretThrill;
            }

            if (shameBefore >= 25f || shameDelta > 0.75f)
            {
                return MindExpansionDefNames.MemFlustered;
            }

            return MindExpansionDefNames.MemAfterglow;
        }

        public static int ExpiryTickFor(MindExpansionSocialRole role, int nowTick)
        {
            int ttl = role == MindExpansionSocialRole.Guide
                ? GuideImpressionTtlTicks
                : WitnessImpressionTtlTicks;
            return nowTick + ttl;
        }
    }

    /// <summary>
    /// Continuous, bounded behaviour weights derived from the long term axes. All factors
    /// are read-only calculations; no method here starts, ends or redirects a job.
    /// </summary>
    public static class MindExpansionBehaviorRules
    {
        public const float MinSocialJoyFactor = 0.35f;
        public const float MaxSocialJoyFactor = 1.25f;
        public const float MinSolitaryJoyFactor = 0.85f;
        public const float MaxSolitaryJoyFactor = 1.85f;
        public const float MinMtbFactor = 0.45f;
        public const float MaxMtbFactor = 2.2f;

        public static float ShameLoad(Comp_MindExpansion comp)
        {
            if (comp == null || !comp.IsEligible)
            {
                return 0f;
            }

            return Mathf.Clamp01((comp.Shame - 25f) / 50f);
        }

        /// <summary>
        /// Weight multiplier for vanilla JoyGiver.GetChance. Only Social and Meditative /
        /// private-room givers are touched. Any giver whose original chance is zero is left
        /// untouched by the patch, never overwritten.
        /// </summary>
        public static float GetJoyFactor(Comp_MindExpansion comp, JoyKindDef joyKind, bool isPrivateRoomGiver)
        {
            if (comp == null || !comp.IsEligible)
            {
                return 1f;
            }

            bool social = joyKind == JoyKindDefOf.Social;
            bool solitary = joyKind == JoyKindDefOf.Meditative || isPrivateRoomGiver;
            if (!social && !solitary)
            {
                return 1f;
            }

            float shameLoad = ShameLoad(comp);
            float acceptance = Mathf.Clamp01(comp.Corruption / 55f);
            float guidance = Mathf.Clamp01((comp.Brainwashing - 25f) / 50f);
            float drive = Mathf.Clamp01((comp.Corruption - 25f) / 75f);
            float solitude = shameLoad * (1f - 0.85f * acceptance);

            if (social)
            {
                float factor = 1f
                    - 0.65f * solitude * (1f - 0.35f * guidance)
                    + 0.30f * drive * (1f - 0.30f * guidance)
                    - 0.12f * guidance;
                return Mathf.Clamp(factor, MinSocialJoyFactor, MaxSocialJoyFactor);
            }

            float solitaryFactor = 1f
                + 0.85f * solitude * (1f - 0.35f * guidance)
                - 0.20f * drive
                + 0.22f * guidance;
            return Mathf.Clamp(solitaryFactor, MinSolitaryJoyFactor, MaxSolitaryJoyFactor);
        }

        public static bool IsNormalIdleContext(Pawn pawn)
        {
            if (pawn == null
                || !MindExpansionEligibility.IsEligibleAdult(pawn)
                || pawn.Drafted
                || pawn.Downed
                || pawn.InMentalState
                || !pawn.Spawned
                || pawn.Map == null
                || pawn.health == null
                || pawn.health.capacities == null
                || !pawn.health.capacities.CanBeAwake)
            {
                return false;
            }

            if (pawn.needs != null && pawn.needs.rest != null && pawn.needs.rest.Resting)
            {
                return false;
            }

            if (HealthAIUtility.ShouldSeekMedicalRest(pawn))
            {
                return false;
            }

            if (pawn.jobs != null && pawn.jobs.curJob != null && pawn.jobs.curJob.playerForced)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Multiplier for rjw.ThinkNode_ChancePerHour_Fappin.MtbHours. Values above one
        /// postpone an autonomous trigger; values below one make it more likely. RJW's own
        /// eligibility, horniness, cooldown and location checks remain untouched.
        /// </summary>
        public static float GetRjwMtbFactor(Comp_MindExpansion comp)
        {
            if (comp == null || !comp.IsEligible)
            {
                return 1f;
            }

            float shameLoad = ShameLoad(comp);
            float acceptance = Mathf.Clamp01(comp.Corruption / 55f);
            float guidance = Mathf.Clamp01(comp.Brainwashing / 100f);
            float suppression = shameLoad * (1f - 0.80f * acceptance) * (1f - 0.60f * guidance);
            float drive = Mathf.Clamp01((comp.Corruption - 25f) / 60f) * (1f - 0.30f * guidance);
            float factor = 1f + 1.20f * suppression - 0.55f * drive;
            return Mathf.Clamp(factor, MinMtbFactor, MaxMtbFactor);
        }

        public static bool IsAwakeHumanlikeObserver(Pawn other)
        {
            if (other == null
                || other.Dead
                || other.Downed
                || other.RaceProps == null
                || !other.RaceProps.Humanlike)
            {
                return false;
            }

            if (other.needs != null && other.needs.rest != null && other.needs.rest.Resting)
            {
                return false;
            }

            if (other.health == null
                || other.health.capacities == null
                || !other.health.capacities.CanBeAwake)
            {
                return false;
            }

            return other.MentalStateDef == null;
        }

        public static bool MightBeSeen(
            List<Pawn> otherPawns,
            IntVec3 cell,
            Pawn pawn,
            Pawn partner)
        {
            if (otherPawns == null || pawn == null || pawn.Map == null || !cell.InBounds(pawn.Map))
            {
                return false;
            }

            for (int i = 0; i < otherPawns.Count; i++)
            {
                Pawn other = otherPawns[i];
                if (other == null
                    || other == pawn
                    || other == partner
                    || !IsAwakeHumanlikeObserver(other))
                {
                    continue;
                }

                if (other.Position.DistanceTo(cell) < 50f
                    && GenSight.LineOfSight(other.Position, cell, pawn.Map))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Extra score for rjw.CasualSex_Helper.ScoreSexSpot. This is only an additive
        /// adjustment: original danger, water, corpse and other vanilla penalties stay intact.
        /// </summary>
        public static int GetSexSpotAdjustment(
            Comp_MindExpansion comp,
            List<Pawn> otherPawns,
            int doorCount,
            IntVec3 cell,
            Pawn pawn,
            Pawn partner,
            bool isExhibitionist)
        {
            if (comp == null
                || !comp.IsEligible
                || pawn == null
                || pawn.Map == null
                || !cell.InBounds(pawn.Map))
            {
                return 0;
            }

            float shameLoad = ShameLoad(comp);
            float acceptance = Mathf.Clamp01(comp.Corruption / 55f);
            float shy = shameLoad * (1f - 0.85f * acceptance);
            float drive = Mathf.Clamp01((comp.Corruption - 25f) / 60f);
            float guidance = Mathf.Clamp01((comp.Brainwashing - 25f) / 50f);
            if (shy <= 0.001f && drive <= 0.001f && guidance <= 0.001f)
            {
                return 0;
            }

            Room room = cell.GetRoom(pawn.Map);
            bool outdoors = room == null || room.PsychologicallyOutdoors;
            bool bedroom = room != null && room.Role == RoomRoleDefOf.Bedroom;
            bool ownedByPawn = room != null
                && room.Owners != null
                && room.Owners.Contains(pawn);
            bool privateOwned = bedroom && ownedByPawn;
            bool publicRoom = room == null || (!bedroom && !ownedByPawn);
            bool seen = MightBeSeen(otherPawns, cell, pawn, partner);

            int adjustment = 0;
            if (shy > 0f)
            {
                if (seen)
                {
                    adjustment -= Mathf.RoundToInt(28f * shy);
                }

                if (publicRoom)
                {
                    adjustment -= Mathf.RoundToInt(10f * shy);
                }

                if (doorCount > 1)
                {
                    adjustment -= Mathf.RoundToInt(5f * (doorCount - 1) * shy);
                }

                if (privateOwned)
                {
                    adjustment += Mathf.RoundToInt(22f * shy);
                }
                else if (bedroom && !outdoors && doorCount <= 1)
                {
                    adjustment += Mathf.RoundToInt(8f * shy);
                }
            }

            if (drive > 0f)
            {
                if (seen)
                {
                    adjustment += Mathf.RoundToInt(34f * drive);
                }

                if (publicRoom)
                {
                    adjustment += Mathf.RoundToInt(10f * drive);
                }

                if (doorCount > 1)
                {
                    adjustment += Mathf.RoundToInt(3f * (doorCount - 1) * drive);
                }
            }

            if (guidance > 0f)
            {
                if (seen)
                {
                    adjustment -= Mathf.RoundToInt(10f * guidance);
                }

                if (publicRoom)
                {
                    adjustment -= Mathf.RoundToInt(4f * guidance);
                }

                if (privateOwned)
                {
                    adjustment += Mathf.RoundToInt(10f * guidance);
                }
            }

            return adjustment;
        }

        /// <summary>
        /// Multiplier for InteractionWorker_Chitchat.RandomSelectionWeight. Multiplied on top
        /// of any other mod's factor, so ASFR's own chitchat weights still compose.
        /// </summary>
        public static float GetChitchatFactor(Comp_MindExpansion comp, Pawn recipient, int nowTick)
        {
            if (comp == null || !comp.IsEligible || recipient == null || recipient == comp.OwnerPawn)
            {
                return 1f;
            }

            float factor = 1f;
            bool witness = comp.HasActiveSocialImpression(
                recipient,
                MindExpansionSocialRole.Witness,
                nowTick);
            bool guide = comp.HasActiveSocialImpression(
                recipient,
                MindExpansionSocialRole.Guide,
                nowTick);

            if (witness)
            {
                float shameLoad = Mathf.Clamp01((comp.Shame - 25f) / 50f);
                float avoidance = shameLoad * (1f - 0.75f * Mathf.Clamp01(comp.Corruption / 85f));
                factor *= Mathf.Lerp(1f, 0.35f, avoidance);
            }

            float shortGuide = 1f;
            if (guide)
            {
                float pull = Mathf.Clamp01((comp.Brainwashing - 15f) / 45f);
                shortGuide = Mathf.Lerp(1f, 1.7f, pull);
            }
            // Same-person short impression and long attachment share one bounded preference:
            // take the stronger one, never multiply both. Other recipients keep their own factor.
            float longAttachment = comp.GetAttachmentChitchatFactor(recipient);
            factor *= longAttachment > 1f ? Mathf.Max(shortGuide, longAttachment) : shortGuide;
            factor = Mathf.Clamp(factor, 0.25f, 2.2f);

            // Migrated Erosion factors stay outside the legacy Core clamp so independent
            // sources (for example ASFR social memory 0.5 and sediment 0.6) compose as product.
            factor *= comp.GetCultivationSocialJoyFactor();
            return factor;
        }
    }
}
