using System;
using Verse;

namespace MindExpansion
{
    public static partial class MindExpansionApi
    {
        public static MindExpansionCultivationSnapshot GetCultivation(Pawn pawn)
        {
            Comp_MindExpansion comp = pawn != null ? pawn.GetComp<Comp_MindExpansion>() : null;
            return comp != null ? comp.GetCultivationSnapshot() : default(MindExpansionCultivationSnapshot);
        }

        private static MindExpansionCultivationReceipt RejectedCultivationReceipt(
            string actionId,
            MindExpansionCultivationCode code,
            string reasonKey)
        {
            return new MindExpansionCultivationReceipt
            {
                ActionId = actionId,
                Code = code,
                ReasonKey = reasonKey,
                Applied = false,
                Effective = false,
                DuplicateSkipped = false
            };
        }

        /// <summary>
        /// Submit an explicitly guided external fact. Core applies target sensitivity once,
        /// clamps parts, validates eligibility/freeze and deduplicates ActionId.
        /// </summary>
        public static MindExpansionCultivationReceipt SubmitGuidedExposure(
            Pawn target,
            MindExpansionGuidedExposureRequest request)
        {
            Comp_MindExpansion comp = target != null ? target.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return RejectedCultivationReceipt(
                    request != null ? request.ActionId : null,
                    MindExpansionCultivationCode.RejectedIneligible,
                    "ME_R1_Reason_Ineligible");
            }
            return comp.SettleGuidedExposure(request);
        }

        /// <summary>
        /// Generic active soothe or face-to-face induction. C02 ignores the legacy
        /// ViaOverclockEmanator boolean; only real target context can supply overclock.
        /// </summary>
        public static MindExpansionCultivationReceipt RequestIntervention(
            Pawn actor,
            Pawn target,
            MindExpansionInterventionRequest request)
        {
            Comp_MindExpansion comp = target != null ? target.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return RejectedCultivationReceipt(
                    request != null ? request.ActionId : null,
                    MindExpansionCultivationCode.RejectedIneligible,
                    "ME_R1_Reason_Ineligible");
            }
            return comp.SettleIntervention(actor, target, request);
        }

        /// <summary>
        /// C02 device tuning entry. Core revalidates the actual powered, spawned, in-range
        /// emitter on the same map and reads that emitter's own overclock state. Device
        /// settlement never grants the operator Guide impressions or attachment evidence.
        /// </summary>
        public static MindExpansionCultivationReceipt RequestDeviceTuning(
            Pawn actor,
            Pawn target,
            ThingWithComps emanator,
            string actionId)
        {
            Comp_MindExpansion comp = target != null ? target.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return RejectedCultivationReceipt(
                    actionId,
                    MindExpansionCultivationCode.RejectedIneligible,
                    "ME_R1_Reason_Ineligible");
            }
            return comp.SettleDeviceTuning(actor, target, emanator, actionId);
        }

        public static MindExpansionCultivationReceipt RequestClearSediment(
            Pawn target,
            MindExpansionClearSedimentRequest request)
        {
            Comp_MindExpansion comp = target != null ? target.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return RejectedCultivationReceipt(
                    request != null ? request.ActionId : null,
                    MindExpansionCultivationCode.RejectedIneligible,
                    "ME_R1_Reason_Ineligible");
            }
            return comp.SettleClearSediment(request);
        }

        /// <summary>
        /// Versioned one-time receive for V0.0.5 Erosion fields. Ambiguous or missing samples
        /// return LegacyAmbiguous without changing any ledger field.
        /// </summary>
        public static MindExpansionLegacyMigrationResult AcceptLegacyErosionTransfer(
            Pawn target,
            MindExpansionLegacyErosionTransfer transfer)
        {
            Comp_MindExpansion comp = target != null ? target.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return new MindExpansionLegacyMigrationResult
                {
                    Code = MindExpansionCultivationCode.RejectedIneligible,
                    ReasonKey = "ME_R1_Reason_Ineligible"
                };
            }
            return comp.AcceptLegacyErosionTransfer(target, transfer);
        }
    }
}
