using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MindExpansion;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MindExpansion.QA
{
    /// <summary>
    /// M3.3 Core-only observation probe. This is deliberately a separate mode from the older
    /// M3 joy allocation sampler: the old code and its assertions stay unchanged. This probe
    /// records candidate availability, the giver actually selected by the real job giver, the
    /// concrete job's start evidence, and the first terminal JobCondition.
    /// Isolated Core-only entry: -quicktest -me-qa -me-qa-m33 -me-qa-exit with the existing
    /// CoreQA ModsConfig and SandboxSave. Log markers start with "[ME-QA] M33_".
    /// M33 must not be combined with older QA modes; Initialize rejects combinations,
    /// and BeginM33Probe verifies the Harmony observation patches are installed.
    /// </summary>
    public static partial class QaRunner
    {
        public const string SwitchM33 = "-me-qa-m33";

        private const int M33BaselineRounds = 8;
        private const int M33WorkScheduleRounds = 2;
        private const int M33RoundTickCap = 12000;
        private const int M33HeartbeatTickInterval = 1000;
        private const float M33HeartbeatRealSeconds = 30f;

        public static bool M33Requested;

        private static bool m33Active;
        private static bool m33Finished;
        private static Pawn m33Pawn;
        private static JobGiver_GetJoy m33JobGiver;
        private static MethodInfo m33TryGiveJob;
        private static MethodInfo m33JoyGiverAllowed;
        private static M33JobObservation m33Observation;
        private static Job m33CurrentJob;
        private static string m33CurrentCondition = string.Empty;
        private static int m33Round;
        private static int m33RoundStartTick;
        private static M33Counts m33BaselineCounts = new M33Counts();
        private static M33Counts m33WorkCounts = new M33Counts();
        private static TimeAssignmentDef[] m33SavedSchedule = new TimeAssignmentDef[24];
        private static int m33LastHeartbeatTick;
        private static int m33LastHeartbeatLogTick;
        private static float m33LastHeartbeatReal;
        private static int m33PauseRecoveries;
        private static bool m33ScheduleSaved;

        private sealed class M33Counts
        {
            public int Selected;
            public int DriverCreated;
            public int InstalledAfterStart;
            public int Succeeded;
            public int Replaced;
            public int Interrupted;
            public int ForcedInterrupted;
            public int FailedTerminal;
            public int OtherTerminal;
            public int TimedOut;
            public int NoSelection;
            public int StartFailed;
            public int Unobserved;
            public int WorkNotExercised;
        }

        public static void BeginM33Probe()
        {
            m33Active = true;
            m33Finished = false;
            m33Round = 0;
            m33CurrentJob = null;
            m33Observation = null;
            m33BaselineCounts = new M33Counts();
            m33WorkCounts = new M33Counts();
            m33ScheduleSaved = false;
            m33PauseRecoveries = 0;
            m33LastHeartbeatTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            m33LastHeartbeatLogTick = m33LastHeartbeatTick;
            m33LastHeartbeatReal = Time.realtimeSinceStartup;
            Info("M33 begin Core-only joy observation; firstTerminalOnly=true activeInterruptExcluded=true");

            try
            {
                Check(M33HarmonyPatchesInstalled(),
                    "M33 Harmony observation patches installed");
                EnsureNotAsfrLoaded();
                Map map = M3Map();
                Check(map != null, "M33 map exists");
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }

                Pawn anchor = FindTestPawn();
                Check(anchor != null, "M33 quicktest map contains an eligible adult");
                m33Pawn = M3NewAdult(anchor.Position, "m33-joy");
                M3ResetPawn(m33Pawn, 0f, 0f, 0f);
                FillFoodAndRest(m33Pawn);
                StopM33CurrentJob(false);
                if (m33Pawn.needs != null && m33Pawn.needs.joy != null)
                {
                    m33Pawn.needs.joy.CurLevel = 0.20f;
                }

                if (m33Pawn.drafter != null)
                {
                    m33Pawn.drafter.Drafted = false;
                }

                for (int hour = 0; hour < 24; hour++)
                {
                    m33SavedSchedule[hour] = m33Pawn.timetable.GetAssignment(hour);
                }

                m33ScheduleSaved = true;
                for (int hour = 0; hour < 24; hour++)
                {
                    m33Pawn.timetable.SetAssignment(hour, TimeAssignmentDefOf.Anything);
                }
                M3EnsurePersonalBedroom(m33Pawn);
                M3EnsureGatherSpot(m33Pawn);

                m33JobGiver = new JobGiver_GetJoy();
                m33JobGiver.ResolveReferences();
                m33TryGiveJob = typeof(JobGiver_GetJoy).GetMethod(
                    "TryGiveJob",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Check(m33TryGiveJob != null, "M33 JobGiver_GetJoy.TryGiveJob resolves");
                m33JoyGiverAllowed = typeof(JobGiver_GetJoy).GetMethod(
                    "JoyGiverAllowed",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Check(m33JoyGiverAllowed != null, "M33 JobGiver_GetJoy.JoyGiverAllowed resolves");

                Info("M33_CONFIG conditionOrder=baselineWorkSchedule,baseline"
                    + " condition=baseline rounds=" + M33BaselineRounds
                    + " condition=baselineWorkSchedule rounds=" + M33WorkScheduleRounds
                    + " tickCap=" + M33RoundTickCap
                    + " axisFactor=low"
                    + " weightMutation=false toleranceReset=false");
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
                }
            }
            catch (Exception ex)
            {
                FailM33("setup", ex);
            }
        }

        private static bool M33HarmonyPatchesInstalled()
        {
            if (!HarmonyPatched)
            {
                return false;
            }

            try
            {
                MethodInfo target = AccessTools.Method(
                    typeof(JobGiver_GetJoy),
                    "TryGiveJobFromJoyGiverDefDirect");
                if (target == null)
                {
                    return false;
                }

                HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
                if (info == null)
                {
                    return false;
                }

                foreach (string owner in info.Owners)
                {
                    if (owner == "xp.mindexpansion.qa")
                    {
                        return true;
                    }
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static void TickM33()
        {
            if (!m33Active || m33Finished)
            {
                return;
            }

            try
            {
                int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                if (m33CurrentJob != null
                    && now - m33LastHeartbeatTick >= M33HeartbeatTickInterval)
                {
                    M33Heartbeat(now, "tick");
                }

                if (m33CurrentJob == null)
                {
                    int total = M33BaselineRounds + M33WorkScheduleRounds;
                    if (m33Round >= total)
                    {
                        FinishM33Probe();
                        return;
                    }

                    StartM33Round(now);
                    return;
                }

                if (m33Observation != null && m33Observation.HasTerminal)
                {
                    CompleteM33Round(now);
                    return;
                }

                if (m33Pawn == null
                    || m33Pawn.jobs == null
                    || !ReferenceEquals(m33Pawn.jobs.curJob, m33CurrentJob))
                {
                    M33Counts counts = M33CountsFor(m33CurrentCondition);
                    counts.Unobserved++;
                    Info("M33_ROUND cond=" + m33CurrentCondition
                        + " round=" + (m33Round + 1)
                        + " result=unobserved"
                        + " terminal=None"
                        + " terminalSource=no-terminal-before-job-left"
                        + " activeInterruptByProbe=false");
                    M33LogWorkNotExercised("no-terminal-before-job-left");
                    m33Round++;
                    ClearM33CurrentRound();
                    return;
                }

                if (now - m33RoundStartTick >= M33RoundTickCap)
                {
                    M33Counts counts = M33CountsFor(m33CurrentCondition);
                    counts.TimedOut++;
                    Info("M33_ROUND cond=" + m33CurrentCondition
                        + " round=" + (m33Round + 1)
                        + " " + M33RoundIdentityText(m33Observation, m33CurrentJob)
                        + " result=timeout"
                        + " terminal=None"
                        + " terminalSource=probe-tick-cap"
                        + " elapsedTicks=" + (now - m33RoundStartTick)
                        + " timeoutExcludedFromCompletion=true"
                        + " activeInterruptByProbe=true");
                    M33LogWorkNotExercised("timeout-before-terminal");
                    M33JobObservation timedOut = m33Observation;
                    if (timedOut != null)
                    {
                        timedOut.Disarm();
                    }

                    StopM33CurrentJob(true);
                    m33Round++;
                    ClearM33CurrentRound();
                }
            }
            catch (Exception ex)
            {
                FailM33("tick", ex);
            }
        }

        // Frame-driven anti-stall guard (isolated sandbox only). TickM33 cannot run while
        // paused, so the tick cap never fires in that state; GameComponentUpdate still runs
        // per frame. Recover Paused -> Ultrafast and count recoveries. Only the first
        // recovery logs immediately; later counts ride the heartbeat, which requires tick
        // progress, so a frozen tick cannot keep the runner watchdog alive by log spam.
        public static void UpdateM33()
        {
            if (!m33Active || m33Finished || Find.TickManager == null)
            {
                return;
            }

            try
            {
                if (Find.TickManager.CurTimeSpeed == TimeSpeed.Paused)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
                    m33PauseRecoveries++;
                    if (m33PauseRecoveries == 1)
                    {
                        Info("M33_PAUSE_RECOVERY recoveries=" + m33PauseRecoveries
                            + " round=" + (m33Round + 1)
                            + " elapsedTicks=" + M33ElapsedTicks(Find.TickManager.TicksGame)
                            + " was=Paused now=Ultrafast");
                    }
                }

                int now = Find.TickManager.TicksGame;
                if (Time.realtimeSinceStartup - m33LastHeartbeatReal >= M33HeartbeatRealSeconds
                    && now > m33LastHeartbeatLogTick)
                {
                    M33Heartbeat(now, "realtime");
                }
            }
            catch
            {
                // Anti-stall guard must never break the probe; TickM33 owns failure reporting.
            }
        }

        private static int M33ElapsedTicks(int now)
        {
            return m33CurrentJob != null ? now - m33RoundStartTick : 0;
        }

        private static void M33Heartbeat(int now, string source)
        {
            m33LastHeartbeatTick = now;
            m33LastHeartbeatLogTick = now;
            m33LastHeartbeatReal = Time.realtimeSinceStartup;
            Info("M33_HEARTBEAT source=" + source
                + " cond=" + (string.IsNullOrEmpty(m33CurrentCondition) ? "none" : m33CurrentCondition)
                + " round=" + (m33Round + 1)
                + " elapsedTicks=" + M33ElapsedTicks(now)
                + " tick=" + now
                + " paused=" + (Find.TickManager != null
                    && Find.TickManager.CurTimeSpeed == TimeSpeed.Paused ? "true" : "false")
                + " curTimeSpeed=" + (Find.TickManager != null
                    ? Find.TickManager.CurTimeSpeed.ToString() : "no-tickmanager")
                + " pauseRecoveries=" + m33PauseRecoveries);
        }

        private static void StartM33Round(int now)
        {
            // The Work-schedule prerequisite runs first, while tolerance is still low.
            // Counts stay separate and tolerance is never reset to force a selection.
            bool workSchedule = m33Round < M33WorkScheduleRounds;
            m33CurrentCondition = workSchedule ? "baselineWorkSchedule" : "baseline";
            for (int hour = 0; hour < 24; hour++)
            {
                m33Pawn.timetable.SetAssignment(
                    hour,
                    workSchedule ? TimeAssignmentDefOf.Work : TimeAssignmentDefOf.Anything);
            }

            StopM33CurrentJob(false);
            FillFoodAndRest(m33Pawn);
            if (m33Pawn.needs == null || m33Pawn.needs.joy == null)
            {
                throw new Exception("M33 pawn has no joy need");
            }

            // Lowering the need before an opportunity leaves the giver weights untouched and lets
            // a naturally selected job run to its own terminal condition. Tolerance is never reset.
            m33Pawn.needs.joy.CurLevel = 0.20f;
            if (m33Pawn.drafter != null)
            {
                m33Pawn.drafter.Drafted = false;
            }

            m33RoundStartTick = now;
            m33LastHeartbeatTick = now;
            Info("M33_CONTEXT cond=" + m33CurrentCondition
                + " round=" + (m33Round + 1)
                + " subject=" + m33Pawn.thingIDNumber.ToString(CultureInfo.InvariantCulture)
                + " tick=" + now.ToString(CultureInfo.InvariantCulture)
                + " axes=" + M33AxesText()
                + " joy=" + m33Fmt(m33Pawn.needs.joy.CurLevel)
                + " toleranceSocial=" + m33Fmt(m33Pawn.needs.joy.tolerances[JoyKindDefOf.Social])
                + " toleranceMeditative=" + m33Fmt(m33Pawn.needs.joy.tolerances[JoyKindDefOf.Meditative])
                + " schedule=" + M33ScheduleText()
                + " " + M33EnvironmentText());

            M33DumpCandidateCensus(now);

            M33JobObservation observation = new M33JobObservation();
            observation.ArmForSelection(m33Pawn, m33Round + 1);
            m33Observation = observation;
            Job job = null;
            try
            {
                job = m33TryGiveJob.Invoke(m33JobGiver, new object[] { m33Pawn }) as Job;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null
                    ? ex.InnerException
                    : ex;
                observation.Disarm();
                m33Observation = null;
                M33Counts counts = M33CountsFor(m33CurrentCondition);
                counts.NoSelection++;
                Info("M33_ROUND cond=" + m33CurrentCondition
                    + " round=" + (m33Round + 1)
                    + " result=selection_exception"
                    + " error=" + inner.GetType().Name + ":" + inner.Message);
                M33LogWorkNotExercised("selection-exception");
                m33Round++;
                return;
            }

            if (job == null)
            {
                m33Observation.Disarm();
                m33Observation = null;
                M33Counts counts = M33CountsFor(m33CurrentCondition);
                counts.NoSelection++;
                Info("M33_ROUND cond=" + m33CurrentCondition
                    + " round=" + (m33Round + 1)
                    + " selected=false"
                    + " selectionAttempts=" + observation.SelectionAttempts
                    + " lastAttemptedGiver=" + (string.IsNullOrEmpty(observation.LastAttemptedGiver)
                        ? "none"
                        : observation.LastAttemptedGiver)
                    + " result=no_selection"
                    + " terminal=None"
                    + " missingCandidateListed=true");
                M33LogWorkNotExercised("no-selection");
                m33Round++;
                return;
            }

            M33Counts selectedCounts = M33CountsFor(m33CurrentCondition);
            selectedCounts.Selected++;
            bool selectedMatch = ReferenceEquals(job, observation.SelectedJob);
            Info("M33_SELECTED cond=" + m33CurrentCondition
                + " round=" + (m33Round + 1)
                + " selected=true"
                + " selectedGiver=" + (string.IsNullOrEmpty(observation.SelectedGiver)
                    ? "unknown"
                    : observation.SelectedGiver)
                + " selectedJobDef=" + observation.SelectedJobDefName
                + " selectedJobLoadId=" + observation.SelectedJobLoadId.ToString(CultureInfo.InvariantCulture)
                + " identityConsistent=" + M33IdentityConsistent(observation, job)
                + " selectedGiverInstanceMatched=" + (selectedMatch ? "true" : "false")
                + " selectionAttempts=" + observation.SelectionAttempts
                + " targetAValid=" + B33(job.targetA.IsValid)
                + " targetAHasThing=" + B33(job.targetA.HasThing)
                + " reachA=" + M33Reach(m33Pawn, job.targetA)
                + " targetBValid=" + B33(job.targetB.IsValid)
                + " targetBHasThing=" + B33(job.targetB.HasThing)
                + " reachB=" + M33Reach(m33Pawn, job.targetB));

            observation.BeginStart(job);
            m33CurrentJob = job;
            bool startThrew = false;
            try
            {
                m33Pawn.jobs.StartJob(job, JobCondition.InterruptForced);
            }
            catch (Exception ex)
            {
                startThrew = true;
                observation.StartException = ex.GetType().Name + ":" + ex.Message;
            }

            observation.InstalledAfterStart = m33Pawn.jobs != null
                && ReferenceEquals(m33Pawn.jobs.curJob, job);
            if (observation.DriverCreated)
            {
                selectedCounts.DriverCreated++;
            }

            if (observation.InstalledAfterStart)
            {
                selectedCounts.InstalledAfterStart++;
            }

            Info("M33_START cond=" + m33CurrentCondition
                + " round=" + (m33Round + 1)
                + " startInvoked=true"
                + " driverCreated=" + (observation.DriverCreated ? "true" : "false")
                + " installedAfterStart=" + (observation.InstalledAfterStart ? "true" : "false")
                + " sameInstance=" + (observation.InstalledAfterStart ? "true" : "false")
                + " startException=" + (string.IsNullOrEmpty(observation.StartException)
                    ? "none"
                    : observation.StartException));

            if (startThrew)
            {
                if (observation.InstalledAfterStart)
                {
                    observation.Disarm();
                    StopM33CurrentJob(true);
                }

                selectedCounts.StartFailed++;
                Info("M33_ROUND cond=" + m33CurrentCondition
                    + " round=" + (m33Round + 1)
                    + " " + M33RoundIdentityText(observation, m33CurrentJob)
                    + " result=start_exception"
                    + " terminal=None"
                    + " terminalSource=StartJob-threw"
                    + " excludedFromCompletion=true");
                M33LogWorkNotExercised("start-exception");
                m33Round++;
                ClearM33CurrentRound();
                return;
            }

            if (!observation.DriverCreated && !observation.HasTerminal)
            {
                selectedCounts.StartFailed++;
                Info("M33_ROUND cond=" + m33CurrentCondition
                    + " round=" + (m33Round + 1)
                    + " " + M33RoundIdentityText(observation, m33CurrentJob)
                    + " result=not_started"
                    + " terminal=None"
                    + " terminalSource=no-driver-created"
                    + " excludedFromCompletion=true");
                M33LogWorkNotExercised("no-driver-created");
                observation.Disarm();
                m33Round++;
                ClearM33CurrentRound();
            }
        }

        private static void CompleteM33Round(int now)
        {
            M33JobObservation observation = m33Observation;
            M33Counts counts = M33CountsFor(m33CurrentCondition);
            string terminal = observation != null && observation.HasTerminal
                ? observation.Terminal.ToString()
                : "None";
            string resultClass = M33Classify(terminal);
            if (resultClass == "success" && observation != null && observation.ReplacementAttempted)
            {
                counts.Replaced++;
                resultClass = "replaced_not_success";
            }
            else if (resultClass == "success")
            {
                if (observation.DriverCreated)
                {
                    counts.Succeeded++;
                }
                else
                {
                    counts.Unobserved++;
                    resultClass = "unobserved";
                }
            }
            else if (resultClass == "interrupted")
            {
                counts.Interrupted++;
                if (observation != null
                    && observation.HasTerminal
                    && observation.Terminal == JobCondition.InterruptForced)
                {
                    counts.ForcedInterrupted++;
                }
            }
            else if (resultClass == "failure")
            {
                counts.FailedTerminal++;
            }
            else
            {
                counts.OtherTerminal++;
            }

            bool forcedTerminal = observation != null
                && observation.HasTerminal
                && observation.Terminal == JobCondition.InterruptForced;
            if (m33CurrentCondition == "baselineWorkSchedule")
            {
                if (forcedTerminal)
                {
                    Info("M33_WORK_INTERRUPT cond=baselineWorkSchedule"
                        + " round=" + (m33Round + 1)
                        + " status=EXERCISED terminal=InterruptForced"
                        + " countedAsSuccess=false terminalSource="
                        + (string.IsNullOrEmpty(observation.TerminalSource)
                            ? "none"
                            : observation.TerminalSource));
                }
                else
                {
                    M33LogWorkNotExercised("terminal-not-InterruptForced");
                }
            }

            Info("M33_ROUND cond=" + m33CurrentCondition
                + " round=" + (m33Round + 1)
                + " " + M33RoundIdentityText(observation, m33CurrentJob)
                + " result=" + resultClass
                + " terminal=" + terminal
                + " terminalSource=" + (observation != null && !string.IsNullOrEmpty(observation.TerminalSource)
                    ? observation.TerminalSource
                    : "none")
                + " elapsedTicks=" + (now - m33RoundStartTick)
                + " replacementDetected=" + (observation != null && observation.ReplacementAttempted
                    ? "true"
                    : "false")
                + " replacementJobDef=" + (observation != null && !string.IsNullOrEmpty(observation.ReplacementJobDef)
                    ? observation.ReplacementJobDef
                    : "none")
                + " activeInterruptByProbe=false");

            if (observation != null)
            {
                observation.Disarm();
            }

            m33Round++;
            ClearM33CurrentRound();
        }

        private static string M33RoundIdentityText(M33JobObservation observation, Job liveJob)
        {
            if (observation == null)
            {
                return "selectedGiver=none selectedJobDef=none selectedJobLoadId=-1"
                    + " driverCreated=false installedAfterStart=false identityConsistent=na";
            }

            return "selectedGiver=" + (string.IsNullOrEmpty(observation.SelectedGiver)
                    ? "none"
                    : observation.SelectedGiver)
                + " selectedJobDef=" + (string.IsNullOrEmpty(observation.SelectedJobDefName)
                    ? "none"
                    : observation.SelectedJobDefName)
                + " selectedJobLoadId=" + observation.SelectedJobLoadId.ToString(CultureInfo.InvariantCulture)
                + " driverCreated=" + (observation.DriverCreated ? "true" : "false")
                + " installedAfterStart=" + (observation.InstalledAfterStart ? "true" : "false")
                + " identityConsistent=" + M33IdentityConsistent(observation, liveJob);
        }

        private static string M33IdentityConsistent(M33JobObservation observation, Job liveJob)
        {
            if (observation == null || observation.SelectedJob == null)
            {
                return "na";
            }

            bool consistent = ReferenceEquals(observation.SelectedJob, liveJob)
                && liveJob != null
                && liveJob.def != null
                && string.Equals(
                    liveJob.def.defName,
                    observation.SelectedJobDefName,
                    StringComparison.Ordinal)
                && liveJob.loadID == observation.SelectedJobLoadId;
            return consistent ? "true" : "false";
        }

        private static void M33LogWorkNotExercised(string reason)
        {
            if (m33CurrentCondition != "baselineWorkSchedule")
            {
                return;
            }

            M33Counts counts = M33CountsFor("baselineWorkSchedule");
            counts.WorkNotExercised++;
            Info("M33_WORK_INTERRUPT cond=baselineWorkSchedule"
                + " round=" + (m33Round + 1)
                + " status=NOT_EXERCISED reason=" + reason
                + " countedAsForcedInterrupt=false");
        }

        private static string B33(bool value)
        {
            return value ? "true" : "false";
        }

        private static string M33Reach(Pawn pawn, LocalTargetInfo target)
        {
            if (pawn == null || pawn.Map == null || !target.IsValid)
            {
                return "na";
            }

            try
            {
                if (target.HasThing)
                {
                    Thing thing = target.Thing;
                    if (thing == null || !thing.Spawned)
                    {
                        return "missing";
                    }

                    return B33(pawn.CanReach(thing, PathEndMode.Touch, Danger.Deadly));
                }

                IntVec3 cell = target.Cell;
                if (!cell.InBounds(pawn.Map))
                {
                    return "out-of-bounds";
                }

                return B33(pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly));
            }
            catch (Exception ex)
            {
                return "error:" + ex.GetType().Name;
            }
        }

        private static string M33Classify(string terminal)
        {
            if (terminal == JobCondition.Succeeded.ToString())
            {
                return "success";
            }

            if (terminal == JobCondition.InterruptOptional.ToString()
                || terminal == JobCondition.InterruptForced.ToString())
            {
                return "interrupted";
            }

            if (terminal == JobCondition.Incompletable.ToString()
                || terminal == JobCondition.QueuedNoLongerValid.ToString()
                || terminal == JobCondition.Errored.ToString()
                || terminal == JobCondition.ErroredPather.ToString())
            {
                return "failure";
            }

            return "other";
        }

        private static M33Counts M33CountsFor(string condition)
        {
            return condition == "baselineWorkSchedule" ? m33WorkCounts : m33BaselineCounts;
        }

        private static void M33DumpCandidateCensus(int now)
        {
            // Candidate availability is measured separately from the single real weighted choice.
            // The bounded RNG guard restores the caller's state after every per-giver TryGiveJob,
            // so this census neither replaces nor reselects the real giver.
            List<string> filtered = new List<string>();
            List<string> filterNotEvaluated = new List<string>();
            List<string> zeroChance = new List<string>();
            List<string> noJob = new List<string>();
            List<string> errors = new List<string>();
            List<string> effective = new List<string>();
            int effectiveCount = 0;
            int seed = unchecked(0x4D33 + (m33Round + 1) * 7919);
            Rand.PushState(seed);
            try
            {
                List<JoyGiverDef> givers = DefDatabase<JoyGiverDef>.AllDefsListForReading;
                for (int i = 0; i < givers.Count; i++)
                {
                    JoyGiverDef def = givers[i];
                    if (def == null)
                    {
                        continue;
                    }

                    string name = string.IsNullOrEmpty(def.defName) ? "(unnamed)" : def.defName;
                    bool allowed = false;
                    bool bored = false;
                    bool can = false;
                    bool pctPass = false;
                    float chance = 0f;
                    float tolerance = 1f;
                    float toleranceFactor = 1f;
                    float weight = 0f;
                    string jobResult = "not-called";
                    string error = string.Empty;
                    bool passedFilters = false;
                    string filterStatus = "not_evaluated";
                    string firstFailedGate = "none";
                    bool allowedEvaluated = false;
                    bool boredEvaluated = false;
                    bool canEvaluated = false;
                    bool pctEvaluated = false;
                    bool chanceEvaluated = false;
                    bool weightEvaluated = false;
                    bool toleranceEvaluated = false;
                    string pctSeed = (m33Pawn.thingIDNumber ^ 63216713)
                        .ToString(CultureInfo.InvariantCulture);
                    try
                    {
                        allowedEvaluated = true;
                        allowed = (bool)m33JoyGiverAllowed.Invoke(m33JobGiver, new object[] { def });
                        JoyToleranceSet tols = m33Pawn.needs.joy.tolerances;
                        if (!allowed)
                        {
                            filterStatus = "fail";
                            firstFailedGate = "allowed";
                        }
                        else
                        {
                            boredEvaluated = true;
                            bored = def.joyKind == null || tols.BoredOf(def.joyKind);
                            if (bored)
                            {
                                filterStatus = "fail";
                                firstFailedGate = "bored";
                            }
                            else
                            {
                                canEvaluated = true;
                                can = def.Worker != null && def.Worker.CanBeGivenTo(m33Pawn);
                                if (!can)
                                {
                                    filterStatus = "fail";
                                    firstFailedGate = "canBeGivenTo";
                                }
                                else
                                {
                                    pctEvaluated = true;
                                    pctPass = M33PctRollPasses(def, m33Pawn);
                                    if (!pctPass)
                                    {
                                        filterStatus = "fail";
                                        firstFailedGate = "pct_replicated_seed";
                                    }
                                    else
                                    {
                                        filterStatus = "pass";
                                    }
                                }
                            }
                        }

                        passedFilters = filterStatus == "pass";
                        if (passedFilters)
                        {
                            tolerance = def.joyKind != null ? tols[def.joyKind] : 0f;
                            toleranceFactor = Mathf.Max(0.001f, Mathf.Pow(1f - tolerance, 5f));
                            toleranceEvaluated = true;
                            float computedChance = def.Worker.GetChance(m33Pawn);
                            chanceEvaluated = true;
                            chance = computedChance;
                            weight = computedChance * toleranceFactor;
                            weightEvaluated = true;
                            Job candidateJob = def.Worker.TryGiveJob(m33Pawn);
                            jobResult = candidateJob != null && candidateJob.def != null
                                ? "job:" + candidateJob.def.defName
                                : "null";
                        }
                    }
                    catch (Exception ex)
                    {
                        Exception inner = ex is TargetInvocationException && ex.InnerException != null
                            ? ex.InnerException
                            : ex;
                        error = inner.GetType().Name + ":" + inner.Message;
                        jobResult = "error";
                    }

                    bool isEffective = passedFilters
                        && string.IsNullOrEmpty(error)
                        && jobResult.StartsWith("job:", StringComparison.Ordinal)
                        && chance > 0f
                        && MindExpansionRules.IsFinite(chance)
                        && MindExpansionRules.IsFinite(weight);
                    if (isEffective)
                    {
                        effectiveCount++;
                        effective.Add(name);
                    }
                    else if (!string.IsNullOrEmpty(error))
                    {
                        errors.Add(name + ":" + error);
                    }
                    else if (filterStatus == "fail")
                    {
                        filtered.Add(name + ":" + firstFailedGate);
                    }
                    else if (filterStatus == "not_evaluated")
                    {
                        filterNotEvaluated.Add(name + ":" + firstFailedGate);
                    }
                    else if (chance <= 0f || !MindExpansionRules.IsFinite(chance) || !MindExpansionRules.IsFinite(weight))
                    {
                        zeroChance.Add(name);
                    }
                    else
                    {
                        noJob.Add(name + ":" + jobResult);
                    }

                    Info("M33_CANDIDATE cond=" + m33CurrentCondition
                        + " round=" + (m33Round + 1)
                        + " tick=" + now.ToString(CultureInfo.InvariantCulture)
                        + " giver=" + name
                        + " jobDef=" + (def.jobDef != null ? def.jobDef.defName : "none")
                        + " filterStatus=" + filterStatus
                        + " firstFailedGate=" + firstFailedGate
                        + " allowedEvaluated=" + (allowedEvaluated ? "true" : "false")
                        + " allowed=" + (allowed ? "true" : "false")
                        + " boredEvaluated=" + (boredEvaluated ? "true" : "false")
                        + " bored=" + (bored ? "true" : "false")
                        + " canEvaluated=" + (canEvaluated ? "true" : "false")
                        + " canBeGivenTo=" + (can ? "true" : "false")
                        + " pctEvaluated=" + (pctEvaluated ? "true" : "false")
                        + " pctPass=" + (pctPass ? "true" : "false")
                        + " pctGate=replicated-seed"
                        + " pctSeed=" + pctSeed
                        + " chanceEvaluated=" + (chanceEvaluated ? "true" : "false")
                        + " chance=" + (chanceEvaluated ? m33Fmt(chance) : "na")
                        + " tolerance=" + (toleranceEvaluated ? m33Fmt(tolerance) : "na")
                        + " toleranceFactor=" + (toleranceEvaluated ? m33Fmt(toleranceFactor) : "na")
                        + " weightEvaluated=" + (weightEvaluated ? "true" : "false")
                        + " weight=" + (weightEvaluated ? m33Fmt(weight) : "na")
                        + " tryGiveJob=" + jobResult
                        + " effective=" + (isEffective ? "true" : "false")
                        + (error.Length > 0 ? " error=" + error.Replace(' ', '_') : string.Empty));
                }
            }
            finally
            {
                Rand.PopState();
            }

            Info("M33_MISSING cond=" + m33CurrentCondition
                + " round=" + (m33Round + 1)
                + " effective=" + effectiveCount.ToString(CultureInfo.InvariantCulture)
                + " effectiveGivers=" + (effective.Count == 0 ? "none" : string.Join("|", effective.ToArray()))
                + " filtered=" + (filtered.Count == 0 ? "none" : string.Join("|", filtered.ToArray()))
                + " filterNotEvaluated=" + (filterNotEvaluated.Count == 0
                    ? "none"
                    : string.Join("|", filterNotEvaluated.ToArray()))
                + " zeroChance=" + (zeroChance.Count == 0 ? "none" : string.Join("|", zeroChance.ToArray()))
                + " noJob=" + (noJob.Count == 0 ? "none" : string.Join("|", noJob.ToArray()))
                + " errors=" + (errors.Count == 0 ? "none" : string.Join("|", errors.ToArray()))
                + " randStateRestored=true candidateSideEffects=not_checked");
            if (effectiveCount == 0)
            {
                Info("M33_NO_EFFECTIVE_CANDIDATE cond=" + m33CurrentCondition
                    + " round=" + (m33Round + 1)
                    + " missingFiltered=" + (filtered.Count == 0 ? "none" : string.Join("|", filtered.ToArray()))
                    + " missingFilterNotEvaluated=" + (filterNotEvaluated.Count == 0
                        ? "none"
                        : string.Join("|", filterNotEvaluated.ToArray()))
                    + " missingZeroChance=" + (zeroChance.Count == 0 ? "none" : string.Join("|", zeroChance.ToArray()))
                    + " missingNoJob=" + (noJob.Count == 0 ? "none" : string.Join("|", noJob.ToArray()))
                    + " missingErrors=" + (errors.Count == 0 ? "none" : string.Join("|", errors.ToArray())));
            }
        }

        private static bool M33PctRollPasses(JoyGiverDef def, Pawn pawn)
        {
            if (def == null || def.pctPawnsEverDo >= 1f)
            {
                return true;
            }

            Rand.PushState(pawn.thingIDNumber ^ 63216713);
            try
            {
                return Rand.Value < def.pctPawnsEverDo;
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static void StopM33CurrentJob(bool trackAsProbeCleanup)
        {
            if (m33Pawn == null || m33Pawn.jobs == null || m33Pawn.jobs.curJob == null)
            {
                return;
            }

            if (!trackAsProbeCleanup && m33Observation != null)
            {
                m33Observation.Disarm();
            }

            m33Pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
        }

        private static void ClearM33CurrentRound()
        {
            if (m33Observation != null)
            {
                m33Observation.Disarm();
            }

            m33Observation = null;
            m33CurrentJob = null;
            m33CurrentCondition = string.Empty;
        }

        private static string M33EnvironmentText()
        {
            Map map = m33Pawn != null ? m33Pawn.Map : null;
            Room room = m33Pawn != null ? m33Pawn.GetRoom() : null;
            string role = room != null && room.Role != null ? room.Role.defName : "none";
            string weather = map != null && map.weatherManager != null && map.weatherManager.curWeather != null
                ? map.weatherManager.curWeather.defName
                : "none";
            float rain = map != null && map.weatherManager != null ? map.weatherManager.RainRate : -1f;
            return "roomRole=" + role
                + " outdoors=" + (room == null || room.PsychologicallyOutdoors ? "true" : "false")
                + " roofed=" + (m33Pawn != null && m33Pawn.Position.Roofed(m33Pawn.Map) ? "true" : "false")
                + " weather=" + weather
                + " rain=" + m33Fmt(rain)
                + " walkable=" + (m33Pawn != null && m33Pawn.Position.Walkable(m33Pawn.Map) ? "true" : "false");
        }

        private static string M33ScheduleText()
        {
            if (m33Pawn == null || m33Pawn.timetable == null || m33Pawn.timetable.CurrentAssignment == null)
            {
                return "none";
            }

            return m33Pawn.timetable.CurrentAssignment.defName;
        }

        private static string M33AxesText()
        {
            Comp_MindExpansion comp = m33Pawn != null ? m33Pawn.GetComp<Comp_MindExpansion>() : null;
            if (comp == null)
            {
                return "none";
            }

            return m33Fmt(comp.Shame) + "/" + m33Fmt(comp.Corruption) + "/" + m33Fmt(comp.Brainwashing);
        }

        private static string m33Fmt(float value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static void FinishM33Probe()
        {
            if (m33Finished)
            {
                return;
            }

            m33Finished = true;
            m33Active = false;
            RestoreM33Schedule();
            Info("M33_COMPLETION_RULE firstTerminalOnly=true succeededOnly=JobCondition.Succeeded"
                + " activeInterruptSamplesExcluded=true timeoutExcluded=true"
                + " replacementNeverSuccess=true legacyCurJobChangedIsNotCompletion=true");
            Info(M33SummaryText("baseline", m33BaselineCounts));
            Info(M33SummaryText("baselineWorkSchedule", m33WorkCounts));
            string workStatus = m33WorkCounts.ForcedInterrupted > 0
                ? (m33WorkCounts.WorkNotExercised > 0 ? "PARTIAL" : "EXERCISED")
                : "NOT_EXERCISED";
            Info("M33_WORK_INTERRUPT_SUMMARY status=" + workStatus
                + " plannedSamples=" + M33WorkScheduleRounds
                + " exercisedSamples=" + m33WorkCounts.ForcedInterrupted
                + " notExercisedSamples=" + m33WorkCounts.WorkNotExercised
                + " forcedInterruptCountedAsSuccess=false"
                + " noSelectionIsNotForcedInterrupt=true");
            Pass("RESULT=PASS M33-CORE-HARNESS-COMPLETE observationOnly=true outcomeAcceptance=NOT_ASSERTED");
            RequestQuitIfNeeded();
        }

        private static string M33SummaryText(string condition, M33Counts counts)
        {
            int resolved = counts.Succeeded + counts.Interrupted + counts.FailedTerminal;
            string rate = resolved > 0
                ? ((float)counts.Succeeded / (float)resolved).ToString("0.000", CultureInfo.InvariantCulture)
                : "na";
            return "M33_SUMMARY cond=" + condition
                + " selected=" + counts.Selected
                + " driverCreated=" + counts.DriverCreated
                + " installedAfterStart=" + counts.InstalledAfterStart
                + " noSelection=" + counts.NoSelection
                + " startFailed=" + counts.StartFailed
                + " succeeded=" + counts.Succeeded
                + " replacedNotSuccess=" + counts.Replaced
                + " interrupted=" + counts.Interrupted
                + " forcedInterrupted=" + counts.ForcedInterrupted
                + " workNotExercised=" + counts.WorkNotExercised
                + " failed=" + counts.FailedTerminal
                + " otherTerminal=" + counts.OtherTerminal
                + " timeout=" + counts.TimedOut
                + " unobserved=" + counts.Unobserved
                + " resolved=" + resolved
                + " completionAmongResolved=" + rate
                + " timeoutExcluded=" + counts.TimedOut
                + " selectedNotCompletionDenominator=true";
        }

        private static void RestoreM33Schedule()
        {
            if (!m33ScheduleSaved || m33Pawn == null || m33Pawn.timetable == null)
            {
                return;
            }

            try
            {
                for (int hour = 0; hour < 24; hour++)
                {
                    if (m33SavedSchedule[hour] != null)
                    {
                        m33Pawn.timetable.SetAssignment(hour, m33SavedSchedule[hour]);
                    }
                }
            }
            catch
            {
            }

            m33ScheduleSaved = false;
        }

        private static void FailM33(string where, Exception ex)
        {
            if (m33Finished)
            {
                return;
            }

            m33Finished = true;
            m33Active = false;
            RestoreM33Schedule();
            if (m33Observation != null)
            {
                m33Observation.Disarm();
            }

            try
            {
                StopM33CurrentJob(true);
            }
            catch
            {
            }

            Fail("RESULT=FAIL M33-CORE " + where + " " + ex.GetType().Name + ": " + ex.Message
                + "\n" + ex.StackTrace);
            RequestQuitIfNeeded();
        }
    }

    internal sealed class M33JobObservation
    {
        public static M33JobObservation Current;

        public Pawn Pawn;
        public int Round;
        public bool Armed;
        public bool InStart;
        public Job SelectedJob;
        public string SelectedJobDefName = "none";
        public int SelectedJobLoadId = -1;
        public Job Job;
        public string SelectedGiver = string.Empty;
        public string LastAttemptedGiver = string.Empty;
        public int SelectionAttempts;
        public bool ReplacementAttempted;
        public string ReplacementJobDef = string.Empty;
        public bool DriverCreated;
        public bool InstalledAfterStart;
        public bool HasTerminal;
        public JobCondition Terminal;
        public string TerminalSource = string.Empty;
        public string StartException = string.Empty;

        public void ArmForSelection(Pawn pawn, int round)
        {
            Current = this;
            Pawn = pawn;
            Round = round;
            Armed = true;
            InStart = false;
            SelectedJob = null;
            SelectedJobDefName = "none";
            SelectedJobLoadId = -1;
            Job = null;
            SelectedGiver = string.Empty;
            LastAttemptedGiver = string.Empty;
            SelectionAttempts = 0;
            ReplacementAttempted = false;
            ReplacementJobDef = string.Empty;
            DriverCreated = false;
            InstalledAfterStart = false;
            HasTerminal = false;
            Terminal = JobCondition.None;
            TerminalSource = string.Empty;
            StartException = string.Empty;
        }

        public void BeginStart(Job job)
        {
            Job = job;
            InStart = true;
            DriverCreated = false;
            ReplacementAttempted = false;
            ReplacementJobDef = string.Empty;
            HasTerminal = false;
            Terminal = JobCondition.None;
            TerminalSource = string.Empty;
            InstalledAfterStart = false;
        }

        public void OnGiverResult(JoyGiverDef giver, Pawn pawn, Job result)
        {
            if (!Armed || InStart || !ReferenceEquals(pawn, Pawn))
            {
                return;
            }

            SelectionAttempts++;
            LastAttemptedGiver = giver != null && giver.defName != null ? giver.defName : "unknown";
            if (result != null)
            {
                // Capture the identity fields at the giver callback, not later after the
                // job tracker or another worker has had a chance to replace/clear them.
                SelectedGiver = LastAttemptedGiver;
                SelectedJob = result;
                SelectedJobDefName = result.def != null ? result.def.defName : "none";
                SelectedJobLoadId = result.loadID;
            }
        }

        public void OnDriverCreated(Job job, Pawn pawn)
        {
            if (!Armed || !InStart || !ReferenceEquals(job, Job) || !ReferenceEquals(pawn, Pawn))
            {
                return;
            }

            DriverCreated = true;
        }

        public void OnStartJob(Pawn_JobTracker tracker, Job newJob)
        {
            if (!Armed || !InStart || HasTerminal || tracker == null || Pawn == null || newJob == null)
            {
                return;
            }

            Job current = Patch_M33TrackerEnd.CurJobField.GetValue(tracker) as Job;
            if (!ReferenceEquals(tracker, Pawn.jobs)
                || !ReferenceEquals(current, Job)
                || ReferenceEquals(newJob, Job))
            {
                return;
            }

            ReplacementAttempted = true;
            ReplacementJobDef = newJob.def != null ? newJob.def.defName : "unknown";
        }

        public void OnTerminal(Pawn_JobTracker tracker, JobCondition condition, string source)
        {
            if (!Armed || !InStart || HasTerminal || tracker == null || Pawn == null)
            {
                return;
            }

            Job current = Patch_M33TrackerEnd.CurJobField.GetValue(tracker) as Job;
            if (!ReferenceEquals(tracker, Pawn.jobs) || !ReferenceEquals(current, Job))
            {
                return;
            }

            Record(condition, source);
        }

        public void OnCleanup(JobDriver driver, JobCondition condition, string source)
        {
            if (!Armed || !InStart || HasTerminal || driver == null)
            {
                return;
            }

            Job driverJob = Patch_M33Cleanup.JobField.GetValue(driver) as Job;
            if (!ReferenceEquals(driverJob, Job))
            {
                return;
            }

            Record(condition, source);
        }

        private void Record(JobCondition condition, string source)
        {
            Terminal = condition;
            TerminalSource = source;
            HasTerminal = true;
        }

        public void Disarm()
        {
            Armed = false;
            InStart = false;
            if (ReferenceEquals(Current, this))
            {
                Current = null;
            }
        }
    }

    [HarmonyPatch(typeof(JobGiver_GetJoy), "TryGiveJobFromJoyGiverDefDirect")]
    internal static class Patch_M33JoyGiverSelection
    {
        [HarmonyPostfix]
        private static void Postfix(JoyGiverDef def, Pawn pawn, Job __result)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnGiverResult(def, pawn, __result);
            }
        }
    }

    [HarmonyPatch(typeof(Job), nameof(Job.MakeDriver))]
    internal static class Patch_M33JobDriverCreated
    {
        [HarmonyPostfix]
        private static void Postfix(Job __instance, Pawn driverPawn)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnDriverCreated(__instance, driverPawn);
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.EndCurrentJob))]
    internal static class Patch_M33TrackerEnd
    {
        internal static readonly FieldInfo CurJobField = AccessTools.Field(typeof(Pawn_JobTracker), "curJob");

        [HarmonyPrefix]
        private static void Prefix(Pawn_JobTracker __instance, JobCondition condition)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnTerminal(__instance, condition, "Pawn_JobTracker.EndCurrentJob");
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
    internal static class Patch_M33JobStart
    {
        [HarmonyPrefix]
        private static void Prefix(Pawn_JobTracker __instance, Job newJob)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnStartJob(__instance, newJob);
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), "CleanupCurrentJob")]
    internal static class Patch_M33TrackerCleanup
    {
        [HarmonyPrefix]
        private static void Prefix(Pawn_JobTracker __instance, JobCondition condition)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnTerminal(__instance, condition, "Pawn_JobTracker.CleanupCurrentJob");
            }
        }
    }

    [HarmonyPatch(typeof(JobDriver), nameof(JobDriver.Cleanup))]
    internal static class Patch_M33Cleanup
    {
        internal static readonly FieldInfo JobField = AccessTools.Field(typeof(JobDriver), "job");

        [HarmonyPrefix]
        private static void Prefix(JobDriver __instance, JobCondition condition)
        {
            M33JobObservation observation = M33JobObservation.Current;
            if (observation != null)
            {
                observation.OnCleanup(__instance, condition, "JobDriver.Cleanup");
            }
        }
    }
}
