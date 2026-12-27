using System;
using Verse;

namespace MindExpansion
{
    /// <summary>R1 Core cultivation protocol. Consumers of the generic cultivation ledger use version 1.</summary>
    public static class MindExpansionCultivationProtocol
    {
        public const int Version = 1;
        public const string ConsumerMarkerType = "MindExpansion.Erosion.ErosionCoreProtocolV1";
        /// <summary>Set only when an unhandshaken old Erosion assembly is loaded; new writes stay off.</summary>
        public static bool LegacyConsumerDetected { get; internal set; }
    }

    public enum MindExpansionInterventionKind
    {
        Soothe = 1,
        DeepeningInduction = 2
    }

    public enum MindExpansionCultivationOrigin
    {
        PassiveWave = 0,
        PassiveEmanator = 1,
        GuidedContact = 2,
        Seepage = 3,
        LegacyHandoff = 4
    }

    public enum MindExpansionCultivationCode
    {
        Applied = 0,
        NoEffect = 1,
        DuplicateSkipped = 2,
        RejectedInvalid = 3,
        RejectedIneligible = 4,
        RejectedFrozen = 5,
        RejectedCooldown = 6,
        RejectedNotInContext = 7,
        RejectedLocked = 8,
        AlreadyImported = 9,
        LegacyAmbiguous = 10,
        RejectedDormant = 11,
        RejectedDeviceSource = 12,
        RejectedNoLegacyEvidence = 13
    }

    /// <summary>Read-only view of Core's cultivation parts. Total is clamped for display only.</summary>
    public struct MindExpansionCultivationSnapshot
    {
        public bool Eligible;
        public bool Enabled;
        public float Floating;
        public float Sediment;
        public float OtherContribution;
        public float EffectiveTotal;
        public int SedimentTier;
        public bool IsDeep;
        public bool InPsychicWave;
        public bool InEmanator;
        public bool EmanatorOverclocked;
    }

    /// <summary>Result of one settlement or recovery request. Relationship weights are deliberately not exposed.</summary>
    public struct MindExpansionCultivationReceipt
    {
        public MindExpansionCultivationCode Code;
        public bool Applied;
        public bool Effective;
        public bool DuplicateSkipped;
        public string ActionId;
        public string ReasonKey;
        public float FloatingBefore;
        public float FloatingAfter;
        public float SedimentBefore;
        public float SedimentAfter;
        public float OtherContributionBefore;
        public float OtherContributionAfter;
        public float EffectiveTotalBefore;
        public float EffectiveTotalAfter;
        public float AppliedFloating;
        public float AppliedSediment;
        public float SensitivityMultiplier;
        public float SocialEffectiveness;
        public bool RelationshipEvidenceAccepted;
        public bool LegacyStateAccepted;
        /// <summary>True only when this receipt settled a real, validated device tune route.</summary>
        public bool DeviceTuningUsed;
        public int DeviceThingID;
        public bool DeviceOverclockedAtSettlement;
    }

    /// <summary>
    /// Explicitly guided contact such as a living host's active guidance. Raw doses are base
    /// points before Core applies target sensitivity exactly once. Pure seepage sets
    /// HasRelationshipEvidence=false and must use the Seepage origin.
    /// </summary>
    public sealed class MindExpansionGuidedExposureRequest
    {
        public string ActionId;
        public string SourceId;
        public Pawn Actor;
        public MindExpansionCultivationOrigin Origin = MindExpansionCultivationOrigin.GuidedContact;
        public float RawFloating;
        public float RawSediment;
        public bool HasRelationshipEvidence;
        public float RelationshipWeight = 1f;
    }

    public sealed class MindExpansionInterventionRequest
    {
        public MindExpansionInterventionKind Kind = MindExpansionInterventionKind.Soothe;
        public string ActionId;
        /// <summary>C01 binary-compatible field, deliberately ignored by C02. Device tunes use RequestDeviceTuning.</summary>
        public bool ViaOverclockEmanator;
    }

    public sealed class MindExpansionClearSedimentRequest
    {
        public string ActionId;
        public string SourceId;
        public float Amount;
        public bool AllowWhilePassiveFrozen;
    }

    /// <summary>
    /// Old V0.0.5 erosion ledger read by the new Erosion assembly before handoff. Missing
    /// old fields must be represented by Has* = false, never silently as zero.
    /// </summary>
    public sealed class MindExpansionLegacyErosionTransfer
    {
        public string HandoffId;
        public float CoreTotal;
        public float Floating;
        public float Sediment;
        public float LastCoreSync;
        public bool HasFloating;
        public bool HasSediment;
        public bool HasLastCoreSync;
        public bool HasWaveState;
        public int WaveExposureEpoch;
        public bool WasInWaveLastCheck;
        /// <summary>Required producer attestation that this target really carried legacy Erosion state.</summary>
        public bool HasLegacyErosionSourceEvidence;
        /// <summary>True only when the legacy settled-key set contains the current target's current wave epoch key.</summary>
        public bool WaveExposureAlreadySettled;
        public bool HasCooldowns;
        public int LastSootheTick = -100000;
        public int LastInduceTick = -100000;
        /// <summary>Old Erosion intervention slot is preserved for audit/short-lived actor context only; it never seeds long-term attachment.</summary>
        public bool HasInterventionSlot;
        public int LastInterventionDirection;
        public int LastActorThingId = -1;
        public int LastInterventionTick = -1;
    }

    public struct MindExpansionLegacyMigrationResult
    {
        public bool Imported;
        public bool AlreadyImported;
        public bool Ambiguous;
        public MindExpansionCultivationCode Code;
        public string ReasonKey;
        public float ProposedOther;
        public float ProposedFloating;
        public float ProposedSediment;
        public float ProposedTotal;
        /// <summary>Non-zero only when a verified settled flag restored this exact current wave epoch.</summary>
        public int RestoredSettledExposureEpoch;
    }
}
