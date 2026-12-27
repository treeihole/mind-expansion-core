using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MindExpansion.Bridge;
using MindExpansion.Providers;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MindExpansion.Patches
{
    [HarmonyPatch(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawColonist))]
    internal static class Patch_ColonistBar_DrawColonist
    {
        [HarmonyPostfix]
        private static void Postfix(Rect rect, Pawn colonist, Map pawnMap, bool highlight, bool reordering)
        {
            MindExpansionProviders.DrawPortraitOverlays(colonist, rect);
        }
    }

    [HarmonyPatch(typeof(InspectPaneFiller), nameof(InspectPaneFiller.DoPaneContentsFor))]
    internal static class Patch_InspectPaneFiller_DoPaneContentsFor
    {
        [HarmonyPostfix]
        private static void Postfix(ISelectable sel, Rect rect)
        {
            MindExpansionProviders.DrawInspectorSkins(sel, rect);
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    internal static class Patch_Pawn_GetGizmos
    {
        [HarmonyPostfix]
        private static void Postfix(Pawn __instance, ref IEnumerable<Gizmo> __result)
        {
            if (__instance == null || __result == null)
            {
                return;
            }

            __result = MindExpansionProviders.ApplyGizmoOverrides(__instance, __result);
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
    internal static class Patch_PawnJobTracker_StartJob
    {
        private static readonly FieldInfo PawnField = AccessTools.Field(typeof(Pawn_JobTracker), "pawn");

        [HarmonyPrefix]
        private static bool Prefix(Pawn_JobTracker __instance, Job newJob)
        {
            if (__instance == null || newJob == null)
            {
                return true;
            }

            if (PawnField == null)
            {
                Log.ErrorOnce(
                    MindExpansionText.T("ME_Log_LucidFieldMissing", "Pawn_JobTracker.pawn"),
                    0x4D450001);
                return true;
            }

            Pawn pawn = PawnField != null ? PawnField.GetValue(__instance) as Pawn : null;
            if (pawn == null || pawn.Dead || pawn.Downed)
            {
                return true;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsActionRestricted)
            {
                return true;
            }

            return MindExpansionLucidRules.IsAllowedWhileLucid(pawn, newJob);
        }
    }

    [HarmonyPatch(typeof(MentalStateHandler), nameof(MentalStateHandler.TryStartMentalState))]
    internal static class Patch_MentalStateHandler_TryStartMentalState
    {
        private static readonly FieldInfo PawnField = AccessTools.Field(typeof(MentalStateHandler), "pawn");

        [HarmonyPrefix]
        private static bool Prefix(MentalStateHandler __instance, MentalStateDef stateDef)
        {
            if (__instance == null || stateDef == null)
            {
                return true;
            }

            if (PawnField == null)
            {
                Log.ErrorOnce(
                    MindExpansionText.T("ME_Log_LucidFieldMissing", "MentalStateHandler.pawn"),
                    0x4D450002);
                return true;
            }

            Pawn pawn = PawnField != null ? PawnField.GetValue(__instance) as Pawn : null;
            if (pawn == null || pawn.Dead || pawn.Downed)
            {
                return true;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsActionRestricted)
            {
                return true;
            }

            return !IsBlockedMentalState(stateDef);
        }

        private static bool IsBlockedMentalState(MentalStateDef stateDef)
        {
            if (stateDef.category == MentalStateCategory.Aggro)
            {
                return true;
            }

            string defName = stateDef.defName ?? string.Empty;
            return defName.IndexOf("Flee", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("Berserk", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.CheckForStateChange))]
    internal static class Patch_PawnHealthTracker_CheckForStateChange
    {
        private static readonly FieldInfo PawnField = AccessTools.Field(typeof(Pawn_HealthTracker), "pawn");

        [HarmonyPostfix]
        private static void Postfix(Pawn_HealthTracker __instance)
        {
            if (__instance == null
                || PawnField == null
                || Scribe.mode != LoadSaveMode.Inactive)
            {
                return;
            }

            Pawn pawn = PawnField.GetValue(__instance) as Pawn;
            if (pawn == null
                || pawn.Dead
                || !pawn.Spawned
                || pawn.Map == null)
            {
                return;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null)
            {
                return;
            }

            comp.SyncEffectiveLucid();
            if (pawn.Downed
                || pawn.jobs == null
                || pawn.InMentalState)
            {
                return;
            }

            comp.RefreshRestrictionState();
        }
    }

    /// <summary>
    /// Vanilla joy weight. Only multiplies an existing positive weight of Social or
    /// Meditative / private-room givers for an eligible, non-drafted, normally idle adult.
    /// A zero weight from vanilla or another mod is always left untouched.
    /// </summary>
    [HarmonyPatch(typeof(JoyGiver), nameof(JoyGiver.GetChance))]
    internal static class Patch_JoyGiver_GetChance
    {
        [HarmonyPostfix]
        private static void Postfix(JoyGiver __instance, Pawn pawn, ref float __result)
        {
            if (__instance == null
                || __instance.def == null
                || pawn == null
                || !MindExpansionRules.IsFinite(__result)
                || __result <= 0f)
            {
                return;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                return;
            }

            JoyKindDef joyKind = __instance.def.joyKind;
            bool privateRoomGiver = __instance is JoyGiver_InPrivateRoom;
            float factor = 1f;
            if (MindExpansionBehaviorRules.IsNormalIdleContext(pawn)
                && (joyKind == JoyKindDefOf.Social
                    || joyKind == JoyKindDefOf.Meditative
                    || privateRoomGiver))
            {
                factor = MindExpansionBehaviorRules.GetJoyFactor(comp, joyKind, privateRoomGiver);
            }
            // R1 migration: old Erosion's social joy weight applies to any already-positive
            // social giver; legacy Core idle/scenario filtering above remains unchanged.
            if (joyKind == JoyKindDefOf.Social)
            {
                factor *= comp.GetCultivationSocialJoyFactor();
            }
            if (factor != 1f)
            {
                __result *= factor;
            }
        }
    }

    /// <summary>
    /// Vanilla chitchat weight. Multiplies on top of the original result only when it is
    /// already positive, so ASFR's own chitchat patch and any other mod's zero weight
    /// compose without conflict.
    /// </summary>
    [HarmonyPatch(typeof(InteractionWorker_Chitchat), nameof(InteractionWorker_Chitchat.RandomSelectionWeight))]
    internal static class Patch_InteractionWorker_Chitchat_RandomSelectionWeight
    {
        [HarmonyPostfix]
        private static void Postfix(Pawn initiator, Pawn recipient, ref float __result)
        {
            if (__result <= 0f
                || !MindExpansionRules.IsFinite(__result)
                || initiator == null
                || recipient == null)
            {
                return;
            }

            Comp_MindExpansion comp = initiator.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                return;
            }

            int now = CurrentTick();
            float factor = MindExpansionBehaviorRules.GetChitchatFactor(comp, recipient, now);
            if (factor != 1f)
            {
                __result *= factor;
            }
        }

        private static int CurrentTick()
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
    }

    /// <summary>
    /// RJW autonomous choice hooks, installed via runtime reflection only when RJW is loaded:
    ///  - Postfix rjw.ThinkNode_ChancePerHour_Fappin.MtbHours(Pawn) adjusts the mean time
    ///    between autonomous attempts in [0.45x, 2.2x] without touching eligibility or cooldowns.
    ///  - Postfix rjw.CasualSex_Helper.ScoreSexSpot(...) adds privacy / visibility terms to
    ///    the candidate score; vanilla danger and water penalties remain intact.
    /// The job giver itself is never intercepted so a generated Job is never discarded after
    /// RJW has already consumed its cooldown.
    /// </summary>
    internal static class RjwAutonomousPatches
    {
        private static bool installAttempted;
        private static bool installed;

        public static bool Install(Harmony harmony)
        {
            if (installAttempted)
            {
                return installed;
            }

            installAttempted = true;
            if (harmony == null)
            {
                return false;
            }

            bool any = false;
            try
            {
                Type chanceType = AccessTools.TypeByName("rjw.ThinkNode_ChancePerHour_Fappin");
                if (chanceType != null)
                {
                    MethodInfo mtb = AccessTools.Method(chanceType, "MtbHours", new[] { typeof(Pawn) });
                    MethodInfo fappinPostfix = AccessTools.Method(
                        typeof(RjwAutonomousPatches),
                        nameof(FappinMtbPostfix),
                        new[] { typeof(Pawn), typeof(float).MakeByRefType() });
                    if (mtb != null && fappinPostfix != null)
                    {
                        harmony.Patch(mtb, postfix: new HarmonyMethod(fappinPostfix));
                        any = true;
                    }
                    else
                    {
                        Log.ErrorOnce(
                            MindExpansionText.T("ME_Log_RjwHookMissing", "ThinkNode_ChancePerHour_Fappin.MtbHours"),
                            0x4D450014);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(
                    MindExpansionText.T(
                        "ME_Log_RjwHookFailed",
                        "ThinkNode_ChancePerHour_Fappin.MtbHours",
                        ex.GetType().Name,
                        ex.Message),
                    0x4D450015);
            }

            try
            {
                Type helperType = AccessTools.TypeByName("rjw.CasualSex_Helper");
                if (helperType != null)
                {
                    MethodInfo score = AccessTools.Method(
                        helperType,
                        "ScoreSexSpot",
                        new[]
                        {
                            typeof(List<Pawn>),
                            typeof(int),
                            typeof(IntVec3),
                            typeof(Pawn),
                            typeof(Pawn),
                            typeof(bool)
                        });
                    MethodInfo scorePostfix = AccessTools.Method(
                        typeof(RjwAutonomousPatches),
                        nameof(ScoreSexSpotPostfix),
                        new[]
                        {
                            typeof(List<Pawn>),
                            typeof(int),
                            typeof(IntVec3),
                            typeof(Pawn),
                            typeof(Pawn),
                            typeof(bool),
                            typeof(int).MakeByRefType()
                        });
                    if (score != null && scorePostfix != null)
                    {
                        harmony.Patch(score, postfix: new HarmonyMethod(scorePostfix));
                        any = true;
                    }
                    else
                    {
                        Log.ErrorOnce(
                            MindExpansionText.T("ME_Log_RjwHookMissing", "CasualSex_Helper.ScoreSexSpot"),
                            0x4D450016);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(
                    MindExpansionText.T(
                        "ME_Log_RjwHookFailed",
                        "CasualSex_Helper.ScoreSexSpot",
                        ex.GetType().Name,
                        ex.Message),
                    0x4D450017);
            }

            installed = any;
            return installed;
        }

        private static void FappinMtbPostfix(Pawn p, ref float __result)
        {
            if (p == null
                || !RjwBridge.IsEnabled
                || !MindExpansionRules.IsFinite(__result)
                || __result <= 0f)
            {
                return;
            }

            Comp_MindExpansion comp = p.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                return;
            }

            float factor = MindExpansionBehaviorRules.GetRjwMtbFactor(comp);
            if (factor != 1f)
            {
                __result *= factor;
            }
        }

        private static void ScoreSexSpotPostfix(
            List<Pawn> otherPawns,
            int doorCount,
            IntVec3 cell,
            Pawn pawn,
            Pawn partner,
            bool isExhibitionist,
            ref int __result)
        {
            if (pawn == null || !RjwBridge.IsEnabled)
            {
                return;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                return;
            }

            int adjustment = MindExpansionBehaviorRules.GetSexSpotAdjustment(
                comp,
                otherPawns,
                doorCount,
                cell,
                pawn,
                partner,
                isExhibitionist);
            if (adjustment != 0)
            {
                __result += adjustment;
            }
        }
    }
}
