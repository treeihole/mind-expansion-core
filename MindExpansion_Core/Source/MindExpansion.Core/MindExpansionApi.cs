using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    public static class MindExpansionEvents
    {
        public static event Action<Pawn, float, float> OnShameChanged;
        public static event Action<Pawn, CorruptionStage, CorruptionStage> OnStageChanged;
        public static event Action<Pawn, bool> OnLucidObserverToggled;
        public static event Action<Pawn> OnSurfaceSealed;

        internal static void RaiseShameChanged(Pawn pawn, float oldValue, float newValue)
        {
            SafeInvoke(OnShameChanged, nameof(OnShameChanged), pawn, oldValue, newValue);
        }

        internal static void RaiseStageChanged(Pawn pawn, CorruptionStage oldStage, CorruptionStage newStage)
        {
            SafeInvoke(OnStageChanged, nameof(OnStageChanged), pawn, oldStage, newStage);
        }

        internal static void RaiseLucidObserverToggled(Pawn pawn, bool enabled)
        {
            SafeInvoke(OnLucidObserverToggled, nameof(OnLucidObserverToggled), pawn, enabled);
        }

        public static void NotifySurfaceSealed(Pawn pawn)
        {
            if (!MindExpansionEligibility.IsEligibleAdult(pawn))
            {
                return;
            }

            SafeInvoke(OnSurfaceSealed, nameof(OnSurfaceSealed), pawn);
        }

        private static void SafeInvoke(Delegate handler, string eventName, params object[] args)
        {
            if (handler == null)
            {
                return;
            }

            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                try
                {
                    subscriber.DynamicInvoke(args);
                }
                catch (Exception ex)
                {
                    Exception actual = ex.InnerException ?? ex;
                    Log.Error(MindExpansionText.T("ME_Log_EventError", eventName, actual.GetType().Name, actual.Message));
                }
            }
        }
    }

    public static partial class MindExpansionApi
    {
        public static bool IsEligible(Pawn pawn)
        {
            return MindExpansionEligibility.IsEligibleAdult(pawn);
        }

        public static bool TryGetComponent(Pawn pawn, out Comp_MindExpansion comp)
        {
            comp = null;
            if (!MindExpansionEligibility.IsEligibleAdult(pawn))
            {
                return false;
            }

            comp = pawn.GetComp<Comp_MindExpansion>();
            return comp != null;
        }

        public static bool SetAxis(Pawn pawn, MindExpansionAxis axis, float value)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp))
            {
                return false;
            }

            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return comp.SetShame(value);
                case MindExpansionAxis.Corruption:
                    return comp.SetCorruption(value);
                case MindExpansionAxis.Brainwashing:
                    return comp.SetBrainwashing(value);
                default:
                    return false;
            }
        }

        public static float GetAxis(Pawn pawn, MindExpansionAxis axis)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp))
            {
                return 0f;
            }

            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return comp.Shame;
                case MindExpansionAxis.Corruption:
                    return comp.Corruption;
                case MindExpansionAxis.Brainwashing:
                    return comp.Brainwashing;
                default:
                    return 0f;
            }
        }

        public static bool SetLucidObserver(Pawn pawn, bool enabled)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.SetLucidObserver(enabled);
        }

        public static bool NotifySymptomStateChanged(Pawn pawn)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp))
            {
                return false;
            }

            comp.RefreshRestrictionState();
            comp.SyncEffectiveLucid();
            return true;
        }

        public static bool ToggleLucidObserver(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.ToggleLucidObserver();
        }

        public static bool SetAbnormalActivity(Pawn pawn, bool active)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.SetAbnormalActivity(active);
        }

        public static bool ApplyGentleSoothing(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.ApplyGentleSoothing();
        }

        public static MindExpansionSymptomFeedbackResult ApplySymptomFeedback(
            Pawn pawn,
            string sourceLabel,
            MindExpansionSymptomFeedbackKind kind,
            int previousSymptomStage,
            int currentSymptomStage,
            int priorExposureCount)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp))
            {
                return new MindExpansionSymptomFeedbackResult
                {
                    Applied = false,
                    PreviousSymptomStage = previousSymptomStage,
                    CurrentSymptomStage = currentSymptomStage,
                    PriorExposureCount = priorExposureCount
                };
            }

            return comp.ApplySymptomFeedback(
                sourceLabel,
                kind,
                previousSymptomStage,
                currentSymptomStage,
                priorExposureCount);
        }

        /// <summary>
        /// Unified generic experience entry. All callers (RJW bridge, ASFR or third party
        /// content mods) submit through this one method. The old ApplySymptomFeedback
        /// signature above stays untouched.
        /// </summary>
        public static MindExpansionExperienceResult RecordExperience(
            Pawn pawn,
            MindExpansionExperienceRequest req)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp))
            {
                return new MindExpansionExperienceResult
                {
                    Applied = false,
                    Rejected = true,
                    ReasonKey = req != null ? req.ReasonKey : null
                };
            }

            return comp.RecordExperience(req);
        }

        public static bool ResetExperienceHistory(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.ResetExperienceHistory();
        }

        public static IReadOnlyList<MindExpansionExperienceRecord> GetRecentExperiences(Pawn pawn)
        {
            Comp_MindExpansion comp;
            if (!TryGetComponent(pawn, out comp) || comp.RecentExperiences == null)
            {
                return new MindExpansionExperienceRecord[0];
            }

            return comp.RecentExperiences;
        }

        public static bool HasActiveSocialImpression(
            Pawn pawn,
            Pawn other,
            MindExpansionSocialRole role)
        {
            Comp_MindExpansion comp;
            return TryGetComponent(pawn, out comp) && comp.HasActiveSocialImpression(other, role);
        }

        public static MindExpansionDiagnostics GetDiagnostics(Pawn pawn)
        {
            MindExpansionDiagnostics diagnostics = new MindExpansionDiagnostics
            {
                Stage = CorruptionStage.Resistant,
                Temperament = MindExpansionTemperament.Default
            };

            if (pawn == null)
            {
                return diagnostics;
            }

            diagnostics.Eligible = MindExpansionEligibility.IsEligibleAdult(pawn);
            diagnostics.Dead = pawn.Dead;
            diagnostics.Downed = pawn.Downed;
            diagnostics.InMentalState = pawn.InMentalState;

            if (pawn.health != null && pawn.health.capacities != null)
            {
                diagnostics.Consciousness = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness);
                diagnostics.Moving = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving);
                diagnostics.Awake = pawn.health.capacities.CanBeAwake;
                diagnostics.CanMove = pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving);
            }

            if (pawn.needs != null && pawn.needs.mood != null)
            {
                diagnostics.Mood = pawn.needs.mood.CurLevel;
            }
            else
            {
                diagnostics.Mood = -1f;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            diagnostics.LucidObserver = comp != null && comp.IsLucidObserver;
            diagnostics.ManualLucidObserver = comp != null && comp.IsManualLucidObserver;
            diagnostics.ActionRestricted = comp != null && comp.IsActionRestricted;
            diagnostics.Temperament = comp != null
                ? comp.Temperament
                : MindExpansionTemperamentRules.GetTemperament(pawn);

            if (comp != null)
            {
                diagnostics.Shame = comp.Shame;
                diagnostics.Corruption = comp.Corruption;
                diagnostics.Brainwashing = comp.Brainwashing;
                diagnostics.Stage = comp.Stage;
            }

            return diagnostics;
        }
    }

    public static class MindExpansionTendencies
    {
        public const float HighShameThreshold = 50f;

        public static bool IsHighShame(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return MindExpansionApi.TryGetComponent(pawn, out comp) && comp.Shame >= HighShameThreshold;
        }

        public static float AvoidanceUrge(Comp_MindExpansion comp)
        {
            if (comp == null || !comp.IsEligible)
            {
                return 0f;
            }

            return Mathf.Clamp01((comp.Shame - HighShameThreshold) / (MindExpansionRules.MaxAxis - HighShameThreshold));
        }

        public static float CleaningUrge(Comp_MindExpansion comp)
        {
            return AvoidanceUrge(comp);
        }

        public static bool WantsAvoid(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return MindExpansionApi.TryGetComponent(pawn, out comp) && AvoidanceUrge(comp) > 0f;
        }

        public static bool WantsClean(Pawn pawn)
        {
            Comp_MindExpansion comp;
            return MindExpansionApi.TryGetComponent(pawn, out comp) && CleaningUrge(comp) > 0f;
        }
    }
}
