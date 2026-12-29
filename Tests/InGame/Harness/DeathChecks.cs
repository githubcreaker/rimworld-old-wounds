using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Utility;
using Verse;
using Verse.AI;

namespace OWTest
{
    public partial class OWTestComponent
    {
        private void DeathChecks(Map map, Pawn worker, Pawn attacker)
        {
            Rand.PushState(37529);
            try
            {
                CorpseMealCheck(map, attacker);
                LuciferiumCheck(map);
                AcidifierCheck(map);
                DecayedHeartCheck(map);
                LastKidneyCheck(map);
                if (ModsConfig.IdeologyActive)
                {
                    SkullCheck(map, worker);
                }
                if (ModsConfig.BiotechActive)
                {
                    RipscannerCheck(map);
                    PowerCellCheck(map, "Mech_WarUrchin", "Flint");
                }
                if (ModsConfig.OdysseyActive)
                {
                    PowerCellCheck(map, "Drone_Hunter", "Cobalt");
                }
                if (ModsConfig.AnomalyActive)
                {
                    HarbingerCheck(map);
                    AwakeningCheck(map, worker);
                    AcceleratedDecayCheck(map);
                }
                Check(ActionContexts.Depth == 0, "all death and corpse actions have closed");
                CheckDeathRecords(map, false);
            }
            finally { Rand.PopState(); }
        }

        private void CorpseMealCheck(Map map, Pawn attacker)
        {
            var meal = AccessTools.Method(typeof(Corpse), "IngestedCalculateAmounts");
            Pawn eater = PawnGenerator.GeneratePawn(PawnKindDef.Named("Warg"));
            eater.Name = new NameSingle("Moss");
            GenSpawn.Spawn(eater, CellFinder.RandomClosewalkCellNear(map.Center, map, 9), map);
            Pawn victim = MakeColonist("Enid", map);
            victim.TakeDamage(Plain(DamageDefOf.Cut, 3f, attacker, victim.RaceProps.body.corePart));
            victim.Kill(null);
            int died = Find.TickManager.TicksGame;
            // The bite needs a distinct timestamp. Keep the saved clock at or after every wound.
            Find.TickManager.DebugSetTicksGame(died + 1);
            meal.Invoke(victim.Corpse, new object[] { eater, 0.01f, 0, 0f });
            Check(ListedWounds(victim).Any(h => Cause(h) is WoundCause cut && cut.Attacker == attacker.LabelShort && cut.Tick == died)
                && ListedWounds(victim).Any(h => Cause(h) is WoundCause bite && bite.Context == WoundContext.CorpseEaten
                    && bite.Tick == died + 1), "feeding one tick after death leaves the earlier cut and its attacker intact");

            // A mod adding a loss without a bite or naming an attacker during the meal
            // supplies different evidence. A second bite outside the meal has no eater.
            var missing = (Hediff_MissingPart)HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, victim, PartNamed(victim, "Arm"));
            int token = ActionContexts.Push(WoundContext.CorpseEaten, victim, source: eater);
            try
            {
                Check(OldWounds.Capture.Record(victim, missing, null, false).Context == WoundContext.None,
                    "a missing part without a bite does not identify the eater");
                missing.lastInjury = HediffDefOf.Bite;
                var hit = OldWounds.Capture.Record(victim, missing, Plain(DamageDefOf.Bite, 3f, attacker, missing.Part), false);
                Check(hit.Evidence == Evidence.Observed && hit.Attacker == attacker.LabelShort, "a separate named hit keeps its attacker during feeding");
            }
            finally { ActionContexts.PopTo(token); }
            Check(OldWounds.Capture.Record(victim, missing, null, false).Context == WoundContext.None,
                "a bite on a corpse outside feeding does not identify an eater");

            // Performer reads as a name, a number or a kind. PerformerNamed tells other mods which of them is a name, also
            // where a name reads like a number. Another mod can relabel the kind.
            Name moss = eater.Name;
            var eaters = new List<string>();
            foreach (Name name in new[] { moss, new NameSingle("Warg 3", numerical: true), new NameSingle("Warg 3"), null })
            {
                eater.Name = name;
                token = ActionContexts.Push(WoundContext.CorpseEaten, victim, source: eater);
                try
                {
                    WoundCause eaten = OldWounds.Capture.Record(victim, missing, null, false);
                    eaters.Add(eaten.Performer + " " + eaten.PerformerNamed);
                }
                finally
                {
                    ActionContexts.PopTo(token);
                    eater.Name = moss;
                }
            }
            Check(eaters.SequenceEqual(new[] { "Moss True", "Warg 3 False", "Warg 3 True", eater.KindLabel + " False" })
                && !new WoundCause { performerNamed = true }.PerformerNamed,
                "only an eater with a name of its own counts as named, and no performer does not", string.Join(", ", eaters));

            if (ModsConfig.AnomalyActive)
            {
                Pawn hidden = MakeAttacker("Shade", attacker.Faction);
                hidden.health.AddHediff(HediffDef.Named("HoraxianInvisibility"));
                hidden.mindState.lastBecameVisibleTick = -999999;
                hidden.mindState.lastBecameInvisibleTick = Find.TickManager.TicksGame - 100000;
                Check(hidden.IsHiddenFromPlayer(), "the second eater is hidden from the player");
                Pawn other = MakeColonist("Celia", map);
                other.Kill(null);
                meal.Invoke(other.Corpse, new object[] { hidden, 0.01f, 0, 0f });
                if (ModsConfig.IdeologyActive)
                {
                    int skull = ActionContexts.Push(WoundContext.SkullExtraction, other, source: hidden);
                    try
                    {
                        var head = HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, other, PartNamed(other, "Head"));
                        var cause = OldWounds.Capture.Record(other, head, null, false);
                        Check(cause.Context == WoundContext.SkullExtraction && cause.Performer == null && cause.performerIs == null
                            && cause.sourceId == -1, "skull extraction keeps no identity for a hidden worker");
                    }
                    finally { ActionContexts.PopTo(skull); }
                }
            }
        }

        private void LuciferiumCheck(Map map)
        {
            Pawn patient = MakeColonist("Arlo", map);
            var need = (Hediff_Addiction)patient.health.AddHediff(HediffDef.Named("LuciferiumAddiction"));
            need.Need.CurLevel = 0f;
            if (Check(need.Visible && need.CurStage.mtbDeathDestroysBrain, "Arlo's visible luciferium need is unmet"))
            {
                AccessTools.Method(typeof(Hediff), "DoMTBDeath").Invoke(need, null);
            }
            // A mod can remove another part during death. The method alone cannot
            // identify an arbitrary loss as a destroyed brain or power processor.
            var arm = HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, patient, PartNamed(patient, "Arm"));
            foreach (WoundContext action in new[] { WoundContext.Luciferium, WoundContext.PowerCellDepleted, WoundContext.SkullExtraction })
            {
                int token = ActionContexts.Push(action, patient, part: PartNamed(patient, "Brain"));
                try
                {
                    Check(OldWounds.Capture.Record(patient, arm, null, false).Context == WoundContext.None,
                        action + " ignores an unrelated missing arm");
                }
                finally { ActionContexts.PopTo(token); }
            }
        }

        private void AcidifierCheck(Map map)
        {
            Pawn patient = MakeColonist("Bram", map);
            patient.health.AddHediff(HediffDef.Named("DeathAcidifier"), patient.RaceProps.body.corePart);
            patient.Kill(null);
            var burn = HediffMaker.MakeHediff(HediffDef.Named("ChemicalBurn"), patient, patient.RaceProps.body.corePart);
            int token = ActionContexts.Push(WoundContext.DeathAcidifier, patient);
            try
            {
                var damage = Plain(DamageDefOf.Burn, 1f, null, burn.Part);
                Check(OldWounds.Capture.Record(patient, burn, damage, false).Context == WoundContext.None,
                    "a burn with its own damage is not a direct death acidifier injury");
            }
            finally { ActionContexts.PopTo(token); }
            Check(OldWounds.Capture.Record(patient, burn, null, false).Context == WoundContext.None,
                "a chemical burn after the acidifier has finished gets no implant cause");

            // The implant chooses parts at random. Repeat its direct addition on a
            // weakened finger so the game must replace the burn with a missing part.
            var set = patient.health.hediffSet;
            BodyPartRecord finger = set.GetNotMissingParts().First(p => p.def.defName == "Finger"
                && !set.hediffs.Any(h => h.Part == p));
            var cut = HediffMaker.MakeHediff(HediffDef.Named("Cut"), patient, finger);
            cut.Severity = set.GetPartHealth(finger) - 0.75f;
            patient.health.AddHediff(cut, finger);
            Check(set.GetPartHealth(finger) == 1 && MissingPart(patient, finger) == null,
                "the finger survives the cut with one point of health left");
            token = ActionContexts.Push(WoundContext.DeathAcidifier, patient);
            try { patient.health.AddHediff(burn.def, finger); }
            finally { ActionContexts.PopTo(token); }
            Check(Cause(MissingPart(patient, finger))?.Context == WoundContext.DeathAcidifier,
                "the missing finger still identifies the acidifier that burned it off", Parts(patient, finger));
        }

        private void DecayedHeartCheck(Map map)
        {
            Pawn patient = MakeColonist("Sable", map);
            var set = patient.health.hediffSet;
            BodyPartRecord heart = PartNamed(patient, "Heart");
            BodyPartRecord kidney = PartNamed(patient, "Kidney");
            Hediff disease = patient.health.AddHediff(HediffDefOf.OrganDecay, heart);
            var direct = HediffMaker.MakeHediff(HediffDefOf.Decayed, patient, heart);
            void During(BodyPartRecord part, Action action)
            {
                int token = ActionContexts.Push(WoundContext.OrganDecay, patient, part: part);
                try { action(); }
                finally { ActionContexts.PopTo(token); }
            }
            WoundContext Recorded() => OldWounds.Capture.Record(patient, direct, null, false).Context;
            During(heart, () => Check(Recorded() == WoundContext.None,
                "a decayed heart added to a living pawn is not the game's organ decay"));
            // The game deals decay damage only to the living. Another mod's hit on the body can look the same.
            var lost = (Hediff_MissingPart)HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, patient, heart);
            lost.lastInjury = HediffDef.Named("Cut");
            DamageInfo damage = Plain(DefDatabase<DamageDef>.GetNamed("Decayed"), 100f, null, heart);
            WoundContext Damaged() => OldWounds.Capture.Record(patient, lost, damage, false).Context;
            During(heart, () => Check(Damaged() == WoundContext.OrganDecay, "decay damage explains a living pawn's lost heart"));

            // At full severity the disease itself kills, before its component can destroy the heart.
            disease.Severity = disease.def.lethalSeverity;
            Check(patient.Dead && !set.hediffs.Contains(disease) && MissingPart(patient, heart) == null
                && set.hediffs.Count(h => h.def == HediffDefOf.Decayed && h.Part == heart) == 1,
                "organ decay in the heart kills Sable and leaves a decayed heart", Parts(patient, heart));
            During(kidney, () => Check(Recorded() == WoundContext.None, "decay in Sable's kidney cannot explain the decayed heart"));
            During(heart, () => Check(Damaged() == WoundContext.None, "decay damage to Sable's body is not the game's organ decay"));
            Check(Recorded() == WoundContext.None, "a decayed organ added after the decay has finished gets no cause");

            // An organ with little health left goes missing instead of showing the decay.
            var cut = HediffMaker.MakeHediff(HediffDef.Named("Cut"), patient, kidney);
            cut.Severity = set.GetPartHealth(kidney) - 0.75f;
            patient.health.AddHediff(cut, kidney);
            Check(set.GetPartHealth(kidney) == 1 && MissingPart(patient, kidney) == null, "the cut leaves Sable's kidney one point of health");
            During(kidney, () => patient.health.AddHediff(HediffDefOf.Decayed, kidney));
            Check(Cause(MissingPart(patient, kidney))?.Context == WoundContext.OrganDecay,
                "the missing kidney still identifies the decay that destroyed it", Parts(patient, kidney));
        }

        /// <summary>The decay destroys the last kidney while its owner lives, and the loss then kills them.</summary>
        private void LastKidneyCheck(Map map)
        {
            Pawn patient = MakeColonist("Vesper", map);
            var kidneys = patient.RaceProps.body.AllParts.Where(p => p.def.defName == "Kidney").ToList();
            patient.health.AddHediff(HediffDefOf.MissingBodyPart, kidneys[0]);
            Hediff disease = patient.health.AddHediff(HediffDefOf.OrganDecay, kidneys[1]);
            disease.Severity = disease.def.maxSeverity;
            Check(kidneys.Count == 2 && !patient.Dead, "Vesper lives with one kidney until the decay destroys it");
            disease.PostTickInterval(1);
            Check(patient.Dead && MissingPart(patient, kidneys[1])?.lastInjury == HediffDefOf.Decayed,
                "losing the last kidney to organ decay kills Vesper", Parts(patient, kidneys[1]));
        }

        /// <summary>The game adds no decayed heart for the accelerated form, so the body keeps the disease and has no wound.</summary>
        private void AcceleratedDecayCheck(Map map)
        {
            Pawn patient = MakeColonist("Thorne", map);
            Hediff disease = patient.health.AddHediff(HediffDefOf.OrganDecayCreepjoiner, PartNamed(patient, "Heart"));
            disease.Severity = disease.def.lethalSeverity;
            Check(patient.Dead, "accelerated organ decay in the heart kills Thorne");
        }

        private void SkullCheck(Map map, Pawn worker)
        {
            Pawn victim = MakeColonist("Otto", map);
            victim.Kill(null);
            Corpse corpse = victim.Corpse;
            map.designationManager.AddDesignation(new Designation(corpse, DesignationDefOf.ExtractSkull));
            var driver = new JobDriver_ExtractSkull { pawn = worker, job = JobMaker.MakeJob(JobDefOf.ExtractSkull, corpse) };
            var toils = (IEnumerable<Toil>)AccessTools.Method(typeof(JobDriver_ExtractSkull), "MakeNewToils").Invoke(driver, null);
            Toil finish = toils.Last();
            finish.actor = worker;
            finish.initAction();
            driver.ClearToils();
            Check(map.designationManager.DesignationOn(corpse, DesignationDefOf.ExtractSkull) == null,
                "the skull extraction job ran to completion");
        }

        private void RipscannerCheck(Map map)
        {
            IntVec3 cell = MiddleFirst(map, 55f).First(c =>
                CellRect.CenteredOn(c, 3).Cells.All(t => t.InBounds(map) && t.Standable(map) && t.GetFirstPawn(map) == null && t.GetEdifice(map) == null));
            var scanner = (Building_SubcoreScanner)GenSpawn.Spawn(ThingDef.Named("SubcoreRipscanner"), cell, map);
            scanner.SetFaction(Faction.OfPlayer);
            Pawn victim = MakeColonist("Kira", map);
            victim.DeSpawn();
            if (Check(scanner.innerContainer.TryAdd(victim) && scanner.Occupant == victim && scanner.DestroyOccupantBrain,
                "Kira is in the lethal scanner"))
            {
                int token = ActionContexts.Push(WoundContext.Ripscanner, victim, part: victim.health.hediffSet.GetBrain());
                try
                {
                    var lost = HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, victim, PartNamed(victim, "Arm"));
                    var cut = Plain(DamageDefOf.ExecutionCut, 2f, null, lost.Part);
                    Check(OldWounds.Capture.Record(victim, lost, cut, false).Context == WoundContext.None,
                        "an execution cut to the arm is not the ripscanner's brain injury");
                }
                finally { ActionContexts.PopTo(token); }
                scanner.EjectContents();
            }
        }

        private static Pawn DeathSubject(Map map, string kind, string name, Faction faction)
        {
            Pawn subject = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named(kind), faction, forceGenerateNewPawn: true));
            subject.Name = new NameTriple(name, name, LastName);
            GenSpawn.Spawn(subject, CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
            return subject;
        }

        private void PowerCellCheck(Map map, string kind, string name)
        {
            Pawn mech = DeathSubject(map, kind, name, Faction.OfMechanoids);
            var cell = mech.GetComp<CompMechPowerCell>();
            if (Check(cell != null && cell.Props.killWhenDepleted, kind + " has a lethal power cell"))
            {
                AccessTools.Field(typeof(CompMechPowerCell), "powerTicksLeft").SetValue(cell, 1);
                cell.CompTick();
                Check(cell.PowerTicksLeft == 0 && mech.Dead, kind + " dies on the last tick of power");
            }
        }

        private void HarbingerCheck(Map map)
        {
            Pawn victim = MakeColonist("Zola", map);
            victim.Kill(null);
            var feed = AccessTools.Method(typeof(CompHarbingerTreeConsumable), "GetNutritionFromCorpse");
            feed.Invoke(null, new object[] { victim.Corpse, false });
            Check(ListedWounds(victim).Count == 0 && ActionContexts.Depth == 0, "estimating nutrition leaves the corpse intact");
            int token = ActionContexts.Push(WoundContext.HarbingerTree, victim);
            try
            {
                var bite = (Hediff_MissingPart)HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, victim, PartNamed(victim, "Arm"));
                bite.lastInjury = HediffDefOf.Bite;
                Check(OldWounds.Capture.Record(victim, bite, null, false).Context == WoundContext.None,
                    "the harbinger tree ignores a part lost to a bite");
            }
            finally { ActionContexts.PopTo(token); }
            feed.Invoke(null, new object[] { victim.Corpse, true });
        }

        private void AwakeningCheck(Map map, Pawn attacker)
        {
            Pawn entity = DeathSubject(map, "Devourer", "Ember", Faction.OfEntities);
            BodyPartRecord brain = entity.health.hediffSet.GetBrain();
            int token = ActionContexts.BeginVoidAwakening(map);
            try
            {
                Check(attacker.Spawned && ActionContexts.PushHit(entity, Plain(DamageDefOf.Burn, 3f, null, entity.RaceProps.body.corePart)) == 0
                    && ActionContexts.PushHit(attacker, Plain(DamageDefOf.Burn, 3f, null, attacker.health.hediffSet.GetBrain())) == 0,
                    "Void Awakening ignores burns on another part or a non-entity");
                DamageInfo hit = Plain(DamageDefOf.Burn, 3f, attacker, brain);
                int inner = ActionContexts.PushHit(entity, hit);
                try
                {
                    var wound = HediffMaker.MakeHediff(HediffDef.Named("Burn"), entity, brain);
                    var caused = OldWounds.Capture.Record(entity, wound, hit, false);
                    Check(caused.Evidence == Evidence.Observed && caused.Attacker == attacker.LabelShort,
                        "a named hit during Void Awakening keeps its attacker");
                }
                finally { ActionContexts.PopTo(inner); }
            }
            finally { ActionContexts.PopTo(token); }
            Pawn carried = DeathSubject(map, "Devourer", "Cinder", Faction.OfEntities);
            HealthUtility.TryAnesthetize(carried);
            Check(carried.Downed && attacker.carryTracker.TryStartCarry(carried, 1, false) == 1
                && attacker.carryTracker.CarriedThing == carried && !carried.Spawned && carried.MapHeld == map
                && map.mapPawns.PawnsInFaction(Faction.OfEntities).Contains(carried),
                "the map lists Cinder among its entities while Mara carries the devourer");
            VoidAwakeningUtility.KillAllFreeEntities(map);
            Check(carried.Dead && carried.Corpse?.Spawned == true, "Void Awakening kills the carried devourer");
        }

        private void CheckDeathRecords(Map map, bool reload)
        {
            var pawns = AllTestPawns(map);
            Expect("Enid", WoundContext.CorpseEaten, "body part eaten by Moss after death", h => h is Hediff_MissingPart bite
                && bite.lastInjury == HediffDefOf.Bite, "Moss");
            Expect("Arlo", WoundContext.Luciferium, "unmet luciferium need", Brain);
            Expect("Bram", WoundContext.DeathAcidifier, "death acidifier", h => h.def.defName == "ChemicalBurn");
            Expect("Bram", WoundContext.DeathAcidifier, "death acidifier", h => h is Hediff_MissingPart lost
                && lost.Part.def.defName == "Finger" && lost.lastInjury?.defName == "ChemicalBurn");
            Expect("Sable", WoundContext.OrganDecay, "organ decay", h => h.def == HediffDefOf.Decayed && h.Part.def.defName == "Heart");
            Expect("Sable", WoundContext.OrganDecay, "organ decay", h => h is Hediff_MissingPart lost
                && lost.Part.def.defName == "Kidney" && lost.lastInjury == HediffDefOf.Decayed);
            Expect("Vesper", WoundContext.OrganDecay, "organ decay", h => h is Hediff_MissingPart lost
                && lost.lastInjury == HediffDefOf.Decayed, damage: "Decayed");
            if (ModsConfig.IdeologyActive)
            {
                Expect("Otto", WoundContext.SkullExtraction, "skull extraction by Mara",
                    h => h is Hediff_MissingPart && h.Part.def == BodyPartDefOf.Head, "Mara");
            }
            if (ModsConfig.BiotechActive)
            {
                Expect("Kira", WoundContext.Ripscanner, "subcore ripscanner", Brain, damage: "ExecutionCut");
                Expect("Flint", WoundContext.PowerCellDepleted, "power cell depleted", Processor);
            }
            if (ModsConfig.OdysseyActive)
            {
                Expect("Cobalt", WoundContext.PowerCellDepleted, "power cell depleted", Processor);
            }
            if (ModsConfig.AnomalyActive)
            {
                Expect("Celia", WoundContext.CorpseEaten, "body part eaten after death", h => h is Hediff_MissingPart bite
                    && bite.lastInjury == HediffDefOf.Bite);
                Expect("Zola", WoundContext.HarbingerTree, "digested by a harbinger tree",
                    h => h is Hediff_MissingPart eaten && eaten.lastInjury == HediffDefOf.Digested);
                Expect("Ember", WoundContext.VoidAwakening, "Void Awakening", Brain, damage: "Burn");
                Expect("Cinder", WoundContext.VoidAwakening, "Void Awakening", Brain, damage: "Burn");
                Pawn host = pawns.FirstOrDefault(p => ((NameTriple)p.Name).Nick == "Thorne");
                Hediff decay = host?.health.hediffSet.hediffs.FirstOrDefault(h => h.def == HediffDefOf.OrganDecayCreepjoiner);
                Check(host?.Dead == true && decay != null && ListedWounds(host).Count == 0 && Cause(decay) == null
                    && !Tip(decay, host).Contains("Cause:"),
                    (reload ? "after reload " : "") + "Thorne's body keeps the accelerated decay, with no wound and no cause",
                    host == null ? "no saved pawn" : string.Join("\n", host.health.hediffSet.hediffs.Select(Describe)));
            }

            bool Brain(Hediff h) => h is Hediff_MissingPart && h.Part.def.tags.Contains(BodyPartTagDefOf.ConsciousnessSource);
            bool Processor(Hediff h) => h is Hediff_MissingPart && h.Part.def.tags.Contains(BodyPartTagDefOf.BloodPumpingSource);

            void Expect(string name, WoundContext context, string line, Func<Hediff, bool> expected,
                string performer = null, string damage = null)
            {
                Pawn victim = pawns.FirstOrDefault(p => ((NameTriple)p.Name).Nick == name);
                var wounds = victim == null ? new List<Hediff>() : ListedWounds(victim);
                var matches = wounds.Where(expected).ToList();
                Check(victim?.Dead == true && matches.Count > 0 && matches.All(h =>
                    Cause(h) is WoundCause c && c.Evidence == Evidence.Contextual && c.Context == context
                    && c.Attacker == null && c.Doctor == null && c.Performer == performer && c.PerformerNamed == (performer != null) && c.damageDef == damage
                    && (performer != null || c.performerIs == null && c.sourceId == -1)
                    && c.Tick >= 0 && (reload || c.Tick == Find.TickManager.TicksGame) && c.Place == map.Parent.LabelCap
                    && c.hasLongitude && Tip(h, victim) is string tip && CountOf(tip, "Cause:") == 1 && tip.Split('\n').Contains("Cause: " + line)
                    && tip.Contains(GenDate.DateFullStringAt(c.absTick, Find.WorldGrid.LongLatOf(map.Tile))) && HasTimeSince(tip)
                    && tip.Contains("at " + c.Place)),
                    (reload ? "after reload " : "") + name + "'s corpse records " + line + " with its date and place",
                    victim == null ? "no saved pawn" : string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, victim))));
                if (!reload && matches.Count > 0)
                {
                    Sample(context.ToString(), Tip(matches[0], victim));
                }
            }
        }
    }
}
