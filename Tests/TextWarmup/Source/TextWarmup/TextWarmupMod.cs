using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace XP.TextWarmup
{
    internal static class WarmupState
    {
        public static readonly ManualResetEventSlim Completed = new ManualResetEventSlim(false);
        public static int Handled;
        public static int MainThreadId = -1;
        public static float LineHeight;
        public static bool Succeeded;
    }

    public class TextWarmupMod : Mod
    {
        private const string HarmonyId = "xp.mindexpansion.textwarmup";
        private const string Flag = "-me-warmup";

        public TextWarmupMod(ModContentPack content) : base(content)
        {
            string[] args = Environment.GetCommandLineArgs();
            if (!HasArg(args, Flag) || !IsSandboxSavePath())
            {
                return;
            }

            int constructorThreadId = Thread.CurrentThread.ManagedThreadId;
            Harmony harmony = new Harmony(HarmonyId);
            Stopwatch stopwatch = Stopwatch.StartNew();
            try
            {
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                Log.Message("[ME-WARM] armed; constructorThread=" + constructorThreadId
                    + " save=" + GenFilePaths.SaveDataFolderPath
                    + "; waiting up to 5000ms for main-thread font initialization");

                bool completed = WarmupState.Completed.Wait(5000);
                stopwatch.Stop();
                bool constructorWasMainThread = constructorThreadId == WarmupState.MainThreadId;

                if (completed && WarmupState.Succeeded)
                {
                    Log.Message("[ME-WARM] completed=true; waitedMs=" + stopwatch.ElapsedMilliseconds
                        + "; constructorThread=" + constructorThreadId
                        + "; mainThread=" + WarmupState.MainThreadId
                        + "; constructorWasMainThread=" + constructorWasMainThread
                        + "; lineHeight=" + WarmupState.LineHeight
                        + "; warmed=true");
                }
                else if (completed)
                {
                    Log.Error("[ME-WARM] completed=true; waitedMs=" + stopwatch.ElapsedMilliseconds
                        + "; constructorThread=" + constructorThreadId
                        + "; mainThread=" + WarmupState.MainThreadId
                        + "; constructorWasMainThread=" + constructorWasMainThread
                        + "; lineHeight=" + WarmupState.LineHeight
                        + "; warmed=false");
                }
                else
                {
                    Log.Error("[ME-WARM] completed=false; waitedMs=" + stopwatch.ElapsedMilliseconds
                        + "; constructorThread=" + constructorThreadId
                        + "; mainThread=" + WarmupState.MainThreadId
                        + "; constructorWasMainThread=" + constructorWasMainThread
                        + "; warmed=false; timed out after 5000ms");
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                Log.Error("[ME-WARM] failed after " + stopwatch.ElapsedMilliseconds + "ms: " + ex);
            }
            finally
            {
                try
                {
                    harmony.UnpatchAll(HarmonyId);
                }
                catch (Exception ex)
                {
                    Log.Warning("[ME-WARM] temporary patch cleanup failed: " + ex.Message);
                }
            }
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

        private static bool IsSandboxSavePath()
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
    }

    [HarmonyPatch(typeof(LongEventHandler), "LongEventsOnGUI")]
    internal static class LongEventsUpdateWarmupPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            if (Interlocked.Exchange(ref WarmupState.Handled, 1) != 0)
            {
                return;
            }

            int threadId = Thread.CurrentThread.ManagedThreadId;
            try
            {
                WarmupState.LineHeight = Text.LineHeight;
                WarmupState.MainThreadId = threadId;
                WarmupState.Succeeded = true;
                WarmupState.Completed.Set();
                Log.Message("[ME-WARM] main-thread font warmup completed; thread=" + threadId
                    + "; lineHeight=" + WarmupState.LineHeight);
            }
            catch (Exception ex)
            {
                WarmupState.MainThreadId = threadId;
                WarmupState.Succeeded = false;
                WarmupState.Completed.Set();
                Log.Error("[ME-WARM] main-thread font warmup failed; thread=" + threadId + ": " + ex);
            }
        }
    }
}
