using RimWorld;
using Verse;

namespace MindExpansion.Thoughts
{
    public class ThoughtWorker_SoothingMood : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            if (!MindExpansionEligibility.IsEligibleAdult(p) || p.health == null)
            {
                return ThoughtState.Inactive;
            }

            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(MindExpansionDefNames.GentleSoothingHediff);
            if (def == null || !p.health.hediffSet.HasHediff(def, false))
            {
                return ThoughtState.Inactive;
            }

            return ThoughtState.ActiveAtStage(0);
        }

        public override string PostProcessLabel(Pawn p, string label)
        {
            return CurrentStateInternal(p).Active ? MindExpansionText.T("ME_Thought_Soothing") : label;
        }
    }
}
