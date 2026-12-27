using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MindExpansion
{
    public class Hediff_CultivationSediment : HediffWithComps
    {
        private int cachedTier = -1;
        private HediffStage cachedStage;

        private Comp_MindExpansion Comp
        {
            get { return pawn != null ? pawn.GetComp<Comp_MindExpansion>() : null; }
        }

        public override bool ShouldRemove
        {
            get
            {
                Comp_MindExpansion comp = Comp;
                if (comp == null) return true;
                // R3 Issue #2: preserve legacy sediment hediff read-only while migration is held/dormant.
                if (comp.IsCultivationLegacyDormant) return false;
                return comp.CultivationSediment < MindExpansionCultivationTuning.Tier1;
            }
        }

        public override string LabelInBrackets
        {
            get
            {
                Comp_MindExpansion comp = Comp;
                if (comp != null && comp.IsCultivationLegacyDormant)
                {
                    return MindExpansionText.T("ME_R1_Sediment_LegacyHeld");
                }
                int tier = comp != null ? Mathf.Clamp(comp.CultivationTier, 1, 4) : 1;
                return MindExpansionText.T("ME_R1_Sediment_Tier" + tier);
            }
        }

        public override string TipStringExtra
        {
            get
            {
                Comp_MindExpansion comp = Comp;
                if (comp == null) return base.TipStringExtra;
                if (comp.IsCultivationLegacyDormant)
                {
                    return MindExpansionText.T(
                        "ME_R1_Sediment_LegacyHeldTip",
                        (Severity * 100f).ToString("F1")).ToString();
                }
                int tier = Mathf.Clamp(comp.CultivationTier, 1, 4);
                return MindExpansionText.T(
                    "ME_R1_Sediment_Tip",
                    comp.CultivationSediment.ToString("F1"),
                    comp.FloatingCultivation.ToString("F1"),
                    MindExpansionCultivationTuning.TierQualityChance[tier].ToStringPercent("F0"),
                    MindExpansionCultivationTuning.TierSocialWeight[tier].ToStringPercent("F0")).ToString();
            }
        }

        public override HediffStage CurStage
        {
            get
            {
                Comp_MindExpansion comp = Comp;
                if (comp == null || comp.IsCultivationLegacyDormant) return null;
                int tier = comp.CultivationTier;
                if (tier <= 0) return null;
                if (cachedStage != null && cachedTier == tier) return cachedStage;
                cachedTier = tier;
                HediffStage stage = new HediffStage();
                stage.statFactors = new List<StatModifier>();
                StatDef joyFall = DefDatabase<StatDef>.GetNamedSilentFail("JoyFallRateFactor");
                if (joyFall != null)
                {
                    stage.statFactors.Add(new StatModifier
                    {
                        stat = joyFall,
                        value = MindExpansionCultivationTuning.TierJoyFall[tier]
                    });
                }
                // D6 candidate: tier 65 is the first point where work speed is modified.
                if (MindExpansionCultivationTuning.TierWorkSpeed[tier] != 1f)
                {
                    stage.statFactors.Add(new StatModifier
                    {
                        stat = StatDefOf.WorkSpeedGlobal,
                        value = MindExpansionCultivationTuning.TierWorkSpeed[tier]
                    });
                }
                cachedStage = stage;
                return cachedStage;
            }
        }
    }

    public class Hediff_CultivationInductionEcho : HediffWithComps
    {
    }

    /// <summary>
    /// Timed influence entry. Its remaining disappearance timer runs even while deep-only
    /// effects are temporarily paused below sediment 65.
    /// </summary>
    public class Hediff_BrainwashInfluence : HediffWithComps
    {
        public override HediffStage CurStage
        {
            get
            {
                Comp_MindExpansion comp = pawn != null ? pawn.GetComp<Comp_MindExpansion>() : null;
                if (comp == null || def == null
                    || !MindExpansionCultivationTuning.AllowsInfluenceEffect(def.defName, comp.CultivationSediment))
                {
                    return null;
                }
                return base.CurStage;
            }
        }
    }

    public class ThoughtWorker_CultivationInductionMood : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.health == null) return ThoughtState.Inactive;
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible) return ThoughtState.Inactive;
            HediffDef echoDef = DefDatabase<HediffDef>.GetNamedSilentFail("ME_Erosion_InductionEcho");
            if (echoDef == null || !pawn.health.hediffSet.HasHediff(echoDef, false)) return ThoughtState.Inactive;
            bool isSootheWave;
            PsychicDroneLevel droneLevel;
            bool inEmanator;
            bool overclocked;
            if (!comp.TryGetActivePsychicContext(out isSootheWave, out droneLevel, out inEmanator, out overclocked))
            {
                return ThoughtState.Inactive;
            }
            if (droneLevel != PsychicDroneLevel.None)
            {
                switch (droneLevel)
                {
                    case PsychicDroneLevel.BadLow: return ThoughtState.ActiveAtStage(1);
                    case PsychicDroneLevel.BadMedium: return ThoughtState.ActiveAtStage(2);
                    case PsychicDroneLevel.BadHigh: return ThoughtState.ActiveAtStage(3);
                    case PsychicDroneLevel.BadExtreme: return ThoughtState.ActiveAtStage(4);
                }
            }
            if (isSootheWave) return ThoughtState.ActiveAtStage(0);
            if (inEmanator) return ThoughtState.ActiveAtStage(5);
            return ThoughtState.Inactive;
        }
    }

    public class ThoughtWorker_CultivationOverclockMood : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn pawn)
        {
            if (pawn == null || pawn.Dead) return ThoughtState.Inactive;
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible) return ThoughtState.Inactive;
            bool isSootheWave;
            PsychicDroneLevel droneLevel;
            bool inEmanator;
            bool overclocked;
            comp.TryGetActivePsychicContext(out isSootheWave, out droneLevel, out inEmanator, out overclocked);
            return inEmanator && overclocked ? ThoughtState.ActiveAtStage(0) : ThoughtState.Inactive;
        }
    }

    public class ThoughtWorker_CultivationAttachmentMood : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn pawn)
        {
            if (pawn == null || pawn.Dead) return ThoughtState.Inactive;
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            if (comp == null || !comp.IsEligible) return ThoughtState.Inactive;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int stage = comp.GetAttachmentMoodStage(now);
            return stage >= 0 ? ThoughtState.ActiveAtStage(stage) : ThoughtState.Inactive;
        }
    }

    public class CompProperties_EmanatorCultivation : CompProperties
    {
        public CompProperties_EmanatorCultivation()
        {
            compClass = typeof(Comp_EmanatorCultivation);
        }
    }

    public class Comp_EmanatorCultivation : ThingComp
    {
        private bool overclocked;

        public bool Overclocked
        {
            get { return overclocked; }
            set
            {
                overclocked = value;
                SyncPowerDraw();
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            SyncPowerDraw();
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref overclocked, "ME_R1_EmanatorOverclocked", false);
        }

        // Neon-R2 (QA-05 fix, Author: Neon): PsychicEmanator uses TickerType.Normal, so CompTickRare
        // never runs in vanilla RimWorld. Sync immediately on PowerTurnedOn/FlickedOn plus a light CompTick guard.
        public override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (signal == "PowerTurnedOn" || signal == "FlickedOn")
            {
                SyncPowerDraw();
            }
        }

        public override void CompTick()
        {
            base.CompTick();
            if (parent != null && parent.IsHashIntervalTick(60))
            {
                SyncPowerDraw();
            }
        }

        public override void CompTickRare()
        {
            base.CompTickRare();
            SyncPowerDraw();
        }

        /// <summary>One-time receive from new Erosion's interpretation of ME_Ero_EmanatorOverclock.</summary>
        public void AdoptLegacyOverclock(bool legacyOverclocked)
        {
            overclocked = legacyOverclocked;
            SyncPowerDraw();
        }

        public void SyncPowerDraw()
        {
            if (parent == null) return;
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            if (power == null || !power.PowerOn) return;
            float desired = overclocked
                ? MindExpansionCultivationTuning.EmanatorPowerOverclock
                : MindExpansionCultivationTuning.EmanatorPowerNormal;
            if (Mathf.Abs(power.PowerOutput - desired) > 1f) power.PowerOutput = desired;
        }

        public int DispatchTargetedInduction(Pawn operatorPawn, string actionId)
        {
            if (parent == null || !parent.Spawned || parent.Map == null || string.IsNullOrEmpty(actionId)) return 0;
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) return 0;
            float radiusSquared = MindExpansionCultivationTuning.EmanatorRadius
                * MindExpansionCultivationTuning.EmanatorRadius;
            List<Pawn> pawns = parent.Map.mapPawns.FreeColonistsSpawned;
            int count = 0;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn target = pawns[i];
                if (target == null || ReferenceEquals(target, operatorPawn)) continue;
                if (!MindExpansionApi.IsEligible(target)) continue;
                if (target.Position.DistanceToSquared(parent.Position) > radiusSquared) continue;
                MindExpansionCultivationReceipt receipt = MindExpansionApi.RequestDeviceTuning(
                    operatorPawn,
                    target,
                    parent,
                    actionId + "|t" + target.thingIDNumber);
                if (receipt.Applied && receipt.Effective) count++;
            }
            return count;
        }

        public override string CompInspectStringExtra()
        {
            string mode = overclocked
                ? MindExpansionText.T("ME_R1_Emanator_ModeOverclock")
                : MindExpansionText.T("ME_R1_Emanator_ModeNormal");
            return MindExpansionText.T("ME_R1_Emanator_Inspect", mode);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Command_Toggle toggle = new Command_Toggle();
            toggle.defaultLabel = MindExpansionText.T("ME_R1_Emanator_Overclock");
            toggle.defaultDesc = MindExpansionText.T("ME_R1_Emanator_OverclockDesc");
            toggle.icon = TexCommand.DesirePower;
            toggle.isActive = delegate { return overclocked; };
            toggle.toggleAction = delegate { Overclocked = !overclocked; };
            yield return toggle;
        }
    }

    public class CompProperties_BiosculpterClearSediment : CompProperties_BiosculpterPod_BaseCycle
    {
        public float sedimentToClear = MindExpansionCultivationTuning.BiosculpterClear;

        public CompProperties_BiosculpterClearSediment()
        {
            compClass = typeof(CompBiosculpterPod_ClearSedimentCycle);
        }
    }

    public class CompBiosculpterPod_ClearSedimentCycle : CompBiosculpterPod_Cycle
    {
        public override void CycleCompleted(Pawn pawn)
        {
            if (pawn == null) return;
            CompProperties_BiosculpterClearSediment properties = props as CompProperties_BiosculpterClearSediment;
            float amount = properties != null ? properties.sedimentToClear : MindExpansionCultivationTuning.BiosculpterClear;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            MindExpansionCultivationReceipt receipt = MindExpansionApi.RequestClearSediment(
                pawn,
                new MindExpansionClearSedimentRequest
                {
                    ActionId = "core.biosculpter|" + pawn.thingIDNumber + "|" + now,
                    SourceId = "core.biosculpter",
                    Amount = amount,
                    AllowWhilePassiveFrozen = true
                });
            if (receipt.Applied && -receipt.AppliedSediment > 0.0001f)
            {
                Messages.Message(
                    "ME_R1_Msg_BiosculpterCleared".Translate(
                        pawn.LabelShortCap,
                        (-receipt.AppliedSediment).ToString("F1")).ToString(),
                    pawn,
                    MessageTypeDefOf.PositiveEvent,
                    false);
            }
        }
    }

    public class Recipe_CognitiveDebridement : Recipe_Surgery
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null)
        {
            Pawn pawn = thing as Pawn;
            if (pawn == null) return false;
            Comp_MindExpansion comp = pawn.GetComp<Comp_MindExpansion>();
            return comp != null && comp.IsEligible
                && comp.CultivationSediment >= MindExpansionCultivationTuning.ClearingMinimumForSurgery;
        }

        public override void ApplyOnPawn(Pawn pawn, BodyPartRecord part, Pawn billDoer, List<Thing> ingredients, Bill bill)
        {
            if (pawn == null) return;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            string billId = bill != null ? bill.GetUniqueLoadID() : ("tick" + now);
            MindExpansionCultivationReceipt receipt = MindExpansionApi.RequestClearSediment(
                pawn,
                new MindExpansionClearSedimentRequest
                {
                    ActionId = "core.debridement|" + pawn.thingIDNumber + "|" + billId,
                    SourceId = "core.debridement",
                    Amount = MindExpansionCultivationTuning.SurgeryClear
                });
            if (receipt.Applied && receipt.Code == MindExpansionCultivationCode.Applied)
            {
                HediffDef recoveryDef = DefDatabase<HediffDef>.GetNamedSilentFail("ME_Erosion_DebridementRecovery");
                if (recoveryDef != null && pawn.health != null) pawn.health.AddHediff(recoveryDef);
                Messages.Message(
                    "ME_R1_Msg_DebridementCleared".Translate(
                        pawn.LabelShortCap,
                        (-receipt.AppliedSediment).ToString("F1")).ToString(),
                    pawn,
                    MessageTypeDefOf.PositiveEvent,
                    false);
            }
        }
    }

    public class JobDriver_SoothePawn : JobDriver
    {
        private const int WorkTicks = 240;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(TargetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil talk = Toils_General.Wait(WorkTicks, TargetIndex.A);
            talk.WithProgressBarToilDelay(TargetIndex.A);
            talk.tickAction = delegate
            {
                if (pawn.skills != null) pawn.skills.Learn(SkillDefOf.Social, 0.10f, false);
            };
            yield return talk;
            Toil done = new Toil();
            done.defaultCompleteMode = ToilCompleteMode.Instant;
            done.initAction = delegate
            {
                Pawn target = TargetThingA as Pawn;
                MindExpansionCultivationReceipt receipt = MindExpansionApi.RequestIntervention(
                    pawn,
                    target,
                    new MindExpansionInterventionRequest
                    {
                        Kind = MindExpansionInterventionKind.Soothe,
                        ActionId = "core.soothe|" + (target != null ? target.thingIDNumber : 0) + "|job" + job.loadID
                    });
                if (receipt.Applied && target != null)
                {
                    Messages.Message(
                        "ME_R1_Msg_SootheDone".Translate(
                            pawn.LabelShortCap,
                            target.LabelShortCap,
                            (-receipt.AppliedFloating).ToString("F1"),
                            receipt.SocialEffectiveness.ToStringPercent("F0")).ToString(),
                        target,
                        MessageTypeDefOf.PositiveEvent,
                        false);
                }
            };
            yield return done;
        }
    }

    public class JobDriver_InducePawn : JobDriver
    {
        private const int WorkTicks = 240;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(TargetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil talk = Toils_General.Wait(WorkTicks, TargetIndex.A);
            talk.WithProgressBarToilDelay(TargetIndex.A);
            talk.tickAction = delegate
            {
                if (pawn.skills != null) pawn.skills.Learn(SkillDefOf.Social, 0.10f, false);
            };
            yield return talk;
            Toil done = new Toil();
            done.defaultCompleteMode = ToilCompleteMode.Instant;
            done.initAction = delegate
            {
                Pawn target = TargetThingA as Pawn;
                MindExpansionCultivationReceipt receipt = MindExpansionApi.RequestIntervention(
                    pawn,
                    target,
                    new MindExpansionInterventionRequest
                    {
                        Kind = MindExpansionInterventionKind.DeepeningInduction,
                        ActionId = "core.induce|" + (target != null ? target.thingIDNumber : 0) + "|job" + job.loadID
                    });
                if (receipt.Applied && target != null)
                {
                    Messages.Message(
                        "ME_R1_Msg_InduceDone".Translate(
                            pawn.LabelShortCap,
                            target.LabelShortCap,
                            receipt.AppliedSediment.ToString("F1"),
                            receipt.SocialEffectiveness.ToStringPercent("F0")).ToString(),
                        target,
                        MessageTypeDefOf.NeutralEvent,
                        false);
                }
            };
            yield return done;
        }
    }

    public class JobDriver_TuneEmanator : JobDriver
    {
        private const int WorkTicks = 200;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(TargetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil work = Toils_General.Wait(WorkTicks, TargetIndex.A);
            work.WithProgressBarToilDelay(TargetIndex.A);
            yield return work;
            Toil done = new Toil();
            done.defaultCompleteMode = ToilCompleteMode.Instant;
            done.initAction = delegate
            {
                ThingWithComps thing = TargetThingA as ThingWithComps;
                Comp_EmanatorCultivation cultivation = thing != null ? thing.GetComp<Comp_EmanatorCultivation>() : null;
                if (cultivation != null)
                {
                    cultivation.DispatchTargetedInduction(
                        pawn,
                        "core.tune|" + pawn.thingIDNumber + "|" + (thing != null ? thing.thingIDNumber : 0) + "|job" + job.loadID);
                }
            };
            yield return done;
        }
    }

    public class FloatMenuOptionProvider_Cultivation : FloatMenuOptionProvider
    {
        protected override bool Drafted { get { return false; } }
        protected override bool Undrafted { get { return true; } }
        protected override bool Multiselect { get { return false; } }

        protected override bool AppliesInt(FloatMenuContext context)
        {
            Pawn selected = context != null ? context.FirstSelectedPawn : null;
            return selected != null && !selected.Dead && !selected.Downed && MindExpansionApi.IsEligible(selected);
        }

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn selected = context != null ? context.FirstSelectedPawn : null;
            if (selected == null || clickedPawn == null || ReferenceEquals(selected, clickedPawn)
                || clickedPawn.Dead || !MindExpansionApi.IsEligible(clickedPawn)) yield break;
            Comp_MindExpansion comp = clickedPawn.GetComp<Comp_MindExpansion>();
            if (comp == null) yield break;
            if (!selected.CanReserveAndReach(clickedPawn, PathEndMode.Touch, Danger.Some, 1, -1, null, true)) yield break;
            bool inContext;
            PsychicDroneLevel droneLevel;
            bool inEmanator;
            bool overclocked;
            inContext = comp.TryGetActivePsychicContext(out inContext, out droneLevel, out inEmanator, out overclocked);
            if (inContext || comp.FloatingCultivation >= 5f)
            {
                int cooldown = comp.SootheCooldownTicksRemaining;
                if (cooldown > 0)
                {
                    yield return new FloatMenuOption(
                        MindExpansionText.T("ME_R1_Float_SootheCD", clickedPawn.LabelShortCap, (cooldown / 2500f).ToString("F1")),
                        null);
                }
                else
                {
                    yield return new FloatMenuOption(
                        MindExpansionText.T("ME_R1_Float_Soothe", clickedPawn.LabelShortCap),
                        delegate
                        {
                            JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("ME_Erosion_SoothePawn");
                            if (def == null) return;
                            Job job = JobMaker.MakeJob(def, clickedPawn);
                            job.playerForced = true;
                            selected.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                        });
                }
            }
            if (inContext)
            {
                int cooldown = comp.InduceCooldownTicksRemaining;
                if (cooldown > 0)
                {
                    yield return new FloatMenuOption(
                        MindExpansionText.T("ME_R1_Float_InduceCD", clickedPawn.LabelShortCap, (cooldown / 2500f).ToString("F1")),
                        null);
                }
                else
                {
                    yield return new FloatMenuOption(
                        MindExpansionText.T("ME_R1_Float_Induce", clickedPawn.LabelShortCap),
                        delegate
                        {
                            JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("ME_Erosion_InducePawn");
                            if (def == null) return;
                            Job job = JobMaker.MakeJob(def, clickedPawn);
                            job.playerForced = true;
                            selected.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                        });
                }
            }
        }

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Thing clickedThing, FloatMenuContext context)
        {
            Pawn selected = context != null ? context.FirstSelectedPawn : null;
            ThingWithComps thing = clickedThing as ThingWithComps;
            if (selected == null || thing == null || thing.def == null || thing.def.defName != "PsychicEmanator"
                || thing.GetComp<Comp_EmanatorCultivation>() == null) yield break;
            CompPowerTrader power = thing.GetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) yield break;
            if (!selected.CanReserveAndReach(thing, PathEndMode.Touch, Danger.Some, 1, -1, null, true)) yield break;
            yield return new FloatMenuOption(
                MindExpansionText.T("ME_R1_Float_TuneEmanator"),
                delegate
                {
                    JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("ME_Erosion_TuneEmanator");
                    if (def == null) return;
                    Job job = JobMaker.MakeJob(def, thing);
                    job.playerForced = true;
                    selected.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                });
        }
    }
}
