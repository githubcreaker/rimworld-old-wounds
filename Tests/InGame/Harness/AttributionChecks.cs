using System;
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
                EarlierLossCheck(map, attacker);
                DiseaseChecks(map, doctor, attacker);
                if (ModsConfig.AnomalyActive)
                {
                    PsychicRitualChecks(map, attacker);
                    DevourerCheck(map);
                    CorrosiveSprayCheck(map);
                    CaptiveChecks(map, doctor, attacker);
                    OrganDecayCheck(map, "Wren", HediffDefOf.OrganDecayCreepjoiner);
                    RegenerationCheck(map, attacker);
                    DarknessCheck(map, attacker);
                    ArmoredDarknessCheck(map);
                }
                OrganDecayCheck(map, "Milo", HediffDefOf.OrganDecay);
                TutorialCheck(map);
                CheckAttributionRecords(map, false);
                Check(ActionContexts.Depth == 0, "the injury checks leave no action in progress");
            }
            finally
            {
                Rand.PopState();
            }
        }

        /// <summary>
        /// Anomaly's regeneration: the lost arm comes back with a plain wound, and the health tab then lists the hand, which
        /// Zed's shot took with the arm. The hand and the fingers under it follow in the same way.
        /// </summary>
        private void RegenerationCheck(Map map, Pawn attacker)
        {
            Pawn patient = MakeColonist("Thorn", map);
            patient.health.AddHediff(HediffDefOf.VoidTouched);
            BodyPartRecord arm = PartNamed(patient, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            Hediff_MissingPart lost = ShootOff(patient, arm, attacker, ThingDef.Named("Gun_AssaultRifle"));
            string shot = Fields(Cause(lost));
            if (!Check(Cause(lost)?.Attacker == attacker.LabelShort && Cause(MissingPart(patient, hand)) == null
                && patient.health.hediffSet.HasRegeneration, "Thorn loses an arm, whose hand has no record of its own, and regenerates", Parts(patient, arm)))
            {
                return;
            }
            Hediff grown = GrowBack(patient);
            CheckActionWound(patient, grown, WoundContext.Regrowth, null, "body part growing back");
            Check(grown?.Part == arm, "the arm comes back first", Parts(patient, arm));
            Hediff_MissingPart under = MissingPart(patient, hand);
            Check(under != null && Fields(Cause(under)) == shot && Cause(under) != Cause(lost)
                && Tip(under, patient).Contains("Cause: " + attacker.LabelShort + " (") && HasTimeSince(Tip(under, patient)),
                "the hand still missing under the arm that came back keeps the shot that took both", Parts(patient, arm));

            // The same plain wound with no part coming back says nothing of how it came about. A part comes back with one
            // point of health left, so heal the arm first.
            patient.health.RemoveHediff(grown);
            foreach (BodyPartRecord part in new[] { arm, PartNamed(patient, "Leg") })
            {
                Hediff plain = patient.health.AddHediff(HediffDefOf.Misc, part);
                Check(Cause(plain)?.Evidence == Evidence.Unrecorded, "another plain wound on the " + part.Label + " isn't taken for regrowth", Describe(plain));
                patient.health.RemoveHediff(plain);
            }

            // Once the arm has healed its bones and the hand come back in turn, and the fingers are listed.
            for (int i = 0; i < arm.parts.Count && GrowBack(patient) is Hediff next; i++)
            {
                CheckActionWound(patient, next, WoundContext.Regrowth, null, "body part growing back");
                if (next.Part == hand)
                {
                    break;
                }
                patient.health.RemoveHediff(next);
            }
            Check(MissingPart(patient, hand) == null, "the hand comes back after the arm", Parts(patient, arm));
            var fingers = hand.parts.Select(p => MissingPart(patient, p)).ToList();
            Check(fingers.Count > 0 && fingers.All(f => f != null && Fields(Cause(f)) == shot),
                "each finger still missing under the hand keeps the shot too", Parts(patient, arm));
            patient.TakeDamage(Plain(DamageDefOf.Cut, 2f, attacker, arm));
            Check(ListedWounds(patient).Any(h => h.Part == arm && Cause(h)?.Evidence == Evidence.Observed && Cause(h).Attacker == attacker.LabelShort),
                "a cut to the arm that came back names its own attacker", Parts(patient, arm));
        }

        private static Hediff GrowBack(Pawn patient)
        {
            // The health tick grows back one part at a time, once no injury is left to heal.
            patient.health.HealthTickInterval(15);
            return patient.health.hediffSet.hediffs.FirstOrDefault(h => h.def == HediffDefOf.Misc);
        }

        /// <summary>
        /// Linnet shoots off a finger, Siskin the hand an hour later and Zed the arm an hour after that. The game makes new
        /// conditions for the parts already missing each time. Another finger was lost before the mod was added. With Anomaly
        /// a duplicate loses the same parts. The parts grow back only after the reload.
        /// </summary>
        private void EarlierLossCheck(Map map, Pawn attacker)
        {
            Pawn patient = MakeColonist("Sorrel", map);
            BodyPartRecord arm = PartNamed(patient, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            Pawn linnet = MakeAttacker("Linnet", attacker.Faction);
            Pawn siskin = MakeAttacker("Siskin", attacker.Faction);
            string finger = Fields(Cause(ShootOff(patient, hand.parts[0], linnet, rifle)));
            Hediff old = ShootOff(patient, hand.parts[1], linnet, rifle);
            if (!Check(finger.Contains("Linnet") && old != null, "Sorrel loses two fingers", Parts(patient, arm)))
            {
                return;
            }
            OldWounds.WoundCauses.Remove(old);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            string shot = Fields(Cause(ShootOff(patient, hand, siskin, rifle)));
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            Hediff_MissingPart lost = ShootOff(patient, arm, attacker, rifle);
            Check(Cause(lost)?.Attacker == attacker.LabelShort && ListedWounds(patient).Count == 1 && Kept(patient),
                "the hand and the finger Sorrel lost before the arm keep their own records under it", Parts(patient, arm));
            if (ModsConfig.AnomalyActive)
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(patient);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(patient.Position, map, 3), map);
                Check(Fields(Cause(MissingPart(copy, arm))) == Fields(Cause(lost)) && Kept(copy), "Sorrel's duplicate keeps them too", Parts(copy, arm));
            }

            bool Kept(Pawn pawn) => Fields(Cause(MissingPart(pawn, hand))) == shot && shot.Contains("Siskin")
                && Fields(Cause(MissingPart(pawn, hand.parts[0]))) == finger
                && Cause(MissingPart(pawn, hand.parts[1])) is WoundCause unknown && unknown.Evidence == Evidence.Unrecorded && unknown.Tick < 0
                && Cause(MissingPart(pawn, hand.parts[2])) == null;
        }

        private void CheckEarlierLossAfterReload(Map map)
        {
            var pawns = AllTestPawns(map).Where(p => ((NameTriple)p.Name).Nick == "Sorrel").ToList();
            Check(pawns.Count == (ModsConfig.AnomalyActive ? 2 : 1), "Sorrel is in the saved colony, with a duplicate under Anomaly", pawns.Count.ToString());
            foreach (Pawn pawn in pawns)
            {
                BodyPartRecord arm = PartNamed(pawn, "Arm");
                BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
                int armTick = Cause(MissingPart(pawn, arm))?.Tick ?? -1;
                if (ModsConfig.AnomalyActive)
                {
                    pawn.health.AddHediff(HediffDefOf.VoidTouched);
                    GrowUntilBack(arm);
                }
                Hediff_MissingPart lostHand = MissingPart(pawn, hand);
                Check(Names(lostHand, "Siskin", armTick - GenDate.TicksPerHour),
                    "after reload the hand Sorrel lost before the arm still names Siskin, with its own date", Parts(pawn, arm));
                if (ModsConfig.AnomalyActive)
                {
                    GrowUntilBack(hand);
                }
                Hediff_MissingPart unknown = MissingPart(pawn, hand.parts[1]);
                Check(Names(MissingPart(pawn, hand.parts[0]), "Linnet", armTick - 2 * GenDate.TicksPerHour)
                    && Cause(unknown)?.Evidence == Evidence.Unrecorded && Tip(unknown, pawn).Contains("Cause: not recorded") && !HasTimeSince(Tip(unknown, pawn))
                    && (!ModsConfig.AnomalyActive || Names(MissingPart(pawn, hand.parts[2]), "Siskin", armTick - GenDate.TicksPerHour)),
                    "after reload one finger still names Linnet, one says nothing and the rest went with the hand",
                    Parts(pawn, arm) + "\n" + Tip(unknown, pawn));

                bool Names(Hediff_MissingPart part, string attacker, int tick) => Cause(part) is WoundCause c && c.Attacker == attacker && c.Tick == tick
                    && Tip(part, pawn).Contains("Cause: " + attacker + " (")
                    && Tip(part, pawn).Contains(GenDate.DateFullStringAt(c.absTick, Find.WorldGrid.LongLatOf(map.Tile)));

                void GrowUntilBack(BodyPartRecord part)
                {
                    for (int i = 0; i < 10 && MissingPart(pawn, part) != null && GrowBack(pawn) is Hediff grown; i++)
                    {
                        pawn.health.RemoveHediff(grown);
                    }
                }
            }
        }

        private void DarknessCheck(Map map, Pawn attacker)
        {
            Pawn victim = MakeColonist("Gloam", map);
            PastArmor(victim, () => AttackInDark(victim));
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Contextual
                && c.Context == WoundContext.UnnaturalDarkness && c.Attacker == null && c.Tick == Find.TickManager.TicksGame
                && !h.combatLogText.NullOrEmpty() && Tip(h, victim) is string tip && CountOf(tip, Strip(h.combatLogText)) == 1
                && CountOf(tip, "Cause:") == 1 && !tip.Contains("Cause: unnatural darkness")),
                "an attack in unnatural darkness is recorded as one and shows only the game's sentence",
                string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, victim))));

            // Another mod can leave out or clear the sentence. Leave this one without it for the reload.
            foreach (Hediff wound in wounds)
            {
                wound.combatLogEntry = null;
                wound.combatLogText = null;
            }
            Pawn other = MakeColonist("Posy", map);
            BodyPartRecord torso = victim.RaceProps.body.corePart;
            int token = ActionContexts.BeginDarkness(victim);
            try
            {
                Check(ActionContexts.PushHit(other, new DamageInfo(DamageDefOf.Cut, 2f)) == 0
                    && ActionContexts.PushHit(victim, new DamageInfo(DamageDefOf.Burn, 2f)) == 0
                    && ActionContexts.PushHit(victim, Plain(DamageDefOf.Cut, 2f, null, torso)) == 0,
                    "the darkness claims no hit on someone else, no burn and no hit aimed at a part");
                victim.TakeDamage(Plain(DamageDefOf.Cut, 2f, attacker, torso));
            }
            finally { ActionContexts.PopTo(token); }
            Check(ListedWounds(victim).Except(wounds).Any(h => Cause(h)?.Evidence == Evidence.Observed && Cause(h).Attacker == attacker.LabelShort),
                "a named hit during the attack keeps its attacker", string.Join("; ", ListedWounds(victim).Select(Describe)));
        }

        /// <summary>
        /// Armor turns the attack blunt, which is still the darkness's. Hits something else deals during it aren't, whether or
        /// not they are aimed at a part.
        /// </summary>
        private void ArmoredDarknessCheck(Map map)
        {
            Pawn victim = MakeColonist("Murk", map);
            List<Hediff> stray = WithStrayHits(victim, () => ThroughArmor(victim, () => AttackInDark(victim)));
            var wounds = ListedWounds(victim).Except(stray).ToList();
            string all = string.Join("\n", ListedWounds(victim).Select(h => Describe(h) + "\n" + Tip(h, victim)));
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.UnnaturalDarkness
                && c.damageDef == "Blunt" && !h.combatLogText.NullOrEmpty() && CountOf(Tip(h, victim), Strip(h.combatLogText)) == 1),
                "an attack in unnatural darkness that armor turned blunt is still recorded as one", all);
            Check(stray.Count >= 3 && stray.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.Context == WoundContext.None
                && Tip(h, victim).Contains("Cause: not recorded")) && ActionContexts.Depth == 0,
                "another mod's anonymous hits inside that attack say nothing of the darkness", all);
            foreach (Hediff wound in wounds)
            {
                wound.combatLogEntry = null;
                wound.combatLogText = null;
            }
        }

        private static Pawn tutorialRaider;

        // The lesson downs every enemy on the map. Spare those the other checks left there.
        private static bool OnlyTutorialRaider(Pawn p) => p == tutorialRaider;

        private void TutorialCheck(Map map)
        {
            Faction enemy = Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false);
            Pawn raider = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(enemy), enemy, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, forceNoGear: true));
            raider.Name = new NameTriple("Rowdy", "Rowdy", LastName);
            raider.health.Reset();
            raider.health.overrideDeathOnDownedChance = 0f;
            GenSpawn.Spawn(raider, CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
            Pawn colonist = MakeColonist("Tansy", map);
            HealthUtility.DamageUntilDowned(colonist);
            Check(colonist.Downed && ListedWounds(colonist).Count > 0 && ListedWounds(colonist).All(h => Cause(h)?.Evidence == Evidence.Unrecorded),
                "the same downing helper outside the tutorial's lesson says nothing of it", string.Join("; ", ListedWounds(colonist).Select(Describe)));
            var lesson = new Instruction_DownRaider();
            AccessTools.Field(typeof(Instruction_DownRaider), "coverCells").SetValue(lesson, new List<IntVec3>());
            var harmony = new Harmony("owtest.tutorial");
            var down = AccessTools.Method(typeof(HealthUtility), nameof(HealthUtility.DamageUntilDowned));
            tutorialRaider = raider;
            try
            {
                harmony.Patch(down, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(OnlyTutorialRaider)) { priority = Priority.First });
                lesson.LessonUpdate();
            }
            finally
            {
                harmony.Unpatch(down, HarmonyPatchType.Prefix, harmony.Id);
                tutorialRaider = null;
            }
            var wounds = ListedWounds(raider);
            Check(raider.Downed && !raider.Dead && wounds.Count > 0 && ActionContexts.Depth == 0, "the lesson downs Rowdy once a colonist is down",
                string.Join("; ", wounds.Select(Describe)));
            foreach (Hediff wound in wounds)
            {
                CheckActionWound(raider, wound, WoundContext.Tutorial, Cause(wound)?.damageDef, "the tutorial");
            }
            // Away from the colony, with its wounds, so that no colonist or turret adds to them.
            if (raider.Spawned)
            {
                raider.DeSpawn();
            }
            Find.WorldPawns.PassToWorld(raider, PawnDiscardDecideMode.KeepForever);
        }

        private void CheckAttributionRecords(Map map, bool reload)
        {
            var pawns = AllTestPawns(map);
            Expect("Rowdy", WoundContext.Tutorial, "the tutorial", h => true);
            if (ModsConfig.AnomalyActive)
            {
                Expect("Thorn", WoundContext.Regrowth, "body part growing back", h => h.def == HediffDefOf.Misc);
                Expect("Gloam", WoundContext.UnnaturalDarkness, "unnatural darkness", h => Cause(h)?.Attacker == null);
                Expect("Murk", WoundContext.UnnaturalDarkness, "unnatural darkness", h => Cause(h)?.damageDef == "Blunt");
                Pawn thorn = pawns.FirstOrDefault(p => ((NameTriple)p.Name).Nick == "Thorn");
                var fingers = thorn == null ? new List<Hediff>() : ListedWounds(thorn).Where(h => h is Hediff_MissingPart).ToList();
                Check(fingers.Count > 0 && fingers.All(h => h.Part.parent.def.defName == "Hand" && Tip(h, thorn).Contains("Cause: Zed (")),
                    (reload ? "after reload " : "") + "Thorn's missing fingers still name Zed", string.Join("; ", fingers.Select(Describe)));
            }

            if (reload)
            {
                CheckEarlierLossAfterReload(map);
            }

            void Expect(string name, WoundContext context, string line, Func<Hediff, bool> which)
            {
                Pawn pawn = pawns.FirstOrDefault(p => ((NameTriple)p.Name).Nick == name);
                var wounds = pawn == null ? new List<Hediff>() : ListedWounds(pawn).Where(which).ToList();
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Contextual && c.Context == context
                    && c.Attacker == null && c.Tick >= 0 && c.Place == map.Parent.LabelCap && Tip(h, pawn) is string tip && CountOf(tip, "Cause:") == 1
                    && tip.Split('\n').Contains("Cause: " + line) && HasTimeSince(tip)
                    && tip.Contains(GenDate.DateFullStringAt(c.absTick, Find.WorldGrid.LongLatOf(map.Tile)))),
                    (reload ? "after reload " : "") + name + "'s wounds say " + line + " with their date and place",
                    pawn == null ? "no saved pawn" : string.Join("\n", ListedWounds(pawn).Select(h => Describe(h) + "\n" + Tip(h, pawn))));
            }
        }

        private void OrganDecayCheck(Map map, string name, HediffDef disease)
        {
            Pawn patient = MakeColonist(name, map);
            BodyPartRecord kidney = PartNamed(patient, "Kidney");
            Hediff condition = patient.health.AddHediff(disease, kidney);
            condition.Severity = disease.maxSeverity;
            condition.TickInterval(1);
            condition.PostTickInterval(1);
            Hediff lost = MissingPart(patient, kidney);
            Check(lost != null && !patient.health.hediffSet.hediffs.Contains(condition),
                disease.defName + " destroys " + name + "'s kidney and removes the disease");
            CheckActionWound(patient, lost, WoundContext.OrganDecay, "Decayed", "organ decay");

            // Even the same damage must match the organ which is decaying.
            BodyPartRecord other = patient.RaceProps.body.AllParts.Last(p => p.def == kidney.def);
            int token = ActionContexts.Push(WoundContext.OrganDecay, patient, part: other);
            try
            {
                DamageInfo damage = Plain(DefDatabase<DamageDef>.GetNamed("Decayed"), 100f, null, kidney);
                Check(other != kidney && OldWounds.Capture.Record(patient, lost, damage, false).Evidence == Evidence.Unrecorded,
                    "decay on the other kidney cannot explain " + name + "'s lost kidney");
            }
            finally { ActionContexts.PopTo(token); }
        }

        private void CaptiveChecks(Map map, Pawn worker, Pawn attacker)
        {
            IntVec3 cell = MiddleFirst(map, 60f).FirstOrDefault(c =>
                CellRect.CenteredOn(c, 3).Cells.All(t => t.InBounds(map) && t.Standable(map) && t.GetFirstPawn(map) == null && t.GetEdifice(map) == null));
            if (!Check(cell != default, "space for a holding platform and electroharvester"))
            {
                return;
            }
            var platform = (Building_HoldingPlatform)GenSpawn.Spawn(ThingDef.Named("HoldingPlatform"), cell, map);
            platform.SetFaction(Faction.OfPlayer);
            Pawn captive = PawnGenerator.GeneratePawn(PawnKindDef.Named("Devourer"), Faction.OfEntities);
            captive.Name = new NameTriple("Tarn", "Tarn", LastName);
            if (!Check(platform.innerContainer.TryAdd(captive) && platform.HeldPawn == captive, "the holding platform holds Tarn"))
            {
                return;
            }
            var holder = captive.GetComp<CompHoldingPlatformTarget>();
            holder.Notify_HeldOnPlatform(platform.innerContainer);
            int awakening = ActionContexts.BeginVoidAwakening(map);
            try
            {
                var hit = Plain(DamageDefOf.Burn, 3f, null, captive.health.hediffSet.GetBrain());
                Check(holder.CurrentlyHeldOnPlatform && captive.MapHeld == map && ActionContexts.PushHit(captive, hit) == 0,
                    "Void Awakening ignores a brain burn on a platform captive on the same map");
            }
            finally { ActionContexts.PopTo(awakening); }
            holder.extractBioferrite = true;
            List<Hediff> wounds = captive.health.hediffSet.hediffs;
            var before = wounds.ToList();
            var driver = new JobDriver_ExtractBioferrite { pawn = worker, job = JobMaker.MakeJob(JobDefOf.ExtractBioferrite, platform) };
            var toils = (IEnumerable<Toil>)AccessTools.Method(typeof(JobDriver_ExtractBioferrite), "MakeNewToils").Invoke(driver, null);
            Toil extract = toils.Last();
            extract.actor = worker;
            extract.initAction();
            driver.ClearToils();
            CheckNewWounds(WoundContext.BioferriteExtraction, DamageDefOf.SurgicalCut, "bioferrite extraction by " + worker.LabelShort, worker);

            DamageDef burn = DamageDefOf.ElectricalBurn;
            DamageDef cut = DamageDefOf.SurgicalCut;
            Check(!platform.HasAttachedElectroharvester && During(WoundContext.Electroharvester, captive, new DamageInfo(burn, 2f)).Evidence == Evidence.Unrecorded,
                "an electrical burn during a platform tick without an electroharvester stays anonymous");
            Thing generator = GenSpawn.Spawn(ThingDefOf.Electroharvester, cell + IntVec3.East * 2, map);
            generator.SetFaction(Faction.OfPlayer);
            var devices = platform.GetComp<CompAffectedByFacilities>().LinkedFacilitiesListForReading;
            if (!devices.Contains(generator))
            {
                devices.Add(generator);
            }
            // Supply power without building a grid. The platform itself must deal the burn.
            var comp = generator.TryGetComp<CompPowerPlantElectroharvester>();
            AccessTools.Field(typeof(CompPowerTrader), "powerOnInt").SetValue(comp, true);
            Check(platform.HasAttachedElectroharvester, "the electroharvester is connected and powered");
            before = wounds.ToList();
            // With this seed the platform's own roll triggers the rare burn on the first tick.
            Rand.PushState(67224);
            try { PastArmor(captive, platform.DoTick); }
            finally { Rand.PopState(); }
            CheckNewWounds(WoundContext.Electroharvester, burn, "electroharvester");
            foreach (var (action, kind) in new[] { (WoundContext.BioferriteExtraction, cut), (WoundContext.Electroharvester, burn) })
            {
                WoundCause named = During(action, captive, new DamageInfo(kind, 2f, instigator: attacker));
                Check(named.Evidence == Evidence.Observed && named.Attacker == attacker.LabelShort,
                    "a named hit during " + action + " still credits its attacker");
                Check(During(action, worker, new DamageInfo(kind, 2f)).Evidence == Evidence.Unrecorded
                    && During(action, captive, new DamageInfo(kind == burn ? cut : burn, 2f)).Evidence == Evidence.Unrecorded
                    && During(action, captive, Plain(kind, 2f, null, captive.RaceProps.body.corePart)).Evidence == Evidence.Unrecorded,
                    action + " ignores damage to another pawn, a different damage type and targeted damage");
            }
            // A connected device alone cannot explain a burn, or a recent extraction another cut.
            foreach (DamageDef kind in new[] { burn, cut })
            {
                Check(During(WoundContext.None, captive, new DamageInfo(kind, 2f)).Evidence == Evidence.Unrecorded,
                    "an unrelated " + kind.label + " on the held pawn stays anonymous");
            }
            platform.EjectContents();
            Check(AllTestPawns(map).Contains(captive), "Tarn's cut and burn join the save and reload comparison");

            // Simulate another mod's damage through the same two frames without changing the
            // wounds saved for reload. The part is chosen between TakeDamage and AddDirect.
            WoundCause During(WoundContext action, Pawn pawn, DamageInfo damage)
            {
                int outer = action == WoundContext.None ? 0 : ActionContexts.BeginPlatformAction(action, platform, worker);
                int hit = ActionContexts.PushHit(pawn, damage);
                try
                {
                    BodyPartRecord part = pawn.RaceProps.body.corePart;
                    damage.SetHitPart(part);
                    var wound = HediffMaker.MakeHediff(HealthUtility.GetHediffDefFromDamage(damage.Def, pawn, part), pawn, part);
                    return OldWounds.Capture.Record(pawn, wound, damage, false);
                }
                finally
                {
                    ActionContexts.PopTo(hit);
                    ActionContexts.PopTo(outer);
                }
            }

            void CheckNewWounds(WoundContext context, DamageDef damage, string description, Pawn performer = null)
            {
                var added = wounds.Except(before).Where(h => h.Visible && OldWounds.Capture.Eligible(h)).ToList();
                var listed = added.Except(UnderLostParts(captive, added)).ToList();
                Check(listed.Count > 0, context + " wounds the captive");
                foreach (Hediff wound in listed)
                {
                    CheckActionWound(captive, wound, context, damage.defName, description, performer);
                }
            }
        }

        private void CheckActionWound(Pawn patient, Hediff wound, WoundContext context, string damage, string description, Pawn performer = null)
        {
            string tip = wound == null ? "" : Tip(wound, patient);
            Check(Cause(wound) is WoundCause c && c.Evidence == Evidence.Contextual && c.Context == context
                && c.damageDef == damage && c.Doctor == null && c.Attacker == null && c.Performer == performer?.LabelShort
                && c.ContextDef == null && c.contextLabel == null && c.Tick == Find.TickManager.TicksGame
                && CountOf(tip, "Cause:") == 1 && tip.Split('\n').Contains("Cause: " + description) && HasTimeSince(tip)
                && tip.Contains(GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(patient.MapHeld.Tile))),
                patient.LabelShort + "'s wound records only " + description + " and its date", Describe(wound) + "\n" + tip);
            Sample(context.ToString(), tip);
        }

        private void DevourerCheck(Map map)
        {
            // Leave room to drop the victim away from the rest of the test colony.
            IntVec3 site = MiddleFirst(map, 45f).FirstOrDefault(c =>
                CellRect.CenteredOn(c, 2).Cells.All(t => t.InBounds(map) && t.Standable(map) && t.GetFirstPawn(map) == null));
            if (!Check(site != default, "the devourer has room to release Elva"))
            {
                return;
            }
            Pawn victim = MakeColonist("Elva", map, position: site + IntVec3.East);
            Pawn beast = PawnGenerator.GeneratePawn(PawnKindDef.Named("Devourer"), Faction.OfEntities);
            GenSpawn.Spawn(beast, site, map);
            CompDevourer stomach = beast.GetComp<CompDevourer>();
            stomach.StartDigesting(site + IntVec3.West, victim);
            if (!Check(stomach.DigestingPawn == victim && !victim.Spawned && beast.CurJobDef == JobDefOf.DevourerDigest,
                    "the devourer swallows Elva and starts digesting"))
            {
                return;
            }
            // Interrupt the real digestion job. Its finish action releases Elva and deals the
            // damage. Keep the devourer from immediately choosing another target.
            for (int i = 0; i < GenTicks.TicksPerRealSecond; i++)
            {
                stomach.CompTick();
            }
            PastArmor(victim, () => beast.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false));
            Check(victim.Spawned && !victim.Dead && !stomach.Digesting, "the devourer releases Elva alive");
            AcidWounds(victim, beast, beast.KindLabel, "interrupted digestion");
        }

        private void CorrosiveSprayCheck(Map map)
        {
            bool Open(IntVec3 cell) => cell.InBounds(map) && cell.Standable(map) && cell.GetThingList(map).Count == 0;
            if (!Check(TryFindMeleeCells(MiddleFirst(map, 35f), Open, out IntVec3 target, out IntVec3 from),
                    "two empty cells for the corrosive spray projectile"))
            {
                return;
            }
            Pawn victim = MakeColonist("Nila", map, position: target);
            // Use a named launcher to isolate the projectile. Generating a ghoul in the populated
            // test colony can throw in Pawn_MutantTracker.Turn before the shot, with all DLC.
            Pawn launcher = MakeColonist("Fenn", map, position: from);
            // The spray targets cells. A direct hit on a pawn would exclude it from the liquid's splash.
            var fluid = (Projectile_Liquid)GenSpawn.Spawn(ThingDef.Named("Proj_CorrosiveFluid"), from, map);
            fluid.Launch(launcher, target, target, ProjectileHitFlags.IntendedTarget);
            PastArmor(victim, () =>
            {
                for (int i = 0; i < 120 && fluid.Spawned; i++)
                {
                    fluid.DoTick();
                }
            });
            Check(fluid.Destroyed, "the corrosive fluid reaches Nila's cell");
            AcidWounds(victim, launcher, "Fenn", "corrosive spray");
        }

        private void AcidWounds(Pawn victim, Pawn source, string expected, string what)
        {
            // Both victims started healthy. Check even a wound the mod might mistakenly leave out.
            List<Hediff> added = victim.health.hediffSet.hediffs.Where(h => h.Visible && (h is Hediff_Injury || h is Hediff_MissingPart)).ToList();
            List<Hediff> listed = added.Except(UnderLostParts(victim, added)).ToList();
            if (!Check(listed.Count > 0, what + " leaves a visible injury or missing part"))
            {
                return;
            }
            foreach (Hediff wound in listed)
            {
                string tip = Tip(wound, victim);
                Check(Cause(wound) is WoundCause c && c.Evidence == Evidence.Observed && c.damageDef == DamageDefOf.AcidBurn.defName
                    && c.sourceId == source.thingIDNumber && c.Attacker == expected && c.Tick == Find.TickManager.TicksGame
                    && CountOf(tip, "Cause:") == 1 && ModLines(tip).Contains(expected) && HasTimeSince(tip)
                    && tip.Contains(GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(source.Map.Tile))),
                    what + " credits " + expected + " and dates the wound on " + wound.Part?.Label, Describe(wound) + "\n" + tip);
            }
            Sample(what, Tip(listed[0], victim));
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
            var growth = new HediffDef { defName = "OWTest_Growth", label = "test growth", hediffClass = typeof(HediffWithComps), stages = cancer.stages };
            Hediff second = HediffMaker.MakeHediff(growth, patient, kidney);
            second.Severity = 1f;
            HediffDef alone = OldWounds.Capture.PossibleDisease(patient.health.hediffSet, kidney);
            patient.health.hediffSet.hediffs.Add(second);
            try
            {
                Check(alone == cancer && second.CurStage.destroyPart && second.Visible
                    && OldWounds.Capture.PossibleDisease(patient.health.hediffSet, kidney) == null,
                    "with two diseases that would each destroy the kidney, neither is named, and with one, it is");
            }
            finally
            {
                patient.health.hediffSet.hediffs.Remove(second);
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
