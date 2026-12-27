using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace MindExpansion
{
    internal static class MindExpansionCultivationLocalization
    {
        private sealed class DefText
        {
            public string DefName;
            public string Key;
            public DefText(string defName, string key) { DefName = defName; Key = key; }
        }

        private static readonly DefText[] Hediffs =
        {
            new DefText("ME_Erosion_Sediment", "Sediment"),
            new DefText("ME_Erosion_InductionEcho", "InductionEcho"),
            new DefText("ME_Erosion_DebridementRecovery", "Recovery"),
            new DefText("ME_Echo_MechanicalFocus", "EchoMechanicalFocus"),
            new DefText("ME_Echo_SocialDetachment", "EchoSocialDetachment"),
            new DefText("ME_Echo_FrequencyAffinity", "EchoFrequencyAffinity"),
            new DefText("ME_Echo_ShallowRest", "EchoShallowRest"),
            new DefText("ME_Echo_BriefTrance", "EchoBriefTrance"),
            new DefText("ME_Echo_SelflessLabor", "EchoSelflessLabor")
        };

        private static readonly DefText[] Jobs =
        {
            new DefText("ME_Erosion_SoothePawn", "Soothe"),
            new DefText("ME_Erosion_InducePawn", "Induce"),
            new DefText("ME_Erosion_TuneEmanator", "Tune")
        };

        public static void Apply()
        {
            for (int i = 0; i < Hediffs.Length; i++)
            {
                HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(Hediffs[i].DefName);
                if (def == null) continue;
                def.label = MindExpansionText.T("ME_R1_Def_" + Hediffs[i].Key + "_Label");
                def.description = MindExpansionText.T("ME_R1_Def_" + Hediffs[i].Key + "_Desc");
            }
            for (int i = 0; i < Jobs.Length; i++)
            {
                JobDef def = DefDatabase<JobDef>.GetNamedSilentFail(Jobs[i].DefName);
                if (def != null) def.reportString = MindExpansionText.T("ME_R1_Job_" + Jobs[i].Key);
            }
            RecipeDef recipe = DefDatabase<RecipeDef>.GetNamedSilentFail("ME_Erosion_Recipe_CognitiveDebridement");
            if (recipe != null)
            {
                recipe.label = MindExpansionText.T("ME_R1_Recipe_Debridement_Label");
                recipe.description = MindExpansionText.T("ME_R1_Recipe_Debridement_Desc");
                recipe.jobString = MindExpansionText.T("ME_R1_Recipe_Debridement_Job");
            }
            ThoughtDef induction = DefDatabase<ThoughtDef>.GetNamedSilentFail("ME_Erosion_InductionMood");
            if (induction != null)
            {
                for (int i = 0; i < induction.stages.Count; i++)
                {
                    induction.stages[i].label = MindExpansionText.T("ME_R1_Thought_Induction_Label_" + i);
                    induction.stages[i].description = MindExpansionText.T("ME_R1_Thought_Induction_Desc_" + i);
                }
            }
            ThoughtDef overclock = DefDatabase<ThoughtDef>.GetNamedSilentFail("ME_Erosion_OverclockEmanatorMood");
            if (overclock != null && overclock.stages.Count > 0)
            {
                overclock.stages[0].label = MindExpansionText.T("ME_R1_Thought_Overclock_Label_0");
                overclock.stages[0].description = MindExpansionText.T("ME_R1_Thought_Overclock_Desc_0");
            }
            ThoughtDef attachment = DefDatabase<ThoughtDef>.GetNamedSilentFail("ME_R1_AttachmentMood");
            if (attachment != null)
            {
                for (int i = 0; i < attachment.stages.Count; i++)
                {
                    attachment.stages[i].label = MindExpansionText.T("ME_R1_Thought_Attachment_Label_" + i);
                    attachment.stages[i].description = MindExpansionText.T("ME_R1_Thought_Attachment_Desc_" + i);
                }
            }
            ThingDef pod = DefDatabase<ThingDef>.GetNamedSilentFail("BiosculpterPod");
            if (pod != null && pod.comps != null)
            {
                for (int i = 0; i < pod.comps.Count; i++)
                {
                    CompProperties_BiosculpterClearSediment cycle = pod.comps[i] as CompProperties_BiosculpterClearSediment;
                    if (cycle == null) continue;
                    cycle.label = MindExpansionText.T("ME_R1_Biosculpter_Label");
                    cycle.description = MindExpansionText.T("ME_R1_Biosculpter_Desc");
                }
            }
        }

        public static void CheckConsumerCompatibility()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly assembly = assemblies[i];
                if (assembly == null || assembly.GetName().Name != "MindExpansion.Erosion") continue;
                Type marker = assembly.GetType(MindExpansionCultivationProtocol.ConsumerMarkerType, false);
                if (marker == null)
                {
                    // Fail closed for the new ledger while the old assembly may still call
                    // the legacy SetAxis path. XML duplicate-definition safety is a packaging
                    // concern and cannot be undone at runtime.
                    MindExpansionCultivationProtocol.LegacyConsumerDetected = true;
                    Log.ErrorOnce(
                        "[ME R1] MindExpansion.Erosion loaded without Core cultivation protocol v1. "
                        + "Old Erosion and this Core must not write the same ledgers. Install the paired R1 Erosion candidate or keep old Core/Erosion together. No old write was migrated.",
                        0x4D455202);
                }
            }
        }
    }
}
