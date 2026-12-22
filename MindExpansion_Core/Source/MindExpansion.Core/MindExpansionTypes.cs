using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    public enum MindExpansionAxis
    {
        Shame = 0,
        Corruption = 1,
        Brainwashing = 2
    }

    public enum CorruptionStage
    {
        Resistant = 0,
        Wavering = 1,
        Reckless = 2,
        Indulgent = 3
    }

    public enum MindExpansionTemperament
    {
        StoicNeat = 0,
        IronWill = 1,
        Exhausted = 2,
        Default = 3
    }

    public enum SoothingProtocol
    {
        GentleSoothing = 0,
        HardProtocol = 1
    }

    public enum MindExpansionSymptomFeedbackKind
    {
        FirstContact = 0,
        RepeatContact = 1,
        StageAdvance = 2
    }

    /// <summary>
    /// Generic context of an experience submitted through the unified Core entry point.
    /// The value only labels the situation; all numeric effects are computed from the
    /// pre-event axes, temperament, relationship, privacy and guidance evidence.
    /// </summary>
    public enum MindExpansionExperienceKind
    {
        SoloIntimate = 0,
        ConsensualPartner = 1,
        PublicExposure = 2,
        GuidedCognitive = 3,
        ExternalStructured = 4
    }

    public enum MindExpansionSocialRole
    {
        Witness = 0,
        Guide = 1
    }

    /// <summary>
    /// Caller supplied description of one experience. The request never stores a Pawn
    /// reference inside Core's serialized state: Pawn references are only read while
    /// the request is being resolved.
    /// </summary>
    public sealed class MindExpansionExperienceRequest
    {
        public string SourceId;
        public MindExpansionExperienceKind ExperienceKind = MindExpansionExperienceKind.ExternalStructured;
        public float Intensity = 1f;
        public bool IsPublicOrWitnessed;

        /// <summary>Optional witness that saw this experience happen.</summary>
        public Pawn WitnessPawn;

        /// <summary>Optional partner or cognitive guide associated with the experience.</summary>
        public Pawn PartnerOrGuidePawn;

        /// <summary>
        /// Must be true only when there is explicit cognitive guidance evidence. Repetition
        /// alone, including repeated RJW activity, must leave this false.
        /// </summary>
        public bool HasCognitiveGuidanceEvidence;

        /// <summary>Optional idempotency key. Duplicate keys within the dedupe TTL are skipped.</summary>
        public string DedupeKey;

        /// <summary>Optional translation key or readable reason, without identity details.</summary>
        public string ReasonKey;

        /// <summary>
        /// Optional non-negative finite share of intensity representing publicly exposed
        /// contribution within one structured experience. Leaving both PublicShareIntensity
        /// and PrivateShareIntensity at 0 preserves legacy single-path settlement.
        /// </summary>
        public float PublicShareIntensity;

        /// <summary>
        /// Optional non-negative finite share of intensity representing private structured
        /// contribution within one structured experience. Leaving both shares at 0
        /// preserves legacy single-path settlement.
        /// </summary>
        public float PrivateShareIntensity;
    }

    public struct MindExpansionExperienceResult
    {
        public bool Applied;
        public bool DuplicateSkipped;
        public bool Rejected;
        public bool DailyCapReached;
        public bool GuidanceEstablished;
        public bool GuideRelationUsed;
        public float IntensityApplied;
        public int PriorSameSourceCount;
        public CorruptionStage AcceptanceStageBefore;
        public CorruptionStage AcceptanceStageAfter;
        public float ShameBefore;
        public float ShameAfter;
        public float CorruptionBefore;
        public float CorruptionAfter;
        public float BrainwashingBefore;
        public float BrainwashingAfter;
        public float ShameDelta;
        public float CorruptionDelta;
        public float BrainwashingDelta;
        public string ThoughtDefName;
        public string ReasonKey;

        /// <summary>
        /// True when the numeric settlement (axes, daily quota, experience record and dedupe
        /// key) was committed but a separated post-commit effect (mood / social impression)
        /// is still pending, exhausted or unresolved. The numeric part must not be replayed.
        /// </summary>
        public bool FollowUpPending;
        /// <summary>True when this call settled the numeric part and started its follow-up.</summary>
        public bool NumericallyCommitted;

        /// <summary>True when PublicShareIntensity/PrivateShareIntensity split settlement ran.</summary>
        public bool MixedSharesApplied;
        /// <summary>Public share intensity actually applied after single total clamp.</summary>
        public float PublicShareApplied;
        /// <summary>Private share intensity actually applied after single total clamp.</summary>
        public float PrivateShareApplied;
    }

    /// <summary>Bounded, serializable digest of a settled experience.</summary>
    public sealed class MindExpansionExperienceRecord : IExposable
    {
        public int Tick;
        public string SourceId = string.Empty;
        public MindExpansionExperienceKind Kind;
        public float ShameDelta;
        public float CorruptionDelta;
        public float BrainwashingDelta;
        public bool Guided;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Tick, "Tick", 0);
            Scribe_Values.Look(ref SourceId, "SourceId", string.Empty);
            int kind = (int)Kind;
            Scribe_Values.Look(ref kind, "Kind", 0);
            Kind = (MindExpansionExperienceKind)kind;
            Scribe_Values.Look(ref ShameDelta, "ShameDelta", 0f);
            Scribe_Values.Look(ref CorruptionDelta, "CorruptionDelta", 0f);
            Scribe_Values.Look(ref BrainwashingDelta, "BrainwashingDelta", 0f);
            Scribe_Values.Look(ref Guided, "Guided", false);
        }
    }

    public sealed class MindExpansionDedupeRecord : IExposable
    {
        public string Key = string.Empty;
        public int Tick;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Key, "Key", string.Empty);
            Scribe_Values.Look(ref Tick, "Tick", 0);
        }
    }

    /// <summary>
    /// Short lived social impression. Only a ThingID and an expiry tick are stored; a Pawn
    /// is never deep copied or scribed here.
    /// </summary>
    public sealed class MindExpansionSocialImpression : IExposable
    {
        public int OtherThingId;
        public MindExpansionSocialRole Role;
        public int ExpiresTick;
        public int CreatedTick;

        public void ExposeData()
        {
            Scribe_Values.Look(ref OtherThingId, "OtherThingId", 0);
            int role = (int)Role;
            Scribe_Values.Look(ref role, "Role", 0);
            Role = (MindExpansionSocialRole)role;
            Scribe_Values.Look(ref ExpiresTick, "ExpiresTick", 0);
            Scribe_Values.Look(ref CreatedTick, "CreatedTick", 0);
        }
    }

    /// <summary>
    /// Persisted, bounded record of the post-commit effects of one numerically settled
    /// experience. The numeric commit (axes, daily quota, experience record, dedupe key)
    /// is written atomically together with this record, so a failure after the commit can
    /// never make a retry re-apply the numeric part: the dedupe key already exists and the
    /// caller receives DuplicateSkipped, while this record tells Core which side effects
    /// still have to run.
    ///
    /// Stage values:
    ///   0 not started, 1 mood done, 2 witness done, 3 guide done, 4 complete.
    /// Negative values are diagnostic terminal/held states that are never auto-replayed:
    ///  -1 mood outcome uncertain (exception thrown from inside the mood call),
    ///  -2 retry budget exhausted.
    /// </summary>
    public sealed class MindExpansionExperienceFollowUp : IExposable
    {
        public string Key = string.Empty;
        public int Tick;
        public string SourceId = string.Empty;
        public string ThoughtDefName = string.Empty;
        public int MemoryStage;
        public string DeliveredThought = string.Empty;
        public string LogReason = string.Empty;
        public float ActualShame;
        public float ActualCorruption;
        public float ActualBrainwashing;
        public bool NeedWitness;
        public int WitnessThingId = -1;
        public bool NeedGuide;
        public int GuideThingId = -1;
        public int Stage;
        public int Attempts;
        public string LastError = string.Empty;
        public int LastAttemptTick = -1;
        public int LastFailureTick = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Key, "Key", string.Empty);
            Scribe_Values.Look(ref Tick, "Tick", 0);
            Scribe_Values.Look(ref SourceId, "SourceId", string.Empty);
            Scribe_Values.Look(ref ThoughtDefName, "ThoughtDefName", string.Empty);
            Scribe_Values.Look(ref MemoryStage, "MemoryStage", 0);
            Scribe_Values.Look(ref DeliveredThought, "DeliveredThought", string.Empty);
            Scribe_Values.Look(ref LogReason, "LogReason", string.Empty);
            Scribe_Values.Look(ref ActualShame, "ActualShame", 0f);
            Scribe_Values.Look(ref ActualCorruption, "ActualCorruption", 0f);
            Scribe_Values.Look(ref ActualBrainwashing, "ActualBrainwashing", 0f);
            Scribe_Values.Look(ref NeedWitness, "NeedWitness", false);
            Scribe_Values.Look(ref WitnessThingId, "WitnessThingId", -1);
            Scribe_Values.Look(ref NeedGuide, "NeedGuide", false);
            Scribe_Values.Look(ref GuideThingId, "GuideThingId", -1);
            Scribe_Values.Look(ref Stage, "Stage", 0);
            Scribe_Values.Look(ref Attempts, "Attempts", 0);
            Scribe_Values.Look(ref LastError, "LastError", string.Empty);
            Scribe_Values.Look(ref LastAttemptTick, "LastAttemptTick", -1);
            Scribe_Values.Look(ref LastFailureTick, "LastFailureTick", -1);
        }

        public bool IsComplete
        {
            get { return Stage == 4; }
        }
    }

    public static class MindExpansionDefNames
    {
        public const string GentleSoothingHediff = "ME_GentleSoothing";
        public const string ShameMoodThought = "ME_ShameMood";
        public const string SoothingMoodThought = "ME_SoothingMood";

        public const string MemFlustered = "ME_Mem_Flustered";
        public const string MemSecretThrill = "ME_Mem_SecretThrill";
        public const string MemGuidedCalm = "ME_Mem_GuidedCalm";
        public const string MemExposedAftermath = "ME_Mem_ExposedAftermath";
        public const string MemAfterglow = "ME_Mem_Afterglow";

        public static readonly string[] ExperienceMemoryDefNames =
        {
            MemFlustered,
            MemSecretThrill,
            MemGuidedCalm,
            MemExposedAftermath,
            MemAfterglow
        };

        public static bool IsExperienceMemory(string defName)
        {
            if (string.IsNullOrEmpty(defName))
            {
                return false;
            }

            for (int i = 0; i < ExperienceMemoryDefNames.Length; i++)
            {
                if (defName == ExperienceMemoryDefNames[i])
                {
                    return true;
                }
            }

            return false;
        }
    }

    public static class MindExpansionRules
    {
        public const float MinAxis = 0f;
        public const float MaxAxis = 100f;
        public const float LowMoodThreshold = 0.35f;
        public const int TicksPerHour = 2500;
        public const int TicksPerDay = 60000;

        private static readonly float[] ShameThresholds = { 25f, 50f, 75f };
        private static readonly float[] CorruptionThresholds = { 25f, 55f, 85f };
        private static readonly float[] BrainwashingThresholds = { 25f, 50f, 75f };

        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static float SanitizeAxis(float value)
        {
            if (!IsFinite(value))
            {
                return MinAxis;
            }

            return Mathf.Clamp(value, MinAxis, MaxAxis);
        }

        public static CorruptionStage StageFor(float corruption)
        {
            float value = SanitizeAxis(corruption);
            if (value >= 85f)
            {
                return CorruptionStage.Indulgent;
            }

            if (value >= 55f)
            {
                return CorruptionStage.Reckless;
            }

            if (value >= 25f)
            {
                return CorruptionStage.Wavering;
            }

            return CorruptionStage.Resistant;
        }

        public static int ShameMoodStage(float shame, float corruption)
        {
            float value = SanitizeAxis(shame);
            if (value < 25f)
            {
                return -1;
            }

            int band = value >= 75f ? 2 : (value >= 50f ? 1 : 0);
            bool positive = SanitizeAxis(corruption) >= 55f;
            return positive ? band + 3 : band;
        }

        public static IReadOnlyList<float> ThresholdsFor(MindExpansionAxis axis)
        {
            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return ShameThresholds;
                case MindExpansionAxis.Corruption:
                    return CorruptionThresholds;
                default:
                    return BrainwashingThresholds;
            }
        }

        public static bool AllAxesZero(float shame, float corruption, float brainwashing)
        {
            return SanitizeAxis(shame) <= 0f
                && SanitizeAxis(corruption) <= 0f
                && SanitizeAxis(brainwashing) <= 0f;
        }
    }

    public static class MindExpansionEligibility
    {
        public const float MinimumBiologicalAge = 18f;

        public static bool IsEligibleAdult(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.RaceProps == null || !pawn.RaceProps.Humanlike)
            {
                return false;
            }

            Pawn_AgeTracker age = pawn.ageTracker;
            if (age == null || age.CurLifeStage == null)
            {
                return false;
            }

            if (!age.Adult)
            {
                return false;
            }

            return age.AgeBiologicalYearsFloat >= MinimumBiologicalAge;
        }

        public static bool IsEligibilityDataReady(Pawn pawn)
        {
            if (pawn == null || pawn.RaceProps == null)
            {
                return false;
            }

            if (!pawn.RaceProps.Humanlike)
            {
                return true;
            }

            return pawn.ageTracker != null && pawn.ageTracker.CurLifeStage != null;
        }
    }

    public static class MindExpansionTemperamentRules
    {
        public static MindExpansionTemperament Classify(int nervesDegree, int neuroticDegree, float mood)
        {
            if (nervesDegree >= 2)
            {
                return MindExpansionTemperament.IronWill;
            }

            if (nervesDegree == 1 && neuroticDegree >= 1)
            {
                return MindExpansionTemperament.StoicNeat;
            }

            if (!float.IsNaN(mood) && mood < MindExpansionRules.LowMoodThreshold)
            {
                return MindExpansionTemperament.Exhausted;
            }

            return MindExpansionTemperament.Default;
        }

        public static MindExpansionTemperament GetTemperament(Pawn pawn)
        {
            if (pawn == null || pawn.story == null || pawn.story.traits == null)
            {
                return MindExpansionTemperament.Default;
            }

            TraitDef nerves = DefDatabase<TraitDef>.GetNamedSilentFail("Nerves");
            TraitDef neurotic = DefDatabase<TraitDef>.GetNamedSilentFail("Neurotic");
            int nervesDegree = nerves != null ? pawn.story.traits.DegreeOfTrait(nerves) : 0;
            int neuroticDegree = neurotic != null ? pawn.story.traits.DegreeOfTrait(neurotic) : 0;

            float mood = float.NaN;
            if (pawn.needs != null && pawn.needs.mood != null)
            {
                mood = pawn.needs.mood.CurLevel;
            }

            return Classify(nervesDegree, neuroticDegree, mood);
        }

        public static float GrowthMultiplier(MindExpansionTemperament temperament, MindExpansionAxis axis)
        {
            switch (temperament)
            {
                case MindExpansionTemperament.StoicNeat:
                    return axis == MindExpansionAxis.Shame ? 0.90f : 0.95f;
                case MindExpansionTemperament.IronWill:
                    return axis == MindExpansionAxis.Brainwashing ? 0.90f : 0.85f;
                case MindExpansionTemperament.Exhausted:
                    return axis == MindExpansionAxis.Brainwashing ? 1.15f : 1.10f;
                default:
                    return 1f;
            }
        }
    }

    public struct MindExpansionDiagnostics
    {
        public bool Eligible;
        public bool LucidObserver;
        public bool ManualLucidObserver;
        public bool ActionRestricted;
        public bool Downed;
        public bool Dead;
        public bool Awake;
        public bool CanMove;
        public bool InMentalState;
        public float Consciousness;
        public float Moving;
        public float Mood;
        public float Shame;
        public float Corruption;
        public float Brainwashing;
        public CorruptionStage Stage;
        public MindExpansionTemperament Temperament;
    }

    public struct MindExpansionSymptomFeedbackResult
    {
        public bool Applied;
        public CorruptionStage AcceptanceStageBefore;
        public CorruptionStage AcceptanceStageAfter;
        public float ShameBefore;
        public float ShameAfter;
        public float CorruptionBefore;
        public float CorruptionAfter;
        public float ShameDelta;
        public float CorruptionDelta;
        public int PreviousSymptomStage;
        public int CurrentSymptomStage;
        public int PriorExposureCount;
    }

    public static class MindExpansionVisuals
    {
        public const float BarColorTransitionSeconds = 0.45f;

        private static readonly Color ShameNegativeColor = new Color(0.86f, 0.16f, 0.16f, 1f);
        private static readonly Color ShamePositiveColor = new Color(0.56f, 0.16f, 0.58f, 1f);
        private static readonly Color CorruptionColor = new Color(0.80f, 0.48f, 0.16f, 1f);
        private static readonly Color BrainwashingColor = new Color(0.20f, 0.55f, 0.70f, 1f);

        public static Color ShameTargetColor(float corruption)
        {
            return MindExpansionRules.SanitizeAxis(corruption) >= 55f
                ? ShamePositiveColor
                : ShameNegativeColor;
        }

        public static Color CorruptionBarColor
        {
            get { return CorruptionColor; }
        }

        public static Color BrainwashingBarColor
        {
            get { return BrainwashingColor; }
        }

        public static float Pulse()
        {
            return 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 2.2f);
        }
    }

    public sealed class MindExpansionBarColorTransition
    {
        private Color startColor;
        private float elapsedSeconds;

        public MindExpansionBarColorTransition(Color initialColor)
        {
            Current = initialColor;
            Target = initialColor;
            startColor = initialColor;
            elapsedSeconds = MindExpansionVisuals.BarColorTransitionSeconds;
        }

        public Color Current { get; private set; }
        public Color Target { get; private set; }

        public bool IsComplete
        {
            get { return Current == Target; }
        }

        public void SetTarget(Color target)
        {
            if (target == Target)
            {
                return;
            }

            Target = target;
            startColor = Current;
            elapsedSeconds = Current == target
                ? MindExpansionVisuals.BarColorTransitionSeconds
                : 0f;
        }

        public void Advance(float realSeconds)
        {
            if (IsComplete)
            {
                Current = Target;
                return;
            }

            if (!MindExpansionRules.IsFinite(realSeconds) || realSeconds <= 0f)
            {
                return;
            }

            elapsedSeconds = Mathf.Min(
                MindExpansionVisuals.BarColorTransitionSeconds,
                elapsedSeconds + realSeconds);
            float amount = elapsedSeconds / MindExpansionVisuals.BarColorTransitionSeconds;
            amount = amount * amount * (3f - 2f * amount);
            Current = Color.Lerp(startColor, Target, amount);
        }
    }

    public static class MindExpansionText
    {
        private static readonly string[] ShameMoodLabelKeys =
        {
            "ME_Thought_Shame_N1",
            "ME_Thought_Shame_N2",
            "ME_Thought_Shame_N3",
            "ME_Thought_Shame_P1",
            "ME_Thought_Shame_P2",
            "ME_Thought_Shame_P3"
        };

        public static string T(string key)
        {
            return Translator.Translate(key).ToString();
        }

        public static string T(string key, params object[] args)
        {
            NamedArgument[] namedArguments = new NamedArgument[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                namedArguments[i] = new NamedArgument(args[i], null);
            }

            return TranslatorFormattedStringExtensions.Translate(key, namedArguments).ToString();
        }

        public static string AxisKey(MindExpansionAxis axis)
        {
            return "ME_Axis_" + axis;
        }

        public static string StageKey(CorruptionStage stage)
        {
            return "ME_Stage_" + stage;
        }

        public static string TemperamentKey(MindExpansionTemperament temperament)
        {
            return "ME_Temperament_" + temperament;
        }

        public static int StageNumber(CorruptionStage stage)
        {
            return (int)stage + 1;
        }

        public static string NormalMonologueKey(MindExpansionTemperament temperament, CorruptionStage stage)
        {
            return "ME_Mono_" + temperament + StageNumber(stage);
        }

        public static string ObserverMonologueKey(MindExpansionTemperament temperament, CorruptionStage stage)
        {
            return "ME_Mono_Observer_" + temperament + StageNumber(stage);
        }

        public static string IdleMonologueKey(MindExpansionTemperament temperament)
        {
            return "ME_Mono_Idle_" + temperament;
        }

        public static string SymptomFeedbackKindKey(MindExpansionSymptomFeedbackKind kind)
        {
            switch (kind)
            {
                case MindExpansionSymptomFeedbackKind.FirstContact:
                    return "ME_SymptomFeedback_First";
                case MindExpansionSymptomFeedbackKind.RepeatContact:
                    return "ME_SymptomFeedback_Repeat";
                default:
                    return "ME_SymptomFeedback_Stage";
            }
        }

        public static string ExperienceKindKey(MindExpansionExperienceKind kind)
        {
            return "ME_Experience_Kind_" + kind;
        }

        public static string GuidanceStageKey(float brainwashing)
        {
            float value = MindExpansionRules.SanitizeAxis(brainwashing);
            if (value >= 75f)
            {
                return "ME_Guidance_Deep";
            }

            if (value >= 50f)
            {
                return "ME_Guidance_Established";
            }

            if (value >= 25f)
            {
                return "ME_Guidance_Emerging";
            }

            return "ME_Guidance_None";
        }

        public static string CurrentMonologueKey(Comp_MindExpansion comp)
        {
            if (comp == null || !comp.IsEligible)
            {
                return null;
            }

            if (!comp.IsActuallyAwake)
            {
                return null;
            }

            string symptomKey = comp.SymptomMonologueKey;
            if (!string.IsNullOrEmpty(symptomKey))
            {
                return symptomKey;
            }

            MindExpansionTemperament temperament = comp.Temperament;
            if (comp.IsLucidObserver)
            {
                return ObserverMonologueKey(temperament, comp.Stage);
            }

            if (MindExpansionRules.AllAxesZero(comp.Shame, comp.Corruption, comp.Brainwashing)
                && !comp.IsAbnormalActivityActive)
            {
                return IdleMonologueKey(temperament);
            }

            return NormalMonologueKey(temperament, comp.Stage);
        }

        public static IEnumerable<string> AllMonologueKeys()
        {
            MindExpansionTemperament[] temperaments =
            {
                MindExpansionTemperament.StoicNeat,
                MindExpansionTemperament.IronWill,
                MindExpansionTemperament.Exhausted,
                MindExpansionTemperament.Default
            };

            for (int i = 0; i < temperaments.Length; i++)
            {
                MindExpansionTemperament temperament = temperaments[i];
                for (int stage = 0; stage < 4; stage++)
                {
                    yield return NormalMonologueKey(temperament, (CorruptionStage)stage);
                }

                for (int stage = 0; stage < 4; stage++)
                {
                    yield return ObserverMonologueKey(temperament, (CorruptionStage)stage);
                }

                yield return IdleMonologueKey(temperament);
            }
        }

        public static string ShameMoodLabelKey(int stageIndex)
        {
            if (stageIndex < 0 || stageIndex >= ShameMoodLabelKeys.Length)
            {
                return null;
            }

            return ShameMoodLabelKeys[stageIndex];
        }

        public static string Number(float value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string Signed(float value)
        {
            return value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
        }

        public static string ThresholdsText(IReadOnlyList<float> thresholds)
        {
            if (thresholds == null || thresholds.Count == 0)
            {
                return string.Empty;
            }

            string[] parts = new string[thresholds.Count];
            for (int i = 0; i < thresholds.Count; i++)
            {
                parts[i] = thresholds[i].ToString("0.##", CultureInfo.InvariantCulture);
            }

            return string.Join(" / ", parts);
        }
    }
}
