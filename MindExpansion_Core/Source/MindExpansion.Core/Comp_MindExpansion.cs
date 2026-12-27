using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MindExpansion
{
    public class CompProperties_MindExpansion : CompProperties
    {
        public CompProperties_MindExpansion()
        {
            compClass = typeof(Comp_MindExpansion);
        }
    }

    public partial class Comp_MindExpansion : ThingComp
    {
        public const int LogLimit = 10;
        public const int GentleSoothingDurationTicks = 60000;
        public const int MaxExperienceFollowUps = 16;
        public const int MaxExperienceFollowUpDiagnostics = 32;
        public const int MaxExperienceFollowUpAttempts = 3;
        public const int ExperienceFollowUpRetryDelayTicks = 250;

        // Stage values of MindExpansionExperienceFollowUp.Stage.
        public const int FollowUpNotStarted = 0;
        public const int FollowUpMoodDone = 1;
        public const int FollowUpWitnessDone = 2;
        public const int FollowUpGuideDone = 3;
        public const int FollowUpComplete = 4;
        public const int FollowUpMoodUncertain = -1;
        public const int FollowUpExhausted = -2;

        private float shame;
        private float corruption;
        // R1: ordinary/legacy contribution. Floating and sediment are independent parts.
        private float otherBrainwashing;
        private bool lucidObserver;
        private bool abnormalActivity;
        private bool timersInitialized;
        private float shameTicks;
        private float slowTicks;
        private int ownedWaitJobId;
        private bool lastEffectiveLucid;
        private bool lucidBaselineInitialized;
        private bool observationInitialized;
        private bool observed;
        private List<string> recentLogs = new List<string>();
        private List<MindExpansionExperienceRecord> recentExperience =
            new List<MindExpansionExperienceRecord>();
        private List<MindExpansionDedupeRecord> recentDedupeKeys =
            new List<MindExpansionDedupeRecord>();
        private List<MindExpansionSocialImpression> socialImpressions =
            new List<MindExpansionSocialImpression>();
        private List<MindExpansionExperienceFollowUp> experienceFollowUps =
            new List<MindExpansionExperienceFollowUp>();
        private List<MindExpansionExperienceFollowUp> experienceFollowUpDiagnostics =
            new List<MindExpansionExperienceFollowUp>();
        private int experienceFollowUpOverflow;
        private int experienceFollowUpDiagnosticsDropped;
        private int experienceDayStamp = -1;
        private float shamePositiveToday;
        private float corruptionPositiveToday;
        private float brainwashingPositiveToday;

        public Pawn OwnerPawn
        {
            get { return parent as Pawn; }
        }

        public bool IsEligible
        {
            get { return MindExpansionEligibility.IsEligibleAdult(OwnerPawn); }
        }

        public bool IsActuallyAwake
        {
            get
            {
                Pawn pawn = OwnerPawn;
                return pawn != null
                    && IsEligible
                    && pawn.health != null
                    && pawn.health.capacities != null
                    && pawn.health.capacities.CanBeAwake;
            }
        }

        public float Shame
        {
            get { return IsEligible ? MindExpansionRules.SanitizeAxis(shame) : 0f; }
        }

        public float Corruption
        {
            get { return IsEligible ? MindExpansionRules.SanitizeAxis(corruption) : 0f; }
        }

        public float Brainwashing
        {
            get
            {
                return IsEligible
                    ? MindExpansionCultivationTuning.TotalBrainwashing(
                        otherBrainwashing,
                        cultivationFloating,
                        cultivationSediment)
                    : 0f;
            }
        }

        public CorruptionStage Stage
        {
            get { return MindExpansionRules.StageFor(Corruption); }
        }

        public MindExpansionTemperament Temperament
        {
            get { return MindExpansionTemperamentRules.GetTemperament(OwnerPawn); }
        }

        public bool IsLucidObserver
        {
            get
            {
                if (!IsEligible)
                {
                    return false;
                }

                return IsActuallyAwake
                    && (lucidObserver || ReadProvidesLucidObserver());
            }
        }

        public bool IsManualLucidObserver
        {
            get { return IsEligible && lucidObserver; }
        }

        public bool IsActionRestricted
        {
            get
            {
                if (!IsEligible)
                {
                    return false;
                }

                return lucidObserver || ReadRestrictsAutonomousActions();
            }
        }

        public string SymptomMonologueKey
        {
            get
            {
                if (!IsEligible)
                {
                    return null;
                }

                return ReadSymptomMonologueKey();
            }
        }

        public bool IsAbnormalActivityActive
        {
            get
            {
                if (!IsEligible)
                {
                    return false;
                }

                Pawn pawn = OwnerPawn;
                if (abnormalActivity || (pawn != null && pawn.InMentalState))
                {
                    return true;
                }

                return ReadProvidesAbnormalActivity();
            }
        }

        public bool IsGentleSoothingActive
        {
            get
            {
                Pawn pawn = OwnerPawn;
                if (pawn == null || !IsEligible)
                {
                    return false;
                }

                HediffDef def = GetGentleSoothingDef();
                return def != null && pawn.health.hediffSet.HasHediff(def, false);
            }
        }

        public IReadOnlyList<string> RecentLogs
        {
            get { return recentLogs; }
        }

        public IReadOnlyList<MindExpansionExperienceRecord> RecentExperiences
        {
            get
            {
                if (recentExperience == null)
                {
                    recentExperience = new List<MindExpansionExperienceRecord>();
                }

                return recentExperience;
            }
        }

        public int ActiveWitnessImpressionCount
        {
            get { return CountActiveImpressions(MindExpansionSocialRole.Witness); }
        }

        public int ActiveGuideImpressionCount
        {
            get { return CountActiveImpressions(MindExpansionSocialRole.Guide); }
        }

        /// <summary>Number of numerically settled experiences whose separated post-commit
        /// effects (mood / social impression) are still pending, uncertain or exhausted.</summary>
        public int PendingExperienceFollowUpCount
        {
            get
            {
                return ActiveExperienceFollowUpCount + ExperienceFollowUpDiagnosticCount;
            }
        }

        /// <summary>Auto-retryable follow-ups that still occupy the bounded active store.</summary>
        public int ActiveExperienceFollowUpCount
        {
            get
            {
                if (experienceFollowUps == null)
                {
                    return 0;
                }

                int count = 0;
                for (int i = 0; i < experienceFollowUps.Count; i++)
                {
                    MindExpansionExperienceFollowUp f = experienceFollowUps[i];
                    if (f != null && f.Stage != FollowUpComplete)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>Terminal (uncertain/exhausted/evicted-by-capacity) diagnostics. They
        /// never occupy the active retry store.</summary>
        public int ExperienceFollowUpDiagnosticCount
        {
            get { return experienceFollowUpDiagnostics != null ? experienceFollowUpDiagnostics.Count : 0; }
        }

        public int ExperienceFollowUpDiagnosticsDroppedCount
        {
            get { return experienceFollowUpDiagnosticsDropped; }
        }

        /// <summary>Count of follow-ups dropped because the bounded storage was full.</summary>
        public int ExperienceFollowUpOverflowCount
        {
            get { return experienceFollowUpOverflow; }
        }

        /// <summary>Compact diagnostic text for every unresolved follow-up (read-only).</summary>
        public string DescribeExperienceFollowUps()
        {
            StringBuilder sb = new StringBuilder();
            AppendFollowUpDescriptions(sb, experienceFollowUps);
            AppendFollowUpDescriptions(sb, experienceFollowUpDiagnostics);
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        private static void AppendFollowUpDescriptions(
            StringBuilder sb,
            List<MindExpansionExperienceFollowUp> list)
        {
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                MindExpansionExperienceFollowUp f = list[i];
                if (f == null)
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(";");
                }

                sb.Append("key=").Append(f.Key)
                    .Append(",stage=").Append(f.Stage)
                    .Append(",attempts=").Append(f.Attempts)
                    .Append(",tick=").Append(f.Tick)
                    .Append(",witness=").Append(f.NeedWitness ? f.WitnessThingId : -1)
                    .Append(",guide=").Append(f.NeedGuide ? f.GuideThingId : -1)
                    .Append(",error=").Append(f.LastError ?? string.Empty);
            }
        }

        public float AvoidanceUrge
        {
            get { return MindExpansionTendencies.AvoidanceUrge(this); }
        }

        public float CleaningUrge
        {
            get { return MindExpansionTendencies.CleaningUrge(this); }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            EnsureTimers();
            observationInitialized = false;
            InitializeCultivationActivation(respawningAfterLoad);
            ValidateEligibilityAndClear();
            InitializeLucidBaseline();
        }

        public override void PostExposeData()
        {
            Pawn pawn = OwnerPawn;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                NormalizeValues();
                if (pawn != null
                    && MindExpansionEligibility.IsEligibilityDataReady(pawn)
                    && !MindExpansionEligibility.IsEligibleAdult(pawn))
                {
                    ClearProtectedState();
                }
            }

            Scribe_Values.Look(ref shame, "ME_Shame", 0f);
            Scribe_Values.Look(ref corruption, "ME_Corruption", 0f);
            Scribe_Values.Look(ref otherBrainwashing, "ME_Brainwashing", 0f);
            Scribe_Values.Look(ref lucidObserver, "ME_LucidObserver", false);
            Scribe_Values.Look(ref abnormalActivity, "ME_AbnormalActivity", false);
            Scribe_Values.Look(ref timersInitialized, "ME_TimersInitialized", false);
            Scribe_Values.Look(ref shameTicks, "ME_ShameTicks", 0f);
            Scribe_Values.Look(ref slowTicks, "ME_SlowTicks", 0f);
            Scribe_Values.Look(ref ownedWaitJobId, "ME_OwnedWaitJobId", 0);
            Scribe_Collections.Look(ref recentLogs, "ME_RecentLogs", LookMode.Value);
            Scribe_Collections.Look(ref recentExperience, "ME_RecentExperience", LookMode.Deep);
            Scribe_Collections.Look(ref recentDedupeKeys, "ME_RecentDedupeKeys", LookMode.Deep);
            Scribe_Collections.Look(ref socialImpressions, "ME_SocialImpressions", LookMode.Deep);
            Scribe_Collections.Look(ref experienceFollowUps, "ME_ExperienceFollowUps", LookMode.Deep);
            Scribe_Collections.Look(ref experienceFollowUpDiagnostics, "ME_ExperienceFollowUpDiagnostics", LookMode.Deep);
            Scribe_Values.Look(ref experienceFollowUpOverflow, "ME_ExperienceFollowUpOverflow", 0);
            Scribe_Values.Look(ref experienceFollowUpDiagnosticsDropped, "ME_ExperienceFollowUpDiagnosticsDropped", 0);
            Scribe_Values.Look(ref experienceDayStamp, "ME_ExperienceDayStamp", -1);
            Scribe_Values.Look(ref shamePositiveToday, "ME_ShamePositiveToday", 0f);
            Scribe_Values.Look(ref corruptionPositiveToday, "ME_CorruptionPositiveToday", 0f);
            Scribe_Values.Look(ref brainwashingPositiveToday, "ME_BrainwashingPositiveToday", 0f);
            ExposeCultivationData();

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                NormalizeLoadedState();
                NormalizeCultivationAfterLoad();
            }
        }

        public override void CompTickInterval(int delta)
        {
            base.CompTickInterval(delta);

            Pawn pawn = OwnerPawn;
            if (pawn == null || delta <= 0)
            {
                return;
            }

            if (!IsEligible)
            {
                if (MindExpansionEligibility.IsEligibilityDataReady(pawn)
                    && (shame != 0f || corruption != 0f || otherBrainwashing != 0f || lucidObserver
                        || abnormalActivity || (recentLogs != null && recentLogs.Count > 0)
                        || (experienceFollowUps != null && experienceFollowUps.Count > 0)))
                {
                    ClearProtectedState();
                }

                return;
            }

            if (!pawn.Spawned || pawn.Map == null)
            {
                return;
            }

            EnsureTimers();

            ProcessExperienceFollowUps(NowTick());

            shameTicks += delta;
            if (shameTicks >= 60f)
            {
                int batches = (int)(shameTicks / 60f);
                float elapsed = batches * 60f;
                shameTicks -= elapsed;
                ApplyShameDecay(elapsed);
            }

            slowTicks += delta;
            if (slowTicks >= 250f)
            {
                int batches = (int)(slowTicks / 250f);
                float elapsed = batches * 250f;
                slowTicks -= elapsed;
                ApplySlowUpdate(elapsed);
            }
        }

        /// <summary>
        /// Cheap pending-follow-up pump. CompTickInterval already advances follow-ups on its
        /// own cadence; this override only makes the continuation independent of that
        /// cadence and is a no-op when there is nothing unresolved.
        /// </summary>
        public override void CompTick()
        {
            base.CompTick();
            if (experienceFollowUps == null || experienceFollowUps.Count == 0)
            {
                return;
            }

            Pawn pawn = OwnerPawn;
            if (pawn == null || !pawn.Spawned || pawn.Map == null || !IsEligible)
            {
                return;
            }

            ProcessExperienceFollowUps(NowTick());
        }

        public bool SetShame(float value)
        {
            return SetAxisInternal(MindExpansionAxis.Shame, value, true, true);
        }

        public bool SetCorruption(float value)
        {
            return SetAxisInternal(MindExpansionAxis.Corruption, value, true, true);
        }

        public bool SetBrainwashing(float value)
        {
            return SetBrainwashingAbsolute(value);
        }

        public bool AddShame(float delta)
        {
            return AddAxis(MindExpansionAxis.Shame, delta);
        }

        public bool AddCorruption(float delta)
        {
            return AddAxis(MindExpansionAxis.Corruption, delta);
        }

        public bool AddBrainwashing(float delta)
        {
            return AddAxis(MindExpansionAxis.Brainwashing, delta);
        }

        public bool ResetAxes()
        {
            if (!IsEligible)
            {
                return false;
            }

            float oldShame = Shame;
            float oldCorruption = Corruption;
            CorruptionStage oldStage = MindExpansionRules.StageFor(oldCorruption);

            shame = 0f;
            corruption = 0f;
            otherBrainwashing = 0f;
            ResetCultivationState();
            ClearCultivationEffectsAfterReset(OwnerPawn);

            if (oldShame != 0f)
            {
                MindExpansionEvents.RaiseShameChanged(OwnerPawn, oldShame, 0f);
            }

            CorruptionStage newStage = MindExpansionRules.StageFor(0f);
            if (oldStage != newStage)
            {
                MindExpansionEvents.RaiseStageChanged(OwnerPawn, oldStage, newStage);
            }

            AddLog("ME_Log_Reset");
            NotifyThoughtsDirty();
            return true;
        }

        public bool SetLucidObserver(bool enabled)
        {
            if (!IsEligible)
            {
                lucidObserver = false;
                return false;
            }

            SyncEffectiveLucid();
            if (lucidObserver == enabled)
            {
                return true;
            }

            lucidObserver = enabled;
            RefreshRestrictionState();

            AddLog(enabled ? "ME_Log_LucidOn" : "ME_Log_LucidOff");
            SyncEffectiveLucid();
            return true;
        }

        public bool ToggleLucidObserver()
        {
            return SetLucidObserver(!IsManualLucidObserver);
        }

        public void InitializeLucidBaseline()
        {
            lastEffectiveLucid = IsLucidObserver;
            lucidBaselineInitialized = true;
        }

        public void SyncEffectiveLucid()
        {
            if (!IsEligible)
            {
                return;
            }

            if (!lucidBaselineInitialized)
            {
                InitializeLucidBaseline();
                return;
            }

            bool effective = IsLucidObserver;
            if (effective == lastEffectiveLucid)
            {
                return;
            }

            lastEffectiveLucid = effective;
            MindExpansionEvents.RaiseLucidObserverToggled(OwnerPawn, effective);
        }

        public void RefreshRestrictionState()
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null || pawn.Dead || pawn.Downed || pawn.jobs == null || pawn.InMentalState)
            {
                return;
            }

            if (IsActionRestricted)
            {
                EnsureRestrictedIdle(pawn);
            }
            else
            {
                ReleaseRestrictedWait(pawn);
            }
        }

        public bool SetAbnormalActivity(bool active)
        {
            if (!IsEligible)
            {
                abnormalActivity = false;
                return false;
            }

            abnormalActivity = active;
            return true;
        }

        public bool ApplyGentleSoothing()
        {
            if (!IsEligible)
            {
                return false;
            }

            HediffDef def = GetGentleSoothingDef();
            Pawn pawn = OwnerPawn;
            if (def == null || pawn == null || pawn.health == null)
            {
                return false;
            }

            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (existing == null)
            {
                pawn.health.AddHediff(def);
            }
            else
            {
                HediffWithComps withComps = existing as HediffWithComps;
                HediffComp_Disappears disappears = withComps != null
                    ? withComps.GetComp<HediffComp_Disappears>()
                    : null;

                if (disappears != null)
                {
                    disappears.SetDuration(GentleSoothingDurationTicks);
                }
                else
                {
                    pawn.health.RemoveHediff(existing);
                    pawn.health.AddHediff(def);
                }
            }

            AddLog(
                "ME_Log_Soothing",
                MindExpansionText.Number(
                    GentleSoothingDurationTicks / (float)MindExpansionRules.TicksPerHour));
            NotifyThoughtsDirty();
            return true;
        }

        public bool ApplyHardProtocol()
        {
            return false;
        }

        public MindExpansionDiagnostics GetDiagnostics()
        {
            return MindExpansionApi.GetDiagnostics(OwnerPawn);
        }

        public static string FormatLogEntry(string entry)
        {
            if (string.IsNullOrEmpty(entry))
            {
                return string.Empty;
            }

            string[] parts = entry.Split('|');
            if (parts.Length == 1)
            {
                return MindExpansionText.T(parts[0]);
            }

            object[] args = new object[parts.Length - 1];
            for (int i = 1; i < parts.Length; i++)
            {
                args[i - 1] = parts[i];
            }

            return MindExpansionText.T(parts[0], args);
        }

        private static HediffDef GetGentleSoothingDef()
        {
            return DefDatabase<HediffDef>.GetNamedSilentFail(MindExpansionDefNames.GentleSoothingHediff);
        }

        private bool AddAxis(MindExpansionAxis axis, float delta)
        {
            if (!IsEligible || !MindExpansionRules.IsFinite(delta))
            {
                return false;
            }

            if (axis == MindExpansionAxis.Brainwashing)
            {
                return AddToOtherBrainwashing(delta);
            }

            float value = GetAxisValue(axis);
            if (delta > 0f)
            {
                delta *= MindExpansionTemperamentRules.GrowthMultiplier(Temperament, axis);
            }

            return SetAxisInternal(axis, value + delta, true, axis != MindExpansionAxis.Brainwashing);
        }

        private float GetAxisValue(MindExpansionAxis axis)
        {
            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return Shame;
                case MindExpansionAxis.Corruption:
                    return Corruption;
                case MindExpansionAxis.Brainwashing:
                    return Brainwashing;
                default:
                    return 0f;
            }
        }

        private bool SetAxisInternal(MindExpansionAxis axis, float value, bool log, bool notifyThoughts)
        {
            if (!IsEligible || !MindExpansionRules.IsFinite(value))
            {
                return false;
            }

            float clamped = Mathf.Clamp(value, MindExpansionRules.MinAxis, MindExpansionRules.MaxAxis);
            float oldValue = GetAxisValue(axis);
            if (oldValue == clamped)
            {
                return true;
            }

            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    shame = clamped;
                    break;
                case MindExpansionAxis.Corruption:
                    corruption = clamped;
                    break;
                case MindExpansionAxis.Brainwashing:
                    return SetBrainwashingAbsolute(clamped);
                default:
                    return false;
            }

            if (log)
            {
                AddLog(
                    LogKeyForAxis(axis),
                    MindExpansionText.Number(oldValue),
                    MindExpansionText.Number(clamped));
            }

            if (axis == MindExpansionAxis.Shame)
            {
                MindExpansionEvents.RaiseShameChanged(OwnerPawn, oldValue, clamped);
            }
            else if (axis == MindExpansionAxis.Corruption)
            {
                CorruptionStage oldStage = MindExpansionRules.StageFor(oldValue);
                CorruptionStage newStage = MindExpansionRules.StageFor(clamped);
                if (oldStage != newStage)
                {
                    MindExpansionEvents.RaiseStageChanged(OwnerPawn, oldStage, newStage);
                }
            }

            if (notifyThoughts)
            {
                NotifyThoughtsDirty();
            }

            return true;
        }

        private static string LogKeyForAxis(MindExpansionAxis axis)
        {
            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return "ME_Log_ShameChanged";
                case MindExpansionAxis.Corruption:
                    return "ME_Log_CorruptionChanged";
                case MindExpansionAxis.Brainwashing:
                    return "ME_Log_BrainwashingChanged";
                default:
                    return "ME_Log_Reset";
            }
        }

        private void EnsureTimers()
        {
            if (timersInitialized)
            {
                return;
            }

            timersInitialized = true;
            int id = parent != null ? parent.thingIDNumber : 0;
            shameTicks = -(id % 60);
            slowTicks = -(id % 250);
        }

        private void ApplyShameDecay(float elapsedTicks)
        {
            if (!observationInitialized || observed || IsAbnormalActivityActive || Shame <= 0f)
            {
                return;
            }

            float rate = MindExpansionMod.Settings.ShameDecayPerHour;
            if (rate <= 0f)
            {
                return;
            }

            float amount = rate * (elapsedTicks / MindExpansionRules.TicksPerHour);
            if (amount > 0f)
            {
                SetAxisInternal(MindExpansionAxis.Shame, Shame - amount, false, true);
            }
        }

        private void ApplySlowUpdate(float elapsedTicks)
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null)
            {
                return;
            }

            if (Shame > 0f)
            {
                observationInitialized = true;
                observed = IsObservedByOthers(pawn);
            }
            else
            {
                observationInitialized = false;
                observed = false;
            }

            if (!IsAbnormalActivityActive && Corruption > 0f)
            {
                float rate = MindExpansionMod.Settings.CorruptionDecayPerDay;
                if (rate > 0f)
                {
                    float amount = rate * (elapsedTicks / MindExpansionRules.TicksPerDay);
                    if (amount > 0f)
                    {
                        SetAxisInternal(MindExpansionAxis.Corruption, Corruption - amount, false, true);
                    }
                }
            }

            if (!IsGentleSoothingActive && Brainwashing > 0f)
            {
                float rate = MindExpansionMod.Settings.BrainwashingDecayPerDay;
                if (rate > 0f)
                {
                    float amount = rate * (elapsedTicks / MindExpansionRules.TicksPerDay);
                    if (amount > 0f)
                    {
                        DecayOtherBrainwashing(amount);
                    }
                }
            }

            ApplyCultivationSlowUpdate(elapsedTicks);
            SyncEffectiveLucid();
        }

        private static bool IsObservedByOthers(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null)
            {
                return false;
            }

            Map map = pawn.Map;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other == null || other == pawn || other.Dead || other.Downed)
                {
                    continue;
                }

                if (other.RaceProps == null || !other.RaceProps.Humanlike)
                {
                    continue;
                }

                if (other.needs != null && other.needs.rest != null && other.needs.rest.Resting)
                {
                    continue;
                }

                if (GenSight.LineOfSight(other.Position, pawn.Position, map, true))
                {
                    return true;
                }
            }

            return false;
        }

        private bool ReadProvidesLucidObserver()
        {
            Pawn pawn = OwnerPawn;
            if (!IsEligible || pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return false;
            }

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            if (hediffs == null)
            {
                return false;
            }

            for (int i = 0; i < hediffs.Count; i++)
            {
                IMindExpansionSymptom symptom = hediffs[i] as IMindExpansionSymptom;
                if (symptom == null)
                {
                    continue;
                }

                try
                {
                    if (symptom.ProvidesLucidObserver)
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    LogSymptomReadFailure(hediffs[i], "ProvidesLucidObserver", ex);
                }
            }

            return false;
        }

        private bool ReadRestrictsAutonomousActions()
        {
            Pawn pawn = OwnerPawn;
            if (!IsEligible || pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return false;
            }

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            if (hediffs == null)
            {
                return false;
            }

            for (int i = 0; i < hediffs.Count; i++)
            {
                IMindExpansionSymptom symptom = hediffs[i] as IMindExpansionSymptom;
                if (symptom == null)
                {
                    continue;
                }

                try
                {
                    if (symptom.RestrictsAutonomousActions)
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    LogSymptomReadFailure(hediffs[i], "RestrictsAutonomousActions", ex);
                }
            }

            return false;
        }

        private bool ReadProvidesAbnormalActivity()
        {
            Pawn pawn = OwnerPawn;
            if (!IsEligible || pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return false;
            }

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            if (hediffs == null)
            {
                return false;
            }

            for (int i = 0; i < hediffs.Count; i++)
            {
                IMindExpansionSymptom symptom = hediffs[i] as IMindExpansionSymptom;
                if (symptom == null)
                {
                    continue;
                }

                try
                {
                    if (symptom.ProvidesAbnormalActivity)
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    LogSymptomReadFailure(hediffs[i], "ProvidesAbnormalActivity", ex);
                }
            }

            return false;
        }

        private string ReadSymptomMonologueKey()
        {
            Pawn pawn = OwnerPawn;
            if (!IsEligible || pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return null;
            }

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            if (hediffs == null)
            {
                return null;
            }

            string bestKey = null;
            int bestPriority = int.MinValue;
            for (int i = 0; i < hediffs.Count; i++)
            {
                IMindExpansionSymptom symptom = hediffs[i] as IMindExpansionSymptom;
                if (symptom == null)
                {
                    continue;
                }

                int priority = 0;
                try
                {
                    priority = symptom.SymptomPriority;
                }
                catch (Exception ex)
                {
                    LogSymptomReadFailure(hediffs[i], "SymptomPriority", ex);
                }

                string key = null;
                try
                {
                    key = symptom.CurrentSituationMonologueKey;
                }
                catch (Exception ex)
                {
                    LogSymptomReadFailure(hediffs[i], "CurrentSituationMonologueKey", ex);
                }

                if (!string.IsNullOrEmpty(key)
                    && (string.IsNullOrEmpty(bestKey) || priority > bestPriority))
                {
                    bestKey = key;
                    bestPriority = priority;
                }
            }

            return bestKey;
        }

        private static void LogSymptomReadFailure(Hediff hediff, string member, Exception ex)
        {
            Log.ErrorOnce(
                MindExpansionText.T(
                    "ME_Log_SymptomFailed",
                    hediff.GetType().Name + "." + member,
                    ex.GetType().Name,
                    ex.Message),
                0x4D450003);
        }

        public MindExpansionSymptomFeedbackResult ApplySymptomFeedback(
            string sourceLabel,
            MindExpansionSymptomFeedbackKind kind,
            int previousSymptomStage,
            int currentSymptomStage,
            int priorExposureCount)
        {
            MindExpansionSymptomFeedbackResult result = new MindExpansionSymptomFeedbackResult
            {
                Applied = false,
                PreviousSymptomStage = previousSymptomStage,
                CurrentSymptomStage = currentSymptomStage,
                PriorExposureCount = Mathf.Max(0, priorExposureCount)
            };

            if (!IsEligible)
            {
                return result;
            }

            int currentStage = Mathf.Clamp(currentSymptomStage, 0, 3);
            if (kind == MindExpansionSymptomFeedbackKind.StageAdvance
                && currentStage <= previousSymptomStage)
            {
                return result;
            }

            int prior = Mathf.Max(0, priorExposureCount);
            CorruptionStage beforeStage = Stage;
            float shameBefore = Shame;
            float corruptionBefore = Corruption;

            float shameBase;
            float corruptionBase;
            SymptomFeedbackBases(kind, prior, currentStage, out shameBase, out corruptionBase);
            float shameRaw = shameBase
                * AcceptanceShameFactor(beforeStage)
                * MindExpansionTemperamentRules.GrowthMultiplier(
                    Temperament,
                    MindExpansionAxis.Shame);
            float corruptionRaw = corruptionBase
                * AcceptanceCorruptionFactor(beforeStage)
                * MindExpansionTemperamentRules.GrowthMultiplier(
                    Temperament,
                    MindExpansionAxis.Corruption);

            SetAxisInternal(MindExpansionAxis.Shame, shameBefore + shameRaw, false, true);
            SetAxisInternal(MindExpansionAxis.Corruption, corruptionBefore + corruptionRaw, false, true);

            result.Applied = true;
            result.AcceptanceStageBefore = beforeStage;
            result.AcceptanceStageAfter = Stage;
            result.ShameBefore = shameBefore;
            result.ShameAfter = Shame;
            result.CorruptionBefore = corruptionBefore;
            result.CorruptionAfter = Corruption;
            result.ShameDelta = result.ShameAfter - shameBefore;
            result.CorruptionDelta = result.CorruptionAfter - corruptionBefore;
            result.PreviousSymptomStage = previousSymptomStage;
            result.CurrentSymptomStage = currentStage;
            result.PriorExposureCount = prior;

            string source = sourceLabel ?? string.Empty;
            string reason = MindExpansionText.T(
                MindExpansionText.SymptomFeedbackKindKey(kind));
            string acceptanceBefore = MindExpansionText.T(
                MindExpansionText.StageKey(beforeStage));
            string shameLabel = MindExpansionText.T(
                MindExpansionText.AxisKey(MindExpansionAxis.Shame));
            string corruptionLabel = MindExpansionText.T(
                MindExpansionText.AxisKey(MindExpansionAxis.Corruption));
            AddLog(
                "ME_Log_SymptomFeedback",
                source,
                reason,
                acceptanceBefore,
                prior,
                shameLabel,
                MindExpansionText.Signed(result.ShameDelta),
                corruptionLabel,
                MindExpansionText.Signed(result.CorruptionDelta));

            return result;
        }

        private static void SymptomFeedbackBases(
            MindExpansionSymptomFeedbackKind kind,
            int priorExposureCount,
            int currentSymptomStage,
            out float shame,
            out float corruption)
        {
            switch (kind)
            {
                case MindExpansionSymptomFeedbackKind.RepeatContact:
                {
                    float familiarity = Mathf.Clamp01((priorExposureCount - 1) / 3f);
                    shame = 0.75f * (1f - 0.35f * familiarity);
                    corruption = 1.0f * (1f + 0.25f * familiarity);
                    return;
                }
                case MindExpansionSymptomFeedbackKind.StageAdvance:
                {
                    float stageScale = 1f + 0.05f * Mathf.Clamp(currentSymptomStage, 0, 3);
                    shame = 0.8f * stageScale;
                    corruption = 0.6f * stageScale;
                    if (priorExposureCount > 0)
                    {
                        shame *= 0.85f;
                        corruption *= 1.15f;
                    }

                    return;
                }
                default:
                    shame = 1.5f;
                    corruption = 0.75f;
                    return;
            }
        }

        private static float AcceptanceShameFactor(CorruptionStage stage)
        {
            switch (stage)
            {
                case CorruptionStage.Resistant:
                    return 1.15f;
                case CorruptionStage.Wavering:
                    return 1f;
                case CorruptionStage.Reckless:
                    return 0.85f;
                default:
                    return 0.70f;
            }
        }

        private static float AcceptanceCorruptionFactor(CorruptionStage stage)
        {
            switch (stage)
            {
                case CorruptionStage.Resistant:
                    return 0.75f;
                case CorruptionStage.Wavering:
                    return 1f;
                case CorruptionStage.Reckless:
                    return 1.20f;
                default:
                    return 1.35f;
            }
        }

        /// <summary>
        /// Clears the bounded experience history, dedupe registry, daily caps and short lived
        /// social impressions without touching the three axes. Intended for QA and debug
        /// tooling; normal play never needs to call it.
        /// </summary>
        public bool ResetExperienceHistory()
        {
            if (!IsEligible)
            {
                return false;
            }

            if (recentExperience == null)
            {
                recentExperience = new List<MindExpansionExperienceRecord>();
            }
            else
            {
                recentExperience.Clear();
            }

            if (recentDedupeKeys == null)
            {
                recentDedupeKeys = new List<MindExpansionDedupeRecord>();
            }
            else
            {
                recentDedupeKeys.Clear();
            }

            if (socialImpressions == null)
            {
                socialImpressions = new List<MindExpansionSocialImpression>();
            }
            else
            {
                socialImpressions.Clear();
            }

            if (experienceFollowUps == null)
            {
                experienceFollowUps = new List<MindExpansionExperienceFollowUp>();
            }
            else
            {
                experienceFollowUps.Clear();
            }

            if (experienceFollowUpDiagnostics == null)
            {
                experienceFollowUpDiagnostics = new List<MindExpansionExperienceFollowUp>();
            }
            else
            {
                experienceFollowUpDiagnostics.Clear();
            }

            experienceFollowUpOverflow = 0;
            experienceFollowUpDiagnosticsDropped = 0;

            experienceDayStamp = -1;
            shamePositiveToday = 0f;
            corruptionPositiveToday = 0f;
            brainwashingPositiveToday = 0f;
            return true;
        }

        public bool HasActiveSocialImpression(Pawn other, MindExpansionSocialRole role, int nowTick)
        {
            if (other == null || other == OwnerPawn)
            {
                return false;
            }

            return HasActiveImpressionInternal(other.thingIDNumber, role, nowTick);
        }

        public bool HasActiveSocialImpression(Pawn other, MindExpansionSocialRole role)
        {
            return HasActiveSocialImpression(other, role, NowTick());
        }

        /// <summary>
        /// Unified, side effect free (for repeated dedupe keys) experience settlement entry.
        /// All three deltas are computed from the pre-event state, committed once through
        /// SetAxisInternal (no AddAxis multiplier), then one readable log, one time limited
        /// memory thought and bounded, TTL social impressions are recorded.
        /// </summary>
        public MindExpansionExperienceResult RecordExperience(MindExpansionExperienceRequest req)
        {
            MindExpansionExperienceResult result = new MindExpansionExperienceResult
            {
                ShameBefore = Shame,
                CorruptionBefore = Corruption,
                BrainwashingBefore = Brainwashing,
                AcceptanceStageBefore = Stage,
                ReasonKey = req != null ? req.ReasonKey : null
            };

            if (!IsEligible)
            {
                result.Rejected = true;
                FillExperienceAfter(ref result);
                return result;
            }

            bool useMixedShares;
            float intensity;
            float appliedPublicShare;
            float appliedPrivateShare;
            if (!MindExpansionExperienceRules.TryValidateAndScaleExperienceShares(
                req,
                out useMixedShares,
                out intensity,
                out appliedPublicShare,
                out appliedPrivateShare))
            {
                result.Rejected = true;
                FillExperienceAfter(ref result);
                return result;
            }

            int now = NowTick();
            PruneExperienceState(now);

            string sourceId = string.IsNullOrEmpty(req.SourceId)
                ? "me.kind." + req.ExperienceKind
                : req.SourceId.Trim();
            string dedupeKey = string.IsNullOrEmpty(req.DedupeKey)
                ? null
                : req.DedupeKey.Trim();
            result.IntensityApplied = intensity;
            result.MixedSharesApplied = useMixedShares;
            result.PublicShareApplied = appliedPublicShare;
            result.PrivateShareApplied = appliedPrivateShare;

            if (dedupeKey != null && HasActiveDedupe(dedupeKey, now))
            {
                result.DuplicateSkipped = true;
                result.FollowUpPending = HasUnresolvedFollowUp(dedupeKey);
                FillExperienceAfter(ref result);
                return result;
            }

            Pawn owner = OwnerPawn;
            Pawn partner = req.PartnerOrGuidePawn;
            if (partner == owner)
            {
                partner = null;
            }

            Pawn witness = req.WitnessPawn;
            if (witness == owner)
            {
                witness = null;
            }

            bool knownGuide = partner != null
                && HasActiveImpressionInternal(
                    partner.thingIDNumber,
                    MindExpansionSocialRole.Guide,
                    now);
            bool explicitEvidence = !useMixedShares
                && (req.HasCognitiveGuidanceEvidence
                    || req.ExperienceKind == MindExpansionExperienceKind.GuidedCognitive);
            bool guidance = explicitEvidence || knownGuide;
            float guidanceStrength = explicitEvidence ? 1f : (knownGuide ? 0.60f : 0f);

            bool hasPartner = partner != null;
            float opinion = 0f;
            bool isLover = false;
            if (hasPartner)
            {
                try
                {
                    if (owner.relations != null)
                    {
                        opinion = owner.relations.OpinionOf(partner);
                    }

                    isLover = LovePartnerRelationUtility.LovePartnerRelationExists(owner, partner);
                }
                catch
                {
                    opinion = 0f;
                    isLover = false;
                }
            }

            int priorCount = CountRecentSameSource(sourceId, now);
            bool isPublic = useMixedShares
                ? appliedPublicShare > 0f
                : (req.IsPublicOrWitnessed
                    || req.ExperienceKind == MindExpansionExperienceKind.PublicExposure);

            float shameBefore = Shame;
            float corruptionBefore = Corruption;
            float brainwashingBefore = Brainwashing;
            float rawShame;
            float rawCorruption;
            float rawBrainwashing;
            if (useMixedShares)
            {
                MindExpansionExperienceRules.ComputeMixedRawDeltas(
                    appliedPublicShare,
                    appliedPrivateShare,
                    guidance,
                    guidanceStrength,
                    shameBefore,
                    corruptionBefore,
                    brainwashingBefore,
                    priorCount,
                    Temperament,
                    out rawShame,
                    out rawCorruption,
                    out rawBrainwashing);
            }
            else
            {
                MindExpansionExperienceRules.ComputeRawDeltas(
                    req.ExperienceKind,
                    intensity,
                    isPublic,
                    guidance,
                    guidanceStrength,
                    hasPartner,
                    opinion,
                    isLover,
                    shameBefore,
                    corruptionBefore,
                    brainwashingBefore,
                    priorCount,
                    Temperament,
                    out rawShame,
                    out rawCorruption,
                    out rawBrainwashing);
            }

            int day = now >= 0 ? now / MindExpansionRules.TicksPerDay : 0;
            bool dayChanged = experienceDayStamp != day;
            int previousDayStamp = experienceDayStamp;
            float previousShamePositiveToday = shamePositiveToday;
            float previousCorruptionPositiveToday = corruptionPositiveToday;
            float previousBrainwashingPositiveToday = brainwashingPositiveToday;
            float baseShameToday = dayChanged ? 0f : shamePositiveToday;
            float baseCorruptionToday = dayChanged ? 0f : corruptionPositiveToday;
            float baseBrainwashingToday = dayChanged ? 0f : brainwashingPositiveToday;

            bool dailyCapReached = false;
            float shameDelta = ApplyDailyPositiveCap(
                rawShame,
                MindExpansionExperienceRules.DailyCapShame - baseShameToday,
                ref dailyCapReached);
            float corruptionDelta = ApplyDailyPositiveCap(
                rawCorruption,
                MindExpansionExperienceRules.DailyCapCorruption - baseCorruptionToday,
                ref dailyCapReached);
            float brainwashingDelta = ApplyDailyPositiveCap(
                rawBrainwashing,
                MindExpansionExperienceRules.DailyCapBrainwashing - baseBrainwashingToday,
                ref dailyCapReached);

            // ---- fallible pure computation before the first numeric write ----
            float shameTarget = Mathf.Clamp(
                shameBefore + shameDelta, MindExpansionRules.MinAxis, MindExpansionRules.MaxAxis);
            float corruptionTarget = Mathf.Clamp(
                corruptionBefore + corruptionDelta, MindExpansionRules.MinAxis, MindExpansionRules.MaxAxis);
            float otherBrainwashingBefore = otherBrainwashing;
            float otherBrainwashingTarget = Mathf.Clamp(
                otherBrainwashingBefore + brainwashingDelta,
                MindExpansionRules.MinAxis,
                MindExpansionRules.MaxAxis);
            float brainwashingTarget = MindExpansionCultivationTuning.TotalBrainwashing(
                otherBrainwashingTarget,
                cultivationFloating,
                cultivationSediment);

            float actualShame = shameTarget - shameBefore;
            float actualCorruption = corruptionTarget - corruptionBefore;
            float actualBrainwashing = brainwashingTarget - brainwashingBefore;
            float appliedOtherBrainwashing = otherBrainwashingTarget - otherBrainwashingBefore;

            float nextShamePositiveToday = baseShameToday + (actualShame > 0f ? actualShame : 0f);
            float nextCorruptionPositiveToday = baseCorruptionToday + (actualCorruption > 0f ? actualCorruption : 0f);
            float nextBrainwashingPositiveToday = baseBrainwashingToday
                + (appliedOtherBrainwashing > 0f ? appliedOtherBrainwashing : 0f);

            int memoryStage = 0;
            string thoughtDefName = MindExpansionExperienceRules.SelectMemoryDefName(
                req,
                isPublic,
                guidance,
                shameBefore,
                corruptionBefore,
                brainwashingBefore,
                actualShame,
                out memoryStage);

            // Preallocate everything that the numeric transaction adds so no allocation
            // can happen between the first write and the last one.
            MindExpansionExperienceRecord experienceRecord = new MindExpansionExperienceRecord
            {
                Tick = now,
                SourceId = sourceId,
                Kind = req.ExperienceKind,
                ShameDelta = actualShame,
                CorruptionDelta = actualCorruption,
                BrainwashingDelta = actualBrainwashing,
                Guided = guidance
            };
            MindExpansionDedupeRecord dedupeRecord = null;
            if (dedupeKey != null)
            {
                dedupeRecord = new MindExpansionDedupeRecord
                {
                    Key = dedupeKey,
                    Tick = now
                };
            }

            bool needWitness = isPublic && witness != null
                && witness.thingIDNumber != owner.thingIDNumber;
            bool needGuide = explicitEvidence && partner != null
                && partner.thingIDNumber != owner.thingIDNumber;
            MindExpansionExperienceFollowUp followUp = new MindExpansionExperienceFollowUp
            {
                Key = dedupeKey != null
                    ? dedupeKey
                    : sourceId + "|" + now.ToString(CultureInfo.InvariantCulture)
                        + "|" + (recentExperience != null ? recentExperience.Count : 0),
                Tick = now,
                SourceId = sourceId,
                ThoughtDefName = thoughtDefName ?? string.Empty,
                MemoryStage = memoryStage,
                LogReason = ResolveExperienceReason(req),
                ActualShame = actualShame,
                ActualCorruption = actualCorruption,
                ActualBrainwashing = actualBrainwashing,
                NeedWitness = needWitness,
                WitnessThingId = needWitness ? witness.thingIDNumber : -1,
                NeedGuide = needGuide,
                GuideThingId = needGuide ? partner.thingIDNumber : -1,
                Stage = FollowUpNotStarted
            };

            if (recentExperience == null)
            {
                recentExperience = new List<MindExpansionExperienceRecord>();
            }

            if (recentDedupeKeys == null)
            {
                recentDedupeKeys = new List<MindExpansionDedupeRecord>();
            }

            if (experienceFollowUps == null)
            {
                experienceFollowUps = new List<MindExpansionExperienceFollowUp>();
            }

            // Housekeeping before the write segment: completed entries are removed at once
            // and terminal (negative stage) entries go to the separate bounded diagnostic
            // store, so neither same-tick consecutive settlements nor old terminal entries
            // can fill the active retry store.
            CompactExperienceFollowUps();

            // ---- short side-effect-free numeric write segment ----
            // Axes, day stamp, positive daily quota, the experience record, the dedupe
            // key and the follow-up stage record are committed together. Every write
            // below is a plain field assignment or list add; the catch block restores
            // the exact pre-call values without calling any fallible external API.
            bool recordAdded = false;
            bool dedupeAdded = false;
            bool followUpAdded = false;
            try
            {
                experienceDayStamp = day;
                shamePositiveToday = nextShamePositiveToday;
                corruptionPositiveToday = nextCorruptionPositiveToday;
                brainwashingPositiveToday = nextBrainwashingPositiveToday;
                shame = shameTarget;
                corruption = corruptionTarget;
                otherBrainwashing = otherBrainwashingTarget;

                recentExperience.Add(experienceRecord);
                recordAdded = true;
                if (dedupeRecord != null)
                {
                    recentDedupeKeys.Add(dedupeRecord);
                    dedupeAdded = true;
                }

                experienceFollowUps.Add(followUp);
                followUpAdded = true;
            }
            catch
            {
                shame = shameBefore;
                corruption = corruptionBefore;
                otherBrainwashing = otherBrainwashingBefore;
                experienceDayStamp = previousDayStamp;
                shamePositiveToday = previousShamePositiveToday;
                corruptionPositiveToday = previousCorruptionPositiveToday;
                brainwashingPositiveToday = previousBrainwashingPositiveToday;
                if (recordAdded && recentExperience.Count > 0)
                {
                    recentExperience.RemoveAt(recentExperience.Count - 1);
                }

                if (dedupeAdded && recentDedupeKeys.Count > 0)
                {
                    recentDedupeKeys.RemoveAt(recentDedupeKeys.Count - 1);
                }

                if (followUpAdded && experienceFollowUps.Count > 0)
                {
                    experienceFollowUps.RemoveAt(experienceFollowUps.Count - 1);
                }

                throw;
            }

            // ---- committed: public notifications (handlers are isolated) ----
            if (actualShame != 0f)
            {
                MindExpansionEvents.RaiseShameChanged(owner, shameBefore, shameTarget);
            }

            if (actualCorruption != 0f)
            {
                CorruptionStage oldStage = MindExpansionRules.StageFor(corruptionBefore);
                CorruptionStage newStage = MindExpansionRules.StageFor(corruptionTarget);
                if (oldStage != newStage)
                {
                    MindExpansionEvents.RaiseStageChanged(owner, oldStage, newStage);
                }
            }

            result.Applied = true;
            result.NumericallyCommitted = true;
            result.DailyCapReached = dailyCapReached;
            result.GuidanceEstablished = guidance;
            result.GuideRelationUsed = knownGuide;
            result.PriorSameSourceCount = priorCount;

            // Non-essential post-commit housekeeping / readable log. These are separated
            // from the numeric segment and never cause the settlement to be replayed.
            try
            {
                PruneExperienceState(now);
                NotifyThoughtsDirty();
                AddLog(
                    "ME_Log_Experience",
                    followUp.LogReason,
                    MindExpansionText.Signed(actualShame),
                    MindExpansionText.Signed(actualCorruption),
                    MindExpansionText.Signed(actualBrainwashing));
            }
            catch (Exception housekeepingError)
            {
                Log.Warning("[ME] Experience post-commit housekeeping failed (numeric settlement kept): "
                    + ShortError(housekeepingError));
            }

            // ---- separated side effects (mood grant, Core social impressions) ----
            try
            {
                ProcessExperienceFollowUpEntry(followUp, now);
            }
            finally
            {
                if (followUp.Stage == FollowUpComplete)
                {
                    experienceFollowUps.Remove(followUp);
                }
                else if (followUp.Stage < 0)
                {
                    MoveFollowUpToDiagnostics(followUp);
                }

                // Capacity handling happens AFTER the synchronous follow-up attempt: a new
                // follow-up that just completed (and was removed above) never triggers an
                // eviction. Only when the active store is STILL over capacity is the oldest
                // retryable record demoted to the bounded diagnostic store (state kept,
                // lastError records the reason, counter/log incremented); the new
                // settlement's state is always persisted, never silently dropped.
                while (experienceFollowUps.Count > MaxExperienceFollowUps)
                {
                    MindExpansionExperienceFollowUp demoted = experienceFollowUps[0];
                    if (demoted != null && !ReferenceEquals(demoted, followUp))
                    {
                        demoted.LastError = "demotedByCapacity:" + (demoted.LastError ?? "pending");
                        if (demoted.Stage >= 0)
                        {
                            demoted.Stage = FollowUpExhausted;
                        }
                    }

                    MoveFollowUpToDiagnostics(demoted);
                    experienceFollowUpOverflow++;
                    Log.Warning("[ME] Experience follow-up active store full after synchronous attempt; oldest entry demoted to bounded diagnostics "
                        + "(state kept, overflow=" + experienceFollowUpOverflow + ").");
                }
            }

            result.ThoughtDefName = IsMoodDelivered(followUp) && !string.IsNullOrEmpty(followUp.DeliveredThought)
                ? followUp.DeliveredThought : null;
            result.FollowUpPending = followUp.Stage != FollowUpComplete;

            FillExperienceAfter(ref result);
            return result;
        }

        private bool HasUnresolvedFollowUp(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (experienceFollowUps != null)
            {
                for (int i = 0; i < experienceFollowUps.Count; i++)
                {
                    MindExpansionExperienceFollowUp f = experienceFollowUps[i];
                    if (f != null && f.Stage != FollowUpComplete
                        && string.Equals(f.Key, key, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            if (experienceFollowUpDiagnostics != null)
            {
                for (int i = 0; i < experienceFollowUpDiagnostics.Count; i++)
                {
                    MindExpansionExperienceFollowUp f = experienceFollowUpDiagnostics[i];
                    if (f != null && string.Equals(f.Key, key, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsMoodDelivered(MindExpansionExperienceFollowUp f)
        {
            return f != null && (f.Stage == FollowUpMoodDone
                || f.Stage == FollowUpWitnessDone
                || f.Stage == FollowUpGuideDone
                || f.Stage == FollowUpComplete);
        }

        private static string ShortError(Exception ex)
        {
            string message = ex != null ? ex.Message : string.Empty;
            if (message != null && message.Length > 140)
            {
                message = message.Substring(0, 140);
            }

            return (ex != null ? ex.GetType().Name : "Exception") + ":" + message;
        }

        /// <summary>
        /// Advances every persisted post-commit follow-up. Called from the tick path only,
        /// never from PostExposeData. Stage 0 (no side effect attempted yet) and the
        /// idempotent impression stages may be retried a bounded number of times; a mood
        /// outcome that is uncertain is held as unresolved and never replayed.
        /// </summary>
        private void ProcessExperienceFollowUps(int now)
        {
            CompactExperienceFollowUps();
            if (experienceFollowUps.Count == 0)
            {
                return;
            }

            for (int i = 0; i < experienceFollowUps.Count; )
            {
                MindExpansionExperienceFollowUp f = experienceFollowUps[i];
                if (f == null)
                {
                    experienceFollowUps.RemoveAt(i);
                    continue;
                }

                if (f.Stage == FollowUpComplete)
                {
                    experienceFollowUps.RemoveAt(i);
                    continue;
                }

                if (f.Stage < 0)
                {
                    MoveFollowUpToDiagnostics(f);
                    continue;
                }

                if (f.Stage > FollowUpComplete)
                {
                    f.Stage = FollowUpExhausted;
                    f.LastError = "invalidStageOnLoad";
                    MoveFollowUpToDiagnostics(f);
                    continue;
                }

                if (f.LastFailureTick >= 0
                    && now - f.LastFailureTick < ExperienceFollowUpRetryDelayTicks)
                {
                    i++;
                    continue;
                }

                if (f.Attempts >= MaxExperienceFollowUpAttempts)
                {
                    f.Stage = FollowUpExhausted;
                    if (string.IsNullOrEmpty(f.LastError))
                    {
                        f.LastError = "retry-budget-exhausted";
                    }

                    Log.Warning("[ME] Experience follow-up retry budget exhausted for "
                        + f.Key + "; kept as unresolved diagnostic, numeric settlement not replayed.");
                    MoveFollowUpToDiagnostics(f);
                    continue;
                }

                try
                {
                    ProcessExperienceFollowUpEntry(f, now);
                }
                catch (Exception entryEx)
                {
                    // A throwing follow-up entry must never block the rest of the tick queue
                    // or escape into RimWorld's tick loop. Bound it and continue with the next.
                    f.Attempts++;
                    f.LastFailureTick = now;
                    f.LastError = "entry:" + ShortError(entryEx);
                    if (f.Attempts >= MaxExperienceFollowUpAttempts)
                    {
                        f.Stage = FollowUpExhausted;
                        Log.Warning("[ME] Experience follow-up entry kept throwing; moved to bounded diagnostics: key="
                            + f.Key + " error=" + f.LastError);
                        MoveFollowUpToDiagnostics(f);
                        continue;
                    }

                    Log.Warning("[ME] Experience follow-up entry threw (attempt " + f.Attempts + "/"
                        + MaxExperienceFollowUpAttempts + "); will retry after delay, other entries continue: "
                        + f.LastError);
                    i++;
                    continue;
                }

                if (f.Stage == FollowUpComplete)
                {
                    experienceFollowUps.Remove(f);
                    continue;
                }

                if (f.Stage < 0)
                {
                    MoveFollowUpToDiagnostics(f);
                    continue;
                }

                i++;
            }
        }

        /// <summary>
        /// Keeps the active retry store limited to retryable entries only: completed entries
        /// are dropped at once and terminal (negative stage) entries are moved to the
        /// separate bounded diagnostic store so they never permanently occupy active slots.
        /// </summary>
        private void CompactExperienceFollowUps()
        {
            if (experienceFollowUps == null)
            {
                experienceFollowUps = new List<MindExpansionExperienceFollowUp>();
            }

            if (experienceFollowUpDiagnostics == null)
            {
                experienceFollowUpDiagnostics = new List<MindExpansionExperienceFollowUp>();
            }

            for (int i = experienceFollowUps.Count - 1; i >= 0; i--)
            {
                MindExpansionExperienceFollowUp f = experienceFollowUps[i];
                if (f == null || f.Stage == FollowUpComplete)
                {
                    experienceFollowUps.RemoveAt(i);
                    continue;
                }

                if (f.Stage > FollowUpComplete)
                {
                    f.Stage = FollowUpExhausted;
                    f.LastError = "invalidStageOnLoad";
                    experienceFollowUps.RemoveAt(i);
                    AddFollowUpDiagnostic(f);
                    continue;
                }

                if (f.Stage < 0)
                {
                    experienceFollowUps.RemoveAt(i);
                    AddFollowUpDiagnostic(f);
                }
            }

            for (int i = experienceFollowUpDiagnostics.Count - 1; i >= 0; i--)
            {
                if (experienceFollowUpDiagnostics[i] == null)
                {
                    experienceFollowUpDiagnostics.RemoveAt(i);
                }
            }

            TrimFollowUpDiagnostics();
        }

        private void MoveFollowUpToDiagnostics(MindExpansionExperienceFollowUp f)
        {
            if (experienceFollowUps != null && f != null)
            {
                experienceFollowUps.Remove(f);
            }

            AddFollowUpDiagnostic(f);
        }

        private void AddFollowUpDiagnostic(MindExpansionExperienceFollowUp f)
        {
            if (f == null)
            {
                return;
            }

            if (experienceFollowUpDiagnostics == null)
            {
                experienceFollowUpDiagnostics = new List<MindExpansionExperienceFollowUp>();
            }

            for (int i = 0; i < experienceFollowUpDiagnostics.Count; i++)
            {
                if (ReferenceEquals(experienceFollowUpDiagnostics[i], f))
                {
                    return;
                }
            }

            experienceFollowUpDiagnostics.Add(f);
            TrimFollowUpDiagnostics();
        }

        private void TrimFollowUpDiagnostics()
        {
            if (experienceFollowUpDiagnostics == null)
            {
                return;
            }

            if (experienceFollowUpDiagnostics.Count > MaxExperienceFollowUpDiagnostics)
            {
                int drop = experienceFollowUpDiagnostics.Count - MaxExperienceFollowUpDiagnostics;
                experienceFollowUpDiagnostics.RemoveRange(0, drop);
                experienceFollowUpDiagnosticsDropped += drop;
                Log.Warning("[ME] Experience follow-up diagnostic store full; dropped " + drop
                    + " oldest diagnostic record(s); totalDropped=" + experienceFollowUpDiagnosticsDropped);
            }
        }

        /// <summary>
        /// Runs the separated, stage-checked post-commit effects for one follow-up record.
        /// Never writes axes, daily quota, experience history or dedupe keys.
        /// </summary>
        private void ProcessExperienceFollowUpEntry(MindExpansionExperienceFollowUp f, int now)
        {
            if (f == null || f.Stage == FollowUpComplete || f.Stage < 0)
            {
                return;
            }

            f.Attempts++;
            f.LastAttemptTick = now;

            if (f.Stage == FollowUpNotStarted)
            {
                string granted;
                try
                {
                    granted = GrantExperienceMemory(f.ThoughtDefName, f.MemoryStage);
                }
                catch (Exception ex)
                {
                    // The mood side effect may have partially happened before throwing.
                    // Persist the unresolved state and never blindly replay it.
                    f.Stage = FollowUpMoodUncertain;
                    f.LastFailureTick = now;
                    f.LastError = "mood:" + ShortError(ex);
                    Log.Error("[ME] Experience mood follow-up unresolved (numeric settlement already committed, not replayed): "
                        + f.LastError);
                    return;
                }

                f.DeliveredThought = granted ?? string.Empty;
                f.Stage = FollowUpMoodDone;
                f.LastError = string.Empty;
            }

            if (f.Stage == FollowUpMoodDone)
            {
                if (!f.NeedWitness)
                {
                    f.Stage = FollowUpWitnessDone;
                }
                else
                {
                    try
                    {
                        UpsertSocialImpression(f.WitnessThingId, MindExpansionSocialRole.Witness, f.Tick);
                        f.Stage = FollowUpWitnessDone;
                    }
                    catch (Exception ex)
                    {
                        f.LastFailureTick = now;
                        f.LastError = "witness:" + ShortError(ex);
                        Log.Warning("[ME] Experience witness impression follow-up failed (will retry within budget): "
                            + f.LastError);
                        return;
                    }
                }
            }

            if (f.Stage == FollowUpWitnessDone)
            {
                if (!f.NeedGuide)
                {
                    f.Stage = FollowUpGuideDone;
                }
                else
                {
                    try
                    {
                        UpsertSocialImpression(f.GuideThingId, MindExpansionSocialRole.Guide, f.Tick);
                        f.Stage = FollowUpGuideDone;
                    }
                    catch (Exception ex)
                    {
                        f.LastFailureTick = now;
                        f.LastError = "guide:" + ShortError(ex);
                        Log.Warning("[ME] Experience guide impression follow-up failed (will retry within budget): "
                            + f.LastError);
                        return;
                    }
                }
            }

            if (f.Stage == FollowUpGuideDone)
            {
                f.Stage = FollowUpComplete;
                f.LastError = string.Empty;
                f.LastFailureTick = -1;
            }
        }

        private void FillExperienceAfter(ref MindExpansionExperienceResult result)
        {
            result.ShameAfter = Shame;
            result.CorruptionAfter = Corruption;
            result.BrainwashingAfter = Brainwashing;
            result.ShameDelta = result.ShameAfter - result.ShameBefore;
            result.CorruptionDelta = result.CorruptionAfter - result.CorruptionBefore;
            result.BrainwashingDelta = result.BrainwashingAfter - result.BrainwashingBefore;
            result.AcceptanceStageAfter = Stage;
        }

        private string GrantExperienceMemory(string defName, int stage)
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null
                || pawn.needs == null
                || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null
                || pawn.needs.mood.thoughts.memories == null)
            {
                return null;
            }

            ThoughtDef def = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
            if (def == null)
            {
                return null;
            }

            MemoryThoughtHandler memories = pawn.needs.mood.thoughts.memories;
            if (stage < 0 || stage >= def.stages.Count)
            {
                stage = 0;
            }

            Thought_Memory memory = ThoughtMaker.MakeThought(def) as Thought_Memory;
            if (memory == null)
            {
                memories.TryGainMemory(def, null);
                return defName;
            }

            if (def.stages.Count > 1)
            {
                memory.SetForcedStage(stage);
            }

            memories.TryGainMemory(memory, null);

            if (def.stages.Count > 1 && memories.Memories != null)
            {
                // TryGainMemory may renew an existing stacked memory instead of adding the
                // new instance; keep the group on the most recent psychological stage.
                List<Thought_Memory> list = memories.Memories;
                for (int i = 0; i < list.Count; i++)
                {
                    Thought_Memory existing = list[i];
                    if (existing != null && existing.def == def)
                    {
                        existing.SetForcedStage(stage);
                    }
                }
            }

            return defName;
        }

        private static string ResolveExperienceReason(MindExpansionExperienceRequest req)
        {
            string key = req != null ? req.ReasonKey : null;
            if (!string.IsNullOrEmpty(key) && Translator.CanTranslate(key))
            {
                return Translator.Translate(key).ToString();
            }

            MindExpansionExperienceKind kind = req != null
                ? req.ExperienceKind
                : MindExpansionExperienceKind.ExternalStructured;
            string kindKey = MindExpansionText.ExperienceKindKey(kind);
            if (Translator.CanTranslate(kindKey))
            {
                return Translator.Translate(kindKey).ToString();
            }

            return kind.ToString();
        }

        private static int NowTick()
        {
            try
            {
                TickManager tickManager = Find.TickManager;
                return tickManager != null ? tickManager.TicksGame : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static float ApplyDailyPositiveCap(float delta, float remaining, ref bool capped)
        {
            if (delta <= 0f)
            {
                return delta;
            }

            if (remaining <= 0f)
            {
                capped = true;
                return 0f;
            }

            if (delta > remaining)
            {
                capped = true;
                return remaining;
            }

            return delta;
        }

        private int CountActiveImpressions(MindExpansionSocialRole role)
        {
            if (socialImpressions == null)
            {
                return 0;
            }

            int now = NowTick();
            int count = 0;
            for (int i = 0; i < socialImpressions.Count; i++)
            {
                MindExpansionSocialImpression impression = socialImpressions[i];
                if (impression != null && impression.Role == role && impression.ExpiresTick > now)
                {
                    count++;
                }
            }

            return count;
        }

        private bool HasActiveImpressionInternal(
            int otherThingId,
            MindExpansionSocialRole role,
            int now)
        {
            if (socialImpressions == null)
            {
                return false;
            }

            for (int i = 0; i < socialImpressions.Count; i++)
            {
                MindExpansionSocialImpression impression = socialImpressions[i];
                if (impression != null
                    && impression.OtherThingId == otherThingId
                    && impression.Role == role
                    && impression.ExpiresTick > now)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasActiveDedupe(string dedupeKey, int now)
        {
            if (recentDedupeKeys == null)
            {
                return false;
            }

            for (int i = 0; i < recentDedupeKeys.Count; i++)
            {
                MindExpansionDedupeRecord record = recentDedupeKeys[i];
                if (record != null
                    && record.Key == dedupeKey
                    && (long)now - record.Tick <= MindExpansionExperienceRules.DedupeTtlTicks)
                {
                    return true;
                }
            }

            return false;
        }

        private int CountRecentSameSource(string sourceId, int now)
        {
            if (recentExperience == null || string.IsNullOrEmpty(sourceId))
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < recentExperience.Count; i++)
            {
                MindExpansionExperienceRecord record = recentExperience[i];
                if (record != null
                    && record.SourceId == sourceId
                    && record.Tick <= now
                    && (long)now - record.Tick <= MindExpansionExperienceRules.SameSourceWindowTicks)
                {
                    count++;
                }
            }

            return count;
        }

        private void UpsertSocialImpression(
            int otherThingId,
            MindExpansionSocialRole role,
            int now)
        {
            if (otherThingId <= 0 || otherThingId == (parent != null ? parent.thingIDNumber : 0))
            {
                return;
            }

            if (socialImpressions == null)
            {
                socialImpressions = new List<MindExpansionSocialImpression>();
            }

            int expiresTick = MindExpansionExperienceRules.ExpiryTickFor(role, now);
            for (int i = 0; i < socialImpressions.Count; i++)
            {
                MindExpansionSocialImpression existing = socialImpressions[i];
                if (existing != null
                    && existing.OtherThingId == otherThingId
                    && existing.Role == role)
                {
                    existing.CreatedTick = now;
                    existing.ExpiresTick = Mathf.Max(existing.ExpiresTick, expiresTick);
                    return;
                }
            }

            socialImpressions.Add(new MindExpansionSocialImpression
            {
                OtherThingId = otherThingId,
                Role = role,
                CreatedTick = now,
                ExpiresTick = expiresTick
            });
        }

        private void PruneExperienceState(int now)
        {
            if (recentExperience == null)
            {
                recentExperience = new List<MindExpansionExperienceRecord>();
            }

            for (int i = recentExperience.Count - 1; i >= 0; i--)
            {
                MindExpansionExperienceRecord record = recentExperience[i];
                if (record == null
                    || (long)now - record.Tick > MindExpansionExperienceRules.RecentHistoryTtlTicks)
                {
                    recentExperience.RemoveAt(i);
                }
            }

            if (recentExperience.Count > MindExpansionExperienceRules.RecentHistoryLimit)
            {
                recentExperience.RemoveRange(
                    0,
                    recentExperience.Count - MindExpansionExperienceRules.RecentHistoryLimit);
            }

            if (recentDedupeKeys == null)
            {
                recentDedupeKeys = new List<MindExpansionDedupeRecord>();
            }

            for (int i = recentDedupeKeys.Count - 1; i >= 0; i--)
            {
                MindExpansionDedupeRecord record = recentDedupeKeys[i];
                if (record == null
                    || string.IsNullOrEmpty(record.Key)
                    || (long)now - record.Tick > MindExpansionExperienceRules.DedupeTtlTicks)
                {
                    recentDedupeKeys.RemoveAt(i);
                }
            }

            if (recentDedupeKeys.Count > MindExpansionExperienceRules.DedupeLimit)
            {
                recentDedupeKeys.RemoveRange(
                    0,
                    recentDedupeKeys.Count - MindExpansionExperienceRules.DedupeLimit);
            }

            if (socialImpressions == null)
            {
                socialImpressions = new List<MindExpansionSocialImpression>();
            }

            for (int i = socialImpressions.Count - 1; i >= 0; i--)
            {
                MindExpansionSocialImpression impression = socialImpressions[i];
                if (impression == null || impression.ExpiresTick <= now)
                {
                    socialImpressions.RemoveAt(i);
                }
            }

            if (socialImpressions.Count > MindExpansionExperienceRules.SocialImpressionLimit)
            {
                socialImpressions.Sort(
                    delegate(MindExpansionSocialImpression a, MindExpansionSocialImpression b)
                    {
                        return a.ExpiresTick.CompareTo(b.ExpiresTick);
                    });
                socialImpressions.RemoveRange(
                    0,
                    socialImpressions.Count - MindExpansionExperienceRules.SocialImpressionLimit);
            }
        }

        private void EnsureRestrictedIdle(Pawn pawn)
        {
            Job current = pawn.jobs.curJob;
            // The health callback can run one tick before Wait_Downed ends on standing.
            bool staleDownedWait = current != null && current.def == JobDefOf.Wait_Downed
                && !pawn.Downed && !current.playerForced;
            if (current != null && (staleDownedWait || !MindExpansionLucidRules.IsAllowedWhileLucid(pawn, current)))
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
                current = pawn.jobs.curJob;
            }

            if (current == null && !pawn.InMentalState)
            {
                Job waitJob = JobMaker.MakeJob(JobDefOf.Wait);
                waitJob.playerForced = false;
                int waitJobId = waitJob.loadID;
                pawn.jobs.StartJob(
                    waitJob,
                    JobCondition.InterruptForced,
                    null,
                    false,
                    false,
                    null,
                    null,
                    false,
                    false,
                    null,
                    false,
                    false,
                    false);
                Job started = pawn.jobs.curJob;
                if (waitJobId > 0
                    && started != null
                    && started.def == JobDefOf.Wait
                    && started.loadID == waitJobId)
                {
                    ownedWaitJobId = waitJobId;
                }
            }
        }

        private void ReleaseRestrictedWait(Pawn pawn)
        {
            if (ownedWaitJobId <= 0)
            {
                return;
            }

            Job current = pawn.jobs.curJob;
            if (current != null
                && current.def == JobDefOf.Wait
                && current.loadID == ownedWaitJobId
                && !current.playerForced)
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }

            ownedWaitJobId = 0;
        }

        private void NotifyThoughtsDirty()
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null || pawn.needs == null || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null || pawn.needs.mood.thoughts.situational == null)
            {
                return;
            }

            pawn.needs.mood.thoughts.situational.Notify_SituationalThoughtsDirty();
        }

        private void ValidateEligibilityAndClear()
        {
            Pawn pawn = OwnerPawn;
            if (pawn == null)
            {
                return;
            }

            if (MindExpansionEligibility.IsEligibilityDataReady(pawn)
                && !MindExpansionEligibility.IsEligibleAdult(pawn))
            {
                ClearProtectedState();
            }
        }

        private void ClearProtectedState()
        {
            shame = 0f;
            corruption = 0f;
            otherBrainwashing = 0f;
            ResetCultivationState();
            lucidObserver = false;
            abnormalActivity = false;

            if (recentLogs == null)
            {
                recentLogs = new List<string>();
            }
            else
            {
                recentLogs.Clear();
            }

            if (recentExperience == null)
            {
                recentExperience = new List<MindExpansionExperienceRecord>();
            }
            else
            {
                recentExperience.Clear();
            }

            if (recentDedupeKeys == null)
            {
                recentDedupeKeys = new List<MindExpansionDedupeRecord>();
            }
            else
            {
                recentDedupeKeys.Clear();
            }

            if (socialImpressions == null)
            {
                socialImpressions = new List<MindExpansionSocialImpression>();
            }
            else
            {
                socialImpressions.Clear();
            }

            if (experienceFollowUps == null)
            {
                experienceFollowUps = new List<MindExpansionExperienceFollowUp>();
            }
            else
            {
                experienceFollowUps.Clear();
            }

            if (experienceFollowUpDiagnostics == null)
            {
                experienceFollowUpDiagnostics = new List<MindExpansionExperienceFollowUp>();
            }
            else
            {
                experienceFollowUpDiagnostics.Clear();
            }

            experienceDayStamp = -1;
            shamePositiveToday = 0f;
            corruptionPositiveToday = 0f;
            brainwashingPositiveToday = 0f;
        }

        private void NormalizeValues()
        {
            shame = MindExpansionRules.SanitizeAxis(shame);
            corruption = MindExpansionRules.SanitizeAxis(corruption);
            otherBrainwashing = MindExpansionRules.SanitizeAxis(otherBrainwashing);

            if (ownedWaitJobId < 0)
            {
                ownedWaitJobId = 0;
            }

            if (!MindExpansionRules.IsFinite(shameTicks))
            {
                shameTicks = 0f;
            }

            if (!MindExpansionRules.IsFinite(slowTicks))
            {
                slowTicks = 0f;
            }

            if (recentLogs == null)
            {
                recentLogs = new List<string>();
            }

            recentLogs.RemoveAll(string.IsNullOrEmpty);
            TrimLogs();

            if (recentExperience == null)
            {
                recentExperience = new List<MindExpansionExperienceRecord>();
            }
            else
            {
                recentExperience.RemoveAll(record => record == null);
            }

            if (recentDedupeKeys == null)
            {
                recentDedupeKeys = new List<MindExpansionDedupeRecord>();
            }
            else
            {
                recentDedupeKeys.RemoveAll(record => record == null || string.IsNullOrEmpty(record.Key));
            }

            if (socialImpressions == null)
            {
                socialImpressions = new List<MindExpansionSocialImpression>();
            }
            else
            {
                socialImpressions.RemoveAll(impression => impression == null);
            }

            if (experienceFollowUpDiagnostics == null)
            {
                experienceFollowUpDiagnostics = new List<MindExpansionExperienceFollowUp>();
            }

            CompactExperienceFollowUps();
            while (experienceFollowUps.Count > MaxExperienceFollowUps)
            {
                MindExpansionExperienceFollowUp demoted = experienceFollowUps[0];
                if (demoted != null)
                {
                    demoted.LastError = "demotedByCapacityOnLoad:" + (demoted.LastError ?? "pending");
                    if (demoted.Stage >= 0)
                    {
                        demoted.Stage = FollowUpExhausted;
                    }
                }

                MoveFollowUpToDiagnostics(demoted);
                experienceFollowUpOverflow++;
            }

            if (experienceFollowUpOverflow < 0) experienceFollowUpOverflow = 0;
            if (experienceFollowUpDiagnosticsDropped < 0) experienceFollowUpDiagnosticsDropped = 0;

            if (!MindExpansionRules.IsFinite(shamePositiveToday) || shamePositiveToday < 0f)
            {
                shamePositiveToday = 0f;
            }

            if (!MindExpansionRules.IsFinite(corruptionPositiveToday) || corruptionPositiveToday < 0f)
            {
                corruptionPositiveToday = 0f;
            }

            if (!MindExpansionRules.IsFinite(brainwashingPositiveToday) || brainwashingPositiveToday < 0f)
            {
                brainwashingPositiveToday = 0f;
            }
        }

        private void NormalizeLoadedState()
        {
            NormalizeValues();
            PruneExperienceState(NowTick());
            observationInitialized = false;
            observed = false;
            ValidateEligibilityAndClear();
            InitializeLucidBaseline();
        }

        private void AddLog(string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            if (recentLogs == null)
            {
                recentLogs = new List<string>();
            }

            StringBuilder builder = new StringBuilder(key);
            for (int i = 0; i < args.Length; i++)
            {
                builder.Append('|');
                builder.Append(Convert.ToString(args[i], CultureInfo.InvariantCulture));
            }

            recentLogs.Add(builder.ToString());
            TrimLogs();
        }

        private void TrimLogs()
        {
            if (recentLogs == null)
            {
                return;
            }

            if (recentLogs.Count > LogLimit)
            {
                recentLogs.RemoveRange(0, recentLogs.Count - LogLimit);
            }
        }
    }
}
