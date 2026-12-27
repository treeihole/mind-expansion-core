using System.Collections.Generic;
using System.Globalization;
using MindExpansion;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion.UI
{
    public class ITab_MindExpansion : ITab
    {
        private sealed class PawnTabState
        {
            public bool Initialized;
            public bool FoldExpanded;
            public bool LastAnyNonzero;
            public int LastAdvanceFrame = -1;
            public MindExpansionBarColorTransition ShameBarColor;
        }

        private readonly Dictionary<int, PawnTabState> tabStates =
            new Dictionary<int, PawnTabState>();
        private readonly List<Thought> thoughtBuffer = new List<Thought>();

        private Vector2 scrollPosition;
        private int lastPawnId = -1;
        private float contentHeight;

        public ITab_MindExpansion()
        {
            labelKey = "ME_Tab_Label";
            size = new Vector2(560f, 620f);
        }

        public override bool IsVisible
        {
            get
            {
                Pawn pawn = SelPawn;
                return pawn != null
                    && MindExpansionEligibility.IsEligibleAdult(pawn)
                    && pawn.GetComp<Comp_MindExpansion>() != null;
            }
        }

        protected override void UpdateSize()
        {
            float maxWidth = Mathf.Max(300f, Verse.UI.screenWidth - 24f);
            float maxHeight = Mathf.Max(240f, PaneTopY - 36f);
            size = new Vector2(Mathf.Min(560f, maxWidth), Mathf.Min(640f, maxHeight));
        }

        protected override void FillTab()
        {
            Pawn pawn = SelPawn;
            if (pawn == null)
            {
                return;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                return;
            }

            MindExpansionUiState uiState = MindExpansionUiState.Capture();
            try
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.WordWrap = true;

                if (lastPawnId != pawn.thingIDNumber)
                {
                    lastPawnId = pawn.thingIDNumber;
                    scrollPosition = Vector2.zero;
                    contentHeight = 0f;
                }

                Rect viewRect = new Rect(0f, 0f, size.x, size.y);
                viewRect = new Rect(
                    viewRect.x + 8f,
                    viewRect.y + 8f,
                    viewRect.width - 16f,
                    viewRect.height - 16f);
                float width = Mathf.Max(100f, viewRect.width - 18f);
                float height = Mathf.Max(viewRect.height, contentHeight);
                Rect contentRect = new Rect(0f, 0f, width, height);

                Widgets.BeginScrollView(viewRect, ref scrollPosition, contentRect, true);
                try
                {
                    float y = 0f;
                    y = DrawTitle(pawn, width, y);
                    y = DrawMood(pawn, comp, width, y);
                    y = DrawAxes(pawn, comp, width, y, GetTabState(pawn.thingIDNumber));
                    y = DrawMemories(pawn, width, y);
                    y = DrawThoughts(pawn, width, y);
                    y = DrawLogs(comp, width, y);

                    float newHeight = Mathf.Max(viewRect.height, y + 10f);
                    if (newHeight < contentHeight)
                    {
                        scrollPosition.y = Mathf.Min(
                            scrollPosition.y,
                            Mathf.Max(0f, newHeight - viewRect.height));
                    }

                    contentHeight = newHeight;
                }
                finally
                {
                    Widgets.EndScrollView();
                }
            }
            finally
            {
                uiState.Restore();
            }
        }

        private float DrawTitle(Pawn pawn, float width, float y)
        {
            Text.Font = GameFont.Medium;
            string title = MindExpansionText.T("ME_UI_TabTitle", pawn.LabelShort);
            float titleHeight = Mathf.Max(24f, Text.CalcHeight(title, width));
            Widgets.Label(new Rect(0f, y, width, titleHeight), title);
            Text.Font = GameFont.Small;
            return y + titleHeight + 4f;
        }

        private float DrawMood(Pawn pawn, Comp_MindExpansion comp, float width, float y)
        {
            Need_Mood mood = pawn.needs != null ? pawn.needs.mood : null;
            string moodLine;
            if (mood != null)
            {
                int percentage = Mathf.RoundToInt(Mathf.Clamp01(mood.CurLevel) * 100f);
                moodLine = MindExpansionText.T("ME_UI_MoodLine", mood.MoodString, percentage);
            }
            else
            {
                moodLine = MindExpansionText.T("ME_UI_NoMood");
            }

            float moodHeight = Text.CalcHeight(moodLine, width);
            Widgets.Label(new Rect(0f, y, width, moodHeight), moodLine);
            y += moodHeight + 2f;

            Thought shameThought = FindMoodThought(pawn, MindExpansionDefNames.ShameMoodThought);
            if (shameThought != null)
            {
                string line = MindExpansionText.T(
                    "ME_UI_ShameMoodLine",
                    shameThought.LabelCap ?? string.Empty,
                    MindExpansionText.Signed(shameThought.MoodOffset()));
                float lineHeight = Text.CalcHeight(line, width);
                Widgets.Label(new Rect(0f, y, width, lineHeight), line);
                y += lineHeight + 2f;
            }

            string monologueKey = MindExpansionText.CurrentMonologueKey(comp);
            if (!string.IsNullOrEmpty(monologueKey))
            {
                string monologue = MindExpansionText.T(monologueKey);
                GUIStyle italic = new GUIStyle(Text.CurFontStyle);
                italic.fontSize = Mathf.Max(10, Text.CurFontStyle.fontSize - 2);
                italic.fontStyle = FontStyle.Italic;
                italic.wordWrap = true;
                italic.alignment = TextAnchor.UpperLeft;
                italic.richText = false;
                float monologueHeight = italic.CalcHeight(new GUIContent(monologue), width);
                Color oldColor = GUI.color;
                try
                {
                    GUI.color = new Color(0.86f, 0.84f, 0.92f, 0.95f);
                    GUI.Label(new Rect(0f, y, width, monologueHeight), monologue, italic);
                }
                finally
                {
                    GUI.color = oldColor;
                }

                return y + monologueHeight + 8f;
            }

            return y + 4f;
        }

        private float DrawAxes(
            Pawn pawn,
            Comp_MindExpansion comp,
            float width,
            float y,
            PawnTabState state)
        {
            bool anyNonzero = !MindExpansionRules.AllAxesZero(
                comp.Shame,
                comp.Corruption,
                comp.Brainwashing);
            if (!state.Initialized)
            {
                state.Initialized = true;
                state.FoldExpanded = anyNonzero;
                state.LastAnyNonzero = anyNonzero;
            }
            else if (anyNonzero && !state.LastAnyNonzero)
            {
                state.FoldExpanded = true;
            }
            else if (!anyNonzero && state.LastAnyNonzero)
            {
                state.FoldExpanded = false;
            }

            state.LastAnyNonzero = anyNonzero;

            if (state.ShameBarColor == null)
            {
                state.ShameBarColor = new MindExpansionBarColorTransition(
                    MindExpansionVisuals.ShameTargetColor(comp.Corruption));
            }

            state.ShameBarColor.SetTarget(MindExpansionVisuals.ShameTargetColor(comp.Corruption));
            if ((Event.current == null || Event.current.type == EventType.Repaint)
                && state.LastAdvanceFrame != Time.frameCount)
            {
                state.LastAdvanceFrame = Time.frameCount;
                state.ShameBarColor.Advance(Mathf.Min(Time.unscaledDeltaTime, 0.1f));
            }

            Rect arrowRect = new Rect(0f, y, 22f, 24f);
            if (Widgets.ButtonText(arrowRect, state.FoldExpanded ? "-" : "+"))
            {
                state.FoldExpanded = !state.FoldExpanded;
            }

            Widgets.Label(
                new Rect(26f, y, Mathf.Max(40f, width - 26f), 24f),
                MindExpansionText.T("ME_UI_AxesTitle"));
            y += 28f;

            if (!state.FoldExpanded)
            {
                return y + 2f;
            }

            for (int i = 0; i < 3; i++)
            {
                MindExpansionAxis axis = (MindExpansionAxis)i;
                float value = AxisValue(comp, axis);
                string label = MindExpansionText.T(MindExpansionText.AxisKey(axis));
                Rect labelRect = new Rect(0f, y, Mathf.Max(40f, width - 98f), 24f);
                Widgets.Label(labelRect, label);

                TextAnchor oldAnchor = Text.Anchor;
                try
                {
                    Text.Anchor = TextAnchor.UpperRight;
                    Widgets.Label(
                        new Rect(width - 98f, y, 98f, 24f),
                        MindExpansionText.Number(value) + " / 100");
                }
                finally
                {
                    Text.Anchor = oldAnchor;
                }

                y += 26f;

                IReadOnlyList<float> thresholds = MindExpansionRules.ThresholdsFor(axis);
                Color barColor;
                if (axis == MindExpansionAxis.Shame)
                {
                    barColor = state.ShameBarColor.Current;
                }
                else if (axis == MindExpansionAxis.Corruption)
                {
                    barColor = MindExpansionVisuals.CorruptionBarColor;
                }
                else
                {
                    barColor = MindExpansionVisuals.BrainwashingBarColor;
                }

                DrawBar(new Rect(0f, y, width, 18f), value, thresholds, barColor);
                y += 24f;

                string detail = MindExpansionText.T(
                    "ME_UI_Thresholds",
                    MindExpansionText.ThresholdsText(thresholds));

                if (axis == MindExpansionAxis.Corruption)
                {
                    detail = MindExpansionText.T(
                        "ME_UI_Stage",
                        MindExpansionText.T(MindExpansionText.StageKey(comp.Stage)))
                        + "    " + detail;
                }
                else if (axis == MindExpansionAxis.Brainwashing)
                {
                    detail += "    " + MindExpansionText.T(
                        "ME_UI_GuideState",
                        MindExpansionText.T(MindExpansionText.GuidanceStageKey(comp.Brainwashing)));
                    detail += "    " + MindExpansionText.T(
                        "ME_UI_GuideContacts",
                        comp.ActiveGuideImpressionCount);
                    detail += "    " + (comp.IsGentleSoothingActive
                        ? MindExpansionText.T("ME_UI_SoothingActive")
                        : MindExpansionText.T("ME_UI_SoothingInactive"));
                    if (comp.FloatingCultivation > 0f || comp.CultivationSediment > 0f)
                    {
                        detail += "\n" + MindExpansionText.T(
                            "ME_R1_UI_Cultivation",
                            comp.FloatingCultivation.ToString("0.0", CultureInfo.InvariantCulture),
                            comp.CultivationSediment.ToString("0.0", CultureInfo.InvariantCulture),
                            comp.CultivationTier);
                    }
                }

                float detailHeight = Text.CalcHeight(detail, width);
                Widgets.Label(new Rect(0f, y, width, detailHeight), detail);
                y += detailHeight + 8f;
            }

            string impressionLine = MindExpansionText.T(
                    "ME_UI_WitnessContacts",
                    comp.ActiveWitnessImpressionCount)
                + "    " + MindExpansionText.T(
                    "ME_UI_ExperienceCount",
                    comp.RecentExperiences.Count);
            float impressionHeight = Text.CalcHeight(impressionLine, width);
            Widgets.Label(new Rect(0f, y, width, impressionHeight), impressionLine);
            return y + impressionHeight + 8f;
        }

        private float DrawMemories(Pawn pawn, float width, float y)
        {
            string heading = MindExpansionText.T("ME_UI_MemoriesTitle");
            float headingHeight = Text.CalcHeight(heading, width);
            Widgets.Label(new Rect(0f, y, width, headingHeight), heading);
            y += headingHeight + 2f;

            List<Thought_Memory> memories = pawn.needs != null
                && pawn.needs.mood != null
                && pawn.needs.mood.thoughts != null
                && pawn.needs.mood.thoughts.memories != null
                ? pawn.needs.mood.thoughts.memories.Memories
                : null;
            int shown = 0;
            if (memories != null)
            {
                for (int i = 0; i < memories.Count; i++)
                {
                    Thought_Memory memory = memories[i];
                    if (memory == null
                        || memory.def == null
                        || !MindExpansionDefNames.IsExperienceMemory(memory.def.defName))
                    {
                        continue;
                    }

                    int duration = memory.DurationTicks;
                    int remaining = Mathf.Max(0, duration - memory.age);
                    string line = MindExpansionText.T(
                        "ME_UI_MemoryLine",
                        memory.LabelCap.ToString(),
                        MindExpansionText.Signed(memory.MoodOffset()),
                        (remaining / (float)MindExpansionRules.TicksPerDay)
                            .ToString("0.0", CultureInfo.InvariantCulture));
                    float lineHeight = Text.CalcHeight(line, width);
                    Widgets.Label(new Rect(0f, y, width, lineHeight), line);
                    y += lineHeight + 3f;
                    shown++;
                }
            }

            if (shown == 0)
            {
                string empty = MindExpansionText.T("ME_UI_NoMemories");
                float emptyHeight = Text.CalcHeight(empty, width);
                Widgets.Label(new Rect(0f, y, width, emptyHeight), empty);
                return y + emptyHeight + 4f;
            }

            return y + 4f;
        }

        private float DrawThoughts(Pawn pawn, float width, float y)
        {
            string heading = MindExpansionText.T("ME_UI_ThoughtsTitle");
            float headingHeight = Text.CalcHeight(heading, width);
            Widgets.Label(new Rect(0f, y, width, headingHeight), heading);
            y += headingHeight + 2f;

            thoughtBuffer.Clear();
            if (pawn.needs != null
                && pawn.needs.mood != null
                && pawn.needs.mood.thoughts != null)
            {
                pawn.needs.mood.thoughts.GetDistinctMoodThoughtGroups(thoughtBuffer);
            }

            if (thoughtBuffer.Count == 0)
            {
                string empty = MindExpansionText.T("ME_UI_NoThoughts");
                float emptyHeight = Text.CalcHeight(empty, width);
                Widgets.Label(new Rect(0f, y, width, emptyHeight), empty);
                return y + emptyHeight + 4f;
            }

            for (int i = 0; i < thoughtBuffer.Count; i++)
            {
                Thought thought = thoughtBuffer[i];
                if (thought != null
                    && thought.def != null
                    && MindExpansionDefNames.IsExperienceMemory(thought.def.defName))
                {
                    // Listed with remaining time in the dedicated recent memory section.
                    continue;
                }

                string line = (thought.LabelCap ?? string.Empty)
                    + "  " + MindExpansionText.Signed(thought.MoodOffset());
                float lineHeight = Text.CalcHeight(line, width);
                Widgets.Label(new Rect(0f, y, width, lineHeight), line);
                y += lineHeight + 3f;
            }

            return y + 4f;
        }

        private float DrawLogs(Comp_MindExpansion comp, float width, float y)
        {
            string heading = MindExpansionText.T("ME_UI_LogsTitle");
            float headingHeight = Text.CalcHeight(heading, width);
            Widgets.Label(new Rect(0f, y, width, headingHeight), heading);
            y += headingHeight + 2f;

            IReadOnlyList<string> logs = comp.RecentLogs;
            if (logs == null || logs.Count == 0)
            {
                string empty = MindExpansionText.T("ME_UI_NoLogs");
                float emptyHeight = Text.CalcHeight(empty, width);
                Widgets.Label(new Rect(0f, y, width, emptyHeight), empty);
                return y + emptyHeight + 4f;
            }

            for (int i = 0; i < logs.Count; i++)
            {
                string line = Comp_MindExpansion.FormatLogEntry(logs[i]);
                float lineHeight = Text.CalcHeight(line, width);
                Widgets.Label(new Rect(0f, y, width, lineHeight), line);
                y += lineHeight + 3f;
            }

            return y + 4f;
        }

        private static void DrawBar(
            Rect rect,
            float value,
            IReadOnlyList<float> thresholds,
            Color color)
        {
            float percentage = Mathf.Clamp01(value / MindExpansionRules.MaxAxis);
            float pulse = MindExpansionVisuals.Pulse();
            Color glow = color;
            glow.a = value > 0.0001f
                ? 0.12f + 0.18f * pulse
                : 0.025f + 0.04f * pulse;

            Widgets.DrawBoxSolid(
                new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f),
                glow);
            Widgets.DrawBoxSolid(rect, new Color(0.08f, 0.07f, 0.09f, 0.96f));

            if (percentage > 0f)
            {
                Widgets.DrawBoxSolid(
                    new Rect(rect.x, rect.y, rect.width * percentage, rect.height),
                    color);
            }

            if (thresholds != null)
            {
                for (int i = 0; i < thresholds.Count; i++)
                {
                    float x = rect.x + rect.width * Mathf.Clamp01(thresholds[i] / MindExpansionRules.MaxAxis);
                    Widgets.DrawBoxSolid(
                        new Rect(x - 1f, rect.y - 2f, 2f, rect.height + 4f),
                        new Color(1f, 1f, 1f, 0.45f));
                }
            }
        }

        private Thought FindMoodThought(Pawn pawn, string defName)
        {
            if (pawn == null
                || pawn.needs == null
                || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null)
            {
                return null;
            }

            thoughtBuffer.Clear();
            pawn.needs.mood.thoughts.GetAllMoodThoughts(thoughtBuffer);
            for (int i = 0; i < thoughtBuffer.Count; i++)
            {
                Thought thought = thoughtBuffer[i];
                if (thought != null
                    && thought.def != null
                    && thought.def.defName == defName)
                {
                    return thought;
                }
            }

            return null;
        }

        private PawnTabState GetTabState(int pawnId)
        {
            PawnTabState state;
            if (!tabStates.TryGetValue(pawnId, out state))
            {
                if (tabStates.Count > 128)
                {
                    tabStates.Clear();
                }

                state = new PawnTabState();
                tabStates[pawnId] = state;
            }

            return state;
        }

        private static float AxisValue(Comp_MindExpansion comp, MindExpansionAxis axis)
        {
            switch (axis)
            {
                case MindExpansionAxis.Shame:
                    return comp.Shame;
                case MindExpansionAxis.Corruption:
                    return comp.Corruption;
                default:
                    return comp.Brainwashing;
            }
        }
    }
}
