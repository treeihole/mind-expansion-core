using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    /// <summary>R1 cultivation tuning. Values marked candidate are first-pass trial values, not final balance.</summary>
    public static class MindExpansionCultivationTuning
    {
        public const float WaveSoothePerDay = 14.0f;
        public const float WaveDroneLowPerDay = 12.0f;
        public const float WaveDroneMediumPerDay = 15.0f;
        public const float WaveDroneHighPerDay = 18.0f;
        public const float WaveDroneExtremePerDay = 22.0f;

        public const float EmanatorRadius = 14.9f;
        public const float EmanatorNormalPerDay = 3.5f;
        public const float EmanatorOverclockPerDay = 14.0f;
        public const float EmanatorOverclockSedimentThreshold = 50.0f;
        public const float EmanatorOverclockSedimentPerDay = 4.0f;
        public const float EmanatorPowerNormal = -200f;
        public const float EmanatorPowerOverclock = -600f;
        public const float FloatingDecayPerDay = 10.0f;

        public const int InterventionCooldownTicks = 30000;
        public const float SootheBaseReduction = 18.0f;
        public const float InduceBaseFloating = 12.0f;
        public const float InduceSedimentSoothe = 9.0f;
        public const float InduceSedimentDrone = 12.0f;
        public const float InduceSedimentEmanator = 6.0f;
        public const float InduceOverclockFactor = 1.45f;

        public const float Tier1 = 15.0f;
        public const float Tier2 = 40.0f;
        public const float Tier3 = 65.0f;
        public const float Tier4 = 85.0f;
        public const float DeepEffectThreshold = 65.0f;
        public static readonly float[] TierJoyFall = { 1.0f, 0.88f, 0.75f, 0.62f, 0.48f };
        public static readonly float[] TierSocialWeight = { 1.0f, 0.80f, 0.60f, 0.40f, 0.25f };
        public static readonly float[] TierWorkSpeed = { 1.0f, 1.00f, 1.00f, 1.25f, 1.35f };
        public static readonly float[] TierQualityChance = { 0.0f, 0.0f, 0.0f, 0.48f, 0.65f };

        public const float PoolMinSediment = 20.0f;
        public const float PoolMinFloating = 60.0f;
        public const float PoolMtbLowDays = 18.0f;
        public const float PoolMtbHighDays = 3.5f;
        public const float PoolDurationTicksLegacy = 150000f;
        public const string SocialDetachmentDefName = "ME_Echo_SocialDetachment";
        public const string MechanicalFocusDefName = "ME_Echo_MechanicalFocus";
        public const float MechanicalFocusQualityExtra = 0.15f;

        public const float SleepAcceleratorClearPerDay = 14.4f;
        public const float BiosculpterClear = 35.0f;
        public const float SurgeryClear = 30.0f;
        public const float ResidueSurgeryClear = 35.0f;
        public const int RecoveryTicks = 120000;
        public const int EchoTicks = 90000;
        public const float ClearingMinimumForSurgery = 5.0f;

        // R1 implicit attachment candidates. Tune only with a new candidate number.
        public const int AttachmentLimit = 8;
        public const float AttachmentMax = 100.0f;
        public const float InductionAttachmentGain = 6.0f;
        public const float SootheCareAttachmentGain = 2.5f;
        public const float GuidedContactAttachmentGain = 4.0f;
        public const float SootheFamiliarityMaxBonus = 0.30f;
        public const float ChitchatAttachmentMaxBonus = 0.80f;
        public const float AttachDecayPerDayWhenRecovered = 1.0f;
        public const float AttachmentRecoveredThreshold = 15.0f;
        public const int AttachmentCareCooldownTicks = 7500;
        public const float AttachmentMinimumRetained = 0.10f;
        public const int ReunionComfortTicks = 14400;
        // Neon-R2 (Author: Neon, Base: R1-CORE-C02) layered implicit attachment & anti-spam tuning
        public const float AttachmentMildThreshold = 4.0f;
        public const float AttachmentEstablishedThreshold = 20.0f;
        public const int AttachmentEstablishedMinEvidence = 3;
        public const float AttachmentDeepThreshold = 45.0f;
        public const int AttachmentDeepMinEvidence = 6;
        public const int AttachmentAbsenceNoticeTicks = 15000;
        public const int AttachmentReunionMinAbsenceTicks = 30000;
        public const int AttachmentReunionCooldownTicks = 120000;
        // R3 Ruling 2 & 3 trial candidates (approved by Mr.G & Astra):
        public const int AttachmentProlongedAbsenceGraceTicks = 15 * MindExpansionRules.TicksPerDay;
        public const float AttachmentProlongedAbsenceDecayPerDay = 0.25f;
        public const float DualSaturatedTransferenceFactor = 0.35f;
        public const int CultivationActionKeyLimit = 512;
        public const float LegacyTolerance = 0.05f;

        public static readonly string[] InfluencePoolDefNames =
        {
            "ME_Echo_MechanicalFocus",
            "ME_Echo_SocialDetachment",
            "ME_Echo_FrequencyAffinity",
            "ME_Echo_ShallowRest",
            "ME_Echo_BriefTrance",
            "ME_Echo_SelflessLabor"
        };

        public static int TierFor(float sediment)
        {
            if (sediment >= Tier4) return 4;
            if (sediment >= Tier3) return 3;
            if (sediment >= Tier2) return 2;
            if (sediment >= Tier1) return 1;
            return 0;
        }

        public static bool AllowsInfluenceEffect(string defName, float sediment)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            if (defName == SocialDetachmentDefName) return true;
            return sediment >= DeepEffectThreshold - 0.0001f;
        }

        public static float WaveDronePerDay(PsychicDroneLevel level)
        {
            switch (level)
            {
                case PsychicDroneLevel.BadLow: return WaveDroneLowPerDay;
                case PsychicDroneLevel.BadMedium: return WaveDroneMediumPerDay;
                case PsychicDroneLevel.BadHigh: return WaveDroneHighPerDay;
                case PsychicDroneLevel.BadExtreme: return WaveDroneExtremePerDay;
                default: return 0f;
            }
        }

        public static float TotalBrainwashing(float other, float floating, float sediment)
        {
            float sum = (MindExpansionRules.IsFinite(other) ? Mathf.Max(0f, other) : 0f)
                + (MindExpansionRules.IsFinite(floating) ? Mathf.Max(0f, floating) : 0f)
                + (MindExpansionRules.IsFinite(sediment) ? Mathf.Max(0f, sediment) : 0f);
            return MindExpansionRules.SanitizeAxis(sum);
        }

        public static float ComputeSocialEffectiveness(Pawn actor)
        {
            if (actor == null) return 1f;
            int socialLevel = 5;
            if (actor.skills != null)
            {
                SkillRecord rec = actor.skills.GetSkill(SkillDefOf.Social);
                if (rec != null) socialLevel = rec.Level;
            }
            float skillFactor = Mathf.Clamp(0.65f + 0.05f * socialLevel, 0.65f, 1.65f);
            float impact = 1f;
            try { impact = actor.GetStatValue(StatDefOf.SocialImpact, true); }
            catch { impact = 1f; }
            if (!MindExpansionRules.IsFinite(impact) || impact <= 0f) impact = 1f;
            float impactFactor = Mathf.Clamp(impact, 0.50f, 1.80f);
            return Mathf.Clamp(skillFactor * impactFactor, 0.50f, 2.20f);
        }
    }

    /// <summary>One private long-term attachment. It never grants jobs, permissions or a displayed owner label.</summary>
    internal sealed class MindExpansionAttachmentRecord : IExposable
    {
        [NonSerialized]
        public Pawn OtherPawn;
        public int OtherThingId;
        public float Strength;
        public int FirstEvidenceTick;
        public int LastEvidenceTick;
        public int LastCareTick = -100000;
        public int ReunionUntilTick = -1;
        public int LastAvailability;
        // Neon-R2 layered progression & anti-spam fields (backward-compatible Scribe defaults)
        public int EvidenceCount;
        public int AbsentSinceTick = -1;
        public int LastReunionTick = -100000;
        public int ConfirmedSeparationTicks;

        public void ExposeData()
        {
            Scribe_Values.Look(ref OtherThingId, "ME_R1_Other", 0);
            Scribe_Values.Look(ref Strength, "ME_R1_Strength", 0f);
            Scribe_Values.Look(ref FirstEvidenceTick, "ME_R1_FirstTick", 0);
            Scribe_Values.Look(ref LastEvidenceTick, "ME_R1_LastEvidenceTick", 0);
            Scribe_Values.Look(ref LastCareTick, "ME_R1_LastCareTick", -100000);
            Scribe_Values.Look(ref ReunionUntilTick, "ME_R1_ReunionUntil", -1);
            Scribe_Values.Look(ref LastAvailability, "ME_R1_LastAvailability", 0);
            Scribe_Values.Look(ref EvidenceCount, "ME_R1_EvidenceCount", 0);
            Scribe_Values.Look(ref AbsentSinceTick, "ME_R1_AbsentSinceTick", -1);
            Scribe_Values.Look(ref LastReunionTick, "ME_R1_LastReunionTick", -100000);
            Scribe_Values.Look(ref ConfirmedSeparationTicks, "ME_R1_ConfirmedSepTicks", 0);
        }
    }

    public static class MindExpansionLegacyCultivationRules
    {
        /// <summary>
        /// C02 current-wave settled marker. Only a true old-key hit for a valid transferred
        /// current epoch may restore the marker; never infer it from dose or prior epoch.
        /// </summary>
        public static int RestoredSettledEpoch(bool hasWaveState, int waveEpoch, bool currentEpochAlreadySettled)
        {
            if (!hasWaveState || waveEpoch < 1 || !currentEpochAlreadySettled) return 0;
            return waveEpoch;
        }

        /// <summary>
        /// The passive exposure audit marker is independent of dose accumulation. Once the
        /// exact current epoch is marked it cannot register again; a newer epoch can.
        /// </summary>
        public static bool PassiveExposureNeedsRegister(
            int currentEpoch,
            int lastSettledEpoch,
            bool inWave,
            float floating)
        {
            return inWave && currentEpoch >= 1 && lastSettledEpoch != currentEpoch && floating >= 10f;
        }

        /// <summary>
        /// C02 real-source gate for device tuning. The inputs are read from the actual
        /// emitter, target, actor and power components; no caller-supplied bypass exists.
        /// </summary>
        public static bool DeviceSourceIsValid(
            bool correctDeviceDef,
            bool hasCultivationComponent,
            bool emitterSpawned,
            bool emitterHasMap,
            int emitterMapId,
            bool ownerSpawned,
            bool ownerHasMap,
            int ownerMapId,
            bool actorSpawned,
            bool actorHasMap,
            int actorMapId,
            bool actorDead,
            bool powerOn,
            float distanceSquared,
            float radius)
        {
            return correctDeviceDef
                && hasCultivationComponent
                && emitterSpawned && emitterHasMap
                && ownerSpawned && ownerHasMap
                && actorSpawned && actorHasMap
                && !actorDead
                && emitterMapId == ownerMapId
                && emitterMapId == actorMapId
                && powerOn
                && MindExpansionRules.IsFinite(distanceSquared)
                && distanceSquared <= radius * radius;
        }

        public static MindExpansionLegacyMigrationResult Classify(
            float coreTotal,
            bool hasFloating,
            float floating,
            bool hasSediment,
            float sediment,
            bool hasLastSync,
            float lastSync)
        {
            MindExpansionLegacyMigrationResult r = new MindExpansionLegacyMigrationResult();
            if (!hasFloating || !hasSediment || !hasLastSync)
            {
                return Ambiguous(r, "ME_R1_Legacy_MissingField");
            }
            if (!FiniteNonNegative(coreTotal) || !FiniteNonNegative(floating)
                || !FiniteNonNegative(sediment) || !FiniteNonNegative(lastSync)
                || coreTotal > 100f || floating > 100f || sediment > 100f)
            {
                return Ambiguous(r, "ME_R1_Legacy_Invalid");
            }
            float parts = floating + sediment;
            r.ProposedFloating = floating;
            r.ProposedSediment = sediment;
            if (coreTotal >= 100f - 0.0001f)
            {
                return Ambiguous(r, "ME_R1_Legacy_Saturated");
            }
            if (Mathf.Abs(lastSync - parts) > MindExpansionCultivationTuning.LegacyTolerance)
            {
                return Ambiguous(r, "ME_R1_Legacy_SyncMismatch");
            }
            if (coreTotal + MindExpansionCultivationTuning.LegacyTolerance < parts)
            {
                return Ambiguous(r, "ME_R1_Legacy_TotalBelowParts");
            }
            r.ProposedOther = Mathf.Max(0f, coreTotal - parts);
            r.ProposedTotal = Mathf.Clamp(r.ProposedOther + floating + sediment, 0f, 100f);
            r.Imported = true;
            r.Code = MindExpansionCultivationCode.Applied;
            r.ReasonKey = "ME_R1_Legacy_Consistent";
            return r;
        }

        private static MindExpansionLegacyMigrationResult Ambiguous(
            MindExpansionLegacyMigrationResult r, string reason)
        {
            r.Ambiguous = true;
            r.Code = MindExpansionCultivationCode.LegacyAmbiguous;
            r.ReasonKey = reason;
            return r;
        }

        private static bool FiniteNonNegative(float value)
        {
            return MindExpansionRules.IsFinite(value) && value >= 0f;
        }
    }
}
