using Verse;

namespace MindExpansion.Hediffs
{
    public class Hediff_GentleSoothing : HediffWithComps
    {
        public override string LabelBase
        {
            get { return MindExpansionText.T("ME_Hediff_GentleSoothing"); }
        }

        public override string Description
        {
            get { return MindExpansionText.T("ME_Hediff_GentleSoothing_Desc"); }
        }
    }
}
