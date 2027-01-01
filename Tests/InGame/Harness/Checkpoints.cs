using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Planet;
using RimWorldTests;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
        /// <summary>
        /// Ask the same warning list as the Mods page. Hide Harmony from the dependency lookup in memory only.
        /// The assemblies stay loaded and the test never saves the temporary mod selection.
        /// </summary>
        private void HarmonyDependencyChecks()
        {
            const string id = "brrainz.harmony";
            ModMetaData mod = ModLister.GetActiveModWithIdentifier("githubcreaker.oldwounds", ignorePostfix: true);
            ModDependency dependency = mod.Dependencies.Single(d => string.Equals(d.packageId, id, StringComparison.OrdinalIgnoreCase));
            string expected = "ModUnsatisfiedDependency".Translate("Harmony");
            string Warning() => ModsConfig.GetModWarnings()[mod.PackageId];
            string before = Warning();
            Check(dependency.IsSatisfied && dependency.displayName == "Harmony" && !before.Contains(expected),
                "the Mods page accepts Old Wounds with Harmony active", before);

            List<string> original = ModsConfig.ActiveModsInLoadOrder.Select(m => m.PackageId).ToList();
            Dictionary<string, List<ModMetaData>> installed = (Dictionary<string, List<ModMetaData>>)
                AccessTools.Field(typeof(ModLister), "modsByPackageIdIgnorePostfix").GetValue(null);
            List<ModMetaData> copies = installed[id];
            try
            {
                ModsConfig.SetActiveToList(original.Where(p => !copies.Any(m => m.PackageId == p)).ToList());
                installed.Remove(id);
                string warning = Warning();
                Check(ModLister.GetModWithIdentifier(id, ignorePostfix: true) == null && !dependency.IsSatisfied
                    && dependency.Tooltip.Contains("ContentNotInstalled".Translate().RawText) && warning.Contains(expected),
                    "the Mods page names Harmony as missing from Old Wounds and marks it as not installed", warning);
            }
            finally
            {
                installed[id] = copies;
                ModsConfig.SetActiveToList(original);
            }
            Check(dependency.IsSatisfied && Warning() == before && ModsConfig.ActiveModsInLoadOrder.Select(m => m.PackageId).SequenceEqual(original),
                "restoring Harmony clears the dependency warning and keeps the original load order");
        }

        private static Hediff ArmGunshot(Pawn pawn)
        {
            Hediff wound = pawn.health.AddHediff(HediffDef.Named("Gunshot"), PartNamed(pawn, "Arm"));
            wound.Severity = 2f;
            wound.TryGetComp<HediffComp_GetsPermanent>().IsPermanent = true;
            return wound;
        }

        private void AttackerHealthCheck(Faction enemy)
        {
            // Recreate Ash's generated conditions before the reset, then give the attacker a scar we mean to keep.
            bool seeded = false;
            Pawn attacker = MakeAttacker("AshCheck", enemy, pawn =>
            {
                pawn.health.Reset();
                Hediff old = ArmGunshot(pawn);
                Hediff cancer = pawn.health.AddHediff(HediffDefOf.Carcinoma, old.Part);
                cancer.Severity = 1.918111f;
                seeded = old.IsPermanent() && cancer.CurStage.destroyPart;
            });
            Check(seeded && attacker.ageTracker.AgeBiologicalYears == 30 && attacker.ageTracker.AgeChronologicalYears == 30
                && attacker.health.hediffSet.hediffs.Count == 0 && Find.WorldPawns.Contains(attacker),
                "a test attacker enters the world at 30 without the generated gunshot or destructive carcinoma");
            ArmGunshot(attacker);
        }

        private void CheckAttackerHealthAfterLoad()
        {
            Pawn attacker = Find.WorldPawns.AllPawnsAlive.SingleOrDefault(p => IsTestPawn(p) && ((NameTriple)p.Name).Nick == "AshCheck");
            if (!Check(attacker != null, "the test attacker with the arm scar is still in the world after reload")) return;
            BodyPartRecord arm = PartNamed(attacker, "Arm");
            Hediff scar = attacker.health.hediffSet.hediffs.FirstOrDefault(h => h.Part == arm && h.def == HediffDef.Named("Gunshot"));
            attacker.health.HealthTickInterval(15);
            Check(scar != null && scar.IsPermanent() && attacker.health.hediffSet.hediffs.Contains(scar)
                && !attacker.health.hediffSet.PartIsMissing(arm) && !attacker.health.hediffSet.HasHediff(HediffDefOf.Carcinoma),
                "after reload a health update leaves the attacker's arm and deliberate gunshot scar intact");
        }

        // Offer the same parent to each naming request and to an ordinary request immediately after it.
        [ThreadStatic] private static Pawn namingCandidate;
        [ThreadStatic] private static bool nameOnly;

        private static void OfferParent(ref PawnGenerationRequest request)
        {
            if (request.KindDef != PawnKindDefOf.Drifter || namingCandidate == null) return;
            request.Faction = namingCandidate.Faction;
            request.MinChanceToRedressWorldPawn = 1f;
            request.RedressValidator = pawn => pawn == namingCandidate;
            nameOnly = request.ForceGenerateNewPawn && !request.CanGeneratePawnRelations;
        }

        private const string FamilyName = "Testfamily"; // Deliberately outside the harness's usual protection.

        private void NamingFamily()
        {
            Faction faction = FactionUtility.DefaultFactionFrom(PawnKindDefOf.Drifter.defaultFactionDef);
            Pawn Relative(string name, Gender gender, int age)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Drifter, faction,
                    forceGenerateNewPawn: true, canGeneratePawnRelations: false, forceNoGear: true,
                    fixedBiologicalAge: age, fixedChronologicalAge: age, fixedGender: gender));
                pawn.Name = new NameTriple(name, name, FamilyName);
                pawn.health.Reset();
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
                return pawn;
            }

            Rand.PushState(4);
            try
            {
                Pawn parent = Relative("Tobias", Gender.Male, 55);
                Relative("Melissa", Gender.Female, 54).relations.AddDirectRelation(PawnRelationDefOf.Spouse, parent);
                Relative("Ian", Gender.Male, 26).relations.AddDirectRelation(PawnRelationDefOf.Parent, parent);
                Relative("Ericka", Gender.Female, 23).relations.AddDirectRelation(PawnRelationDefOf.Parent, parent);

                void CheckNaming(string item, Action make)
                {
                    nameOnly = false;
                    make();
                    Check(nameOnly, item + " asks for a new pawn without generating any family links");
                    if (!Check(Find.WorldPawns.Contains(parent), "naming " + item + " leaves the offered parent in the world")) return;
                    Pawn ordinary = PawnGenerator.GeneratePawn(PawnKindDefOf.Drifter, faction);
                    Check(ordinary == parent, "the parent can still be reused after naming " + item);
                    Find.WorldPawns.PassToWorld(ordinary, PawnDiscardDecideMode.KeepForever);
                }

                var harmony = new Harmony("owtest.namingfamily");
                var generate = AccessTools.Method(typeof(PawnGenerator), "GenerateOrRedressPawnInternal");
                try
                {
                    namingCandidate = parent;
                    harmony.Patch(generate, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(OfferParent)));
                    if (ModsConfig.OdysseyActive) CheckNaming("a unique rifle", () => ThingMaker.MakeThing(LauncherGun));
                    CheckNaming("a schematic", () =>
                    {
                        var book = (Book)ThingMaker.MakeThing(ThingDefOf.Schematic);
                        book.TryGetComp<CompQuality>().SetQuality(QualityCategory.Poor, null);
                        Check(!string.IsNullOrEmpty(book.FlavorUI), "the schematic still has a generated description");
                    });
                }
                finally
                {
                    namingCandidate = null;
                    harmony.Unpatch(generate, HarmonyPatchType.Prefix, harmony.Id);
                }
            }
            finally { Rand.PopState(); }
        }

        private void CheckNamingFamily()
        {
            var family = Find.WorldPawns.AllPawnsAlive.Where(p => (p.Name as NameTriple)?.Last == FamilyName).ToList();
            Pawn Relative(string name) => family.SingleOrDefault(p => ((NameTriple)p.Name).Nick == name);
            Pawn parent = Relative("Tobias");
            Check(parent != null && Relative("Melissa")?.relations.DirectRelationExists(PawnRelationDefOf.Spouse, parent) == true
                && Relative("Ian")?.relations.DirectRelationExists(PawnRelationDefOf.Parent, parent) == true
                && Relative("Ericka")?.relations.DirectRelationExists(PawnRelationDefOf.Parent, parent) == true,
                "after reload the naming candidate is still a spouse and the parent of both children");
        }

        // main keeps a separate save of Bob's scar. After checking the ordinary colony, load plays from that save,
        // saving and loading again after each change. The other scenarios still use the ordinary colony.
        private enum ArmStage { Scar, Shot, Bionic, Removed }

        // Each load creates a new GameComponent. Only the test results and expected values travel between games.
        private static (ArmStage stage, TestChecks checks, TestLogMark runLog)? resume;
        private static string expectedArmCause;
        private static int scarId;
        private static int missingArmId;
        private static string expiredSentence;
        private static string expiredCause;
        private static string expiredDate;
        private static int expiredShooterId;
        private static int expiredWoundId;
        private static (int id, string sentence, string date, string cause) darkness;

        private static string ArmSave(ArmStage stage) => "OWTest_Arm_" + stage;

        private void SaveArmCheckpoint(ArmStage stage)
        {
            string name = ArmSave(stage);
            GameDataSaveLoader.SaveGame(name);
            string path = GenFilePaths.FilePathForSavedGame(name);
            if (Check(File.Exists(path), "saved Bob's arm at " + stage) && stage == ArmStage.Bionic)
            {
                Pawn bob = TestPawn(Find.CurrentMap, "Bob");
                BodyPartRecord shoulder = PartNamed(bob, "Arm").parent;
                XmlDocument doc = new XmlDocument();
                doc.Load(path);
                List<Hediff> parts = bob.health.hediffSet.hediffs.Where(h => IsUnder(h.Part, shoulder)).ToList();
                XmlNode Saved(int id) => doc.SelectSingleNode("//hediffs/li[loadID=" + id + "]");
                Check(Saved(scarId) == null && Saved(missingArmId) == null && parts.Any(h => h is Hediff_AddedPart)
                    && parts.All(h => Saved(h.loadID) is XmlNode node && node["oldWounds"] == null),
                    "the save has neither the old scar nor the lost arm and no part of the bionic arm has a cause node");
            }
        }

        private void LoadArmCheckpoint(ArmStage stage)
        {
            string name = ArmSave(stage);
            if (!File.Exists(GenFilePaths.FilePathForSavedGame(name)))
            {
                Finish("missing checkpoint " + name);
                return;
            }
            resume = (stage, testChecks, runLog);
            step = -1; // Wait for the next game's component.
            GameDataSaveLoader.LoadGame(name);
        }

        private static void ShootOffArm(Pawn bob, BodyPartRecord arm, Pawn vex, ThingDef rifle)
        {
            DamageInfo shot = new DamageInfo(DamageDefOf.Bullet, PastHealth(bob, arm), 2f, -1f, vex, arm, rifle, weaponQuality: QualityCategory.Good);
            shot.SetAllowDamagePropagation(false);
            bob.TakeDamage(shot);
        }

        private void ResumeArmChecks()
        {
            ArmStage stage = resume.Value.stage;
            (_, testChecks, runLog) = resume.Value;
            resume = null;
            Map map = Find.CurrentMap;
            Pawn bob = TestPawn(map, "Bob");
            Pawn mara = TestPawn(map, "Mara");
            BodyPartRecord arm = PartNamed(bob, "Arm");
            BodyPartRecord shoulder = arm.parent;
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            List<Hediff> parts = bob.health.hediffSet.hediffs.Where(h => IsUnder(h.Part, shoulder)).ToList();
            string detail = string.Join("; ", parts.Select(Describe));
            Hediff expired = null;
            switch (stage)
            {
                case ArmStage.Scar:
                    if (WithCombatExtended)
                    {
                        ShotsAfterReload(map);
                    }
                    Hediff_Injury scar = parts.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == hand && h.def.defName == "Cut");
                    if (!Check(scar != null && scar.IsPermanent() && Cause(scar)?.Attacker == "Zed" && Tip(scar, bob).Contains("Cause: Zed ("),
                        "Bob's permanent hand scar still names Zed after loading", detail))
                    {
                        Finish(null);
                        return;
                    }
                    scarId = scar.loadID;
                    Pawn vex = AllTestPawns(map).Single(p => ((NameTriple)p.Name).Nick == "Vex");
                    ShootOffArm(bob, arm, vex, ThingDef.Named("Gun_AssaultRifle"));
                    expectedArmCause = Fields(Cause(MissingPart(bob, arm)));
                    break;
                case ArmStage.Shot:
                    Hediff_MissingPart lost = MissingPart(bob, arm);
                    WoundCause shot = Cause(lost);
                    string tip = lost != null ? Tip(lost, bob) : "";
                    Check(shot?.Attacker == "Vex" && shot.WeaponDef == "Gun_AssaultRifle" && Fields(shot) == expectedArmCause
                        && shot.Place == map.Parent.LabelCap && tip.Contains("Cause: Vex (") && tip.Contains(ThingDef.Named("Gun_AssaultRifle").label + " (good)")
                        && CountOf(tip, "Cause:") == 1
                        && tip.Contains(GenDate.DateFullStringAt(shot.absTick, Find.WorldGrid.LongLatOf(map.Tile)))
                        && tip.Contains(shot.Place) && HasTimeSince(tip)
                        && !parts.Any(h => h.Part == hand && h is Hediff_Injury) && parts.All(h => h == lost || Cause(h) == null),
                        "the loaded arm loss keeps only Vex's shot with its rifle, time and place", detail + " / " + tip);
                    missingArmId = lost?.loadID ?? -1;
                    Operate(bob, mara, DefDatabase<RecipeDef>.GetNamed("InstallBionicArm"), shoulder, null);
                    break;
                case ArmStage.Bionic:
                    Hediff implant = parts.FirstOrDefault(h => h is Hediff_AddedPart && h.Part == shoulder);
                    string implantTip = implant != null ? Tip(implant, bob) : "";
                    Check(implant != null && parts.All(h => Cause(h) == null)
                        && !implantTip.Contains("Cause:") && !implantTip.Contains("On record for") && !Dated(implantTip),
                        "the loaded bionic arm and its parts have no wound history", detail);
                    SavedOperation bill = RemoveBionicArm(bob, mara, shoulder);
                    WoundCause removal = Cause(MissingPart(bob, shoulder));
                    Check(removal?.operation == bill, "Mara's recorded operation matches the bill before removal", removal?.operation?.ToString());
                    expectedArmCause = Fields(removal);
                    expired = ExpireBattle(map, mara, bob);
                    break;
                case ArmStage.Removed:
                    Hediff_MissingPart removed = MissingPart(bob, shoulder);
                    WoundCause cause = Cause(removed);
                    string removalTip = removed != null ? Tip(removed, bob) : "";
                    Check(cause?.Context == WoundContext.Operation && cause.Doctor == "Mara" && !cause.Failed && !cause.Operation.NullOrEmpty()
                        && Fields(cause) == expectedArmCause && removalTip.Contains("Cause: operation by Mara: " + Strip(cause.Operation))
                        && CountOf(removalTip, "Cause:") == 1 && HasTimeSince(removalTip)
                        && parts.All(h => h == removed || Cause(h) == null),
                        "the loaded shoulder loss records only Mara's removal of the bionic arm", detail);
                    CheckExpiredBattle(map);
                    if (ModsConfig.AnomalyActive)
                    {
                        CheckDarknessAfterReload(map);
                    }
                    Finish(null);
                    return;
            }
            ArmStage next = stage + 1;
            SaveArmCheckpoint(next);
            if (expired != null)
            {
                Check(expired.combatLogEntry == null && Strip(expired.combatLogText) == expiredSentence,
                    "saving Joy clears the stale battle reference but keeps the sentence");
            }
            LoadArmCheckpoint(next);
        }

        private static void AttackInDark(Pawn victim)
        {
            Hediff exposure = victim.health.AddHediff(HediffDefOf.DarknessExposure);
            // The first interval schedules the attack. Advance only the clock until it falls due.
            exposure.TickInterval(1);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            exposure.TickInterval(1);
            victim.health.RemoveHediff(exposure);
        }

        // Share Joy's twenty later fights and the final arm checkpoint. Keep only values across the reload.
        private void DarknessAttack(Pawn victim)
        {
            darkness = default;
            AttackInDark(victim);
            Hediff wound = victim.health.hediffSet.hediffs.FirstOrDefault(h => (h is Hediff_Injury || h is Hediff_MissingPart)
                && h.combatLogEntry?.Target is BattleLogEntry_DamageTaken);
            if (!Check(wound != null && Find.BattleLog.IsEntryActive(wound.combatLogEntry.Target)
                    && !wound.combatLogText.NullOrEmpty(), "unnatural darkness wounds Lark and supplies a live battle log sentence"))
            {
                return;
            }
            WoundCause cause = Cause(wound);
            darkness = (wound.loadID, Strip(wound.combatLogText), GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(victim.Map.Tile)),
                Fields(cause));
            string tip = Tip(wound, victim);
            Check(cause?.Context == WoundContext.UnnaturalDarkness && cause.Attacker == null && cause.Tick == Find.TickManager.TicksGame
                && CountOf(tip, darkness.sentence) == 1 && CountOf(tip, "Cause:") == 1 && tip.Contains(darkness.date),
                "Lark's wound shows the game's darkness sentence once with its date and no invented attacker", tip);
        }

        private void CheckDarknessAfterReload(Map map)
        {
            Pawn victim = TestPawn(map, "Lark");
            Hediff wound = victim?.health.hediffSet.hediffs.FirstOrDefault(h => h.loadID == darkness.id);
            string tip = wound == null ? "" : Tip(wound, victim);
            Check(!darkness.sentence.NullOrEmpty() && wound != null && wound.combatLogEntry?.Target == null && !Find.BattleLog.AnyEntryConcerns(victim)
                && Fields(Cause(wound)) == darkness.cause && Strip(wound.combatLogText) == darkness.sentence
                && CountOf(tip, "Cause:") == 1 && CountOf(tip, darkness.sentence) == 1 && tip.Contains(darkness.date)
                && HasOneTimeSince(tip),
                "after expiry and reload Lark's wound keeps the original darkness sentence once and its date", tip);
            Sample("unnatural darkness after expiry and reload", tip);
        }

        /// <summary>
        /// Let BattleLog.Add retire a real fight. Only the clock advances between the later fights, so the injury
        /// cannot heal. The shot stays on the wound until the game saves the colony and drops its stale reference.
        /// </summary>
        private Hediff ExpireBattle(Map map, Pawn mara, Pawn bob)
        {
            Pawn lark = null;
            if (ModsConfig.AnomalyActive)
            {
                Rand.PushState(64781);
                try
                {
                    lark = MakeColonist("Lark", map);
                    DarknessAttack(lark);
                }
                finally
                {
                    Rand.PopState();
                }
            }
            Pawn victim = MakeColonist("Joy", map);
            Pawn shooter = MakeAttacker("Ted", Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false));
            expiredShooterId = shooter.thingIDNumber;
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            BattleLogEntry_RangedImpact Impact(Pawn from, Pawn to) =>
                new BattleLogEntry_RangedImpact(from, to, to, rifle, rifle.Verbs[0].defaultProjectile, null);
            DamageWorker.DamageResult result = victim.TakeDamage(Plain(DamageDefOf.Bullet, 5f, shooter, victim.RaceProps.body.corePart, rifle));
            BattleLogEntry_RangedImpact entry = Impact(shooter, victim);
            BattleLog log = Find.BattleLog;
            log.Add(entry);
            result.AssociateWithLog(entry);
            Hediff wound = victim.health.hediffSet.hediffs.Single(h => h.combatLogEntry?.Target == entry);
            expiredWoundId = wound.loadID;
            expiredCause = Fields(Cause(wound));
            expiredSentence = Strip(wound.combatLogText);
            expiredDate = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile));
            Check(log.IsEntryActive(entry) && log.AnyEntryConcerns(shooter) && Cause(wound)?.Attacker == "Ted"
                && !expiredSentence.NullOrEmpty() && expiredSentence.Contains("Ted") && Tip(wound, victim).Contains(expiredSentence),
                "Ted's shot at Joy starts with a live battle log entry and its sentence");

            // BattleLog compares the entry's absolute timestamp with TicksGame, which starts at a different
            // date. Pass its seven-day cutoff on that clock, then let each later fight end before the next.
            Find.TickManager.DebugSetTicksGame(Math.Max(Find.TickManager.TicksGame, entry.Timestamp) + 8 * GenDate.TicksPerDay);
            for (int i = 0; i < 20; i++)
            {
                if (i == 19)
                {
                    Check(log.IsEntryActive(entry), "Joy's fight is still among the twenty most recent battles");
                }
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + Battle.TicksForBattleExit + 1);
                log.Add(Impact(mara, bob));
            }
            Check(!log.IsEntryActive(entry) && !log.AnyEntryConcerns(shooter) && wound.combatLogEntry?.Target == entry,
                "the battle log itself drops the fight before the shooter is discarded or the wound saved",
                log.Battles.Count + " battles, entry active: " + log.IsEntryActive(entry) + ", timestamp " + entry.Timestamp
                    + ", game tick " + Find.TickManager.TicksGame);
            if (lark != null)
            {
                Check(!log.AnyEntryConcerns(lark), "the battle log drops Lark's darkness attack");
            }
            Find.WorldPawns.RemoveAndDiscardPawnViaGC(shooter);
            Check(shooter.Discarded && !Find.WorldPawns.Contains(shooter) && wound.combatLogEntry?.Target == entry,
                "the game discards Ted while Joy's wound still points to the old entry");
            return wound;
        }

        private void CheckExpiredBattle(Map map)
        {
            Pawn victim = TestPawn(map, "Joy");
            Hediff wound = victim.health.hediffSet.hediffs.Single(h => h.loadID == expiredWoundId);
            string tip = Tip(wound, victim);
            Check(wound.combatLogEntry?.Target == null && !Find.BattleLog.AnyEntryConcerns(victim)
                && AllTestPawns(map).All(p => p.thingIDNumber != expiredShooterId) && Strip(wound.combatLogText) == expiredSentence
                && Cause(wound)?.Attacker == "Ted" && Fields(Cause(wound)) == expiredCause
                && CountOf(tip, "Cause:") == 1 && CountOf(tip, expiredSentence) == 1 && tip.Contains(expiredDate)
                && HasOneTimeSince(tip),
                "after natural battle log expiry and a reload Joy's tooltip keeps the sentence once, the shooter and the original date", tip);
        }
    }
}
