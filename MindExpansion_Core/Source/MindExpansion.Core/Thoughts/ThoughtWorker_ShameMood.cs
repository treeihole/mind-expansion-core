using RimWorld;
using Verse;

namespace MindExpansion.Thoughts
{
    /// <summary>
    /// Legacy entry point for the ME_ShameMood ThoughtDef.
    ///
    /// M3.2 keeps the DefName so old saves and any external references keep resolving, but
    /// the permanent axis-scaled mood lock was removed. Long term axes (shame, corruption,
    /// brainwashing) are tendencies, not a permanent mood penalty/bonus. Momentary feelings
    /// now come from time limited Thought_Memory thoughts granted by
    /// Comp_MindExpansion.RecordExperience. This worker therefore stays inactive; it never
    /// provides a constant penalty for high shame or a constant bonus for high corruption.
    /// </summary>
    public class ThoughtWorker_ShameMood : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            return ThoughtState.Inactive;
        }

        public override string PostProcessLabel(Pawn p, string label)
        {
            // The worker is inactive; keep the original label for safety if any external
            // code calls this directly.
            return label;
        }
    }
}
