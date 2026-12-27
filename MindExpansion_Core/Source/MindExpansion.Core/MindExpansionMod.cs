using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MindExpansion.Bridge;
using MindExpansion.UI;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion
{
    public class MindExpansionSettings : ModSettings
    {
        public const int CurrentDecaySettingsVersion = 2;
        public const float LegacyShameDecayPerHour = 2f;
        public const float LegacyCorruptionDecayPerDay = 1.5f;
        public const float LegacyBrainwashingDecayPerDay = 2f;

        public float ShameDecayPerHour = 0f;
        public float CorruptionDecayPerDay = 0f;
        public float BrainwashingDecayPerDay = 0f;
        public bool EnableRjwBridge = true;
        public int DecaySettingsVersion = CurrentDecaySettingsVersion;

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                // Always write decay fields and the version marker (forceSave: true) so an
                // explicit 0 is never confused with a missing key and an intentional return
                // to legacy numbers (2 / 1.5 / 2) is never overwritten on the next load.
                Scribe_Values.Look(ref ShameDecayPerHour, "ME_ShameDecayPerHour", 0f, true);
                Scribe_Values.Look(ref CorruptionDecayPerDay, "ME_CorruptionDecayPerDay", 0f, true);
                Scribe_Values.Look(ref BrainwashingDecayPerDay, "ME_BrainwashingDecayPerDay", 0f, true);
                Scribe_Values.Look(ref EnableRjwBridge, "ME_EnableRjwBridge", true, true);
                Scribe_Values.Look(
                    ref DecaySettingsVersion,
                    "ME_DecaySettingsVersion",
                    CurrentDecaySettingsVersion,
                    true);
                return;
            }

            if (Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }

            // Load raw values with NaN / -1 sentinels so a missing key can never be
            // confused with an explicit player value (in particular an explicit 0).
            float loadedShame = float.NaN;
            float loadedCorruption = float.NaN;
            float loadedBrainwashing = float.NaN;
            int loadedVersion = 0;
            bool loadedBridge = EnableRjwBridge;
            Scribe_Values.Look(ref loadedShame, "ME_ShameDecayPerHour", float.NaN);
            Scribe_Values.Look(ref loadedCorruption, "ME_CorruptionDecayPerDay", float.NaN);
            Scribe_Values.Look(ref loadedBrainwashing, "ME_BrainwashingDecayPerDay", float.NaN);
            Scribe_Values.Look(ref loadedVersion, "ME_DecaySettingsVersion", 0);
            Scribe_Values.Look(ref loadedBridge, "ME_EnableRjwBridge", true);
            EnableRjwBridge = loadedBridge;

            float shame;
            float corruption;
            float brainwashing;
            int version;
            ResolveDecayMigration(
                loadedVersion,
                loadedShame,
                loadedCorruption,
                loadedBrainwashing,
                out shame,
                out corruption,
                out brainwashing,
                out version);
            ShameDecayPerHour = SanitizeFinite(shame, 0f, 0f, 10f);
            CorruptionDecayPerDay = SanitizeFinite(corruption, 0f, 0f, 5f);
            BrainwashingDecayPerDay = SanitizeFinite(brainwashing, 0f, 0f, 5f);
            DecaySettingsVersion = version;
        }

        /// <summary>
        /// Pure migration rule used by ExposeData and the QA harness.
        /// Missing keys arrive as NaN. A legacy config (no version key) whose three values
        /// are still exactly the old defaults is migrated to 0; any other value, including
        /// an explicit 0 or a custom slow value, is preserved. Once a version key exists the
        /// player's values are never rewritten.
        /// </summary>
        public static void ResolveDecayMigration(
            int loadedVersion,
            float loadedShame,
            float loadedCorruption,
            float loadedBrainwashing,
            out float shame,
            out float corruption,
            out float brainwashing,
            out int version)
        {
            bool hasShame = MindExpansionRules.IsFinite(loadedShame);
            bool hasCorruption = MindExpansionRules.IsFinite(loadedCorruption);
            bool hasBrainwashing = MindExpansionRules.IsFinite(loadedBrainwashing);
            float shameValue = hasShame ? loadedShame : 0f;
            float corruptionValue = hasCorruption ? loadedCorruption : 0f;
            float brainwashingValue = hasBrainwashing ? loadedBrainwashing : 0f;

            bool hasVersion = loadedVersion >= 1;
            bool legacyDefaults = !hasVersion
                && hasShame
                && hasCorruption
                && hasBrainwashing
                && IsNear(shameValue, LegacyShameDecayPerHour)
                && IsNear(corruptionValue, LegacyCorruptionDecayPerDay)
                && IsNear(brainwashingValue, LegacyBrainwashingDecayPerDay);
            if (legacyDefaults)
            {
                shameValue = 0f;
                corruptionValue = 0f;
                brainwashingValue = 0f;
            }

            shame = shameValue;
            corruption = corruptionValue;
            brainwashing = brainwashingValue;
            version = CurrentDecaySettingsVersion;
        }

        private static bool IsNear(float value, float expected)
        {
            return Mathf.Abs(value - expected) <= 0.0001f;
        }

        private static float SanitizeFinite(float value, float fallback, float min, float max)
        {
            if (!MindExpansionRules.IsFinite(value))
            {
                return fallback;
            }

            return Mathf.Clamp(value, min, max);
        }
    }

    public class MindExpansionMod : Mod
    {
        private static MindExpansionSettings settings;

        public MindExpansionMod(ModContentPack content) : base(content)
        {
            settings = GetSettings<MindExpansionSettings>();
        }

        public static MindExpansionSettings Settings
        {
            get
            {
                if (settings == null)
                {
                    try
                    {
                        MindExpansionMod mod = LoadedModManager.GetMod<MindExpansionMod>();
                        if (mod != null)
                        {
                            settings = mod.GetSettings<MindExpansionSettings>();
                        }
                    }
                    catch
                    {
                        settings = null;
                    }

                    if (settings == null)
                    {
                        settings = new MindExpansionSettings();
                    }
                }

                return settings;
            }
        }

        public override string SettingsCategory()
        {
            return MindExpansionText.T("ME_Settings_Category");
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            MindExpansionSettings current = Settings;
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);

            current.ShameDecayPerHour = DrawSlider(
                listing,
                MindExpansionText.T("ME_Settings_ShameDecayPerHour"),
                current.ShameDecayPerHour,
                0f,
                10f);
            current.CorruptionDecayPerDay = DrawSlider(
                listing,
                MindExpansionText.T("ME_Settings_CorruptionDecayPerDay"),
                current.CorruptionDecayPerDay,
                0f,
                5f);
            current.BrainwashingDecayPerDay = DrawSlider(
                listing,
                MindExpansionText.T("ME_Settings_BrainwashingDecayPerDay"),
                current.BrainwashingDecayPerDay,
                0f,
                5f);

            listing.Gap(6f);
            Rect bridgeRow = listing.GetRect(26f);
            Widgets.CheckboxLabeled(
                bridgeRow,
                MindExpansionText.T("ME_Settings_EnableRjwBridge"),
                ref current.EnableRjwBridge);

            Rect statusRow = listing.GetRect(40f);
            string statusText = MindExpansionText.T(RjwBridge.StatusReasonKey);
            if (RjwBridge.IsIncompatible && !string.IsNullOrEmpty(RjwBridge.IncompatibleDetail))
            {
                statusText = statusText + " (" + RjwBridge.IncompatibleDetail + ")";
            }
            GUI.color = RjwBridge.IsAvailable ? Color.white : Color.gray;
            Widgets.Label(statusRow, statusText);
            GUI.color = Color.white;

            listing.End();
        }

        private static float DrawSlider(Listing_Standard listing, string label, float value, float min, float max)
        {
            Rect row = listing.GetRect(28f);
            Rect labelRect = new Rect(row.x, row.y, row.width * 0.55f, row.height);
            Rect sliderRect = new Rect(row.x + row.width * 0.57f, row.y, row.width * 0.40f, row.height);
            Widgets.Label(
                labelRect,
                label + "  " + value.ToString("0.0##", CultureInfo.InvariantCulture));
            Widgets.HorizontalSlider(sliderRect, ref value, new FloatRange(min, max), null, 0.1f);
            listing.Gap(2f);
            return value;
        }
    }

    [StaticConstructorOnStartup]
    internal static class MindExpansionBootstrap
    {
        static MindExpansionBootstrap()
        {
            try
            {
                LocalizeOwnDefLabels();
                AddToHumanlikeDefinitions();
                MindExpansionCultivationLocalization.Apply();
            }
            catch (Exception ex)
            {
                Log.Error(MindExpansionText.T(
                    "ME_Log_BootstrapFailed",
                    "defs",
                    ex.GetType().Name,
                    ex.Message));
            }

            try
            {
                Harmony harmony = new Harmony("xp.mindexpansion.core");
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                MindExpansionCultivationLocalization.CheckConsumerCompatibility();

                // RJW hooks are attached through runtime reflection only when the RJW mod
                // is actually loaded. A missing RJW never blocks Core startup.
                if (RjwBridge.IsRjwLoaded())
                {
                    RjwBridge.InstallRuntimePatches(harmony);
                    MindExpansion.Patches.RjwAutonomousPatches.Install(harmony);
                }
            }
            catch (Exception ex)
            {
                Log.Error(MindExpansionText.T(
                    "ME_Log_BootstrapFailed",
                    "harmony",
                    ex.GetType().Name,
                    ex.Message));
            }
        }

        private static void LocalizeOwnDefLabels()
        {
            ThoughtDef shame = DefDatabase<ThoughtDef>.GetNamedSilentFail(
                MindExpansionDefNames.ShameMoodThought);
            if (shame != null)
            {
                for (int i = 0; i < shame.stages.Count; i++)
                {
                    string key = MindExpansionText.ShameMoodLabelKey(i);
                    if (key != null)
                    {
                        shame.stages[i].label = MindExpansionText.T(key);
                    }
                }
            }

            ThoughtDef soothing = DefDatabase<ThoughtDef>.GetNamedSilentFail(
                MindExpansionDefNames.SoothingMoodThought);
            if (soothing != null && soothing.stages.Count > 0)
            {
                soothing.stages[0].label = MindExpansionText.T("ME_Thought_Soothing");
            }

            HediffDef hediff = DefDatabase<HediffDef>.GetNamedSilentFail(
                MindExpansionDefNames.GentleSoothingHediff);
            if (hediff != null)
            {
                hediff.label = MindExpansionText.T("ME_Hediff_GentleSoothing");
                hediff.description = MindExpansionText.T("ME_Hediff_GentleSoothing_Desc");
            }

            // Time limited experience memories: labels and descriptions live in the
            // external Keyed language files so other languages keep the XML fallback.
            string[] memoryDefNames = MindExpansionDefNames.ExperienceMemoryDefNames;
            for (int i = 0; i < memoryDefNames.Length; i++)
            {
                ThoughtDef memoryDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(memoryDefNames[i]);
                if (memoryDef == null)
                {
                    continue;
                }

                string baseKey = "ME_Thought_" + memoryDefNames[i].Substring(3);
                bool multiStage = memoryDef.stages.Count > 1;
                for (int stageIndex = 0; stageIndex < memoryDef.stages.Count; stageIndex++)
                {
                    string labelKey = multiStage
                        ? baseKey + "_" + stageIndex
                        : baseKey;
                    if (Translator.CanTranslate(labelKey))
                    {
                        memoryDef.stages[stageIndex].label = MindExpansionText.T(labelKey);
                    }

                    string descKey = labelKey + "_Desc";
                    if (Translator.CanTranslate(descKey))
                    {
                        memoryDef.stages[stageIndex].description = MindExpansionText.T(descKey);
                    }
                }
            }
        }

        private static void AddToHumanlikeDefinitions()
        {
            IReadOnlyList<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def == null
                    || def.category != ThingCategory.Pawn
                    || def.race == null
                    || !def.race.Humanlike)
                {
                    continue;
                }

                if (def.comps == null)
                {
                    def.comps = new List<CompProperties>();
                }

                bool hasComp = false;
                for (int j = 0; j < def.comps.Count; j++)
                {
                    if (def.comps[j] != null && def.comps[j].compClass == typeof(Comp_MindExpansion))
                    {
                        hasComp = true;
                        break;
                    }
                }

                if (!hasComp)
                {
                    def.comps.Add(new CompProperties_MindExpansion());
                }

                if (def.inspectorTabs == null)
                {
                    def.inspectorTabs = new List<Type>();
                }

                if (!def.inspectorTabs.Contains(typeof(ITab_MindExpansion)))
                {
                    def.inspectorTabs.Add(typeof(ITab_MindExpansion));
                }

                if (def.inspectorTabsResolved == null)
                {
                    def.inspectorTabsResolved = new List<InspectTabBase>();
                }

                bool hasTab = false;
                for (int j = 0; j < def.inspectorTabsResolved.Count; j++)
                {
                    if (def.inspectorTabsResolved[j] is ITab_MindExpansion)
                    {
                        hasTab = true;
                        break;
                    }
                }

                if (!hasTab)
                {
                    def.inspectorTabsResolved.Add(
                        InspectTabManager.GetSharedInstance(typeof(ITab_MindExpansion)));
                }
            }
        }
    }
}
