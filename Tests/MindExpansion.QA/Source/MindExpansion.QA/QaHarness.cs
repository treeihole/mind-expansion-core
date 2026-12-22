using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LudeonTK;
using MindExpansion;
using MindExpansion.Bridge;
using MindExpansion.UI;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MindExpansion.QA
{
    [StaticConstructorOnStartup]
    public static class QaBootstrap
    {
        static QaBootstrap()
        {
            QaRunner.Initialize();
        }
    }

    public static partial class QaRunner
    {
        public const string LogPrefix = "[ME-QA] ";
        public const string TestSaveName = "ME_M1_Test";
        public const string MarkerFileName = "ME_M1_Test.qa";
        public const string SwitchEnable = "-me-qa";
        public const string SwitchLoad = "-me-qa-load";
        public const string SwitchExit = "-me-qa-exit";
        public const string SwitchShot = "-me-shot";
        public const string SwitchMoving = "-me-moving-qa";
        public const string SwitchQuicktest = "-quicktest";

        public static bool Enabled;
        public static bool LoadRequested;
        public static bool ExitRequested;
        public static bool ShotRequested;
        public static bool MovingRequested;
        public static bool Quicktest;
        public static bool HarmonyPatched;
        public static int QuitFrames = -1;

        private static bool initialized;
        private static bool shotActive;
        private static int shotStage;
        private static float shotDeadline;
        private static Pawn shotPawn;
        private static Comp_MindExpansion shotComp;
        private static QaGameComponent shotComponent;
        private static string shot54Path;
        private static string shot54To55MidPath;
        private static string shot55Path;
        private static string shot55To54MidPath;
        private static string shot54BackPath;

        private const int MoveStageA = 0;
        private const int MoveStageB = 1;
        private const int MoveStageC = 2;
        private const int MoveStageD1 = 3;
        private const int MoveStageD2 = 4;
        private const int MoveStageE = 5;
        private const int MoveStageF1 = 6;
        private const int MoveStageF2 = 7;
        private const int MoveStageG1 = 8;
        private const int MoveStageG2 = 9;
        private const int MoveStageH0 = 10;
        private const int MoveStageH1 = 11;
        private const int MoveStageH2 = 12;
        private const int MoveStageH3 = 13;
        private const int MoveStageH4 = 14;
        private const int MoveStageH5 = 15;
        private const int MoveStageH6 = 16;
        private const int MoveStageI1 = 17;
        private const int MoveStageI2 = 18;
        private const int MoveStageI3 = 19;

        private static bool movingActive;
        private static int movingStage;
        private static bool movingStageStarted;
        private static int movingTicksLeft;
        private static int movingStageTicks;
        private static Pawn movingPawn;
        private static Comp_MindExpansion movingComp;
        private static IntVec3 movingCellA;
        private static IntVec3 movingCellB;
        private static Building_Door movingDoor;
        private static Building_Bed movingBed;
        private static readonly List<Thing> movingTempThings = new List<Thing>();
        private static Building_Door movingTempDoor;
        private static Building_Bed movingTempBed;
        private static bool movingPassedDoorCell;
        private static bool movingDoorOpened;
        private static bool movingReachedBedCell;
        private static IntVec3 movingStageStartPos;
        private static IntVec3 movingLastPos;
        private static int movingTravelledCells;
        private static List<Hediff> movingDamagePreHediffs = new List<Hediff>();
        private static string movingCurrentLegPart = "none";
        private static readonly List<string> movingReport = new List<string>();

        public static string TestSavePath
        {
            get { return GenFilePaths.FilePathForSavedGame(TestSaveName); }
        }

        public static string MarkerPath
        {
            get { return Path.Combine(GenFilePaths.SaveDataFolderPath, MarkerFileName); }
        }

        public static void Initialize()
        {
            if (initialized)
            {
                return;
            }

            initialized = true;
            string[] args = Environment.GetCommandLineArgs();
            Enabled = HasArg(args, SwitchEnable);
            M3Requested = HasArg(args, SwitchM3);
            M3LoadRequested = HasArg(args, SwitchM3Load);
            M33Requested = HasArg(args, SwitchM33);
            if (M3Requested || M3LoadRequested || M33Requested)
            {
                Enabled = true;
            }

            if (!Enabled)
            {
                return;
            }

            LoadRequested = HasArg(args, SwitchLoad) || M3LoadRequested;
            ExitRequested = HasArg(args, SwitchExit);
            ShotRequested = HasArg(args, SwitchShot);
            MovingRequested = HasArg(args, SwitchMoving);
            Quicktest = HasArg(args, SwitchQuicktest);

            if (!IsSandboxSavePath())
            {
                Fail("RESULT=FAIL sandbox guard: save data folder leaf must be SandboxSave: "
                    + GenFilePaths.SaveDataFolderPath);
                if (M33Requested)
                {
                    // No game component may exist to consume QuitFrames, so quit
                    // directly instead of hanging at the menu with a fake run.
                    RequestQuitIfNeeded();
                    Application.Quit();
                }

                return;
            }

            if (M33Requested && (M3Requested || M3LoadRequested || LoadRequested
                || ShotRequested || MovingRequested))
            {
                Fail("RESULT=FAIL M33 mode cannot be combined with m3/m3load/load/shot/moving switches");
                RequestQuitIfNeeded();
                Application.Quit();
                return;
            }

            Info("switches: quicktest=" + Quicktest
                + " load=" + LoadRequested
                + " exit=" + ExitRequested
                + " shot=" + ShotRequested
                + " moving=" + MovingRequested
                + " m3=" + M3Requested
                + " m3load=" + M3LoadRequested
                + " m33=" + M33Requested);
            try
            {
                new Harmony("xp.mindexpansion.qa").PatchAll(Assembly.GetExecutingAssembly());
                HarmonyPatched = true;
            }
            catch (Exception ex)
            {
                Fail("RESULT=FAIL Harmony initialization failed: " + ex);
                if (M33Requested)
                {
                    RequestQuitIfNeeded();
                    Application.Quit();
                }
            }
        }

        public static bool IsSandboxSavePath()
        {
            try
            {
                string path = GenFilePaths.SaveDataFolderPath;
                if (string.IsNullOrEmpty(path))
                {
                    return false;
                }

                string full = Path.GetFullPath(path).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
                return string.Equals(
                    Path.GetFileName(full),
                    "SandboxSave",
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool CanAutoLoadTestSave()
        {
            return Enabled
                && LoadRequested
                && IsSandboxSavePath()
                && File.Exists(ActiveMarkerPath)
                && File.Exists(ActiveTestSavePath);
        }

        public static void Info(string message)
        {
            Log.Message(LogPrefix + message);
        }

        public static void Pass(string message)
        {
            Log.Message(LogPrefix + "PASS " + message);
        }

        public static void Fail(string message)
        {
            Log.Error(LogPrefix + message);
        }

        public static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }

            Pass(message);
        }

        public static void RequestQuitIfNeeded()
        {
            if (ExitRequested)
            {
                QuitFrames = 30;
            }
        }

        public static void RunPhase1(QaGameComponent component)
        {
            if (!Enabled || !Quicktest || !IsSandboxSavePath())
            {
                return;
            }

            try
            {
                PreparePhase1Sandbox();
                Pawn pawn = FindTestPawn();
                Check(pawn != null, "quicktest map contains an eligible adult pawn");
                ClearInterferingQuicktestHediffs(pawn);

                Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
                Check(comp != null, "adult pawn has Comp_MindExpansion");

                RunPhase1Checks(pawn, comp);

                if (ShotRequested)
                {
                    BeginShotSequence(component, pawn, comp);
                    return;
                }

                FinishPhase1(component, pawn, comp);
            }
            catch (Exception ex)
            {
                FailPhase1("tests", ex);
            }
        }

        public static void UpdateShotSequence()
        {
            if (!shotActive)
            {
                return;
            }

            try
            {
                float now = Time.realtimeSinceStartup;
                if (shotStage == 0)
                {
                    if (now >= shotDeadline)
                    {
                        Check(IsSandboxSavePath(), "sandbox guard is still valid before screenshot 54");
                        Check(EnsureMindTabOpen(shotPawn), "mind tab is open for screenshot 54");
                        Color current;
                        bool complete;
                        Check(
                            TryReadLiveTabShameColor(shotPawn, out current, out complete),
                            "live ITab shame color is readable at Corruption 54");
                        Check(complete, "live ITab shame color is complete at Corruption 54");
                        CheckColorNear(
                            current,
                            0.86f,
                            0.16f,
                            0.16f,
                            0.02f,
                            "live ITab shame color at Corruption 54");
                        ScreenCapture.CaptureScreenshot(shot54Path);
                        Info("screenshot 54 requested: " + shot54Path);
                        shotStage = 1;
                        shotDeadline = now + 10f;
                    }
                }
                else if (shotStage == 1)
                {
                    if (FileExistsNonEmpty(shot54Path))
                    {
                        Info("screenshot 54 written: " + shot54Path);
                        shotComp.SetCorruption(55f);
                        Info("screenshot target set to Corruption 55; waiting for color transition");
                        shotStage = 2;
                        shotDeadline = now + 0.18f;
                    }
                    else if (now > shotDeadline)
                    {
                        throw new TimeoutException("screenshot 54 file was not produced");
                    }
                }
                else if (shotStage == 2)
                {
                    if (now >= shotDeadline)
                    {
                        Check(IsSandboxSavePath(), "sandbox guard is still valid before forward midpoint");
                        Check(EnsureMindTabOpen(shotPawn), "mind tab is open for forward midpoint");
                        Color current;
                        bool complete;
                        Check(
                            TryReadLiveTabShameColor(shotPawn, out current, out complete),
                            "live ITab shame color is readable at forward midpoint");
                        Check(!complete, "live ITab shame color is still transitioning forward");
                        Check(
                            current.r > 0.57f && current.r < 0.85f
                                && current.b > 0.17f && current.b < 0.57f,
                            "live ITab shame color is a real forward midpoint rgb=("
                                + FormatColor(current) + ")");
                        Info("LIVE_COLOR forward_mid=(" + FormatColor(current) + ")");
                        ScreenCapture.CaptureScreenshot(shot54To55MidPath);
                        Info("forward midpoint screenshot requested: " + shot54To55MidPath);
                        shotStage = 3;
                        shotDeadline = now + 10f;
                    }
                }
                else if (shotStage == 3)
                {
                    if (FileExistsNonEmpty(shot54To55MidPath))
                    {
                        Info("forward midpoint screenshot written: " + shot54To55MidPath);
                        shotStage = 4;
                        shotDeadline = now + 0.45f;
                    }
                    else if (now > shotDeadline)
                    {
                        throw new TimeoutException("forward midpoint screenshot file was not produced");
                    }
                }
                else if (shotStage == 4)
                {
                    if (now >= shotDeadline)
                    {
                        Check(IsSandboxSavePath(), "sandbox guard is still valid before screenshot 55");
                        Check(EnsureMindTabOpen(shotPawn), "mind tab is open for screenshot 55");
                        Color current;
                        bool complete;
                        Check(
                            TryReadLiveTabShameColor(shotPawn, out current, out complete),
                            "live ITab shame color is readable at Corruption 55");
                        Check(complete, "live ITab shame color is complete at Corruption 55");
                        CheckColorNear(
                            current,
                            0.56f,
                            0.16f,
                            0.58f,
                            0.02f,
                            "live ITab shame color at Corruption 55");
                        Info("LIVE_COLOR forward_end=(" + FormatColor(current) + ")");
                        CheckNoMoodThought(
                            shotPawn,
                            "ME_ShameMood",
                            "live Pawn ME_ShameMood stays inactive at Corruption 55");
                        ScreenCapture.CaptureScreenshot(shot55Path);
                        Info("screenshot 55 requested: " + shot55Path);
                        shotStage = 5;
                        shotDeadline = now + 10f;
                    }
                }
                else if (shotStage == 5)
                {
                    if (FileExistsNonEmpty(shot55Path))
                    {
                        Info("screenshot 55 written: " + shot55Path);
                        shotComp.SetCorruption(54f);
                        Info("screenshot target set back to Corruption 54; waiting for reverse transition");
                        shotStage = 6;
                        shotDeadline = now + 0.18f;
                    }
                    else if (now > shotDeadline)
                    {
                        throw new TimeoutException("screenshot 55 file was not produced");
                    }
                }
                else if (shotStage == 6)
                {
                    if (now >= shotDeadline)
                    {
                        Check(IsSandboxSavePath(), "sandbox guard is still valid before reverse midpoint");
                        Check(EnsureMindTabOpen(shotPawn), "mind tab is open for reverse midpoint");
                        Color current;
                        bool complete;
                        Check(
                            TryReadLiveTabShameColor(shotPawn, out current, out complete),
                            "live ITab shame color is readable at reverse midpoint");
                        Check(!complete, "live ITab shame color is still transitioning in reverse");
                        Check(
                            current.r > 0.57f && current.r < 0.85f
                                && current.b > 0.17f && current.b < 0.57f,
                            "live ITab shame color is a real reverse midpoint rgb=("
                                + FormatColor(current) + ")");
                        Info("LIVE_COLOR reverse_mid=(" + FormatColor(current) + ")");
                        ScreenCapture.CaptureScreenshot(shot55To54MidPath);
                        Info("reverse midpoint screenshot requested: " + shot55To54MidPath);
                        shotStage = 7;
                        shotDeadline = now + 10f;
                    }
                }
                else if (shotStage == 7)
                {
                    if (FileExistsNonEmpty(shot55To54MidPath))
                    {
                        Info("reverse midpoint screenshot written: " + shot55To54MidPath);
                        shotStage = 8;
                        shotDeadline = now + 0.45f;
                    }
                    else if (now > shotDeadline)
                    {
                        throw new TimeoutException("reverse midpoint screenshot file was not produced");
                    }
                }
                else if (shotStage == 8)
                {
                    if (now >= shotDeadline)
                    {
                        Check(IsSandboxSavePath(), "sandbox guard is still valid before screenshot 54 back");
                        Check(EnsureMindTabOpen(shotPawn), "mind tab is open for screenshot 54 back");
                        Color current;
                        bool complete;
                        Check(
                            TryReadLiveTabShameColor(shotPawn, out current, out complete),
                            "live ITab shame color is readable at Corruption 54 back");
                        Check(complete, "live ITab shame color is complete at Corruption 54 back");
                        CheckColorNear(
                            current,
                            0.86f,
                            0.16f,
                            0.16f,
                            0.02f,
                            "live ITab shame color at Corruption 54 back");
                        Info("LIVE_COLOR reverse_end=(" + FormatColor(current) + ")");
                        CheckNoMoodThought(
                            shotPawn,
                            "ME_ShameMood",
                            "live Pawn ME_ShameMood stays inactive at Corruption 54 back");
                        ScreenCapture.CaptureScreenshot(shot54BackPath);
                        Info("screenshot 54 back requested: " + shot54BackPath);
                        shotStage = 9;
                        shotDeadline = now + 10f;
                    }
                }
                else if (shotStage == 9)
                {
                    if (FileExistsNonEmpty(shot54BackPath))
                    {
                        Info("screenshot 54 back written: " + shot54BackPath);
                        shotActive = false;
                        FinishPhase1(shotComponent, shotPawn, shotComp);
                    }
                    else if (now > shotDeadline)
                    {
                        throw new TimeoutException("screenshot 54 back file was not produced");
                    }
                }
            }
            catch (Exception ex)
            {
                shotActive = false;
                FailPhase1("screenshots", ex);
            }
        }

        private static void FinishPhase1(QaGameComponent component, Pawn pawn, Comp_MindExpansion comp)
        {
            comp.ResetAxes();
            comp.SetAbnormalActivity(true);
            comp.SetShame(54f);
            comp.SetCorruption(55f);
            comp.SetBrainwashing(30f);
            comp.SetLucidObserver(true);

            Check(comp.IsLucidObserver, "lucid observer prepared for reload");
            Check(comp.IsAbnormalActivityActive, "abnormal marker prepared for reload");
            Check(Mathf.Abs(comp.Shame - 54f) < 0.001f, "Shame 54 prepared for reload");
            Check(comp.Stage == CorruptionStage.Reckless, "Corruption 55 prepared for reload");
            Check(Mathf.Abs(comp.Brainwashing - 30f) < 0.001f, "Brainwashing 30 prepared for reload");
            Check(comp.ApplyGentleSoothing(), "gentle soothing prepared for reload");
            Check(comp.IsGentleSoothingActive, "gentle soothing active for reload");
            Check(EnsureMindTabOpen(pawn), "mind tab remains open for inspection");

            component.PreparedForReload = true;
            GameDataSaveLoader.SaveGame(TestSaveName);
            Check(File.Exists(TestSavePath), "test save written: " + TestSavePath);
            File.WriteAllText(MarkerPath, "ME-QA M1\n");
            Info("PHASE1 PASS saved=" + TestSavePath);
            RequestQuitIfNeeded();
        }

        private static void BeginShotSequence(
            QaGameComponent component,
            Pawn pawn,
            Comp_MindExpansion comp)
        {
            if (!IsSandboxSavePath())
            {
                throw new InvalidOperationException("screenshots outside SandboxSave are forbidden");
            }

            shot54Path = GetScreenshotPath("ME_M1_Shame54.png");
            shot54To55MidPath = GetScreenshotPath("ME_M1_Shame54to55_Mid.png");
            shot55Path = GetScreenshotPath("ME_M1_Shame55.png");
            shot55To54MidPath = GetScreenshotPath("ME_M1_Shame55to54_Mid.png");
            shot54BackPath = GetScreenshotPath("ME_M1_Shame54_Back.png");
            DeleteIfExists(shot54Path);
            DeleteIfExists(shot54To55MidPath);
            DeleteIfExists(shot55Path);
            DeleteIfExists(shot55To54MidPath);
            DeleteIfExists(shot54BackPath);

            shotComponent = component;
            shotPawn = pawn;
            shotComp = comp;

            comp.ResetAxes();
            comp.SetLucidObserver(false);
            comp.SetAbnormalActivity(false);
            comp.SetShame(75f);
            comp.SetBrainwashing(30f);
            comp.SetCorruption(54f);

            Check(EnsureMindTabOpen(pawn), "mind tab actually opens for screenshots");
            shotActive = true;
            shotStage = 0;
            shotDeadline = Time.realtimeSinceStartup + 0.60f;
            Info("screenshot sequence armed; Corruption 54, forward midpoint, 55, reverse midpoint, 54 back");
        }

        private static bool TryReadLiveTabShameColor(
            Pawn pawn,
            out Color current,
            out bool isComplete)
        {
            current = Color.clear;
            isComplete = false;
            if (pawn == null)
            {
                return false;
            }

            object tab = InspectTabManager.GetSharedInstance(typeof(ITab_MindExpansion));
            if (tab == null)
            {
                return false;
            }

            FieldInfo tabStatesField = AccessTools.Field(typeof(ITab_MindExpansion), "tabStates");
            IDictionary tabStates = tabStatesField != null
                ? tabStatesField.GetValue(tab) as IDictionary
                : null;
            if (tabStates == null || !tabStates.Contains(pawn.thingIDNumber))
            {
                return false;
            }

            object state = tabStates[pawn.thingIDNumber];
            if (state == null)
            {
                return false;
            }

            FieldInfo colorField = AccessTools.Field(state.GetType(), "ShameBarColor");
            MindExpansionBarColorTransition transition = colorField != null
                ? colorField.GetValue(state) as MindExpansionBarColorTransition
                : null;
            if (transition == null)
            {
                return false;
            }

            current = transition.Current;
            isComplete = transition.IsComplete;
            return true;
        }

        private static string FormatColor(Color color)
        {
            return color.r.ToString("0.000", CultureInfo.InvariantCulture)
                + "," + color.g.ToString("0.000", CultureInfo.InvariantCulture)
                + "," + color.b.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static void CheckColorNear(
            Color actual,
            float r,
            float g,
            float b,
            float tolerance,
            string label)
        {
            Check(
                Mathf.Abs(actual.r - r) <= tolerance
                    && Mathf.Abs(actual.g - g) <= tolerance
                    && Mathf.Abs(actual.b - b) <= tolerance,
                label + " rgb=(" + FormatColor(actual) + ")");
        }

        private static void FailPhase1(string stage, Exception ex)
        {
            shotActive = false;
            CleanupPhase1();
            Fail("RESULT=FAIL PHASE1 " + stage + " " + ex.GetType().Name + ": " + ex.Message);
            RequestQuitIfNeeded();
        }

        public static void RunPhase2(QaGameComponent component)
        {
            if (!Enabled || !LoadRequested || !IsSandboxSavePath() || !component.PreparedForReload)
            {
                return;
            }

            try
            {
                Check(File.Exists(MarkerPath), "QA marker exists before automatic load");
                Check(File.Exists(TestSavePath), "test save exists before automatic load");
                Check(component.PreparedForReload, "QA reload marker survived the save");

                Pawn pawn = FindPersistedTestPawn();
                Check(pawn != null, "persisted test pawn was found after load");

                Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
                Check(comp != null, "persisted pawn still has Comp_MindExpansion");
                Check(Mathf.Abs(comp.Shame - 54f) < 0.01f, "Shame read back as 54");
                Check(Mathf.Abs(comp.Corruption - 55f) < 0.01f, "Corruption read back as 55");
                Check(comp.Stage == CorruptionStage.Reckless, "Corruption stage read back as Reckless");
                Check(Mathf.Abs(comp.Brainwashing - 30f) < 0.01f, "Brainwashing read back as 30");
                Check(comp.IsLucidObserver, "lucid observer state read back");
                Check(comp.IsAbnormalActivityActive, "abnormal marker read back");
                Check(comp.IsGentleSoothingActive, "gentle soothing read back");
                Check(comp.RecentLogs != null && comp.RecentLogs.Count > 0, "recent logs read back");
                Check(comp.RecentLogs.Count <= Comp_MindExpansion.LogLimit, "recent logs stayed capped at 10");
                Check(
                    comp.RecentLogs.All(entry => !string.IsNullOrEmpty(entry)),
                    "recent log entries remained keys or rebuildable states");

                Check(
                    pawn.def.inspectorTabsResolved.Count(tab => tab is ITab_MindExpansion) == 1,
                    "mind tab registration survived reload");
                Check(
                    MindExpansionText.CurrentMonologueKey(comp)
                        == MindExpansionText.ObserverMonologueKey(comp.Temperament, comp.Stage),
                    "lucid observer selects the observer monologue after reload");

                Check(comp.ResetAxes(), "reset accepted after reload");
                Check(comp.Shame == 0f && comp.Corruption == 0f && comp.Brainwashing == 0f,
                    "axes cleared after reload");
                Check(comp.SetLucidObserver(false), "lucid observer disabled after reload");
                Check(!comp.IsLucidObserver, "lucid observer state cleared after reload");
                Check(comp.SetAbnormalActivity(false), "abnormal marker cleared after reload");
                Check(!comp.IsAbnormalActivityActive, "abnormal marker inactive after reload");
                HediffDef soothingDef = DefDatabase<HediffDef>.GetNamedSilentFail(
                    MindExpansionDefNames.GentleSoothingHediff);
                Hediff soothing = soothingDef != null
                    ? pawn.health.hediffSet.GetFirstHediffOfDef(soothingDef, false)
                    : null;
                if (soothing != null)
                {
                    pawn.health.RemoveHediff(soothing);
                }
                Check(!comp.IsGentleSoothingActive, "gentle soothing cleared after reload");
                Check(
                    MindExpansionText.CurrentMonologueKey(comp)
                        == MindExpansionText.IdleMonologueKey(comp.Temperament),
                    "zero state selects the idle monologue after reset");

                component.PreparedForReload = false;
                Pass("RESULT=PASS");
                RequestQuitIfNeeded();
            }
            catch (Exception ex)
            {
                Fail("RESULT=FAIL PHASE2 " + ex.GetType().Name + ": " + ex.Message);
                RequestQuitIfNeeded();
            }
        }

        private static void RunPhase1Checks(Pawn pawn, Comp_MindExpansion comp)
        {
            int shameEvents = 0;
            int stageEvents = 0;
            int lucidEvents = 0;

            Action<Pawn, float, float> onShame = (p, oldValue, newValue) =>
            {
                if (p == pawn)
                {
                    shameEvents++;
                }
            };
            Action<Pawn, CorruptionStage, CorruptionStage> onStage = (p, oldStage, newStage) =>
            {
                if (p == pawn)
                {
                    stageEvents++;
                }
            };
            Action<Pawn, bool> onLucid = (p, enabled) =>
            {
                if (p == pawn)
                {
                    lucidEvents++;
                }
            };

            MindExpansionEvents.OnShameChanged += onShame;
            MindExpansionEvents.OnStageChanged += onStage;
            MindExpansionEvents.OnLucidObserverToggled += onLucid;
            try
            {
                CheckComponentAndTab(pawn, comp);
                CheckDefLocalization();
                CheckTranslationFormatting();
                CheckGuards(pawn);
                CheckInvalidValuesAndReset(comp);
                comp.ResetAxes();
                CheckCorruptionStages(comp);
                comp.ResetAxes();
                CheckShameAndThoughts(pawn, comp);
                comp.ResetAxes();
                CheckTemperamentsAndMonologues(pawn, comp);
                CheckDiagnostics(pawn, comp);
                CheckLucidObserver(pawn, comp);
                CheckGentleSoothing(pawn, comp);
                CheckRjwBridge(pawn);
                Check(
                    comp.RecentLogs != null
                        && comp.RecentLogs.Count > 0
                        && comp.RecentLogs.Count <= Comp_MindExpansion.LogLimit,
                    "recent logs are populated and bounded");
                Check(shameEvents > 0, "OnShameChanged fired");
                Check(stageEvents > 0, "OnStageChanged fired");
                Check(lucidEvents > 0, "OnLucidObserverToggled fired");
            }
            finally
            {
                MindExpansionEvents.OnShameChanged -= onShame;
                MindExpansionEvents.OnStageChanged -= onStage;
                MindExpansionEvents.OnLucidObserverToggled -= onLucid;
            }
        }

        private static void CheckTranslationFormatting()
        {
            string formatted = MindExpansionText.T("ME_Log_ShameChanged", "54.0", "55.0");
            Check(
                !string.IsNullOrEmpty(formatted)
                    && formatted.Contains("54.0")
                    && formatted.Contains("55.0")
                    && !formatted.Contains("{0}")
                    && !formatted.Contains("{1}"),
                "positional keyed formatting accepts NamedArgument values");
        }

        private static void CheckDefLocalization()
        {
            ThoughtDef shameDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(
                MindExpansionDefNames.ShameMoodThought);
            Check(shameDef != null && shameDef.stages.Count == 6,
                "Shame thought definition has six stages");
            for (int i = 0; i < shameDef.stages.Count; i++)
            {
                string label = shameDef.stages[i].LabelCap;
                Check(
                    !string.IsNullOrEmpty(label) && !label.StartsWith("ME_"),
                    "Shame thought stage label " + i + " is localized");
            }

            ThoughtDef soothingDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(
                MindExpansionDefNames.SoothingMoodThought);
            Check(soothingDef != null && soothingDef.stages.Count > 0,
                "Soothing thought definition has a stage");
            Check(
                !string.IsNullOrEmpty(soothingDef.stages[0].LabelCap)
                    && !soothingDef.stages[0].LabelCap.StartsWith("ME_"),
                "Soothing thought stage label is localized");

            HediffDef hediffDef = DefDatabase<HediffDef>.GetNamedSilentFail(
                MindExpansionDefNames.GentleSoothingHediff);
            Check(hediffDef != null, "Gentle soothing hediff definition exists");
            Check(
                !string.IsNullOrEmpty(hediffDef.label) && !hediffDef.label.StartsWith("ME_"),
                "Gentle soothing hediff label is localized");
            Check(
                !string.IsNullOrEmpty(hediffDef.description)
                    && !hediffDef.description.StartsWith("ME_"),
                "Gentle soothing hediff description is localized");

            for (int i = 0; i < MindExpansionDefNames.ExperienceMemoryDefNames.Length; i++)
            {
                string defName = MindExpansionDefNames.ExperienceMemoryDefNames[i];
                ThoughtDef memDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
                Check(memDef != null, "time limited experience memory exists: " + defName);
                Check(memDef.IsMemory, defName + " is a Thought_Memory");
                Check(
                    memDef.durationDays >= 0.5f && memDef.durationDays <= 2f,
                    defName + " durationDays is within 0.5..2 days");
                Check(
                    memDef.stackLimit >= 1 && memDef.stackLimit <= 4,
                    defName + " declares a bounded explicit stackLimit");
                Check(memDef.stages != null && memDef.stages.Count > 0, defName + " has at least one stage");
                for (int stageIndex = 0; stageIndex < memDef.stages.Count; stageIndex++)
                {
                    Check(
                        !string.IsNullOrEmpty(memDef.stages[stageIndex].LabelCap)
                            && !memDef.stages[stageIndex].LabelCap.StartsWith("ME_"),
                        defName + " stage " + stageIndex + " label is localized");
                    Check(
                        !string.IsNullOrEmpty(memDef.stages[stageIndex].description)
                            && !memDef.stages[stageIndex].description.StartsWith("ME_"),
                        defName + " stage " + stageIndex + " description is localized");
                }
            }
        }

        private static void CheckComponentAndTab(Pawn pawn, Comp_MindExpansion comp)
        {
            Check(comp != null, "component resolves");
            Check(pawn.GetComp<Comp_MindExpansion>() == comp, "component lookup is stable");
            Check(
                pawn.AllComps.OfType<Comp_MindExpansion>().Count() == 1,
                "exactly one mind expansion component exists on the pawn");
            Check(
                pawn.def.inspectorTabs.Contains(typeof(ITab_MindExpansion)),
                "humanlike ThingDef contains the mind tab type");
            Check(
                pawn.def.inspectorTabsResolved.Count(tab => tab is ITab_MindExpansion) == 1,
                "exactly one mind tab instance exists for the humanlike ThingDef");

            Find.Selector.Select(pawn, false, false);
            InspectTabBase tab = InspectTabManager.GetSharedInstance(typeof(ITab_MindExpansion));
            Check(tab is ITab_MindExpansion, "mind tab shared instance resolves");
            Check(tab.IsVisible, "mind tab is visible for an eligible adult");
            Check(EnsureMindTabOpen(pawn), "mind tab actually opens in the inspect pane");
        }

        private static void CheckGuards(Pawn pawn)
        {
            Check(MindExpansionEligibility.IsEligibleAdult(pawn), "adult humanlike passes the eligibility guard");
            Check(!MindExpansionEligibility.IsEligibleAdult(null), "null pawn is ineligible");

            Pawn animal = Find.Maps
                .SelectMany(map => map.mapPawns.AllPawnsSpawned)
                .FirstOrDefault(candidate => candidate != null
                    && candidate.RaceProps != null
                    && candidate.RaceProps.Animal);
            if (animal != null)
            {
                Check(!MindExpansionEligibility.IsEligibleAdult(animal), "animal is ineligible");
            }

            int surfaceSealedEvents = 0;
            Action<Pawn> onSurfaceSealed = sealedPawn => surfaceSealedEvents++;
            MindExpansionEvents.OnSurfaceSealed += onSurfaceSealed;
            try
            {
                MindExpansionEvents.NotifySurfaceSealed(null);
                if (animal != null)
                {
                    MindExpansionEvents.NotifySurfaceSealed(animal);
                }

                Check(
                    surfaceSealedEvents == 0,
                    "surface sealed notification rejects null and ineligible pawns");
                MindExpansionEvents.NotifySurfaceSealed(pawn);
                Check(surfaceSealedEvents == 1, "surface sealed notification accepts an eligible adult");
            }
            finally
            {
                MindExpansionEvents.OnSurfaceSealed -= onSurfaceSealed;
            }

            float ignored;
            Check(!RjwBridge.TryGetSexNeedLevel(null, out ignored), "RJW bridge accepts a null pawn quietly");
            Check(!RjwBridge.TryAdjustSexNeed(null, 1f), "RJW feedback rejects a null pawn quietly");

            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            Check(comp != null, "guard pawn has Comp_MindExpansion for age boundary checks");
            long originalBiologicalTicks = pawn.ageTracker.AgeBiologicalTicks;
            long originalChronologicalTicks = pawn.ageTracker.AgeChronologicalTicks;
            try
            {
                comp.ResetAxes();
                pawn.ageTracker.AgeBiologicalTicks = (long)(17.99 * 3600000.0);
                Check(
                    pawn.ageTracker.AgeBiologicalYearsFloat >= 17.98f
                        && pawn.ageTracker.AgeBiologicalYearsFloat < 18f,
                    "age boundary pawn is 17.99 biological years");
                Check(
                    !MindExpansionEligibility.IsEligibleAdult(pawn),
                    "17.99 biological years is not eligible adult");
                Check(!comp.IsEligible, "17.99 biological years comp IsEligible == false");
                Check(!comp.SetShame(50f), "17.99 biological years SetShame is rejected");
                Check(comp.Shame == 0f, "17.99 biological years keeps Shame at 0");
                Check(
                    MindExpansionText.CurrentMonologueKey(comp) == null,
                    "17.99 biological years exposes no monologue key");
                Check(
                    !RjwBridge.TryGetSexNeedLevel(pawn, out ignored),
                    "17.99 biological years rejects RJW need read");
                Check(
                    !RjwBridge.TryAdjustSexNeed(pawn, 0.05f),
                    "17.99 biological years rejects RJW need feedback");

                pawn.ageTracker.AgeBiologicalTicks = 18L * 3600000L;
                if (pawn.ageTracker.AgeChronologicalTicks < pawn.ageTracker.AgeBiologicalTicks)
                {
                    pawn.ageTracker.AgeChronologicalTicks = pawn.ageTracker.AgeBiologicalTicks;
                }

                Check(pawn.ageTracker.Adult, "18.00 biological years is adult");
                Check(
                    MindExpansionEligibility.IsEligibleAdult(pawn),
                    "18.00 biological years is eligible adult");
                Check(comp.IsEligible, "18.00 biological years comp IsEligible == true");
                Check(comp.SetShame(50f), "18.00 biological years SetShame succeeds");
                Check(
                    Mathf.Abs(comp.Shame - 50f) < 0.001f,
                    "18.00 biological years stores Shame 50");
                comp.ResetAxes();
            }
            finally
            {
                pawn.ageTracker.AgeBiologicalTicks = originalBiologicalTicks;
                pawn.ageTracker.AgeChronologicalTicks = originalChronologicalTicks;
                comp.ResetAxes();
            }
        }

        private static void CheckInvalidValuesAndReset(Comp_MindExpansion comp)
        {
            Check(comp.ResetAxes(), "reset accepted");
            Check(comp.Shame == 0f && comp.Corruption == 0f && comp.Brainwashing == 0f,
                "reset zeroes all three axes");

            Check(!comp.SetShame(float.NaN), "Shame rejects NaN");
            Check(!comp.SetCorruption(float.NaN), "Corruption rejects NaN");
            Check(!comp.SetBrainwashing(float.NaN), "Brainwashing rejects NaN");
            Check(!comp.AddShame(float.NaN), "AddShame rejects NaN");
            Check(!comp.AddCorruption(float.PositiveInfinity), "AddCorruption rejects infinity");
            Check(!comp.AddBrainwashing(float.NegativeInfinity), "AddBrainwashing rejects infinity");

            comp.SetShame(37.5f);
            Check(!comp.SetShame(float.NaN), "Shame rejects NaN while holding a finite value");
            Check(comp.Shame == 37.5f, "invalid Shame write leaves the previous value intact");

            Check(comp.SetShame(150f), "Shame accepts a finite high value");
            Check(comp.Shame == 100f, "Shame caps at 100");
            Check(comp.SetShame(-5f), "Shame accepts a finite low value");
            Check(comp.Shame == 0f, "Shame floors at 0");

            Check(comp.SetCorruption(65f), "Corruption accepts a finite value");
            Check(comp.Corruption == 65f, "Corruption value is stored");
            Check(comp.SetCorruption(150f), "Corruption accepts a high value");
            Check(comp.Corruption == 100f, "Corruption caps at 100");
            Check(comp.SetCorruption(-1f), "Corruption accepts a low value");
            Check(comp.Corruption == 0f, "Corruption floors at 0");

            Check(comp.SetBrainwashing(42f), "Brainwashing accepts a finite value");
            Check(comp.Brainwashing == 42f, "Brainwashing value is stored");
            Check(comp.SetBrainwashing(150f), "Brainwashing accepts a high value");
            Check(comp.Brainwashing == 100f, "Brainwashing caps at 100");
            Check(comp.AddBrainwashing(-1000f), "Brainwashing accepts a large negative adjustment");
            Check(comp.Brainwashing == 0f, "Brainwashing cannot fall below 0");

            Check(comp.ResetAxes(), "reset accepted after invalid and clamped writes");
            Check(comp.Shame == 0f && comp.Corruption == 0f && comp.Brainwashing == 0f,
                "second reset zeroes all three axes");
        }

        private static void CheckCorruptionStages(Comp_MindExpansion comp)
        {
            comp.SetCorruption(0f);
            Check(comp.Stage == CorruptionStage.Resistant, "Corruption 0 is Resistant");
            comp.SetCorruption(24.99f);
            Check(comp.Stage == CorruptionStage.Resistant, "Corruption 24.99 is Resistant");
            comp.SetCorruption(25f);
            Check(comp.Stage == CorruptionStage.Wavering, "Corruption 25 is Wavering");
            comp.SetCorruption(54.99f);
            Check(comp.Stage == CorruptionStage.Wavering, "Corruption 54.99 is Wavering");
            comp.SetCorruption(55f);
            Check(comp.Stage == CorruptionStage.Reckless, "Corruption 55 is Reckless");
            comp.SetCorruption(84.99f);
            Check(comp.Stage == CorruptionStage.Reckless, "Corruption 84.99 is Reckless");
            comp.SetCorruption(85f);
            Check(comp.Stage == CorruptionStage.Indulgent, "Corruption 85 is Indulgent");
            comp.SetCorruption(300f);
            Check(comp.Corruption == 100f, "Corruption 300 clamps to 100");
            Check(comp.Stage == CorruptionStage.Indulgent, "Corruption 100 is Indulgent");
        }

        private static void CheckShameAndThoughts(Pawn pawn, Comp_MindExpansion comp)
        {
            ThoughtDef legacy = DefDatabase<ThoughtDef>.GetNamedSilentFail("ME_ShameMood");
            Check(legacy != null, "real ME_ShameMood ThoughtDef exists");
            Check(legacy.stages.Count == 6, "legacy ME_ShameMood keeps its six stages for save compatibility");

            float[] shameValues = { 0f, 24.99f, 25f, 49.99f, 50f, 74.99f, 75f, 100f };
            float[] corruptionValues = { 0f, 54f, 54.99f, 55f, 100f };
            for (int s = 0; s < shameValues.Length; s++)
            {
                for (int c = 0; c < corruptionValues.Length; c++)
                {
                    comp.SetShame(shameValues[s]);
                    comp.SetCorruption(corruptionValues[c]);
                    CheckNoMoodThought(
                        pawn,
                        "ME_ShameMood",
                        "legacy ME_ShameMood is inactive at Shame " + shameValues[s]
                            + " Corruption " + corruptionValues[c]);
                }
            }
            comp.SetShame(75f);
            comp.SetCorruption(54f);
            Color negativeTarget = MindExpansionVisuals.ShameTargetColor(54f);
            Color positiveTarget = MindExpansionVisuals.ShameTargetColor(55f);
            Color corruptionFixed = MindExpansionVisuals.CorruptionBarColor;
            Color brainwashingFixed = MindExpansionVisuals.BrainwashingBarColor;
            Check(negativeTarget == MindExpansionVisuals.ShameTargetColor(0f),
                "shame bar target uses the negative color below 55");
            Check(positiveTarget == MindExpansionVisuals.ShameTargetColor(100f),
                "shame bar target uses the positive color at 55 and above");
            Check(negativeTarget != positiveTarget,
                "true shame bar target changes between Corruption 54 and 55");
            Check(negativeTarget != corruptionFixed && negativeTarget != brainwashingFixed,
                "negative shame target is not another axis color");
            Check(positiveTarget != corruptionFixed && positiveTarget != brainwashingFixed,
                "positive shame target is not another axis color");
            Check(corruptionFixed != brainwashingFixed,
                "Corruption and Brainwashing have distinct fixed colors");

            comp.SetCorruption(54.99f);
            Check(comp.Stage == CorruptionStage.Wavering,
                "Corruption 54.99 stays Wavering");
            Color nearBoundaryTarget = MindExpansionVisuals.ShameTargetColor(54.99f);
            Check(nearBoundaryTarget == negativeTarget,
                "shame bar target at Corruption 54.99 is still the negative red");
            CheckColorNear(
                nearBoundaryTarget,
                0.86f,
                0.16f,
                0.16f,
                0.001f,
                "shame bar target at Corruption 54.99 is negative red");
            comp.SetShame(25f);
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 54.99 and Shame 25 stay on the inactive legacy worker");
            comp.SetShame(50f);
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 54.99 and Shame 50 stay on the inactive legacy worker");
            comp.SetShame(75f);
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 54.99 and Shame 75 stay on the inactive legacy worker");
            comp.SetShame(75f);
            comp.SetCorruption(54f);

            MindExpansionBarColorTransition transition =
                new MindExpansionBarColorTransition(negativeTarget);
            MindExpansionBarColorTransition otherPawnTransition =
                new MindExpansionBarColorTransition(negativeTarget);
            transition.SetTarget(positiveTarget);
            transition.Advance(0.20f);
            Check(!transition.IsComplete, "shame bar color transition is not instantaneous");
            Check(otherPawnTransition.Current == negativeTarget,
                "shame bar color transition state is independent per pawn");
            transition.Advance(0.25f);
            Check(
                transition.IsComplete && transition.Current == positiveTarget,
                "shame bar reaches its true target after about 0.45 seconds");

            Check(comp.Stage == CorruptionStage.Wavering, "bidirectional target starts at 54");
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 54 no longer applies a permanent shame penalty");

            comp.SetCorruption(55f);
            Check(comp.Stage == CorruptionStage.Reckless, "Corruption 55 moves to Reckless");
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 55 no longer flips to a permanent positive mood");

            comp.SetCorruption(54f);
            Check(comp.Stage == CorruptionStage.Wavering, "Corruption returns to 54");
            CheckNoMoodThought(pawn, "ME_ShameMood", "Corruption 54 does not restore a permanent shame penalty");
            transition.SetTarget(negativeTarget);
            transition.Advance(0.45f);
            Check(
                transition.IsComplete && transition.Current == negativeTarget,
                "shame bar color transition is bidirectional");

            MindExpansionBarColorTransition bounce =
                new MindExpansionBarColorTransition(negativeTarget);
            bounce.SetTarget(positiveTarget);
            bounce.Advance(0.20f);
            Check(
                bounce.Current.r > 0.56f && bounce.Current.r < 0.86f
                    && bounce.Current.b > 0.16f && bounce.Current.b < 0.58f,
                "shame bar color transition reaches a strict midpoint at 0.20s rgb=("
                    + FormatColor(bounce.Current) + ")");
            Color bounceMidpoint = bounce.Current;
            bounce.SetTarget(negativeTarget);
            Check(
                bounce.Current == bounceMidpoint,
                "shame bar color does not jump when reversed mid-transition");
            bounce.Advance(0.10f);
            Check(
                bounce.Current.r > bounceMidpoint.r && bounce.Current.b < bounceMidpoint.b,
                "reversed mid-transition moves back toward negative red rgb=("
                    + FormatColor(bounce.Current) + ")");
            bounce.Advance(0.35f);
            Check(
                bounce.IsComplete && bounce.Current == negativeTarget,
                "mid-transition reversal completes exactly at the negative red target");

            comp.SetCorruption(55f);
            comp.SetShame(24.99f);
            CheckNoMoodThought(
                pawn,
                "ME_ShameMood",
                "legacy mood lock stays inactive at Shame 24.99 and Corruption 55");
            CheckNoMoodThought(
                pawn,
                "ME_ShameMood",
                "legacy mood lock stays inactive at Shame 75 before falling back to Corruption 54");
            comp.SetShame(75f);
            comp.SetCorruption(54f);
            CheckNoMoodThought(
                pawn,
                "ME_ShameMood",
                "legacy mood lock stays inactive when Corruption falls below 55");
        }
        private static void CheckTemperamentsAndMonologues(Pawn pawn, Comp_MindExpansion comp)
        {
            Check(
                MindExpansionTemperamentRules.Classify(2, 0, 1f) == MindExpansionTemperament.IronWill,
                "Nerves degree 2 selects IronWill");
            Check(
                MindExpansionTemperamentRules.Classify(1, 1, 1f) == MindExpansionTemperament.StoicNeat,
                "Nerves degree 1 with Neurotic selects StoicNeat");
            Check(
                MindExpansionTemperamentRules.Classify(1, 0, 0.1f) == MindExpansionTemperament.Exhausted,
                "low mood falls back to Exhausted");
            Check(
                MindExpansionTemperamentRules.Classify(0, 0, 0.1f) == MindExpansionTemperament.Exhausted,
                "low mood without traits selects Exhausted");
            Check(
                MindExpansionTemperamentRules.Classify(0, 0, 0.9f) == MindExpansionTemperament.Default,
                "neutral mood without traits selects Default");
            Check(
                MindExpansionTemperamentRules.Classify(2, 1, 0.1f) == MindExpansionTemperament.IronWill,
                "trait priority stays above the low mood fallback");
            Check(DefDatabase<TraitDef>.GetNamedSilentFail("Nerves") != null,
                "actual TraitDef Nerves exists");
            Check(DefDatabase<TraitDef>.GetNamedSilentFail("Neurotic") != null,
                "actual TraitDef Neurotic exists");

            List<string> keys = MindExpansionText.AllMonologueKeys().ToList();
            Check(keys.Count == 36, "36 Gemini monologue keys are selected");
            Check(keys.Distinct().Count() == 36, "36 monologue keys are unique");
            int missing = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                if (MindExpansionText.T(keys[i]) == keys[i])
                {
                    missing++;
                }
            }

            Check(missing == 0, "all 36 monologue keys resolve in the current language or English fallback");

            comp.ResetAxes();
            comp.SetLucidObserver(false);
            comp.SetAbnormalActivity(false);
            Check(
                MindExpansionText.CurrentMonologueKey(comp)
                    == MindExpansionText.IdleMonologueKey(comp.Temperament),
                "zero state selects the Idle monologue");

            comp.SetShame(25f);
            Check(
                MindExpansionText.CurrentMonologueKey(comp)
                    == MindExpansionText.NormalMonologueKey(comp.Temperament, comp.Stage),
                "nonzero state selects the normal monologue");

            Check(comp.SetLucidObserver(true), "lucid state enables for monologue selection");
            Check(
                MindExpansionText.CurrentMonologueKey(comp)
                    == MindExpansionText.ObserverMonologueKey(comp.Temperament, comp.Stage),
                "lucid state selects the observer monologue");
            comp.SetLucidObserver(false);
            comp.ResetAxes();
        }

        private static void CheckDiagnostics(Pawn pawn, Comp_MindExpansion comp)
        {
            comp.ResetAxes();
            MindExpansionDiagnostics d = comp.GetDiagnostics();
            Check(d.Eligible, "diagnostics reports eligibility");
            Check(d.Dead == pawn.Dead, "diagnostics reports death");
            Check(d.Downed == pawn.Downed, "diagnostics reports downed state");
            Check(d.Awake == pawn.health.capacities.CanBeAwake, "diagnostics reports capacity to be awake");
            Check(
                Mathf.Abs(d.Consciousness - pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness)) < 0.0001f,
                "diagnostics reports consciousness");
            Check(
                Mathf.Abs(d.Moving - pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving)) < 0.0001f,
                "diagnostics reports movement capacity");
            Check(
                d.CanMove == pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving),
                "diagnostics reports practical movement capability");
            Check(d.InMentalState == pawn.InMentalState, "diagnostics reports mental state");
            Check(d.Stage == comp.Stage, "diagnostics reports corruption stage");
            Check(d.Temperament == comp.Temperament, "diagnostics reports temperament");
            Check(d.Shame == comp.Shame, "diagnostics reports Shame");

            comp.SetAbnormalActivity(true);
            Check(comp.IsAbnormalActivityActive, "abnormal marker can be set");
            comp.SetAbnormalActivity(false);
            Check(!comp.IsAbnormalActivityActive, "abnormal marker can be cleared");

            List<DebugActionNode> nodes = MindExpansionDebugActions.GetNodes().ToList();
            Check(nodes.Count >= 2, "MindExpansion debug yielder exposes actions");
            Check(
                nodes.All(node => node != null
                    && !string.IsNullOrEmpty(node.label)
                    && node.category != null
                    && node.category.StartsWith("ME_", StringComparison.Ordinal)),
                "debug category uses the ME_ prefix");
        }

        private static void CheckLucidObserver(Pawn pawn, Comp_MindExpansion comp)
        {
            comp.ResetAxes();
            comp.SetAbnormalActivity(false);
            Check(comp.SetLucidObserver(false), "lucid starts disabled");
            if (pawn.jobs != null && pawn.jobs.curJob != null)
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }

            StartWaitJob(pawn, false);
            Check(pawn.CurJobDef == JobDefOf.Wait, "baseline idle job starts before lucid");
            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);

            bool downedBefore = pawn.Downed;
            bool deadBefore = pawn.Dead;
            bool awakeBefore = pawn.health.capacities.CanBeAwake;
            bool canMoveBefore = pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving);
            float consciousnessBefore = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness);
            float movingBefore = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving);

            Check(comp.SetLucidObserver(true), "lucid observer enables");
            Check(comp.IsLucidObserver, "lucid observer flag is on");
            Check(pawn.Downed == downedBefore, "lucid does not force downed");
            Check(pawn.Dead == deadBefore, "lucid does not force death");
            Check(pawn.health.capacities.CanBeAwake == awakeBefore, "lucid does not force awake capacity");
            Check(
                pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving) == canMoveBefore,
                "lucid does not force practical movement capability");
            Check(
                Mathf.Abs(pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness) - consciousnessBefore) < 0.0001f,
                "lucid does not rewrite consciousness capacity");
            Check(
                Mathf.Abs(pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving) - movingBefore) < 0.0001f,
                "lucid does not rewrite movement capacity");

            Check(
                pawn.CurJobDef == JobDefOf.Wait,
                "lucid observer immediately enters the safe in-place Wait job");

            IntVec3 farCell = FindFarCell(pawn);

            Job autonomousMove = JobMaker.MakeJob(JobDefOf.Goto, farCell);
            pawn.jobs.StartJob(
                autonomousMove,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
            Check(
                pawn.CurJobDef == JobDefOf.Wait,
                "autonomous Goto movement is blocked while lucid");

            Job forcedMove = JobMaker.MakeJob(JobDefOf.Goto, farCell);
            forcedMove.playerForced = true;
            pawn.jobs.StartJob(
                forcedMove,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
            Check(
                pawn.CurJobDef == JobDefOf.Wait,
                "player-forced Goto movement is blocked while lucid");

            Job inPlaceJob = JobMaker.MakeJob(JobDefOf.Ingest, pawn.Position);
            Check(
                MindExpansionLucidRules.IsAllowedWhileLucid(pawn, inPlaceJob),
                "an in-place target job is allowed while lucid");
            Job farTargetJob = JobMaker.MakeJob(JobDefOf.Ingest, farCell);
            Check(
                !MindExpansionLucidRules.IsAllowedWhileLucid(pawn, farTargetJob),
                "a far-target job is blocked while lucid");

            MentalStateDef berserk = DefDatabase<MentalStateDef>.GetNamedSilentFail("Berserk");
            Check(berserk != null, "Berserk MentalStateDef exists");
            bool berserkStarted = pawn.mindState.mentalStateHandler.TryStartMentalState(
                berserk,
                "ME-QA",
                true,
                false,
                false,
                null,
                false,
                false,
                false);
            Check(!berserkStarted, "berserk mental state is suppressed while lucid");
            Check(!pawn.InMentalState, "pawn is not in a mental state after berserk suppression");

            Thing meal = null;
            try
            {
                meal = ThingMaker.MakeThing(ThingDefOf.MealSimple);
                GenSpawn.Spawn(meal, pawn.Position, pawn.Map);
                Job realIngest = JobMaker.MakeJob(JobDefOf.Ingest, meal);
                realIngest.count = 1;
                pawn.jobs.StartJob(realIngest, JobCondition.InterruptForced);
                Check(
                    pawn.CurJobDef == JobDefOf.Ingest,
                    "real in-place Ingest job starts while lucid");
            }
            finally
            {
                try
                {
                    StartWaitJob(pawn, false);
                }
                finally
                {
                    if (meal != null && !meal.Destroyed)
                    {
                        meal.Destroy(DestroyMode.Vanish);
                    }
                }
            }

            MentalStateDef fleeDef = DefDatabase<MentalStateDef>.GetNamedSilentFail("PanicFlee");
            if (fleeDef == null)
            {
                fleeDef = DefDatabase<MentalStateDef>.AllDefsListForReading
                    .FirstOrDefault(def => def != null
                        && !string.IsNullOrEmpty(def.defName)
                        && def.defName.IndexOf("Flee", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            Check(fleeDef != null, "Flee or PanicFlee MentalStateDef exists");
            bool fleeStarted = pawn.mindState.mentalStateHandler.TryStartMentalState(
                fleeDef,
                "ME-QA",
                true,
                false,
                false,
                null,
                false,
                false,
                false);
            Check(!fleeStarted, "flee mental state is suppressed while lucid");
            Check(!pawn.InMentalState, "pawn is not in a mental state after flee suppression");

            comp.SetShame(25f);
            CheckNoMoodThought(pawn, "ME_ShameMood", "legacy mood lock stays inactive while lucid");
            comp.ResetAxes();

            Check(comp.SetLucidObserver(false), "lucid observer disables");
            Check(!comp.IsLucidObserver, "lucid observer flag is off");
            Check(!comp.IsActionRestricted, "no independent action restriction remains after manual release");
            Job moveAfter = JobMaker.MakeJob(JobDefOf.Goto, farCell);
            pawn.jobs.StartJob(
                moveAfter,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
            Check(
                pawn.CurJobDef == JobDefOf.Goto,
                "movement is allowed again after lucid is disabled");
            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
        }

        private static void CheckGentleSoothing(Pawn pawn, Comp_MindExpansion comp)
        {
            comp.ResetAxes();
            Check(!comp.ApplyHardProtocol(), "HardProtocol remains a stub");
            Check(comp.ApplyGentleSoothing(), "gentle soothing applies");

            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(
                MindExpansionDefNames.GentleSoothingHediff);
            Check(def != null, "real ME_GentleSoothing HediffDef exists");
            Hediff hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            Check(hediff != null, "gentle soothing hediff is present");
            Check(
                !string.IsNullOrEmpty(hediff.LabelBase) && !hediff.LabelBase.StartsWith("ME_"),
                "gentle soothing hediff label is translated on the health page path");
            Check(
                !string.IsNullOrEmpty(hediff.Description) && !hediff.Description.StartsWith("ME_"),
                "gentle soothing hediff description is translated on the health page path");
            Check(hediff.CurStage != null && hediff.CurStage.painFactor < 1f,
                "gentle soothing provides mild pain relief");
            Check(
                hediff.CurStage.statOffsets != null
                    && hediff.CurStage.statOffsets.Any(modifier =>
                        modifier.stat == StatDefOf.MentalBreakThreshold && modifier.value < 0f),
                "gentle soothing provides an anxiety-relief stat offset");

            HediffComp_Disappears disappears = (hediff as HediffWithComps)?.GetComp<HediffComp_Disappears>();
            Check(
                disappears != null && disappears.EffectiveTicksToDisappear > 0,
                "gentle soothing is temporary");
            CheckMoodOffset(pawn, "ME_SoothingMood", 4f, "gentle soothing provides a positive mood thought");

            pawn.health.RemoveHediff(hediff);
            Check(!comp.IsGentleSoothingActive, "gentle soothing ended state clears");
            CheckNoMoodThought(pawn, "ME_SoothingMood", "gentle soothing mood ends with the hediff");
        }

        private static void CheckRjwBridge(Pawn pawn)
        {
            bool original = MindExpansionMod.Settings.EnableRjwBridge;
            try
            {
                MindExpansionMod.Settings.EnableRjwBridge = false;
                float disabledLevel;
                Check(
                    !RjwBridge.TryGetSexNeedLevel(pawn, out disabledLevel),
                    "RJW bridge degrades quietly when disabled");

                MindExpansionMod.Settings.EnableRjwBridge = original;
                if (!original)
                {
                    Info("RJW bridge is disabled by settings; live need path skipped");
                    return;
                }

                float levelBefore;
                if (!RjwBridge.TryGetSexNeedLevel(pawn, out levelBefore))
                {
                    Info("RJW need unavailable; quiet missing-need fallback accepted");
                    return;
                }

                float delta = levelBefore > 0.5f ? -10f : 10f;
                float expected = Mathf.Clamp01(
                    levelBefore + Mathf.Clamp(delta, -RjwBridge.MaxNeedDelta, RjwBridge.MaxNeedDelta));
                Check(RjwBridge.TryAdjustSexNeed(pawn, delta), "RJW small feedback applies");

                float levelAfter;
                Check(
                    RjwBridge.TryGetSexNeedLevel(pawn, out levelAfter),
                    "RJW need is readable after feedback");
                Check(
                    Mathf.Abs(levelAfter - expected) < 0.0001f,
                    "RJW feedback is clamped to the small limit");

                RjwBridge.TryAdjustSexNeed(pawn, levelBefore - levelAfter);
                float levelRestored;
                Check(
                    RjwBridge.TryGetSexNeedLevel(pawn, out levelRestored),
                    "RJW need is readable after restoration");
                Check(
                    Mathf.Abs(levelRestored - levelBefore) < 0.0001f,
                    "RJW need was restored after feedback test");
            }
            finally
            {
                MindExpansionMod.Settings.EnableRjwBridge = original;
            }
        }

        private static Thought FindMoodThought(Pawn pawn, string defName)
        {
            if (pawn == null
                || pawn.needs == null
                || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null)
            {
                return null;
            }

            pawn.needs.mood.thoughts.situational.Notify_SituationalThoughtsDirty();
            List<Thought> thoughts = new List<Thought>();
            pawn.needs.mood.thoughts.GetAllMoodThoughts(thoughts);
            for (int i = 0; i < thoughts.Count; i++)
            {
                if (thoughts[i] != null
                    && thoughts[i].def != null
                    && thoughts[i].def.defName == defName)
                {
                    return thoughts[i];
                }
            }

            return null;
        }

        private static void CheckMoodOffset(Pawn pawn, string defName, float expected, string label)
        {
            Thought thought = FindMoodThought(pawn, defName);
            Check(thought != null, label + " thought exists");
            Check(
                Mathf.Abs(thought.MoodOffset() - expected) < 0.001f,
                label + " actual mood offset");
        }

        private static void CheckNoMoodThought(Pawn pawn, string defName, string label)
        {
            Check(FindMoodThought(pawn, defName) == null, label);
        }

        private static void StartWaitJob(Pawn pawn, bool playerForced)
        {
            Job job = JobMaker.MakeJob(JobDefOf.Wait);
            job.playerForced = playerForced;
            pawn.jobs.StartJob(
                job,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
        }

        private static IntVec3 FindFarCell(Pawn pawn)
        {
            // A random map corner can be rock or water, so Goto may fail even after release.
            Check(TryFindMovingCells(pawn, out IntVec3 cell, out _),
                "lucid test has a standable, reachable target 5-8 cells away");
            return cell;
        }

        private static Pawn FindTestPawn()
        {
            Pawn fallback = null;
            List<Map> maps = Find.Maps;
            for (int mapIndex = 0; mapIndex < maps.Count; mapIndex++)
            {
                IReadOnlyList<Pawn> pawns = maps[mapIndex].mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (!MindExpansionEligibility.IsEligibleAdult(pawn)
                        || pawn.Downed
                        || pawn.InMentalState
                        || pawn.GetComp<Comp_MindExpansion>() == null)
                    {
                        continue;
                    }

                    if (pawn.IsColonist)
                    {
                        return pawn;
                    }

                    if (fallback == null)
                    {
                        fallback = pawn;
                    }
                }
            }

            return fallback;
        }

        private static Pawn FindPersistedTestPawn()
        {
            List<Map> maps = Find.Maps;
            for (int mapIndex = 0; mapIndex < maps.Count; mapIndex++)
            {
                IReadOnlyList<Pawn> pawns = maps[mapIndex].mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (!MindExpansionEligibility.IsEligibleAdult(pawn) || pawn.Downed || pawn.InMentalState)
                    {
                        continue;
                    }

                    Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
                    if (comp == null)
                    {
                        continue;
                    }

                    if (Mathf.Abs(comp.Shame - 54f) < 0.01f
                        && Mathf.Abs(comp.Corruption - 55f) < 0.01f
                        && Mathf.Abs(comp.Brainwashing - 30f) < 0.01f
                        && comp.IsLucidObserver
                        && comp.IsAbnormalActivityActive)
                    {
                        return pawn;
                    }
                }
            }

            return null;
        }

        private static void PreparePhase1Sandbox()
        {
            if (!IsSandboxSavePath())
            {
                throw new InvalidOperationException("sandbox save guard failed");
            }

            DeleteIfExists(MarkerPath);
            DeleteIfExists(TestSavePath);
        }

        private static void CleanupPhase1()
        {
            try
            {
                if (!IsSandboxSavePath())
                {
                    return;
                }

                DeleteIfExists(MarkerPath);
                DeleteIfExists(TestSavePath);
            }
            catch
            {
                // Phase 1 is already reporting a failure; cleanup must not mask it.
            }
        }

        private static void DeleteIfExists(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static bool EnsureMindTabOpen(Pawn pawn)
        {
            if (pawn == null)
            {
                return false;
            }

            Find.Selector.Select(pawn, false, false);
            InspectPaneUtility.OpenTab(typeof(ITab_MindExpansion));
            MainTabWindow_Inspect inspect = Find.WindowStack.WindowOfType<MainTabWindow_Inspect>();
            return inspect != null && inspect.OpenTabType == typeof(ITab_MindExpansion);
        }

        private static string GetScreenshotPath(string fileName)
        {
            if (!IsSandboxSavePath())
            {
                throw new InvalidOperationException("screenshots outside SandboxSave are forbidden");
            }

            string root = Path.GetFullPath(GenFilePaths.SaveDataFolderPath).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(root, fileName));
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("screenshot escaped SandboxSave: " + full);
            }

            return full;
        }

        private static bool FileExistsNonEmpty(string path)
        {
            return !string.IsNullOrEmpty(path)
                && File.Exists(path)
                && new FileInfo(path).Length > 0;
        }

        public static bool BeginMovingProbe()
        {
            if (!Enabled || !Quicktest || !MovingRequested || !IsSandboxSavePath())
            {
                return false;
            }

            movingActive = false;
            try
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
                }

                PrepareMovingProbe();
                movingActive = true;
                Info("MOVING probe armed; speed="
                    + (Find.TickManager != null ? Find.TickManager.CurTimeSpeed.ToString() : "no-tickmanager"));
                return true;
            }
            catch (Exception ex)
            {
                FailMoving("prepare", ex);
                return false;
            }
        }

        public static void TickMovingProbe()
        {
            if (!movingActive)
            {
                return;
            }

            try
            {
                RecordMovingStep();
                if (!movingStageStarted)
                {
                    movingStageStarted = true;
                    BeginMovingStage(movingStage);
                    if (!movingActive)
                    {
                        return;
                    }
                }

                movingStageTicks++;
                movingTicksLeft--;

                if (movingStage == MoveStageD1 && movingStageStarted)
                {
                    if (movingTravelledCells > 0
                        && movingPawn != null
                        && movingPawn.CurJobDef == JobDefOf.Goto)
                    {
                        MovingLog("Stage D1 real displacement confirmed at 16% after "
                            + movingStageTicks + " ticks (TravelledCells=" + movingTravelledCells + ")");
                        CompleteMovingStage(MoveStageD1);
                        if (!movingActive)
                        {
                            return;
                        }

                        movingStage = MoveStageD2;
                        movingStageStarted = false;
                        return;
                    }
                }
                else if (movingStage == MoveStageB && movingStageStarted)
                {
                    if (ObserveMovingStageB())
                    {
                        CompleteMovingStage(MoveStageB);
                        if (!movingActive)
                        {
                            return;
                        }

                        movingStage = MoveStageC;
                        movingStageStarted = false;
                        return;
                    }
                }

                if (movingTicksLeft > 0)
                {
                    return;
                }

                int completedStage = movingStage;
                CompleteMovingStage(completedStage);
                if (!movingActive)
                {
                    return;
                }

                movingStage = completedStage + 1;
                movingStageStarted = false;
            }
            catch (Exception ex)
            {
                FailMoving(MovingStageName(movingStage), ex);
            }
        }

        private static void PrepareMovingProbe()
        {
            if (!IsSandboxSavePath())
            {
                throw new InvalidOperationException("moving probe requires SandboxSave");
            }

            movingReport.Clear();
            movingPawn = FindMovingTestPawn();
            Check(movingPawn != null, "moving probe found an eligible adult pawn");
            movingComp = movingPawn.GetComp<Comp_MindExpansion>();
            Check(movingComp != null, "moving probe pawn has Comp_MindExpansion");

            ClearInterferingQuicktestHediffs(movingPawn);
            if (movingPawn.jobs != null && movingPawn.jobs.curJob != null)
            {
                movingPawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }

            FillFoodAndRest(movingPawn);
            Check(
                Mathf.Abs(GetMovingLevel(movingPawn) - 1f) < 0.01f,
                "moving probe baseline Moving == 1.00 actual="
                    + GetMovingLevel(movingPawn).ToString("0.000", CultureInfo.InvariantCulture));
            Check(
                Mathf.Abs(GetConsciousnessLevel(movingPawn) - 1f) < 0.01f,
                "moving probe baseline Consciousness == 1.00 actual="
                    + GetConsciousnessLevel(movingPawn).ToString("0.000", CultureInfo.InvariantCulture));
            Check(!movingPawn.Downed, "moving probe baseline pawn is not Downed");

            Check(
                TryFindMovingCells(movingPawn, out movingCellA, out movingCellB),
                "moving probe found two reachable standable cells at distance 5-8");

            Map map = movingPawn.Map;
            movingDoor = FindNearestThing<Building_Door>(map, movingPawn.Position);
            movingBed = FindNearestThing<Building_Bed>(map, movingPawn.Position);

            movingComp.ResetAxes();
            movingComp.SetLucidObserver(false);
            movingComp.SetAbnormalActivity(false);
            Check(movingComp.SetShame(75f), "moving probe set Shame 75");
            Check(movingComp.SetCorruption(54f), "moving probe set Corruption 54");
            Check(EnsureMindTabOpen(movingPawn), "moving probe opened ITab_MindExpansion");

            movingStage = MoveStageA;
            movingStageStarted = false;
            movingTicksLeft = 0;
            movingStageStartPos = movingPawn.Position;
            movingLastPos = movingPawn.Position;
            movingTravelledCells = 0;
            movingDamagePreHediffs.Clear();
            movingCurrentLegPart = "none";

            MovingLog("prepare pawn=" + movingPawn.LabelShort
                + " thingID=" + movingPawn.thingIDNumber
                + " map=" + (map != null ? map.uniqueID : -1)
                + " " + PawnMetricsText());
            MovingLog("prepare cells cellA=" + PositionText(movingCellA)
                + " dist=" + movingPawn.Position.DistanceTo(movingCellA).ToString("0.00", CultureInfo.InvariantCulture)
                + " cellB=" + PositionText(movingCellB)
                + " dist=" + movingPawn.Position.DistanceTo(movingCellB).ToString("0.00", CultureInfo.InvariantCulture));
            MovingLog("prepare structures door=" + ThingText(movingDoor)
                + " doorReach=" + CanReachThing(movingPawn, movingDoor)
                + " bed=" + ThingText(movingBed)
                + " bedReach=" + CanReachThing(movingPawn, movingBed));
        }

        private static void BeginMovingStage(int stage)
        {
            Pawn pawn = movingPawn;
            switch (stage)
            {
                case MoveStageA:
                {
                    MarkMovingStageStart();
                    IntVec3 target = IssueGotoToFartherCell();
                    MovingLog("Stage A 100% baseline Goto target=" + PositionText(target));
                    movingTicksLeft = 60;
                    break;
                }
                case MoveStageB:
                {
                    Check(IsSandboxSavePath(), "moving probe Stage B requires SandboxSave");
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.10f);
                    IntVec3 roomCenter;
                    if (!TryFindClearMovingRoom(pawn, out roomCenter))
                    {
                        Check(false, "Stage B could not prepare a 7x7 clear room area");
                    }

                    BuildTempMovingRoom(pawn, roomCenter);
                    IntVec3 outsideCell = new IntVec3(roomCenter.x - 3, 0, roomCenter.z);
                    pawn.Position = outsideCell;
                    pawn.Notify_Teleported(true, true);
                    MarkMovingStageStart();
                    movingPassedDoorCell = false;
                    movingDoorOpened = false;
                    movingReachedBedCell = false;
                    Check(movingTempDoor != null, "moving probe Stage B temp door exists");
                    Check(movingTempBed != null, "moving probe Stage B temp bed exists");
                    Check(
                        pawn.CanReach(movingTempDoor, PathEndMode.OnCell, Danger.Deadly),
                        "moving probe Stage B pawn can reach temp door at 25%");
                    Check(
                        pawn.CanReach(movingTempBed, PathEndMode.OnCell, Danger.Deadly),
                        "moving probe Stage B pawn can reach temp bed at 25%");
                    IntVec3 target = movingTempBed.Position;
                    IssueForcedGoto(target);
                    MovingLog("Stage B 25% door-bed Goto target=" + PositionText(target)
                        + " OutsideStart=" + PositionText(outsideCell)
                        + " DoorCell=" + PositionText(movingTempDoor.Position)
                        + " BedCell=" + PositionText(target)
                        + " DoorReach=True BedReach=True");
                    movingTicksLeft = 480;
                    break;
                }
                case MoveStageC:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.30f);
                    MarkMovingStageStart();
                    IntVec3 target = IssueGotoToFartherCell();
                    MovingLog("Stage C 16% Goto target=" + PositionText(target));
                    movingTicksLeft = 240;
                    break;
                }
                case MoveStageD1:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.30f);
                    MarkMovingStageStart();
                    IntVec3 target = IssueGotoToFartherCell();
                    MovingLog("Stage D1 16% pre-switch Goto target=" + PositionText(target));
                    movingTicksLeft = 360;
                    break;
                }
                case MoveStageD2:
                {
                    MarkMovingStageStart();
                    MovingLog("Stage D2 15% observing vanilla downed result");
                    movingTicksLeft = 60;
                    break;
                }
                case MoveStageE:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.70f);
                    MarkMovingStageStart();
                    MovingLog("Stage E 14% begin");
                    movingTicksLeft = 45;
                    break;
                }
                case MoveStageF1:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.90f);
                    MarkMovingStageStart();
                    MovingLog("Stage F1 0% begin");
                    movingTicksLeft = 60;
                    break;
                }
                case MoveStageF2:
                {
                    Check(
                        movingComp.SetLucidObserver(true),
                        "moving probe Stage F lucid observer enables at 0% downed");
                    MovingLog("Stage F2 lucid-on begin " + PawnMetricsText()
                        + " Lucid=" + movingComp.IsLucidObserver);
                    movingTicksLeft = 20;
                    break;
                }
                case MoveStageG1:
                {
                    RemoveHediffDef(pawn, "ME_QA_MovingProbe");
                    AddOrSetHediff(pawn, "ME_QA_Consciousness35Probe", 0.50f);
                    MarkMovingStageStart();
                    MovingLog("Stage G1 Consciousness35 alone (no Moving capMod) begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageG2:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.10f);
                    MarkMovingStageStart();
                    MovingLog("Stage G2 Consciousness35 + Moving postFactor 0.25 compounding begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageH0:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.90f);
                    MarkMovingStageStart();
                    MovingLog("Stage H0 return to 0% begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageH1:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.70f);
                    MarkMovingStageStart();
                    MovingLog("Stage H1 0% -> 14% begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageH2:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.50f);
                    MarkMovingStageStart();
                    MovingLog("Stage H2 14% -> 15% begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageH3:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.30f);
                    MarkMovingStageStart();
                    MovingLog("Stage H3 15% -> 16% begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageH4:
                {
                    MarkMovingStageStart();
                    IntVec3 target = IssueGotoToFartherCell();
                    MovingLog("Stage H4 16% recovery Goto target=" + PositionText(target));
                    movingTicksLeft = 240;
                    break;
                }
                case MoveStageH5:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.10f);
                    MarkMovingStageStart();
                    MovingLog("Stage H5 16% -> 25% begin");
                    movingTicksLeft = 60;
                    break;
                }
                case MoveStageH6:
                {
                    RemoveHediffDef(pawn, "ME_QA_MovingProbe");
                    MarkMovingStageStart();
                    IntVec3 target = IssueGotoToFartherCell();
                    MovingLog("Stage H6 25% -> 100% Goto target=" + PositionText(target));
                    movingTicksLeft = 60;
                    break;
                }
                case MoveStageI1:
                {
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.30f);
                    MarkMovingStageStart();
                    MovingLog("Stage I1 reattach 16% before light injury " + PawnMetricsText());
                    BodyPartRecord legPart = FindLegOrFootPart(pawn);
                    Check(legPart != null, "moving probe Stage I found a Leg or Foot body part");
                    movingCurrentLegPart = legPart.def != null ? legPart.def.defName : "unknown";
                    movingDamagePreHediffs = new List<Hediff>(pawn.health.hediffSet.hediffs);
                    Hediff bruise = HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed("Bruise"), pawn, legPart);
                    bruise.Severity = 6f;
                    pawn.health.AddHediff(bruise);
                    int newHediffCount = 0;
                    for (int i = 0; i < pawn.health.hediffSet.hediffs.Count; i++)
                    {
                        if (!movingDamagePreHediffs.Contains(pawn.health.hediffSet.hediffs[i]))
                        {
                            newHediffCount++;
                        }
                    }

                    MovingLog("Stage I1 applied 6.0 bruise to " + movingCurrentLegPart
                        + " newHediffs=" + newHediffCount);
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageI2:
                {
                    MarkMovingStageStart();
                    MovingLog("Stage I2 recovery before independent anesthesia begin");
                    movingTicksLeft = 30;
                    break;
                }
                case MoveStageI3:
                {
                    Check(
                        movingComp.SetLucidObserver(true),
                        "moving probe Stage I lucid observer enables before Anesthetic");
                    Hediff anesthetic = AddOrSetHediff(pawn, "Anesthetic", 1.0f);
                    MovingLog("Stage I3 lucid + Anesthetic begin " + PawnMetricsText()
                        + " Lucid=" + movingComp.IsLucidObserver
                        + " AnestheticSeverity=" + anesthetic.Severity.ToString("0.00", CultureInfo.InvariantCulture));
                    movingTicksLeft = 30;
                    break;
                }
            }
        }

        private static void CompleteMovingStage(int stage)
        {
            Pawn pawn = movingPawn;
            switch (stage)
            {
                case MoveStageA:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving - 1f) < 0.01f,
                        "moving probe Stage A Moving == 1.00 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(CanMove(pawn), "moving probe Stage A CapableOf(Moving) == true");
                    Check(!pawn.Downed, "moving probe Stage A not Downed");
                    Check(
                        CellDistance(movingStageStartPos, pawn.Position) > 0 || movingTravelledCells > 0,
                        "moving probe Stage A baseline actually moved");
                    MovingLog("Stage A result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageB:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving - 0.25f) < 0.01f,
                        "moving probe Stage B Moving == 0.25 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(CanMove(pawn), "moving probe Stage B CapableOf(Moving) == true at 25%");
                    Check(!pawn.Downed, "moving probe Stage B not Downed at 25%");
                    Check(
                        movingDoorOpened,
                        "moving probe Stage B observed the temp room door opening at 25%");
                    Check(
                        movingPassedDoorCell,
                        "moving probe Stage B observed the pawn occupying the temp door cell at 25%");
                    Check(
                        movingReachedBedCell,
                        "moving probe Stage B observed the pawn reaching the temp bed cell at 25%");
                    Check(
                        movingTravelledCells >= 4,
                        "moving probe Stage B travelled >= 4 cells through the door to the bed actual="
                            + movingTravelledCells);
                    IntVec3 doorCell = movingTempDoor != null ? movingTempDoor.Position : IntVec3.Invalid;
                    IntVec3 bedCell = movingTempBed != null ? movingTempBed.Position : IntVec3.Invalid;
                    MovingLog("Stage B result " + PawnMetricsText() + " " + MovementText()
                        + " OutsideStart=" + PositionText(movingStageStartPos)
                        + " DoorCell=" + PositionText(doorCell)
                        + " BedCell=" + PositionText(bedCell)
                        + " DoorOpened=" + movingDoorOpened
                        + " PassedDoorCell=" + movingPassedDoorCell
                        + " ReachedBedCell=" + movingReachedBedCell
                        + " TravelledCells=" + movingTravelledCells);
                    CleanupTempMovingRoom();
                    Check(
                        TryFindMovingCells(pawn, out movingCellA, out movingCellB),
                        "moving probe Stage B refreshed reachable moving cells after temp room cleanup");
                    break;
                }
                case MoveStageC:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving - 0.16f) < 0.01f,
                        "moving probe Stage C Moving == 0.16 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(CanMove(pawn), "moving probe Stage C CapableOf(Moving) == true at 16%");
                    Check(!pawn.Downed, "moving probe Stage C not Downed at 16%");
                    Check(
                        CellDistance(movingStageStartPos, pawn.Position) > 0 || movingTravelledCells > 0,
                        "moving probe Stage C 16% pawn actually moved");
                    float cellsPerSecond = movingTravelledCells / 4f;
                    MovingLog("Stage C result " + PawnMetricsText() + " " + MovementText()
                        + " ObservedCellsPerSecond=" + cellsPerSecond.ToString("0.000", CultureInfo.InvariantCulture));
                    break;
                }
                case MoveStageD1:
                {
                    RecordMovingStep();
                    if (movingTravelledCells <= 0 || pawn.CurJobDef != JobDefOf.Goto)
                    {
                        Check(false, "FAIL moving probe Stage D1 timeout at 16%: no real displacement or Goto ended before 360 ticks (TravelledCells="
                            + movingTravelledCells
                            + " CurJob=" + (pawn.CurJobDef != null ? pawn.CurJobDef.defName : "null")
                            + " Ticks=" + movingStageTicks + ")");
                    }

                    Pass("moving probe Stage D1 confirmed real 16% displacement under active Goto");
                    Check(CanMove(pawn), "moving probe Stage D1 CapableOf(Moving) true before switch");
                    MovingLog("Stage D pre-switch 16% " + PawnMetricsText() + " " + MovementText()
                        + " Ticks=" + movingStageTicks);
                    AddOrSetHediff(pawn, "ME_QA_MovingProbe", 0.50f);
                    RecordMovingStep();
                    MovingLog("Stage D switch-now 15% " + PawnMetricsText() + " " + MovementText());
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 0.15f) < 0.01f,
                        "moving probe Stage D switch-now Moving == 0.15 actual="
                            + GetMovingLevel(pawn).ToString("0.000", CultureInfo.InvariantCulture));
                    Check(
                        !CanMove(pawn),
                        "moving probe Stage D switch-now CapableOf(Moving) == false at 15%");
                    Check(pawn.Downed, "moving probe Stage D switch-now Downed == true at 15%");
                    break;
                }
                case MoveStageD2:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    bool downed = pawn.Downed;
                    bool capable = CanMove(pawn);
                    Check(
                        Mathf.Abs(moving - 0.15f) < 0.01f,
                        "moving probe Stage D Moving remains 0.15 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(!capable, "moving probe Stage D CapableOf(Moving) == false at 15%");
                    Check(downed, "moving probe Stage D Downed == true at 15%");
                    Check(
                        pawn.CurJobDef != JobDefOf.Goto,
                        "moving probe Stage D vanilla interrupted the Goto job on downed (CurJob="
                            + (pawn.CurJobDef != null ? pawn.CurJobDef.defName : "null") + ")");
                    Check(
                        downed && !pawn.InBed(),
                        "moving probe Stage D rescue precondition Downed && !InBed");
                    movingComp.SetShame(75f);
                    movingComp.SetCorruption(54f);
                    CheckNoMoodThought(
                        pawn,
                        MindExpansionDefNames.ShameMoodThought,
                        "moving probe Stage D downed ME_ShameMood stays inactive");
                    string monologueKey = MindExpansionText.CurrentMonologueKey(movingComp);
                    Check(
                        !string.IsNullOrEmpty(monologueKey),
                        "moving probe Stage D downed monologue key exists");
                    Check(
                        monologueKey == MindExpansionText.NormalMonologueKey(
                            movingComp.Temperament,
                            movingComp.Stage),
                        "moving probe Stage D downed monologue is the normal monologue");
                    string monologueText = MindExpansionText.T(monologueKey);
                    Check(
                        !string.IsNullOrEmpty(monologueText) && monologueText != monologueKey,
                        "moving probe Stage D downed monologue translation resolves");
                    MovingLog("Stage D downed result " + PawnMetricsText() + " " + MovementText()
                        + " RescueEligible=" + (downed && !pawn.InBed())
                        + " MoodOffset=-12 Monologue=" + monologueKey);
                    break;
                }
                case MoveStageE:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving - 0.14f) < 0.01f,
                        "moving probe Stage E Moving == 0.14 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(!CanMove(pawn), "moving probe Stage E CapableOf(Moving) == false at 14%");
                    Check(pawn.Downed, "moving probe Stage E stays Downed at 14%");
                    MovingLog("Stage E result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageF1:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving) < 0.01f,
                        "moving probe Stage F Moving == 0.00 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(!CanMove(pawn), "moving probe Stage F CapableOf(Moving) == false at 0%");
                    Check(
                        Mathf.Abs(GetConsciousnessLevel(pawn) - 1f) < 0.01f,
                        "moving probe Stage F Consciousness == 1.00 at 0%");
                    Check(pawn.health.capacities.CanBeAwake, "moving probe Stage F CanBeAwake == true at 0%");
                    Check(pawn.Downed, "moving probe Stage F Downed == true at 0%");
                    MovingLog("Stage F 0% result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageF2:
                {
                    RecordMovingStep();
                    Check(
                        movingComp.IsLucidObserver,
                        "moving probe Stage F lucid observer stays enabled at 0% downed");
                    Check(
                        pawn.Downed,
                        "moving probe Stage F lucid observer does not cancel vanilla downed at 0%");
                    Check(!CanMove(pawn), "moving probe Stage F still cannot move while lucid at 0%");
                    MovingLog("Stage F lucid-on result " + PawnMetricsText()
                        + " Lucid=" + movingComp.IsLucidObserver);
                    Check(
                        movingComp.SetLucidObserver(false),
                        "moving probe Stage F lucid observer disables after 0% check");
                    MovingLog("Stage F lucid-off " + PawnMetricsText()
                        + " Lucid=" + movingComp.IsLucidObserver);
                    break;
                }
                case MoveStageG1:
                {
                    RecordMovingStep();
                    float consciousness = GetConsciousnessLevel(pawn);
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(consciousness - 0.35f) < 0.01f,
                        "moving probe Stage G1 Consciousness == 0.35 actual="
                            + consciousness.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(
                        pawn.health.capacities.CanBeAwake,
                        "moving probe Stage G1 CanBeAwake == true at Consciousness 35%");
                    Check(
                        Mathf.Abs(moving - 0.35f) < 0.02f,
                        "moving probe Stage G1 Consciousness 35% scales vanilla Moving to ~0.35 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(CanMove(pawn), "moving probe Stage G1 CapableOf(Moving) == true with Consciousness 35% alone");
                    Check(!pawn.Downed, "moving probe Stage G1 not Downed with Consciousness 35% alone");
                    MovingLog("Stage G1 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageG2:
                {
                    RecordMovingStep();
                    float consciousness = GetConsciousnessLevel(pawn);
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(consciousness - 0.35f) < 0.01f,
                        "moving probe Stage G2 Consciousness remains 0.35 actual="
                            + consciousness.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(
                        pawn.health.capacities.CanBeAwake,
                        "moving probe Stage G2 CanBeAwake == true at Consciousness 35%");
                    Check(
                        Mathf.Abs(moving - 0.0875f) <= 0.01f,
                        "moving probe Stage G2 Consciousness 35% * Moving postFactor 0.25 compounds to ~0.0875 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(!CanMove(pawn), "moving probe Stage G2 CapableOf(Moving) == false at Moving ~0.0875");
                    Check(pawn.Downed, "moving probe Stage G2 Downed == true despite Consciousness 35% and Moving postFactor 0.25");
                    MovingLog("Stage G2 result " + PawnMetricsText() + " " + MovementText());
                    RemoveHediffDef(pawn, "ME_QA_Consciousness35Probe");
                    MovingLog("Stage G removed ME_QA_Consciousness35Probe " + PawnMetricsText());
                    break;
                }
                case MoveStageH0:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn)) < 0.01f,
                        "moving probe Stage H0 returned to Moving == 0.00");
                    Check(
                        Mathf.Abs(GetConsciousnessLevel(pawn) - 1f) < 0.01f,
                        "moving probe Stage H0 Consciousness restored to 1.00 after probe removal");
                    Check(pawn.health.capacities.CanBeAwake, "moving probe Stage H0 CanBeAwake == true");
                    Check(pawn.Downed, "moving probe Stage H0 stays Downed at 0%");
                    MovingLog("Stage H0 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH1:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 0.14f) < 0.01f,
                        "moving probe Stage H1 Moving == 0.14");
                    Check(pawn.Downed, "moving probe Stage H1 stays Downed at 14%");
                    MovingLog("Stage H1 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH2:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 0.15f) < 0.01f,
                        "moving probe Stage H2 Moving == 0.15");
                    Check(pawn.Downed, "moving probe Stage H2 stays Downed at 15%");
                    MovingLog("Stage H2 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH3:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 0.16f) < 0.01f,
                        "moving probe Stage H3 Moving == 0.16");
                    Check(CanMove(pawn), "moving probe Stage H3 CapableOf(Moving) == true at 16%");
                    Check(
                        !pawn.Downed,
                        "moving probe Stage H3 vanilla automatically clears Downed at 16%");
                    MovingLog("Stage H3 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH4:
                {
                    RecordMovingStep();
                    Check(!pawn.Downed, "moving probe Stage H4 remains not Downed after recovery Goto");
                    Check(
                        CellDistance(movingStageStartPos, pawn.Position) > 0 || movingTravelledCells > 0,
                        "moving probe Stage H4 recovered pawn stands and moves under Goto");
                    MovingLog("Stage H4 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH5:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 0.25f) < 0.01f,
                        "moving probe Stage H5 Moving == 0.25");
                    Check(CanMove(pawn), "moving probe Stage H5 CapableOf(Moving) == true at 25%");
                    Check(!pawn.Downed, "moving probe Stage H5 not Downed at 25%");
                    MovingLog("Stage H5 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageH6:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        Mathf.Abs(moving - 1f) < 0.01f,
                        "moving probe Stage H6 Moving == 1.00 after probe removal actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(
                        Mathf.Abs(GetConsciousnessLevel(pawn) - 1f) < 0.01f,
                        "moving probe Stage H6 Consciousness == 1.00");
                    Check(CanMove(pawn), "moving probe Stage H6 CapableOf(Moving) == true at 100%");
                    Check(!pawn.Downed, "moving probe Stage H6 not Downed at 100%");
                    Check(
                        CellDistance(movingStageStartPos, pawn.Position) > 0 || movingTravelledCells > 0,
                        "moving probe Stage H6 fully restored pawn moves under Goto");
                    MovingLog("Stage H6 result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageI1:
                {
                    RecordMovingStep();
                    float moving = GetMovingLevel(pawn);
                    Check(
                        moving <= 0.15f && !CanMove(pawn),
                        "moving probe Stage I1 light leg injury drops Moving to <= 0.15 actual="
                            + moving.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(
                        pawn.Downed,
                        "moving probe Stage I1 light leg injury triggers Downed == true");
                    MovingLog("Stage I1 light-injury result " + PawnMetricsText()
                        + " InjuryPart=" + movingCurrentLegPart);
                    RemoveNewHediffsSince(pawn, movingDamagePreHediffs);
                    RemoveHediffDef(pawn, "ME_QA_MovingProbe");
                    movingDamagePreHediffs.Clear();
                    MovingLog("Stage I1 cleaned injury and moving probe " + PawnMetricsText());
                    break;
                }
                case MoveStageI2:
                {
                    RecordMovingStep();
                    Check(
                        Mathf.Abs(GetMovingLevel(pawn) - 1f) < 0.01f,
                        "moving probe Stage I2 recovered Moving == 1.00");
                    Check(
                        Mathf.Abs(GetConsciousnessLevel(pawn) - 1f) < 0.01f,
                        "moving probe Stage I2 recovered Consciousness == 1.00");
                    Check(pawn.health.capacities.CanBeAwake, "moving probe Stage I2 CanBeAwake == true");
                    Check(!pawn.Downed, "moving probe Stage I2 recovered not Downed before Anesthetic");
                    MovingLog("Stage I2 recovery result " + PawnMetricsText() + " " + MovementText());
                    break;
                }
                case MoveStageI3:
                {
                    RecordMovingStep();
                    float consciousness = GetConsciousnessLevel(pawn);
                    bool canBeAwake = pawn.health.capacities.CanBeAwake;
                    bool downed = pawn.Downed;
                    Check(
                        consciousness < 0.30f,
                        "moving probe Stage I3 Anesthetic Consciousness < 0.30 actual="
                            + consciousness.ToString("0.000", CultureInfo.InvariantCulture));
                    Check(!canBeAwake, "moving probe Stage I3 Anesthetic CanBeAwake == false");
                    Check(downed, "moving probe Stage I3 Anesthetic Downed == true");
                    Check(
                        movingComp.IsLucidObserver,
                        "moving probe Stage I3 lucid observer stayed enabled without masking coma");
                    MovingLog("Stage I3 result " + PawnMetricsText()
                        + " Lucid=" + movingComp.IsLucidObserver);
                    RemoveHediffDef(pawn, "Anesthetic");
                    Check(
                        movingComp.SetLucidObserver(false),
                        "moving probe Stage I3 lucid observer disables after Anesthetic check");
                    Check(movingComp.ResetAxes(), "moving probe clears three axes after Anesthetic check");
                    Check(
                        movingComp.Shame == 0f && movingComp.Corruption == 0f && movingComp.Brainwashing == 0f,
                        "moving probe axes are zero after cleanup");
                    MovingLog("Stage I3 cleanup " + PawnMetricsText()
                        + " Shame=" + movingComp.Shame.ToString("0.0", CultureInfo.InvariantCulture)
                        + " Corruption=" + movingComp.Corruption.ToString("0.0", CultureInfo.InvariantCulture)
                        + " Brainwashing=" + movingComp.Brainwashing.ToString("0.0", CultureInfo.InvariantCulture));
                    FinishMovingProbe();
                    break;
                }
            }
        }

        private static void FinishMovingProbe()
        {
            movingActive = false;
            CleanupTempMovingRoom();
            string reportPath = GetScreenshotPath("ME_Moving_Thresholds_Live.txt");
            movingReport.Add("RESULT=MOVING_PASS");
            File.WriteAllLines(reportPath, movingReport.ToArray());
            Log.Message("[ME-MOVING] report written: " + reportPath);
            Pass("RESULT=MOVING_PASS");
            RequestQuitIfNeeded();
        }

        private static void FailMoving(string stage, Exception ex)
        {
            movingActive = false;
            try
            {
                CleanupTempMovingRoom();
            }
            catch
            {
            }

            string failure = "RESULT=FAIL MOVING " + stage + " " + ex.GetType().Name + ": " + ex.Message;
            try
            {
                string line = "FAIL " + failure;
                movingReport.Add(line);
                Log.Message("[ME-MOVING] " + line);
                if (IsSandboxSavePath())
                {
                    string reportPath = GetScreenshotPath("ME_Moving_Thresholds_Live.txt");
                    File.WriteAllLines(reportPath, movingReport.ToArray());
                }
            }
            catch
            {
            }

            Fail(failure);
            RequestQuitIfNeeded();
        }

        private static string MovingStageName(int stage)
        {
            switch (stage)
            {
                case MoveStageA: return "A";
                case MoveStageB: return "B";
                case MoveStageC: return "C";
                case MoveStageD1: return "D1";
                case MoveStageD2: return "D2";
                case MoveStageE: return "E";
                case MoveStageF1: return "F1";
                case MoveStageF2: return "F2";
                case MoveStageG1: return "G1";
                case MoveStageG2: return "G2";
                case MoveStageH0: return "H0";
                case MoveStageH1: return "H1";
                case MoveStageH2: return "H2";
                case MoveStageH3: return "H3";
                case MoveStageH4: return "H4";
                case MoveStageH5: return "H5";
                case MoveStageH6: return "H6";
                case MoveStageI1: return "I1";
                case MoveStageI2: return "I2";
                case MoveStageI3: return "I3";
                default: return stage.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static void MovingLog(string line)
        {
            Log.Message("[ME-MOVING] " + line);
            movingReport.Add(line);
        }

        private static string PawnMetricsText()
        {
            Pawn pawn = movingPawn;
            float moving = GetMovingLevel(pawn);
            bool capable = CanMove(pawn);
            float consciousness = GetConsciousnessLevel(pawn);
            bool canBeAwake = pawn.health.capacities.CanBeAwake;
            bool downed = pawn.Downed;
            float moveSpeed = pawn.GetStatValue(StatDefOf.MoveSpeed);
            float manipulation = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Manipulation);
            float talking = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Talking);
            string posture = pawn.GetPosture().ToString();
            string job = pawn.CurJobDef != null ? pawn.CurJobDef.defName : "null";
            return string.Format(
                CultureInfo.InvariantCulture,
                "Moving={0:0.000} CapableMove={1} Consciousness={2:0.000} CanBeAwake={3} Downed={4} MoveSpeed={5:0.000} Manipulation={6:0.000} Talking={7:0.000} Posture={8} CurJob={9}",
                moving,
                capable,
                consciousness,
                canBeAwake,
                downed,
                moveSpeed,
                manipulation,
                talking,
                posture,
                job);
        }

        private static string MovementText()
        {
            return "StartPos=" + PositionText(movingStageStartPos)
                + " EndPos=" + PositionText(movingPawn.Position)
                + " NetDisplacement=" + CellDistance(movingStageStartPos, movingPawn.Position)
                + " TravelledCells=" + movingTravelledCells;
        }

        private static string PositionText(IntVec3 cell)
        {
            return "(" + cell.x + "," + cell.y + "," + cell.z + ")";
        }

        private static string ThingText(Thing thing)
        {
            if (thing == null)
            {
                return "none";
            }

            return thing.def.defName + "@" + PositionText(thing.Position);
        }

        private static int CellDistance(IntVec3 a, IntVec3 b)
        {
            return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y) + Mathf.Abs(a.z - b.z);
        }

        private static void RecordMovingStep()
        {
            if (movingPawn == null)
            {
                return;
            }

            IntVec3 position = movingPawn.Position;
            if (position != movingLastPos)
            {
                movingTravelledCells += CellDistance(movingLastPos, position);
                movingLastPos = position;
            }
        }

        private static void MarkMovingStageStart()
        {
            movingStageStartPos = movingPawn.Position;
            movingLastPos = movingPawn.Position;
            movingTravelledCells = 0;
            movingStageTicks = 0;
        }

        private static bool ObserveMovingStageB()
        {
            if (movingPawn == null)
            {
                return false;
            }

            if (movingTempDoor != null)
            {
                if (movingTempDoor.Open)
                {
                    movingDoorOpened = true;
                }

                if (movingPawn.Position == movingTempDoor.Position)
                {
                    movingPassedDoorCell = true;
                }
            }

            if (movingTempBed != null && movingPawn.Position == movingTempBed.Position)
            {
                movingReachedBedCell = true;
            }

            return movingPassedDoorCell && movingReachedBedCell;
        }

        private static bool TryFindClearMovingRoom(Pawn pawn, out IntVec3 center)
        {
            center = IntVec3.Invalid;
            if (pawn == null || pawn.Map == null)
            {
                return false;
            }

            Map map = pawn.Map;
            IntVec3 origin = pawn.Position;
            for (int radius = 0; radius <= 35; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                        {
                            continue;
                        }

                        IntVec3 candidate = new IntVec3(origin.x + dx, 0, origin.z + dz);
                        if (IsClearMovingRoomArea(map, candidate))
                        {
                            center = candidate;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool IsClearMovingRoomArea(Map map, IntVec3 center)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dz = -3; dz <= 3; dz++)
                {
                    IntVec3 cell = new IntVec3(center.x + dx, 0, center.z + dz);
                    if (!cell.InBounds(map))
                    {
                        return false;
                    }

                    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
                    if (terrain == null
                        || terrain.passability == Traversability.Impassable
                        || terrain.affordances == null
                        || !terrain.affordances.Contains(TerrainAffordanceDefOf.Light))
                    {
                        return false;
                    }

                    List<Thing> things = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing thing = things[i];
                        if (thing == null)
                        {
                            continue;
                        }

                        if (thing is Pawn)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static void ClearMovingRoomArea(Map map, IntVec3 center)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dz = -3; dz <= 3; dz++)
                {
                    IntVec3 cell = new IntVec3(center.x + dx, 0, center.z + dz);
                    List<Thing> snapshot = new List<Thing>(map.thingGrid.ThingsListAt(cell));
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        Thing thing = snapshot[i];
                        if (thing == null || thing.Destroyed || thing is Pawn)
                        {
                            continue;
                        }

                        thing.Destroy(DestroyMode.Vanish);
                    }
                }
            }
        }

        private static void BuildTempMovingRoom(Pawn pawn, IntVec3 center)
        {
            Map map = pawn.Map;
            ClearMovingRoomArea(map, center);
            for (int dx = -2; dx <= 2; dx++)
            {
                for (int dz = -2; dz <= 2; dz++)
                {
                    if (Mathf.Abs(dx) != 2 && Mathf.Abs(dz) != 2)
                    {
                        continue;
                    }

                    IntVec3 cell = new IntVec3(center.x + dx, 0, center.z + dz);
                    if (dx == -2 && dz == 0)
                    {
                        Building_Door door = (Building_Door)ThingMaker.MakeThing(
                            ThingDefOf.Door,
                            ThingDefOf.WoodLog);
                        door.SetFaction(Faction.OfPlayer);
                        GenSpawn.Spawn(door, cell, map);
                        movingTempDoor = door;
                        movingTempThings.Add(door);
                    }
                    else
                    {
                        Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                        wall.SetFaction(Faction.OfPlayer);
                        GenSpawn.Spawn(wall, cell, map);
                        movingTempThings.Add(wall);
                    }
                }
            }

            IntVec3 bedCell = new IntVec3(center.x + 1, 0, center.z);
            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.SleepingSpot);
            bed.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(bed, bedCell, map);
            movingTempBed = bed;
            movingTempThings.Add(bed);
        }

        private static void CleanupTempMovingRoom()
        {
            for (int i = 0; i < movingTempThings.Count; i++)
            {
                Thing thing = movingTempThings[i];
                if (thing == null || thing.Destroyed)
                {
                    continue;
                }

                thing.Destroy(DestroyMode.Vanish);
            }

            movingTempThings.Clear();
            movingTempDoor = null;
            movingTempBed = null;
            movingPassedDoorCell = false;
            movingDoorOpened = false;
            movingReachedBedCell = false;
        }

        private static void IssueForcedGoto(IntVec3 target)
        {
            Job job = JobMaker.MakeJob(JobDefOf.Goto, target);
            job.playerForced = true;
            movingPawn.jobs.StartJob(
                job,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
        }

        private static IntVec3 IssueGotoToFartherCell()
        {
            Pawn pawn = movingPawn;
            IntVec3 target = pawn.Position.DistanceTo(movingCellA) >= pawn.Position.DistanceTo(movingCellB)
                ? movingCellA
                : movingCellB;
            Job job = JobMaker.MakeJob(JobDefOf.Goto, target);
            pawn.jobs.StartJob(
                job,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                false);
            return target;
        }

        private static float GetMovingLevel(Pawn pawn)
        {
            return pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving);
        }

        private static float GetConsciousnessLevel(Pawn pawn)
        {
            return pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness);
        }

        private static bool CanMove(Pawn pawn)
        {
            return pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving);
        }

        private static bool CanReachThing(Pawn pawn, Thing thing)
        {
            if (pawn == null || thing == null || pawn.Map == null)
            {
                return false;
            }

            return pawn.CanReach(thing, PathEndMode.Touch, Danger.Deadly);
        }

        private static Pawn FindMovingTestPawn()
        {
            Pawn fallback = null;
            List<Map> maps = Find.Maps;
            for (int mapIndex = 0; mapIndex < maps.Count; mapIndex++)
            {
                IReadOnlyList<Pawn> pawns = maps[mapIndex].mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (!MindExpansionEligibility.IsEligibleAdult(pawn)
                        || pawn.Dead
                        || pawn.InMentalState
                        || pawn.GetComp<Comp_MindExpansion>() == null)
                    {
                        continue;
                    }

                    if (pawn.IsColonist && !pawn.Downed)
                    {
                        return pawn;
                    }

                    if (fallback == null)
                    {
                        fallback = pawn;
                    }
                }
            }

            return fallback;
        }

        private static void ClearInterferingQuicktestHediffs(Pawn pawn)
        {
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return;
            }

            ThoughtDef shameDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(MindExpansionDefNames.ShameMoodThought);
            ThoughtDef soothingDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(MindExpansionDefNames.SoothingMoodThought);
            for (int pass = 0; pass < 4; pass++)
            {
                Hediff nullShame = shameDef != null ? pawn.health.hediffSet.ThoughtNullifyingHediff(shameDef) : null;
                Hediff nullSoothing = soothingDef != null ? pawn.health.hediffSet.ThoughtNullifyingHediff(soothingDef) : null;
                List<Hediff> existing = new List<Hediff>(pawn.health.hediffSet.hediffs);
                bool removedAny = false;
                for (int i = 0; i < existing.Count; i++)
                {
                    Hediff h = existing[i];
                    if (h == null)
                    {
                        continue;
                    }

                    bool affectsCoreCaps = h.CurStage != null
                        && h.CurStage.capMods != null
                        && h.CurStage.capMods.Any(m =>
                            m != null && (m.capacity == PawnCapacityDefOf.Moving
                                || m.capacity == PawnCapacityDefOf.Consciousness));
                    if (h is Hediff_Injury
                        || h is Hediff_MissingPart
                        || (h.def != null && h.def.isBad)
                        || h == nullShame
                        || h == nullSoothing
                        || affectsCoreCaps)
                    {
                        pawn.health.RemoveHediff(h);
                        removedAny = true;
                    }
                }

                if (!removedAny)
                {
                    break;
                }
            }
        }

        private static void RemoveNewHediffsSince(Pawn pawn, List<Hediff> before)
        {
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return;
            }

            List<Hediff> current = new List<Hediff>(pawn.health.hediffSet.hediffs);
            for (int i = 0; i < current.Count; i++)
            {
                if (current[i] != null && (before == null || !before.Contains(current[i])))
                {
                    pawn.health.RemoveHediff(current[i]);
                }
            }
        }

        private static void FillFoodAndRest(Pawn pawn)
        {
            if (pawn == null || pawn.needs == null)
            {
                return;
            }

            if (pawn.needs.food != null)
            {
                pawn.needs.food.CurLevel = pawn.needs.food.MaxLevel;
            }

            if (pawn.needs.rest != null)
            {
                pawn.needs.rest.CurLevel = pawn.needs.rest.MaxLevel;
            }
        }

        private static Hediff AddOrSetHediff(Pawn pawn, string defName, float severity)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(defName);
            Check(def != null, "test HediffDef exists: " + defName);
            Hediff hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (hediff == null)
            {
                hediff = pawn.health.AddHediff(def);
            }

            hediff.Severity = severity;
            return hediff;
        }

        private static void RemoveHediffDef(Pawn pawn, string defName)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(defName);
            if (def == null)
            {
                return;
            }

            Hediff hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (hediff != null)
            {
                pawn.health.RemoveHediff(hediff);
            }
        }

        private static bool TryFindMovingCells(Pawn pawn, out IntVec3 cellA, out IntVec3 cellB)
        {
            cellA = IntVec3.Invalid;
            cellB = IntVec3.Invalid;
            if (pawn == null || pawn.Map == null)
            {
                return false;
            }

            Map map = pawn.Map;
            IntVec3 origin = pawn.Position;
            List<IntVec3> candidates = new List<IntVec3>();
            for (int dx = -8; dx <= 8; dx++)
            {
                for (int dz = -8; dz <= 8; dz++)
                {
                    IntVec3 candidate = new IntVec3(origin.x + dx, origin.y, origin.z + dz);
                    if (!candidate.InBounds(map))
                    {
                        continue;
                    }

                    float distance = origin.DistanceTo(candidate);
                    if (distance < 5f || distance > 8f)
                    {
                        continue;
                    }

                    if (!candidate.Standable(map) || !candidate.Walkable(map))
                    {
                        continue;
                    }

                    if (!pawn.CanReach(candidate, PathEndMode.OnCell, Danger.Deadly))
                    {
                        continue;
                    }

                    candidates.Add(candidate);
                }
            }

            if (candidates.Count < 2)
            {
                return false;
            }

            List<IntVec3> ordered = candidates
                .OrderByDescending(candidate => CountOpenNeighbors(map, candidate))
                .ThenBy(candidate => candidate.x)
                .ThenBy(candidate => candidate.z)
                .ToList();
            IntVec3 first = ordered[0];
            cellA = first;
            cellB = ordered
                .Skip(1)
                .OrderByDescending(candidate => candidate.DistanceTo(first))
                .ThenBy(candidate => candidate.x)
                .ThenBy(candidate => candidate.z)
                .First();
            return true;
        }

        private static int CountOpenNeighbors(Map map, IntVec3 cell)
        {
            int count = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    IntVec3 neighbor = new IntVec3(cell.x + dx, cell.y, cell.z + dz);
                    if (neighbor.InBounds(map)
                        && neighbor.Standable(map)
                        && neighbor.Walkable(map))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static T FindNearestThing<T>(Map map, IntVec3 origin) where T : Thing
        {
            if (map == null)
            {
                return null;
            }

            T best = null;
            float bestDistance = float.MaxValue;
            foreach (Thing thing in map.listerThings.AllThings)
            {
                T candidate = thing as T;
                if (candidate == null || candidate.Destroyed || !candidate.Spawned)
                {
                    continue;
                }

                float distance = origin.DistanceTo(candidate.Position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            return best;
        }

        private static BodyPartRecord FindLegOrFootPart(Pawn pawn)
        {
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return null;
            }

            foreach (BodyPartRecord part in pawn.health.hediffSet.GetNotMissingParts())
            {
                if (part == null || part.def == null || string.IsNullOrEmpty(part.def.defName))
                {
                    continue;
                }

                string name = part.def.defName;
                if (name.IndexOf("Leg", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Foot", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return part;
                }
            }

            return null;
        }


        // =====================================================================
        // M3.2 Core QA suite (ASFR disabled)
        // =====================================================================
        public const string SwitchM3 = "-me-qa-m3";
        public const string SwitchM3Load = "-me-qa-m3-load";
        public const string M3TestSaveName = "ME_M3_Test";
        public const string M3MarkerFileName = "ME_M3_Test.qa";

        public static bool M3Requested;
        public static bool M3LoadRequested;
        private static readonly List<Pawn> m3Pawns = new List<Pawn>();
        private static readonly List<Thing> m3TempThings = new List<Thing>();
        private static bool m3BedroomBuilt;
        private static bool m3GatherSpotSpawned;
        private static Building_Bed m3PersonaBed;

        public static string M3TestSavePath
        {
            get { return GenFilePaths.FilePathForSavedGame(M3TestSaveName); }
        }

        public static string M3MarkerPath
        {
            get { return Path.Combine(GenFilePaths.SaveDataFolderPath, M3MarkerFileName); }
        }

        public static string ActiveTestSaveName
        {
            get { return M3LoadRequested ? M3TestSaveName : TestSaveName; }
        }

        public static string ActiveTestSavePath
        {
            get { return GenFilePaths.FilePathForSavedGame(ActiveTestSaveName); }
        }

        public static string ActiveMarkerPath
        {
            get
            {
                return Path.Combine(
                    GenFilePaths.SaveDataFolderPath,
                    M3LoadRequested ? M3MarkerFileName : MarkerFileName);
            }
        }

        public static void RunM3Phase1(QaGameComponent component)
        {
            if (!Enabled || !M3Requested || !IsSandboxSavePath())
            {
                return;
            }

            try
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                EnsureNotAsfrLoaded();
                DeleteIfExists(M3MarkerPath);
                DeleteIfExists(M3TestSavePath);
                Info("M3 suite start; activeMods=" + ActiveModListText());

                CheckM3SettingsAndMigration();
                Pawn anchor = FindTestPawn();
                Check(anchor != null, "M3 quicktest map contains an eligible adult test pawn");
                CheckM3DefsAndLegacyMood(anchor);
                CheckM3HarmonyPatchesInstalled();
                int m3StartTicksGame = Find.TickManager.TicksGame;
                int m3StartGameStartAbsTick = M3GetGameStartAbsTick();
                CheckM3ExperienceOutcomes(anchor);
                CheckM3RjwRealPath(anchor);
                CheckM3SamePawnContrast(anchor);
                CheckM3BehaviorWeightsAndRjwHooks(anchor);

                // Behavior sampling advances the QA clock; restore it so the 15-day timeline
                // starts from a clean baseline and its history / impressions are still live
                // when the cold reload snapshot is written.
                Find.TickManager.DebugSetTicksGame(m3StartTicksGame);
                M3SetGameStartAbsTick(m3StartGameStartAbsTick);
                CheckM3Timeline(component, anchor);

                Find.Selector.Select(anchor, false, false);
                Check(EnsureMindTabOpen(anchor), "M3 mind tab opens with the extended memory section");
                Check(anchor.GetComp<Comp_MindExpansion>() != null, "M3 anchor still owns Comp_MindExpansion");

                RefreshM3ReloadExpectations(component);
                component.M3PreparedForReload = true;
                GameDataSaveLoader.SaveGame(M3TestSaveName);
                Check(File.Exists(M3TestSavePath), "M3 test save written: " + M3TestSavePath);
                File.WriteAllText(M3MarkerPath, "ME-QA M3\n");
                Info("M3 PHASE1 PASS saved=" + M3TestSavePath);
                RequestQuitIfNeeded();
            }
            catch (Exception ex)
            {
                Fail("RESULT=FAIL M3 PHASE1 " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
                RequestQuitIfNeeded();
            }
        }

        public static void RunM3Phase2(QaGameComponent component)
        {
            if (!Enabled || !M3LoadRequested || !IsSandboxSavePath() || !component.M3PreparedForReload)
            {
                return;
            }

            try
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                Check(File.Exists(M3MarkerPath), "M3 marker exists before automatic load");
                Check(File.Exists(M3TestSavePath), "M3 save exists before automatic load");
                Check(component.M3PreparedForReload, "M3 reload marker survived the save");

                Pawn a = FindPawnByThingId(component.M3GroupAId);
                Pawn b = FindPawnByThingId(component.M3GroupBId);
                Pawn c = FindPawnByThingId(component.M3GroupCId);
                Pawn guide = FindPawnByThingId(component.M3GuideId);
                Check(a != null && b != null && c != null, "M3 timeline pawns survived cold reload");
                Check(guide != null, "M3 guide pawn survived cold reload");
                Comp_MindExpansion ca = a.GetComp<Comp_MindExpansion>();
                Comp_MindExpansion cb = b.GetComp<Comp_MindExpansion>();
                Comp_MindExpansion cc = c.GetComp<Comp_MindExpansion>();
                Check(ca != null && cb != null && cc != null, "M3 timeline comps survived cold reload");

                CheckNear(ca.Shame, component.M3SavedAShame, "A shame persisted after cold reload");
                CheckNear(ca.Corruption, component.M3SavedACorruption, "A corruption persisted after cold reload");
                CheckNear(ca.Brainwashing, component.M3SavedABrainwashing, "A brainwashing persisted after cold reload");
                CheckNear(cb.Shame, component.M3SavedBShame, "B shame persisted after cold reload");
                CheckNear(cb.Corruption, component.M3SavedBCorruption, "B corruption persisted after cold reload");
                CheckNear(cb.Brainwashing, component.M3SavedBBrainwashing, "B brainwashing persisted after cold reload");
                CheckNear(cc.Shame, component.M3SavedCShame, "C shame persisted after cold reload");
                CheckNear(cc.Corruption, component.M3SavedCCorruption, "C corruption persisted after cold reload");
                CheckNear(cc.Brainwashing, component.M3SavedCBrainwashing, "C brainwashing persisted after cold reload");

                Check(
                    MindExpansionApi.GetRecentExperiences(b).Count == component.M3SavedBExperienceCount,
                    "B bounded experience history persisted after cold reload");
                Check(
                    MindExpansionApi.GetRecentExperiences(c).Count == component.M3SavedCExperienceCount,
                    "C bounded experience history persisted after cold reload");
                Check(!string.IsNullOrEmpty(component.M3SavedBThought), "B memory thought def was recorded before reload");
                Check(FindMoodThought(b, component.M3SavedBThought) != null,
                    "B time limited memory thought persisted after cold reload");
                Check(!string.IsNullOrEmpty(component.M3SavedCThought), "C memory thought def was recorded before reload");
                Check(FindMoodThought(c, component.M3SavedCThought) != null,
                    "C time limited memory thought persisted after cold reload");
                Check(
                    cc.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide)
                        == component.M3SavedCGuideActive,
                    "C short lived guide impression persisted and expired consistently after cold reload");

                float aS = ca.Shame, aC = ca.Corruption, aB = ca.Brainwashing;
                float bS = cb.Shame, bC = cb.Corruption, bB = cb.Brainwashing;
                float cS = cc.Shame, cC = cc.Corruption, cB = cc.Brainwashing;
                int now = Find.TickManager.TicksGame;
                Find.TickManager.DebugSetTicksGame(now + 3 * MindExpansionRules.TicksPerDay);
                ca.CompTickInterval(3 * MindExpansionRules.TicksPerDay);
                cb.CompTickInterval(3 * MindExpansionRules.TicksPerDay);
                cc.CompTickInterval(3 * MindExpansionRules.TicksPerDay);
                CheckNear(ca.Shame, aS, "A shame stays stable for 3 extra days after cold reload");
                CheckNear(ca.Corruption, aC, "A corruption stays stable for 3 extra days after cold reload");
                CheckNear(ca.Brainwashing, aB, "A brainwashing stays stable for 3 extra days after cold reload");
                CheckNear(cb.Shame, bS, "B shame stays stable for 3 extra days after cold reload");
                CheckNear(cb.Corruption, bC, "B corruption stays stable for 3 extra days after cold reload");
                CheckNear(cb.Brainwashing, bB, "B brainwashing stays stable for 3 extra days after cold reload");
                CheckNear(cc.Shame, cS, "C shame stays stable for 3 extra days after cold reload");
                CheckNear(cc.Corruption, cC, "C corruption stays stable for 3 extra days after cold reload");
                CheckNear(cc.Brainwashing, cB, "C brainwashing stays stable for 3 extra days after cold reload");
                Info("M3 RELOAD axes A=" + M3AxesText(ca) + " B=" + M3AxesText(cb) + " C=" + M3AxesText(cc));

                component.M3PreparedForReload = false;
                Pass("RESULT=PASS M3-PHASE2");
                RequestQuitIfNeeded();
            }
            catch (Exception ex)
            {
                Fail("RESULT=FAIL M3 PHASE2 " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
                RequestQuitIfNeeded();
            }
        }

        private static int CountLiveExperiences(
            IReadOnlyList<MindExpansionExperienceRecord> records,
            int now)
        {
            if (records == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < records.Count; i++)
            {
                MindExpansionExperienceRecord record = records[i];
                if (record != null
                    && (long)now - record.Tick <= MindExpansionExperienceRules.RecentHistoryTtlTicks)
                {
                    count++;
                }
            }

            return count;
        }

        private static void RefreshM3ReloadExpectations(QaGameComponent component)
        {
            Pawn b = FindPawnByThingId(component.M3GroupBId);
            Pawn c = FindPawnByThingId(component.M3GroupCId);
            Pawn guide = FindPawnByThingId(component.M3GuideId);
            Check(b != null && c != null && guide != null, "M3 reload expectation pawns still exist");
            int now = Find.TickManager.TicksGame;
            component.M3SavedBExperienceCount = CountLiveExperiences(
                MindExpansionApi.GetRecentExperiences(b),
                now);
            component.M3SavedCExperienceCount = CountLiveExperiences(
                MindExpansionApi.GetRecentExperiences(c),
                now);
            Comp_MindExpansion cc = c.GetComp<Comp_MindExpansion>();
            component.M3SavedCGuideActive = cc != null
                && cc.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide);
            Thought memB = FindMoodThought(b, component.M3SavedBThought);
            Thought memC = FindMoodThought(c, component.M3SavedCThought);
            Check(memB != null && memC != null, "M3 reload expectation memory thoughts are still active before save");
            Info("M3 RELOAD_EXPECT bCount=" + component.M3SavedBExperienceCount
                + " cCount=" + component.M3SavedCExperienceCount
                + " guideActive=" + component.M3SavedCGuideActive);
        }
        private static void CheckNear(float actual, float expected, string label)
        {
            Check(
                Mathf.Abs(actual - expected) <= 0.01f,
                label + " actual=" + actual.ToString("0.###", CultureInfo.InvariantCulture)
                    + " expected=" + expected.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static void EnsureNotAsfrLoaded()
        {
            try
            {
                List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
                bool asfr = false;
                for (int i = 0; i < mods.Count; i++)
                {
                    ModContentPack mod = mods[i];
                    if (mod == null)
                    {
                        continue;
                    }

                    string packageId = mod.PackageId ?? string.Empty;
                    string name = mod.Name ?? string.Empty;
                    if (packageId.IndexOf("asfr", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("ASFR", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        asfr = true;
                    }
                }

                Check(!asfr, "M3 QA runs with ASFR disabled");
            }
            catch (Exception ex)
            {
                Info("M3 ASFR active mod check unavailable: " + ex.Message);
            }
        }

        private static string ActiveModListText()
        {
            try
            {
                List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
                string[] ids = new string[mods.Count];
                for (int i = 0; i < mods.Count; i++)
                {
                    ids[i] = mods[i] != null ? mods[i].PackageId : "null";
                }

                return string.Join(",", ids);
            }
            catch
            {
                return "unavailable";
            }
        }

        private static void CheckM3SettingsAndMigration()
        {
            MindExpansionSettings fresh = new MindExpansionSettings();
            Check(fresh.ShameDecayPerHour == 0f, "new settings default ShameDecayPerHour to 0");
            Check(fresh.CorruptionDecayPerDay == 0f, "new settings default CorruptionDecayPerDay to 0");
            Check(fresh.BrainwashingDecayPerDay == 0f, "new settings default BrainwashingDecayPerDay to 0");
            Check(fresh.EnableRjwBridge, "new settings keep the RJW bridge enabled by default");
            Check(MindExpansionSettings.CurrentDecaySettingsVersion == 2,
                "decay settings version is 2");
            Check(fresh.DecaySettingsVersion == 2, "new settings expose the current decay version");

            MindExpansionSettings live = MindExpansionMod.Settings;
            Check(live != null, "live settings are available");
            Check(live.ShameDecayPerHour == 0f
                && live.CorruptionDecayPerDay == 0f
                && live.BrainwashingDecayPerDay == 0f,
                "live sandbox settings use zero natural decay");
            Info("M3 SETTINGS liveDecay="
                + live.ShameDecayPerHour.ToString("0.##", CultureInfo.InvariantCulture) + "/"
                + live.CorruptionDecayPerDay.ToString("0.##", CultureInfo.InvariantCulture) + "/"
                + live.BrainwashingDecayPerDay.ToString("0.##", CultureInfo.InvariantCulture)
                + " version=" + live.DecaySettingsVersion);

            float s;
            float c;
            float b;
            int v;
            MindExpansionSettings.ResolveDecayMigration(0, 2f, 1.5f, 2f, out s, out c, out b, out v);
            Check(s == 0f && c == 0f && b == 0f && v == 2,
                "legacy config without version and with old defaults migrates to 0");

            MindExpansionSettings.ResolveDecayMigration(0, 1.25f, 0.75f, 1.1f, out s, out c, out b, out v);
            Check(s == 1.25f && c == 0.75f && b == 1.1f && v == 2,
                "legacy custom slow values are preserved completely");

            MindExpansionSettings.ResolveDecayMigration(0, 0f, 0f, 0f, out s, out c, out b, out v);
            Check(s == 0f && c == 0f && b == 0f && v == 2,
                "legacy explicit zeros are preserved and not mistaken for missing config");

            MindExpansionSettings.ResolveDecayMigration(0, float.NaN, float.NaN, float.NaN, out s, out c, out b, out v);
            Check(s == 0f && c == 0f && b == 0f && v == 2,
                "missing legacy keys resolve to the new zero default");

            MindExpansionSettings.ResolveDecayMigration(0, 2f, float.NaN, float.NaN, out s, out c, out b, out v);
            Check(s == 2f && c == 0f && b == 0f && v == 2,
                "partial legacy config keeps the present value and defaults missing keys to 0");

            MindExpansionSettings.ResolveDecayMigration(2, 2f, 1.5f, 2f, out s, out c, out b, out v);
            Check(s == 2f && c == 1.5f && b == 2f && v == 2,
                "versioned config values are never overwritten even if they equal old defaults");

            MindExpansionSettings.ResolveDecayMigration(1, 0.5f, 0.25f, 0.3f, out s, out c, out b, out v);
            Check(s == 0.5f && c == 0.25f && b == 0.3f && v == 2,
                "versioned custom slow values are preserved");

            // Real XML Scribe round-trip check: forceSave guarantees explicit 0 and
            // intentional return to legacy numbers (2 / 1.5 / 2) survive save/load intact.
            string tmpPath = Path.Combine(GenFilePaths.SaveDataFolderPath, "ME_M3_SettingsRoundTrip.xml");
            try
            {
                MindExpansionSettings intentionalLegacy = new MindExpansionSettings
                {
                    ShameDecayPerHour = 2f,
                    CorruptionDecayPerDay = 1.5f,
                    BrainwashingDecayPerDay = 2f,
                    EnableRjwBridge = true,
                    DecaySettingsVersion = MindExpansionSettings.CurrentDecaySettingsVersion
                };
                Scribe.saver.InitSaving(tmpPath, "Settings");
                intentionalLegacy.ExposeData();
                Scribe.saver.FinalizeSaving();
                string legacyXml = File.ReadAllText(tmpPath);
                Check(legacyXml.Contains("ME_DecaySettingsVersion"),
                    "saved settings XML persists ME_DecaySettingsVersion via forceSave");

                MindExpansionSettings reloadedLegacy = new MindExpansionSettings();
                Scribe.loader.InitLoading(tmpPath);
                reloadedLegacy.ExposeData();
                Scribe.loader.FinalizeLoading();
                Check(Mathf.Abs(reloadedLegacy.ShameDecayPerHour - 2f) < 0.001f
                    && Mathf.Abs(reloadedLegacy.CorruptionDecayPerDay - 1.5f) < 0.001f
                    && Mathf.Abs(reloadedLegacy.BrainwashingDecayPerDay - 2f) < 0.001f,
                    "versioned XML round-trip preserves intentional 2/1.5/2 without wiping back to 0");

                MindExpansionSettings explicitZero = new MindExpansionSettings
                {
                    ShameDecayPerHour = 0f,
                    CorruptionDecayPerDay = 0f,
                    BrainwashingDecayPerDay = 0f,
                    EnableRjwBridge = false,
                    DecaySettingsVersion = MindExpansionSettings.CurrentDecaySettingsVersion
                };
                Scribe.saver.InitSaving(tmpPath, "Settings");
                explicitZero.ExposeData();
                Scribe.saver.FinalizeSaving();
                string zeroXml = File.ReadAllText(tmpPath);
                Check(zeroXml.Contains("ME_ShameDecayPerHour") && zeroXml.Contains("ME_DecaySettingsVersion"),
                    "saved explicit zero settings XML persists explicit 0 keys");

                MindExpansionSettings reloadedZero = new MindExpansionSettings();
                Scribe.loader.InitLoading(tmpPath);
                reloadedZero.ExposeData();
                Scribe.loader.FinalizeLoading();
                Check(reloadedZero.ShameDecayPerHour == 0f
                    && reloadedZero.CorruptionDecayPerDay == 0f
                    && reloadedZero.BrainwashingDecayPerDay == 0f
                    && !reloadedZero.EnableRjwBridge,
                    "versioned XML round-trip preserves explicit zeros and disabled RJW bridge flag");
            }
            finally
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }

            Pass("M3 settings migration matrix and real XML Scribe round-trip");
        }

        private static void CheckM3DefsAndLegacyMood(Pawn anchor)
        {
            CheckDefLocalization();
            Check(DefDatabase<ThoughtDef>.GetNamedSilentFail("ME_ShameMood") != null,
                "legacy ME_ShameMood def still resolves");
            Check(DefDatabase<ThoughtDef>.GetNamedSilentFail(MindExpansionDefNames.MemExposedAftermath) != null
                && DefDatabase<ThoughtDef>.GetNamedSilentFail(MindExpansionDefNames.MemExposedAftermath).stages.Count == 3,
                "ME_Mem_ExposedAftermath differentiates three stages");

            Comp_MindExpansion comp = anchor.GetComp<Comp_MindExpansion>();
            Check(comp != null, "M3 anchor has Comp_MindExpansion");
            float oldShame = comp.Shame;
            float oldCorruption = comp.Corruption;
            float oldBrainwashing = comp.Brainwashing;
            try
            {
                comp.SetShame(100f);
                comp.SetCorruption(0f);
                CheckNoMoodThought(anchor, "ME_ShameMood", "high shame alone no longer applies a permanent mood penalty");
                comp.SetShame(75f);
                comp.SetCorruption(54f);
                CheckNoMoodThought(anchor, "ME_ShameMood", "high shame at corruption 54 stays without a permanent mood thought");
                comp.SetCorruption(55f);
                CheckNoMoodThought(anchor, "ME_ShameMood", "high shame at corruption 55 no longer flips to a permanent positive mood");
                comp.SetShame(100f);
                comp.SetCorruption(100f);
                CheckNoMoodThought(anchor, "ME_ShameMood", "both axes at 100 still grant no permanent mood lock");
            }
            finally
            {
                comp.ResetAxes();
                comp.SetShame(oldShame);
                comp.SetCorruption(oldCorruption);
                comp.SetBrainwashing(oldBrainwashing);
            }

            Check(EnsureMindTabOpen(anchor), "M3 extended mind tab opens without throwing");
        }

        private static void CheckM3HarmonyPatchesInstalled()
        {
            const string owner = "xp.mindexpansion.core";

            MethodInfo joyChance = typeof(JoyGiver).GetMethod("GetChance", BindingFlags.Public | BindingFlags.Instance);
            HarmonyLib.Patches joyPatches = Harmony.GetPatchInfo(joyChance);
            Check(joyPatches != null && joyPatches.Postfixes.Any(p => p.owner == owner),
                "JoyGiver.GetChance carries the Core postfix");

            MethodInfo chitchat = typeof(InteractionWorker_Chitchat).GetMethod(
                "RandomSelectionWeight",
                BindingFlags.Public | BindingFlags.Instance);
            HarmonyLib.Patches chitchatPatches = Harmony.GetPatchInfo(chitchat);
            Check(chitchatPatches != null && chitchatPatches.Postfixes.Any(p => p.owner == owner),
                "InteractionWorker_Chitchat.RandomSelectionWeight carries the Core postfix");

#if HAS_RJW
            if (RjwBridge.IsAvailable)
            {
                CheckM3RjwHarmonyPatches(owner);
            }
            else
            {
                Info("RJW not active at runtime; RJW Harmony hook assertions skipped cleanly");
            }
#else
            Info("MindExpansion.QA built without RJW; RJW Harmony hook assertions skipped cleanly");
#endif
            Pass("M3 Harmony hooks installed via runtime reflection");
        }

#if HAS_RJW
        private static void CheckM3RjwHarmonyPatches(string owner)
        {
            MethodInfo updateRecords = typeof(rjw.AfterSexUtility).GetMethod(
                "UpdateRecords",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(rjw.SexProps) },
                null);
            Check(updateRecords != null, "RJW AfterSexUtility.UpdateRecords(SexProps) resolves");
            HarmonyLib.Patches updatePatches = Harmony.GetPatchInfo(updateRecords);
            Check(updatePatches != null
                && updatePatches.Prefixes.Any(p => p.owner == owner)
                && updatePatches.Postfixes.Any(p => p.owner == owner),
                "UpdateRecords carries both the Core prefix and postfix");

            MethodInfo mtb = typeof(rjw.ThinkNode_ChancePerHour_Fappin).GetMethod(
                "MtbHours",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(mtb != null, "RJW ThinkNode_ChancePerHour_Fappin.MtbHours resolves");
            HarmonyLib.Patches mtbPatches = Harmony.GetPatchInfo(mtb);
            Check(mtbPatches != null && mtbPatches.Postfixes.Any(p => p.owner == owner),
                "Fappin.MtbHours carries the Core postfix");

            MethodInfo score = typeof(rjw.CasualSex_Helper).GetMethod(
                "ScoreSexSpot",
                BindingFlags.Public | BindingFlags.Static);
            Check(score != null, "RJW CasualSex_Helper.ScoreSexSpot resolves");
            HarmonyLib.Patches scorePatches = Harmony.GetPatchInfo(score);
            Check(scorePatches != null && scorePatches.Postfixes.Any(p => p.owner == owner),
                "ScoreSexSpot carries the Core postfix");

            MethodInfo masturbate = typeof(rjw.JobGiver_Masturbate).GetMethod(
                "TryGiveJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            HarmonyLib.Patches masturbatePatches = Harmony.GetPatchInfo(masturbate);
            bool ourMasturbatePatch = masturbatePatches != null
                && masturbatePatches.Prefixes.Concat(masturbatePatches.Postfixes)
                    .Concat(masturbatePatches.Transpilers).Any(p => p.owner == owner);
            Check(!ourMasturbatePatch,
                "Core never patches JobGiver_Masturbate.TryGiveJob (no job is discarded after a cooldown is spent)");
        }
#endif

        private static Pawn M3NewAdult(IntVec3 near, string tag)
        {
            Map map = M3Map();
            Check(map != null, "M3 map exists for " + tag);
            Pawn pawn;
            try
            {
                pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(
                    kind: PawnKindDefOf.Colonist,
                    faction: Faction.OfPlayer,
                    context: PawnGenerationContext.NonPlayer,
                    forceGenerateNewPawn: true,
                    allowDead: false,
                    allowDowned: false,
                    canGeneratePawnRelations: false,
                    fixedBiologicalAge: 30f,
                    fixedChronologicalAge: 30f,
                    allowAddictions: false,
                    forceNoGear: true));
            }
            catch (Exception ex)
            {
                throw new Exception("M3 failed to generate adult " + tag + ": " + ex.Message);
            }

            Check(pawn != null, "M3 generated adult pawn " + tag);
            if (pawn.health != null && pawn.health.hediffSet != null && pawn.health.hediffSet.hediffs != null)
            {
                // Clear random spawn injuries/illnesses that would put the test subject into
                // medical rest, while preserving RJW anatomy and non-bad hediffs.
                List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                for (int i = hediffs.Count - 1; i >= 0; i--)
                {
                    Hediff h = hediffs[i];
                    if (h != null && h.def != null && h.def.isBad)
                    {
                        pawn.health.RemoveHediff(h);
                    }
                }
            }
            IntVec3 cell;
            Check(TryFindM3FreeCell(map, near, 1, 14, out cell), "M3 found a free spawn cell for " + tag);
            GenSpawn.Spawn(pawn, cell, map);
            Check(pawn.Spawned, "M3 spawned adult pawn " + tag);
            if (pawn.Faction != Faction.OfPlayer)
            {
                pawn.SetFaction(Faction.OfPlayer);
            }

            if (pawn.workSettings != null)
            {
                try
                {
                    if (!pawn.workSettings.EverWork)
                    {
                        pawn.workSettings.EnableAndInitialize();
                    }
                }
                catch
                {
                }
            }

            FillFoodAndRest(pawn);
            if (pawn.needs != null && pawn.needs.joy != null)
            {
                pawn.needs.joy.CurLevel = 0.25f;
            }

            m3Pawns.Add(pawn);
            Check(MindExpansionEligibility.IsEligibleAdult(pawn), "M3 pawn " + tag + " is an eligible adult");
            Check(pawn.GetComp<Comp_MindExpansion>() != null, "M3 pawn " + tag + " has Comp_MindExpansion");
            return pawn;
        }

        private static Map M3Map()
        {
            if (Find.CurrentMap != null)
            {
                return Find.CurrentMap;
            }

            return Find.Maps.Count > 0 ? Find.Maps[0] : null;
        }

        private static bool TryFindM3FreeCell(Map map, IntVec3 near, int minRadius, int maxRadius, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            for (int radius = minRadius; radius <= maxRadius; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                        {
                            continue;
                        }

                        IntVec3 candidate = new IntVec3(near.x + dx, near.y, near.z + dz);
                        if (!candidate.InBounds(map) || !candidate.Standable(map) || candidate.Fogged(map))
                        {
                            continue;
                        }

                        bool occupied = false;
                        List<Thing> things = candidate.GetThingList(map);
                        for (int i = 0; i < things.Count; i++)
                        {
                            if (things[i] is Pawn || things[i] is Building)
                            {
                                occupied = true;
                                break;
                            }
                        }

                        if (!occupied)
                        {
                            cell = candidate;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static Comp_MindExpansion M3ResetPawn(Pawn pawn, float shame, float corruption, float brainwashing)
        {
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            Check(comp != null, "M3 reset target has Comp_MindExpansion");
            Check(comp.IsEligible, "M3 reset target is an eligible adult");
            comp.SetLucidObserver(false);
            comp.SetAbnormalActivity(false);
            comp.ResetAxes();
            comp.ResetExperienceHistory();
            RemoveM3Memories(pawn);
            if (shame > 0f)
            {
                comp.SetShame(shame);
            }

            if (corruption > 0f)
            {
                comp.SetCorruption(corruption);
            }

            if (brainwashing > 0f)
            {
                comp.SetBrainwashing(brainwashing);
            }

            return comp;
        }

        private static void RemoveM3Memories(Pawn pawn)
        {
            if (pawn == null
                || pawn.needs == null
                || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null
                || pawn.needs.mood.thoughts.memories == null)
            {
                return;
            }

            MemoryThoughtHandler handler = pawn.needs.mood.thoughts.memories;
            List<Thought_Memory> memories = handler.Memories;
            for (int i = memories.Count - 1; i >= 0; i--)
            {
                Thought_Memory memory = memories[i];
                if (memory != null
                    && memory.def != null
                    && MindExpansionDefNames.IsExperienceMemory(memory.def.defName))
                {
                    handler.RemoveMemory(memory);
                }
            }
        }

        private static int CountM3Memories(Pawn pawn)
        {
            if (pawn == null
                || pawn.needs == null
                || pawn.needs.mood == null
                || pawn.needs.mood.thoughts == null
                || pawn.needs.mood.thoughts.memories == null)
            {
                return 0;
            }

            int count = 0;
            List<Thought_Memory> memories = pawn.needs.mood.thoughts.memories.Memories;
            for (int i = 0; i < memories.Count; i++)
            {
                Thought_Memory memory = memories[i];
                if (memory != null && memory.def != null && MindExpansionDefNames.IsExperienceMemory(memory.def.defName))
                {
                    count++;
                }
            }

            return count;
        }

        private static string M3AxesText(Comp_MindExpansion comp)
        {
            return comp.Shame.ToString("0.0", CultureInfo.InvariantCulture) + "/"
                + comp.Corruption.ToString("0.0", CultureInfo.InvariantCulture) + "/"
                + comp.Brainwashing.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static MindExpansionExperienceRequest M3Request(
            string sourceId,
            MindExpansionExperienceKind kind,
            string dedupeKey)
        {
            return new MindExpansionExperienceRequest
            {
                SourceId = sourceId,
                ExperienceKind = kind,
                Intensity = 1f,
                DedupeKey = dedupeKey,
                ReasonKey = "ME_Reason_RjwSolo"
            };
        }

        private static void CheckM3ExperienceOutcomes(Pawn anchor)
        {
            IntVec3 near = anchor.Position;
            Pawn pawn = M3NewAdult(near, "outcome-base");
            Comp_MindExpansion comp = M3ResetPawn(pawn, 0f, 0f, 0f);
            int tick = Find.TickManager.TicksGame;

            string logBefore = comp.RecentLogs.Count > 0 ? comp.RecentLogs[comp.RecentLogs.Count - 1] : null;
            float logCountBefore = comp.RecentLogs.Count;
            MindExpansionExperienceResult solo = MindExpansionApi.RecordExperience(
                pawn,
                M3Request("qa.solo.low", MindExpansionExperienceKind.SoloIntimate, "qa-solo-1"));
            Check(solo.Applied, "M3 low-start solo experience is applied");
            Check(!solo.Rejected && !solo.DuplicateSkipped && !solo.DailyCapReached,
                "M3 low-start solo experience is neither rejected, duplicated nor capped");
            Check(solo.ShameDelta > 0.5f && solo.CorruptionDelta > 0.5f,
                "M3 low-start solo experience accumulates shame and corruption");
            Check(solo.BrainwashingDelta == 0f && !solo.GuidanceEstablished,
                "M3 unguided solo experience does not advance brainwashing");
            Check(solo.PriorSameSourceCount == 0, "M3 first experience has prior same-source count 0");
            Check(solo.ThoughtDefName == MindExpansionDefNames.MemFlustered,
                "M3 low-acceptance solo experience grants ME_Mem_Flustered");
            Check(comp.Shame == solo.ShameAfter
                && comp.Corruption == solo.CorruptionAfter
                && comp.Brainwashing == solo.BrainwashingAfter,
                "M3 result after-values match the committed axes");
            Thought memory = FindMoodThought(pawn, solo.ThoughtDefName);
            Check(memory is Thought_Memory, "M3 granted thought is a Thought_Memory");
            Thought_Memory memoryInstance = (Thought_Memory)memory;
            Check(
                memoryInstance.DurationTicks >= (int)(0.5f * MindExpansionRules.TicksPerDay)
                    && memoryInstance.DurationTicks <= 2 * MindExpansionRules.TicksPerDay,
                "M3 granted memory duration is within 0.5..2 days");
            Check(memoryInstance.MoodOffset() < 0f, "M3 ME_Mem_Flustered is a light negative mood");
            Check(comp.RecentLogs.Count > 0
                && comp.RecentLogs[comp.RecentLogs.Count - 1].StartsWith("ME_Log_Experience|"),
                "M3 settlement writes the single combined experience log entry");
            string logAfterSolo = comp.RecentLogs[comp.RecentLogs.Count - 1];
            Check(logAfterSolo != logBefore, "M3 experience log is a new entry");
            string formattedLog = Comp_MindExpansion.FormatLogEntry(logAfterSolo);
            Check(formattedLog.IndexOf(pawn.LabelShort, StringComparison.Ordinal) < 0
                && formattedLog.IndexOf(pawn.ThingID, StringComparison.Ordinal) < 0,
                "M3 combined experience log contains no sensitive identity details");
            Check(MindExpansionApi.GetRecentExperiences(pawn).Count == 1,
                "M3 one experience digest is recorded");

            float shameBeforeDup = comp.Shame;
            float corruptionBeforeDup = comp.Corruption;
            float brainwashingBeforeDup = comp.Brainwashing;
            int memoryCountBeforeDup = CountM3Memories(pawn);
            int historyBeforeDup = MindExpansionApi.GetRecentExperiences(pawn).Count;
            int logCountBeforeDup = comp.RecentLogs.Count;
            string lastLogBeforeDup = comp.RecentLogs[comp.RecentLogs.Count - 1];
            MindExpansionExperienceResult duplicate = MindExpansionApi.RecordExperience(
                pawn,
                M3Request("qa.solo.low", MindExpansionExperienceKind.SoloIntimate, "qa-solo-1"));
            Check(duplicate.DuplicateSkipped && !duplicate.Applied, "M3 duplicate DedupeKey is skipped");
            Check(comp.Shame == shameBeforeDup
                && comp.Corruption == corruptionBeforeDup
                && comp.Brainwashing == brainwashingBeforeDup,
                "M3 duplicate skip leaves every axis untouched");
            Check(MindExpansionApi.GetRecentExperiences(pawn).Count == historyBeforeDup
                && CountM3Memories(pawn) == memoryCountBeforeDup
                && comp.RecentLogs.Count == logCountBeforeDup
                && comp.RecentLogs[comp.RecentLogs.Count - 1] == lastLogBeforeDup,
                "M3 duplicate skip adds no history, memory or log");

            Find.TickManager.DebugSetTicksGame(tick + 120);
            MindExpansionExperienceResult repeat = MindExpansionApi.RecordExperience(
                pawn,
                M3Request("qa.solo.low", MindExpansionExperienceKind.SoloIntimate, null));
            Check(repeat.Applied && repeat.PriorSameSourceCount == 1,
                "M3 second same-source experience sees the recent history count 1");
            Check(repeat.ShameDelta < solo.ShameDelta && repeat.CorruptionDelta < solo.CorruptionDelta,
                "M3 same-source recent history diminishes shame and corruption deltas");
            Check(repeat.ShameDelta > 0f && repeat.CorruptionDelta > 0f,
                "M3 same-source diminishing never zeroes positive low-start growth");

            // Guidance vs pure repetition on an isolated pawn.
            Pawn guidedPawn = M3NewAdult(near, "outcome-guided");
            Pawn guide = M3NewAdult(near, "outcome-guide");
            Comp_MindExpansion guidedComp = M3ResetPawn(guidedPawn, 0f, 0f, 0f);
            MindExpansionExperienceRequest repeatRequest = M3Request(
                "qa.repeat",
                MindExpansionExperienceKind.ConsensualPartner,
                "qa-repeat-1");
            repeatRequest.PartnerOrGuidePawn = guide;
            MindExpansionExperienceResult unguided = MindExpansionApi.RecordExperience(guidedPawn, repeatRequest);
            Check(unguided.Applied, "M3 unguided repeated experience is applied");
            Check(unguided.BrainwashingDelta == 0f && !unguided.GuidanceEstablished && !unguided.GuideRelationUsed,
                "M3 unguided repeated experience does not advance brainwashing");
            Check(guidedComp.Brainwashing == 0f, "M3 unguided pawn keeps brainwashing at 0");

            MindExpansionExperienceRequest guidedRequest = M3Request(
                "qa.guided",
                MindExpansionExperienceKind.GuidedCognitive,
                "qa-guided-1");
            guidedRequest.PartnerOrGuidePawn = guide;
            guidedRequest.HasCognitiveGuidanceEvidence = true;
            float brainwashingBeforeGuided = guidedComp.Brainwashing;
            MindExpansionExperienceResult guided = MindExpansionApi.RecordExperience(guidedPawn, guidedRequest);
            Check(guided.Applied && guided.GuidanceEstablished && !guided.GuideRelationUsed,
                "M3 explicit cognitive guidance establishes guidance on the same pawn");
            Check(guided.BrainwashingDelta > 1f, "M3 explicit cognitive guidance significantly advances brainwashing");
            Check(guided.ThoughtDefName == MindExpansionDefNames.MemGuidedCalm,
                "M3 explicit cognitive guidance grants ME_Mem_GuidedCalm");
            Check(guidedComp.Brainwashing > brainwashingBeforeGuided, "M3 guided brainwashing value advanced");
            Check(guidedComp.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide),
                "M3 explicit guidance records a short lived Guide impression by ThingID");

            MindExpansionExperienceRequest relationRequest = M3Request(
                "qa.guide.relation",
                MindExpansionExperienceKind.ConsensualPartner,
                "qa-guide-relation-1");
            relationRequest.PartnerOrGuidePawn = guide;
            relationRequest.HasCognitiveGuidanceEvidence = false;
            float beforeRelation = guidedComp.Brainwashing;
            MindExpansionExperienceResult relation = MindExpansionApi.RecordExperience(guidedPawn, relationRequest);
            Check(relation.Applied && relation.GuidanceEstablished && relation.GuideRelationUsed,
                "M3 an established guide relation is detectable without a new evidence flag");
            Check(relation.BrainwashingDelta > 0f && relation.BrainwashingDelta < guided.BrainwashingDelta,
                "M3 guide relation advances brainwashing less than fresh explicit evidence");

            Pawn strangerPawn = M3NewAdult(near, "outcome-stranger");
            M3ResetPawn(strangerPawn, 0f, 0f, 0f);
            MindExpansionExperienceRequest strangerRequest = M3Request(
                "qa.stranger",
                MindExpansionExperienceKind.ConsensualPartner,
                "qa-stranger-1");
            strangerRequest.PartnerOrGuidePawn = guide;
            MindExpansionExperienceResult stranger = MindExpansionApi.RecordExperience(strangerPawn, strangerRequest);
            Check(stranger.Applied && stranger.BrainwashingDelta == 0f && !stranger.GuidanceEstablished,
                "M3 an unrelated partner without guidance evidence does not become a guide");

            // Public / witness aftermath and TTL impression.
            Pawn publicPawn = M3NewAdult(near, "outcome-public");
            Pawn witness = M3NewAdult(near, "outcome-witness");
            Comp_MindExpansion publicComp = M3ResetPawn(publicPawn, 0f, 0f, 0f);
            MindExpansionExperienceRequest publicRequest = M3Request(
                "qa.public",
                MindExpansionExperienceKind.PublicExposure,
                "qa-public-1");
            publicRequest.IsPublicOrWitnessed = true;
            publicRequest.WitnessPawn = witness;
            int publicTick = Find.TickManager.TicksGame;
            MindExpansionExperienceResult publicResult = MindExpansionApi.RecordExperience(publicPawn, publicRequest);
            Check(publicResult.Applied && publicResult.ThoughtDefName == MindExpansionDefNames.MemExposedAftermath,
                "M3 public witnessed experience grants ME_Mem_ExposedAftermath");
            Check(publicComp.HasActiveSocialImpression(witness, MindExpansionSocialRole.Witness),
                "M3 public witnessed experience records a Witness impression by ThingID");
            Check(publicComp.ActiveWitnessImpressionCount >= 1, "M3 witness impression count is visible");
            Check(publicComp.HasActiveSocialImpression(witness, MindExpansionSocialRole.Witness, publicTick),
                "M3 witness impression is active at its creation tick");
            Check(!publicComp.HasActiveSocialImpression(
                    witness,
                    MindExpansionSocialRole.Witness,
                    publicTick + MindExpansionExperienceRules.WitnessImpressionTtlTicks + 1),
                "M3 witness impression expires after its TTL");
            Find.TickManager.DebugSetTicksGame(
                publicTick + MindExpansionExperienceRules.WitnessImpressionTtlTicks + 1);
            publicRequest.DedupeKey = "qa-public-ttl";
            publicRequest.WitnessPawn = null;
            publicRequest.IsPublicOrWitnessed = false;
            publicRequest.ExperienceKind = MindExpansionExperienceKind.SoloIntimate;
            MindExpansionExperienceResult afterTtl = MindExpansionApi.RecordExperience(publicPawn, publicRequest);
            Check(afterTtl.Applied, "M3 settlement after witness impression TTL is applied");
            Check(publicComp.ActiveWitnessImpressionCount == 0,
                "M3 expired witness impression is pruned on the next settlement");

            // Per-event and daily caps on a fresh isolated pawn.
            Pawn cappedPawn = M3NewAdult(near, "outcome-caps");
            Comp_MindExpansion cappedComp = M3ResetPawn(cappedPawn, 0f, 0f, 0f);
            int dayBase = ((Find.TickManager.TicksGame / MindExpansionRules.TicksPerDay) + 1)
                * MindExpansionRules.TicksPerDay;
            Find.TickManager.DebugSetTicksGame(dayBase);
            float totalShame = 0f;
            float totalCorruption = 0f;
            float maxSingleShame = 0f;
            float maxSingleCorruption = 0f;
            bool anyCapped = false;
            for (int i = 0; i < 30; i++)
            {
                MindExpansionExperienceResult capped = MindExpansionApi.RecordExperience(
                    cappedPawn,
                    new MindExpansionExperienceRequest
                    {
                        SourceId = "qa.cap.source." + i,
                        ExperienceKind = MindExpansionExperienceKind.ConsensualPartner,
                        Intensity = 3f,
                        DedupeKey = "qa-cap-" + i,
                        ReasonKey = "ME_Reason_RjwPartner"
                    });
                Check(capped.Applied, "M3 cap round " + i + " applied");
                Check(capped.BrainwashingDelta == 0f, "M3 unguided cap round never advances brainwashing");
                Check(capped.ShameDelta <= MindExpansionExperienceRules.EventCapShame + 0.001f
                    && capped.CorruptionDelta <= MindExpansionExperienceRules.EventCapCorruption + 0.001f,
                    "M3 per-event caps bound each settle");
                maxSingleShame = Mathf.Max(maxSingleShame, capped.ShameDelta);
                maxSingleCorruption = Mathf.Max(maxSingleCorruption, capped.CorruptionDelta);
                totalShame += capped.ShameDelta;
                totalCorruption += capped.CorruptionDelta;
                anyCapped |= capped.DailyCapReached;
            }

            Check(anyCapped, "M3 repeated same-day submissions hit the daily cap");
            Check(totalShame <= MindExpansionExperienceRules.DailyCapShame + 0.01f
                && totalCorruption <= MindExpansionExperienceRules.DailyCapCorruption + 0.01f,
                "M3 daily caps bound total shame and corruption growth");
            Check(maxSingleShame > 0f && maxSingleCorruption > 0f, "M3 capped growth was still positive before reaching the cap");

            float brainBeforeGuidedCaps = cappedComp.Brainwashing;
            float totalBrain = 0f;
            float maxSingleBrain = 0f;
            for (int i = 0; i < 20; i++)
            {
                MindExpansionExperienceRequest guidedCap = new MindExpansionExperienceRequest
                {
                    SourceId = "qa.cap.guided." + i,
                    ExperienceKind = MindExpansionExperienceKind.GuidedCognitive,
                    Intensity = 3f,
                    HasCognitiveGuidanceEvidence = true,
                    DedupeKey = "qa-cap-guided-" + i,
                    ReasonKey = "ME_Experience_Kind_GuidedCognitive"
                };
                MindExpansionExperienceResult capped = MindExpansionApi.RecordExperience(cappedPawn, guidedCap);
                Check(capped.Applied, "M3 guided cap round " + i + " applied");
                maxSingleBrain = Mathf.Max(maxSingleBrain, capped.BrainwashingDelta);
                totalBrain += capped.BrainwashingDelta;
            }

            Check(maxSingleBrain <= MindExpansionExperienceRules.EventCapBrainwashing + 0.001f,
                "M3 per-event cap bounds brainwashing");
            Check(totalBrain <= MindExpansionExperienceRules.DailyCapBrainwashing + 0.01f,
                "M3 daily cap bounds brainwashing growth");
            Check(totalBrain > 0f && cappedComp.Brainwashing > brainBeforeGuidedCaps,
                "M3 guided cap rounds still advanced brainwashing before the cap");
            Info("M3 CAPS shameTotal=" + totalShame.ToString("0.00", CultureInfo.InvariantCulture)
                + " corruptionTotal=" + totalCorruption.ToString("0.00", CultureInfo.InvariantCulture)
                + " brainwashingTotal=" + totalBrain.ToString("0.00", CultureInfo.InvariantCulture)
                + " maxSingle shame=" + maxSingleShame.ToString("0.00", CultureInfo.InvariantCulture)
                + " corruption=" + maxSingleCorruption.ToString("0.00", CultureInfo.InvariantCulture)
                + " brainwashing=" + maxSingleBrain.ToString("0.00", CultureInfo.InvariantCulture));

            Find.TickManager.DebugSetTicksGame(dayBase + MindExpansionRules.TicksPerDay);
            MindExpansionExperienceResult nextDay = MindExpansionApi.RecordExperience(
                cappedPawn,
                new MindExpansionExperienceRequest
                {
                    SourceId = "qa.cap.nextday",
                    ExperienceKind = MindExpansionExperienceKind.GuidedCognitive,
                    Intensity = 1f,
                    HasCognitiveGuidanceEvidence = true,
                    DedupeKey = "qa-cap-nextday",
                    ReasonKey = "ME_Experience_Kind_GuidedCognitive"
                });
            Check(nextDay.Applied && nextDay.BrainwashingDelta > 0f,
                "M3 daily cap resets on the next game day");

            // Invalid requests and ineligible pawns are rejected without side effects.
            MindExpansionExperienceResult nullRequest = MindExpansionApi.RecordExperience(pawn, null);
            Check(nullRequest.Rejected && !nullRequest.Applied, "M3 null request is rejected");
            MindExpansionExperienceResult nanRequest = MindExpansionApi.RecordExperience(
                pawn,
                new MindExpansionExperienceRequest
                {
                    SourceId = "qa.invalid.nan",
                    ExperienceKind = MindExpansionExperienceKind.SoloIntimate,
                    Intensity = float.NaN
                });
            Check(nanRequest.Rejected && !nanRequest.Applied, "M3 NaN intensity request is rejected");
            MindExpansionExperienceResult zeroRequest = MindExpansionApi.RecordExperience(
                pawn,
                new MindExpansionExperienceRequest
                {
                    SourceId = "qa.invalid.zero",
                    ExperienceKind = MindExpansionExperienceKind.SoloIntimate,
                    Intensity = 0f
                });
            Check(zeroRequest.Rejected && !zeroRequest.Applied, "M3 zero intensity request is rejected");
            MindExpansionExperienceResult nullPawn = MindExpansionApi.RecordExperience(
                null,
                M3Request("qa.invalid.null", MindExpansionExperienceKind.SoloIntimate, null));
            Check(nullPawn.Rejected && !nullPawn.Applied, "M3 null pawn is rejected");

            Pawn minor = M3NewAdult(near, "outcome-minor");
            long originalBiological = minor.ageTracker.AgeBiologicalTicks;
            long originalChronological = minor.ageTracker.AgeChronologicalTicks;
            float minorShame = minor.GetComp<Comp_MindExpansion>().Shame;
            try
            {
                minor.ageTracker.AgeBiologicalTicks = (long)(17.5 * 3600000.0);
                if (minor.ageTracker.AgeChronologicalTicks < minor.ageTracker.AgeBiologicalTicks)
                {
                    minor.ageTracker.AgeChronologicalTicks = minor.ageTracker.AgeBiologicalTicks;
                }

                Check(!MindExpansionEligibility.IsEligibleAdult(minor), "M3 underage pawn is not eligible");
                MindExpansionExperienceResult minorResult = MindExpansionApi.RecordExperience(
                    minor,
                    M3Request("qa.invalid.minor", MindExpansionExperienceKind.SoloIntimate, null));
                Check(minorResult.Rejected && !minorResult.Applied, "M3 underage experience is rejected");
                Check(minor.GetComp<Comp_MindExpansion>().Shame == 0f
                    && MindExpansionApi.GetRecentExperiences(minor).Count == 0,
                    "M3 underage rejection leaves no axis or history change");
            }
            finally
            {
                minor.ageTracker.AgeBiologicalTicks = originalBiological;
                minor.ageTracker.AgeChronologicalTicks = originalChronological;
                minor.GetComp<Comp_MindExpansion>().SetShame(minorShame);
            }

            Pass("M3 unified experience outcome, guidance, cap and impression checks");
        }

#if HAS_RJW
        private static void M3SetSexType(rjw.SexProps props, rjw.xxx.rjwSextype sexType)
        {
            FieldInfo field = typeof(rjw.SexProps).GetField(
                "_sexType",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(field != null, "rjw.SexProps._sexType field exists");
            field.SetValue(props, (rjw.xxx.rjwSextype?)sexType);
            Check(props.sexType == sexType, "rjw.SexProps sexType set to " + sexType);
        }

        private static void M3InvokeUpdateRecordPatch(string methodName, rjw.SexProps props)
        {
            Type patchType = typeof(MindExpansion.Bridge.RjwBridge).Assembly.GetType(
                "MindExpansion.Bridge.RjwBridgeUpdateRecordsPatch");
            Check(patchType != null, "RjwBridgeUpdateRecordsPatch type exists");
            MethodInfo method = patchType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            Check(method != null, "RjwBridgeUpdateRecordsPatch." + methodName + " exists");
            method.Invoke(null, new object[] { props });
        }

        private static void CheckM3RjwRealPath(Pawn anchor)
        {
            if (!RjwBridge.IsAvailable)
            {
                Info("RJW not active at runtime; CheckM3RjwRealPath skipped cleanly");
                return;
            }
            IntVec3 near = anchor.Position;

            Pawn solo = M3NewAdult(near, "rjw-solo");
            Comp_MindExpansion soloComp = M3ResetPawn(solo, 0f, 0f, 0f);
            int soloFappinBefore = solo.records.GetAsInt(rjw.xxx.CountOfFappin);
            rjw.SexProps soloProps = new rjw.SexProps(solo, null);
            M3SetSexType(soloProps, rjw.xxx.rjwSextype.Masturbation);
            rjw.AfterSexUtility.UpdateRecords(soloProps);
            Check(
                solo.records.GetAsInt(rjw.xxx.CountOfFappin) == soloFappinBefore + 1,
                "M3 real RJW UpdateRecords increments CountOfFappin");
            IReadOnlyList<MindExpansionExperienceRecord> soloHistory = MindExpansionApi.GetRecentExperiences(solo);
            Check(soloHistory.Count == 1
                && soloHistory[0].SourceId == "rjw.solo"
                && soloHistory[0].Kind == MindExpansionExperienceKind.SoloIntimate,
                "M3 real solo completion settles SoloIntimate exactly once");
            Check(soloComp.Shame > 0f && soloComp.Corruption > 0f && soloComp.Brainwashing == 0f,
                "M3 real solo path advances shame and corruption without brainwashing");
            Info("M3 RJW_SOLO axes=" + M3AxesText(soloComp)
                + " history=" + soloHistory.Count
                + " witnessed=" + (soloHistory[0].ShameDelta > 0f));

            // Same tick + same participant + same category must dedupe even though records grew again.
            rjw.SexProps soloAgain = new rjw.SexProps(solo, null);
            M3SetSexType(soloAgain, rjw.xxx.rjwSextype.Masturbation);
            int fappinBeforeAgain = solo.records.GetAsInt(rjw.xxx.CountOfFappin);
            rjw.AfterSexUtility.UpdateRecords(soloAgain);
            Check(solo.records.GetAsInt(rjw.xxx.CountOfFappin) == fappinBeforeAgain + 1,
                "M3 second real UpdateRecords at the same tick increments records again");
            Check(MindExpansionApi.GetRecentExperiences(solo).Count == 1,
                "M3 same tick + participant + category dedupe settles only once");

            int tickAfterSolo = Find.TickManager.TicksGame;
            Find.TickManager.DebugSetTicksGame(tickAfterSolo + 250);
            float shameBeforeNext = soloComp.Shame;
            float corruptionBeforeNext = soloComp.Corruption;
            rjw.SexProps soloLater = new rjw.SexProps(solo, null);
            M3SetSexType(soloLater, rjw.xxx.rjwSextype.Masturbation);
            rjw.AfterSexUtility.UpdateRecords(soloLater);
            Check(MindExpansionApi.GetRecentExperiences(solo).Count == 2,
                "M3 independent real solo completion at a later tick settles again");
            Check(soloComp.Shame > shameBeforeNext && soloComp.Corruption > corruptionBeforeNext,
                "M3 second independent solo completion accumulates axes");

            // Aborted / not-completed: Prefix + Postfix without any record increase must not settle.
            Pawn aborted = M3NewAdult(near, "rjw-aborted");
            Comp_MindExpansion abortedComp = M3ResetPawn(aborted, 0f, 0f, 0f);
            rjw.SexProps abortProps = new rjw.SexProps(aborted, null);
            M3SetSexType(abortProps, rjw.xxx.rjwSextype.Masturbation);
            int abortedFappinBefore = aborted.records.GetAsInt(rjw.xxx.CountOfFappin);
            M3InvokeUpdateRecordPatch("Prefix", abortProps);
            M3InvokeUpdateRecordPatch("Postfix", abortProps);
            Check(aborted.records.GetAsInt(rjw.xxx.CountOfFappin) == abortedFappinBefore,
                "M3 aborted probe did not increment CountOfFappin");
            Check(abortedComp.Shame == 0f && abortedComp.Corruption == 0f && abortedComp.Brainwashing == 0f
                && MindExpansionApi.GetRecentExperiences(aborted).Count == 0,
                "M3 prefix/postfix without a real record increase settles nothing");

            // Ineligible minor: real UpdateRecords increments the record, but the bridge must skip.
            Pawn minor = M3NewAdult(near, "rjw-minor");
            Comp_MindExpansion minorComp = M3ResetPawn(minor, 0f, 0f, 0f);
            long originalBiological = minor.ageTracker.AgeBiologicalTicks;
            long originalChronological = minor.ageTracker.AgeChronologicalTicks;
            try
            {
                minor.ageTracker.AgeBiologicalTicks = (long)(17.5 * 3600000.0);
                if (minor.ageTracker.AgeChronologicalTicks < minor.ageTracker.AgeBiologicalTicks)
                {
                    minor.ageTracker.AgeChronologicalTicks = minor.ageTracker.AgeBiologicalTicks;
                }

                int minorFappinBefore = minor.records.GetAsInt(rjw.xxx.CountOfFappin);
                rjw.SexProps minorProps = new rjw.SexProps(minor, null);
                M3SetSexType(minorProps, rjw.xxx.rjwSextype.Masturbation);
                rjw.AfterSexUtility.UpdateRecords(minorProps);
                Check(minor.records.GetAsInt(rjw.xxx.CountOfFappin) == minorFappinBefore + 1,
                    "M3 minor record still increments through the real path");
                Check(minorComp.Shame == 0f && minorComp.Corruption == 0f && minorComp.Brainwashing == 0f
                    && MindExpansionApi.GetRecentExperiences(minor).Count == 0,
                    "M3 underage real RJW activity is skipped by the bridge");
            }
            finally
            {
                minor.ageTracker.AgeBiologicalTicks = originalBiological;
                minor.ageTracker.AgeChronologicalTicks = originalChronological;
            }

            // Consensual adult pair: both records must increase, both perspectives settle once.
            Pawn first = M3NewAdult(near, "rjw-pair-first");
            Pawn second = M3NewAdult(near, "rjw-pair-second");
            Comp_MindExpansion firstComp = M3ResetPawn(first, 0f, 0f, 0f);
            Comp_MindExpansion secondComp = M3ResetPawn(second, 0f, 0f, 0f);
            int firstSexBefore = first.records.GetAsInt(rjw.xxx.CountOfSex);
            int secondSexBefore = second.records.GetAsInt(rjw.xxx.CountOfSex);
            int firstHumanBefore = first.records.GetAsInt(rjw.xxx.CountOfSexWithHumanlikes);
            int secondHumanBefore = second.records.GetAsInt(rjw.xxx.CountOfSexWithHumanlikes);
            rjw.SexProps pairProps = new rjw.SexProps(first, second);
            M3SetSexType(pairProps, rjw.xxx.rjwSextype.Vaginal);
            rjw.AfterSexUtility.UpdateRecords(pairProps);
            Check(first.records.GetAsInt(rjw.xxx.CountOfSex) == firstSexBefore + 1
                && second.records.GetAsInt(rjw.xxx.CountOfSex) == secondSexBefore + 1,
                "M3 real consensual pair increments CountOfSex for both participants");
            Check(first.records.GetAsInt(rjw.xxx.CountOfSexWithHumanlikes) == firstHumanBefore + 1
                && second.records.GetAsInt(rjw.xxx.CountOfSexWithHumanlikes) == secondHumanBefore + 1,
                "M3 real consensual pair increments CountOfSexWithHumanlikes for both participants");
            IReadOnlyList<MindExpansionExperienceRecord> firstHistory = MindExpansionApi.GetRecentExperiences(first);
            IReadOnlyList<MindExpansionExperienceRecord> secondHistory = MindExpansionApi.GetRecentExperiences(second);
            Check(firstHistory.Count == 1 && secondHistory.Count == 1,
                "M3 consensual pair settles exactly once for each perspective");
            Check(firstHistory[0].SourceId == "rjw.consensual_partner"
                && firstHistory[0].Kind == MindExpansionExperienceKind.ConsensualPartner,
                "M3 consensual pair history records the partner source");
            Check(firstComp.Shame > 0f && firstComp.Corruption > 0f && firstComp.Brainwashing == 0f
                && secondComp.Shame > 0f && secondComp.Corruption > 0f && secondComp.Brainwashing == 0f,
                "M3 real consensual pair advances shame and corruption for both without brainwashing");
            Info("M3 RJW_PAIR first=" + M3AxesText(firstComp) + " second=" + M3AxesText(secondComp));

            // Same tick pair replay dedupes while records still grow.
            rjw.SexProps pairPropsAgain = new rjw.SexProps(first, second);
            M3SetSexType(pairPropsAgain, rjw.xxx.rjwSextype.Vaginal);
            rjw.AfterSexUtility.UpdateRecords(pairPropsAgain);
            Check(first.records.GetAsInt(rjw.xxx.CountOfSex) == firstSexBefore + 2,
                "M3 pair replay increments records again");
            Check(MindExpansionApi.GetRecentExperiences(first).Count == 1
                && MindExpansionApi.GetRecentExperiences(second).Count == 1,
                "M3 pair replay at the same tick + sorted ThingIDs is deduped for both");

            // Forced / whoring / implant flags must skip the whole activity.
            Pawn flaggedFirst = M3NewAdult(near, "rjw-flagged-first");
            Pawn flaggedSecond = M3NewAdult(near, "rjw-flagged-second");
            Comp_MindExpansion flaggedFirstComp = M3ResetPawn(flaggedFirst, 0f, 0f, 0f);
            Comp_MindExpansion flaggedSecondComp = M3ResetPawn(flaggedSecond, 0f, 0f, 0f);
            rjw.SexProps rapeProps = new rjw.SexProps(flaggedFirst, flaggedSecond);
            M3SetSexType(rapeProps, rjw.xxx.rjwSextype.Vaginal);
            rapeProps.isRape = true;
            int forcedFirstSexBefore = flaggedFirst.records.GetAsInt(rjw.xxx.CountOfSex);
            rjw.AfterSexUtility.UpdateRecords(rapeProps);
            Check(flaggedFirst.records.GetAsInt(rjw.xxx.CountOfSex) == forcedFirstSexBefore + 1,
                "M3 forced-flag probe still ran through the real record path");
            Check(flaggedFirstComp.Shame == 0f && flaggedFirstComp.Corruption == 0f && flaggedFirstComp.Brainwashing == 0f
                && flaggedSecondComp.Shame == 0f && flaggedSecondComp.Corruption == 0f
                && flaggedSecondComp.Brainwashing == 0f
                && MindExpansionApi.GetRecentExperiences(flaggedFirst).Count == 0
                && MindExpansionApi.GetRecentExperiences(flaggedSecond).Count == 0,
                "M3 forced flag skips settlement for both participants");

            rjw.SexProps whoringProps = new rjw.SexProps(flaggedFirst, flaggedSecond);
            M3SetSexType(whoringProps, rjw.xxx.rjwSextype.Vaginal);
            whoringProps.isWhoring = true;
            rjw.AfterSexUtility.UpdateRecords(whoringProps);
            Check(flaggedFirstComp.Shame == 0f && flaggedFirstComp.Corruption == 0f && flaggedFirstComp.Brainwashing == 0f
                && MindExpansionApi.GetRecentExperiences(flaggedFirst).Count == 0,
                "M3 whoring flag skips settlement");

            rjw.SexProps implantProps = new rjw.SexProps(flaggedFirst, flaggedSecond);
            M3SetSexType(implantProps, rjw.xxx.rjwSextype.Vaginal);
            implantProps.isMechImplant = true;
            rjw.AfterSexUtility.UpdateRecords(implantProps);
            Check(flaggedFirstComp.Shame == 0f && flaggedFirstComp.Corruption == 0f && flaggedFirstComp.Brainwashing == 0f
                && MindExpansionApi.GetRecentExperiences(flaggedFirst).Count == 0,
                "M3 mech implant flag skips settlement");

            Pass("M3 real RJW UpdateRecords bridge path (solo, pair, dedupe, abort, eligibility, flags)");
        }
#else
        private static void CheckM3RjwRealPath(Pawn anchor)
        {
            Info("MindExpansion.QA built without RJW; CheckM3RjwRealPath skipped cleanly");
        }
#endif

        private static void CheckM3Timeline(QaGameComponent component, Pawn anchor)
        {
            IntVec3 near = anchor.Position;
            Pawn groupA = M3NewAdult(near, "timeline-A");
            Pawn groupB = M3NewAdult(near, "timeline-B");
            Pawn groupC = M3NewAdult(near, "timeline-C");
            Pawn guide = M3NewAdult(near, "timeline-guide");
            Comp_MindExpansion ca = M3ResetPawn(groupA, 40f, 30f, 20f);
            Comp_MindExpansion cb = M3ResetPawn(groupB, 40f, 30f, 20f);
            Comp_MindExpansion cc = M3ResetPawn(groupC, 40f, 30f, 20f);
            Check(
                ca.Shame == 40f && ca.Corruption == 30f && ca.Brainwashing == 20f
                    && cb.Shame == 40f && cb.Corruption == 30f && cb.Brainwashing == 20f
                    && cc.Shame == 40f && cc.Corruption == 30f && cc.Brainwashing == 20f,
                "M3 timeline groups start from identical 40/30/20 axes");

            int baseTick = Find.TickManager.TicksGame;
            int timelineBase = ((baseTick / MindExpansionRules.TicksPerDay) + 1)
                * MindExpansionRules.TicksPerDay;
            Find.TickManager.DebugSetTicksGame(timelineBase);
            Info("M3 TIMELINE day=0 A=" + M3AxesText(ca) + " B=" + M3AxesText(cb) + " C=" + M3AxesText(cc));

            for (int day = 1; day <= 15; day++)
            {
                Find.TickManager.DebugSetTicksGame(
                    timelineBase + day * MindExpansionRules.TicksPerDay);
                ca.CompTickInterval(MindExpansionRules.TicksPerDay);
                cb.CompTickInterval(MindExpansionRules.TicksPerDay);
                cc.CompTickInterval(MindExpansionRules.TicksPerDay);

                for (int k = 0; k < 2; k++)
                {
                    MindExpansionExperienceRequest repeatDay = M3Request(
                        "qa.timeline.repeat",
                        MindExpansionExperienceKind.ConsensualPartner,
                        "qa-tl-b-" + day + "-" + k);
                    repeatDay.PartnerOrGuidePawn = guide;
                    MindExpansionExperienceResult rb = MindExpansionApi.RecordExperience(groupB, repeatDay);
                    Check(rb.Applied && !rb.GuidanceEstablished && rb.BrainwashingDelta == 0f,
                        "M3 timeline B unguided event never advances brainwashing (day " + day + ")");

                    MindExpansionExperienceRequest guidedDay = M3Request(
                        "qa.timeline.guided",
                        MindExpansionExperienceKind.GuidedCognitive,
                        "qa-tl-c-" + day + "-" + k);
                    guidedDay.PartnerOrGuidePawn = guide;
                    guidedDay.HasCognitiveGuidanceEvidence = true;
                    MindExpansionExperienceResult rc = MindExpansionApi.RecordExperience(groupC, guidedDay);
                    Check(rc.Applied && rc.GuidanceEstablished && rc.BrainwashingDelta > 0f,
                        "M3 timeline C guided event advances brainwashing (day " + day + ")");
                }

                if (day == 1 || day == 7 || day == 15)
                {
                    Info("M3 TIMELINE day=" + day + " A=" + M3AxesText(ca)
                        + " B=" + M3AxesText(cb) + " C=" + M3AxesText(cc));
                }
            }

            CheckNear(ca.Shame, 40f, "M3 timeline A shame stable for 15 days with zero decay");
            CheckNear(ca.Corruption, 30f, "M3 timeline A corruption stable for 15 days with zero decay");
            CheckNear(ca.Brainwashing, 20f, "M3 timeline A brainwashing stable for 15 days with zero decay");
            CheckNear(cb.Brainwashing, 20f, "M3 timeline B repeated unguided experience leaves brainwashing unchanged");
            Check(cb.Corruption > 30f + 3f, "M3 timeline B repeated unguided experience accumulates corruption");
            Check(cc.Brainwashing > 20f + 5f, "M3 timeline C cognitive guidance accumulates brainwashing");
            Check(cb.Corruption > cc.Corruption + 1f,
                "M3 timeline corruption diverges: repeated unguided B exceeds guided C");
            Check(cc.Brainwashing > cb.Brainwashing + 3f,
                "M3 timeline brainwashing diverges: guided C exceeds unguided B");

            Thought memB = FindMoodThought(groupB, MindExpansionDefNames.MemSecretThrill);
            Thought memC = FindMoodThought(groupC, MindExpansionDefNames.MemGuidedCalm);
            Check(memB != null, "M3 timeline B day 15 carries a time limited secret thrill memory");
            Check(memC != null, "M3 timeline C day 15 carries a time limited guided calm memory");
            Check(FindMoodThought(groupB, MindExpansionDefNames.MemGuidedCalm) == null,
                "M3 timeline B (unguided) never receives the guided calm memory");
            Check(FindMoodThought(groupC, MindExpansionDefNames.MemSecretThrill) == null,
                "M3 timeline C (guided) never receives the corruption thrill memory");

            component.M3GroupAId = groupA.thingIDNumber;
            component.M3GroupBId = groupB.thingIDNumber;
            component.M3GroupCId = groupC.thingIDNumber;
            component.M3GuideId = guide.thingIDNumber;
            component.M3SavedAShame = ca.Shame;
            component.M3SavedACorruption = ca.Corruption;
            component.M3SavedABrainwashing = ca.Brainwashing;
            component.M3SavedBShame = cb.Shame;
            component.M3SavedBCorruption = cb.Corruption;
            component.M3SavedBBrainwashing = cb.Brainwashing;
            component.M3SavedCShame = cc.Shame;
            component.M3SavedCCorruption = cc.Corruption;
            component.M3SavedCBrainwashing = cc.Brainwashing;
            component.M3SavedBExperienceCount = MindExpansionApi.GetRecentExperiences(groupB).Count;
            component.M3SavedCExperienceCount = MindExpansionApi.GetRecentExperiences(groupC).Count;
            component.M3SavedBThought = memB != null ? memB.def.defName : string.Empty;
            component.M3SavedCThought = memC != null ? memC.def.defName : string.Empty;
            component.M3SavedCGuideActive = cc.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide);
            Pass("M3 three-group 0/1/7/15 day timeline and cold reload snapshot prepared");
        }

        private static void CheckM3SamePawnContrast(Pawn anchor)
        {
            Pawn pawn = M3NewAdult(anchor.Position, "contrast");
            Comp_MindExpansion comp = M3ResetPawn(pawn, 0f, 0f, 0f);
            FillFoodAndRest(pawn);
            MindExpansionExperienceRequest request = M3Request(
                "qa.contrast.solo",
                MindExpansionExperienceKind.SoloIntimate,
                "qa-contrast-early");
            MindExpansionExperienceResult early = MindExpansionApi.RecordExperience(pawn, request);
            Check(early.Applied && early.ThoughtDefName == MindExpansionDefNames.MemFlustered,
                "M3 same pawn early low-axis solo experience grants Flustered");
            Check(early.ShameDelta > 0f && early.CorruptionDelta > 0f, "M3 same pawn early event raises shame and corruption");

            float earlySocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float earlySolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            Check(earlySocial == 1f && earlySolitary == 1f, "M3 same pawn early behavior weights are vanilla");

            comp.SetShame(60f);
            comp.SetCorruption(80f);
            comp.SetBrainwashing(0f);
            comp.ResetExperienceHistory();
            RemoveM3Memories(pawn);
            int lateTick = Find.TickManager.TicksGame + 1000;
            Find.TickManager.DebugSetTicksGame(lateTick);
            MindExpansionExperienceRequest lateRequest = M3Request(
                "qa.contrast.solo",
                MindExpansionExperienceKind.SoloIntimate,
                "qa-contrast-late");
            MindExpansionExperienceResult late = MindExpansionApi.RecordExperience(pawn, lateRequest);
            Check(late.Applied && late.ThoughtDefName == MindExpansionDefNames.MemSecretThrill,
                "M3 same pawn later high-corruption experience grants SecretThrill instead of Flustered");
            Check(late.ThoughtDefName != early.ThoughtDefName,
                "M3 same event leaves different time limited memory by pre-event axis state");
            Check(late.ShameDelta < early.ShameDelta,
                "M3 same pawn later high-acceptance event produces less shame than the early event");
            Check(late.BrainwashingDelta == 0f, "M3 later high-corruption unguided event still adds no brainwashing");
            Check(FindMoodThought(pawn, MindExpansionDefNames.MemSecretThrill) != null
                && FindMoodThought(pawn, MindExpansionDefNames.MemFlustered) == null,
                "M3 later memory replaced the early memory after expiry cleanup");
            float lateSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float lateSolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            Check(lateSocial > earlySocial + 0.1f, "M3 same pawn later high-corruption state is more social than early low-axis");
            Check(lateSolitary < earlySolitary - 0.05f, "M3 same pawn later high-corruption state seeks less solitude than low-axis");

            Info("M3 CONTRAST earlyThought=" + early.ThoughtDefName
                + " lateThought=" + late.ThoughtDefName
                + " earlyShameDelta=" + early.ShameDelta.ToString("0.00", CultureInfo.InvariantCulture)
                + " lateShameDelta=" + late.ShameDelta.ToString("0.00", CultureInfo.InvariantCulture)
                + " earlySocial=" + earlySocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " lateSocial=" + lateSocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " earlySolitary=" + earlySolitary.ToString("0.000", CultureInfo.InvariantCulture)
                + " lateSolitary=" + lateSolitary.ToString("0.000", CultureInfo.InvariantCulture));
            Pass("M3 same pawn early vs later outcome and behavior contrast");
        }

        private static float M3RealJoyChance(Pawn pawn, string giverDefName)
        {
            JoyGiverDef def = DefDatabase<JoyGiverDef>.GetNamedSilentFail(giverDefName);
            Check(def != null, "M3 JoyGiverDef exists: " + giverDefName);
            Check(def.Worker != null, "M3 JoyGiver worker exists: " + giverDefName);
            return def.Worker.GetChance(pawn);
        }

        private static float M3RealChitchatWeight(Pawn initiator, Pawn recipient)
        {
            return new InteractionWorker_Chitchat().RandomSelectionWeight(initiator, recipient);
        }

        private static void M3InvokeNamedPrivate(
            Type type,
            string methodName,
            object target,
            object[] arguments)
        {
            MethodInfo method = type.GetMethod(
                methodName,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Check(method != null, "M3 private method exists: " + type.Name + "." + methodName);
            method.Invoke(target, arguments);
        }

        private static void CheckM3BehaviorWeightsAndRjwHooks(Pawn anchor)
        {
            IntVec3 near = anchor.Position;
            Pawn persona = M3NewAdult(near, "behavior-persona");
            Comp_MindExpansion comp = persona.GetComp<Comp_MindExpansion>();
            Pawn witness = M3NewAdult(near, "behavior-witness");
            Pawn guide = M3NewAdult(near, "behavior-guide");
            Pawn stranger = M3NewAdult(near, "behavior-stranger");
            FillFoodAndRest(persona);
            if (persona.jobs != null && persona.jobs.curJob != null)
            {
                persona.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }

            Check(MindExpansionBehaviorRules.IsNormalIdleContext(persona),
                "M3 behavior persona is in a normal non-drafted idle context");

            // Low axis baseline.
            M3ResetPawn(persona, 0f, 0f, 0f);
            float lowSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float lowSolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            float lowMtb = MindExpansionBehaviorRules.GetRjwMtbFactor(comp);
            float lowRealSocial = M3RealJoyChance(persona, "SocialRelax");
            float lowRealMeditate = M3RealJoyChance(persona, "Meditate");
            Check(lowSocial == 1f && lowSolitary == 1f && lowMtb == 1f,
                "M3 low axis behavior factors are exactly 1");
            Check(Mathf.Abs(lowRealSocial - 4f) < 0.001f && Mathf.Abs(lowRealMeditate - 1f) < 0.001f,
                "M3 low axis JoyGiver.GetChance reproduces vanilla SocialRelax=4 and Meditate=1");
            Info("M3 WEIGHTS low social=" + lowSocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " solitary=" + lowSolitary.ToString("0.000", CultureInfo.InvariantCulture)
                + " mtb=" + lowMtb.ToString("0.000", CultureInfo.InvariantCulture));

            // High shame + low acceptance.
            M3ResetPawn(persona, 80f, 10f, 0f);
            float shameSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float shameSolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            float shameMtb = MindExpansionBehaviorRules.GetRjwMtbFactor(comp);
            float shameRealSocial = M3RealJoyChance(persona, "SocialRelax");
            float shameRealMeditate = M3RealJoyChance(persona, "Meditate");
            Check(shameSocial >= 0.35f && shameSocial <= 0.7f,
                "M3 high shame low acceptance suppresses Social joy into 0.35..0.7x");
            Check(shameSolitary >= 1.3f && shameSolitary <= 1.85f,
                "M3 high shame low acceptance boosts Meditative/solitary joy into 1.3..1.85x");
            Check(shameMtb > 1.5f && shameMtb <= 2.2f,
                "M3 high shame low acceptance increases RJW MTB (suppresses autonomous trigger)");
            Check(Mathf.Abs(shameRealSocial - 4f * shameSocial) < 0.01f,
                "M3 JoyGiver.GetChance applies the Core Social multiplier to the real vanilla giver");
            Check(Mathf.Abs(shameRealMeditate - 1f * shameSolitary) < 0.01f,
                "M3 JoyGiver.GetChance applies the Core Meditative multiplier to the real vanilla giver");
            Info("M3 WEIGHTS highShameLowAcceptance social=" + shameSocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " solitary=" + shameSolitary.ToString("0.000", CultureInfo.InvariantCulture)
                + " mtb=" + shameMtb.ToString("0.000", CultureInfo.InvariantCulture));

            // High corruption.
            M3ResetPawn(persona, 0f, 80f, 0f);
            float corrSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float corrSolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            float corrMtb = MindExpansionBehaviorRules.GetRjwMtbFactor(comp);
            Check(corrSocial > 1.05f, "M3 high corruption lifts Social joy above the low-axis baseline");
            Check(corrSolitary < 0.95f, "M3 high corruption lowers solitary joy below the low-axis baseline");
            Check(corrSocial > shameSocial + 0.3f, "M3 high corruption is clearly distinct from high shame social withdrawal");
            Check(corrMtb < 0.8f && corrMtb >= 0.45f,
                "M3 high corruption reduces RJW MTB into 0.45..0.8x without touching RJW eligibility");
            Info("M3 WEIGHTS highCorruption social=" + corrSocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " solitary=" + corrSolitary.ToString("0.000", CultureInfo.InvariantCulture)
                + " mtb=" + corrMtb.ToString("0.000", CultureInfo.InvariantCulture));

            // High guidance / brainwashing.
            M3ResetPawn(persona, 0f, 0f, 80f);
            float guideSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            float guideSolitary = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Meditative, false);
            Check(guideSocial < 1f && guideSocial >= 0.80f, "M3 high guidance keeps Social joy mildly below baseline");
            Check(guideSolitary > 1.05f && guideSolitary <= 1.85f,
                "M3 high guidance keeps solitary joy mildly above baseline");
            Check(guideSocial < corrSocial - 0.15f && guideSolitary > corrSolitary + 0.15f,
                "M3 high guidance joy distribution is distinct from high corruption");
            Info("M3 WEIGHTS highGuidance social=" + guideSocial.ToString("0.000", CultureInfo.InvariantCulture)
                + " solitary=" + guideSolitary.ToString("0.000", CultureInfo.InvariantCulture));

            // High shame + high corruption unfreezes the shame-driven social withdrawal.
            M3ResetPawn(persona, 80f, 80f, 0f);
            float mixedSocial = MindExpansionBehaviorRules.GetJoyFactor(comp, JoyKindDefOf.Social, false);
            Check(mixedSocial > shameSocial + 0.3f,
                "M3 high corruption unfreezes high-shame social withdrawal in joy weights");
            Info("M3 WEIGHTS highShameHighCorruption social=" + mixedSocial.ToString("0.000", CultureInfo.InvariantCulture));

            // Guard: drafted pawn is not affected; zero weight is never overwritten.
            M3ResetPawn(persona, 80f, 10f, 0f);
            persona.drafter.Drafted = true;
            try
            {
                float draftedSocial = M3RealJoyChance(persona, "SocialRelax");
                Check(Mathf.Abs(draftedSocial - 4f) < 0.001f,
                    "M3 drafted pawn is not affected by the joy weight patch");
            }
            finally
            {
                persona.drafter.Drafted = false;
            }

            Type joyPatchType = typeof(MindExpansion.Comp_MindExpansion).Assembly.GetType("MindExpansion.Patches.Patch_JoyGiver_GetChance");
            Check(joyPatchType != null, "JoyGiver patch type resolves");
            JoyGiverDef socialGiverDef = DefDatabase<JoyGiverDef>.GetNamedSilentFail("SocialRelax");
            Check(socialGiverDef != null && socialGiverDef.Worker != null, "SocialRelax giver exists for zero weight check");
            object[] zeroArgs = { socialGiverDef.Worker, persona, 0f };
            MethodInfo joyPostfix = joyPatchType.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            Check(joyPostfix != null, "JoyGiver patch postfix resolves for zero preservation check");
            joyPostfix.Invoke(null, zeroArgs);
            Check((float)zeroArgs[2] == 0f, "M3 joy patch leaves an original zero weight untouched");

            // Chitchat: a recent witness is avoided by a high-shame low-acceptance pawn.
            M3ResetPawn(persona, 80f, 10f, 0f);
            MindExpansionExperienceRequest witnessRequest = M3Request(
                "qa.behavior.witness",
                MindExpansionExperienceKind.PublicExposure,
                "qa-behavior-witness");
            witnessRequest.IsPublicOrWitnessed = true;
            witnessRequest.WitnessPawn = witness;
            MindExpansionExperienceResult witnessed = MindExpansionApi.RecordExperience(persona, witnessRequest);
            Check(witnessed.Applied, "M3 behavior witness public experience applied");
            int nowTick = Find.TickManager.TicksGame;
            Check(comp.HasActiveSocialImpression(witness, MindExpansionSocialRole.Witness, nowTick),
                "M3 behavior witness impression is active");
            float witnessFactor = MindExpansionBehaviorRules.GetChitchatFactor(comp, witness, nowTick);
            float witnessReal = M3RealChitchatWeight(persona, witness);
            float strangerReal = M3RealChitchatWeight(persona, stranger);
            Check(witnessFactor >= 0.35f && witnessFactor <= 0.75f,
                "M3 high-shame recent witness chitchat factor is in 0.35..0.75x");
            Check(Mathf.Abs(witnessReal - witnessFactor) < 0.01f,
                "M3 InteractionWorker_Chitchat.RandomSelectionWeight returns the multiplied factor");
            Check(Mathf.Abs(strangerReal - 1f) < 0.001f,
                "M3 chitchat toward an uninvolved pawn stays at the original vamilla weight");
            Info("M3 CHITCHAT witnessFactor=" + witnessFactor.ToString("0.000", CultureInfo.InvariantCulture)
                + " real=" + witnessReal.ToString("0.000", CultureInfo.InvariantCulture));

            // Chitchat: established guide + high brainwashing is approached.
            M3ResetPawn(persona, 0f, 0f, 80f);
            MindExpansionExperienceRequest guideRequest = M3Request(
                "qa.behavior.guide",
                MindExpansionExperienceKind.GuidedCognitive,
                "qa-behavior-guide");
            guideRequest.PartnerOrGuidePawn = guide;
            guideRequest.HasCognitiveGuidanceEvidence = true;
            MindExpansionExperienceResult guided = MindExpansionApi.RecordExperience(persona, guideRequest);
            Check(guided.Applied && comp.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide, nowTick),
                "M3 behavior guide impression is active");
            float guideFactor = MindExpansionBehaviorRules.GetChitchatFactor(comp, guide, nowTick);
            float guideReal = M3RealChitchatWeight(persona, guide);
            Check(guideFactor >= 1.25f && guideFactor <= 1.7f,
                "M3 recent guide chitchat factor at high brainwashing is in 1.25..1.7x");
            Check(Mathf.Abs(guideReal - guideFactor) < 0.01f,
                "M3 real chitchat weight toward the guide reflects the multiplied factor");
            Info("M3 CHITCHAT guideFactor=" + guideFactor.ToString("0.000", CultureInfo.InvariantCulture)
                + " real=" + guideReal.ToString("0.000", CultureInfo.InvariantCulture));

            // Zero chitchat weight stays zero.
            object[] zeroChatArgs = { persona, guide, 0f };
            Type chatPatchType = typeof(MindExpansion.Comp_MindExpansion).Assembly.GetType("MindExpansion.Patches.Patch_InteractionWorker_Chitchat_RandomSelectionWeight");
            Check(chatPatchType != null, "Chitchat patch type resolves");
            MethodInfo chatPostfix = chatPatchType.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            Check(chatPostfix != null, "Chitchat patch postfix resolves for zero preservation check");
            chatPostfix.Invoke(null, zeroChatArgs);
            Check((float)zeroChatArgs[2] == 0f, "M3 chitchat patch leaves an original zero weight untouched");

            // TTL: witness impression expires, guide impression persists longer.
            Find.TickManager.DebugSetTicksGame(nowTick + MindExpansionExperienceRules.WitnessImpressionTtlTicks + 1);
            Check(!comp.HasActiveSocialImpression(witness, MindExpansionSocialRole.Witness),
                "M3 witness impression expires after its TTL");
            Check(comp.HasActiveSocialImpression(guide, MindExpansionSocialRole.Guide),
                "M3 guide impression outlives the witness TTL");

            // RJW location scores: additive privacy adjustment, vanilla danger/water untouched.
            M3ResetPawn(persona, 0f, 0f, 0f);
            List<Pawn> others = new List<Pawn>();
            IReadOnlyList<Pawn> mapPawns = persona.Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < mapPawns.Count; i++)
            {
                Pawn other = mapPawns[i];
                if (other != null && other != persona && other.Position.DistanceTo(persona.Position) < 100f
                    && other.RaceProps != null && other.RaceProps.Humanlike)
                {
                    others.Add(other);
                }
            }

            IntVec3 seenCell;
            bool hasSeenCell = M3FindSeenCell(persona, others, out seenCell);
            Info("M3 RJW_LOCATION seenCell=" + (hasSeenCell ? seenCell.ToString() : "none"));
#if HAS_RJW
            if (hasSeenCell && RjwBridge.IsAvailable)
            {
                int lowSeenScore = rjw.CasualSex_Helper.ScoreSexSpot(others, 1, seenCell, persona, null, false);
                M3ResetPawn(persona, 80f, 10f, 0f);
                int shameSeenScore = rjw.CasualSex_Helper.ScoreSexSpot(others, 1, seenCell, persona, null, false);
                float expectedShameAdjustment = MindExpansionBehaviorRules.GetSexSpotAdjustment(
                    comp, others, 1, seenCell, persona, null, false);
                Check(Mathf.Abs((shameSeenScore - lowSeenScore) - expectedShameAdjustment) <= 0.5f,
                    "M3 ScoreSexSpot postfix only adds the Core privacy adjustment on a seen cell");
                Check(shameSeenScore < lowSeenScore,
                    "M3 high shame low acceptance receives a lower score for a possibly seen cell");
                M3ResetPawn(persona, 0f, 80f, 0f);
                int corrSeenScore = rjw.CasualSex_Helper.ScoreSexSpot(others, 1, seenCell, persona, null, false);
                Check(corrSeenScore > lowSeenScore,
                    "M3 high corruption reduces the hidden-penalty for the same possibly seen cell");
                Info("M3 RJW_LOCATION seenCell score low=" + lowSeenScore
                    + " highShame=" + shameSeenScore + " highCorruption=" + corrSeenScore);
            }
#endif

            M3EnsureGatherSpot(anchor);
            M3EnsurePersonalBedroom(persona);

            // Real vanilla JobGiver_GetJoy allocation distribution + live completion proof.
            int locBaseTick = ((Find.TickManager.TicksGame / 2500) + 1) * 2500;
            int joyBaseTick = Find.TickManager.TicksGame;
            int lowSocialCount, lowMedCount, lowJoyDone;
            int shameSocialCount, shameMedCount, shameJoyDone;
            int corrSocialCount, corrMedCount, corrJoyDone;
            int guideSocialCount, guideMedCount, guideJoyDone;
            M3MeasureJoyAllocation(persona, "low", 0f, 0f, 0f, out lowSocialCount, out lowMedCount, out lowJoyDone);
            M3MeasureJoyAllocation(persona, "highShameLowAcceptance", 80f, 10f, 0f, out shameSocialCount, out shameMedCount, out shameJoyDone);
            M3MeasureJoyAllocation(persona, "highCorruption", 0f, 80f, 0f, out corrSocialCount, out corrMedCount, out corrJoyDone);
            M3MeasureJoyAllocation(persona, "highGuidance", 0f, 0f, 80f, out guideSocialCount, out guideMedCount, out guideJoyDone);
            Check(lowJoyDone >= 1 && shameJoyDone >= 1,
                "M3 real JobGiver_GetJoy jobs actually execute and complete in live ticks");
            Check(shameMedCount > lowMedCount && shameMedCount > corrMedCount,
                "M3 real JobGiver_GetJoy chooses significantly more solitary/meditative jobs under high shame + low acceptance");
            Check(shameSocialCount < lowSocialCount && shameSocialCount < corrSocialCount,
                "M3 real JobGiver_GetJoy chooses significantly fewer social jobs under high shame + low acceptance");
            Check(guideMedCount > corrMedCount,
                "M3 real JobGiver_GetJoy differentiates high guidance from high corruption in actual choice counts");
            Find.TickManager.DebugSetTicksGame(joyBaseTick);

            // Real FindSexLocation privacy distribution in shared-colony competition (unclaim
            // personal bed ownership temporarily so the enclosed room competes fairly with
            // nearby witness-visible cells, then restore ownership for the in-bed RJW test).
            if (m3PersonaBed != null && persona.ownership != null)
            {
                persona.ownership.UnclaimBed();
            }

            int lowPrivCount, lowSeenLocCount;
            int shamePrivCount, shameSeenLocCount;
            int corrPrivCount, corrSeenLocCount;
            int guidePrivCount, guideSeenLocCount;
            M3MeasureSexLocation(persona, "low", 0f, 0f, 0f, locBaseTick, out lowPrivCount, out lowSeenLocCount);
            M3MeasureSexLocation(persona, "highShameLowAcceptance", 80f, 10f, 0f, locBaseTick, out shamePrivCount, out shameSeenLocCount);
            M3MeasureSexLocation(persona, "highCorruption", 0f, 85f, 0f, locBaseTick, out corrPrivCount, out corrSeenLocCount);
            M3MeasureSexLocation(persona, "highGuidance", 0f, 0f, 80f, locBaseTick, out guidePrivCount, out guideSeenLocCount);
            if (m3PersonaBed != null && persona.ownership != null)
            {
                persona.ownership.ClaimBedIfNonMedical(m3PersonaBed);
            }

            Check(shameSeenLocCount < corrSeenLocCount || shamePrivCount > corrPrivCount,
                "M3 real CasualSex_Helper.FindSexLocation shows measurable privacy divergence between high shame and high corruption");
            Check(guideSeenLocCount < corrSeenLocCount || guidePrivCount > corrPrivCount,
                "M3 real CasualSex_Helper.FindSexLocation differentiates high guidance from high corruption");

            // MtbHours real invocation: compare private MtbHours behaviour via the patched postfix method.
            M3ResetPawn(persona, 80f, 10f, 0f);
            Type rjwPatchType = typeof(MindExpansion.Comp_MindExpansion).Assembly.GetType("MindExpansion.Patches.RjwAutonomousPatches");
            Check(rjwPatchType != null, "RJW autonomous patch type resolves");
            MethodInfo mtbPostfix = rjwPatchType.GetMethod("FappinMtbPostfix", BindingFlags.Static | BindingFlags.NonPublic);
            Check(mtbPostfix != null, "RjwAutonomousPatches.FappinMtbPostfix resolves");
            object[] mtbArgs = { persona, 2.0f };
            mtbPostfix.Invoke(null, mtbArgs);
            float adjustedMtb = (float)mtbArgs[1];
            float expectedMtb = 2.0f * MindExpansionBehaviorRules.GetRjwMtbFactor(comp);
            Check(Mathf.Abs(adjustedMtb - expectedMtb) < 0.0001f,
                "M3 FappinMtbPostfix multiplies a positive MTB by the Core factor");
            Check(Mathf.Abs(adjustedMtb / 2.0f - shameMtb) < 0.0001f,
                "M3 FappinMtbPostfix multiplier matches the persona's high-shame MTB factor");
            object[] mtbNegativeArgs = { persona, -1.0f };
            mtbPostfix.Invoke(null, mtbNegativeArgs);
            Check((float)mtbNegativeArgs[1] == -1.0f,
                "M3 FappinMtbPostfix leaves a non-positive original MTB untouched");

            // Real MasturbateTree think-node autonomous choice sampling under default RJW
            // FapInBed=true settings + live end-to-end JobDriver_Masturbate completion proof.
            int lowFapSelected, shameFapSelected, corrFapSelected, guideFapSelected;
            M3SampleFappinTrigger(persona, "low", 0f, 0f, 0f, out lowFapSelected);
            M3SampleFappinTrigger(persona, "highShameLowAcceptance", 80f, 10f, 0f, out shameFapSelected);
            M3SampleFappinTrigger(persona, "highCorruption", 0f, 80f, 0f, out corrFapSelected);
            M3SampleFappinTrigger(persona, "highGuidance", 0f, 0f, 80f, out guideFapSelected);
            Check(corrFapSelected > shameFapSelected && lowFapSelected > shameFapSelected,
                "M3 real RJW MasturbateTree autonomous choice frequency diverges: highCorruption > low > highShameLowAcceptance");
            Check(corrFapSelected > guideFapSelected,
                "M3 real RJW MasturbateTree differentiates high corruption from high guidance");

            M3RunLiveMasturbateEndToEnd(persona);

            M3ResetPawn(persona, 0f, 0f, 0f);
            Pass("M3 behavior weights, chitchat, real vanilla joy & real RJW autonomous choices + live completion");
        }

        private static int M3GetGameStartAbsTick()
        {
            FieldInfo field = typeof(TickManager).GetField(
                "gameStartAbsTick",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Check(field != null, "TickManager.gameStartAbsTick field resolves");
            return (int)field.GetValue(Find.TickManager);
        }

        private static void M3SetGameStartAbsTick(int value)
        {
            FieldInfo field = typeof(TickManager).GetField(
                "gameStartAbsTick",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null)
            {
                field.SetValue(Find.TickManager, value);
            }
        }
        private static bool IsM3EmptyArea(Map map, IntVec3 center)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dz = -3; dz <= 3; dz++)
                {
                    IntVec3 cell = new IntVec3(center.x + dx, center.y, center.z + dz);
                    if (!cell.InBounds(map) || cell.Fogged(map) || !cell.Standable(map) || cell.Roofed(map))
                    {
                        return false;
                    }

                    List<Thing> things = cell.GetThingList(map);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing thing = things[i];
                        if (thing is Pawn || thing is Building)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static bool TryFindM3EmptyArea(Map map, IntVec3 around, out IntVec3 center)
        {
            center = IntVec3.Invalid;
            for (int radius = 4; radius <= 24; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                        {
                            continue;
                        }

                        IntVec3 candidate = new IntVec3(around.x + dx, around.y, around.z + dz);
                        if (IsM3EmptyArea(map, candidate))
                        {
                            center = candidate;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static void M3EnsurePersonalBedroom(Pawn persona)
        {
            if (m3BedroomBuilt)
            {
                return;
            }

            Map map = persona.Map;
            if (map == null)
            {
                return;
            }

            try
            {
                IntVec3 center;
                if (!TryFindM3EmptyArea(map, persona.Position, out center))
                {
                    Info("M3 BEDROOM no empty 7x7 area was found");
                    return;
                }

                for (int dx = -3; dx <= 3; dx++)
                {
                    for (int dz = -3; dz <= 3; dz++)
                    {
                        IntVec3 clearCell = new IntVec3(center.x + dx, center.y, center.z + dz);
                        List<Thing> existing = new List<Thing>(clearCell.GetThingList(map));
                        for (int i = 0; i < existing.Count; i++)
                        {
                            Thing t = existing[i];
                            if (t != null && !t.Destroyed && !(t is Pawn))
                            {
                                t.Destroy(DestroyMode.Vanish);
                            }
                        }
                    }
                }

                for (int dx = -3; dx <= 3; dx++)
                {
                    for (int dz = -3; dz <= 3; dz++)
                    {
                        if (Mathf.Abs(dx) != 3 && Mathf.Abs(dz) != 3)
                        {
                            continue;
                        }

                        IntVec3 cell = new IntVec3(center.x + dx, center.y, center.z + dz);
                        if (dx == -3 && dz == 0)
                        {
                            Building_Door door = (Building_Door)ThingMaker.MakeThing(
                                ThingDefOf.Door,
                                ThingDefOf.WoodLog);
                            door.SetFaction(Faction.OfPlayer);
                            GenSpawn.Spawn(door, cell, map);
                            m3TempThings.Add(door);
                        }
                        else
                        {
                            Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                            wall.SetFaction(Faction.OfPlayer);
                            GenSpawn.Spawn(wall, cell, map);
                            m3TempThings.Add(wall);
                        }
                    }
                }

                RoofDef roof = DefDatabase<RoofDef>.GetNamedSilentFail("RoofConstructed");
                if (roof != null)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            map.roofGrid.SetRoof(new IntVec3(center.x + dx, center.y, center.z + dz), roof);
                        }
                    }
                }

                IntVec3 bedCell = new IntVec3(center.x, center.y, center.z + 1);
                Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog);
                bed.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bed, bedCell, map);
                m3TempThings.Add(bed);
                m3PersonaBed = bed;

                // Keep the room warm so live ticks never trigger winter hypothermia on naked test pawns.
                ThingDef torchDef = DefDatabase<ThingDef>.GetNamedSilentFail("TorchLamp");
                if (torchDef != null)
                {
                    Thing torch = ThingMaker.MakeThing(torchDef, null);
                    torch.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(torch, new IntVec3(center.x + 2, center.y, center.z + 2), map);
                    m3TempThings.Add(torch);
                }

                // Spawn an authored SculptureSmall indoors so ViewArt (JoyKindDefOf.Meditative)
                // is 100% eligible across every pawn, season, and time of day.
                ThingDef artDef = DefDatabase<ThingDef>.GetNamedSilentFail("SculptureSmall");
                ThingDef marbleDef = DefDatabase<ThingDef>.GetNamedSilentFail("BlocksMarble");
                if (artDef != null && marbleDef != null)
                {
                    Thing art = ThingMaker.MakeThing(artDef, marbleDef);
                    art.SetFaction(Faction.OfPlayer);
                    CompQuality quality = art.TryGetComp<CompQuality>();
                    if (quality != null)
                    {
                        quality.SetQuality(QualityCategory.Good, ArtGenerationContext.Colony);
                    }

                    CompArt compArt = art.TryGetComp<CompArt>();
                    if (compArt != null)
                    {
                        compArt.JustCreatedBy(persona);
                    }

                    GenSpawn.Spawn(art, new IntVec3(center.x + 1, center.y, center.z - 1), map);
                    m3TempThings.Add(art);
                    Info("M3 BEDROOM spawned authored SculptureSmall at " + art.Position
                        + " activeArt=" + (compArt != null && compArt.Active));
                }

                if (persona.Spawned)
                {
                    persona.DeSpawn(DestroyMode.Vanish);
                }

                GenSpawn.Spawn(persona, center, map);
                bool claimed = persona.ownership.ClaimBedIfNonMedical(bed);
                Room room = bed.GetRoom();
                Info("M3 BEDROOM built center=" + center
                    + " claimed=" + claimed
                    + " ownedRoom=" + (persona.ownership.OwnedRoom != null)
                    + " role=" + (room != null && room.Role != null ? room.Role.defName : "none")
                    + " outdoors=" + (room == null || room.PsychologicallyOutdoors)
                    + " ownedByPersona=" + (room != null && room.Owners != null && room.Owners.Contains(persona)));
                m3BedroomBuilt = true;
            }
            catch (Exception ex)
            {
                Info("M3 BEDROOM build failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        private static void M3EnsureGatherSpot(Pawn anchor)
        {
            if (m3GatherSpotSpawned)
            {
                return;
            }

            Map map = anchor.Map;
            ThingDef campfireDef = DefDatabase<ThingDef>.GetNamedSilentFail("Campfire");
            if (map == null || campfireDef == null)
            {
                Info("M3 GATHERSPOT Campfire def or map unavailable");
                return;
            }

            IntVec3 cell;
            if (!TryFindM3FreeCell(map, anchor.Position, 2, 12, out cell))
            {
                Info("M3 GATHERSPOT no free cell found");
                return;
            }

            try
            {
                Thing campfire = ThingMaker.MakeThing(campfireDef, null);
                campfire.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(campfire, cell, map);
                m3TempThings.Add(campfire);

                // Also spawn a vanilla SculptureSmall nearby so ViewArt (JoyKindDefOf.Meditative,
                // 100% eligible across all pawns/weather/time) genuinely competes with SocialRelax.
                ThingDef artDef = DefDatabase<ThingDef>.GetNamedSilentFail("SculptureSmall");
                ThingDef marbleDef = DefDatabase<ThingDef>.GetNamedSilentFail("BlocksMarble");
                IntVec3 artCell;
                if (artDef != null && marbleDef != null && TryFindM3FreeCell(map, cell, 1, 5, out artCell))
                {
                    Thing art = ThingMaker.MakeThing(artDef, marbleDef);
                    art.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(art, artCell, map);
                    m3TempThings.Add(art);
                    Info("M3 GATHERSPOT spawned SculptureSmall at " + artCell);
                }

                m3GatherSpotSpawned = true;
                Info("M3 GATHERSPOT spawned Campfire at " + cell);
            }
            catch (Exception ex)
            {
                Info("M3 GATHERSPOT spawn failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static JoyKindDef M3JoyKindForJob(Job job)
        {
            if (job == null || job.def == null)
            {
                return null;
            }

            List<JoyGiverDef> givers = DefDatabase<JoyGiverDef>.AllDefsListForReading;
            for (int i = 0; i < givers.Count; i++)
            {
                JoyGiverDef giver = givers[i];
                if (giver != null && giver.jobDef == job.def)
                {
                    return giver.joyKind;
                }
            }

            return null;
        }

        private static void M3MeasureJoyAllocation(
            Pawn persona,
            string label,
            float shame,
            float corruption,
            float brainwashing,
            out int socialOut,
            out int meditativeOut,
            out int completedOut)
        {
            socialOut = 0;
            meditativeOut = 0;
            completedOut = 0;
            M3ResetPawn(persona, shame, corruption, brainwashing);
            FillFoodAndRest(persona);
            if (persona.jobs != null && persona.jobs.curJob != null)
            {
                persona.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }

            MethodInfo tryGive = typeof(JobGiver_GetJoy).GetMethod(
                "TryGiveJob",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(tryGive != null, "JobGiver_GetJoy.TryGiveJob resolves for real allocation sampling");
            JobGiver_GetJoy giver = new JobGiver_GetJoy();
            giver.ResolveReferences();
            int rounds = 120;
            int selected = 0;
            int started = 0;
            int completed = 0;
            int interrupted = 0;
            int social = 0;
            int meditative = 0;
            int other = 0;
            string errorText = string.Empty;
            FieldInfo tolerancesField = typeof(Need_Joy).GetField(
                "tolerances",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int round = 0; round < rounds; round++)
            {
                if (persona.needs == null || persona.needs.joy == null)
                {
                    errorText = "no joy need";
                    break;
                }

                // Reset joy need and joy-kind tolerance between independent opportunities so
                // every trial faces identical vanilla conditions.
                persona.needs.joy.CurLevel = 0.2f;
                if (tolerancesField != null)
                {
                    JoyToleranceSet tol = tolerancesField.GetValue(persona.needs.joy) as JoyToleranceSet;
                    if (tol != null)
                    {
                        FieldInfo inner = typeof(JoyToleranceSet).GetField(
                            "tolerances",
                            BindingFlags.Instance | BindingFlags.NonPublic);
                        DefMap<JoyKindDef, float> map = inner != null ? inner.GetValue(tol) as DefMap<JoyKindDef, float> : null;
                        if (map != null)
                        {
                            map.SetAll(0f);
                        }
                    }
                }

                Job job = null;
                try
                {
                    job = tryGive.Invoke(giver, new object[] { persona }) as Job;
                }
                catch (Exception ex)
                {
                    errorText = ex.GetType().Name + ": " + ex.Message;
                    break;
                }

                if (job == null)
                {
                    continue;
                }

                selected++;
                JoyKindDef kind = M3JoyKindForJob(job);
                if (kind == JoyKindDefOf.Social)
                {
                    social++;
                }
                else if (kind == JoyKindDefOf.Meditative)
                {
                    meditative++;
                }
                else
                {
                    other++;
                }

                // Clear any transient environmental hediffs (e.g. hypothermia on cold quicktest seeds)
                // before ticking the subject.
                if (persona.health != null && persona.health.hediffSet != null && persona.health.hediffSet.hediffs != null)
                {
                    List<Hediff> hediffs = persona.health.hediffSet.hediffs;
                    for (int i = hediffs.Count - 1; i >= 0; i--)
                    {
                        Hediff h = hediffs[i];
                        if (h != null && h.def != null && h.def.isBad)
                        {
                            persona.health.RemoveHediff(h);
                        }
                    }
                }

                try
                {
                    // Run the first allocated job to real live completion via vanilla JoyTickCheckEnd
                    // so completed >= 1 is proven end-to-end; end subsequent sampled jobs cleanly
                    // after confirming real StartJob.
                    bool runToCompletion = completed == 0;
                    if (runToCompletion)
                    {
                        IntVec3 targetCell = IntVec3.Invalid;
                        if (job.targetB.IsValid && job.targetB.Cell.InBounds(persona.Map) && job.targetB.Cell.Standable(persona.Map))
                        {
                            targetCell = job.targetB.Cell;
                        }
                        else if (job.targetA.HasThing && job.targetA.Thing.Spawned)
                        {
                            IntVec3 adj;
                            if (TryFindM3FreeCell(persona.Map, job.targetA.Thing.Position, 1, 2, out adj))
                            {
                                targetCell = adj;
                            }
                        }

                        if (targetCell.IsValid)
                        {
                            persona.Position = targetCell;
                            persona.pather.StopDead();
                        }
                    }

                    persona.jobs.StartJob(
                        job,
                        JobCondition.InterruptForced,
                        null,
                        false,
                        false,
                        null,
                        null,
                        false,
                        false,
                        null,
                        false,
                        false,
                        true);
                    if (persona.jobs.curJob != null && persona.jobs.curJob.def == job.def)
                    {
                        started++;
                        if (runToCompletion)
                        {
                            // Start just below full joy so vanilla JoyUtility.JoyTickCheckEnd
                            // finishes the real job organically via Find.TickManager.DoSingleTick().
                            persona.needs.joy.CurLevel = 0.995f;
                            int tickCap = 1500;
                            for (int step = 0; step < tickCap; step++)
                            {
                                Find.TickManager.DoSingleTick();
                                if (persona.jobs.curJob != job)
                                {
                                    break;
                                }
                            }

                            if (persona.jobs.curJob != job)
                            {
                                completed++;
                            }
                            else
                            {
                                persona.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
                                interrupted++;
                            }
                        }
                        else
                        {
                            persona.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
                            interrupted++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    errorText = "start: " + ex.GetType().Name + ": " + ex.Message;
                }
            }

            socialOut = social;
            meditativeOut = meditative;
            completedOut = completed;
            Info("M3 JOY_ALLOC " + label
                + " opportunities=" + rounds
                + " selected=" + selected
                + " started=" + started
                + " completed=" + completed
                + " interrupted=" + interrupted
                + " social=" + social
                + " meditative=" + meditative
                + " other=" + other
                + (errorText.Length > 0 ? " error=" + errorText : string.Empty));
        }
        private static bool M3FindSeenCell(Pawn persona, List<Pawn> others, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            Map map = persona.Map;
            IntVec3 origin = persona.Position;
            for (int radius = 0; radius <= 12; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                        {
                            continue;
                        }

                        IntVec3 candidate = new IntVec3(origin.x + dx, origin.y, origin.z + dz);
                        if (!candidate.InBounds(map) || !candidate.Standable(map))
                        {
                            continue;
                        }

                        if (MindExpansionBehaviorRules.MightBeSeen(others, candidate, persona, null))
                        {
                            cell = candidate;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static void M3MeasureSexLocation(
            Pawn persona,
            string label,
            float shame,
            float corruption,
            float brainwashing,
            int baseTick,
            out int privateCountOut,
            out int seenCountOut)
        {
            privateCountOut = 0;
            seenCountOut = 0;
            Map map = persona.Map;
            M3ResetPawn(persona, shame, corruption, brainwashing);
            int rounds = 48;
            int baseAbs = M3GetGameStartAbsTick();
            int privateCount = 0;
            int bedroomCount = 0;
            int doorwayCount = 0;
            int seenCount = 0;
#if HAS_RJW
            if (!RjwBridge.IsAvailable)
            {
                Info("M3 RJW_LOCATION " + label + " skipped: RJW not active");
                return;
            }
            for (int round = 0; round < rounds; round++)
            {
                Find.TickManager.DebugSetTicksGame(baseTick + round * 2500);
                M3SetGameStartAbsTick(baseAbs + round * 2500);
                IntVec3 chosen;
                try
                {
                    chosen = rjw.CasualSex_Helper.FindSexLocation(persona, null);
                }
                catch (Exception ex)
                {
                    Info("M3 RJW_LOCATION " + label + " round " + round + " threw " + ex.GetType().Name + ": " + ex.Message);
                    continue;
                }

                Room room = chosen.GetRoom(map);
                bool doorway = room != null && room.IsDoorway;
                bool bedroom = room != null && room.Role == RoomRoleDefOf.Bedroom;
                bool indoors = room != null && !room.PsychologicallyOutdoors;
                List<Pawn> others = new List<Pawn>();
                IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < all.Count; i++)
                {
                    Pawn other = all[i];
                    if (other != null && other != persona && other.Position.DistanceTo(persona.Position) < 100f
                        && other.RaceProps != null && other.RaceProps.Humanlike)
                    {
                        others.Add(other);
                    }
                }

                bool seen = MindExpansionBehaviorRules.MightBeSeen(others, chosen, persona, null);
                if (round == 0)
                {
                    Info("M3 RJW_LOCATION " + label + " sampleCell=" + chosen
                        + " sameAsPawn=" + (chosen == persona.Position)
                        + " room=" + (room != null && room.Role != null ? room.Role.defName : "none")
                        + " outdoors=" + (room == null || room.PsychologicallyOutdoors)
                        + " ownedByPersona=" + (room != null && room.Owners != null && room.Owners.Contains(persona))
                        + " seen=" + seen);
                }
                if (bedroom)
                {
                    bedroomCount++;
                }

                if (doorway)
                {
                    doorwayCount++;
                }

                if (seen)
                {
                    seenCount++;
                }

                if (indoors && !doorway && bedroom && !seen)
                {
                    privateCount++;
                }
            }

            M3SetGameStartAbsTick(baseAbs);
            privateCountOut = privateCount;
            seenCountOut = seenCount;
            Info("M3 RJW_LOCATION " + label
                + " rounds=" + rounds
                + " privateRate=" + ((float)privateCount / rounds).ToString("0.000", CultureInfo.InvariantCulture)
                + " bedroomRate=" + ((float)bedroomCount / rounds).ToString("0.000", CultureInfo.InvariantCulture)
                + " doorwayCount=" + doorwayCount
                + " seenCount=" + seenCount);
#else
            Info("M3 RJW_LOCATION " + label + " skipped: built without RJW");
#endif
        }

#if HAS_RJW
        private static rjw.ThinkNode_ChancePerHour_Fappin M3FindRealFappinNode()
        {
            ThinkTreeDef tree = DefDatabase<ThinkTreeDef>.GetNamedSilentFail("MasturbateTree");
            if (tree == null || tree.thinkRoot == null)
            {
                return null;
            }

            return M3FindFappinNodeRecursive(tree.thinkRoot);
        }

        private static rjw.ThinkNode_ChancePerHour_Fappin M3FindFappinNodeRecursive(ThinkNode node)
        {
            if (node == null)
            {
                return null;
            }

            rjw.ThinkNode_ChancePerHour_Fappin fappin = node as rjw.ThinkNode_ChancePerHour_Fappin;
            if (fappin != null)
            {
                return fappin;
            }

            if (node.subNodes != null)
            {
                for (int i = 0; i < node.subNodes.Count; i++)
                {
                    rjw.ThinkNode_ChancePerHour_Fappin found = M3FindFappinNodeRecursive(node.subNodes[i]);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }
#endif

        private static void M3PlaceInBedroomLayDown(Pawn persona)
        {
            if (persona == null || m3PersonaBed == null || !m3PersonaBed.Spawned)
            {
                return;
            }

            persona.Position = m3PersonaBed.Position;
            persona.pather.StopDead();
            Job layJob = JobMaker.MakeJob(JobDefOf.LayDown, m3PersonaBed);
            persona.jobs.StartJob(
                layJob,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                true);
        }

        private static void M3SampleFappinTrigger(
            Pawn persona,
            string label,
            float shame,
            float corruption,
            float brainwashing,
            out int jobSelectedOut)
        {
            jobSelectedOut = 0;
#if HAS_RJW
            if (!RjwBridge.IsAvailable)
            {
                Info("M3 RJW_FAPPIN " + label + " skipped: RJW not active");
                return;
            }
            try
            {
                M3ResetPawn(persona, shame, corruption, brainwashing);
                FillFoodAndRest(persona);
                rjw.Need_Sex need = null;
                if (persona.needs != null && persona.needs.TryGetNeed(out need) && need != null)
                {
                    need.CurLevel = 0.12f;
                }

                rjw.ThinkNode_ChancePerHour_Fappin node = M3FindRealFappinNode();
                Check(node != null, "M3 real MasturbateTree ThinkNode_ChancePerHour_Fappin resolves");
                if (node == null)
                {
                    return;
                }

                M3PlaceInBedroomLayDown(persona);
                Check(persona.jobs != null && persona.jobs.curDriver is JobDriver_LayDown,
                    "M3 RJW autonomous sample pawn is genuinely lying in bedroom bed (default FapInBed=true)");

                int baseTick = ((Find.TickManager.TicksGame / 2500) + 1) * 2500;
                int baseAbs = M3GetGameStartAbsTick();
                int triggered = 0;
                int jobSelected = 0;
                int cooldownAdvanced = 0;
                int rounds = 160;
                rjw.CompRJW compRjw = persona.GetComp<rjw.CompRJW>();
                for (int round = 0; round < rounds; round++)
                {
                    int now = baseTick + round * 2500;
                    Find.TickManager.DebugSetTicksGame(now);
                    M3SetGameStartAbsTick(baseAbs + round * 2500);
                    persona.mindState.canLovinTick = 0;
                    if (compRjw != null)
                    {
                        compRjw.NextHookupTick = 0;
                    }

                    if (need != null)
                    {
                        need.CurLevel = 0.12f;
                    }

                    if (!(persona.jobs.curDriver is JobDriver_LayDown))
                    {
                        M3PlaceInBedroomLayDown(persona);
                    }

                    ThinkResult result = node.TryIssueJobPackage(persona, new JobIssueParams());
                    if (result.IsValid)
                    {
                        triggered++;
                        if (result.Job != null && result.Job.def == rjw.xxx.Masturbate)
                        {
                            jobSelected++;
                            if (compRjw != null && compRjw.NextHookupTick > now)
                            {
                                cooldownAdvanced++;
                            }
                        }
                    }
                }

                M3SetGameStartAbsTick(baseAbs);
                jobSelectedOut = jobSelected;
                Check(jobSelected > 0, "M3 RJW MasturbateTree generated autonomous jobs (" + label + ")");
                Check(cooldownAdvanced == jobSelected,
                    "M3 every RJW autonomous Masturbate job preserves RJW NextHookupTick cooldown update (" + label + ")");
                Info("M3 RJW_FAPPIN " + label
                    + " opportunities=" + rounds
                    + " triggered=" + triggered
                    + " jobSelected=" + jobSelected
                    + " cooldownAdvanced=" + cooldownAdvanced);
            }
            catch (Exception ex)
            {
                Info("M3 RJW_FAPPIN " + label + " sample unavailable: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
#else
            Info("M3 RJW_FAPPIN " + label + " skipped: built without RJW");
#endif
        }

        private static void M3RunLiveMasturbateEndToEnd(Pawn persona)
        {
#if HAS_RJW
            if (!RjwBridge.IsAvailable)
            {
                Info("M3 RJW_FAPPIN_LIVE skipped: RJW not active");
                return;
            }
            Comp_MindExpansion comp = M3ResetPawn(persona, 0f, 0f, 0f);
            RemoveM3Memories(persona);
            FillFoodAndRest(persona);
            rjw.Need_Sex need;
            if (persona.needs != null && persona.needs.TryGetNeed(out need) && need != null)
            {
                need.CurLevel = 0.12f;
            }

            M3PlaceInBedroomLayDown(persona);
            int startTick = ((Find.TickManager.TicksGame / 2500) + 1) * 2500;
            Find.TickManager.DebugSetTicksGame(startTick);
            persona.mindState.canLovinTick = 0;

            rjw.ThinkNode_ChancePerHour_Fappin node = M3FindRealFappinNode();
            Job fapJob = null;
            for (int attempt = 0; attempt < 120 && fapJob == null; attempt++)
            {
                Find.TickManager.DebugSetTicksGame(startTick + attempt * 2500);
                persona.mindState.canLovinTick = 0;
                ThinkResult res = node != null ? node.TryIssueJobPackage(persona, new JobIssueParams()) : ThinkResult.NoJob;
                if (res.IsValid && res.Job != null && res.Job.def == rjw.xxx.Masturbate)
                {
                    fapJob = res.Job;
                    break;
                }
            }

            Check(fapJob != null, "M3 live end-to-end MasturbateTree generated a real Masturbate job");
            if (fapJob == null)
            {
                return;
            }

            int fappinBefore = persona.records.GetAsInt(rjw.xxx.CountOfFappin);
            int historyBefore = MindExpansionApi.GetRecentExperiences(persona).Count;
            persona.jobs.StartJob(
                fapJob,
                JobCondition.InterruptForced,
                null,
                false,
                false,
                null,
                null,
                false,
                false,
                null,
                false,
                false,
                true);
            Check(persona.jobs.curJob != null && persona.jobs.curJob.def == rjw.xxx.Masturbate,
                "M3 live JobDriver_Masturbate actually started on the pawn");

            int runBaseTick = Find.TickManager.TicksGame;
            int ticksRun = 0;
            bool completed = false;
            for (int step = 1; step <= 4000; step++)
            {
                Find.TickManager.DoSingleTick();
                ticksRun = step;
                if (persona.records.GetAsInt(rjw.xxx.CountOfFappin) > fappinBefore)
                {
                    completed = true;
                    break;
                }

                if (persona.jobs.curJob != fapJob)
                {
                    break;
                }
            }

            int fappinAfter = persona.records.GetAsInt(rjw.xxx.CountOfFappin);
            IReadOnlyList<MindExpansionExperienceRecord> historyAfter = MindExpansionApi.GetRecentExperiences(persona);
            Check(completed && fappinAfter == fappinBefore + 1,
                "M3 live JobDriver_Masturbate ran to completion and incremented CountOfFappin organically");
            Check(historyAfter.Count == historyBefore + 1
                && historyAfter[historyAfter.Count - 1].SourceId == "rjw.solo",
                "M3 live JobDriver_Masturbate completion organically settled rjw.solo through AfterSexUtility.UpdateRecords");
            Check(comp.Shame > 0f && comp.Corruption > 0f && comp.Brainwashing == 0f,
                "M3 live JobDriver_Masturbate organic settlement updated shame and corruption without brainwashing");
            Check(CountM3Memories(persona) >= 1,
                "M3 live JobDriver_Masturbate organic settlement granted a time-limited experience memory");
            Info("M3 RJW_FAPPIN_LIVE completed=" + completed
                + " ticksRun=" + ticksRun
                + " fappin=" + fappinBefore + "->" + fappinAfter
                + " axes=" + M3AxesText(comp)
                + " memories=" + CountM3Memories(persona));
#else
            Info("M3 RJW_FAPPIN_LIVE skipped: built without RJW");
#endif
        }

        private static Pawn FindPawnByThingId(int thingId)
        {
            for (int mapIndex = 0; mapIndex < Find.Maps.Count; mapIndex++)
            {
                Map map = Find.Maps[mapIndex];
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (pawn != null && pawn.thingIDNumber == thingId)
                    {
                        return pawn;
                    }
                }
            }

            return null;
        }

        private static bool HasArg(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public class QaGameComponent : GameComponent
    {
        public QaGameComponent(Game game) { }

        public bool PreparedForReload;
        public bool M3PreparedForReload;
        public int M3GroupAId;
        public int M3GroupBId;
        public int M3GroupCId;
        public int M3GuideId;
        public float M3SavedAShame;
        public float M3SavedACorruption;
        public float M3SavedABrainwashing;
        public float M3SavedBShame;
        public float M3SavedBCorruption;
        public float M3SavedBBrainwashing;
        public float M3SavedCShame;
        public float M3SavedCCorruption;
        public float M3SavedCBrainwashing;
        public int M3SavedBExperienceCount;
        public int M3SavedCExperienceCount;
        public string M3SavedBThought = string.Empty;
        public string M3SavedCThought = string.Empty;
        public bool M3SavedCGuideActive;

        private bool runPhase1NextUpdate;
        private bool runPhase2NextUpdate;
        private bool runM3Phase1NextUpdate;
        private bool runM3Phase2NextUpdate;
        private bool runM33NextUpdate;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref PreparedForReload, "ME_QA_PreparedForReload", false);
            Scribe_Values.Look(ref M3PreparedForReload, "ME_QA_M3_PreparedForReload", false);
            Scribe_Values.Look(ref M3GroupAId, "ME_QA_M3_GroupAId", 0);
            Scribe_Values.Look(ref M3GroupBId, "ME_QA_M3_GroupBId", 0);
            Scribe_Values.Look(ref M3GroupCId, "ME_QA_M3_GroupCId", 0);
            Scribe_Values.Look(ref M3GuideId, "ME_QA_M3_GuideId", 0);
            Scribe_Values.Look(ref M3SavedAShame, "ME_QA_M3_AShame", 0f);
            Scribe_Values.Look(ref M3SavedACorruption, "ME_QA_M3_ACorruption", 0f);
            Scribe_Values.Look(ref M3SavedABrainwashing, "ME_QA_M3_ABrainwashing", 0f);
            Scribe_Values.Look(ref M3SavedBShame, "ME_QA_M3_BShame", 0f);
            Scribe_Values.Look(ref M3SavedBCorruption, "ME_QA_M3_BCorruption", 0f);
            Scribe_Values.Look(ref M3SavedBBrainwashing, "ME_QA_M3_BBrainwashing", 0f);
            Scribe_Values.Look(ref M3SavedCShame, "ME_QA_M3_CShame", 0f);
            Scribe_Values.Look(ref M3SavedCCorruption, "ME_QA_M3_CCorruption", 0f);
            Scribe_Values.Look(ref M3SavedCBrainwashing, "ME_QA_M3_CBrainwashing", 0f);
            Scribe_Values.Look(ref M3SavedBExperienceCount, "ME_QA_M3_BExperienceCount", 0);
            Scribe_Values.Look(ref M3SavedCExperienceCount, "ME_QA_M3_CExperienceCount", 0);
            Scribe_Values.Look(ref M3SavedBThought, "ME_QA_M3_BThought", string.Empty);
            Scribe_Values.Look(ref M3SavedCThought, "ME_QA_M3_CThought", string.Empty);
            Scribe_Values.Look(ref M3SavedCGuideActive, "ME_QA_M3_CGuideActive", false);
        }

        public override void StartedNewGame()
        {
            if (QaRunner.Enabled && QaRunner.M33Requested && QaRunner.Quicktest
                && QaRunner.IsSandboxSavePath())
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                runM33NextUpdate = true;
                return;
            }

            if (QaRunner.Enabled && QaRunner.M3Requested && QaRunner.IsSandboxSavePath())
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                runM3Phase1NextUpdate = true;
                return;
            }

            if (!QaRunner.Enabled || !QaRunner.Quicktest || !QaRunner.IsSandboxSavePath())
            {
                return;
            }

            if (QaRunner.MovingRequested)
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
                }

                QaRunner.BeginMovingProbe();
                return;
            }

            if (Find.TickManager != null)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }

            runPhase1NextUpdate = true;
        }

        public override void GameComponentTick()
        {
            if (QaRunner.Enabled && QaRunner.M33Requested)
            {
                QaRunner.TickM33();
            }

            if (QaRunner.Enabled && QaRunner.MovingRequested)
            {
                QaRunner.TickMovingProbe();
            }
        }

        public override void LoadedGame()
        {
            if (QaRunner.Enabled
                && QaRunner.M3LoadRequested
                && QaRunner.IsSandboxSavePath()
                && M3PreparedForReload)
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                runM3Phase2NextUpdate = true;
                return;
            }

            if (!QaRunner.Enabled
                || !QaRunner.LoadRequested
                || !QaRunner.IsSandboxSavePath()
                || !PreparedForReload)
            {
                return;
            }

            if (Find.TickManager != null)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }

            runPhase2NextUpdate = true;
        }

        public override void GameComponentUpdate()
        {
            if (runM33NextUpdate)
            {
                runM33NextUpdate = false;
                QaRunner.BeginM33Probe();
            }

            if (runM3Phase1NextUpdate)
            {
                runM3Phase1NextUpdate = false;
                QaRunner.RunM3Phase1(this);
            }

            if (runM3Phase2NextUpdate)
            {
                runM3Phase2NextUpdate = false;
                QaRunner.RunM3Phase2(this);
            }

            if (runPhase1NextUpdate)
            {
                runPhase1NextUpdate = false;
                QaRunner.RunPhase1(this);
            }

            if (runPhase2NextUpdate)
            {
                runPhase2NextUpdate = false;
                QaRunner.RunPhase2(this);
            }

            QaRunner.UpdateM33();

            QaRunner.UpdateShotSequence();

            if (QaRunner.QuitFrames >= 0)
            {
                QaRunner.QuitFrames--;
                if (QaRunner.QuitFrames < 0)
                {
                    Application.Quit();
                }
            }
        }
    }

    [HarmonyPatch(typeof(Game), "FinalizeInit")]
    internal static class Patch_Game_FinalizeInit
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            if (!QaRunner.Enabled || !QaRunner.IsSandboxSavePath())
            {
                return;
            }

            if (!QaRunner.Quicktest && !QaRunner.LoadRequested)
            {
                return;
            }

            Game game = Current.Game;
            if (game == null)
            {
                return;
            }

            if (game.components == null)
            {
                game.components = new List<GameComponent>();
            }

            if (!game.components.OfType<QaGameComponent>().Any())
            {
                game.components.Add(new QaGameComponent(game));
            }
        }
    }

    [HarmonyPatch(typeof(MainMenuDrawer), "MainMenuOnGUI")]
    internal static class Patch_MainMenu_AutoLoad
    {
        private static bool attempted;

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (!QaRunner.Enabled || !QaRunner.LoadRequested || attempted)
            {
                return;
            }

            if (!QaRunner.IsSandboxSavePath())
            {
                attempted = true;
                QaRunner.Fail("RESULT=FAIL automatic load blocked by sandbox guard");
                if (QaRunner.ExitRequested)
                {
                    Application.Quit();
                }

                return;
            }

            attempted = true;
            if (!QaRunner.CanAutoLoadTestSave())
            {
                QaRunner.Fail("RESULT=FAIL automatic load requires the QA marker and "
                    + QaRunner.ActiveTestSaveName + ".rws");
                if (QaRunner.ExitRequested)
                {
                    Application.Quit();
                }

                return;
            }

            QaRunner.Info("Auto-loading " + QaRunner.ActiveTestSavePath);
            try
            {
                GameDataSaveLoader.LoadGame(QaRunner.ActiveTestSaveName);
            }
            catch (Exception ex)
            {
                QaRunner.Fail("RESULT=FAIL automatic load threw " + ex.GetType().Name + ": " + ex.Message);
                if (QaRunner.ExitRequested)
                {
                    Application.Quit();
                }
            }
        }
    }
}
