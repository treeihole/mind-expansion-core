using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion.Bridge
{
    public static class RjwBridge
    {
        public const float MaxNeedDelta = 0.05f;
        public const string RjwPackageId = "rim.job.world";

        private static bool installAttempted;
        private static bool installed;
        private static bool reflectionInitialized;
        private static bool reflectionReady;
        private static bool interfaceIncompatible;
        private static string incompatibleDetail = string.Empty;

        private static Type needSexType;
        private static Type xxxType;
        private static Type sexPropsType;
        private static MethodInfo isHumanMethod;
        private static MethodInfo isAsexualMethod;
        private static MethodInfo isNymphoMethod;

        internal static FieldInfo CountOfFappinField;
        internal static FieldInfo CountOfSexField;
        internal static FieldInfo CountOfSexWithHumanlikesField;
        internal static FieldInfo PropsPawnField;
        internal static FieldInfo PropsPartnerField;
        internal static PropertyInfo PropsSexTypeProperty;
        internal static FieldInfo PropsSexTypeField;
        internal static FieldInfo PropsIsRapeField;
        internal static FieldInfo PropsIsRapistField;
        internal static FieldInfo PropsIsWhoringField;
        internal static FieldInfo PropsIsMechImplantField;
        internal static MethodInfo PropsHasPartnerMethod;

        public static bool IsEnabled
        {
            get { return MindExpansionMod.Settings.EnableRjwBridge; }
        }

        public static bool IsInstalled
        {
            get { return installed; }
        }

        public static bool IsIncompatible
        {
            get { return interfaceIncompatible; }
        }

        public static string IncompatibleDetail
        {
            get { return incompatibleDetail ?? string.Empty; }
        }

        public static bool IsAvailable
        {
            get { return IsRjwLoaded() && EnsureReflectionReady() && !interfaceIncompatible; }
        }

        public static string StatusReasonKey
        {
            get
            {
                if (!IsRjwLoaded())
                {
                    return "ME_Settings_RjwStatus_NotLoaded";
                }

                if (!EnsureReflectionReady() || interfaceIncompatible)
                {
                    return "ME_Settings_RjwStatus_Incompatible";
                }

                return IsEnabled
                    ? "ME_Settings_RjwStatus_Active"
                    : "ME_Settings_RjwStatus_Disabled";
            }
        }

        private static bool EnsureReflectionReady()
        {
            if (reflectionInitialized)
            {
                return reflectionReady;
            }

            reflectionInitialized = true;
            if (!IsRjwLoaded())
            {
                reflectionReady = false;
                return false;
            }

            try
            {
                needSexType = AccessTools.TypeByName("rjw.Need_Sex");
                xxxType = AccessTools.TypeByName("rjw.xxx");
                sexPropsType = AccessTools.TypeByName("rjw.SexProps");
                if (needSexType == null || xxxType == null || sexPropsType == null)
                {
                    MarkIncompatible("Missing core RJW types (Need_Sex/xxx/SexProps)");
                    return false;
                }

                isHumanMethod = AccessTools.Method(xxxType, "is_human", new[] { typeof(Pawn) });
                isAsexualMethod = AccessTools.Method(xxxType, "is_asexual", new[] { typeof(Pawn) });
                isNymphoMethod = AccessTools.Method(xxxType, "is_nympho", new[] { typeof(Pawn) });

                CountOfFappinField = AccessTools.Field(xxxType, "CountOfFappin");
                CountOfSexField = AccessTools.Field(xxxType, "CountOfSex");
                CountOfSexWithHumanlikesField = AccessTools.Field(xxxType, "CountOfSexWithHumanlikes");

                PropsPawnField = AccessTools.Field(sexPropsType, "pawn");
                PropsPartnerField = AccessTools.Field(sexPropsType, "partner");
                PropsSexTypeProperty = AccessTools.Property(sexPropsType, "sexType");
                PropsSexTypeField = AccessTools.Field(sexPropsType, "sexType");
                PropsIsRapeField = AccessTools.Field(sexPropsType, "isRape");
                PropsIsRapistField = AccessTools.Field(sexPropsType, "isRapist");
                PropsIsWhoringField = AccessTools.Field(sexPropsType, "isWhoring");
                PropsIsMechImplantField = AccessTools.Field(sexPropsType, "isMechImplant");
                PropsHasPartnerMethod = AccessTools.Method(sexPropsType, "hasPartner");

                if (PropsPawnField == null || (PropsSexTypeProperty == null && PropsSexTypeField == null) || PropsHasPartnerMethod == null)
                {
                    MarkIncompatible("Missing required rjw.SexProps members");
                    return false;
                }

                reflectionReady = true;
                return true;
            }
            catch (Exception ex)
            {
                MarkIncompatible(ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static void MarkIncompatible(string detail)
        {
            reflectionReady = false;
            interfaceIncompatible = true;
            incompatibleDetail = detail ?? string.Empty;
            Log.WarningOnce("[MindExpansion] RJW bridge disabled due to incompatible RJW interface: " + incompatibleDetail, 0x4D450019);
        }

        private static Need FindSexNeed(Pawn pawn)
        {
            if (pawn == null || pawn.needs == null || !EnsureReflectionReady() || needSexType == null)
            {
                return null;
            }

            List<Need> allNeeds = pawn.needs.AllNeeds;
            if (allNeeds == null)
            {
                return null;
            }

            for (int i = 0; i < allNeeds.Count; i++)
            {
                Need n = allNeeds[i];
                if (n != null && needSexType.IsInstanceOfType(n))
                {
                    return n;
                }
            }

            return null;
        }

        public static bool TryGetSexNeedLevel(Pawn pawn, out float level)
        {
            level = 0f;
            if (!CanAccess(pawn))
            {
                return false;
            }

            try
            {
                Need need = FindSexNeed(pawn);
                if (need == null)
                {
                    return false;
                }

                level = need.CurLevel;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryAdjustSexNeed(Pawn pawn, float delta)
        {
            if (!CanAccess(pawn) || !MindExpansionRules.IsFinite(delta))
            {
                return false;
            }

            try
            {
                Need need = FindSexNeed(pawn);
                if (need == null)
                {
                    return false;
                }

                float before = need.CurLevel;
                if (!MindExpansionRules.IsFinite(before))
                {
                    return false;
                }

                float step = Mathf.Clamp(delta, -MaxNeedDelta, MaxNeedDelta);
                float after = Mathf.Clamp01(before + step);
                if (after == before)
                {
                    return false;
                }

                need.CurLevel = after;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsHuman(Pawn pawn)
        {
            return InvokeBoolQuery(pawn, isHumanMethod);
        }

        public static bool IsAsexual(Pawn pawn)
        {
            return InvokeBoolQuery(pawn, isAsexualMethod);
        }

        public static bool IsNympho(Pawn pawn)
        {
            return InvokeBoolQuery(pawn, isNymphoMethod);
        }

        private static bool InvokeBoolQuery(Pawn pawn, MethodInfo method)
        {
            if (!CanAccess(pawn) || method == null)
            {
                return false;
            }

            try
            {
                object res = method.Invoke(null, new object[] { pawn });
                return res is bool && (bool)res;
            }
            catch
            {
                return false;
            }
        }

        private static bool CanAccess(Pawn pawn)
        {
            return IsEnabled && IsAvailable && MindExpansionEligibility.IsEligibleAdult(pawn);
        }

        public static bool IsRjwLoaded()
        {
            try
            {
                List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
                if (mods != null)
                {
                    for (int i = 0; i < mods.Count; i++)
                    {
                        ModContentPack mod = mods[i];
                        if (mod != null && string.Equals(mod.PackageId, RjwPackageId, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }

                    // RunningModsListForReading is authoritative inside RimWorld; do not fall
                    // back to scanning unloaded assemblies when rim.job.world is disabled.
                    if (mods.Count > 0)
                    {
                        return false;
                    }
                }
            }
            catch
            {
                // Offline host without LoadedModManager: fall through to type probe.
            }

            return AccessTools.TypeByName("rjw.AfterSexUtility") != null;
        }

        /// <summary>
        /// Attaches the Prefix + Postfix pair to rjw.AfterSexUtility.UpdateRecords(SexProps)
        /// through runtime reflection. Must only be called when RJW is loaded. The handlers
        /// themselves bypass all work while Settings.EnableRjwBridge is false.
        /// </summary>
        public static bool InstallRuntimePatches(Harmony harmony)
        {
            if (installAttempted)
            {
                return installed;
            }

            installAttempted = true;
            if (harmony == null || !IsRjwLoaded() || !EnsureReflectionReady())
            {
                return false;
            }

            try
            {
                Type utilityType = AccessTools.TypeByName("rjw.AfterSexUtility");
                if (utilityType == null || sexPropsType == null)
                {
                    MarkIncompatible("rjw.AfterSexUtility or rjw.SexProps missing");
                    return false;
                }

                MethodInfo target = AccessTools.Method(utilityType, "UpdateRecords", new[] { sexPropsType });
                if (target == null)
                {
                    MarkIncompatible("rjw.AfterSexUtility.UpdateRecords(SexProps) not found");
                    Log.ErrorOnce(
                        MindExpansionText.T(
                            "ME_Log_RjwHookMissing",
                            "rjw.AfterSexUtility.UpdateRecords"),
                        0x4D450010);
                    return false;
                }

                MethodInfo prefix = AccessTools.Method(
                    typeof(RjwBridgeUpdateRecordsPatch),
                    "Prefix",
                    new[] { typeof(object) });
                MethodInfo postfix = AccessTools.Method(
                    typeof(RjwBridgeUpdateRecordsPatch),
                    "Postfix",
                    new[] { typeof(object) });
                if (prefix == null || postfix == null)
                {
                    Log.ErrorOnce(
                        MindExpansionText.T(
                            "ME_Log_RjwHookMissing",
                            "RjwBridgeUpdateRecordsPatch.Prefix/Postfix"),
                        0x4D450011);
                    return false;
                }

                harmony.Patch(target, new HarmonyMethod(prefix), new HarmonyMethod(postfix));
                installed = true;
                return true;
            }
            catch (Exception ex)
            {
                MarkIncompatible("Patch UpdateRecords threw " + ex.GetType().Name + ": " + ex.Message);
                Log.ErrorOnce(
                    MindExpansionText.T(
                        "ME_Log_RjwHookFailed",
                        "AfterSexUtility.UpdateRecords",
                        ex.GetType().Name,
                        ex.Message),
                    0x4D450012);
                return false;
            }
        }

        public static Pawn FindWitness(Pawn pawn, Pawn excludedPartner)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null)
            {
                return null;
            }

            try
            {
                Map map = pawn.Map;
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                Pawn best = null;
                float bestDistance = float.MaxValue;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn other = pawns[i];
                    if (other == null
                        || other == pawn
                        || other == excludedPartner
                        || !MindExpansionBehaviorRules.IsAwakeHumanlikeObserver(other))
                    {
                        continue;
                    }

                    if (!GenSight.LineOfSight(other.Position, pawn.Position, map, true))
                    {
                        continue;
                    }

                    float distance = other.Position.DistanceTo(pawn.Position);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = other;
                    }
                }

                return best;
            }
            catch
            {
                return null;
            }
        }
    }

    internal static class RjwBridgeUpdateRecordsPatch
    {
        private sealed class RecordSnapshot
        {
            public int PawnFappin;
            public int PawnSex;
            public int PawnHumanlike;
            public int PartnerFappin;
            public int PartnerSex;
            public int PartnerHumanlike;
        }

        private static readonly Dictionary<object, RecordSnapshot> Snapshots =
            new Dictionary<object, RecordSnapshot>();

        public static void Prefix(object __0)
        {
            object props = __0;
            Pawn pawn = ReadPawn(props, RjwBridge.PropsPawnField);
            if (!RjwBridge.IsEnabled || !RjwBridge.IsAvailable || props == null || pawn == null)
            {
                if (props != null)
                {
                    Snapshots.Remove(props);
                }

                return;
            }

            try
            {
                if (Snapshots.Count > 16)
                {
                    Snapshots.Clear();
                }

                Snapshots[props] = Capture(props, pawn);
            }
            catch
            {
                Snapshots.Remove(props);
            }
        }

        public static void Postfix(object __0)
        {
            object props = __0;
            if (props == null)
            {
                return;
            }

            RecordSnapshot before;
            if (!Snapshots.TryGetValue(props, out before))
            {
                return;
            }

            Snapshots.Remove(props);
            if (!RjwBridge.IsEnabled || !RjwBridge.IsAvailable)
            {
                return;
            }

            try
            {
                Pawn pawn = ReadPawn(props, RjwBridge.PropsPawnField);
                RecordSnapshot after = Capture(props, pawn);
                HandleCompletedUpdate(props, pawn, before, after);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(
                    MindExpansionText.T(
                        "ME_Log_RjwBridgeFailed",
                        ex.GetType().Name,
                        ex.Message),
                    0x4D450013);
            }
        }

        private static Pawn ReadPawn(object props, FieldInfo field)
        {
            if (props == null || field == null) return null;
            return field.GetValue(props) as Pawn;
        }

        private static bool ReadBool(object props, FieldInfo field)
        {
            if (props == null || field == null) return false;
            object v = field.GetValue(props);
            return v is bool && (bool)v;
        }

        private static bool ReadHasPartner(object props)
        {
            if (props == null || RjwBridge.PropsHasPartnerMethod == null) return false;
            object v = RjwBridge.PropsHasPartnerMethod.Invoke(props, null);
            return v is bool && (bool)v;
        }

        private static string ReadSexTypeName(object props)
        {
            if (props == null) return string.Empty;
            object v = RjwBridge.PropsSexTypeProperty != null
                ? RjwBridge.PropsSexTypeProperty.GetValue(props, null)
                : (RjwBridge.PropsSexTypeField != null ? RjwBridge.PropsSexTypeField.GetValue(props) : null);
            return v != null ? v.ToString() : string.Empty;
        }

        private static RecordDef ReadRecordDef(FieldInfo field)
        {
            return field != null ? field.GetValue(null) as RecordDef : null;
        }

        private static RecordSnapshot Capture(object props, Pawn pawn)
        {
            RecordSnapshot snapshot = new RecordSnapshot();
            RecordDef fappinDef = ReadRecordDef(RjwBridge.CountOfFappinField);
            RecordDef sexDef = ReadRecordDef(RjwBridge.CountOfSexField);
            RecordDef humanDef = ReadRecordDef(RjwBridge.CountOfSexWithHumanlikesField);

            if (pawn != null && pawn.records != null)
            {
                snapshot.PawnFappin = RecordCount(pawn, fappinDef);
                snapshot.PawnSex = RecordCount(pawn, sexDef);
                snapshot.PawnHumanlike = RecordCount(pawn, humanDef);
            }

            Pawn partner = ReadPawn(props, RjwBridge.PropsPartnerField);
            if (partner != null && partner != pawn && partner.records != null)
            {
                snapshot.PartnerFappin = RecordCount(partner, fappinDef);
                snapshot.PartnerSex = RecordCount(partner, sexDef);
                snapshot.PartnerHumanlike = RecordCount(partner, humanDef);
            }

            return snapshot;
        }

        private static int RecordCount(Pawn pawn, RecordDef def)
        {
            if (pawn == null || pawn.records == null || def == null)
            {
                return 0;
            }

            return pawn.records.GetAsInt(def);
        }

        private static void HandleCompletedUpdate(
            object props,
            Pawn pawn,
            RecordSnapshot before,
            RecordSnapshot after)
        {
            if (pawn == null)
            {
                return;
            }

            string sexTypeName = ReadSexTypeName(props);
            bool isRape = ReadBool(props, RjwBridge.PropsIsRapeField);
            bool isRapist = ReadBool(props, RjwBridge.PropsIsRapistField);
            bool isWhoring = ReadBool(props, RjwBridge.PropsIsWhoringField);
            bool isMechImplant = ReadBool(props, RjwBridge.PropsIsMechImplantField);
            bool hasPartner = ReadHasPartner(props);

            if (string.Equals(sexTypeName, "Masturbation", StringComparison.Ordinal))
            {
                if (after.PawnFappin <= before.PawnFappin)
                {
                    return;
                }

                if (isRape || isRapist || isWhoring || isMechImplant || hasPartner)
                {
                    return;
                }

                if (!MindExpansionEligibility.IsEligibleAdult(pawn))
                {
                    return;
                }

                Pawn witness = RjwBridge.FindWitness(pawn, null);
                int tick = CurrentTick();
                MindExpansionApi.RecordExperience(
                    pawn,
                    new MindExpansionExperienceRequest
                    {
                        SourceId = "rjw.solo",
                        ExperienceKind = MindExpansionExperienceKind.SoloIntimate,
                        Intensity = 1f,
                        IsPublicOrWitnessed = witness != null,
                        WitnessPawn = witness,
                        PartnerOrGuidePawn = null,
                        HasCognitiveGuidanceEvidence = false,
                        DedupeKey = "rjw|" + tick + "|solo|" + pawn.thingIDNumber,
                        ReasonKey = "ME_Reason_RjwSolo"
                    });
                return;
            }

            if (!hasPartner || isRape || isRapist || isWhoring || isMechImplant)
            {
                return;
            }

            Pawn partner = ReadPawn(props, RjwBridge.PropsPartnerField);
            if (partner == null || partner == pawn)
            {
                return;
            }

            if (string.IsNullOrEmpty(sexTypeName) || string.Equals(sexTypeName, "None", StringComparison.Ordinal))
            {
                return;
            }

            if (!MindExpansionEligibility.IsEligibleAdult(pawn)
                || !MindExpansionEligibility.IsEligibleAdult(partner))
            {
                return;
            }

            bool pawnRecordsIncreased = after.PawnSex > before.PawnSex
                && after.PawnHumanlike > before.PawnHumanlike;
            bool partnerRecordsIncreased = after.PartnerSex > before.PartnerSex
                && after.PartnerHumanlike > before.PartnerHumanlike;
            if (!pawnRecordsIncreased || !partnerRecordsIncreased)
            {
                return;
            }

            Pawn pairWitness = RjwBridge.FindWitness(pawn, partner);
            int nowTick = CurrentTick();
            int firstId = Mathf.Min(pawn.thingIDNumber, partner.thingIDNumber);
            int secondId = Mathf.Max(pawn.thingIDNumber, partner.thingIDNumber);
            string dedupeKey = "rjw|" + nowTick + "|partner|" + firstId + "|" + secondId;

            MindExpansionApi.RecordExperience(
                pawn,
                new MindExpansionExperienceRequest
                {
                    SourceId = "rjw.consensual_partner",
                    ExperienceKind = MindExpansionExperienceKind.ConsensualPartner,
                    Intensity = 1f,
                    IsPublicOrWitnessed = pairWitness != null,
                    WitnessPawn = pairWitness,
                    PartnerOrGuidePawn = partner,
                    HasCognitiveGuidanceEvidence = false,
                    DedupeKey = dedupeKey,
                    ReasonKey = "ME_Reason_RjwPartner"
                });

            MindExpansionApi.RecordExperience(
                partner,
                new MindExpansionExperienceRequest
                {
                    SourceId = "rjw.consensual_partner",
                    ExperienceKind = MindExpansionExperienceKind.ConsensualPartner,
                    Intensity = 1f,
                    IsPublicOrWitnessed = pairWitness != null,
                    WitnessPawn = pairWitness,
                    PartnerOrGuidePawn = pawn,
                    HasCognitiveGuidanceEvidence = false,
                    DedupeKey = dedupeKey,
                    ReasonKey = "ME_Reason_RjwPartner"
                });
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
}
