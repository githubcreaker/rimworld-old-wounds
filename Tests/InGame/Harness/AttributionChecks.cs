using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace OWTest
{
    public partial class OWTestComponent
    {
        private void ScarificationJobCheck(Map map, Pawn performer)
        {
            Pawn target = MakeColonist("Iona", map);
            var driver = new JobDriver_Scarify { pawn = performer, job = JobMaker.MakeJob(JobDefOf.Scarify, target) };
            var toils = (IEnumerable<Toil>)AccessTools.Method(typeof(JobDriver_Scarify), "MakeNewToils").Invoke(driver, null);
            Toil scarify = toils.Last();
            scarify.actor = performer;
            scarify.initAction();
            Hediff scar = target.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Scarification);
            string tip = scar == null ? "" : Tip(scar, target);
            Check(Cause(scar) is WoundCause c && c.Context == WoundContext.Scarification && c.Performer == performer.LabelShort
                && c.Doctor == null && c.Attacker == null && tip.Contains("Cause: ritual scarification by " + performer.LabelShort)
                && HasTimeSince(tip), "the scarification job identifies its performer", Describe(scar) + "\n" + tip);
            driver.ClearToils();
        }

        private void AttributionChecks(Map map, Pawn doctor, Pawn attacker)
        {
            Rand.PushState(53819);
            try
            {
                RescueChecks(map);
                QuestInjuryChecks(map);
                DiseaseChecks(map, doctor, attacker);
                if (ModsConfig.AnomalyActive)
                {
                    PsychicRitualChecks(map, attacker);
                }
                Check(ActionContexts.Depth == 0, "rescue, quest and ritual frames have all closed");
            }
            finally
            {
                Rand.PopState();
            }
        }

        private void RescueChecks(Map map)
        {
            void Found(Pawn p, string name)
            {
                p.Name = new NameTriple(name, name, LastName);
                var injuries = p.health.hediffSet.hediffs.OfType<Hediff_Injury>().Where(h => h.Visible && !h.IsPermanent()).ToList();
                Check(injuries.Count > 0 && injuries.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting
                    && c.Context == WoundContext.FoundWounded && c.Tick < 0 && c.age < 0 && c.Place == null
                    && Tip(h, p).EndsWith("Cause: found wounded") && !Tip(h, p).Contains("Just now")),
                    name + "'s rescue wounds have no invented time, age or place",
                    string.Join("\n", injuries.Select(h => Describe(h) + " " + Tip(h, p))));
                if (!p.Spawned)
                {
                    Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.KeepForever);
                }
            }

            Found(DownedRefugeeQuestUtility.GenerateRefugee(map.Tile), "Refugee");
            Found(new ThingSetMaker_RefugeePod().Generate(new ThingSetMakerParams { tile = map.Tile }).OfType<Pawn>().Single(), "Pod");
            // Reuse a healthy pawn at a site so the site itself must deal the damage.
            Pawn waiting = PawnGenerator.GeneratePawn(PawnKindDefOf.SpaceRefugee);
            waiting.health.Reset();
            var site = new SitePart { things = new ThingOwner<Thing>() };
            site.things.TryAdd(waiting);
            AccessTools.Method(typeof(GenStep_DownedRefugee), "ScatterAt").Invoke(new GenStep_DownedRefugee(),
                new object[] { CellFinder.RandomClosewalkCellNear(map.Center, map, 12), map, new GenStepParams { sitePart = site }, 1 });
            Check(waiting.Spawned && waiting.Downed, "the rescue site placed its wounded pawn on the map");
            Found(waiting, "Site");
        }

        private void QuestInjuryChecks(Map map)
        {
            Pawn target = MakeColonist("Quest", map);
            Pawn guest = PawnGenerator.GeneratePawn(PawnKindDefOf.SpaceRefugee);
            guest.health.Reset();
            guest.Name = new NameTriple("Guest", "Guest", LastName);
            var quest = new QuestPart_DamageUntilDowned { inSignal = "OWTest.Downed" };
            quest.pawns.Add(target);
            quest.pawns.Add(guest);
            quest.Notify_QuestSignalReceived(new Signal("OWTest.Other"));
            Check(!target.Downed && ActionContexts.Depth == 0, "an unrelated quest signal leaves no frame");
            int tick = Find.TickManager.TicksGame;
            quest.Notify_QuestSignalReceived(new Signal(quest.inSignal));
            var arrival = guest.health.hediffSet.hediffs.OfType<Hediff_Injury>().ToList();
            Check(arrival.Count > 0 && arrival.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Quest
                && c.Evidence == Evidence.PreExisting && c.Tick < 0 && c.age < 0 && c.Place == null
                && Tip(h, guest).EndsWith("Cause: found wounded during a quest")),
                "a quest guest prepared off the map gets no invented date", string.Join("\n", arrival.Select(h => Tip(h, guest))));
            Find.WorldPawns.PassToWorld(guest, PawnDiscardDecideMode.KeepForever);
            var wounds = target.health.hediffSet.hediffs.OfType<Hediff_Injury>().ToList();
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Quest
                && c.Evidence == Evidence.Contextual && c.Tick == tick && c.Place == map.Parent.LabelCap && c.Attacker == null
                && Tip(h, target).Contains("Cause: injured during a quest") && HasTimeSince(Tip(h, target))),
                "a quest downing a pawn already on the map records the quest, date and place",
                string.Join("\n", wounds.Select(h => Describe(h) + " " + Tip(h, target))));
            Pawn other = MakeColonist("Outside", map);
            int token = ActionContexts.BeginQuest(quest.pawns);
            try { HealthUtility.DamageUntilDowned(other); }
            finally { ActionContexts.PopTo(token); }
            var plain = other.health.hediffSet.hediffs.OfType<Hediff_Injury>().ToList();
            Check(plain.Count > 0 && plain.All(h => Cause(h)?.Evidence == Evidence.Unrecorded),
                "the same downing helper on another pawn never borrows the quest or a rescue");
        }

        private void DiseaseChecks(Map map, Pawn doctor, Pawn attacker)
        {
            HediffDef cancer = HediffDef.Named("Carcinoma");
            Pawn patient = MakeColonist("Cora", map);
            BodyPartRecord kidney = PartNamed(patient, "Kidney");
            Hediff condition = patient.health.AddHediff(cancer, kidney);
            Check(OldWounds.Capture.PossibleDisease(patient.health.hediffSet, kidney) == null,
                "a carcinoma below its destructive stage cannot explain a lost kidney");
            condition.Severity = 1f;
            BodyPartRecord other = patient.RaceProps.body.AllParts.Last(p => p.def.defName == "Kidney");
            Check(other != kidney && OldWounds.Capture.PossibleDisease(patient.health.hediffSet, other) == null,
                "a destructive condition on the opposite kidney is ignored");
            var hidden = new HiddenBurn { pawn = patient, def = cancer, Part = other, Severity = 1f };
            patient.health.hediffSet.hediffs.Add(hidden);
            try
            {
                Check(hidden.CurStage.destroyPart && !hidden.Visible && OldWounds.Capture.PossibleDisease(patient.health.hediffSet, other) == null,
                    "a hidden destructive condition cannot be revealed by the loss of its part");
            }
            finally
            {
                patient.health.hediffSet.hediffs.Remove(hidden);
            }
            condition.TickInterval(1);
            Hediff lost = MissingPart(patient, kidney);
            string tip = lost == null ? "" : Tip(lost, patient);
            Check(Cause(lost) is WoundCause c && c.Evidence == Evidence.Inferred && c.Context == WoundContext.Disease
                && c.ContextDef == cancer.defName && c.Doctor == null && c.Attacker == null && HasTimeSince(tip)
                && tip.Contains("Cause: probably caused by " + cancer.label),
                "a kidney destroyed by carcinoma names the probable cause and date", Describe(lost) + "\n" + tip);

            Pawn surgical = MakeColonist("Remy", map);
            kidney = PartNamed(surgical, "Kidney");
            surgical.health.AddHediff(cancer, kidney).Severity = 1f;
            Operate(surgical, doctor, DefDatabase<RecipeDef>.GetNamed("RemoveBodyPart"), kidney, null);
            lost = MissingPart(surgical, kidney);
            Check(Cause(lost) is WoundCause op && op.Context == WoundContext.Operation && op.Doctor == doctor.LabelShort
                && !Tip(lost, surgical).Contains("probably"), "surgery on a diseased kidney credits the operation", Describe(lost));

            Pawn victim = MakeColonist("Della", map);
            kidney = PartNamed(victim, "Kidney");
            victim.health.AddHediff(cancer, kidney).Severity = 1f;
            victim.TakeDamage(Plain(DamageDefOf.Bullet, PastHealth(victim, kidney), attacker, kidney));
            lost = MissingPart(victim, kidney);
            Check(Cause(lost)?.Attacker == attacker.LabelShort && Cause(lost).Evidence == Evidence.Observed,
                "a shot that destroys a diseased kidney still credits the attacker", Describe(lost));
        }

        private void PsychicRitualChecks(Map map, Pawn attacker)
        {
            Pawn invoker = MakeColonist("Invoker", map);
            foreach (string name in new[] { "Chronophagy", "Philophagy", "Psychophagy" })
            {
                Pawn p = MakeColonist(name, map);
                var ritual = new PsychicRitual
                {
                    def = DefDatabase<PsychicRitualDef>.GetNamed(name),
                    lord = new Lord { lordManager = map.lordManager },
                    assignments = new PsychicRitualRoleAssignments(new List<PsychicRitualRoleDef>(), new TargetInfo(p))
                };
                if (name == "Chronophagy")
                {
                    AccessTools.Method(typeof(PsychicRitualToil_Chronophagy), "AgePawn")
                        .Invoke(null, new object[] { ritual, p, 5f, null, false, false });
                }
                else
                {
                    var damage = new FloatRange(3f, 4f);
                    PsychicRitualToil toil = name == "Psychophagy"
                        ? new PsychicRitualToil_Psychophagy(null, null, damage) { effectDurationTicks = 1200 }
                        : new PsychicRitualToil_Philophagy(null, null, damage) { xpTransferPercent = 0.25f };
                    AccessTools.Method(toil.GetType(), "ApplyOutcome").Invoke(toil, new object[] { ritual, invoker, p });
                }
                Hediff brain = p.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == p.health.hediffSet.GetBrain());
                string tip = brain == null ? "" : Tip(brain, p);
                Check(Cause(brain) is WoundCause cause && cause.Context == WoundContext.PsychicRitual && cause.ContextDef == name
                    && cause.Evidence == Evidence.Contextual && cause.Attacker == null && HasTimeSince(tip)
                    && tip.Contains("Cause: psychic ritual: " + ritual.def.label), name + " identifies the psychic ritual and date",
                    Describe(brain) + "\n" + tip);
            }
            Pawn other = MakeColonist("Psi", map);
            BodyPartRecord part = other.health.hediffSet.GetBrain();
            int token = ActionContexts.PushRitual(WoundContext.PsychicRitual, other, part);
            try
            {
                WoundCause hit = OldWounds.Capture.Record(other, HediffMaker.MakeHediff(HediffDefOf.Cut, other, part),
                    Plain(DamageDefOf.Psychic, 2f, attacker, part), false);
                Check(hit.Evidence == Evidence.Observed && hit.Attacker == attacker.LabelShort,
                    "a named psychic hit during a ritual keeps its attacker");
            }
            finally { ActionContexts.PopTo(token); }
            other.TakeDamage(Plain(DamageDefOf.Psychic, 2f, null, part));
            Hediff injury = other.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == part);
            Check(Cause(injury)?.Evidence == Evidence.Unrecorded && !Tip(injury, other).Contains("ritual"),
                "ordinary psychic damage outside the ritual stays anonymous", Describe(injury));
        }
    }
}
