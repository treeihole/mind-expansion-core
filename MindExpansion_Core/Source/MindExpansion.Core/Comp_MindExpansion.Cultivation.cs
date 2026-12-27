using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    public partial class Comp_MindExpansion
    {
        private const float CultivationEpsilon = 0.0001f;

        private float cultivationFloating;
        private float cultivationSediment;
        private int cultivationStateVersion;
        private bool cultivationLegacyDormant;
        private int cultivationWaveEpoch = 1;
        private bool cultivationWasInWave;
        private int cultivationLastExposureSettledEpoch;
        private int cultivationPassiveExposureSettlements;
        private int cultivationLastSootheTick = -100000;
        private int cultivationLastInduceTick = -100000;
        private int cultivationLastSaturatedGuidedTick = -100000;
        private List<string> cultivationActionKeys = new List<string>();
        private List<MindExpansionAttachmentRecord> cultivationAttachments =
            new List<MindExpansionAttachmentRecord>();
        private bool legacyErosionImported;
        private string legacyErosionHandoffId = string.Empty;
        private bool legacyRuntimeImported;
        private int legacyLastInterventionDirection;
        private int legacyLastActorThingId = -1;
        private int legacyLastInterventionTick = -1;

        private struct CultivationPsychicContext
        {
            public bool IsSootheWave;
            public PsychicDroneLevel WorstDrone;
            public bool InEmanator;
            public bool EmanatorOverclocked;

            public bool InWave
            {
                get { return IsSootheWave || WorstDrone != PsychicDroneLevel.None; }
            }

            public bool HasAny
            {
                get { return InWave || InEmanator; }
            }
        }

        public float FloatingCultivation
        {
            get { return IsEligible ? ClampUnit(cultivationFloating) : 0f; }
        }

        public float CultivationSediment
        {
            get { return IsEligible ? ClampUnit(cultivationSediment) : 0f; }
        }

        public int CultivationTier
        {
            get { return MindExpansionCultivationTuning.TierFor(CultivationSediment); }
        }

        public bool IsDeepCultivation
        {
            get { return CultivationSediment >= MindExpansionCultivationTuning.DeepEffectThreshold - CultivationEpsilon; }
        }

        public int SootheCooldownTicksRemaining
        {
            get { return Mathf.Max(0, cultivationLastSootheTick + MindExpansionCultivationTuning.InterventionCooldownTicks - NowTick()); }
        }

        public int InduceCooldownTicksRemaining
        {
            get { return Mathf.Max(0, cultivationLastInduceTick + MindExpansionCultivationTuning.InterventionCooldownTicks - NowTick()); }
        }

        public bool IsCultivationPassivelyFrozen
        {
            get
            {
                Pawn pawn = OwnerPawn;
                return pawn == null || pawn.Dead || !IsEligible
                    || !pawn.Spawned || pawn.Map == null
                    || pawn.ParentHolder is Building_CryptosleepCasket
                    || IsExplicitlySealedByPetrification(pawn);
            }
        }

        public bool IsCultivationLegacyDormant
        {
            get { return cultivationLegacyDormant; }
        }

        public bool IsCultivationEnabled
        {
            get
            {
                return IsEligible
                    && cultivationStateVersion >= 1
                    && !cultivationLegacyDormant
                    && !MindExpansionCultivationProtocol.LegacyConsumerDetected;
            }
        }

        private static float ClampUnit(float value)
        {
            if (!MindExpansionRules.IsFinite(value)) return 0f;
            return Mathf.Clamp(value, 0f, 100f);
        }

        private static float Clamp100(float value)
        {
            return Mathf.Clamp(value, 0f, 100f);
        }

        public void ExposeCultivationData()
        {
            Scribe_Values.Look(ref cultivationFloating, "ME_R1_Floating", 0f);
            Scribe_Values.Look(ref cultivationSediment, "ME_R1_Sediment", 0f);
            Scribe_Values.Look(ref cultivationStateVersion, "ME_R1_StateVersion", 0);
            Scribe_Values.Look(ref cultivationLegacyDormant, "ME_R1_LegacyDormant", false);
            Scribe_Values.Look(ref cultivationWaveEpoch, "ME_R1_WaveEpoch", 1);
            Scribe_Values.Look(ref cultivationWasInWave, "ME_R1_WasInWave", false);
            Scribe_Values.Look(ref cultivationLastExposureSettledEpoch, "ME_R1_LastExposureEpoch", 0);
            Scribe_Values.Look(ref cultivationPassiveExposureSettlements, "ME_R1_ExposureSettlements", 0);
            Scribe_Values.Look(ref cultivationLastSootheTick, "ME_R1_LastSootheTick", -100000);
            Scribe_Values.Look(ref cultivationLastInduceTick, "ME_R1_LastInduceTick", -100000);
            Scribe_Values.Look(ref cultivationLastSaturatedGuidedTick, "ME_R1_LastSatGuidedTick", -100000);
            Scribe_Collections.Look(ref cultivationActionKeys, "ME_R1_ActionKeys", LookMode.Value);
            Scribe_Collections.Look(ref cultivationAttachments, "ME_R1_Attachments", LookMode.Deep);
            Scribe_Values.Look(ref legacyErosionImported, "ME_R1_LegacyImported", false);
            Scribe_Values.Look(ref legacyErosionHandoffId, "ME_R1_LegacyHandoffId", string.Empty);
            Scribe_Values.Look(ref legacyRuntimeImported, "ME_R1_LegacyRuntimeImported", false);
            Scribe_Values.Look(ref legacyLastInterventionDirection, "ME_R1_LegacyIntDirection", 0);
            Scribe_Values.Look(ref legacyLastActorThingId, "ME_R1_LegacyIntActor", -1);
            Scribe_Values.Look(ref legacyLastInterventionTick, "ME_R1_LegacyIntTick", -1);
        }

        private void NormalizeCultivationAfterLoad()
        {
            cultivationFloating = ClampUnit(cultivationFloating);
            cultivationSediment = ClampUnit(cultivationSediment);
            if (cultivationStateVersion < 1)
            {
                // D3: a pre-R1 Core-only save remains the original experience until it
                // either starts fresh or receives a verified Erosion handoff.
                cultivationStateVersion = 0;
                cultivationLegacyDormant = true;
            }
            else
            {
                cultivationStateVersion = 1;
                cultivationLegacyDormant = false;
            }
            if (cultivationWaveEpoch < 1) cultivationWaveEpoch = 1;
            if (cultivationLastExposureSettledEpoch < 0) cultivationLastExposureSettledEpoch = 0;
            if (cultivationPassiveExposureSettlements < 0) cultivationPassiveExposureSettlements = 0;
            if (cultivationActionKeys == null) cultivationActionKeys = new List<string>();
            cultivationActionKeys.RemoveAll(string.IsNullOrEmpty);
            if (cultivationActionKeys.Count > MindExpansionCultivationTuning.CultivationActionKeyLimit)
            {
                cultivationActionKeys.RemoveRange(
                    0,
                    cultivationActionKeys.Count - MindExpansionCultivationTuning.CultivationActionKeyLimit);
            }
            if (cultivationAttachments == null)
            {
                cultivationAttachments = new List<MindExpansionAttachmentRecord>();
            }
            for (int i = cultivationAttachments.Count - 1; i >= 0; i--)
            {
                MindExpansionAttachmentRecord record = cultivationAttachments[i];
                if (record == null
                    || record.OtherThingId <= 0
                    || record.OtherThingId == (parent != null ? parent.thingIDNumber : 0)
                    || !MindExpansionRules.IsFinite(record.Strength)
                    || record.Strength <= 0f)
                {
                    cultivationAttachments.RemoveAt(i);
                    continue;
                }
                record.Strength = Clamp100(record.Strength);
                if (record.ConfirmedSeparationTicks < 0) record.ConfirmedSeparationTicks = 0;
                if (record.EvidenceCount <= 0 && record.Strength > 0f)
                {
                    // R3 Ruling 1 audit: never infer multi-event history from a single high-social induction.
                    if (record.LastEvidenceTick <= record.FirstEvidenceTick)
                    {
                        record.EvidenceCount = 1;
                    }
                    else
                    {
                        int spanTicks = record.LastEvidenceTick - record.FirstEvidenceTick;
                        int spanCap = 1 + Mathf.FloorToInt(spanTicks / (float)MindExpansionCultivationTuning.AttachmentCareCooldownTicks);
                        int strengthEst = Mathf.Max(1, Mathf.FloorToInt(record.Strength / 8f));
                        record.EvidenceCount = Mathf.Clamp(Mathf.Min(strengthEst, spanCap), 1, 12);
                    }
                }
                record.OtherPawn = null;
            }
            if (cultivationAttachments.Count > MindExpansionCultivationTuning.AttachmentLimit)
            {
                cultivationAttachments.Sort(delegate(MindExpansionAttachmentRecord a, MindExpansionAttachmentRecord b)
                {
                    return a.Strength.CompareTo(b.Strength);
                });
                cultivationAttachments.RemoveRange(
                    0,
                    cultivationAttachments.Count - MindExpansionCultivationTuning.AttachmentLimit);
            }
            if (legacyErosionHandoffId == null) legacyErosionHandoffId = string.Empty;
        }

        private void ResetCultivationState()
        {
            cultivationFloating = 0f;
            cultivationSediment = 0f;
            cultivationWaveEpoch = 1;
            cultivationWasInWave = false;
            cultivationLastExposureSettledEpoch = 0;
            cultivationPassiveExposureSettlements = 0;
            cultivationLastSootheTick = -100000;
            cultivationLastInduceTick = -100000;
            cultivationLastSaturatedGuidedTick = -100000;
            if (cultivationActionKeys == null) cultivationActionKeys = new List<string>();
            else cultivationActionKeys.Clear();
            if (cultivationAttachments == null) cultivationAttachments = new List<MindExpansionAttachmentRecord>();
            else cultivationAttachments.Clear();
            // Migration markers survive debug resets; otherwise a second load could re-import.
        }

        private void InitializeCultivationActivation(bool respawningAfterLoad)
        {
            if (!respawningAfterLoad && cultivationStateVersion == 0 && !cultivationLegacyDormant)
            {
                // New pawns in a fresh game get the R1 candidate enabled by default.
                cultivationStateVersion = 1;
            }
        }

        public MindExpansionCultivationSnapshot GetCultivationSnapshot()
        {
            MindExpansionCultivationSnapshot snapshot = new MindExpansionCultivationSnapshot();
            snapshot.Eligible = IsEligible;
            if (!IsEligible) return snapshot;
            snapshot.Enabled = IsCultivationEnabled;
            snapshot.Floating = FloatingCultivation;
            snapshot.Sediment = CultivationSediment;
            snapshot.OtherContribution = ClampUnit(otherBrainwashing);
            snapshot.EffectiveTotal = Brainwashing;
            snapshot.SedimentTier = CultivationTier;
            snapshot.IsDeep = IsDeepCultivation;
            Pawn pawn = OwnerPawn;
            CultivationPsychicContext context;
            TryGetActivePsychicContext(pawn, out context);
            snapshot.InPsychicWave = context.InWave;
            snapshot.InEmanator = context.InEmanator;
            snapshot.EmanatorOverclocked = context.EmanatorOverclocked;
            return snapshot;
        }

        private MindExpansionCultivationReceipt BeginCultivationReceipt(string actionId)
        {
            MindExpansionCultivationReceipt r = new MindExpansionCultivationReceipt();
            r.ActionId = actionId;
            r.FloatingBefore = FloatingCultivation;
            r.SedimentBefore = CultivationSediment;
            r.OtherContributionBefore = ClampUnit(otherBrainwashing);
            r.EffectiveTotalBefore = Brainwashing;
            r.FloatingAfter = r.FloatingBefore;
            r.SedimentAfter = r.SedimentBefore;
            r.OtherContributionAfter = r.OtherContributionBefore;
            r.EffectiveTotalAfter = r.EffectiveTotalBefore;
            return r;
        }

        private static MindExpansionCultivationReceipt FinishCultivationReceipt(
            MindExpansionCultivationReceipt r,
            MindExpansionCultivationCode code,
            string reasonKey)
        {
            r.Code = code;
            r.ReasonKey = reasonKey;
            r.DuplicateSkipped = code == MindExpansionCultivationCode.DuplicateSkipped;
            r.Applied = code == MindExpansionCultivationCode.Applied || code == MindExpansionCultivationCode.NoEffect;
            r.Effective = r.Applied
                && (Mathf.Abs(r.FloatingAfter - r.FloatingBefore) > CultivationEpsilon
                    || Mathf.Abs(r.SedimentAfter - r.SedimentBefore) > CultivationEpsilon);
            r.AppliedFloating = r.FloatingAfter - r.FloatingBefore;
            r.AppliedSediment = r.SedimentAfter - r.SedimentBefore;
            return r;
        }

        private MindExpansionCultivationReceipt RefreshCultivationReceipt(
            MindExpansionCultivationReceipt r,
            MindExpansionCultivationCode code,
            string reasonKey)
        {
            r.FloatingAfter = FloatingCultivation;
            r.SedimentAfter = CultivationSediment;
            r.OtherContributionAfter = ClampUnit(otherBrainwashing);
            r.EffectiveTotalAfter = Brainwashing;
            return FinishCultivationReceipt(r, code, reasonKey);
        }

        private bool HasCultivationAction(string actionId)
        {
            if (string.IsNullOrEmpty(actionId) || cultivationActionKeys == null) return false;
            return cultivationActionKeys.Contains(actionId);
        }

        private void ConsumeCultivationAction(string actionId)
        {
            if (string.IsNullOrEmpty(actionId)) return;
            if (cultivationActionKeys == null) cultivationActionKeys = new List<string>();
            if (!cultivationActionKeys.Contains(actionId)) cultivationActionKeys.Add(actionId);
            if (cultivationActionKeys.Count > MindExpansionCultivationTuning.CultivationActionKeyLimit)
            {
                cultivationActionKeys.RemoveRange(
                    0,
                    cultivationActionKeys.Count - MindExpansionCultivationTuning.CultivationActionKeyLimit);
            }
        }

        /// <summary>D5: absolute Brainwashing writes cannot silently clear effective floating/sediment.</summary>
        private bool SetBrainwashingAbsolute(float value)
        {
            if (!IsEligible || !MindExpansionRules.IsFinite(value)) return false;
            float requested = MindExpansionRules.SanitizeAxis(value);
            float oldTotal = Brainwashing;
            float floor = MindExpansionCultivationTuning.TotalBrainwashing(0f, FloatingCultivation, CultivationSediment);
            if (requested < floor - MindExpansionCultivationTuning.LegacyTolerance)
            {
                Log.WarningOnce(
                    "[ME R1] SetAxis(Brainwashing) refused: requested=" + requested.ToString("0.###")
                    + " < locked floating+sediment=" + floor.ToString("0.###")
                    + " on " + (parent != null ? parent.ThingID : "unknown"),
                    0x4D455201);
                return false;
            }
            if (Mathf.Abs(oldTotal - requested) <= CultivationEpsilon) return true;
            otherBrainwashing = MindExpansionRules.SanitizeAxis(requested - FloatingCultivation - CultivationSediment);
            AddLog(
                "ME_Log_BrainwashingChanged",
                MindExpansionText.Number(oldTotal),
                MindExpansionText.Number(Brainwashing));
            return true;
        }

        private bool AddToOtherBrainwashing(float delta)
        {
            if (!IsEligible || !MindExpansionRules.IsFinite(delta)) return false;
            if (delta > 0f)
            {
                delta *= MindExpansionTemperamentRules.GrowthMultiplier(Temperament, MindExpansionAxis.Brainwashing);
            }
            float oldOther = otherBrainwashing;
            float oldTotal = Brainwashing;
            float next = MindExpansionRules.SanitizeAxis(otherBrainwashing + delta);
            if (Mathf.Abs(next - oldOther) <= CultivationEpsilon) return true;
            otherBrainwashing = next;
            AddLog(
                "ME_Log_BrainwashingChanged",
                MindExpansionText.Number(oldTotal),
                MindExpansionText.Number(Brainwashing));
            return true;
        }

        private void DecayOtherBrainwashing(float amount)
        {
            if (!IsEligible || amount <= 0f || otherBrainwashing <= 0f) return;
            otherBrainwashing = Mathf.Max(0f, otherBrainwashing - amount);
        }

        private void ApplyCultivationSlowUpdate(float elapsedTicks)
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null || elapsedTicks <= 0f || !IsCultivationEnabled || IsCultivationPassivelyFrozen) return;
            int now = NowTick();
            CultivationPsychicContext context;
            bool hasSource = TryGetActivePsychicContext(pawn, out context);
            bool inWave = context.InWave;
            if (inWave && !cultivationWasInWave)
            {
                cultivationWaveEpoch++;
                cultivationWasInWave = true;
            }
            else if (!inWave && cultivationWasInWave)
            {
                cultivationWasInWave = false;
            }

            float sensitivity = GetPsychicSensitivity(pawn);
            float days = elapsedTicks / (float)MindExpansionRules.TicksPerDay;
            bool changed = false;
            if (hasSource && sensitivity > 0f)
            {
                float perDay = 0f;
                if (context.IsSootheWave)
                {
                    perDay += MindExpansionCultivationTuning.WaveSoothePerDay;
                }
                else if (context.WorstDrone != PsychicDroneLevel.None)
                {
                    perDay += MindExpansionCultivationTuning.WaveDronePerDay(context.WorstDrone);
                }
                if (context.InEmanator)
                {
                    perDay += context.EmanatorOverclocked
                        ? MindExpansionCultivationTuning.EmanatorOverclockPerDay
                        : MindExpansionCultivationTuning.EmanatorNormalPerDay;
                }
                if (perDay > 0f)
                {
                    float before = cultivationFloating;
                    cultivationFloating = Clamp100(cultivationFloating + perDay * days * sensitivity);
                    if (Mathf.Abs(cultivationFloating - before) > CultivationEpsilon) changed = true;
                    if (context.InEmanator && context.EmanatorOverclocked
                        && cultivationFloating >= MindExpansionCultivationTuning.EmanatorOverclockSedimentThreshold - CultivationEpsilon)
                    {
                        float beforeSed = cultivationSediment;
                        cultivationSediment = Clamp100(cultivationSediment
                            + MindExpansionCultivationTuning.EmanatorOverclockSedimentPerDay * days * sensitivity);
                        if (Mathf.Abs(cultivationSediment - beforeSed) > CultivationEpsilon) changed = true;
                    }
                    if (MindExpansionLegacyCultivationRules.PassiveExposureNeedsRegister(
                        cultivationWaveEpoch,
                        cultivationLastExposureSettledEpoch,
                        inWave,
                        cultivationFloating))
                    {
                        cultivationLastExposureSettledEpoch = cultivationWaveEpoch;
                        cultivationPassiveExposureSettlements++;
                    }
                }
            }
            else if (cultivationFloating > 0f)
            {
                cultivationFloating = Mathf.Max(
                    0f,
                    cultivationFloating - MindExpansionCultivationTuning.FloatingDecayPerDay * days);
                changed = true;
            }

            if (cultivationSediment > 0f && IsSleepingWithPoweredSleepAccelerator(pawn))
            {
                float beforeSed = cultivationSediment;
                cultivationSediment = Mathf.Max(
                    0f,
                    cultivationSediment - MindExpansionCultivationTuning.SleepAcceleratorClearPerDay * days);
                if (Mathf.Abs(cultivationSediment - beforeSed) > CultivationEpsilon) changed = true;
            }

            UpdateCultivationRelationships(pawn, now, elapsedTicks, days);
            TryRollBrainwashInfluencePool(pawn);
            if (changed) SyncCultivationPresentation(pawn);
        }

        private float GetPsychicSensitivity(Pawn pawn)
        {
            if (pawn == null) return 0f;
            float sensitivity = 0f;
            try { sensitivity = pawn.GetStatValue(StatDefOf.PsychicSensitivity, true); }
            catch { sensitivity = 0f; }
            return MindExpansionRules.IsFinite(sensitivity) && sensitivity > 0f ? sensitivity : 0f;
        }

        public bool TryGetActivePsychicContext(
            out bool isSootheWave,
            out PsychicDroneLevel worstDroneLevel,
            out bool inEmanator,
            out bool emanatorOverclocked)
        {
            CultivationPsychicContext context;
            bool has = TryGetActivePsychicContext(OwnerPawn, out context);
            isSootheWave = context.IsSootheWave;
            worstDroneLevel = context.WorstDrone;
            inEmanator = context.InEmanator;
            emanatorOverclocked = context.EmanatorOverclocked;
            return has;
        }

        private bool TryGetActivePsychicContext(Pawn pawn, out CultivationPsychicContext context)
        {
            context = new CultivationPsychicContext();
            context.WorstDrone = PsychicDroneLevel.None;
            if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Dead) return false;
            Map map = pawn.Map;
            if (map.gameConditionManager != null)
            {
                List<GameCondition> conditions = map.gameConditionManager.ActiveConditions;
                for (int i = 0; i < conditions.Count; i++)
                {
                    GameCondition_PsychicEmanation pe = conditions[i] as GameCondition_PsychicEmanation;
                    if (pe == null) continue;
                    if (pe.gender != Gender.None && pe.gender != pawn.gender) continue;
                    if (pe.level == PsychicDroneLevel.GoodMedium)
                    {
                        context.IsSootheWave = true;
                    }
                    else if (pe.level > context.WorstDrone)
                    {
                        context.WorstDrone = pe.level;
                    }
                }
            }
            ThingDef emanatorDef = DefDatabase<ThingDef>.GetNamedSilentFail("PsychicEmanator");
            if (emanatorDef != null && map.listerThings != null)
            {
                List<Thing> emanators = map.listerThings.ThingsOfDef(emanatorDef);
                float radiusSquared = MindExpansionCultivationTuning.EmanatorRadius
                    * MindExpansionCultivationTuning.EmanatorRadius;
                for (int i = 0; i < emanators.Count; i++)
                {
                    ThingWithComps thing = emanators[i] as ThingWithComps;
                    if (thing == null || !thing.Spawned) continue;
                    CompPowerTrader power = thing.GetComp<CompPowerTrader>();
                    if (power != null && !power.PowerOn) continue;
                    if (pawn.Position.DistanceToSquared(thing.Position) > radiusSquared) continue;
                    context.InEmanator = true;
                    Comp_EmanatorCultivation cultivation = thing.GetComp<Comp_EmanatorCultivation>();
                    if (cultivation != null && cultivation.Overclocked) context.EmanatorOverclocked = true;
                }
            }
            return context.HasAny;
        }

        public void SyncCultivationPresentation(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.health == null || pawn.health.hediffSet == null) return;
            // R3 Issue #2: never strip a preserved legacy sediment hediff while migration is dormant/held.
            if (cultivationLegacyDormant) return;
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("ME_Erosion_Sediment");
            if (def == null) return;
            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (cultivationSediment < MindExpansionCultivationTuning.Tier1 - CultivationEpsilon)
            {
                if (existing != null) pawn.health.RemoveHediff(existing);
            }
            else
            {
                if (existing == null) existing = pawn.health.AddHediff(def);
                if (existing != null) existing.Severity = Mathf.Clamp(cultivationSediment / 100f, 0.15f, 1f);
            }
            // CurStage now depends on live sediment depth, so do not leave stale cached
            // stat/capacity values after crossing 65 (or after clearing below it).
            try
            {
                pawn.health.hediffSet.DirtyCache();
                pawn.health.capacities.Notify_CapacityLevelsDirty();
            }
            catch
            {
            }
            NotifyThoughtsDirty();
        }

        private void ClearCultivationEffectsAfterReset(Pawn pawn)
        {
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null) return;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff hediff = hediffs[i];
                if (hediff == null) continue;
                if (hediff is Hediff_BrainwashInfluence
                    || hediff is Hediff_CultivationInductionEcho
                    || (hediff.def != null && hediff.def.defName == "ME_Erosion_Sediment")
                    || (hediff.def != null && hediff.def.defName == "ME_Erosion_InductionEcho"))
                {
                    pawn.health.RemoveHediff(hediff);
                }
            }
            NotifyThoughtsDirty();
        }

        private static bool IsExplicitlySealedByPetrification(Pawn pawn)
        {
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null) return false;
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("MEASFR_Solidification");
            if (def == null) return false;
            Hediff hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (hediff == null) return false;
            PropertyInfo property = hediff.GetType().GetProperty(
                "IsFullySealed",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property == null || property.PropertyType != typeof(bool)) return false;
            try { return (bool)property.GetValue(hediff, null); }
            catch { return false; }
        }

        public static bool IsSleepingWithPoweredSleepAccelerator(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || !pawn.InBed() || pawn.Awake()) return false;
            Building_Bed bed = pawn.CurrentBed();
            if (bed == null) return false;
            CompAffectedByFacilities facilities = bed.GetComp<CompAffectedByFacilities>();
            if (facilities == null || facilities.LinkedFacilitiesListForReading == null) return false;
            List<Thing> linked = facilities.LinkedFacilitiesListForReading;
            for (int i = 0; i < linked.Count; i++)
            {
                ThingWithComps facility = linked[i] as ThingWithComps;
                if (facility == null || facility.def == null || facility.def.defName != "SleepAccelerator") continue;
                CompPowerTrader power = facility.GetComp<CompPowerTrader>();
                if (power != null && !power.PowerOn) continue;
                return true;
            }
            return false;
        }

        internal Hediff GetActiveInfluencePoolHediff()
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null) return null;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_BrainwashInfluence) return hediffs[i];
            }
            return null;
        }

        internal bool IsInfluenceEffectActive(string defName)
        {
            if (string.IsNullOrEmpty(defName) || !MindExpansionCultivationTuning.AllowsInfluenceEffect(defName, CultivationSediment))
            {
                return false;
            }
            Hediff active = GetActiveInfluencePoolHediff();
            return active != null && active.def != null && active.def.defName == defName;
        }

        internal float GetCultivationSocialJoyFactor()
        {
            if (!IsEligible) return 1f;
            float factor = MindExpansionCultivationTuning.TierSocialWeight[Mathf.Clamp(CultivationTier, 0, 4)];
            if (IsInfluenceEffectActive(MindExpansionCultivationTuning.SocialDetachmentDefName)) factor *= 0.50f;
            return factor;
        }

        internal bool TryTriggerBrainwashInfluence(string specificDefName)
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null || pawn.Dead || pawn.health == null || !IsEligible) return false;
            Hediff existing = GetActiveInfluencePoolHediff();
            if (existing != null)
            {
                if (string.IsNullOrEmpty(specificDefName)) return false;
                pawn.health.RemoveHediff(existing);
            }
            string chosenName = specificDefName;
            if (string.IsNullOrEmpty(chosenName))
            {
                if (IsDeepCultivation)
                {
                    string[] pool = MindExpansionCultivationTuning.InfluencePoolDefNames;
                    chosenName = pool[Rand.Range(0, pool.Length)];
                }
                else
                {
                    chosenName = MindExpansionCultivationTuning.SocialDetachmentDefName;
                }
            }
            HediffDef chosen = DefDatabase<HediffDef>.GetNamedSilentFail(chosenName);
            if (chosen == null) return false;
            pawn.health.AddHediff(chosen);
            Messages.Message(
                "ME_R1_Msg_PoolTriggered".Translate(pawn.LabelShortCap, chosen.LabelCap).ToString(),
                pawn,
                MessageTypeDefOf.NeutralEvent,
                false);
            return true;
        }

        private void TryRollBrainwashInfluencePool(Pawn pawn)
        {
            if (GetActiveInfluencePoolHediff() != null) return;
            if (cultivationSediment < MindExpansionCultivationTuning.PoolMinSediment
                && cultivationFloating < MindExpansionCultivationTuning.PoolMinFloating) return;
            float drive = Mathf.Clamp01(Mathf.Max(cultivationSediment, cultivationFloating * 0.65f) / 100f);
            float mtbDays = Mathf.Lerp(
                MindExpansionCultivationTuning.PoolMtbLowDays,
                MindExpansionCultivationTuning.PoolMtbHighDays,
                drive);
            if (Rand.MTBEventOccurs(mtbDays, MindExpansionRules.TicksPerDay, 250f))
            {
                TryTriggerBrainwashInfluence(null);
            }
        }

        internal float GetAttachmentStrength(Pawn other)
        {
            if (!IsEligible || other == null || parent == null || other.thingIDNumber == parent.thingIDNumber
                || cultivationAttachments == null) return 0f;
            for (int i = 0; i < cultivationAttachments.Count; i++)
            {
                MindExpansionAttachmentRecord record = cultivationAttachments[i];
                if (record != null && record.OtherThingId == other.thingIDNumber) return Clamp100(record.Strength);
            }
            return 0f;
        }

        internal float GetAttachmentChitchatFactor(Pawn recipient)
        {
            float strength = GetAttachmentStrength(recipient);
            if (strength <= 0f) return 1f;
            // Neon-R2: smooth ease-in keeps initial contact subtle while deep attachment stays noticeable.
            float scaled = Mathf.Pow(Mathf.Clamp01(strength / 100f), 1.15f);
            return 1f + MindExpansionCultivationTuning.ChitchatAttachmentMaxBonus * scaled;
        }

        internal static int AttachmentTierFor(MindExpansionAttachmentRecord record)
        {
            if (record == null || record.Strength < MindExpansionCultivationTuning.AttachmentMildThreshold) return 0;
            if (record.Strength >= MindExpansionCultivationTuning.AttachmentDeepThreshold
                && record.EvidenceCount >= MindExpansionCultivationTuning.AttachmentDeepMinEvidence)
            {
                return 3;
            }
            if (record.Strength >= MindExpansionCultivationTuning.AttachmentEstablishedThreshold
                && record.EvidenceCount >= MindExpansionCultivationTuning.AttachmentEstablishedMinEvidence)
            {
                return 2;
            }
            return 1;
        }

        internal float GetSootheFamiliarityFactor(Pawn actor)
        {
            float strength = GetAttachmentStrength(actor);
            return 1f + MindExpansionCultivationTuning.SootheFamiliarityMaxBonus * (strength / 100f);
        }

        private bool AddAttachmentEvidence(Pawn actor, float amount, int now)
        {
            if (!IsEligible || actor == null || actor == OwnerPawn || parent == null
                || actor.thingIDNumber == parent.thingIDNumber
                || amount <= 0f || !MindExpansionRules.IsFinite(amount)) return false;
            if (cultivationAttachments == null) cultivationAttachments = new List<MindExpansionAttachmentRecord>();
            MindExpansionAttachmentRecord record = null;
            for (int i = 0; i < cultivationAttachments.Count; i++)
            {
                if (cultivationAttachments[i] != null && cultivationAttachments[i].OtherThingId == actor.thingIDNumber)
                {
                    record = cultivationAttachments[i];
                    break;
                }
            }
            if (record == null)
            {
                if (cultivationAttachments.Count >= MindExpansionCultivationTuning.AttachmentLimit)
                {
                    int weakest = 0;
                    for (int i = 1; i < cultivationAttachments.Count; i++)
                    {
                        if (cultivationAttachments[i].Strength < cultivationAttachments[weakest].Strength) weakest = i;
                    }
                    record = cultivationAttachments[weakest];
                    if (record.Strength >= amount)
                    {
                        return false;
                    }
                    cultivationAttachments.RemoveAt(weakest);
                }
                record = new MindExpansionAttachmentRecord
                {
                    OtherThingId = actor.thingIDNumber,
                    OtherPawn = actor,
                    FirstEvidenceTick = now
                };
                cultivationAttachments.Add(record);
            }
            record.OtherPawn = actor;
            float before = record.Strength;
            record.Strength = Mathf.Clamp(record.Strength + amount, 0f, MindExpansionCultivationTuning.AttachmentMax);
            record.LastEvidenceTick = now;
            record.ConfirmedSeparationTicks = 0;
            bool gained = record.Strength > before + CultivationEpsilon;
            if (gained || before >= MindExpansionCultivationTuning.AttachmentMax - CultivationEpsilon)
            {
                record.EvidenceCount++;
            }
            if (AttachmentAvailability(OwnerPawn, actor) == 1)
            {
                record.LastAvailability = 1;
                record.AbsentSinceTick = -1;
            }
            return gained;
        }

        private static Pawn FindPawnByThingId(int thingId)
        {
            if (thingId <= 0) return null;
            List<Pawn> all = PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (pawn != null && pawn.thingIDNumber == thingId) return pawn;
            }
            return null;
        }

        private static int AttachmentAvailability(Pawn owner, Pawn other)
        {
            if (other == null) return 0; // unresolved, do not manufacture separation
            if (other.Dead) return 3; // vague absence, never exposes cause
            if (IsExplicitlySealedByPetrification(other)) return 3;
            if (other.Spawned && other.Map != null)
            {
                return owner.Map != null && other.Map == owner.Map ? 1 : 2;
            }
            try
            {
                if (other.GetCaravan() != null) return 2;
            }
            catch
            {
            }
            return 0; // sleeping in a pod / temporary holder is not a confirmed separation
        }

        private void UpdateCultivationRelationships(Pawn owner, int now, float elapsedTicks, float days)
        {
            if (cultivationAttachments == null || cultivationAttachments.Count == 0) return;
            float total = Brainwashing;
            int elapsedTicksInt = Mathf.Max(0, Mathf.RoundToInt(elapsedTicks));
            for (int i = cultivationAttachments.Count - 1; i >= 0; i--)
            {
                MindExpansionAttachmentRecord record = cultivationAttachments[i];
                if (record == null)
                {
                    cultivationAttachments.RemoveAt(i);
                    continue;
                }
                if (record.OtherPawn == null || record.OtherPawn.Destroyed)
                {
                    record.OtherPawn = FindPawnByThingId(record.OtherThingId);
                }
                bool targetSealed = record.OtherPawn != null && IsExplicitlySealedByPetrification(record.OtherPawn);
                int availability = AttachmentAvailability(owner, record.OtherPawn);
                if (availability > 0)
                {
                    int previous = record.LastAvailability;
                    if (availability == 1)
                    {
                        int tier = AttachmentTierFor(record);
                        bool hadRealAbsence = (previous == 2 || previous == 3)
                            && record.AbsentSinceTick >= 0
                            && (now - record.AbsentSinceTick) >= MindExpansionCultivationTuning.AttachmentReunionMinAbsenceTicks;
                        bool reunionOffCooldown = (now - record.LastReunionTick) >= MindExpansionCultivationTuning.AttachmentReunionCooldownTicks;
                        if (tier >= 2 && hadRealAbsence && reunionOffCooldown)
                        {
                            record.ReunionUntilTick = now + MindExpansionCultivationTuning.ReunionComfortTicks;
                            record.LastReunionTick = now;
                        }
                        record.AbsentSinceTick = -1;
                        record.ConfirmedSeparationTicks = 0;
                    }
                    else if (availability == 2 || availability == 3)
                    {
                        if (record.AbsentSinceTick < 0)
                        {
                            record.AbsentSinceTick = now;
                        }
                        // R3 Ruling 2: Petrification seal preserves identity & relationship without accruing
                        // prolonged-separation fade time; unsealing never back-charges sealed duration.
                        if (!targetSealed && elapsedTicksInt > 0)
                        {
                            record.ConfirmedSeparationTicks += elapsedTicksInt;
                        }
                    }
                    record.LastAvailability = availability;
                }

                if (!targetSealed)
                {
                    bool recoveredDecay = total < MindExpansionCultivationTuning.AttachmentRecoveredThreshold
                        && now - record.LastEvidenceTick > MindExpansionRules.TicksPerDay;
                    bool prolongedAbsenceDecay = !recoveredDecay
                        && availability >= 2
                        && record.ConfirmedSeparationTicks > MindExpansionCultivationTuning.AttachmentProlongedAbsenceGraceTicks
                        && now - record.LastEvidenceTick > MindExpansionCultivationTuning.AttachmentProlongedAbsenceGraceTicks;
                    if (recoveredDecay)
                    {
                        record.Strength -= MindExpansionCultivationTuning.AttachDecayPerDayWhenRecovered * days;
                    }
                    else if (prolongedAbsenceDecay)
                    {
                        int excessTicks = record.ConfirmedSeparationTicks
                            - MindExpansionCultivationTuning.AttachmentProlongedAbsenceGraceTicks;
                        float decayTicks = Mathf.Min(elapsedTicks, (float)excessTicks);
                        float decayDays = decayTicks / (float)MindExpansionRules.TicksPerDay;
                        record.Strength -= MindExpansionCultivationTuning.AttachmentProlongedAbsenceDecayPerDay * decayDays;
                    }
                    if (record.Strength < MindExpansionCultivationTuning.AttachmentMinimumRetained)
                    {
                        cultivationAttachments.RemoveAt(i);
                    }
                }
            }
        }

        internal int GetAttachmentMoodStage(int now)
        {
            if (!IsEligible || cultivationAttachments == null || cultivationAttachments.Count == 0) return -1;
            int maxPresentTier = 0;
            int maxConfirmedAbsentTier = 0;
            int maxReunionTier = 0;
            for (int i = 0; i < cultivationAttachments.Count; i++)
            {
                MindExpansionAttachmentRecord record = cultivationAttachments[i];
                int tier = AttachmentTierFor(record);
                if (tier <= 0) continue;
                if (record.LastAvailability == 1)
                {
                    if (tier > maxPresentTier) maxPresentTier = tier;
                    if (tier >= 2 && record.ReunionUntilTick > now && tier > maxReunionTier)
                    {
                        maxReunionTier = tier;
                    }
                }
                else if (tier >= 2 && (record.LastAvailability == 2 || record.LastAvailability == 3))
                {
                    if (record.AbsentSinceTick >= 0
                        && (now - record.AbsentSinceTick) >= MindExpansionCultivationTuning.AttachmentAbsenceNoticeTicks
                        && tier > maxConfirmedAbsentTier)
                    {
                        maxConfirmedAbsentTier = tier;
                    }
                }
            }
            if (maxReunionTier >= 3) return 7;
            if (maxReunionTier == 2) return 4;
            if (maxPresentTier >= 2 && maxConfirmedAbsentTier >= 2) return 3;
            if (maxConfirmedAbsentTier >= 3) return maxPresentTier == 1 ? 2 : 6;
            if (maxConfirmedAbsentTier == 2) return 2;
            if (maxPresentTier >= 3) return 5;
            if (maxPresentTier == 2) return 1;
            if (maxPresentTier == 1) return 0;
            return -1;
        }

        internal MindExpansionCultivationReceipt SettleIntervention(
            Pawn actor,
            Pawn target,
            MindExpansionInterventionRequest request)
        {
            string actionId = request != null ? request.ActionId : null;
            MindExpansionCultivationReceipt r = BeginCultivationReceipt(actionId);
            if (request == null || target != OwnerPawn || string.IsNullOrEmpty(actionId)
                || (request.Kind != MindExpansionInterventionKind.Soothe
                    && request.Kind != MindExpansionInterventionKind.DeepeningInduction))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedInvalid, "ME_R1_Reason_Invalid");
            }
            if (!IsEligible || target == null || !MindExpansionEligibility.IsEligibleAdult(actor)
                || actor == target || actor.Dead)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedIneligible, "ME_R1_Reason_Ineligible");
            }
            if (!IsCultivationEnabled)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedDormant, "ME_R1_Reason_Dormant");
            }
            if (HasCultivationAction(actionId))
            {
                r.SocialEffectiveness = MindExpansionCultivationTuning.ComputeSocialEffectiveness(actor);
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.DuplicateSkipped, "ME_R1_Reason_Duplicate");
            }
            if (IsCultivationPassivelyFrozen)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedFrozen, "ME_R1_Reason_Frozen");
            }
            int now = NowTick();
            if (request.Kind == MindExpansionInterventionKind.Soothe)
            {
                return SettleSoothe(actor, target, request, r, now);
            }
            if (request.Kind == MindExpansionInterventionKind.DeepeningInduction)
            {
                return SettleInduction(actor, target, request, r, now);
            }
            return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedInvalid, "ME_R1_Reason_Invalid");
        }

        private MindExpansionCultivationReceipt SettleSoothe(
            Pawn actor,
            Pawn target,
            MindExpansionInterventionRequest request,
            MindExpansionCultivationReceipt r,
            int now)
        {
            if (now < cultivationLastSootheTick + MindExpansionCultivationTuning.InterventionCooldownTicks)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedCooldown, "ME_R1_Reason_Cooldown");
            }
            CultivationPsychicContext context;
            bool inContext = TryGetActivePsychicContext(target, out context);
            if (!inContext && cultivationFloating <= 0.01f)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedNotInContext, "ME_R1_Reason_NotInContext");
            }
            float social = MindExpansionCultivationTuning.ComputeSocialEffectiveness(actor);
            r.SocialEffectiveness = social;
            float familiarity = GetSootheFamiliarityFactor(actor);
            float reduction = MindExpansionCultivationTuning.SootheBaseReduction * social * familiarity;
            float beforeFloating = cultivationFloating;
            cultivationFloating = Mathf.Max(0f, cultivationFloating - reduction);
            float actual = beforeFloating - cultivationFloating;
            cultivationLastSootheTick = now;
            ConsumeCultivationAction(request.ActionId);
            ApplyGentleSoothing();
            if (actual > 0.01f)
            {
                MindExpansionAttachmentRecord record = FindAttachment(actor);
                if (record != null && record.Strength > 0.05f
                    && now - record.LastCareTick >= MindExpansionCultivationTuning.AttachmentCareCooldownTicks)
                {
                    float gain = MindExpansionCultivationTuning.SootheCareAttachmentGain
                        * social
                        * Mathf.Clamp(actual / 4f, 0.25f, 1f);
                    r.RelationshipEvidenceAccepted = AddAttachmentEvidence(actor, gain, now);
                    if (r.RelationshipEvidenceAccepted) record.LastCareTick = now;
                }
            }
            SyncCultivationPresentation(target);
            r = RefreshCultivationReceipt(r, MindExpansionCultivationCode.Applied, "ME_R1_Reason_Soothe");
            r.Effective = actual > 0.01f;
            return r;
        }

        private MindExpansionAttachmentRecord FindAttachment(Pawn other)
        {
            if (other == null || cultivationAttachments == null) return null;
            for (int i = 0; i < cultivationAttachments.Count; i++)
            {
                if (cultivationAttachments[i] != null && cultivationAttachments[i].OtherThingId == other.thingIDNumber)
                {
                    return cultivationAttachments[i];
                }
            }
            return null;
        }

        private MindExpansionCultivationReceipt SettleInduction(
            Pawn actor,
            Pawn target,
            MindExpansionInterventionRequest request,
            MindExpansionCultivationReceipt r,
            int now)
        {
            if (now < cultivationLastInduceTick + MindExpansionCultivationTuning.InterventionCooldownTicks)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedCooldown, "ME_R1_Reason_Cooldown");
            }
            CultivationPsychicContext context;
            bool inContext = TryGetActivePsychicContext(target, out context);
            // C02: the binary-compatible ViaOverclockEmanator field is intentionally ignored.
            // A face-to-face induction needs a real target context; genuine overclock comes only
            // from that context. Device routes use SettleDeviceTuning with a real emitter.
            if (!inContext)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedNotInContext, "ME_R1_Reason_NotInContext");
            }
            return SettleInductionCore(
                actor,
                target,
                r,
                now,
                context,
                context.EmanatorOverclocked,
                false,
                -1);
        }

        internal MindExpansionCultivationReceipt SettleDeviceTuning(
            Pawn actor,
            Pawn target,
            ThingWithComps emanator,
            string actionId)
        {
            MindExpansionCultivationReceipt r = BeginCultivationReceipt(actionId);
            if (target != OwnerPawn || target == null || string.IsNullOrEmpty(actionId))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedInvalid, "ME_R1_Reason_Invalid");
            }
            if (!IsEligible || actor == null || !MindExpansionEligibility.IsEligibleAdult(actor)
                || actor == target || actor.Dead)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedIneligible, "ME_R1_Reason_Ineligible");
            }
            if (!IsCultivationEnabled)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedDormant, "ME_R1_Reason_Dormant");
            }
            // Preserve C01's correct order: an already settled action always wins over
            // cooldown/device-context checks. QA-02's wrong RejectedCooldown attribution was a
            // probe reset defect, not a production order defect.
            if (HasCultivationAction(actionId))
            {
                r.SocialEffectiveness = MindExpansionCultivationTuning.ComputeSocialEffectiveness(actor);
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.DuplicateSkipped, "ME_R1_Reason_Duplicate");
            }
            if (IsCultivationPassivelyFrozen)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedFrozen, "ME_R1_Reason_Frozen");
            }
            int now = NowTick();
            if (now < cultivationLastInduceTick + MindExpansionCultivationTuning.InterventionCooldownTicks)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedCooldown, "ME_R1_Reason_Cooldown");
            }
            bool actualOverclock;
            if (!TryValidateDeviceTuning(actor, target, emanator, out actualOverclock))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedDeviceSource, "ME_R1_Reason_TuneDeviceSource");
            }
            CultivationPsychicContext context;
            TryGetActivePsychicContext(target, out context);
            r.DeviceTuningUsed = true;
            r.DeviceThingID = emanator.thingIDNumber;
            r.DeviceOverclockedAtSettlement = actualOverclock;
            return SettleInductionCore(
                actor,
                target,
                r,
                now,
                context,
                actualOverclock,
                true,
                emanator.thingIDNumber);
        }

        private bool TryValidateDeviceTuning(
            Pawn actor,
            Pawn target,
            ThingWithComps emanator,
            out bool actualOverclock)
        {
            actualOverclock = false;
            Pawn owner = OwnerPawn;
            if (actor == null || target == null || owner == null || target != owner || emanator == null) return false;
            Comp_EmanatorCultivation cultivation = emanator.GetComp<Comp_EmanatorCultivation>();
            CompPowerTrader power = emanator.GetComp<CompPowerTrader>();
            bool correctDef = emanator.def != null && emanator.def.defName == "PsychicEmanator";
            float radius = MindExpansionCultivationTuning.EmanatorRadius;
            bool emitterSpawned = emanator.Spawned;
            bool emitterHasMap = emanator.Map != null;
            bool ownerSpawned = owner.Spawned;
            bool ownerHasMap = owner.Map != null;
            bool actorSpawned = actor.Spawned;
            bool actorHasMap = actor.Map != null;
            if (!MindExpansionLegacyCultivationRules.DeviceSourceIsValid(
                correctDef,
                cultivation != null,
                emitterSpawned,
                emitterHasMap,
                emitterHasMap ? emanator.Map.uniqueID : -1,
                ownerSpawned,
                ownerHasMap,
                ownerHasMap ? owner.Map.uniqueID : -2,
                actorSpawned,
                actorHasMap,
                actorHasMap ? actor.Map.uniqueID : -3,
                actor.Dead,
                power != null && power.PowerOn,
                owner.Position.DistanceToSquared(emanator.Position),
                radius))
            {
                return false;
            }
            actualOverclock = cultivation.Overclocked;
            return true;
        }

        private MindExpansionCultivationReceipt SettleInductionCore(
            Pawn actor,
            Pawn target,
            MindExpansionCultivationReceipt r,
            int now,
            CultivationPsychicContext context,
            bool actualOverclock,
            bool viaDevice,
            int deviceThingId)
        {
            float social = MindExpansionCultivationTuning.ComputeSocialEffectiveness(actor);
            r.SocialEffectiveness = social;
            float sensitivity = 0f;
            try { sensitivity = target.GetStatValue(StatDefOf.PsychicSensitivity, true); }
            catch { sensitivity = 0f; }
            if (!MindExpansionRules.IsFinite(sensitivity) || sensitivity <= 0f) sensitivity = 0.1f;
            r.SensitivityMultiplier = sensitivity;
            float floatGain = MindExpansionCultivationTuning.InduceBaseFloating * social * sensitivity;
            float baseSediment = context.WorstDrone != PsychicDroneLevel.None
                ? MindExpansionCultivationTuning.InduceSedimentDrone
                : (context.IsSootheWave
                    ? MindExpansionCultivationTuning.InduceSedimentSoothe
                    : MindExpansionCultivationTuning.InduceSedimentEmanator);
            if (actualOverclock)
            {
                baseSediment *= MindExpansionCultivationTuning.InduceOverclockFactor;
            }
            float sedGain = Mathf.Clamp(
                baseSediment * social * Mathf.Clamp(sensitivity, 0.25f, 2f),
                1f,
                30f);
            float beforeFloating = cultivationFloating;
            float beforeSediment = cultivationSediment;
            cultivationFloating = Clamp100(cultivationFloating + floatGain);
            cultivationSediment = Clamp100(cultivationSediment + sedGain);
            float actualFloating = cultivationFloating - beforeFloating;
            float actualSediment = cultivationSediment - beforeSediment;
            bool doseEffective = actualFloating > CultivationEpsilon || actualSediment > CultivationEpsilon;
            // R3 Ruling 3: strict dual-saturation (both floating and sediment at 100) allows
            // bounded 0.35x face-to-face transference without adding extra brainwashing or
            // letting device tuning grant operator attachment.
            bool dualSaturatedAfter = cultivationFloating >= 100f - CultivationEpsilon
                && cultivationSediment >= 100f - CultivationEpsilon;
            bool allowTransference = !viaDevice && (doseEffective || dualSaturatedAfter);
            cultivationLastInduceTick = now;
            ConsumeCultivationAction(r.ActionId);
            if (doseEffective || allowTransference)
            {
                HediffDef echoDef = DefDatabase<HediffDef>.GetNamedSilentFail("ME_Erosion_InductionEcho");
                if (echoDef != null && target.health != null)
                {
                    Hediff existing = target.health.hediffSet.GetFirstHediffOfDef(echoDef, false);
                    if (existing != null) target.health.RemoveHediff(existing);
                    target.health.AddHediff(echoDef);
                }
                if (allowTransference)
                {
                    // Only a real face-to-face induced action carries personal relationship
                    // evidence. Device tuning never adds/removes the operator's attachments.
                    UpsertSocialImpression(actor.thingIDNumber, MindExpansionSocialRole.Guide, now);
                    float expected = Mathf.Max(0.0001f, sedGain + floatGain * 0.25f);
                    float effective = Mathf.Clamp01((actualSediment + actualFloating * 0.25f) / expected);
                    if (dualSaturatedAfter)
                    {
                        effective = Mathf.Max(effective, MindExpansionCultivationTuning.DualSaturatedTransferenceFactor);
                    }
                    float gain = MindExpansionCultivationTuning.InductionAttachmentGain * social * effective;
                    r.RelationshipEvidenceAccepted = AddAttachmentEvidence(actor, gain, now);
                }
            }
            if (viaDevice)
            {
                r.DeviceTuningUsed = true;
                r.DeviceThingID = deviceThingId;
                r.DeviceOverclockedAtSettlement = actualOverclock;
            }
            SyncCultivationPresentation(target);
            r = RefreshCultivationReceipt(
                r,
                MindExpansionCultivationCode.Applied,
                viaDevice ? "ME_R1_Reason_TuneDevice" : "ME_R1_Reason_Induce");
            r.Effective = doseEffective || r.RelationshipEvidenceAccepted;
            return r;
        }

        internal MindExpansionCultivationReceipt SettleGuidedExposure(
            MindExpansionGuidedExposureRequest request)
        {
            string actionId = request != null ? request.ActionId : null;
            MindExpansionCultivationReceipt r = BeginCultivationReceipt(actionId);
            if (request == null || string.IsNullOrEmpty(actionId)
                || !MindExpansionRules.IsFinite(request.RawFloating)
                || !MindExpansionRules.IsFinite(request.RawSediment)
                || request.RawFloating < 0f || request.RawSediment < 0f
                || (request.RawFloating <= 0f && request.RawSediment <= 0f))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedInvalid, "ME_R1_Reason_Invalid");
            }
            if (!IsEligible)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedIneligible, "ME_R1_Reason_Ineligible");
            }
            if (!IsCultivationEnabled)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedDormant, "ME_R1_Reason_Dormant");
            }
            if (HasCultivationAction(actionId))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.DuplicateSkipped, "ME_R1_Reason_Duplicate");
            }
            if (IsCultivationPassivelyFrozen)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedFrozen, "ME_R1_Reason_Frozen");
            }
            float sensitivity = GetPsychicSensitivity(OwnerPawn);
            float effectiveSensitivity = Mathf.Clamp(sensitivity, 0.2f, 2f);
            r.SensitivityMultiplier = effectiveSensitivity;
            float beforeFloating = cultivationFloating;
            float beforeSediment = cultivationSediment;
            bool dualSaturatedBefore = beforeFloating >= 100f - CultivationEpsilon
                && beforeSediment >= 100f - CultivationEpsilon;
            float scaledFloat = request.RawFloating * effectiveSensitivity;
            float scaledSed = request.RawSediment * effectiveSensitivity;
            cultivationFloating = Clamp100(cultivationFloating + scaledFloat);
            cultivationSediment = Clamp100(cultivationSediment + scaledSed);
            float actualFloat = cultivationFloating - beforeFloating;
            float actualSed = cultivationSediment - beforeSediment;
            bool dualSaturatedAfter = cultivationFloating >= 100f - CultivationEpsilon
                && cultivationSediment >= 100f - CultivationEpsilon;
            ConsumeCultivationAction(actionId);
            int now = NowTick();
            if (request.HasRelationshipEvidence && request.Actor != null
                && request.Actor != OwnerPawn && request.Actor.thingIDNumber != OwnerPawn.thingIDNumber
                && MindExpansionEligibility.IsEligibleAdult(request.Actor)
                && request.Origin == MindExpansionCultivationOrigin.GuidedContact)
            {
                float weight = Mathf.Clamp(request.RelationshipWeight, 0f, 1f);
                float social = MindExpansionCultivationTuning.ComputeSocialEffectiveness(request.Actor);
                r.SocialEffectiveness = social;
                if (weight > 0f)
                {
                    bool allowedByCooldown = !dualSaturatedBefore
                        || now >= cultivationLastSaturatedGuidedTick + MindExpansionCultivationTuning.InterventionCooldownTicks;
                    if (allowedByCooldown)
                    {
                        float scale = 1f;
                        if (dualSaturatedAfter)
                        {
                            float expected = Mathf.Max(0.0001f, scaledSed + scaledFloat * 0.25f);
                            float ratio = Mathf.Clamp01((actualSed + actualFloat * 0.25f) / expected);
                            scale = Mathf.Max(ratio, MindExpansionCultivationTuning.DualSaturatedTransferenceFactor);
                        }
                        float gain = MindExpansionCultivationTuning.GuidedContactAttachmentGain * weight * social * scale;
                        r.RelationshipEvidenceAccepted = AddAttachmentEvidence(request.Actor, gain, now);
                        if (dualSaturatedBefore && r.RelationshipEvidenceAccepted)
                        {
                            cultivationLastSaturatedGuidedTick = now;
                        }
                    }
                }
            }
            SyncCultivationPresentation(OwnerPawn);
            r = RefreshCultivationReceipt(r, MindExpansionCultivationCode.Applied, "ME_R1_Reason_GuidedExposure");
            r.Effective = r.AppliedFloating > CultivationEpsilon
                || r.AppliedSediment > CultivationEpsilon
                || r.RelationshipEvidenceAccepted;
            return r;
        }

        internal MindExpansionCultivationReceipt SettleClearSediment(MindExpansionClearSedimentRequest request)
        {
            string actionId = request != null ? request.ActionId : null;
            MindExpansionCultivationReceipt r = BeginCultivationReceipt(actionId);
            if (request == null || string.IsNullOrEmpty(actionId)
                || !MindExpansionRules.IsFinite(request.Amount) || request.Amount <= 0f)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedInvalid, "ME_R1_Reason_Invalid");
            }
            if (!IsEligible)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedIneligible, "ME_R1_Reason_Ineligible");
            }
            if (!IsCultivationEnabled)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedDormant, "ME_R1_Reason_Dormant");
            }
            if (HasCultivationAction(actionId))
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.DuplicateSkipped, "ME_R1_Reason_Duplicate");
            }
            if (IsCultivationPassivelyFrozen && !request.AllowWhilePassiveFrozen)
            {
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.RejectedFrozen, "ME_R1_Reason_Frozen");
            }
            if (cultivationSediment <= 0f)
            {
                ConsumeCultivationAction(actionId);
                return FinishCultivationReceipt(r, MindExpansionCultivationCode.NoEffect, "ME_R1_Reason_NoSediment");
            }
            float cleared = Mathf.Min(request.Amount, cultivationSediment);
            cultivationSediment = Mathf.Max(0f, cultivationSediment - cleared);
            ConsumeCultivationAction(actionId);
            SyncCultivationPresentation(OwnerPawn);
            r = RefreshCultivationReceipt(r, MindExpansionCultivationCode.Applied, "ME_R1_Reason_Cleared");
            r.Effective = cleared > CultivationEpsilon;
            return r;
        }

        internal MindExpansionLegacyMigrationResult AcceptLegacyErosionTransfer(
            Pawn target,
            MindExpansionLegacyErosionTransfer transfer)
        {
            MindExpansionLegacyMigrationResult result = new MindExpansionLegacyMigrationResult();
            if (target != OwnerPawn || transfer == null || string.IsNullOrEmpty(transfer.HandoffId) || !IsEligible)
            {
                result.Code = MindExpansionCultivationCode.RejectedInvalid;
                result.ReasonKey = "ME_R1_Legacy_InvalidRequest";
                return result;
            }
            if (legacyErosionImported)
            {
                result.AlreadyImported = true;
                result.Code = MindExpansionCultivationCode.AlreadyImported;
                result.ReasonKey = "ME_R1_Legacy_AlreadyImported";
                result.ProposedOther = ClampUnit(otherBrainwashing);
                result.ProposedFloating = FloatingCultivation;
                result.ProposedSediment = CultivationSediment;
                result.ProposedTotal = Brainwashing;
                return result;
            }
            if (!transfer.HasLegacyErosionSourceEvidence)
            {
                // QA-01 boundary: an absent new Erosion save-format key is not proof that
                // this pawn ever had old Erosion. Only the producer can attest real source
                // evidence. No field, marker, activation or dormant state is changed here.
                result.Code = MindExpansionCultivationCode.RejectedNoLegacyEvidence;
                result.ReasonKey = "ME_R1_Legacy_NoSourceEvidence";
                Log.Warning(
                    "[ME R1] Legacy erosion handoff refused for producer " + transfer.HandoffId
                    + ": no verifiable legacy Erosion source evidence; Core state left unchanged.");
                return result;
            }
            result = MindExpansionLegacyCultivationRules.Classify(
                transfer.CoreTotal,
                transfer.HasFloating,
                transfer.Floating,
                transfer.HasSediment,
                transfer.Sediment,
                transfer.HasLastCoreSync,
                transfer.LastCoreSync);
            if (result.Ambiguous)
            {
                Log.Warning(
                    "[ME R1] Legacy erosion handoff held for producer " + transfer.HandoffId
                    + ": " + result.ReasonKey + "; T=" + transfer.CoreTotal.ToString("0.###")
                    + " F=" + transfer.Floating.ToString("0.###")
                    + " S=" + transfer.Sediment.ToString("0.###")
                    + " L=" + transfer.LastCoreSync.ToString("0.###")
                    + " (no field was changed)");
                return result;
            }
            cultivationFloating = result.ProposedFloating;
            cultivationSediment = result.ProposedSediment;
            otherBrainwashing = result.ProposedOther;
            cultivationStateVersion = 1;
            cultivationLegacyDormant = false;
            legacyErosionImported = true;
            legacyErosionHandoffId = transfer.HandoffId;
            if (transfer.HasWaveState)
            {
                int restoredEpoch = Mathf.Max(1, transfer.WaveExposureEpoch);
                cultivationWaveEpoch = restoredEpoch;
                cultivationWasInWave = transfer.WasInWaveLastCheck;
                // C02 cross-package field: only an old settled-key hit for this exact current
                // epoch restores the marker. A false flag must not pre-consume an unrecorded
                // segment, and a previous segment must never be carried into a newer one.
                int restoredSettled = MindExpansionLegacyCultivationRules.RestoredSettledEpoch(
                    true,
                    transfer.WaveExposureEpoch,
                    transfer.WaveExposureAlreadySettled);
                if (restoredSettled > 0)
                {
                    cultivationLastExposureSettledEpoch = restoredSettled;
                    result.RestoredSettledExposureEpoch = restoredSettled;
                }
                else
                {
                    cultivationLastExposureSettledEpoch = 0;
                }
                legacyRuntimeImported = true;
            }
            if (transfer.HasCooldowns)
            {
                cultivationLastSootheTick = transfer.LastSootheTick;
                cultivationLastInduceTick = transfer.LastInduceTick;
                legacyRuntimeImported = true;
            }
            if (transfer.HasInterventionSlot)
            {
                legacyLastInterventionDirection = transfer.LastInterventionDirection;
                legacyLastActorThingId = transfer.LastActorThingId;
                legacyLastInterventionTick = transfer.LastInterventionTick;
                legacyRuntimeImported = true;
            }
            result.Imported = true;
            result.ProposedOther = otherBrainwashing;
            result.ProposedFloating = cultivationFloating;
            result.ProposedSediment = cultivationSediment;
            result.ProposedTotal = Brainwashing;
            SyncCultivationPresentation(target);
            return result;
        }
    }

}
