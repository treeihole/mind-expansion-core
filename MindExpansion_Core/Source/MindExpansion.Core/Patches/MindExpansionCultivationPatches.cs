using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion.Patches
{
    /// <summary>
    /// Migrated quality downgrade: one roll, never below Awful. Tier 1/2 and shallow
    /// influence entries have zero chance; deep Mechanical Focus adds its legacy 15%.
    /// </summary>
    [HarmonyPatch(typeof(QualityUtility), nameof(QualityUtility.GenerateQualityCreatedByPawn),
        new[] { typeof(Pawn), typeof(SkillDef), typeof(bool) })]
    internal static class Patch_CultivationQualityDowngrade
    {
        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, ref QualityCategory __result)
        {
            if (pawn == null || __result <= QualityCategory.Awful) return;
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible) return;
            float chance = MindExpansionCultivationTuning.TierQualityChance[Mathf.Clamp(comp.CultivationTier, 0, 4)];
            if (comp.IsInfluenceEffectActive(MindExpansionCultivationTuning.MechanicalFocusDefName))
            {
                chance += MindExpansionCultivationTuning.MechanicalFocusQualityExtra;
            }
            if (chance > 0f && Rand.Value < Mathf.Clamp01(chance))
            {
                __result = (QualityCategory)((int)__result - 1);
            }
        }
    }
}
