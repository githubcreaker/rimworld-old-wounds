using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
                HiddenLossCheck(map, attacker);
                CopiedLossCheck(map, attacker);
                DiseaseChecks(map, doctor, attacker);
                if (ModsConfig.BiotechActive)
                {
                    SprayCheck(map, "Proj_Acid", "acid spray", "Mica", "Brin");
                }
                if (ModsConfig.OdysseyActive)
                {
                    SprayCheck(map, "Proj_SludgeSpray", "sludge spew", "Silt", "Mud");
                    SprayCheck(map, "Proj_StrongSludgeSpray", "egg spew", "Hatch", "Brood");
                }
                if (ModsConfig.AnomalyActive)
                {
                    PsychicRitualChecks(map, attacker);
                    DevourerCheck(map);
                    SprayCheck(map, "Proj_CorrosiveFluid", "corrosive spray", "Nila", "Fenn");
                    CaptiveChecks(map, doctor, attacker);
                    OrganDecayCheck(map, "Wren", HediffDefOf.OrganDecayCreepjoiner);
                    RegenerationCheck(map, attacker);
                    OldArmCheck(map, attacker);
                    DarknessCheck(map, attacker);
                    // Combat Extended's armor lets a hit that names no one through.
                    if (!WithCombatExtended)
                    {
                        ArmoredDarknessCheck(map);
                    }
                }
                OrganDecayCheck(map, "Milo", HediffDefOf.OrganDecay);
                if (ModsConfig.IdeologyActive)
                {
                    ReturningScarCheck(attacker);
                }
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
        /// A pawn the game brings back gets the scars their ideoligion asks for by then. They say what they are, with no date,
        /// as they are from while the pawn was away. The wounds and the scar the pawn left with keep their records.
        /// </summary>
        private void ReturningScarCheck(Pawn attacker)
        {
            Pawn pawn = PawnWhoLeft("Heron", attacker.Faction);
            AskingForScars(pawn, () =>
            {
                pawn.TakeDamage(Plain(DamageDefOf.Cut, 3f, attacker, PartNamed(pawn, "Leg")));
                JobDriver_Scarify.Scarify(pawn, JobDriver_Scarify.GetPartsToApplyOn(pawn).First(p => JobDriver_Scarify.AvailableOnNow(pawn, p)));
                var before = ListedWounds(pawn).ToDictionary(h => h, h => Fields(Cause(h)));
                PawnGenerator.RedressPawn(pawn, new PawnGenerationRequest(pawn.kindDef, pawn.Faction, forceNoGear: true));
                var after = ListedWounds(pawn);
                var scars = after.Where(h => !before.ContainsKey(h)).ToList();
                CheckOldScars(scars, pawn, "the scars a returning pawn got while away have a cause and no date");
                // A removed wound keeps its record for as long as something holds the wound, so it has to be there too.
                Check(before.Count == 2 && before.All(b => after.Contains(b.Key) && Fields(Cause(b.Key)) == b.Value) && before.Keys.All(h => Cause(h).Tick >= 0),
                    "the cut and the scar the pawn left with are still there, with their dates", string.Join("; ", after.Select(Describe)));
                JobDriver_Scarify.Scarify(pawn, PartNamed(pawn, "Torso"));
                Hediff later = ListedWounds(pawn).Except(after).SingleOrDefault();
                Check(Cause(later) is WoundCause l && l.Evidence == Evidence.Contextual && l.Context == WoundContext.Scarification && l.Tick >= 0,
                    "a scar the pawn gets after coming back is dated", Describe(later));
                if (scars.Count > 0)
                {
                    Sample("a returning pawn's scar", Tip(scars[0], pawn));
                }
            });
        }

        private void CheckOldScars(List<Hediff> scars, Pawn pawn, string description) =>
            Check(scars.Count > 0 && scars.All(h => h.def == HediffDefOf.Scarification && Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting
                && c.Context == WoundContext.Scarification && c.Tick == -1 && c.Place == null && c.Performer == null
                && Tip(h, pawn) is string tip && tip.EndsWith("Cause: ritual scarification", StringComparison.Ordinal)),
                description, string.Join("\n", scars.Select(h => Describe(h) + "\n" + Tip(h, pawn))));

        /// <summary>A pawn of this faction kept in the world with no wounds, old enough for scars and not opposed to them.</summary>
        private static Pawn PawnWhoLeft(string name, Faction faction)
        {
            Pawn pawn = null;
            for (int i = 0; i < 50 && (pawn?.Ideo == null || pawn.story.traits.HasTrait(TraitDefOf.Wimp)); i++)
            {
                pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(faction), faction, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, forceNoGear: true));
            }
            pawn.Name = new NameTriple(name, name, LastName);
            pawn.health.Reset();
            Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
            return pawn;
        }

        /// <summary>Runs an action while this pawn's ideoligion, and the colony's, ask for scars they didn't ask for before.</summary>
        private static void AskingForScars(Pawn pawn, Action action)
        {
            var required = AccessTools.Field(typeof(Ideo), "requiredScarsCached");
            var added = new List<(Ideo ideo, Precept precept)>();
            void Ask(Ideo ideo, string precept)
            {
                added.Add((ideo, PreceptMaker.MakePrecept(DefDatabase<PreceptDef>.GetNamed(precept))));
                ideo.PreceptsListForReading.Add(added[added.Count - 1].precept);
                required.SetValue(ideo, -1);
            }
            try
            {
                // The game picks parts for scars only where the colony's own ideoligion asks for them too.
                Ask(pawn.Ideo, "Scarification_Extreme");
                Ask(Faction.OfPlayer.ideos.PrimaryIdeo, "Scarification_Minor");
                action();
            }
            finally
            {
                foreach (var (ideo, precept) in added)
                {
                    ideo.PreceptsListForReading.Remove(precept);
                    required.SetValue(ideo, -1);
                }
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
            StopRegenerating(patient);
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

        // What the game's battle sentence says of a part shot off. A set text can be checked again after the reload.
        private static string LossSentence(string by, BodyPartRecord part) => by + " shot off Sorrel's " + part.Label + ".";

        /// <summary>
        /// Linnet shoots off three fingers. Two of them lose their records, as if lost before the mod was added, one with a
        /// battle sentence and one without. Siskin shoots off the hand an hour later and Zed the arm an hour after that. The
        /// game makes new conditions for the parts already missing each time, without its battle sentence. With Anomaly a
        /// duplicate loses the same parts. The parts grow back only after the reload.
        /// </summary>
        private void EarlierLossCheck(Map map, Pawn attacker)
        {
            Pawn patient = MakeColonist("Sorrel", map);
            BodyPartRecord arm = PartNamed(patient, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            Pawn linnet = MakeAttacker("Linnet", attacker.Faction);
            Pawn siskin = MakeAttacker("Siskin", attacker.Faction);
            var entries = new List<LogEntry>();
            string finger = Fields(Cause(Lose(hand.parts[0], linnet)));
            Hediff old = Lose(hand.parts[1], linnet);
            Hediff unlogged = ShootOff(patient, hand.parts[2], linnet, rifle);
            if (!Check(finger.Contains("Linnet") && old != null && unlogged != null, "Sorrel loses three fingers", Parts(patient, arm)))
            {
                return;
            }
            OldWounds.WoundCauses.Remove(old);
            OldWounds.WoundCauses.Remove(unlogged);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            string shot = Fields(Cause(Lose(hand, siskin)));
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            Hediff_MissingPart lost = Lose(arm, attacker);
            Check(Cause(lost)?.Attacker == attacker.LabelShort && ListedWounds(patient).Count == 1 && Kept(patient),
                "the hand and the finger Sorrel lost before the arm keep their own records under it", Parts(patient, arm));
            int armTick = Find.TickManager.TicksGame;
            Check(CheckEarlierTooltips(patient, map, armTick, out string tips) && patient.health.hediffSet.hediffs.All(h => h == lost
                || h.combatLogEntry == null), "each part Sorrel lost before the arm keeps its battle sentence and date, and no battle log entry", tips);
            if (ModsConfig.AnomalyActive)
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(patient);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(patient.Position, map, 3), map);
                Check(Fields(Cause(MissingPart(copy, arm))) == Fields(Cause(lost)) && Kept(copy) && CheckEarlierTooltips(copy, map, armTick, out tips),
                    "Sorrel's duplicate keeps them too, without the sentences, which the game doesn't copy", tips);
            }
            GC.KeepAlive(entries);

            Hediff_MissingPart Lose(BodyPartRecord part, Pawn by)
            {
                Hediff_MissingPart missing = ShootOff(patient, part, by, rifle);
                if (missing != null)
                {
                    entries.Add(new BattleLogEntry_RangedImpact(by, patient, patient, rifle, rifle.Verbs[0].defaultProjectile, null));
                    missing.combatLogEntry = new Verse.WeakReference<LogEntry>(entries.Last());
                    missing.combatLogText = LossSentence(by.LabelShort, part);
                }
                return missing;
            }

            bool Kept(Pawn pawn) => Fields(Cause(MissingPart(pawn, hand))) == shot && shot.Contains("Siskin")
                && Fields(Cause(MissingPart(pawn, hand.parts[0]))) == finger
                && hand.parts.Skip(1).Take(2).All(p => Cause(MissingPart(pawn, p)) is WoundCause unknown && unknown.Evidence == Evidence.BeforeMod
                    && unknown.Tick < 0 && unknown.Merges == 0)
                && Cause(MissingPart(pawn, hand.parts[3])) == null;
        }

        /// <summary>
        /// The tooltips of the hand and the first three fingers: who took each and when, and no other date. The last two
        /// fingers went with the hand, and say so once it is back.
        /// </summary>
        private static bool CheckEarlierTooltips(Pawn pawn, Map map, int armTick, out string tips)
        {
            BodyPartRecord arm = PartNamed(pawn, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            int handTick = armTick - GenDate.TicksPerHour;
            int fingerTick = armTick - 2 * GenDate.TicksPerHour;
            bool copy = pawn.IsDuplicate;
            var all = new List<string>();
            bool handBack = MissingPart(pawn, hand) == null;
            bool right = Named(hand.parts[0], "Linnet", hand.parts[0], fingerTick)
                & FromBefore(hand.parts[1], copy ? null : LossSentence("Linnet", hand.parts[1])) & FromBefore(hand.parts[2], null)
                & (handBack || Named(hand, "Siskin", hand, handTick));
            foreach (BodyPartRecord with in hand.parts.Skip(3))
            {
                right &= handBack ? Named(with, "Siskin", hand, handTick) : MissingPart(pawn, with) != null && Cause(MissingPart(pawn, with)) == null;
            }
            tips = string.Join("\n", all);
            return right;

            bool Named(BodyPartRecord part, string attacker, BodyPartRecord shot, int tick)
            {
                Hediff_MissingPart missing = MissingPart(pawn, part);
                string tip = Read(missing);
                return Cause(missing) is WoundCause c && c.Attacker == attacker && c.Tick == tick && CountOf(tip, "Cause:") == 1
                    && tip.Contains(copy ? "Cause: " + attacker + " (" : "Cause: " + LossSentence(attacker, shot))
                    && tip.Contains(GenDate.DateFullStringAt(c.absTick, Find.WorldGrid.LongLatOf(map.Tile))) && DatesIn(tip) == 1
                    && (copy ? HasTimeSince(tip) : HasOneTimeSince(tip)) && !tip.Contains("On record for");
            }

            // The game adds a copy's conditions as it makes the copy, just after the arm was lost.
            bool FromBefore(BodyPartRecord part, string sentence)
            {
                Hediff_MissingPart missing = MissingPart(pawn, part);
                string tip = Read(missing);
                int added = copy ? armTick : fingerTick;
                if (missing?.tickAdded != added || CountOf(tip, "Cause:") != 1 || DatesIn(tip) != 0)
                {
                    return false;
                }
                // Nothing may follow either way.
                if (WhoShotLoaded && sentence != null)
                {
                    return Regex.IsMatch(tip.TrimEnd(), Regex.Escape("Cause: " + sentence) + @"\nOccurred [^\n()]+ ago\.?$");
                }
                string onRecord = Strip(OldWounds.TimeLine.OnRecord(OldWounds.TimeLine.Settings, Find.TickManager.TicksGame - added));
                return tip.TrimEnd().EndsWith("Cause: " + (sentence ?? "not recorded") + (onRecord == null ? "" : "\n" + onRecord));
            }

            string Read(Hediff_MissingPart missing)
            {
                string tip = missing == null ? "not missing" : Tip(missing, pawn);
                all.Add(Describe(missing) + " added=" + missing?.tickAdded + "\n" + tip);
                return tip;
            }
        }

        // How many calendar dates a tooltip has: each has the name of its quadrum.
        private static int DatesIn(string tip) => Enum.GetValues(typeof(Quadrum)).Cast<Quadrum>().Where(q => q != Quadrum.Undefined).Sum(q => CountOf(tip, q.Label()));

        private void CheckEarlierLossAfterReload(Map map)
        {
            var pawns = AllTestPawns(map).Where(p => ((NameTriple)p.Name).Nick == "Sorrel").ToList();
            Check(pawns.Count == (ModsConfig.AnomalyActive ? 2 : 1), "Sorrel is in the saved colony, with a duplicate under Anomaly", pawns.Count.ToString());
            foreach (Pawn pawn in pawns)
            {
                string who = pawn.IsDuplicate ? "Sorrel's duplicate" : "Sorrel";
                BodyPartRecord arm = PartNamed(pawn, "Arm");
                BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
                int armTick = Cause(MissingPart(pawn, arm))?.Tick ?? -1;
                Check(CheckEarlierTooltips(pawn, map, armTick, out string tips), "after reload the parts " + who + " lost before the arm still say who took each and when", tips);
                if (!ModsConfig.AnomalyActive)
                {
                    continue;
                }
                pawn.health.AddHediff(HediffDefOf.VoidTouched);
                GrowUntilBack(pawn, arm);
                Check(MissingPart(pawn, arm) == null && pawn.health.hediffSet.GetMissingPartsCommonAncestors().Any(m => m.Part == hand)
                    && CheckEarlierTooltips(pawn, map, armTick, out tips), "with the arm back, the tab lists " + who + "'s hand with its own cause", Parts(pawn, arm) + "\n" + tips);
                Hediff_MissingPart lostHand = MissingPart(pawn, hand);
                string shot = Fields(Cause(lostHand));
                string sentence = lostHand?.combatLogText;
                GrowUntilBack(pawn, hand);
                StopRegenerating(pawn);
                List<BodyPartRecord> listed = pawn.health.hediffSet.GetMissingPartsCommonAncestors().Select(m => m.Part).ToList();
                Check(MissingPart(pawn, hand) == null && hand.parts.All(listed.Contains) && CheckEarlierTooltips(pawn, map, armTick, out tips)
                    && shot.Contains("Siskin") && hand.parts.Skip(3).Select(p => MissingPart(pawn, p)).All(m => Fields(Cause(m)) == shot && m.combatLogText == sentence),
                    "with the hand back, the tab lists " + who + "'s fingers: those lost with it name Siskin, and the others keep their own", Parts(pawn, arm) + "\n" + tips);
            }
        }

        private static void GrowUntilBack(Pawn pawn, BodyPartRecord part)
        {
            for (int i = 0; i < 10 && MissingPart(pawn, part) != null && GrowBack(pawn) is Hediff grown; i++)
            {
                pawn.health.RemoveHediff(grown);
            }
        }

        /// <summary>
        /// Once a check of regeneration is done. A pawn saved with it would go on growing parts back as soon as the game
        /// runs, and the reload would find other wounds than were saved. SaveColony checks that none does.
        /// </summary>
        private static void StopRegenerating(Pawn pawn) => pawn.health.RemoveHediff(pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.VoidTouched));

        /// <summary>An arm from before the mod, with only the game's sentence, gives that and its time to the hand it took.</summary>
        private void OldArmCheck(Map map, Pawn attacker)
        {
            Pawn patient = MakeColonist("Yarrow", map);
            patient.health.AddHediff(HediffDefOf.VoidTouched);
            BodyPartRecord arm = PartNamed(patient, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            Hediff_MissingPart lost = ShootOff(patient, arm, attacker, ThingDef.Named("Gun_AssaultRifle"));
            lost.combatLogText = "Zed shot off Yarrow's arm.";
            OldWounds.WoundCauses.Remove(lost);
            int added = lost.tickAdded;
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            GrowUntilBack(patient, arm);
            StopRegenerating(patient);
            Hediff_MissingPart under = MissingPart(patient, hand);
            string tip = under == null ? "" : Tip(under, patient);
            Check(MissingPart(patient, arm) == null && under != null && Cause(under) == null && under.tickAdded == added
                && CountOf(tip, "Zed shot off Yarrow's arm.") == 1 && OnRecordShown(tip),
                "the hand lost with an arm from before the mod keeps the game's sentence for it", tip);
        }

        /// <summary>
        /// Two fingers lost under conditions that can be hidden, as another mod's, with a sentence written while they were:
        /// one with its hidden marker, one saved without the mod. The hand is lost an hour later, under the game's own
        /// condition, which can't be hidden. Neither the sentence nor the time of the hidden losses may show on that, also
        /// once its marker is gone, as after a save made without the mod: only the time since the hand went. With Anomaly
        /// the same for a hand lost hidden, whose fingers show once the arm above it and the hand grow back, and for one that
        /// grows back with no arm lost. The def is the test's own, and gone with the hand and the arm.
        /// </summary>
        private void HiddenLossCheck(Map map, Pawn attacker)
        {
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            HediffDef shy = new HediffDef
            {
                defName = "OWTest_ShyLoss",
                label = "shy loss",
                hediffClass = typeof(Hediff_MissingPart),
                injuryProps = HediffDefOf.MissingBodyPart.injuryProps,
                initialSeverity = 0.1f,
                maxSeverity = 1f,
                stages = new List<HediffStage> { new HediffStage { becomeVisible = false }, new HediffStage { minSeverity = 0.5f } },
            };
            Pawn patient = MakeColonist("Vetch", map);
            BodyPartRecord hand = PartNamed(patient, "Arm").parts.First(p => p.def.defName == "Hand");
            var losses = hand.parts.Take(2).Select(p => LoseHidden(patient, p)).ToList();
            Forget(losses[1]);
            PassHour();
            ShootOff(patient, hand, attacker, rifle);
            int handTick = Find.TickManager.TicksGame;
            PassHour();
            var after = hand.parts.Take(2).Select(p => MissingPart(patient, p)).ToList();
            string tips = string.Join("\n", after.Select(h => Read(h, patient)));
            Check(losses.All(h => h != null && h.Visible) && after.All(h => ShowsNoOnset(h, patient, handTick) && !Tip(h, patient).Contains("On record for"))
                && Cause(after[0])?.Evidence == Evidence.Hidden && Cause(after[1])?.Evidence == Evidence.Unrecorded,
                "a sentence written while a lost part's condition was hidden stays hidden once the hand is lost", tips);
            CheckWithoutRecords(after, patient, handTick, "with their records gone too, those fingers say only how long ago the hand was lost");
            if (!ModsConfig.AnomalyActive)
            {
                return;
            }

            Pawn grower = MakeColonist("Sedge", map);
            grower.health.AddHediff(HediffDefOf.VoidTouched);
            BodyPartRecord arm = PartNamed(grower, "Arm");
            hand = arm.parts.First(p => p.def.defName == "Hand");
            Hediff lostHand = LoseHidden(grower, hand);
            PassHour();
            ShootOff(grower, arm, attacker, rifle);
            int armTick = Find.TickManager.TicksGame;
            PassHour();
            GrowUntilBack(grower, arm);
            GrowUntilBack(grower, hand);
            StopRegenerating(grower);
            if (FingersStillMissing(grower))
            {
                Check(lostHand != null && lostHand.Visible && MissingPart(grower, hand) == null
                    && after.All(h => ShowsNoOnset(h, grower, armTick) && Cause(h)?.Evidence == Evidence.Hidden),
                    "the fingers lost with a hand whose condition was hidden say nothing of it once it is back", string.Join("\n", after.Select(h => Read(h, grower))));
                CheckWithoutRecords(after, grower, armTick, "with their records gone, those fingers say only how long ago the arm was lost");
            }

            // The hand alone, from before the mod. The game gave its fingers the hand's condition, not its own, so they may
            // have been hidden as well. Shown since, they say nothing of when, and nor do the game's own conditions once the
            // hand is lost again.
            Pawn again = MakeColonist("Madder", map);
            again.health.AddHediff(HediffDefOf.VoidTouched);
            hand = PartNamed(again, "Arm").parts.First(p => p.def.defName == "Hand");
            lostHand = LoseHidden(again, hand);
            Forget(MissingPart(again, hand));
            int onset = Find.TickManager.TicksGame;
            PassHour();
            GrowUntilBack(again, hand);
            StopRegenerating(again);
            bool stillMissing = FingersStillMissing(again);
            if (stillMissing)
            {
                after.ForEach(h => h.Severity = 0.6f);
                Check(lostHand != null && MissingPart(again, hand) == null && after.All(h => h.def == shy && h.Visible && h.tickAdded == onset
                    && h.combatLogText.NullOrEmpty() && DatesIn(Tip(h, again)) == 0 && !Tip(h, again).Contains("On record for")),
                    "the fingers of a hand that was lost hidden and grew back say nothing of when", string.Join("\n", after.Select(h => Read(h, again))));
            }
            // Also takes the test's own condition off every finger, before the save.
            ShootOff(again, hand, attacker, rifle);
            if (!stillMissing)
            {
                return;
            }
            handTick = Find.TickManager.TicksGame;
            PassHour();
            after = hand.parts.Select(p => MissingPart(again, p)).ToList();
            Check(after.All(h => ShowsNoOnset(h, again, handTick) && !Tip(h, again).Contains("On record for")),
                "nor once that hand is lost again", string.Join("\n", after.Select(h => Read(h, again))));
            CheckWithoutRecords(after, again, handTick, "with their records gone, those fingers say only how long ago the hand was lost again");

            // Hidden when it is added and when the game's sentence is written, and shown since.
            Hediff LoseHidden(Pawn pawn, BodyPartRecord part)
            {
                Hediff loss = pawn.health.AddHediff(shy, part);
                bool marked = !loss.Visible && Cause(loss)?.Evidence == Evidence.Hidden;
                loss.combatLogText = "A secret person took it.";
                loss.Severity = 0.6f;
                return marked ? loss : null;
            }

            void PassHour() => Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);

            void Forget(Hediff h)
            {
                if (h != null)
                {
                    OldWounds.WoundCauses.Remove(h);
                }
            }

            // Another mod can give the fingers back with the hand, which leaves nothing to read.
            bool FingersStillMissing(Pawn pawn)
            {
                after = hand.parts.Select(p => MissingPart(pawn, p)).ToList();
                return Check(after.All(h => h != null), "once " + pawn.LabelShort + "'s hand is back, its fingers are still missing",
                    string.Join(", ", hand.parts.Where(p => MissingPart(pawn, p) == null).Select(p => p.Label)) + " came back too");
            }

            string Read(Hediff h, Pawn pawn) => Describe(h) + " added=" + h?.tickAdded + "\n" + (h == null ? "" : Tip(h, pawn));

            bool ShowsNoOnset(Hediff h, Pawn pawn, int added) => h != null && h.def == HediffDefOf.MissingBodyPart && h.Visible && h.combatLogText.NullOrEmpty()
                && h.tickAdded == added && !Tip(h, pawn).Contains("secret person") && DatesIn(Tip(h, pawn)) == 0;

            // As in a colony saved once without the mod. The records go back on, for the reload.
            void CheckWithoutRecords(List<Hediff_MissingPart> lost, Pawn pawn, int added, string what)
            {
                string expected = "Cause: not recorded\n" + Strip(OldWounds.TimeLine.OnRecord(OldWounds.TimeLine.Settings, Find.TickManager.TicksGame - added));
                var records = lost.Select(h => h == null ? null : Cause(h)).ToList();
                lost.ForEach(Forget);
                Check(expected.Contains("On record for") && lost.All(h => ShowsNoOnset(h, pawn, added) && Tip(h, pawn).TrimEnd().EndsWith(expected)), what,
                    string.Join("\n", lost.Select(h => Read(h, pawn))));
                for (int i = 0; i < lost.Count; i++)
                {
                    if (records[i] != null)
                    {
                        OldWounds.WoundCauses.Set(lost[i], records[i]);
                    }
                }
            }
        }

        /// <summary>
        /// Another mod copies the loss of an arm onto a pawn with losses of their own. Those keep their records, and a finger
        /// that went with the pawn's own hand takes nothing from the other pawn's. A pawn still whole gets the copied ones.
        /// </summary>
        private void CopiedLossCheck(Map map, Pawn attacker)
        {
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            Pawn siskin = MakeAttacker("Siskin", attacker.Faction);
            Pawn linnet = MakeAttacker("Linnet", attacker.Faction);
            Pawn source = MakeColonist("Fern", map);
            Pawn injured = MakeColonist("Bracken", map);
            Pawn whole = MakeColonist("Teasel", map);
            BodyPartRecord arm = PartNamed(source, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            string fingerShot = Fields(Cause(ShootOff(source, hand.parts[0], linnet, rifle)));
            Hediff_MissingPart own = ShootOff(injured, hand, siskin, rifle);
            own.combatLogText = "Siskin shot off Bracken's hand.";
            string handShot = Fields(Cause(own));
            Hediff_MissingPart lost = ShootOff(source, arm, attacker, rifle);
            foreach (Pawn pawn in new[] { injured, whole })
            {
                Hediff copy = HediffMaker.MakeHediff(lost.def, pawn, arm);
                copy.CopyFrom(lost);
                pawn.health.AddHediff(copy, arm);
            }
            Hediff_MissingPart after = MissingPart(injured, hand);
            Check(Cause(MissingPart(injured, arm))?.Attacker == attacker.LabelShort && Fields(Cause(after)) == handShot && handShot.Contains("Siskin")
                && after.combatLogText == "Siskin shot off Bracken's hand." && Cause(MissingPart(injured, hand.parts[0])) == null,
                "a copied lost arm leaves the hand Bracken lost earlier its own cause and sentence", Parts(injured, arm));
            Check(Cause(MissingPart(whole, arm))?.Attacker == attacker.LabelShort && Cause(MissingPart(whole, hand)) == null
                && Fields(Cause(MissingPart(whole, hand.parts[0]))) == fingerShot && fingerShot.Contains("Linnet"),
                "on a pawn still whole it brings the losses the other pawn had under it", Parts(whole, arm));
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
            Check(stray.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.Context == WoundContext.None
                && Tip(h, victim).Contains("Cause: not recorded")) && ActionContexts.Depth == 0,
                "another mod's anonymous hits and bruise inside that attack say nothing of the darkness", all);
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
                // The bruise the test added inside the attack is blunt too, but tended.
                if (!WithCombatExtended)
                {
                    Expect("Murk", WoundContext.UnnaturalDarkness, "unnatural darkness", h => Cause(h)?.damageDef == "Blunt" && !h.IsTended());
                }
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
            // A small burn can heal to zero on the save tick and disappear on the first tick after loading.
            // Once its actual damage has been checked, keep each burn large enough for the reload comparison.
            foreach (var injury in wounds.Except(before).OfType<Hediff_Injury>())
            {
                injury.Severity = Math.Max(injury.Severity, 2f);
            }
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

        private void SprayCheck(Map map, string projectile, string ability, string patient, string shooter)
        {
            bool Open(IntVec3 cell) => cell.InBounds(map) && cell.Standable(map) && cell.GetThingList(map).Count == 0;
            if (!Check(TryFindMeleeCells(MiddleFirst(map, 35f), Open, out IntVec3 target, out IntVec3 from),
                    "two empty cells for " + ability))
            {
                return;
            }
            Pawn victim = MakeColonist(patient, map, position: target);
            // Isolate each real liquid projectile from the gene, animal or mutant that fires it.
            Pawn launcher = MakeColonist(shooter, map, position: from);
            // The spray targets cells. A direct hit on a pawn would exclude it from the liquid's splash.
            var fluid = (Projectile_Liquid)GenSpawn.Spawn(ThingDef.Named(projectile), from, map);
            fluid.Launch(launcher, target, target, ProjectileHitFlags.IntendedTarget);
            PastArmor(victim, () =>
            {
                for (int i = 0; i < 120 && fluid.Spawned; i++)
                {
                    fluid.DoTick();
                }
            });
            Check(fluid.Destroyed, ability + " reaches " + patient + "'s cell");
            AcidWounds(victim, launcher, shooter, ability);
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
                    && c.Place == victim.MapHeld.Parent.LabelCap && c.WeaponDef == null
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
