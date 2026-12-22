using System;
using System.Collections.Generic;
using System.Globalization;
using LudeonTK;
using MindExpansion;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion.UI
{
    public class Window_MindExpansionDebug : Window
    {
        private readonly Pawn pawn;
        private Vector2 scrollPosition;

        public Window_MindExpansionDebug(Pawn pawn)
        {
            this.pawn = pawn;
            optionalTitle = MindExpansionText.T("ME_Debug_WindowTitle");
            doCloseX = true;
            closeOnCancel = true;
            onlyOneOfTypeAllowed = true;
            absorbInputAroundWindow = true;
            draggable = true;
            resizeable = true;
        }

        public override Vector2 InitialSize
        {
            get { return new Vector2(640f, 740f); }
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (pawn == null)
            {
                Widgets.Label(inRect, MindExpansionText.T("ME_Debug_NoPawn"));
                return;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                Widgets.Label(inRect, MindExpansionText.T("ME_Debug_NotEligible"));
                return;
            }

            MindExpansionUiState uiState = MindExpansionUiState.Capture();
            try
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.WordWrap = true;

                Rect content = new Rect(0f, 0f, Mathf.Max(100f, inRect.width - 18f), 1400f);
                Widgets.BeginScrollView(new Rect(0f, 0f, inRect.width, inRect.height), ref scrollPosition, content, true);
                try
                {
                    Listing_Standard listing = new Listing_Standard();
                    listing.Begin(content);
                    DrawContents(listing, comp);
                    listing.End();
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

        private void DrawContents(Listing_Standard listing, Comp_MindExpansion comp)
        {
            listing.Label(MindExpansionText.T("ME_Debug_Pawn", pawn.LabelShort));
            listing.Label(MindExpansionText.T(
                "ME_Debug_Temperament",
                MindExpansionText.T(MindExpansionText.TemperamentKey(comp.Temperament))));
            listing.Gap(4f);

            DrawAxisSlider(listing, comp, MindExpansionAxis.Shame);
            DrawAxisSlider(listing, comp, MindExpansionAxis.Corruption);
            DrawAxisSlider(listing, comp, MindExpansionAxis.Brainwashing);
            listing.Gap(4f);

            Rect axesRow = listing.GetRect(30f);
            float third = axesRow.width / 3f;
            if (Widgets.ButtonText(
                new Rect(axesRow.x, axesRow.y, third - 3f, axesRow.height),
                MindExpansionText.T("ME_Debug_ZeroAxes")))
            {
                comp.ResetAxes();
            }

            if (Widgets.ButtonText(
                new Rect(axesRow.x + third + 1f, axesRow.y, third - 2f, axesRow.height),
                MindExpansionText.T("ME_Debug_Set54")))
            {
                comp.SetCorruption(54f);
            }

            if (Widgets.ButtonText(
                new Rect(axesRow.x + third * 2f, axesRow.y, third, axesRow.height),
                MindExpansionText.T("ME_Debug_Set55")))
            {
                comp.SetCorruption(55f);
            }

            listing.Gap(4f);

            Rect stateRow = listing.GetRect(30f);
            float half = stateRow.width / 2f;
            string lucidLabel = comp.IsManualLucidObserver
                ? MindExpansionText.T("ME_Debug_DisableLucid")
                : MindExpansionText.T("ME_Debug_EnableLucid");
            if (Widgets.ButtonText(
                new Rect(stateRow.x, stateRow.y, half - 3f, stateRow.height),
                lucidLabel))
            {
                comp.ToggleLucidObserver();
            }

            if (Widgets.ButtonText(
                new Rect(stateRow.x + half + 1f, stateRow.y, half - 1f, stateRow.height),
                MindExpansionText.T("ME_Debug_Soothing")))
            {
                comp.ApplyGentleSoothing();
            }

            listing.Gap(6f);

            MindExpansionDiagnostics diagnostics = comp.GetDiagnostics();
            listing.Label(MindExpansionText.T("ME_Debug_Diagnostics"));
            listing.Label(MindExpansionText.T(
                "ME_Debug_Consciousness",
                diagnostics.Consciousness.ToString("0.00", CultureInfo.InvariantCulture)));
            listing.Label(MindExpansionText.T(
                "ME_Debug_Moving",
                diagnostics.Moving.ToString("0.00", CultureInfo.InvariantCulture)));
            listing.Label(MindExpansionText.T("ME_Debug_Downed", YesNo(diagnostics.Downed)));
            listing.Label(MindExpansionText.T("ME_Debug_Awake", YesNo(diagnostics.Awake)));
            listing.Label(MindExpansionText.T("ME_Debug_CanMove", YesNo(diagnostics.CanMove)));
            listing.Label(MindExpansionText.T("ME_Debug_Dead", YesNo(diagnostics.Dead)));
            listing.Label(MindExpansionText.T("ME_Debug_MentalState", YesNo(diagnostics.InMentalState)));
            listing.Label(MindExpansionText.T(
                "ME_Debug_ManualLucid",
                YesNo(diagnostics.ManualLucidObserver)));
            listing.Label(MindExpansionText.T("ME_Debug_Lucid", YesNo(diagnostics.LucidObserver)));
            listing.Label(MindExpansionText.T("ME_Debug_ActionRestricted", YesNo(diagnostics.ActionRestricted)));
            listing.Label(MindExpansionText.T(
                "ME_Debug_Mood",
                diagnostics.Mood < 0f
                    ? "-"
                    : Mathf.RoundToInt(Mathf.Clamp01(diagnostics.Mood) * 100f)
                        .ToString(CultureInfo.InvariantCulture) + "%"));
            listing.Label(MindExpansionText.T(
                "ME_Debug_Stage",
                MindExpansionText.T(MindExpansionText.StageKey(diagnostics.Stage))));

            listing.Gap(6f);
            listing.Label(MindExpansionText.T("ME_Debug_Logs"));
            IReadOnlyList<string> logs = comp.RecentLogs;
            if (logs == null || logs.Count == 0)
            {
                listing.Label(MindExpansionText.T("ME_Debug_NoLogs"));
            }
            else
            {
                for (int i = 0; i < logs.Count; i++)
                {
                    listing.Label(Comp_MindExpansion.FormatLogEntry(logs[i]));
                }
            }
        }

        private static void DrawAxisSlider(Listing_Standard listing, Comp_MindExpansion comp, MindExpansionAxis axis)
        {
            float current = AxisValue(comp, axis);
            Rect row = listing.GetRect(28f);
            Rect labelRect = new Rect(row.x, row.y, row.width * 0.52f, row.height);
            Rect sliderRect = new Rect(row.x + row.width * 0.54f, row.y, row.width * 0.46f, row.height);
            Widgets.Label(
                labelRect,
                MindExpansionText.T(MindExpansionText.AxisKey(axis))
                    + "  " + MindExpansionText.Number(current));

            float value = current;
            Widgets.HorizontalSlider(sliderRect, ref value, new FloatRange(0f, 100f), null, 1f);
            if (Mathf.Abs(value - current) > 0.001f)
            {
                switch (axis)
                {
                    case MindExpansionAxis.Shame:
                        comp.SetShame(value);
                        break;
                    case MindExpansionAxis.Corruption:
                        comp.SetCorruption(value);
                        break;
                    case MindExpansionAxis.Brainwashing:
                        comp.SetBrainwashing(value);
                        break;
                }
            }

            listing.Gap(2f);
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

        private static string YesNo(bool value)
        {
            return MindExpansionText.T(value ? "ME_UI_Yes" : "ME_UI_No");
        }
    }

    public static class MindExpansionDebugActions
    {
        [DebugActionYielder]
        public static IEnumerable<DebugActionNode> GetNodes()
        {
            string category = MindExpansionText.T("ME_DebugCategory");
            yield return MakeNode(
                MindExpansionText.T("ME_Debug_OpenWindow"),
                category,
                OpenWindow);
            yield return MakeNode(
                MindExpansionText.T("ME_Debug_OpenTab"),
                category,
                OpenTab);
        }

        private static DebugActionNode MakeNode(string label, string category, Action action)
        {
            DebugActionNode node = new DebugActionNode(label, DebugActionType.Action, action, null);
            node.category = category;
            node.displayPriority = 0;
            return node;
        }

        private static void OpenWindow()
        {
            Pawn pawn = Find.Selector.SingleSelectedThing as Pawn;
            if (!TryGetSelectedPawn(pawn))
            {
                return;
            }

            Window_MindExpansionDebug existing =
                Find.WindowStack.WindowOfType<Window_MindExpansionDebug>();
            if (existing != null)
            {
                existing.Close(true);
            }

            Find.WindowStack.Add(new Window_MindExpansionDebug(pawn));
        }

        private static void OpenTab()
        {
            Pawn pawn = Find.Selector.SingleSelectedThing as Pawn;
            if (!TryGetSelectedPawn(pawn))
            {
                return;
            }

            InspectPaneUtility.OpenTab(typeof(ITab_MindExpansion));
        }

        private static bool TryGetSelectedPawn(Pawn pawn)
        {
            if (pawn == null)
            {
                Messages.Message(
                    MindExpansionText.T("ME_Debug_SelectPawn"),
                    MessageTypeDefOf.RejectInput,
                    false);
                return false;
            }

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible)
            {
                Messages.Message(
                    MindExpansionText.T("ME_Debug_NotEligible"),
                    MessageTypeDefOf.RejectInput,
                    false);
                return false;
            }

            return true;
        }
    }
}
