using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using MindExpansion;
using MindExpansion.Bridge;
using RimWorld;
using Verse;

namespace MindExpansion.QA
{
    [StaticConstructorOnStartup]
    internal static class Stage1CoreVerifyBootstrap
    {
        internal static readonly string Mode;
        internal static readonly string OutDir;
        private static bool patched;

        static Stage1CoreVerifyBootstrap()
        {
            Mode = Environment.GetEnvironmentVariable("ME_CLOSEOUT_STAGE1") ?? string.Empty;
            OutDir = Environment.GetEnvironmentVariable("ME_CLOSEOUT_STAGE1_OUT") ?? string.Empty;
            if (string.IsNullOrEmpty(Mode))
            {
                return;
            }

            if (!patched && string.Equals(Mode, "LOAD", StringComparison.OrdinalIgnoreCase))
            {
                patched = true;
                try
                {
                    var h = new Harmony("xp.mindexpansion.qa.stage1");
                    MethodInfo target = AccessTools.Method(typeof(MainMenuDrawer), nameof(MainMenuDrawer.MainMenuOnGUI));
                    MethodInfo postfix = AccessTools.Method(typeof(Stage1MainMenuAutoLoadPatch), nameof(Stage1MainMenuAutoLoadPatch.Postfix));
                    if (target != null && postfix != null)
                    {
                        h.Patch(target, postfix: new HarmonyMethod(postfix));
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("[STAGE1-CORE] Failed to patch MainMenuOnGUI: " + ex);
                }
            }
        }
    }

    internal static class Stage1MainMenuAutoLoadPatch
    {
        private static bool attempted;

        internal static void Postfix()
        {
            if (attempted || !string.Equals(Stage1CoreVerifyBootstrap.Mode, "LOAD", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            attempted = true;
            Log.Message("[STAGE1-CORE] Auto-loading Stage1_CoreVerify...");
            try
            {
                GameDataSaveLoader.LoadGame("Stage1_CoreVerify");
            }
            catch (Exception ex)
            {
                Log.Error("[STAGE1-CORE] LoadGame threw: " + ex);
                Root.Shutdown();
            }
        }
    }

    public class GameComponent_Stage1CoreVerify : GameComponent
    {
        private bool finished;
        private bool saveTriggered;
        private int ticks;
        private int postSaveTicks;
        private int passed;
        private int failed;
        private readonly List<string> lines = new List<string>();

        public GameComponent_Stage1CoreVerify(Game game)
        {
        }

        public override void GameComponentTick()
        {
            string mode = Stage1CoreVerifyBootstrap.Mode;
            if (finished || string.IsNullOrEmpty(mode))
            {
                return;
            }

            if (Find.CurrentMap == null)
            {
                return;
            }

            if (saveTriggered)
            {
                postSaveTicks++;
                if (postSaveTicks >= 30)
                {
                    Finish(mode);
                }
                return;
            }

            ticks++;
            if (ticks < 60)
            {
                return;
            }

            try
            {
                LogLine("START mode=" + mode);
                LogAssemblyInfo("MindExpansion.Core", typeof(MindExpansionMod).Assembly);
                LogAssemblyInfo("0Harmony", typeof(Harmony).Assembly);

                bool rjwLoaded = RjwBridge.IsRjwLoaded();
                bool rjwAvail = RjwBridge.IsAvailable;
                bool rjwInstalled = RjwBridge.IsInstalled;
                bool settingOn = MindExpansionMod.Settings != null && MindExpansionMod.Settings.EnableRjwBridge;
                string statusKey = RjwBridge.StatusReasonKey;

                Check("No-RJW: IsRjwLoaded is false", !rjwLoaded);
                Check("No-RJW: IsAvailable is false", !rjwAvail);
                Check("No-RJW: IsInstalled is false", !rjwInstalled);
                Check("Old switch ON: EnableRjwBridge is true", settingOn);
                Check("StatusReasonKey is NotLoaded", statusKey == "ME_Settings_RjwStatus_NotLoaded", statusKey);

                if (string.Equals(mode, "SAVE", StringComparison.OrdinalIgnoreCase))
                {
                    RunSavePass();
                    saveTriggered = true;
                    postSaveTicks = 0;
                    return;
                }

                if (string.Equals(mode, "LOAD", StringComparison.OrdinalIgnoreCase))
                {
                    RunLoadPass();
                    Finish(mode);
                }
            }
            catch (Exception ex)
            {
                Check("Unhandled exception in Stage1CoreVerify", false, ex.GetType().Name + ": " + ex.Message);
                Finish(mode);
            }
        }

        private void RunSavePass()
        {
            Map map = Find.CurrentMap;
            Pawn target = null;
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
            {
                if (p != null && MindExpansionEligibility.IsEligibleAdult(p) && p.GetComp<Comp_MindExpansion>() != null)
                {
                    target = p;
                    break;
                }
            }

            if (target == null)
            {
                target = PawnGenerator.GeneratePawn(new PawnGenerationRequest(
                    PawnKindDefOf.Colonist,
                    Faction.OfPlayer,
                    PawnGenerationContext.NonPlayer,
                    -1,
                    forceGenerateNewPawn: true,
                    allowDead: false,
                    allowDowned: false,
                    canGeneratePawnRelations: false,
                    fixedBiologicalAge: 28f,
                    fixedChronologicalAge: 28f));
                GenSpawn.Spawn(target, map.Center, map);
            }

            Comp_MindExpansion comp = target.GetComp<Comp_MindExpansion>();
            Check("Target adult colonist has Comp_MindExpansion", comp != null, target.ThingID);
            if (comp != null)
            {
                float beforeShame = comp.Shame;
                float beforeCorr = comp.Corruption;
                float beforeBrain = comp.Brainwashing;
                var req = new MindExpansionExperienceRequest
                {
                    SourceId = "closeout.stage1.general",
                    ExperienceKind = MindExpansionExperienceKind.SoloIntimate,
                    Intensity = 0.5f,
                    IsPublicOrWitnessed = false,
                    DedupeKey = "stage1|" + target.thingIDNumber,
                    ReasonKey = "ME_Reason_RjwSolo"
                };
                MindExpansionApi.RecordExperience(target, req);
                float afterShame = comp.Shame;
                float afterCorr = comp.Corruption;
                float afterBrain = comp.Brainwashing;
                LogLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "STATE_BEFORE_SAVE pawn={0} shame={1:F4}->{2:F4} corr={3:F4}->{4:F4} brain={5:F4}->{6:F4}",
                    target.ThingID, beforeShame, afterShame, beforeCorr, afterCorr, beforeBrain, afterBrain));
                Check("General mental state recorded cleanly without RJW",
                    afterShame >= beforeShame && afterCorr >= beforeCorr && afterBrain >= beforeBrain);

                if (!string.IsNullOrEmpty(Stage1CoreVerifyBootstrap.OutDir))
                {
                    Directory.CreateDirectory(Stage1CoreVerifyBootstrap.OutDir);
                    File.WriteAllText(
                        Path.Combine(Stage1CoreVerifyBootstrap.OutDir, "Stage1_Expected.txt"),
                        string.Format(CultureInfo.InvariantCulture, "{0}|{1:R}|{2:R}|{3:R}",
                            target.ThingID, afterShame, afterCorr, afterBrain),
                        Encoding.UTF8);
                }
            }

            GameDataSaveLoader.SaveGame("Stage1_CoreVerify");
            LogLine("SAVE_TRIGGERED Stage1_CoreVerify");
        }

        private void RunLoadPass()
        {
            string expectedPath = Path.Combine(Stage1CoreVerifyBootstrap.OutDir, "Stage1_Expected.txt");
            Check("Expected state file exists from SAVE pass", File.Exists(expectedPath), expectedPath);
            if (!File.Exists(expectedPath))
            {
                return;
            }

            string[] parts = File.ReadAllText(expectedPath, Encoding.UTF8).Trim().Split('|');
            string pawnId = parts[0];
            float expShame = float.Parse(parts[1], CultureInfo.InvariantCulture);
            float expCorr = float.Parse(parts[2], CultureInfo.InvariantCulture);
            float expBrain = float.Parse(parts[3], CultureInfo.InvariantCulture);

            Pawn found = null;
            foreach (Pawn p in Find.CurrentMap.mapPawns.AllPawnsSpawned)
            {
                if (p != null && string.Equals(p.ThingID, pawnId, StringComparison.Ordinal))
                {
                    found = p;
                    break;
                }
            }

            Check("Cold-loaded save preserves exact colonist ThingID", found != null, pawnId);
            if (found != null)
            {
                Comp_MindExpansion comp = found.GetComp<Comp_MindExpansion>();
                Check("Cold-loaded colonist retains Comp_MindExpansion", comp != null);
                if (comp != null)
                {
                    bool match = Math.Abs(comp.Shame - expShame) < 0.001f
                        && Math.Abs(comp.Corruption - expCorr) < 0.001f
                        && Math.Abs(comp.Brainwashing - expBrain) < 0.001f;
                    Check("General mental state matches across save/reload",
                        match,
                        string.Format(CultureInfo.InvariantCulture,
                            "shame={0:F4}/{1:F4} corr={2:F4}/{3:F4} brain={4:F4}/{5:F4}",
                            comp.Shame, expShame, comp.Corruption, expCorr, comp.Brainwashing, expBrain));
                }
            }
        }

        private void LogAssemblyInfo(string label, Assembly asm)
        {
            if (asm == null)
            {
                LogLine("ASM " + label + " = NULL");
                return;
            }

            string loc = string.Empty;
            string sha = "N/A";
            try
            {
                loc = asm.Location ?? string.Empty;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
                {
                    using (var sha256 = SHA256.Create())
                    using (var fs = File.OpenRead(loc))
                    {
                        byte[] hash = sha256.ComputeHash(fs);
                        var sb = new StringBuilder(hash.Length * 2);
                        for (int i = 0; i < hash.Length; i++)
                        {
                            sb.Append(hash[i].ToString("X2", CultureInfo.InvariantCulture));
                        }
                        sha = sb.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                sha = "ERR:" + ex.GetType().Name;
            }

            LogLine(string.Format(
                CultureInfo.InvariantCulture,
                "ASM {0} | version={1} | sha256={2} | path={3}",
                label, asm.GetName().Version, sha, loc));
        }

        private void Check(string name, bool cond, string detail = "")
        {
            if (cond)
            {
                passed++;
                LogLine("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
            else
            {
                failed++;
                LogLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
        }

        private void LogLine(string text)
        {
            string msg = "[STAGE1-CORE] " + text;
            lines.Add(msg);
            Log.Message(msg);
        }

        private void Finish(string mode)
        {
            finished = true;
            LogLine(string.Format(
                CultureInfo.InvariantCulture,
                "SUMMARY mode={0} passed={1} failed={2} overall={3}",
                mode, passed, failed, failed == 0 ? "PASS" : "FAIL"));

            if (!string.IsNullOrEmpty(Stage1CoreVerifyBootstrap.OutDir))
            {
                try
                {
                    Directory.CreateDirectory(Stage1CoreVerifyBootstrap.OutDir);
                    File.WriteAllLines(
                        Path.Combine(Stage1CoreVerifyBootstrap.OutDir, "Stage1_" + mode + "_Result.txt"),
                        lines,
                        Encoding.UTF8);
                }
                catch { }
            }

            Root.Shutdown();
        }
    }
}
