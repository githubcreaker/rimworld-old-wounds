using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorldTests;
using RimWorld.Planet;
using RimWorld.Utility;
using UnityEngine;
using Verse;
using Verse.AI.Group;
using EngineInput = UnityEngine.InputSystem.InputSystem;
using EngineMouse = UnityEngine.InputSystem.Mouse;

namespace OWTest
{
    /// <summary>
    /// In-game tests for Old Wounds (see Tests/InGame/README.md). Inert unless the game is started with -owtest=main, load,
    /// german, language or reinstall. main starts a quick-test colony, wounds test pawns in each way the mod records, checks the causes
    /// and the tooltips, saves the colony, then checks the time line's settings and clicks the settings page. load checks
    /// that every cause came back as saved, then loads each stage of Bob's arm and checks a fight the battle log dropped.
    /// german loads it in a game in German, with a few of the mod's texts translated, and checks the tooltips and the
    /// settings page. language switches from English to German before loading the same save, or with other mods loaded
    /// makes the checks that need no colony and stops at the menu. reinstall loads the colony that the loader without the mod (Tests/InGame/Plain) saved again, and checks the
    /// fallback for wounds saved without the mod. Each check is logged as "[OWTEST] PASS ..." or, as a warning,
    /// "[OWTEST] FAIL ...", then one "[OWTEST] RESULT" line, and the game quits.
    /// </summary>
    public partial class OWTestComponent : GameComponent
    {
        internal const string P = "[OWTEST] ";
        internal const string SaveName = "OWTest_Colony";
        internal const string RemovedSaveName = "OWTest_Removed";
        private const string LastName = "Testwound";
        private static readonly string[] Scenarios = { "main", "load", "german", "language", "reinstall", "preview" };

        // Dialog_ModSettings gives the mod its window's contents below a 40 high title, inside the window's margin.
        private static readonly Vector2 PageOffset = new Vector2(Window.StandardMargin, Window.StandardMargin + 40f);

        // The methods the mod patches.
        private static readonly (Type type, string method)[] Patched =
        {
            (typeof(HediffSet), "AddDirect"), (typeof(Hediff), "TryMergeWith"), (typeof(Hediff), "ExposeData"), (typeof(Hediff), "GetTooltip"),
            (typeof(Bill_Medical), "Notify_IterationCompleted"), (typeof(SurgeryOutcome), "ApplyDamage"), (typeof(Recipe_Surgery), "CheckSurgeryFail"),
            (typeof(HediffGiver_Hypothermia), "OnIntervalPassed"), (typeof(HediffGiver_Heat), "OnIntervalPassed"),
            (typeof(HediffGiver_Terrain), "OnIntervalPassed"), (typeof(HediffGiver_VacuumBurn), "OnIntervalPassed"),
            (typeof(Hediff_MetalhorrorImplant), "Emerge"), (typeof(Pawn_HealthTracker), "CheckForStateChange"),
            (typeof(CompPorcupine), "PostPostApplyDamage"), (typeof(Hediff), "CopyFrom"), (typeof(Thing), "TakeDamage"),
            (typeof(JobDriver_Blind), "Blind"), (typeof(JobDriver_Scarify), "Scarify"), (typeof(JobDriver_Scarify), "MakeNewToils"),
            (typeof(JobDriver_ExtractBioferrite), "MakeNewToils"), (typeof(Building_HoldingPlatform), "Tick"),
            (typeof(HediffComp_DestroyOrgan), "DoDecayEffect"),
            (typeof(Corpse), "IngestedCalculateAmounts"), (typeof(Hediff), "DoMTBDeath"),
            (typeof(HediffComp_DissolveGearOnDeath), "Notify_PawnDied"), (typeof(JobDriver_ExtractSkull), "MakeNewToils"),
            (typeof(Building_SubcoreScanner), "KillOccupant"), (typeof(CompMechPowerCell), "KillPowerProcessor"),
            (typeof(CompHarbingerTreeConsumable), "GetNutritionFromCorpse"), (typeof(VoidAwakeningUtility), "KillAllFreeEntities"),
            (typeof(RoofCollapserImmediate), "DropRoofInCellPhaseOne"), (typeof(WeatherEvent_LightningStrike), "DoStrike"),
            (typeof(ShortCircuitUtility), "DrainBatteriesAndCauseExplosion"), (typeof(ShortCircuitUtility), "TryShortCircuitInRain"),
            (typeof(Building_Battery), "Tick"), (typeof(Skyfaller), "Impact"), (typeof(Explosion), "StartExplosion"),
            (typeof(Explosion), "ExposeData"), (typeof(DamageWorker), "ExplosionDamageThing"),
            (typeof(Building_Casket), "Destroy"), (typeof(JobDriver_Fish), "CompleteFishingToil"),
            (typeof(FishingUtility), "GetNegativeFishingOutcomes"),
            (typeof(PsychicRitualToil_Chronophagy), "AgePawn"), (typeof(PsychicRitualToil_Philophagy), "ApplyOutcome"),
            (typeof(PsychicRitualToil_Psychophagy), "ApplyOutcome"), (typeof(DownedRefugeeQuestUtility), "GenerateRefugee"),
            (typeof(GenStep_DownedRefugee), "ScatterAt"), (typeof(ThingSetMaker_RefugeePod), "Generate"),
            (typeof(QuestPart_DamageUntilDowned), "Notify_QuestSignalReceived"),
            (typeof(HealthUtility), "DamageUntilDowned"), (typeof(HealthUtility), "DamageLegsUntilIncapableOfMoving"),
            (typeof(Pawn_HealthTracker), "RemoveHediff"), (typeof(ScenPart_OnPawnDeathExplode), "Notify_PawnDied"),
            (typeof(Hediff_DarknessExposure), "TickInterval"), (typeof(Instruction_DownRaider), "LessonUpdate"),
            (typeof(PawnGenerator), "RedressPawn"), (typeof(CompExplosive), "Detonate"), (typeof(CompAbilityEffect_FireSpew), "Apply"),
            (typeof(Verb_SpewFire), "TryCastShot"), (typeof(CompAbilityEffect_LaunchProjectile), "Apply"),
            (typeof(Projectile), "Launch"), (typeof(Projectile_Explosive), "Explode"), (typeof(Projectile), "ExposeData"),
            (typeof(Bullet), "Impact"), (typeof(Projectile_DoomsdayRocket), "Impact"), (typeof(Projectile_HellsphereCannon), "Impact"),
        };

        private readonly bool active;
        private readonly string scenario;
        // With -headless the game draws no window, so the settings page can't be checked.
        private readonly bool headless;
        private int step;
        private int frames;
        private TestChecks testChecks = new(P);
        private TestLogMark runLog = TestLogMark.FromStart;
        // The settings page's clicks, after main's checks.
        private Dialog_ModSettings dialog;
        private ShortSettingsWindow shortPage;
        private LoadedLanguage.KeyedReplacement savedSwitchLabel;
        private SynchronizationContext mainThread;
        private PageClick[] clicks;
        private int clickIndex;
        private int clickPhase;
        private Vector2 clickAt;
        private Vector2 clickUi;
        private string pressedOver;
        private string shots;
        private Pawn previewPawn;

        public OWTestComponent(Game game)
        {
            active = TestBatch.Scenario("owtest", out scenario) && Scenarios.Contains(scenario);
            headless = GenCommandLine.CommandLineArgPassed("headless");
        }

        private static string ExpectFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "owtest-expect.txt");

        public override void StartedNewGame()
        {
            if (active)
            {
                TestWorldIdeos.CheckRemovalQueue(P);
            }
        }

        public override void GameComponentUpdate()
        {
            if (!active)
            {
                return;
            }
            try
            {
                switch (step)
                {
                    case 0:
                        if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.ShouldWaitForEvent)
                        {
                            return;
                        }
                        if (scenario == "load" && resume != null)
                        {
                            ResumeArmChecks();
                            return;
                        }
                        // A few ticks first, so that the game's own <c>tickAdded</c>, which reinstall falls back to, is above 0.
                        while ((scenario == "main" || scenario == "preview") && Find.TickManager.TicksGame < 10)
                        {
                            Find.TickManager.DoSingleTick();
                        }
                        string run = TestBatch.RunId("owtest");
                        Begin(run);
                        switch (scenario)
                        {
                            case "main":
                                MainChecks();
                                if (headless)
                                {
                                    testChecks.Skip("the settings page", "with -headless the game draws no window");
                                    break;
                                }
                                // Then the settings page, over the next frames.
                                OpenSettingsPage();
                                step = 1;
                                return;
                            case "load":
                                LoadChecks();
                                LoadArmCheckpoint(ArmStage.Scar);
                                return;
                            case "language":
                            case "german":
                                GermanChecks();
                                if (headless)
                                {
                                    testChecks.Skip("the settings page", "with -headless the game draws no window");
                                    break;
                                }
                                OpenSettingsPage();
                                step = 30;
                                return;
                            case "reinstall":
                                ReinstallChecks();
                                break;
                            case "preview":
                                GenCommandLine.TryGetCommandLineArg("owtestshots", out shots);
                                previewPawn = PreviewScene();
                                frames = 0;
                                step = 20;
                                return;
                        }
                        Finish(null);
                        return;
                    case 1:
                        // A screenshot of the page, for a person to look at, with -owtestshots=<folder>.
                        if (++frames == 20 && shots != null)
                        {
                            Shot("settings-page.png");
                        }
                        if (frames < 30)
                        {
                            return;
                        }
                        PageChecks();
                        clicks = PageClicks();
                        clickIndex = clickPhase = 0;
                        mainThread = SynchronizationContext.Current;
                        step = 2;
                        return;
                    case 2:
                        if (!ClickStep())
                        {
                            return;
                        }
                        // The mouse leaves the window, then the window closes, which writes the settings.
                        mainThread?.Post(_ => EngineInput.QueueMouseMove(new Vector2(-1f, -1f)), null);
                        frames = 0;
                        step = 3;
                        return;
                    case 3:
                        if (++frames < 3)
                        {
                            return;
                        }
                        dialog.Close(doCloseSound: false);
                        frames = 0;
                        step = 4;
                        return;
                    case 4:
                        if (++frames < 3)
                        {
                            return;
                        }
                        OldWoundsMod mod = LoadedModManager.GetMod<OldWoundsMod>();
                        Check(!Find.WindowStack.IsOpen(dialog) && File.Exists(SettingsFile(mod)) && ReadSettings(mod).IsDefault,
                            "closing the page writes the settings, as the clicks left them");
                        OpenShortPage();
                        frames = 0;
                        step = 5;
                        return;
                    case 5:
                        if (++frames < 5)
                        {
                            return;
                        }
                        ShortPageChecks();
                        frames = 0;
                        step = 6;
                        return;
                    case 6:
                        if (++frames < 3)
                        {
                            return;
                        }
                        ScrolledPageChecks();
                        OpenLongPage();
                        frames = 0;
                        step = 7;
                        return;
                    case 7:
                        if (++frames == 10 && shots != null)
                        {
                            Shot("settings-page-long.png");
                        }
                        if (frames < 20)
                        {
                            return;
                        }
                        LongPageChecks();
                        Finish(null);
                        return;
                    case 20:
                        // The preview's scene: the colonist's health tab open, once the inspect pane has her tabs.
                        if (++frames == 5 && previewPawn != null)
                        {
                            Check(InspectPaneUtility.OpenTab(typeof(ITab_Pawn_Health)) != null, "the colonist's health tab opens");
                        }
                        if (frames < 40)
                        {
                            return;
                        }
                        // First the scene alone, to find the wound's row in; then with the mouse on the row given with
                        // -owpreviewmouse=x,y (in the screenshot's pixels, from its top left), once its tooltip is up.
                        if (shots != null)
                        {
                            Shot("preview-scene.png");
                        }
                        Log.Message(P + "screen: " + Screen.width + " x " + Screen.height + ", UI " + UI.screenWidth + " x " + UI.screenHeight + " at " + Prefs.UIScale
                            + ", window " + Screen.windowWidth + " x " + Screen.windowHeight);
                        if (GenCommandLine.TryGetCommandLineArg("owpreviewmouse", out string at) && at.Split(',') is string[] xy && xy.Length == 2
                            && float.TryParse(xy[0], out float x) && float.TryParse(xy[1], out float y))
                        {
                            Vector2 mouse = new Vector2(x, UI.screenHeight * Prefs.UIScale - y);
                            SynchronizationContext.Current?.Post(_ => EngineInput.QueueMouseMove(mouse), null);
                            frames = 0;
                            step = 21;
                            return;
                        }
                        Finish(null);
                        return;
                    case 21:
                        if (++frames == 120)
                        {
                            if (shots != null)
                            {
                                Shot("preview-tooltip.png");
                            }
                            ShownTooltips();
                        }
                        if (frames == 125)
                        {
                            Finish(null);
                        }
                        return;
                    case 30:
                        // The settings page in German, and its screenshot, as main's.
                        if (++frames == 20 && shots != null)
                        {
                            Shot("settings-page-" + scenario + ".png");
                        }
                        if (frames < 30)
                        {
                            return;
                        }
                        GermanPageChecks();
                        Finish(null);
                        return;
                    case 10:
                        if (++frames == 30)
                        {
                            TestBatch.ExitOrContinue("owtest", "main", "load", LoadedFromMenu.LoadOriginal);
                        }
                        return;
                }
            }
            catch (Exception e)
            {
                Finish("exception: " + e);
            }
        }

        /// <summary>
        /// The tooltips up at the mouse, as the game will draw them, logged in turn: a mod that draws the health tab its own
        /// way, as Nice Health Tab does, could put a wound's tooltip up twice, or show Old Wounds' cause line twice in one.
        /// </summary>
        private void ShownTooltips()
        {
            var tips = (System.Collections.IDictionary)AccessTools.Field(typeof(TooltipHandler), "activeTips").GetValue(null);
            List<string> texts = new List<string>();
            foreach (ActiveTip tip in tips.Values)
            {
                texts.Add(tip.signal.textGetter != null ? tip.signal.textGetter() : tip.signal.text);
            }
            string cause = "Cause".Translate().RawText + ": ";
            foreach (string text in texts)
            {
                Log.Message(P + "a tooltip at the mouse: " + text.Replace("\n", " / "));
            }
            Check(texts.Count > 0 && texts.Distinct().Count() == texts.Count
                && texts.All(s => s.Split('\n').Count(l => l.StartsWith(cause, StringComparison.Ordinal)) <= 1),
                "the mouse puts up tooltips (" + texts.Count + "), each once, and none has a cause line twice",
                string.Join(" | ", texts.Select(s => s.Replace("\n", " / "))));
        }

        private static string Expansions()
        {
            List<string> on = new List<string>();
            if (ModsConfig.RoyaltyActive)
            {
                on.Add("Royalty");
            }
            if (ModsConfig.IdeologyActive)
            {
                on.Add("Ideology");
            }
            if (ModsConfig.BiotechActive)
            {
                on.Add("Biotech");
            }
            if (ModsConfig.AnomalyActive)
            {
                on.Add("Anomaly");
            }
            if (ModsConfig.OdysseyActive)
            {
                on.Add("Odyssey");
            }
            return on.Count == 0 ? "none" : string.Join(",", on);
        }

        // ----- In every scenario

        private void Begin(string run)
        {
            TestLog.Start(P, scenario, run, "oldwounds", "OldWounds", expansions: Expansions());
            // Errors from here on are the tests'. The runner also counts those the game logged as it started.
            runLog = TestLogMark.ForErrors();
            CheckLanguage(TestLanguage.Active(P, run, scenario == "german" || scenario == "language" ? "German (Deutsch)" : "English"),
                "the game runs in the expected language with its own texts");
            StartupChecks();
        }

        private void StartupChecks()
        {
            Check(LoadedModManager.RunningModsListForReading.Any(m => string.Equals(m.PackageId, "githubcreaker.OldWounds", StringComparison.OrdinalIgnoreCase)),
                "Old Wounds is loaded");
            Texture2D preview = ModLister.GetActiveModWithIdentifier("githubcreaker.OldWounds", ignorePostfix: true)?.PreviewImage;
            Check(preview != null && preview.width == 1280 && preview.height == 720, "Old Wounds' preview image loads, 1280 x 720",
                preview == null ? "none" : preview.width + " x " + preview.height);
            foreach ((Type type, string method) in Patched)
            {
                // By its parameters too, where the game has others of that name.
                Type[] parameters = type == typeof(ThingSetMaker_RefugeePod) ? new[] { typeof(ThingSetMakerParams), typeof(List<Thing>) }
                    : type == typeof(Projectile) && method == "Launch" ? new[] { typeof(Thing), typeof(Vector3), typeof(LocalTargetInfo), typeof(LocalTargetInfo),
                        typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef) }
                    : type == typeof(CompAbilityEffect_FireSpew) || type == typeof(CompAbilityEffect_LaunchProjectile) ? new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo) } : null;
                var target = parameters != null ? AccessTools.DeclaredMethod(type, method, parameters) : AccessTools.Method(type, method);
                HarmonyLib.Patches info = target == null ? null : Harmony.GetPatchInfo(target);
                Check(info != null && info.Owners.Contains("githubcreaker.OldWounds"), "Old Wounds patches " + type.Name + "." + method);
            }
            CheckLanguage(TestLanguage.Keys("OldWounds.", TranslationKeys.All),
                "every text the mod shows has its English translation, and the tests' list has every one (" + TranslationKeys.All.Length + ")");
        }

        private void CheckLanguage(List<string> problems, string description) =>
            Check(problems.Count == 0, description, string.Join("; ", problems));

        // ----- main: wounds of every kind, then the save

        private void MainChecks()
        {
            // What Old Wounds started with, as its developer summary says; first, before any check registers a finder.
            DiagnosticsChecks();
            HarmonyDependencyChecks();
            // How Old Wounds handles each condition the game and its expansions define, against the reviewed list.
            CoverageChecks();
            Map map = Find.CurrentMap;
            Faction enemy = Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false);
            Check(enemy != null, "the world has an enemy faction for the attackers");
            Pawn vex = MakeAttacker("Vex", enemy);
            Pawn zed = MakeAttacker("Zed", enemy);
            Pawn mara = MakeColonist("Mara", map);
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            string place = map.Parent.LabelCap;

            // Bob's arm (DESIGN.md, section 6, test 1). A scar on his hand from Zed first.
            Pawn bob = MakeColonist("Bob", map);
            BodyPartRecord arm = PartNamed(bob, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            Hediff_Injury scar = (Hediff_Injury)HediffMaker.MakeHediff(HediffDef.Named("Cut"), bob, hand);
            scar.Severity = 2f;
            bob.health.AddHediff(scar, hand, new DamageInfo(DamageDefOf.Cut, 2f, 0f, -1f, zed, hand));
            scar.TryGetComp<HediffComp_GetsPermanent>().IsPermanent = true;
            Check(Cause(scar) is WoundCause scarCause && scarCause.Evidence == Evidence.Observed && scarCause.Attacker == "Zed",
                "a cut on Bob's hand from Zed is recorded as Zed's", Describe(scar));
            if (WithCombatExtended)
            {
                SaveWithShotsInFlight(map, rifle);
            }
            else
            {
                SaveArmCheckpoint(ArmStage.Scar);
            }

            // Vex shoots the arm off with a good assault rifle: more than twice the arm's health, which the game doesn't
            // reduce to spare the part.
            ShootOffArm(bob, arm, vex, rifle);
            Hediff_MissingPart missingArm = MissingPart(bob, arm);
            Check(missingArm != null, "Vex's shot takes Bob's arm off");
            Check(!bob.health.hediffSet.hediffs.Contains(scar), "the scar on Bob's hand went with the arm");
            WoundCause armCause = Cause(missingArm);
            Check(armCause != null && armCause.Evidence == Evidence.Observed && armCause.Attacker == "Vex" && armCause.attackerIs?.Now == vex.KindLabel
                && armCause.attackerFaction == enemy.Name && armCause.WeaponDef == rifle.defName && armCause.quality == (int)QualityCategory.Good,
                "the missing arm records Vex, of " + enemy.Name + ", with a good assault rifle", Describe(missingArm));
            Check(armCause != null && armCause.Tick == Find.TickManager.TicksGame && armCause.Place == place && armCause.age == bob.ageTracker.AgeBiologicalYears,
                "the missing arm records when, where and at what age", Describe(missingArm));
            Check(bob.health.hediffSet.hediffs.Count(h => h is Hediff_MissingPart && h.Part != arm && IsUnder(h.Part, arm)) > 0
                && bob.health.hediffSet.hediffs.Where(h => h is Hediff_MissingPart && h.Part != arm && IsUnder(h.Part, arm)).All(h => Cause(h) == null),
                "the hand and fingers lost with the arm, which the health tab doesn't show, record nothing");
            string expectedDate = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile));
            string tip = Tip(missingArm, bob);
            Check(tip.Contains("Cause: Vex (") && tip.Contains(enemy.Name) && tip.Contains("with " + rifle.label + " (good)"),
                "the missing arm's tooltip names Vex, the faction and the good assault rifle", tip);
            Check(tip.Contains(expectedDate + " (just now) · age " + bob.ageTracker.AgeBiologicalYears + " · at " + place),
                "the missing arm's tooltip gives the date, just now, Bob's age and the place, as the mod ships", tip);
            Check(CountOf(tip, "Cause:") == 1, "the missing arm's tooltip has one cause line", tip);
            Check(armCause != null && armCause.AttackerNamed, "the missing arm records that Vex is a name", Describe(missingArm));
            string raw = missingArm.GetTooltip(bob, false);
            Check(raw.Contains("Cause: " + Named("Vex") + " (") && raw.Contains("(" + Timed("just now") + ")"),
                "as the mod ships, the tooltip has Vex in the game's color for names and the time since in its color for times", raw);
            Check(raw.Contains(rifle.label + " (" + QualityCategory.Good.GetLabel() + ")"),
                "the rifle's quality reads as the game labels it, with any color a mod gives the label", raw);
            if (ModLister.GetActiveModWithIdentifier(QualityColorsId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Quality Colors checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                QualityColorsChecks(missingArm, bob, rifle);
            }
            string debugTip = Strip(missingArm.GetTooltip(bob, true));
            string debug = Strip(missingArm.DebugString()).TrimEndNewlines().TrimEnd();
            Check(debugTip.Contains("Cause: Vex (") && (debug.NullOrEmpty() || debugTip.EndsWith(debug, StringComparison.Ordinal)),
                "with the debug view on, the cause comes before the game's debug text", debugTip);
            // The lines are kept while nothing they show changes: asked again, they aren't built again, until the clock moves.
            string again = missingArm.GetTooltip(bob, false);
            string kept = CauseText.For(missingArm, out _);
            Check(again == raw && kept != null && ReferenceEquals(kept, CauseText.For(missingArm, out _)),
                "asked again with nothing changed, the tooltip is the same, its lines kept rather than built again", again);
            int now = Find.TickManager.TicksGame;
            Find.TickManager.DebugSetTicksGame(now + 3 * GenDate.TicksPerHour);
            string later = Tip(missingArm, bob);
            Find.TickManager.DebugSetTicksGame(now);
            string back = Tip(missingArm, bob);
            Check(later.Contains("(3 hours ago)") && back.Contains("(just now)"), "three hours on, the tooltip says 3 hours ago, and back then just now",
                later + " | " + back);

            // A bionic arm, which goes on the shoulder, replaces the missing one: its cause goes with it.
            RecipeDef install = DefDatabase<RecipeDef>.GetNamed("InstallBionicArm");
            BodyPartRecord shoulder = arm.parent;
            Operate(bob, mara, install, shoulder, null);
            Check(!bob.health.hediffSet.hediffs.Contains(missingArm) && bob.health.hediffSet.hediffs.Any(h => h is Hediff_AddedPart && h.Part == shoulder),
                "Mara installs a bionic arm in place of the missing one");
            // The game marks the arm under the bionic arm as missing, which the health tab doesn't show.
            List<Hediff> underShoulder = bob.health.hediffSet.hediffs.Where(h => h.Part != null && IsUnder(h.Part, shoulder)).ToList();
            Check(underShoulder.All(h => Cause(h) == null), "nothing on Bob's shoulder and arm records a cause any more",
                string.Join("; ", underShoulder.Select(Describe)));
            if (ModLister.GetActiveModWithIdentifier(MedicalSystemId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Medical System Expansion 2 checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                MedicalSystemChecks(map, mara, zed, vex, rifle, install);
            }
            if (ModLister.GetActiveModWithIdentifier(CharacterEditorId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Character Editor checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                CharacterEditorChecks(map, zed, vex, rifle);
            }
            if (ModLister.GetActiveModWithIdentifier(EbsgId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the EBSG Framework checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                EbsgChecks(map, zed);
            }
            if (ModLister.GetActiveModWithIdentifier(CharacterDevelopmentId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Character Development checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                CharacterDevelopmentChecks(map);
            }
            if (ModLister.GetActiveModWithIdentifier(PsycastsId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Vanilla Psycasts Expanded checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it, with Vanilla Expanded Framework");
            }
            else
            {
                PsycastChecks(map, zed, vex, rifle);
            }
            if (ModLister.GetActiveModWithIdentifier(ProstheticsId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Expanded Prosthetics and Organ Engineering checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                ProstheticsChecks(map, zed, vex, rifle, mara);
            }
            if (ModLister.GetActiveModWithIdentifier(AlphaAnimalsId, ignorePostfix: true) == null)
            {
                testChecks.Skip("the Alpha Animals checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it, with Vanilla Expanded Framework");
            }
            else
            {
                AlphaAnimalsChecks(map, zed, vex, rifle);
            }
            if (!WithCombatExtended)
            {
                testChecks.Skip("the Combat Extended checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                CombatExtendedChecks(map, zed, vex, rifle);
            }
            if (!OldWounds.WhoShot.Loaded)
            {
                testChecks.Skip("the Who shot my leg off? checks", "python3 -I Tests/run.py game --with-mod <its folder> loads it");
            }
            else
            {
                WhoShotChecks(map, vex, rifle);
            }
            // No release group loads these mods, so no SKIP line says that they aren't loaded: release.toml can list one only
            // for a mod that a group loads.
            if (ModLister.GetActiveModWithIdentifier(TestRaceId, ignorePostfix: true) != null)
            {
                CustomRaceChecks(map, zed, vex, rifle, mara, enemy);
            }
            if (ModLister.GetActiveModWithIdentifier(SameRoomLovinId, ignorePostfix: true) != null)
            {
                SameRoomLovinChecks(map, zed);
            }
            if (OutpostDef() != null)
            {
                OutpostChecks(map, zed);
            }
            else if (ModLister.GetActiveModWithIdentifier(OutpostsId, ignorePostfix: true) != null)
            {
                // Loaded, so a framework that renamed its outposts' class, or a mod that dropped its outposts, fails here.
                Check(false, "with Vanilla Outposts Expanded loaded, an outpost def of Vanilla Expanded Framework's " + OutpostClass + " is found",
                    "framework " + (ModLister.GetActiveModWithIdentifier(FrameworkId, ignorePostfix: true) != null ? "loaded" : "not loaded")
                    + ", class " + (AccessTools.TypeByName(OutpostClass) != null ? "found" : "not found"));
            }
            else
            {
                testChecks.Skip("the outpost checks", "python3 -I Tests/run.py game --with-mod <Vanilla Expanded Framework's folder>"
                    + " --with-mod <Vanilla Outposts Expanded's> loads them");
            }

            // Removing it again: the shoulder is missing with the operation as its cause.
            SavedOperation expectedRemoval = RemoveBionicArm(bob, mara, shoulder);
            Hediff_MissingPart removed = MissingPart(bob, shoulder);
            WoundCause removedCause = Cause(removed);
            Check(removed != null && removedCause != null && removedCause.Evidence == Evidence.Contextual && removedCause.Context == WoundContext.Operation
                && removedCause.Doctor == "Mara" && !removedCause.Failed && !removedCause.Operation.NullOrEmpty(),
                "removing the bionic arm leaves the shoulder missing, with Mara's operation as its cause", Describe(removed));
            tip = removed != null ? Tip(removed, bob) : "";
            Check(removedCause?.operation == expectedRemoval && removedCause.Operation == expectedRemoval.Original
                && tip.Contains("Cause: operation by Mara: " + Strip(expectedRemoval.Original)),
                "the operation still names the implant after Mara removed it", tip + " | " + removedCause?.operation);
            if (removedCause?.operation != null)
            {
                OperationChecks(removed, removedCause.operation);
            }

            // A failed operation (section 6, test 4): every wound it gives is the failed operation's.
            Pawn ann = MakeColonist("Ann", map);
            BodyPartRecord annShoulder = PartNamed(ann, "Arm").parent;
            SurgeryOutcomeEffectDef failure = new SurgeryOutcomeEffectDef
            {
                defName = "OWTest_Failure",
                outcomes = new List<SurgeryOutcome> { new SurgeryOutcome_Failure { chance = 1f, totalDamage = 10, failure = true, applyEffectsToPart = true } },
            };
            List<Hediff> before = ann.health.hediffSet.hediffs.ToList();
            Operate(ann, mara, install, annShoulder, failure);
            List<Hediff> fromFailure = ann.health.hediffSet.hediffs.Where(h => !before.Contains(h) && (h is Hediff_Injury || h is Hediff_MissingPart)).ToList();
            Check(fromFailure.Count > 0 && !ann.health.hediffSet.hediffs.Any(h => h is Hediff_AddedPart), "Mara's failed operation wounds Ann and installs nothing");
            // The parts lost with a part it takes off, which the health tab doesn't show, record nothing. One it took off
            // first records the same failure.
            List<Hediff> underLost = fromFailure.Where(h => h is Hediff_MissingPart && h.Part.parent != null
                && ann.health.hediffSet.PartIsMissing(h.Part.parent)).ToList();
            bool Failure(Hediff h) => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && c.Failed && c.Doctor == "Mara";
            Check(fromFailure.Count > 0 && fromFailure.Except(underLost).All(Failure) && underLost.All(h => Cause(h) == null || Failure(h)),
                "each wound from it records Mara's failed operation", string.Join("; ", fromFailure.Select(Describe)));
            tip = fromFailure.Count > 0 ? Tip(fromFailure[0], ann) : "";
            Check(tip.Contains("Cause: failed operation by Mara: "), "their tooltip says the operation failed", tip);
            CheckOperationLanguage(fromFailure.Except(underLost).FirstOrDefault(), install, annShoulder);
            if (ann.Dead)
            {
                // The game's failed operations can kill: a stab to the torso can reach the heart.
                Log.Message(P + "Ann died of the failed operation, as a patient can");
            }

            // Merges (section 6, test 3): two burns on one leg, from Vex then Zed, are one wound.
            Pawn cal = MakeColonist("Cal", map);
            BodyPartRecord leg = PartNamed(cal, "Leg");
            cal.TakeDamage(Plain(DamageDefOf.Burn, 3f, vex, leg));
            Hediff vexBurn = cal.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "Burn" && h.Part == leg);
            string beforeMerge = vexBurn != null ? Tip(vexBurn, cal) : "";
            cal.TakeDamage(Plain(DamageDefOf.Burn, 3f, zed, leg));
            List<Hediff> burns = cal.health.hediffSet.hediffs.Where(h => h.def.defName == "Burn" && h.Part == leg).ToList();
            WoundCause burnCause = burns.Count == 1 ? Cause(burns[0]) : null;
            Check(burns.Count == 1, "Zed's burn merges into Vex's on Cal's leg", burns.Count + " burns");
            Check(burnCause != null && burnCause.Attacker == "Vex" && burnCause.Merges == 1 && burnCause.Last?.Attacker == "Zed",
                "the burn keeps Vex as its first cause and Zed as the latest", burns.Count == 1 ? Describe(burns[0]) : "");
            tip = burns.Count == 1 ? Tip(burns[0], cal) : "";
            Check(tip.Contains("Cause: Vex (") && tip.Contains("Made worse since: Zed ("), "its tooltip gives both", tip);
            Check(beforeMerge.Contains("Cause: Vex (") && !beforeMerge.Contains("Made worse"),
                "before Zed's burn, in the same tick, the tooltip gave only Vex's: the merge changed what was kept", beforeMerge);
            // A tended burn doesn't merge: the next is a wound of its own.
            if (burns.Count == 1)
            {
                burns[0].Tended(1f, 1f);
            }
            cal.TakeDamage(Plain(DamageDefOf.Burn, 3f, zed, leg));
            burns = cal.health.hediffSet.hediffs.Where(h => h.def.defName == "Burn" && h.Part == leg).ToList();
            Check(burns.Count == 2 && Cause(burns[1]) is WoundCause second && second.Attacker == "Zed" && second.Merges == 0 && Cause(burns[0])?.Merges == 1,
                "after the burn is tended, Zed's next burn is a wound of its own", string.Join("; ", burns.Select(Describe)));
            MergeWeaponChecks(cal, vex, zed, rifle);

            // The game's own battle log sentence: shown by the game while the log keeps the fight, then by the mod.
            Pawn dee = MakeColonist("Dee", map);
            BodyPartRecord torso = dee.RaceProps.body.corePart;
            DamageInfo hit = Plain(DamageDefOf.Bullet, 5f, vex, torso, rifle);
            DamageWorker.DamageResult result = dee.TakeDamage(hit);
            BattleLogEntry_RangedImpact entry = new BattleLogEntry_RangedImpact(vex, dee, dee, rifle, rifle.Verbs[0].defaultProjectile, null);
            Find.BattleLog.Add(entry);
            result.AssociateWithLog(entry);
            Hediff gunshot = dee.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && h.Part == torso);
            string sentence = gunshot != null ? Strip(gunshot.combatLogText) : null;
            Check(gunshot != null && !sentence.NullOrEmpty() && Cause(gunshot)?.Attacker == "Vex", "a logged shot at Dee has the game's sentence and Vex as its cause");
            tip = gunshot != null ? Tip(gunshot, dee) : "";
            Check(CountOf(tip, "Cause:") == 1 && tip.Contains(sentence ?? "?") && !tip.Contains("Cause: Vex (") && tip.Contains(expectedDate),
                "while the log keeps the fight, the tooltip has the game's cause line, and the mod adds only when and where", tip);
            if (gunshot != null)
            {
                // As after the battle log drops the fight and the game saves: the entry is gone, the sentence stays.
                gunshot.combatLogEntry = null;
            }
            tip = gunshot != null ? Tip(gunshot, dee) : "";
            Check(CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence) && tip.Contains(expectedDate),
                "once the log has dropped the fight, the mod shows the game's sentence itself, once", tip);
            string rawTip = gunshot != null ? gunshot.GetTooltip(dee, false) : "";
            Check(rawTip.Contains(Named("Vex")), "with its names in the game's color for names, as the game wrote it", rawTip);
            OldWoundsSettings shown = OldWoundsMod.Settings;
            bool highlighted = shown.highlightNames;
            try
            {
                shown.highlightNames = false;
                string plainTip = gunshot != null ? gunshot.GetTooltip(dee, false) : "";
                // With "Who shot my leg off?", the line is the game's own, in the game's colors either way.
                Check(gunshot != null && (WhoShotLoaded || !plainTip.Contains(NameHex)) && Strip(plainTip) == Strip(rawTip),
                    WhoShotLoaded ? "with names not highlighted, the game's own cause line, shown by Who shot my leg off?, reads the same"
                        : "with names not highlighted, the game's sentence has no color for names, and reads the same", plainTip);
            }
            finally
            {
                shown.highlightNames = highlighted;
            }

            // Added with nothing that says why: not recorded, but still dated. Dev mode names where it came from.
            Hediff bruise = dee.health.AddHediff(HediffDef.Named("Bruise"), PartNamed(dee, "Leg"));
            Check(Cause(bruise)?.Evidence == Evidence.Unrecorded && Cause(bruise).Tick == Find.TickManager.TicksGame,
                "a bruise added with no damage records no cause, only when", Describe(bruise));
            tip = Tip(bruise, dee);
            Check(tip.Contains("Cause: not recorded") && tip.Contains(expectedDate), "its tooltip says so, with the date", tip);
            Check(Log.Messages.Any(m => m.text.StartsWith("[Old Wounds] No cause recorded for Bruise", StringComparison.Ordinal) && m.text.Contains("OWTest")),
                "dev mode names the code that added it");

            // Burning ground: the frame around HediffGiver_Terrain names the ground. This ground burns for the test only.
            Pawn eve = MakeColonist("Eve", map);
            TerrainDef ground = eve.Position.GetTerrain(map);
            int savedBurnDamage = ground.burnDamage;
            float savedBurnInterval = ground.burnIntervalTicks;
            float savedIgnite = ground.ignitePawnsIntervalTicks;
            List<Hediff> eveBefore = eve.health.hediffSet.hediffs.ToList();
            try
            {
                ground.burnDamage = 5;
                ground.burnIntervalTicks = 0.001f;
                ground.ignitePawnsIntervalTicks = 0f;
                PastArmor(eve, () => new HediffGiver_Terrain().OnIntervalPassed(eve, null));
            }
            finally
            {
                ground.burnDamage = savedBurnDamage;
                ground.burnIntervalTicks = savedBurnInterval;
                ground.ignitePawnsIntervalTicks = savedIgnite;
            }
            Hediff groundBurn = eve.health.hediffSet.hediffs.FirstOrDefault(h => !eveBefore.Contains(h) && h is Hediff_Injury);
            Check(groundBurn != null && Cause(groundBurn) is WoundCause gc && gc.Evidence == Evidence.Contextual && gc.Context == WoundContext.BurningGround
                && gc.terrainDef == ground.defName, "a burn from the ground records the ground, " + ground.label, groundBurn != null ? Describe(groundBurn) : "no burn");
            tip = groundBurn != null ? Tip(groundBurn, eve) : "";
            Check(tip.Contains("Cause: burning ground (" + ground.label + ")"), "its tooltip names the ground", tip);
            Check(ActionContexts.Depth == 0, "no action frame is left open");
            SkippedPrefixChecks(eve, mara);
            ProcedureClaimChecks(map, mara, zed);
            MultiMergeChecks(map, zed);
            SameEventChecks(map, zed, mara);

            // An attacker without a name: a wild animal is what it was, and not in the color for names.
            PawnKindDef animalKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Rat")
                ?? DefDatabase<PawnKindDef>.AllDefs.First(k => k.RaceProps != null && k.RaceProps.Animal && !k.RaceProps.Dryad);
            Pawn animal = PawnGenerator.GeneratePawn(new PawnGenerationRequest(animalKind, null, forceGenerateNewPawn: true));
            Find.WorldPawns.PassToWorld(animal, PawnDiscardDecideMode.KeepForever);
            List<Hediff> eveBeforeBite = eve.health.hediffSet.hediffs.ToList();
            eve.TakeDamage(Plain(DamageDefOf.Scratch, 3f, animal, PartNamed(eve, "Leg")));
            Hediff scratch = eve.health.hediffSet.hediffs.FirstOrDefault(h => !eveBeforeBite.Contains(h) && h is Hediff_Injury);
            WoundCause scratchCause = scratch != null ? Cause(scratch) : null;
            Check(animal.Name == null && scratchCause != null && !scratchCause.AttackerNamed && scratchCause.attacker == null
                && scratchCause.Attacker == animal.KindLabel, "a scratch from a wild " + animalKind.label + " records what it was, not a name, with no article",
                scratch != null ? Describe(scratch) : "no scratch");
            string scratchTip = scratch != null ? scratch.GetTooltip(eve, false) : "";
            Check(Strip(scratchTip).Contains("Cause: " + Find.ActiveLanguageWorker.WithIndefiniteArticlePostProcessed(animal.KindLabel)) && !scratchTip.Contains(NameHex),
                "its tooltip names it with an article, without the color for names", scratchTip);
            SavedLabelChecks(animal);

            // One of the colony's own: the game numbers it, "Rat 1", as its battle log calls it, which tells one of many
            // apart. Kept as it is, with the colony, not in the color for names, and without what it is, which it says.
            Pawn pet = PawnGenerator.GeneratePawn(new PawnGenerationRequest(animalKind, Faction.OfPlayer, forceGenerateNewPawn: true));
            if (pet.Name == null)
            {
                pet.GenerateNecessaryName();
            }
            List<Hediff> eveBeforePet = eve.health.hediffSet.hediffs.ToList();
            eve.TakeDamage(Plain(DamageDefOf.Scratch, 3f, pet, PartNamed(eve, "Arm")));
            // Kept for the save, only now: passed to the world, a free pawn of the colony goes to another faction.
            Find.WorldPawns.PassToWorld(pet, PawnDiscardDecideMode.KeepForever);
            Hediff petScratch = eve.health.hediffSet.hediffs.FirstOrDefault(h => !eveBeforePet.Contains(h) && h is Hediff_Injury);
            WoundCause petCause = petScratch != null ? Cause(petScratch) : null;
            string petTip = petScratch != null ? petScratch.GetTooltip(eve, false) : "";
            string colony = Faction.OfPlayer.Name;
            Check(pet.Name != null && pet.Name.Numerical && petCause != null && !petCause.AttackerNamed && petCause.Attacker == pet.LabelShortCap
                && petCause.attackerFaction == (colony.NullOrEmpty() ? null : colony)
                && Strip(petTip).Contains("Cause: " + pet.LabelShortCap + (colony.NullOrEmpty() ? "" : " (" + colony + ")")) && !petTip.Contains(NameHex),
                "a scratch from the colony's " + animalKind.label + ", numbered " + pet.Name?.ToStringShort + ", names it so, with the colony, not in the color for names",
                (petScratch != null ? Describe(petScratch) : "no scratch") + "\n" + petTip);

            // Wounds a pawn is made with: old, with no time or place.
            PreExistingChecks(enemy);

            // Anomaly: an attacker the player can't see stays unseen.
            UnseenChecks(enemy, dee);

            // Wounds from before the mod, which later injuries merge into.
            BeforeModChecks(map, vex, zed);

            // Anomaly: a metalhorror's emergence, during a surgical inspection and not.
            EmergenceChecks(map, mara);

            // Biotech: a deathless raider's brain, destroyed as Zed downs him.
            DownedChecks(map, enemy, zed, rifle);

            // A part another mod removes while the game checks whether a pawn is downed.
            ArmInDowningCheck(map, zed);

            // A condition that isn't a wound: the game's sentence only.
            OtherConditionChecks(map, zed);

            // A second hit dealt inside Zed's, which names no one, and an injury the game doesn't count as bad.
            Pawn elephant = SecondHitChecks(map, zed, out Tale wounded);
            NotBadCheck(map, zed);

            // Healing and cures (section 6, test 2), and cold and heat from the game's own givers.
            HealingChecks(map, zed);
            ResurrectionChecks(map, zed, vex, rifle);
            ExposureChecks(map, zed);

            // Zed's own weapons, after a change of language.
            BodyWeaponChecks(map, zed);

            // The metalhorror's other cases (Anomaly), and each expansion's own sources.
            MetalhorrorCaseChecks(map, mara);
            ExpansionChecks(map, mara, zed);

            // A wound with no place on the planet, another mod's finders for one, the lookup of another mod's method, and a
            // duplicated pawn's wounds.
            NoPlaceCheck(map, zed);
            CaravanCheck(map, zed);
            PlaceNameChecks();
            FinderChecks(map, zed);
            OptionalChecks();
            DuplicateChecks(map, zed);
            DuplicateMergeChecks(map, zed);
            DuplicateHiddenCheck(map, zed);

            // The time line's settings, on plain values and on Cal's merged burn.
            SettingsChecks(map, place);

            // Another mod's weapons, fired as the game fires them: last, as the game runs while their shots fly.
            ModWeaponChecks(map);

            // Void Awakening kills every free entity on this map. Run it before
            // the captive checks release their devourer for the reload comparison.
            DeathChecks(map, mara, zed);
            AttributionChecks(map, mara, zed);
            CasketChecks(map, zed);
            if (ModsConfig.OdysseyActive)
            {
                FishingChecks(map);
            }

            HoldingFragments(() => EnvironmentChecks(map, zed));

            // The colony is saved, with what load must find again, and no fire, which could burn someone before it looks.
            if (WithCombatExtended)
            {
                ClearIncendiaries(map, "on reload");
            }
            PutOutFires(map);
            AttackerHealthCheck(enemy);
            NamingFamily();
            // RimWorld can cull unused Wounded tales as later tests add more. Expect only what reaches the save.
            File.WriteAllLines(ExpectFile + ".elephant", new[] { elephant.ThingID,
                Find.TaleManager.AllTalesListForReading.Contains(wounded) ? wounded.GetUniqueLoadID() : "" });
            SaveColony(map);
        }

        // Quality Colors (Continued), which colors the game's labels for item quality.
        private const string QualityColorsId = "DawnsGlow.qualcolor";

        /// <summary>
        /// With Quality Colors loaded: the tooltip keeps the color it gives the rifle's quality, and follows when the color
        /// changes while the game runs, as it does from that mod's settings.
        /// </summary>
        private void QualityColorsChecks(Hediff wound, Pawn pawn, ThingDef rifle)
        {
            // Mods such as Combat Extended rename this gun. The color must survive with its actual label.
            string label = rifle.label + " (";
            string good = QualityCategory.Good.GetLabel();
            Check(good.Contains("<color=#") && Strip(good) == "good", "Quality Colors is loaded and colors the game's quality labels", good);
            string tip = wound.GetTooltip(pawn, false);
            Check(tip.Contains(label + good + ")"), "the missing arm's tooltip keeps Quality Colors' color for the rifle's quality", tip);

            // As a language whose weapon takes another form after "with" would have it.
            string form = WithLanguage(new LanguageWorker_Russian(), new Dictionary<string, string[]> { ["assault rifle"] = new[] { "assault rifle", "rifle of assault" } },
                () => WithTexts(new Dictionary<string, string> { ["OldWounds.AttackerWithWeapon"] = "{ATTACKER}, {lookup: {WEAPON}; owtest; 1}" },
                    () => CauseText.Description(new WoundCause
                    {
                        evidence = Evidence.Observed, attacker = "Vex", attackerNamed = true, weaponDef = "OWTest_NoSuchGun", weaponLabel = "assault rifle",
                        quality = (int)QualityCategory.Good,
                    }, null)));
            Check(form == Named("Vex") + ", rifle of assault (" + good + ")", "the quality keeps that color with the rifle's name in another form", form);

            // Its colors, as its settings page changes them: the label takes the new color at once. They are in its Mod
            // class's static `Settings`, found by the mod's `packageId`, as the class's namespace differs between its builds.
            Mod handle = LoadedModManager.ModHandles.FirstOrDefault(m =>
                string.Equals(m.Content?.PackageIdPlayerFacing, QualityColorsId, StringComparison.OrdinalIgnoreCase));
            object settings = handle?.GetType().GetField("Settings")?.GetValue(null);
            var colors = settings?.GetType().GetField("Colors")?.GetValue(settings) as Dictionary<QualityCategory, Color>;
            if (!Check(colors != null && colors.ContainsKey(QualityCategory.Good), "Quality Colors' colors can be read, to change one",
                handle == null ? "no Mod class" : settings == null ? "no settings in " + handle.GetType().FullName : "no colors"))
            {
                return;
            }
            Color old = colors[QualityCategory.Good];
            try
            {
                colors[QualityCategory.Good] = new Color(1f, 0f, 1f);
                string changed = QualityCategory.Good.GetLabel();
                tip = wound.GetTooltip(pawn, false);
                Check(changed.IndexOf("#FF00FF", StringComparison.OrdinalIgnoreCase) >= 0 && tip.Contains(label + changed + ")")
                    && !tip.Contains(good),
                    "with that color changed while the game runs, the tooltip takes the new one at once", tip);
            }
            finally
            {
                colors[QualityCategory.Good] = old;
            }
            tip = wound.GetTooltip(pawn, false);
            Check(tip.Contains(label + good + ")"), "and with it changed back, the old one", tip);
        }

        // Medical System Expansion 2, which keeps the parts under a prosthesis: a bionic arm comes with a bionic hand and
        // fingers, which can be wounded and lost on their own, where the game alone takes no wound under the arm.
        private const string MedicalSystemId = "MSE2.Core";

        /// <summary>
        /// With Medical System Expansion 2 loaded: Mara installs a bionic arm on Ike, which comes with its hand. Zed's cut
        /// on the bionic hand is Zed's. Vex's shot that takes a bionic finger off, the hand staying, is Vex's, with the
        /// rifle, and the bionic finger Mara installs in its place has no cause. Vex's shot that takes the bionic hand off
        /// is Vex's too, and the fingers lost with it, which the health tab doesn't list, have none. The cut went with the
        /// hand; load finds the missing hand's cause again, as it does every test wound's.
        /// </summary>
        private void MedicalSystemChecks(Map map, Pawn mara, Pawn zed, Pawn vex, ThingDef rifle, RecipeDef install)
        {
            Pawn ike = MakeColonist("Ike", map);
            BodyPartRecord arm = PartNamed(ike, "Arm");
            BodyPartRecord hand = arm.parts.First(p => p.def.defName == "Hand");
            Operate(ike, mara, install, arm.parent, null);
            string all = string.Join("; ", ike.health.hediffSet.hediffs.Select(h => h.LabelCap + " on " + (h.Part?.Label ?? "the body")));
            if (!Check(ike.health.hediffSet.hediffs.Any(h => h is Hediff_AddedPart && h.Part == arm.parent)
                && ike.health.hediffSet.hediffs.Any(h => h is Hediff_AddedPart && h.Part == hand),
                "Medical System Expansion 2 is loaded, and Mara's bionic arm on Ike comes with a bionic hand of its own", all))
            {
                return;
            }
            DamageInfo cut = new DamageInfo(DamageDefOf.Cut, 3f, 0f, -1f, zed, hand);
            cut.SetAllowDamagePropagation(false);
            ike.TakeDamage(cut);
            Hediff_Injury wound = ike.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == hand);
            string tip = wound != null ? Tip(wound, ike) : "";
            Check(wound != null && Cause(wound) is WoundCause cutCause && cutCause.Evidence == Evidence.Observed && cutCause.Attacker == "Zed"
                && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed ("),
                "Zed's cut on Ike's bionic hand is recorded as Zed's, and its tooltip says so once",
                wound != null ? Describe(wound) + "\n" + tip : "no wound on the bionic hand: " + all);
            string byRifle = "with " + rifle.label + " (good)";

            // A bionic finger shot off, the bionic hand staying: Vex's, as on a hand of flesh. Then a new one in its place.
            BodyPartRecord finger = hand.parts.First(p => p.def.defName == "Finger");
            Hediff_MissingPart lostFinger = ShootOff(ike, finger, vex, rifle);
            tip = lostFinger != null ? Tip(lostFinger, ike) : "";
            Check(lostFinger != null && ike.health.hediffSet.GetMissingPartsCommonAncestors().Contains(lostFinger)
                && Cause(lostFinger) is WoundCause fingerCause && fingerCause.Attacker == "Vex" && fingerCause.WeaponDef == rifle.defName
                && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Vex (") && tip.Contains(byRifle)
                && ike.health.hediffSet.hediffs.Any(h => h is Hediff_AddedPart && h.Part == hand),
                "Vex's shot takes a bionic finger off, the bionic hand staying; the health tab lists it, recorded as Vex's, and its tooltip"
                + " names the good rifle under one cause line", Parts(ike, hand) + "\n" + tip);
            RecipeDef installFinger = DefDatabase<RecipeDef>.GetNamedSilentFail("InstallBionicFinger");
            if (Check(installFinger != null, "Medical System Expansion 2 has a bionic finger to install"))
            {
                Operate(ike, mara, installFinger, finger, null);
                List<Hediff> onFinger = ike.health.hediffSet.hediffs.Where(h => h.Part == finger).ToList();
                Check(lostFinger != null && !ike.health.hediffSet.hediffs.Contains(lostFinger) && onFinger.Any(h => h is Hediff_AddedPart)
                    && !onFinger.Any(h => h is Hediff_MissingPart) && onFinger.All(h => Cause(h) == null),
                    "Mara installs a bionic finger in its place: the missing finger and its cause are gone, and nothing on the finger records one",
                    Parts(ike, hand));
            }

            Hediff_MissingPart lost = ShootOff(ike, hand, vex, rifle);
            tip = lost != null ? Tip(lost, ike) : "";
            Check(lost != null && ike.health.hediffSet.GetMissingPartsCommonAncestors().Contains(lost) && Cause(lost) is WoundCause shotCause
                && shotCause.Attacker == "Vex" && shotCause.WeaponDef == rifle.defName && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Vex (")
                && tip.Contains(byRifle) && (wound == null || !ike.health.hediffSet.hediffs.Contains(wound)),
                "Vex's shot takes the bionic hand off, which the health tab lists, recorded as Vex's; its tooltip names the good rifle under"
                + " one cause line, and the cut went with the hand", Parts(ike, arm.parent) + "\n" + tip);
            List<Hediff> underHand = ike.health.hediffSet.hediffs.Where(h => h is Hediff_MissingPart && h.Part != hand && IsUnder(h.Part, hand)).ToList();
            Check(underHand.Count == hand.parts.Count && underHand.All(h => Cause(h) == null),
                "the fingers lost with it, which the health tab doesn't list, record nothing, the replaced one included", Parts(ike, hand));
        }

        // Character Editor, whose presets hold a pawn's wounds as text, with none of Old Wounds' records. It loads one to
        // clone a pawn, to import one saved in another game, and to change a pawn's race.
        private const string CharacterEditorId = "void.charactereditor";

        /// <summary>
        /// With Character Editor loaded: Oda's missing leg, Vex's with the rifle, and her cut, Zed's, are recorded with
        /// their time. The clone of her that the editor makes as it saves and loads a preset has them again, as older
        /// wounds from before it was first seen, with no time; Oda keeps hers. A cut Zed deals the clone in the middle of
        /// that, as another mod's damage could, is Zed's, and a wound the editor adds to the clone one at a time is
        /// recorded at its time, as any other. The clone is kept among the world's pawns, whose wounds load compares too.
        /// </summary>
        private void CharacterEditorChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle)
        {
            const string tool = "CharacterEditor.HealthTool";
            const string preset = "CharacterEditor.PresetPawn";
            System.Reflection.MethodInfo rebuild = EditorMethod(tool, "SetHediffsFromSeparatedString", true, typeof(void), typeof(Pawn), typeof(string));
            System.Reflection.MethodInfo restoreOne = EditorMethod(tool, "AddHediffByName", true, typeof(void), typeof(Pawn), typeof(string), typeof(float),
                typeof(string), typeof(int), typeof(bool), typeof(int), typeof(int), typeof(int), typeof(string));
            System.Reflection.MethodInfo addOne = EditorMethod(tool, "AddHediff2", true, typeof(void), typeof(Pawn), typeof(bool), typeof(HediffDef), typeof(float),
                typeof(BodyPartRecord), typeof(bool), typeof(int), typeof(int), typeof(int), typeof(Pawn));
            System.Reflection.MethodInfo save = EditorMethod(preset, "SavePawn", false, typeof(string), typeof(Pawn), typeof(int));
            System.Reflection.MethodInfo generate = EditorMethod(preset, "GeneratePawn", false, typeof(void), typeof(bool), typeof(bool));
            List<string> lacking = new (System.Reflection.MethodInfo method, string what)[]
            {
                (rebuild, "static void HealthTool.SetHediffsFromSeparatedString(Pawn, string)"),
                (restoreOne, "static void HealthTool.AddHediffByName(Pawn, string, float, string, int, bool, int, int, int, string)"),
                (addOne, "static void HealthTool.AddHediff2(Pawn, bool, HediffDef, float, BodyPartRecord, bool, int, int, int, Pawn)"),
                (save, "string PresetPawn.SavePawn(Pawn, int)"), (generate, "void PresetPawn.GeneratePawn(bool, bool)"),
            }.Where(m => m.method == null).Select(m => m.what).ToList();
            if (!Check(lacking.Count == 0, "Character Editor has each method the tests use, by its exact signature",
                "none, or more than one, of: " + string.Join("; ", lacking)))
            {
                return;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(rebuild);
            Check(info != null && info.Owners.Contains("githubcreaker.OldWounds"),
                "Old Wounds patches Character Editor's HealthTool.SetHediffsFromSeparatedString, which its presets add a pawn's wounds again through");
            Pawn oda = MakeColonist("Oda", map);
            BodyPartRecord leg = PartNamed(oda, "Leg");
            BodyPartRecord arm = PartNamed(oda, "Arm");
            ShootOff(oda, leg, vex, rifle);
            DamageInfo cut = new DamageInfo(DamageDefOf.Cut, 3f, 0f, -1f, zed, arm);
            cut.SetAllowDamagePropagation(false);
            oda.TakeDamage(cut);
            List<Hediff> hers = oda.health.hediffSet.hediffs.Where(h => OldWounds.Capture.Eligible(h) && Cause(h)?.Evidence == Evidence.Observed).ToList();
            if (!Check(hers.Count == 2 && hers.Any(h => h is Hediff_MissingPart && h.Part == leg && Cause(h).Attacker == "Vex")
                && hers.Any(h => h is Hediff_Injury && h.Part == arm && Cause(h).Attacker == "Zed"),
                "Vex shoots Oda's leg off and Zed cuts her arm, each recorded", Parts(oda, oda.RaceProps.body.corePart))) return;

            // Zed's cut on the clone's neck, as the preset's first wound comes back, before the others.
            BodyPartRecord neck = PartNamed(oda, "Neck");
            Harmony harmony = new Harmony("owtest.restore");
            strikeBy = zed;
            strikePart = neck;
            strikeAt = -1;
            Pawn clone = null;
            try
            {
                harmony.Patch(restoreOne, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(StrikeDuringRestore))));
                object copy = Activator.CreateInstance(save.DeclaringType, nonPublic: true);
                save.Invoke(copy, new object[] { oda, -1 });
                generate.Invoke(copy, new object[] { true, true });
                clone = AccessTools.Field(save.DeclaringType, "pawn").GetValue(copy) as Pawn;
            }
            catch (Exception e)
            {
                Check(false, "Character Editor clones Oda through a preset", e.ToString());
                return;
            }
            finally
            {
                harmony.Unpatch(restoreOne, HarmonyPatchType.Postfix, harmony.Id);
                strikeBy = null;
            }
            Hediff_MissingPart cloneLeg = clone != null ? MissingPart(clone, leg) : null;
            Hediff cloneCut = clone?.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && h.Part == arm);
            // The wounds the health tab lists, not the missing parts under the missing leg, which never get a cause.
            List<Hediff_MissingPart> shown = clone?.health.hediffSet.GetMissingPartsCommonAncestors() ?? new List<Hediff_MissingPart>();
            List<Hediff> wounds = clone?.health.hediffSet.hediffs.Where(OldWounds.Capture.Eligible).ToList() ?? new List<Hediff>();
            Hediff strike = wounds.FirstOrDefault(h => h is Hediff_Injury && h.Part == neck);
            List<Hediff> restored = wounds.Where(h => h != strike).ToList();
            List<Hediff> listed = restored.Where(h => !(h is Hediff_MissingPart) || shown.Contains(h)).ToList();
            string legTip = cloneLeg != null ? Tip(cloneLeg, clone) : "";
            string cutTip = cloneCut != null ? Tip(cloneCut, clone) : "";
            string older = "Cause: unknown, from before " + clone?.LabelShort + " was first seen";
            Check(clone != null && clone != oda && clone.LabelShort == "Oda" && cloneLeg != null && cloneCut != null
                && listed.Count == 2 && listed.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting && c.Tick < 0)
                && restored.Except(listed).All(h => Cause(h) == null)
                && legTip.Contains(older) && cutTip.Contains(older) && CountOf(legTip, "Cause:") == 1 && CountOf(cutTip, "Cause:") == 1
                && !Dated(legTip) && !Dated(cutTip) && !legTip.Contains("Vex") && !cutTip.Contains("Zed"),
                "Character Editor's clone of Oda has her missing leg and cut again, each from before the clone was first seen, with no time",
                (clone != null ? Parts(clone, clone.RaceProps.body.corePart) : "no clone") + "\n" + legTip + "\n" + cutTip);
            string strikeTip = strike != null ? Tip(strike, clone) : "";
            Check(strike != null && strikeAt > 0 && strikeAt < restored.Count && Cause(strike) is WoundCause hit && hit.Evidence == Evidence.Observed
                && hit.Attacker == "Zed" && hit.Tick == Find.TickManager.TicksGame && CountOf(strikeTip, "Cause:") == 1 && strikeTip.Contains("Cause: Zed (")
                && Dated(strikeTip),
                "Zed's cut on the clone's neck, dealt as the preset's first wound came back, is recorded as Zed's, at its time",
                "struck with " + strikeAt + " of the " + restored.Count + " wounds back; " + Describe(strike) + "\n" + strikeTip);
            Hediff_MissingPart ownLeg = MissingPart(oda, leg);
            string ownTip = ownLeg != null ? Tip(ownLeg, oda) : "";
            Check(ownLeg != null && Cause(ownLeg) is WoundCause own && own.Evidence == Evidence.Observed && own.Attacker == "Vex"
                && ownTip.Contains("Cause: Vex (") && HasTimeSince(ownTip),
                "Oda keeps her missing leg's cause, Vex's, with its time", ownTip);
            if (clone == null)
            {
                return;
            }

            BodyPartRecord torso = PartNamed(clone, "Torso");
            addOne.Invoke(null, new object[] { clone, false, HediffDefOf.Cut, 2f, torso, false, -1, -1, -1, null });
            Hediff added = clone.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && h.Part == torso);
            string addedTip = added != null ? Tip(added, clone) : "";
            Check(added != null && Cause(added) is WoundCause now && now.Evidence != Evidence.PreExisting && now.Tick == Find.TickManager.TicksGame
                && Dated(addedTip),
                "a cut the editor adds to the clone's torso, one at a time, is recorded at its time", Describe(added) + "\n" + addedTip);
            // Kept, as the editor keeps its clones: the game may have given the clone relatives as it made it, whose
            // relations name it, so it is saved with them.
            Find.WorldPawns.PassToWorld(clone, PawnDiscardDecideMode.KeepForever);
            List<string> compared = Signatures(map);
            List<Hediff> missed = clone.health.hediffSet.hediffs.Where(OldWounds.Capture.Eligible)
                .Where(h => !compared.Any(l => l.StartsWith("Oda|" + h.def.defName + "|" + (h.Part?.Label ?? "body") + "|" + h.loadID + "|"))).ToList();
            Check(missed.Count == 0, "the clone's wounds, kept among the world's pawns, are among those load compares", string.Join("; ", missed.Select(Describe)));
        }

        private static Pawn strikeBy;
        private static BodyPartRecord strikePart;
        private static int strikeAt;

        /// <summary>
        /// The test patch on Character Editor's restore of one wound: cuts the pawn once, after the first, as another mod's
        /// damage could, and notes how many wounds the pawn had back then.
        /// </summary>
        /// <summary>
        /// A method of Character Editor's by its exact signature: declared by that type, static or not, giving that and
        /// taking exactly those, and not generic; null with none or more than one. An overload a later version adds is
        /// passed over, as Old Wounds passes it over.
        /// </summary>
        private static System.Reflection.MethodInfo EditorMethod(string type, string name, bool isStatic, Type returns, params Type[] parameters)
        {
            System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic | (isStatic ? System.Reflection.BindingFlags.Static : System.Reflection.BindingFlags.Instance);
            List<System.Reflection.MethodInfo> found = (AccessTools.TypeByName(type)?.GetMethods(flags) ?? new System.Reflection.MethodInfo[0])
                .Where(m => m.Name == name && !m.ContainsGenericParameters && m.ReturnType == returns
                    && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
                .ToList();
            return found.Count == 1 ? found[0] : null;
        }

        private static void StrikeDuringRestore(object[] __args)
        {
            if (strikeBy == null || __args.Length == 0 || !(__args[0] is Pawn pawn))
            {
                return;
            }
            Pawn by = strikeBy;
            strikeBy = null;
            strikeAt = pawn.health.hediffSet.hediffs.Count(OldWounds.Capture.Eligible);
            pawn.TakeDamage(Plain(DamageDefOf.Cut, 2f, by, strikePart));
        }

        private const string EbsgId = "EBSG.Framework";

        /// <summary>
        /// EBSG Framework, which gene mods build on. Its condition that takes off or damages chosen body parts does so with
        /// damage of its own kind, genetic damage, from no attacker and with no weapon, then removes itself: nothing says
        /// which condition it was, so each wound reads "not recorded", with the damage. Its outgoing damage stat scales a
        /// hit before it lands: a stronger hit still names its attacker. No mod the tests load uses the framework, so they
        /// make both conditions themselves, from its classes and defs, as a gene mod's XML would.
        /// </summary>
        private void EbsgChecks(Map map, Pawn zed)
        {
            Type props = AccessTools.TypeByName("EBSGFramework.HediffCompProperties_DamageBodyParts");
            Type comp = AccessTools.TypeByName("EBSGFramework.HediffComp_DamageBodyParts");
            Type partToDamage = AccessTools.TypeByName("EBSGFramework.PartToDamage");
            System.Reflection.FieldInfo toRemove = TypedField(props, "bodyPartsToRemove", typeof(List<BodyPartDef>));
            System.Reflection.FieldInfo removeCount = TypedField(props, "removeCount", typeof(int));
            System.Reflection.FieldInfo toDamage = partToDamage != null ? TypedField(props, "bodyPartsToDamage", typeof(List<>).MakeGenericType(partToDamage)) : null;
            System.Reflection.FieldInfo damageCount = TypedField(props, "damageCount", typeof(int));
            System.Reflection.FieldInfo damagePart = TypedField(partToDamage, "bodyPart", typeof(BodyPartDef));
            System.Reflection.FieldInfo damageAmount = TypedField(partToDamage, "damageAmount", typeof(float));
            DamageDef genetic = DefDatabase<DamageDef>.GetNamedSilentFail("EBSG_GeneticDamage");
            StatDef outgoing = DefDatabase<StatDef>.GetNamedSilentFail("EBSG_OutgoingDamageFactor");
            HediffCompProperties settings = props != null && typeof(HediffCompProperties).IsAssignableFrom(props) && props.GetConstructor(Type.EmptyTypes) != null
                ? (HediffCompProperties)Activator.CreateInstance(props) : null;
            List<string> lacking = new (object found, string what)[]
            {
                (settings != null && comp != null && settings.compClass == comp ? settings : null, "HediffCompProperties_DamageBodyParts, whose comp is HediffComp_DamageBodyParts"),
                (partToDamage?.GetConstructor(Type.EmptyTypes), "PartToDamage()"),
                (toRemove, "List<BodyPartDef> bodyPartsToRemove"), (removeCount, "int removeCount"),
                (toDamage, "List<PartToDamage> bodyPartsToDamage"), (damageCount, "int damageCount"),
                (damagePart, "BodyPartDef PartToDamage.bodyPart"), (damageAmount, "float PartToDamage.damageAmount"),
                (genetic?.hediff, "the damage def EBSG_GeneticDamage, with its injury"), (outgoing, "the stat EBSG_OutgoingDamageFactor"),
            }.Where(m => m.found == null).Select(m => m.what).ToList();
            if (!Check(lacking.Count == 0, "EBSG Framework has each class, field and def the tests use", "none, or not as the tests take it: " + string.Join("; ", lacking)))
            {
                return;
            }

            // Its condition, set to take off a leg and to deal 3 damage to an arm.
            Pawn eda = MakeColonist("Eda", map);
            BodyPartRecord leg = PartNamed(eda, "Leg");
            BodyPartRecord arm = PartNamed(eda, "Arm");
            toRemove.SetValue(settings, new List<BodyPartDef> { leg.def });
            removeCount.SetValue(settings, 1);
            object armDamage = Activator.CreateInstance(partToDamage);
            damagePart.SetValue(armDamage, arm.def);
            damageAmount.SetValue(armDamage, 3f);
            System.Collections.IList damaged = (System.Collections.IList)Activator.CreateInstance(toDamage.FieldType);
            damaged.Add(armDamage);
            toDamage.SetValue(settings, damaged);
            damageCount.SetValue(settings, 1);
            HediffDef decayDef = new HediffDef
            {
                defName = "OWTest_GeneticDecay", label = "genetic decay", hediffClass = typeof(HediffWithComps),
                comps = new List<HediffCompProperties> { settings },
            };
            List<Hediff> before = eda.health.hediffSet.hediffs.ToList();
            Hediff decay = eda.health.AddHediff(decayDef);
            HediffComp acting = (decay as HediffWithComps)?.comps?.FirstOrDefault(comp.IsInstanceOfType);
            if (Check(acting != null, "Eda has the framework's condition, with its comp", decay != null ? Describe(decay) : "not added"))
            {
                // It acts on one tick in twelve of the pawn's: the clock moves on to the next.
                int offset = (eda.HashOffsetTicks() % 12 + 12) % 12;
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + (12 - offset) % 12);
                float severity = 0f;
                acting.CompPostTick(ref severity);
                string reads = "Cause: not recorded (" + genetic.label + ")";
                Hediff_MissingPart lost = eda.health.hediffSet.hediffs.OfType<Hediff_MissingPart>()
                    .FirstOrDefault(h => !before.Contains(h) && h.Part.def == leg.def && !eda.health.hediffSet.PartIsMissing(h.Part.parent));
                string lostTip = lost != null ? Tip(lost, eda) : "";
                Check(lost != null && Cause(lost) is WoundCause lc && lc.Evidence == Evidence.Unrecorded && lc.Attacker == null
                    && CountOf(lostTip, "Cause:") == 1 && lostTip.Contains(reads),
                    "the framework's condition takes off Eda's leg with its genetic damage, from no one, and the loss reads \"" + reads + "\"",
                    lost != null ? Describe(lost) + "\n" + lostTip : Parts(eda, leg));
                Hediff_Injury hurt = eda.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                    .FirstOrDefault(h => !before.Contains(h) && h.def == genetic.hediff && h.Part.def == arm.def);
                string hurtTip = hurt != null ? Tip(hurt, eda) : "";
                Check(hurt != null && Cause(hurt) is WoundCause hc && hc.Evidence == Evidence.Unrecorded && hc.Attacker == null
                    && CountOf(hurtTip, "Cause:") == 1 && hurtTip.Contains(reads),
                    "it damages Eda's arm with genetic damage too, which reads the same", hurt != null ? Describe(hurt) + "\n" + hurtTip : Parts(eda, arm));
                Check(!eda.health.hediffSet.hediffs.Contains(decay), "the condition removes itself once it has acted", Describe(decay));
            }
            // The save can't name a def the tests made.
            if (eda.health.hediffSet.hediffs.Contains(decay))
            {
                eda.health.RemoveHediff(decay);
            }

            // Zed with a condition that doubles Zed's outgoing damage: the cut is twice the plain one, and names Zed. Against
            // a plain cut, as the game can scale damage to colonists too.
            Hediff_Injury plain = Wound(eda, zed, "Torso");
            HediffDef strengthDef = new HediffDef
            {
                defName = "OWTest_GeneticStrength", label = "genetic strength", hediffClass = typeof(HediffWithComps), isBad = false,
                stages = new List<HediffStage> { new HediffStage { statFactors = new List<StatModifier> { new StatModifier { stat = outgoing, value = 2f } } } },
            };
            // As the game starts, it reads once and keeps for good a stat that no def loaded then can change
            // (StatDef.SetImmutability), as this one is without Biotech: the framework gives it stat parts only with Biotech.
            // A gene mod's condition in its XML would count; one made here doesn't, so the stat is made one the game reads
            // anew, as it would have been, until the check is done.
            bool immutable = outgoing.immutable;
            if (immutable)
            {
                outgoing.immutable = false;
                outgoing.Worker.SetCacheability(false);
            }
            Hediff strength = zed.health.AddHediff(strengthDef);
            try
            {
                // The framework reads the stat from the game's cache, which an uncached read refreshes.
                float factor = zed.GetStatValue(outgoing);
                Hediff_Injury cut = Wound(eda, zed, "Neck");
                Check(Mathf.Approximately(factor, 2f) && plain != null && cut != null && Mathf.Approximately(cut.Severity, 2f * plain.Severity)
                    && Cause(cut) is WoundCause cc && cc.Evidence == Evidence.Observed && cc.Attacker == "Zed",
                    "with Zed's outgoing damage doubled, Zed's cut on Eda's neck is twice the plain one on Eda's torso, and names Zed",
                    "factor " + factor + (immutable ? ", the stat made one the game reads anew" : "") + "; plain "
                    + (plain != null ? plain.Severity.ToString() : "none") + "; " + (cut != null ? "doubled " + cut.Severity + ", " + Describe(cut) : "no cut"));
            }
            finally
            {
                zed.health.RemoveHediff(strength);
                outgoing.Worker.ClearCacheForThing(zed);
                if (immutable)
                {
                    outgoing.immutable = true;
                    outgoing.Worker.SetCacheability(true);
                }
            }
        }

        /// <summary>A field of this type by its name and exact type, or null where the type or the field isn't there.</summary>
        private static System.Reflection.FieldInfo TypedField(Type type, string name, Type fieldType)
        {
            System.Reflection.FieldInfo field = type != null ? AccessTools.Field(type, name) : null;
            return field != null && !field.IsStatic && field.FieldType == fieldType ? field : null;
        }

        private const string CharacterDevelopmentId = "ferny.characterdevelopment";

        /// <summary>
        /// Character Development, which gives pawns wants and a reward for each one fulfilled. Two of the rewards reach a
        /// pawn's health, each with a condition of its own that isn't a wound: a boost to the immune system, and the quirk
        /// of walking fast, which goes again with the quirk. Old Wounds gives neither anything. The mod also has rewards
        /// that heal a scar and restore a lost part, but its defs leave them out, so no player gets them.
        /// </summary>
        private void CharacterDevelopmentChecks(Map map)
        {
            Type rewardType = AccessTools.TypeByName("WantsAndQuirks.RewardDef");
            Type quirkType = AccessTools.TypeByName("WantsAndQuirks.Quirk");
            Type workerType = AccessTools.TypeByName("WantsAndQuirks.RewardWorker");
            System.Reflection.PropertyInfo worker = rewardType != null ? AccessTools.Property(rewardType, "Worker") : null;
            System.Reflection.FieldInfo hediff = TypedField(rewardType, "hediff", typeof(HediffDef));
            System.Reflection.FieldInfo quirkDef = TypedField(quirkType, "def", rewardType);
            System.Reflection.MethodInfo acquired = quirkType != null
                ? EditorMethod("WantsAndQuirks.RewardWorker", "OnAcquired", false, typeof(void), typeof(Pawn), quirkType) : null;
            System.Reflection.MethodInfo removed = quirkType != null
                ? EditorMethod("WantsAndQuirks.RewardWorker", "OnRemoved", false, typeof(void), typeof(Pawn), quirkType) : null;
            Def boost = rewardType != null ? GenDefDatabase.GetDefSilentFail(rewardType, "WQ_RewardBoostImmune", false) : null;
            Def walker = rewardType != null ? GenDefDatabase.GetDefSilentFail(rewardType, "WQ_Quirk_FastWalker", false) : null;
            List<string> lacking = new (object found, string what)[]
            {
                (worker != null && worker.PropertyType == workerType ? worker : null, "RewardWorker RewardDef.Worker"),
                (hediff, "HediffDef RewardDef.hediff"), (quirkType?.GetConstructor(Type.EmptyTypes), "Quirk()"), (quirkDef, "RewardDef Quirk.def"),
                (acquired, "void RewardWorker.OnAcquired(Pawn, Quirk)"), (removed, "void RewardWorker.OnRemoved(Pawn, Quirk)"),
                (boost != null ? hediff?.GetValue(boost) : null, "the reward WQ_RewardBoostImmune, with its condition"),
                (walker != null ? hediff?.GetValue(walker) : null, "the reward WQ_Quirk_FastWalker, with its condition"),
            }.Where(m => m.found == null).Select(m => m.what).ToList();
            if (!Check(lacking.Count == 0, "Character Development has each class, member and reward the tests use",
                "none, or not as the tests take it: " + string.Join("; ", lacking)))
            {
                return;
            }
            Pawn uma = MakeColonist("Uma", map);
            foreach (Def reward in new[] { boost, walker })
            {
                HediffDef given = (HediffDef)hediff.GetValue(reward);
                object quirk = Activator.CreateInstance(quirkType);
                quirkDef.SetValue(quirk, reward);
                object rewardWorker = worker.GetValue(reward);
                acquired.Invoke(rewardWorker, new[] { uma, quirk });
                Hediff got = uma.health.hediffSet.GetFirstHediffOfDef(given);
                string tip = got != null ? Tip(got, uma) : "";
                Check(got != null && Cause(got) == null && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                    "Character Development's reward \"" + reward.label + "\" gives Uma its condition, " + given.label + ", which gets nothing from Old Wounds",
                    got != null ? Describe(got) + "\n" + tip : "no " + given.defName);
                removed.Invoke(rewardWorker, new[] { uma, quirk });
                if (got != null && uma.health.hediffSet.hediffs.Contains(got))
                {
                    uma.health.RemoveHediff(got);
                }
            }
        }

        private const string PsycastsId = "VanillaExpanded.VPsycastsE";

        /// <summary>
        /// Vanilla Psycasts Expanded, whose psycasts are Vanilla Expanded Framework's abilities: Ada, given a psylink, casts
        /// them by each ability's own Cast, as a psycaster does once the player has picked the target. Each psycast here hurts,
        /// grows a part back or brings the dead back, and adds a condition of its own that isn't a wound.
        /// </summary>
        private void PsycastChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle)
        {
            Type compType = AccessTools.TypeByName("VEF.Abilities.CompAbilities");
            Type defType = AccessTools.TypeByName("VEF.Abilities.AbilityDef");
            Type abilityType = AccessTools.TypeByName("VEF.Abilities.Ability");
            System.Reflection.MethodInfo give = defType != null
                ? EditorMethod("VEF.Abilities.CompAbilities", "GiveAbility", false, typeof(void), defType) : null;
            System.Reflection.PropertyInfo learned = compType != null ? AccessTools.Property(compType, "LearnedAbilities") : null;
            System.Reflection.MethodInfo cast = EditorMethod("VEF.Abilities.Ability", "Cast", false, typeof(void), typeof(GlobalTargetInfo[]));
            System.Reflection.FieldInfo abilityDef = TypedField(abilityType, "def", defType);
            System.Reflection.FieldInfo cooldown = TypedField(abilityType, "cooldown", typeof(int));
            Def Psycast(string name) => defType != null ? GenDefDatabase.GetDefSilentFail(defType, name, false) : null;
            Def regrow = Psycast("VPE_RegrowLimbs"), shock = Psycast("VPE_PsychicShock"), ball = Psycast("VPE_BallLightning"), resurrect = Psycast("VPE_Resurrect");
            HediffDef Condition(string name) => DefDatabase<HediffDef>.GetNamedSilentFail(name);
            HediffDef implant = Condition("VPE_PsycastAbilityImplant"), coma = Condition("VPE_RegrowLimbs"), regenerating = Condition("VPE_Regenerating");
            HediffDef shocked = Condition("VPE_PsychicShock"), sacrificed = Condition("VPE_Sacrificed");
            List<string> lacking = new (object found, string what)[]
            {
                (give, "void CompAbilities.GiveAbility(AbilityDef)"),
                (learned != null && typeof(System.Collections.IEnumerable).IsAssignableFrom(learned.PropertyType) ? learned : null, "CompAbilities.LearnedAbilities"),
                (cast, "void Ability.Cast(params GlobalTargetInfo[])"), (abilityDef, "AbilityDef Ability.def"), (cooldown, "int Ability.cooldown"),
                (regrow, "the psycast VPE_RegrowLimbs"), (shock, "the psycast VPE_PsychicShock"), (ball, "the psycast VPE_BallLightning"),
                (resurrect, "the psycast VPE_Resurrect"), (implant, "the condition VPE_PsycastAbilityImplant"), (coma, "the condition VPE_RegrowLimbs"),
                (regenerating, "the condition VPE_Regenerating"), (shocked, "the condition VPE_PsychicShock"), (sacrificed, "the condition VPE_Sacrificed"),
            }.Where(m => m.found == null).Select(m => m.what).ToList();
            if (!Check(lacking.Count == 0, "Vanilla Psycasts Expanded and its framework have each class, member and def the tests use",
                "none, or not as the tests take it: " + string.Join("; ", lacking)))
            {
                return;
            }

            Pawn ada = MakeColonist("Ada", map);
            ada.ChangePsylinkLevel(1, sendLetter: false);
            ThingComp abilities = ada.AllComps.FirstOrDefault(compType.IsInstanceOfType);
            if (!Check(ada.health.hediffSet.HasHediff(implant) && abilities != null, "Ada gets a psylink, and with it Vanilla Psycasts Expanded's psycasts",
                string.Join("; ", ada.health.hediffSet.hediffs.Select(h => h.def.defName)) + "; abilities: " + (abilities != null)))
            {
                return;
            }
            // Each time with no neural heat, full psyfocus and no cooldown, so that nothing stops the next.
            void CastAs(Def psycast, GlobalTargetInfo target)
            {
                give.Invoke(abilities, new object[] { psycast });
                object ability = ((System.Collections.IEnumerable)learned.GetValue(abilities)).Cast<object>().First(a => abilityDef.GetValue(a) == psycast);
                ada.psychicEntropy.RemoveAllEntropy();
                ada.psychicEntropy.RechargePsyfocus();
                cooldown.SetValue(ability, 0);
                cast.Invoke(ability, new object[] { new[] { target } });
            }

            RegrowChecks(map, regrow, coma, regenerating, CastAs, zed, vex, rifle);
            PsychicShockChecks(map, ada, shock, shocked, CastAs);
            BallLightningChecks(map, ada, ball, CastAs, zed.Faction);
            PsycastResurrectionChecks(map, ada, resurrect, sacrificed, CastAs, zed, vex, rifle);
            ada.drafter.Drafted = false;
        }

        /// <summary>
        /// Every cell of the map, those within the radius of its middle first, nearest first. The game makes a new map for each
        /// launch, and the middle of a mountainous one can lack the room a check needs.
        /// </summary>
        private static IEnumerable<IntVec3> MiddleFirst(Map map, float radius) =>
            GenRadial.RadialCellsAround(map.Center, radius, useCenter: true).Concat(map.AllCells);

        private static void PutOutFires(Map map)
        {
            foreach (Thing fire in map.listerThings.ThingsOfDef(ThingDefOf.Fire).ToList())
            {
                fire.Destroy();
            }
        }

        /// <summary>
        /// Regrow limbs: a coma in which the lost parts grow back, one at a time, each as a "regenerating" injury that
        /// heals, which the game doesn't count as bad, and isn't a wound. The part's loss goes, and its cause with it, and
        /// a cut on the new part is a cut of its own.
        /// </summary>
        private void RegrowChecks(Map map, Def regrow, HediffDef coma, HediffDef regenerating, Action<Def, GlobalTargetInfo> castAs, Pawn zed, Pawn vex, ThingDef rifle)
        {
            Pawn bryn = MakeColonist("Bryn", map);
            BodyPartRecord arm = PartNamed(bryn, "Arm");
            Hediff_MissingPart lost = ShootOff(bryn, arm, vex, rifle);
            if (!Check(lost != null && Cause(lost)?.Attacker == "Vex", "Vex shoots off Bryn's arm, recorded as Vex's", Parts(bryn, arm)))
            {
                return;
            }
            castAs(regrow, new GlobalTargetInfo(bryn));
            Hediff sleep = bryn.health.hediffSet.GetFirstHediffOfDef(coma);
            string tip = sleep != null ? Tip(sleep, bryn) : "";
            if (!Check(sleep != null && Cause(sleep) == null && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                "Ada casts regrow limbs on Bryn, and the regenerative coma, a condition, gets nothing from Old Wounds",
                sleep != null ? Describe(sleep) + "\n" + tip : "no coma: " + string.Join("; ", bryn.health.hediffSet.hediffs.Select(h => h.def.defName))))
            {
                return;
            }
            try
            {
                // The coma works on every 2500th tick: it heals a wound a little, or with none, grows a lost part back.
                Find.TickManager.DebugSetTicksGame((Find.TickManager.TicksGame / 2500 + 1) * 2500);
                sleep.PostTick();
                // The game marks each part under a lost one missing too, and the coma grows them all back at once, the
                // arm, its bones, the hand and the fingers, each regenerating.
                List<Hediff> regrown = bryn.health.hediffSet.hediffs.Where(h => h.def == regenerating && IsUnder(h.Part, arm)).ToList();
                Hediff regrowing = regrown.FirstOrDefault(h => h.Part == arm);
                CheckGone(bryn, lost, "the coma grows Bryn's arm back: its loss goes, with Vex's cause");
                tip = regrowing != null ? Tip(regrowing, bryn) : "";
                // The mod's regenerating is an injury the game doesn't count as bad, which no one dealt: no wound.
                Check(regrowing != null && MissingPart(bryn, arm) == null && !bryn.health.hediffSet.hediffs.OfType<Hediff_MissingPart>().Any(h => IsUnder(h.Part, arm))
                    && regrown.All(h => !h.def.isBad && !OldWounds.Capture.Eligible(h) && Cause(h) == null && !Tip(h, bryn).Contains("Cause:")
                        && !Tip(h, bryn).Contains("On record for") && !Tip(h, bryn).Contains("Vex")),
                    "the arm and the parts under it grow back regenerating, which the game doesn't count as bad, and none gets anything from Old Wounds",
                    Parts(bryn, arm) + "\n" + tip);
                if (regrowing == null)
                {
                    return;
                }
                Log.Message(P + "NOTE " + regrown.Count + " parts regenerating, the arm's: " + Describe(regrowing));
                Sample("a part growing back in Vanilla Psycasts Expanded's regenerative coma", tip);
                // On until the arm takes a cut: each time, the coma heals one of the regenerating parts, at random, a point.
                for (int i = 0; i < 2000 && bryn.health.hediffSet.hediffs.Contains(regrowing) && regrowing.Severity > 10f; i++)
                {
                    sleep.PostTick();
                }
                if (!Check(!bryn.health.hediffSet.hediffs.Contains(regrowing) || regrowing.Severity <= 10f, "the coma heals the regrown arm enough to take a cut",
                    Parts(bryn, arm)))
                {
                    return;
                }
            }
            finally
            {
                bryn.health.RemoveHediff(sleep);
            }
            Hediff_Injury cut = Wound(bryn, zed, "Arm");
            tip = cut != null ? Tip(cut, bryn) : "";
            Check(cut != null && Cause(cut) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Zed"
                && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed") && !tip.Contains("Vex"),
                "Zed cuts the regrown arm, and the cut is Zed's alone, with nothing of the arm Vex shot off", Parts(bryn, arm) + "\n" + tip);
        }

        /// <summary>
        /// Psychic shock: a stun that, at times, burns the target's brain, the caster dealing the burn. Seeded casts until
        /// one does.
        /// </summary>
        private void PsychicShockChecks(Map map, Pawn ada, Def shock, HediffDef shocked, Action<Def, GlobalTargetInfo> castAs)
        {
            Pawn cy = MakeColonist("Cy", map);
            Hediff burn = null;
            int casts = 0;
            for (int seed = 0; seed < 40 && burn == null; seed++, casts++)
            {
                List<Hediff> before = cy.health.hediffSet.hediffs.ToList();
                Rand.PushState(seed);
                try
                {
                    castAs(shock, new GlobalTargetInfo(cy));
                }
                finally
                {
                    Rand.PopState();
                    PutOutFires(map);
                }
                burn = cy.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && OldWounds.Capture.Eligible(h));
            }
            string tip = burn != null ? Tip(burn, cy) : "";
            Check(burn != null && Cause(burn) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Ada"
                && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Ada"),
                "Ada's psychic shock burns Cy's brain, and the burn is recorded as Ada's", burn != null ? Describe(burn) + "\n" + tip : "no burn in " + casts + " casts");
            Hediff stun = cy.health.hediffSet.GetFirstHediffOfDef(shocked);
            tip = stun != null ? Tip(stun, cy) : "";
            Check(stun != null && Cause(stun) == null && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                "the psychic shock itself, a condition, gets nothing from Old Wounds", stun != null ? Describe(stun) + "\n" + tip : "no psychic shock");
            foreach (Hediff h in cy.health.hediffSet.hediffs.Where(h => h.def == shocked).ToList())
            {
                cy.health.RemoveHediff(h);
            }
        }

        /// <summary>
        /// Ball lightning: a slow ball that zaps the caster's enemies near it as it flies, and bursts where it lands. Each
        /// zap's damage gives the ball as its instigator; the battle log's line gives the caster. Dax, a raider, stunned,
        /// stands to one side of its path, where the ball passes a few seconds after it is cast.
        /// </summary>
        private void BallLightningChecks(Map map, Pawn ada, Def ball, Action<Def, GlobalTargetInfo> castAs, Faction enemy)
        {
            const int Flight = 28, Along = 15, Aside = 3;
            bool Open(IntVec3 c) => c.InBounds(map) && c.Standable(map) && c.GetFirstPawn(map) == null;
            IntVec3 from = MiddleFirst(map, 25f).FirstOrDefault(c =>
                Enumerable.Range(0, Flight + 2).All(i => Open(c + IntVec3.East * i)) && Open(c + new IntVec3(Along, 0, Aside)));
            if (!Check(from.IsValid && from != default(IntVec3), "the map has a line of open ground for ball lightning"))
            {
                return;
            }
            Pawn dax = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(enemy), enemy, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, forceNoGear: true));
            dax.Name = new NameTriple("Dax", "Dax", LastName);
            dax.health.Reset();
            GenSpawn.Spawn(dax, from + new IntVec3(Along, 0, Aside), map);
            dax.stances.stunner.StunFor(2000, null, addBattleLog: false, showMote: false);
            Stand(ada, from);
            List<Hediff> before = dax.health.hediffSet.hediffs.ToList();
            List<Hediff> zapped = new List<Hediff>();
            int ticks = 0;
            try
            {
                castAs(ball, new GlobalTargetInfo(from + IntVec3.East * Flight, map));
                for (; ticks < 600 && zapped.Count == 0; ticks++)
                {
                    Find.TickManager.DoSingleTick();
                    zapped = dax.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                }
            }
            finally
            {
                foreach (Thing flying in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).ToList())
                {
                    flying.Destroy();
                }
                PutOutFires(map);
            }
            string label = DefDatabase<ThingDef>.GetNamedSilentFail("VPE_BallLightning")?.label ?? "ball lightning";
            Hediff hit = zapped.FirstOrDefault();
            string tip = hit != null ? Tip(hit, dax) : "";
            Check(hit != null && Cause(hit) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker != null && c.Attacker.Contains(label),
                "Ada's ball lightning zaps Dax as it passes, and the wound is recorded as the ball's, which the damage gives",
                hit != null ? string.Join("; ", zapped.Select(Describe)) + "\n" + tip : "no wound in " + ticks + " ticks");
            if (hit != null)
            {
                // The zap's line in the battle log names Ada, as the game words the ball's hits: the tooltip gives it, and
                // keeps it once the log drops it.
                string sentence = Strip(hit.combatLogText);
                Check(!sentence.NullOrEmpty() && sentence.Contains("Ada") && CountOf(tip, "Cause:") == 1 && tip.Contains(sentence),
                    "its tooltip gives the game's line for the zap, which names Ada, under one cause line", tip);
                hit.combatLogEntry = null;
                tip = Tip(hit, dax);
                Check(!sentence.NullOrEmpty() && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence),
                    "and still once the log has dropped the zap", tip);
                Sample("a zap of Vanilla Psycasts Expanded's ball lightning", tip);
            }
            // Off the map, kept with the world's pawns, as the attackers are, so that Dax doesn't fight on through the rest.
            // A zap to the brain can kill Dax, whom the game has then taken off the map itself: the corpse stays there.
            if (dax.Spawned)
            {
                dax.DeSpawn();
                Find.WorldPawns.PassToWorld(dax, PawnDiscardDecideMode.KeepForever);
            }
        }

        /// <summary>
        /// Resurrection by psycast: a soul falls onto the corpse, and every wound and lost part is healed before the pawn
        /// comes back, so none keeps its cause. The caster sacrifices a finger for it, a condition, not a wound.
        /// </summary>
        private void PsycastResurrectionChecks(Map map, Pawn ada, Def resurrect, HediffDef sacrificed, Action<Def, GlobalTargetInfo> castAs,
            Pawn zed, Pawn vex, ThingDef rifle)
        {
            Pawn fen = MakeColonist("Fen", map);
            Hediff_Injury scar = Scar(fen, zed, "Leg");
            Hediff_MissingPart finger = ShootOff(fen, PartNamed(fen, "Finger"), vex, rifle);
            if (!Check(scar != null && Cause(scar)?.Attacker == "Zed" && Cause(finger)?.Attacker == "Vex",
                "Fen has a scar from Zed and a finger Vex shot off, each recorded", string.Join("; ", fen.health.hediffSet.hediffs.Select(Describe))))
            {
                return;
            }
            fen.Kill(null);
            Corpse corpse = fen.Corpse;
            if (!Check(fen.Dead && corpse != null && corpse.Spawned, "Fen dies, and lies there"))
            {
                return;
            }
            List<Hediff> adaBefore = ada.health.hediffSet.hediffs.ToList();
            castAs(resurrect, new GlobalTargetInfo(corpse));
            int ticks = 0;
            for (; ticks < 1500 && fen.Dead; ticks++)
            {
                Find.TickManager.DoSingleTick();
            }
            if (!Check(!fen.Dead && fen.Spawned, "Ada's psycast brings Fen back", "still dead after " + ticks + " ticks"))
            {
                return;
            }
            CheckGone(fen, scar, "the scar Zed left goes as Fen comes back, with its cause, as the psycast heals every wound first");
            CheckGone(fen, finger, "the finger grows back, and its loss goes, with Vex's cause");
            List<Hediff> kept = fen.health.hediffSet.hediffs.Where(h => Cause(h) is WoundCause c && (c.Attacker == "Zed" || c.Attacker == "Vex")).ToList();
            Check(kept.Count == 0, "nothing on Fen keeps Zed's or Vex's cause", string.Join("; ", kept.Select(Describe)));
            Hediff given = ada.health.hediffSet.hediffs.FirstOrDefault(h => !adaBefore.Contains(h) && h.def == sacrificed);
            string tip = given != null ? Tip(given, ada) : "";
            Check(given != null && Cause(given) == null && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                "Ada's finger, sacrificed to the psycast, is a condition, not a wound, and gets nothing from Old Wounds",
                given != null ? Describe(given) + "\n" + tip : "no sacrificed finger");
        }

        private const string ProstheticsId = "vat.epoeforked";

        /// <summary>
        /// Expanded Prosthetics and Organ Engineering - Forked: its operations, done as a doctor completes them. Synthetic
        /// tissue mends a scar, which goes with its cause, and a failed mend leaves the scar as it was; its prostheses
        /// replace a wounded part and a lost one, taking their wounds and causes away; a failed install wounds the patient
        /// as the game's own do; and an organ taken out and replaced, then taken out again, records each operation. What
        /// stays is among the wounds `load` compares.
        /// </summary>
        private void ProstheticsChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle, Pawn doctor)
        {
            RecipeDef Recipe(string name) => DefDatabase<RecipeDef>.GetNamedSilentFail(name);
            RecipeDef mend = Recipe("EPIA_RepairScar"), hand = Recipe("InstallSimpleProstheticHand"), leg = Recipe("InstallAdvancedBionicLeg");
            RecipeDef arm = Recipe("InstallAdvancedBionicArm"), kidney = Recipe("InstallSyntheticKidney"), remove = Recipe("RemoveBodyPart");
            List<string> lacking = new (RecipeDef found, string what)[]
            {
                (mend, "EPIA_RepairScar"), (hand, "InstallSimpleProstheticHand"), (leg, "InstallAdvancedBionicLeg"),
                (arm, "InstallAdvancedBionicArm"), (kidney, "InstallSyntheticKidney"), (remove, "RemoveBodyPart"),
            }.Where(r => r.found == null).Select(r => r.what).ToList();
            if (!Check(lacking.Count == 0, "Expanded Prosthetics and Organ Engineering has each operation the tests use", "none of " + string.Join(", ", lacking)))
            {
                return;
            }
            string by = doctor.LabelShort;
            bool AddedAlone(Pawn pawn, BodyPartRecord part) => pawn.health.hediffSet.hediffs.OfType<Hediff_AddedPart>().FirstOrDefault(h => h.Part == part)
                is Hediff_AddedPart added && Cause(added) == null && !Tip(added, pawn).Contains("Cause:");

            // Synthetic tissue mends a scar, and a failed mend leaves it.
            Pawn jas = MakeColonist("Jas", map);
            Hediff_Injury scar = Scar(jas, zed, "Leg");
            if (Check(scar != null && Cause(scar)?.Attacker == "Zed", "Zed's cut on Jas's leg scars, recorded as Zed's", Describe(scar)))
            {
                Operate(jas, doctor, mend, scar.Part, null);
                CheckGone(jas, scar, by + " mends Jas's scar with synthetic tissue, and it goes, with Zed's cause");
            }
            Hediff_Injury kept = Scar(jas, zed, "Arm");
            WoundCause keptCause = Cause(kept);
            if (Check(kept != null && keptCause?.Attacker == "Zed", "Zed's cut on Jas's arm scars, recorded as Zed's", Describe(kept)))
            {
                List<Hediff> before = jas.health.hediffSet.hediffs.ToList();
                Operate(jas, doctor, mend, kept.Part, FailureOutcome("FailedMend"));
                List<Hediff> failed = NewWounds(jas, before);
                string tip = Tip(kept, jas);
                Check(jas.health.hediffSet.hediffs.Contains(kept) && Cause(kept) == keptCause && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed"),
                    "a failed mend leaves the scar on Jas's arm as it was, still Zed's", Describe(kept) + "\n" + tip);
                Check(failed.Count > 0 && failed.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && c.Failed && c.Doctor == by),
                    "the failed mend's wounds are " + by + "'s failed operation's", string.Join("; ", failed.Select(Describe)));
            }

            // Prostheses in place of a wounded hand and a lost leg, and an arm whose install fails.
            Pawn tor = MakeColonist("Tor", map);
            BodyPartRecord torHand = PartNamed(tor, "Hand");
            Hediff_Injury handCut = Wound(tor, zed, "Hand");
            if (Check(handCut != null && Cause(handCut)?.Attacker == "Zed", "Zed cuts Tor's hand", Describe(handCut)))
            {
                Operate(tor, doctor, hand, torHand, null);
                CheckGone(tor, handCut, by + " fits a simple prosthetic hand in place of Tor's cut hand, and the cut goes, with Zed's cause");
                Check(AddedAlone(tor, torHand), "the prosthetic hand gets nothing from Old Wounds", Parts(tor, torHand));
            }
            BodyPartRecord torLeg = PartNamed(tor, "Leg");
            Hediff_MissingPart lostLeg = ShootOff(tor, torLeg, vex, rifle);
            if (Check(lostLeg != null && Cause(lostLeg)?.Attacker == "Vex", "Vex shoots off Tor's leg, recorded as Vex's", Parts(tor, torLeg)))
            {
                Operate(tor, doctor, leg, torLeg, null);
                CheckGone(tor, lostLeg, "an advanced bionic leg in place of the leg Vex shot off takes the loss away, with Vex's cause");
                Check(AddedAlone(tor, torLeg) && !tor.health.hediffSet.hediffs.Any(h => h.Part != null && IsUnder(h.Part, torLeg) && Cause(h) != null),
                    "the bionic leg, and the parts under it, get nothing from Old Wounds", Parts(tor, torLeg));
            }
            BodyPartRecord shoulder = tor.RaceProps.body.AllParts.Last(p => p.def.defName == "Shoulder");
            List<Hediff> beforeArm = tor.health.hediffSet.hediffs.ToList();
            Operate(tor, doctor, arm, shoulder, FailureOutcome("FailedBionicArm"));
            List<Hediff> fromFailure = NewWounds(tor, beforeArm);
            Check(fromFailure.Count > 0 && !tor.health.hediffSet.hediffs.OfType<Hediff_AddedPart>().Any(h => IsUnder(h.Part, shoulder))
                && fromFailure.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && c.Failed && c.Doctor == by),
                "a failed install of an advanced bionic arm on Tor installs nothing, and its wounds are " + by + "'s failed operation's",
                string.Join("; ", fromFailure.Select(Describe)));

            // An organ taken out, replaced, and the replacement taken out again.
            Pawn ren = MakeColonist("Ren", map);
            BodyPartRecord renKidney = PartNamed(ren, "Kidney");
            Operate(ren, doctor, remove, renKidney, null);
            Hediff_MissingPart taken = MissingPart(ren, renKidney);
            WoundCause takenCause = Cause(taken);
            if (Check(takenCause != null && takenCause.Context == WoundContext.Operation && !takenCause.Failed && takenCause.Doctor == by,
                by + " takes out Ren's kidney, and its loss records the operation", Describe(taken)))
            {
                Operate(ren, doctor, kidney, renKidney, null);
                CheckGone(ren, taken, "a synthetic kidney in its place takes the loss away, with its cause");
                Check(AddedAlone(ren, renKidney), "the synthetic kidney gets nothing from Old Wounds", Parts(ren, renKidney));
                int tick = Find.TickManager.TicksGame;
                Operate(ren, doctor, remove, renKidney, null);
                Hediff_MissingPart again = MissingPart(ren, renKidney);
                Check(again != null && again != taken && Cause(again) is WoundCause c && c.Context == WoundContext.Operation && !c.Failed && c.Doctor == by
                    && c.Tick == tick, "taking the synthetic kidney out again leaves a loss of its own, recording that operation", Parts(ren, renKidney));
            }
        }

        /// <summary>
        /// "Who shot my leg off?": it shows the game's cause line on a wound once the battle log has dropped the fight too,
        /// with how long ago. Old Wounds finds it loaded, and the log said so as the game started. On Rio's shot from Vex,
        /// logged, the tooltip gives the game's cause once, with that mod's how long ago, and Old Wounds' line under it has
        /// the date, age and place but no time since, while the log has the fight and after it drops it; with the time
        /// since alone set to show, the line has no time. A wound from before Old Wounds has no "On record for". Vex's shot
        /// with no log entry, which the game has no sentence for, gets Old Wounds' own cause and time since, as without it.
        /// The settings page's warning is checked with the page (PageChecks).
        /// </summary>
        private void WhoShotChecks(Map map, Pawn vex, ThingDef rifle)
        {
            string name = OldWounds.WhoShot.LoadedName;
            Check(name.StartsWith("Who shot my leg off?", StringComparison.Ordinal), "Old Wounds finds Who shot my leg off? loaded", name);
            string said = "[Old Wounds] " + name + " is loaded.";
            int logged = Log.Messages.Where(m => m.type == LogMessageType.Message && m.text.StartsWith(said, StringComparison.Ordinal)).Sum(m => m.repeats);
            Check(logged == 1, "as the game started, the log said once that it is loaded, and what Old Wounds leaves to it", logged + " message(s)");

            Pawn rio = MakeColonist("Rio", map);
            BodyPartRecord torso = rio.RaceProps.body.corePart;
            string place = map.Parent.LabelCap;
            string line = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile)) + " · age " + rio.ageTracker.AgeBiologicalYears
                + " · at " + place;
            Hediff Logged(BodyPartRecord part)
            {
                DamageWorker.DamageResult result = rio.TakeDamage(Plain(DamageDefOf.Bullet, 3f, vex, part, rifle));
                BattleLogEntry_RangedImpact entry = new BattleLogEntry_RangedImpact(vex, rio, rio, rifle, rifle.Verbs[0].defaultProjectile, null);
                Find.BattleLog.Add(entry);
                result.AssociateWithLog(entry);
                return rio.health.hediffSet.hediffs.LastOrDefault(h => h is Hediff_Injury && h.Part == part && !h.combatLogText.NullOrEmpty());
            }
            Hediff gunshot = Logged(torso);
            string sentence = gunshot != null ? Strip(gunshot.combatLogText) : null;
            if (!Check(gunshot != null && !sentence.NullOrEmpty() && Cause(gunshot)?.Attacker == "Vex", "a logged shot at Rio has the game's sentence and Vex as its cause"))
            {
                return;
            }
            bool Once(string tip) => CountOf(tip, "Cause:") == 1 && CountOf(tip, sentence) == 1 && CountOf(tip, "Occurred ") == 1
                && tip.Split('\n').Contains(line) && !tip.Contains("just now") && !tip.Contains(" ago)");
            string shown = Tip(gunshot, rio);
            Check(Once(shown), "while the log has the fight, the tooltip gives the game's cause once, with that mod's how long ago, and under it"
                + " the date, age and place, with no time since of Old Wounds'", shown);
            gunshot.combatLogEntry = null;
            shown = Tip(gunshot, rio);
            Check(Once(shown), "once the log has dropped the fight, the same: the game's cause once, through that mod, and no time since of Old"
                + " Wounds'", shown);
            OldWoundsSettings settings = OldWoundsMod.Settings;
            TimeStyle style = settings.timeStyle;
            try
            {
                settings.timeStyle = TimeStyle.SinceOnly;
                shown = Tip(gunshot, rio);
                Check(shown.Split('\n').Contains("Age " + rio.ageTracker.AgeBiologicalYears + " · at " + place) && CountOf(shown, "Occurred ") == 1,
                    "with the time since alone set to show, Old Wounds' line has no time: that mod's says how long ago", shown);
            }
            finally
            {
                settings.timeStyle = style;
            }

            Hediff old = Logged(PartNamed(rio, "Leg"));
            if (Check(old != null, "a second logged shot, at Rio's leg, has the game's sentence"))
            {
                WoundCauses.Remove(old);
                old.combatLogEntry = null;
                shown = Tip(old, rio);
                Check(CountOf(shown, "Cause:") == 1 && CountOf(shown, "Occurred ") == 1 && !shown.Contains("On record for"),
                    "as a wound from before Old Wounds, it has that mod's how long ago, and no \"On record for\"", shown);
            }

            BodyPartRecord arm = PartNamed(rio, "Shoulder");
            rio.TakeDamage(Plain(DamageDefOf.Cut, 2f, vex, arm, rifle));
            Hediff unlogged = rio.health.hediffSet.hediffs.LastOrDefault(h => h is Hediff_Injury && h.Part == arm);
            shown = unlogged != null ? Tip(unlogged, rio) : "";
            Check(unlogged != null && unlogged.combatLogText.NullOrEmpty() && CountOf(shown, "Cause:") == 1 && shown.Contains("Cause: Vex (")
                && !shown.Contains("Occurred ") && shown.Contains(" (just now) · age "),
                "a cut with no log entry, which the game has no sentence for, has Old Wounds' own cause and time since, as without that mod", shown);
        }

        // The tests' own race (Race/), a mod that builds on Humanoid Alien Races.
        private const string TestRaceId = "owtest.race";

        /// <summary>
        /// Humanoid Alien Races, which race mods build on, with a race the tests bring: the tarrik, who have four arms, a
        /// head of their own def and a tail they fight with, parts no human has. Xil, one of them, takes a cut and a shot on
        /// the tail, and loses two of the four arms, one to a shot and one to Mara's operation, each named and recorded as the
        /// arm it is. Orrik dies of losing the head. Skorr, an enemy, strikes a human, Bix, with the tail. The framework
        /// makes humans of its own class too, so the rest of main covers it as well. Load checks them again (CustomRaceReload).
        /// </summary>
        private void CustomRaceChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle, Pawn mara, Faction enemy)
        {
            Type raceClass = AccessTools.TypeByName("AlienRace.ThingDef_AlienRace");
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("OWTest_TarrikSettler");
            if (!Check(raceClass != null && raceClass.IsInstanceOfType(ThingDefOf.Human) && kind != null && raceClass.IsInstanceOfType(kind.race),
                "with Humanoid Alien Races, humans and the tests' tarrik are both races of its class",
                "class " + (raceClass != null ? "found" : "not found") + ", humans " + ThingDefOf.Human.GetType().FullName + ", tarrik " + (kind?.race?.GetType().FullName ?? "none")))
            {
                return;
            }
            Pawn Make(string name, Faction faction)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, faction, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, mustBeCapableOfViolence: true, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f, forceNoGear: true));
                pawn.Name = new NameTriple(name, name, LastName);
                pawn.health.Reset();
                GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
                return pawn;
            }
            BodyPartRecord Labelled(Pawn pawn, string label) => pawn.RaceProps.body.AllParts.Single(p => p.Label == label);
            // The parts lost with another, which the health tab doesn't list: each missing, with no cause.
            bool NothingUnder(Pawn pawn, BodyPartRecord lost)
            {
                List<Hediff> under = pawn.health.hediffSet.hediffs.Where(h => h is Hediff_MissingPart && h.Part != lost && IsUnder(h.Part, lost)).ToList();
                return under.Count > 0 && under.All(h => Cause(h) == null);
            }

            Pawn xil = Make("Xil", Faction.OfPlayer);
            BodyPartRecord tail = Labelled(xil, "tail");
            xil.TakeDamage(Plain(DamageDefOf.Cut, 4f, zed, tail));
            Hediff_Injury cut = xil.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == tail);
            string tip = cut != null ? Tip(cut, xil) : "";
            Check(cut != null && Cause(cut)?.Evidence == Evidence.Observed && Cause(cut).Attacker == "Zed" && CountOf(tip, "Cause:") == 1
                && tip.Contains("Cause: Zed (") && HasTimeSince(tip), "Zed's cut on Xil's tail, a part no human has, records Zed", Describe(cut) + "\n" + tip);
            Hediff_MissingPart lostTail = ShootOff(xil, tail, vex, rifle);
            tip = lostTail != null ? Tip(lostTail, xil) : "";
            Check(lostTail != null && Cause(lostTail)?.Attacker == "Vex" && Cause(lostTail).WeaponDef == rifle.defName && CountOf(tip, "Cause:") == 1
                && NothingUnder(xil, tail) && !xil.health.hediffSet.hediffs.Contains(cut),
                "Vex's shot takes the tail off: its loss records Vex and the rifle, the tail tip lost with it records nothing, and Zed's cut goes with it",
                Parts(xil, tail) + "\n" + tip);
            Sample("a tarrik's lost tail", tip);

            // The four arms share one def, so only the part itself says which was lost.
            BodyPartRecord lowerRight = Labelled(xil, "lower right arm"), lowerLeft = Labelled(xil, "lower left arm");
            Hediff_MissingPart lostArm = ShootOff(xil, lowerRight, vex, rifle);
            Check(lostArm != null && Cause(lostArm)?.Attacker == "Vex" && NothingUnder(xil, lowerRight)
                && xil.health.hediffSet.hediffs.OfType<Hediff_MissingPart>().Count(h => h.Part.def == lowerRight.def) == 1,
                "Vex's shot takes off Xil's lower right arm, and only that arm of the four, and records Vex", Parts(xil, lowerRight));
            // The game offers to amputate a part with a bad condition other than a fresh wound, so a scar.
            xil.TakeDamage(Plain(DamageDefOf.Cut, 4f, zed, lowerLeft));
            Hediff_Injury scar = xil.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == lowerLeft);
            if (Check(scar?.TryGetComp<HediffComp_GetsPermanent>() != null, "Zed's cut on Xil's lower left arm can scar", Parts(xil, lowerLeft)))
            {
                scar.TryGetComp<HediffComp_GetsPermanent>().IsPermanent = true;
                string label = null;
                Operate(xil, mara, RecipeDefOf.RemoveBodyPart, lowerLeft, null, bill => label = bill.Label);
                Hediff_MissingPart amputated = MissingPart(xil, lowerLeft);
                WoundCause cause = Cause(amputated);
                tip = amputated != null ? Tip(amputated, xil) : "";
                Check(cause != null && cause.Context == WoundContext.Operation && cause.Doctor == "Mara" && !cause.Failed && label != null && label.Contains("lower left arm")
                    && cause.Operation == label && cause.operation.Body == xil.RaceProps.body.defName && cause.operation.Index == lowerLeft.Index
                    && cause.operation.Now == label && tip.Contains("Cause: operation by Mara: " + Strip(label)) && NothingUnder(xil, lowerLeft),
                    "Mara's amputation of the lower left arm records the operation and which of the four arms", Describe(amputated) + " | " + cause?.operation + "\n" + tip);
                Sample("a tarrik's amputated lower left arm", tip);
            }

            Pawn orrik = Make("Orrik", Faction.OfPlayer);
            BodyPartRecord head = Labelled(orrik, "crested head");
            Hediff_MissingPart lostHead = ShootOff(orrik, head, vex, rifle);
            tip = lostHead != null ? Tip(lostHead, orrik) : "";
            Check(orrik.Dead && lostHead != null && Cause(lostHead)?.Attacker == "Vex" && CountOf(tip, "Cause:") == 1 && NothingUnder(orrik, head),
                "a shot that takes off Orrik's head, of the race's own def, kills, and the loss records Vex", (orrik.Dead ? "dead; " : "alive; ") + Parts(orrik, head) + "\n" + tip);

            Pawn skorr = Make("Skorr", enemy);
            try
            {
                bool Open(IntVec3 c) => c.InBounds(map) && c.Standable(map) && c.GetFirstPawn(map) == null;
                IEnumerable<IntVec3> cells = MiddleFirst(map, 25f);
                Verb strike = skorr.meleeVerbs.GetUpdatedAvailableVerbsList(terrainTools: false).Select(e => e.verb).FirstOrDefault(v => v.tool?.label == "tail");
                if (Check(strike != null, "Skorr can strike with the tail", string.Join(", ", skorr.meleeVerbs.GetUpdatedAvailableVerbsList(terrainTools: false).Select(e => e.verb.tool?.label)))
                    && Check(TryFindMeleeCells(cells, Open, out IntVec3 target, out IntVec3 beside), "the map has two open cells side by side for Bix and Skorr", "map " + map.Size))
                {
                    Pawn bix = MakeColonist("Bix", map, position: target);
                    List<Hediff> hits = AnimalAttack(skorr, bix, map, beside, strike);
                    Hediff hit = hits.FirstOrDefault();
                    tip = hit != null ? Tip(hit, bix) : "";
                    Check(hit != null && Cause(hit) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Skorr" && c.AttackerNamed
                        && c.attackerIs?.Now == skorr.KindLabel && c.attackerFaction == enemy.Name && c.bodyWeapon == "tail" && CountOf(tip, "Cause:") == 1,
                        "Skorr's tail strikes Bix, a human, and the wound records Skorr, what Skorr is and the tail", hit != null ? string.Join("; ", hits.Select(Describe))
                        + " with " + Cause(hit)?.bodyWeapon + "\n" + tip : "no wound");
                    Sample("a strike from a tarrik's tail", tip);
                }
            }
            finally
            {
                // Off the map, so that no one fights an enemy there, and kept, as the other attackers are.
                skorr.DeSpawn();
                Find.WorldPawns.PassToWorld(skorr, PawnDiscardDecideMode.KeepForever);
            }
        }

        /// <summary>
        /// After a load, with the tests' race: Xil's lost tail and lower right arm still show Vex, the amputated lower left arm
        /// still shows Mara's operation and names that arm, found again by its place in the race's own body, and Orrik's lost
        /// head, on the corpse, shows Vex.
        /// </summary>
        private void CustomRaceReload(Map map)
        {
            if (ModLister.GetActiveModWithIdentifier(TestRaceId, ignorePostfix: true) == null)
            {
                return;
            }
            string Lost(string name, string part)
            {
                Pawn pawn = AllTestPawns(map).SingleOrDefault(p => ((NameTriple)p.Name).Nick == name);
                Hediff_MissingPart lost = pawn?.health.hediffSet.hediffs.OfType<Hediff_MissingPart>().SingleOrDefault(h => h.Part.Label == part);
                return pawn == null ? "no " + name : lost == null ? name + " has not lost the " + part : Tip(lost, pawn);
            }
            string tail = Lost("Xil", "tail"), right = Lost("Xil", "lower right arm"), left = Lost("Xil", "lower left arm"), head = Lost("Orrik", "crested head");
            Check(new[] { tail, right, head }.All(t => CountOf(t, "Cause:") == 1 && t.Contains("Vex") && HasTimeSince(t)),
                "Xil's lost tail and lower right arm, and Orrik's head, still show Vex after the load", string.Join(" / ", tail, right, head));
            Check(CountOf(left, "Cause:") == 1 && left.Contains("Cause: operation by Mara: ") && left.Contains("(lower left arm)") && HasTimeSince(left),
                "Xil's amputated lower left arm still shows Mara's operation on that arm after the load", left);
        }

        private const string SameRoomLovinId = "githubcreaker.SameRoomLovin";

        /// <summary>
        /// Same Room Lovin', whose lovin' ends, with Biotech, in a pregnancy roll of its own: the pregnancy is a condition the
        /// health tab shows and no wound, so Old Wounds gives it nothing, while a cut Nora has keeps its cause. Load and
        /// reinstall check the pregnancy again (LovinReload). Without Biotech the lovin' adds no condition.
        /// </summary>
        private void SameRoomLovinChecks(Map map, Pawn zed)
        {
            System.Reflection.MethodInfo outcome = EditorMethod("SameRoomLovin.SRL_LovinUtility", "ApplyLovinOutcome", true, typeof(void), typeof(Pawn), typeof(Pawn));
            if (!Check(outcome != null, "Same Room Lovin' has ApplyLovinOutcome(Pawn, Pawn), which the tests use", "not found"))
            {
                return;
            }
            Pawn Make(string name, Gender gender)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, fixedBiologicalAge: 25f, fixedChronologicalAge: 25f, fixedGender: gender,
                    forcedXenotype: ModsConfig.BiotechActive ? XenotypeDefOf.Baseliner : null, forceNoGear: true));
                pawn.Name = new NameTriple(name, name, LastName);
                pawn.health.Reset();
                GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
                return pawn;
            }
            Pawn nora = Make("Nora", Gender.Female), hugo = Make("Hugo", Gender.Male);
            nora.relations.AddDirectRelation(PawnRelationDefOf.Lover, hugo);
            Hediff_Injury cut = Wound(nora, zed, "Leg");
            List<Hediff> before = nora.health.hediffSet.hediffs.Concat(hugo.health.hediffSet.hediffs).ToList();
            List<Hediff> Added() => nora.health.hediffSet.hediffs.Concat(hugo.health.hediffSet.hediffs).Where(h => !before.Contains(h)).ToList();
            // It rolls about one chance in twenty each time.
            int times = 0;
            while (times < (ModsConfig.BiotechActive ? 1000 : 1) && Added().Count == 0)
            {
                times++;
                outcome.Invoke(null, new object[] { nora, hugo });
            }
            List<Hediff> added = Added();
            if (!ModsConfig.BiotechActive)
            {
                Check(added.Count == 0, "without Biotech, Same Room Lovin's lovin' adds no condition", string.Join("; ", added.Select(Describe)));
                return;
            }
            Hediff pregnancy = added.FirstOrDefault(h => h.def == HediffDefOf.PregnantHuman && h.pawn == nora);
            Check(pregnancy != null && added.Count == 1, "Same Room Lovin's lovin' makes Nora pregnant (rolls: " + times + ")", string.Join("; ", added.Select(Describe)));
            LovinReload(map);
            Check(cut != null && Cause(cut)?.Attacker == "Zed", "Nora's cut from before still records Zed", Describe(cut));
        }

        /// <summary>Nora's pregnancy from Same Room Lovin', with that mod and Biotech, gets nothing from Old Wounds: no cause, no time.</summary>
        private void LovinReload(Map map)
        {
            if (ModLister.GetActiveModWithIdentifier(SameRoomLovinId, ignorePostfix: true) == null || !ModsConfig.BiotechActive)
            {
                return;
            }
            Pawn nora = TestPawn(map, "Nora");
            Hediff pregnancy = nora?.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PregnantHuman);
            string tip = pregnancy != null ? Tip(pregnancy, nora) : "";
            Check(pregnancy != null && Cause(pregnancy) == null && !OldWounds.Capture.Eligible(pregnancy) && !tip.Contains("Cause:") && !tip.Contains("On record for")
                && !HasTimeSince(tip), "Nora's pregnancy from Same Room Lovin' gets nothing from Old Wounds", pregnancy != null ? Describe(pregnancy) + "\n" + tip : "no pregnancy");
        }

        private const string AlphaAnimalsId = "sarg.alphaanimals";

        /// <summary>
        /// Alpha Animals: many animals, with bodies of their own, and attacks of their own. One of each body takes a cut from
        /// Zed and a shot from Vex: the wounds are theirs, and the parts lost with another record nothing. The weakest of its
        /// animals that fight in melee attacks Kip as a wild animal, one of the colony's own and a bonded pet, a Kip unhurt
        /// each time, each naming it as the game does. And
        /// each of its kinds of damage, dealt by one of its animals, names the animal on every wound it leaves on Kip; those
        /// that deal more to an insect or a mechanoid do so on one, and the log shows what that leaves.
        /// </summary>
        private void AlphaAnimalsChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle)
        {
            bool Ours(Def def) => string.Equals(def?.modContentPack?.PackageId, AlphaAnimalsId, StringComparison.OrdinalIgnoreCase);
            // Its animals of every class of pawn, its own classes too, as the mature fleshbeast that swallows whole.
            List<PawnKindDef> kinds = DefDatabase<PawnKindDef>.AllDefs.Where(k => Ours(k) && k.RaceProps != null && k.RaceProps.Animal)
                .OrderBy(k => k.defName, StringComparer.Ordinal).ToList();
            if (!Check(kinds.Count > 0, "Alpha Animals has animals", "none"))
            {
                return;
            }
            bool Vital(BodyPartRecord part) => part.def.tags.Any(t => t.vital) || part.parts.Any(Vital);
            List<Pawn> made = new List<Pawn>();
            Pawn Make(PawnKindDef kind, Faction faction, IntVec3 near)
            {
                Pawn beast = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, faction, forceGenerateNewPawn: true));
                beast.health.Reset();
                GenSpawn.Spawn(beast, CellFinder.RandomClosewalkCellNear(near, map, 4), map);
                made.Add(beast);
                return beast;
            }
            try
            {
                // One animal of each body.
                List<string> bodies = new List<string>(), wrong = new List<string>();
                foreach (PawnKindDef kind in kinds.GroupBy(k => k.RaceProps.body).Select(g => g.First()))
                {
                    Pawn beast = Make(kind, null, map.Center);
                    BodyPartRecord core = beast.RaceProps.body.corePart;
                    BodyPartRecord limb = beast.health.hediffSet.GetNotMissingParts(depth: BodyPartDepth.Outside)
                        .Where(p => p != core && !Vital(p)).OrderByDescending(p => p.parts.Count).ThenBy(p => p.Index).FirstOrDefault();
                    List<Hediff> before = beast.health.hediffSet.hediffs.ToList();
                    beast.TakeDamage(Plain(DamageDefOf.Cut, 4f, zed, core));
                    List<Hediff> cuts = beast.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                    // The smallest die of the cut, and take no shot.
                    bool died = beast.Dead;
                    limb = died ? null : limb;
                    before = beast.health.hediffSet.hediffs.ToList();
                    Hediff_MissingPart lost = limb != null ? ShootOff(beast, limb, vex, rifle) : null;
                    List<Hediff> shot = beast.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                    List<Hediff> under = shot.Where(h => h is Hediff_MissingPart && h.Part.parent != null && beast.health.hediffSet.PartIsMissing(h.Part.parent)).ToList();
                    bool right = cuts.Count > 0 && cuts.All(h => Cause(h)?.Attacker == "Zed")
                        && (limb == null || (shot.Count > 0 && shot.Except(under).All(h => Cause(h)?.Attacker == "Vex") && under.All(h => Cause(h) == null)));
                    string line = kind.defName + " (" + beast.RaceProps.body.defName + "): cut " + cuts.Count + ", "
                        + (died ? "died of it" : limb == null ? "no limb to shoot" : limb.def.defName + (lost != null ? " shot off, " + under.Count + " under it" : " shot, not lost"));
                    bodies.Add(line);
                    if (!right)
                    {
                        wrong.Add(line + ": " + string.Join("; ", cuts.Concat(shot).Select(Describe)));
                    }
                }
                Check(wrong.Count == 0, "each of the " + bodies.Count + " bodies of Alpha Animals' animals takes Zed's cut and Vex's shot as theirs,"
                    + " and the parts lost with one shot off record nothing", string.Join(" / ", wrong));
                Log.Message(P + "NOTE Alpha Animals' bodies: " + string.Join(" / ", bodies));

                // Attacks, as a wild animal, one of the colony's and a bonded pet, each on a Kip of its own, unhurt. The attacker
                // is the weakest of the animals that fight in melee whose pawns are the game's own class, then the first by name,
                // as one of the strongest can kill Kip.
                PawnKindDef biter = kinds.Where(k => k.race.thingClass == typeof(Pawn) && k.canMeleeAttack && !k.race.tools.NullOrEmpty()
                        && k.RaceProps.baseBodySize >= 0.5f)
                    .OrderBy(k => k.combatPower).ThenBy(k => k.defName, StringComparer.Ordinal).FirstOrDefault() ?? kinds[0];
                // A quick-test map can have solid rock at its center and in all eight neighboring cells.
                // Exercise that case even when the game gave us open ground.
                IntVec3 center = map.Center, lone = center + IntVec3.East * 2, clear = center + IntVec3.East * 4;
                IntVec3[] sample = { center, lone, clear, clear + IntVec3.North };
                Check(TryFindMeleeCells(sample, c => c == lone || c == clear || c == clear + IntVec3.North, out IntVec3 first, out IntVec3 second)
                    && first == clear && second == clear + IntVec3.North, "animal attacks bypass a blocked center and an isolated cell");
                Check(!TryFindMeleeCells(sample, c => c == lone, out _, out _), "animal attacks require two open cells side by side");

                bool Open(IntVec3 c) => c.InBounds(map) && c.Standable(map) && c.GetFirstPawn(map) == null;
                IEnumerable<IntVec3> cells = MiddleFirst(map, 25f);
                Pawn wild = Make(biter, null, map.Center);
                Pawn tame = Make(biter, Faction.OfPlayer, map.Center);
                if (tame.Name == null)
                {
                    tame.GenerateNecessaryName();
                }
                Pawn pet = Make(biter, Faction.OfPlayer, map.Center);
                pet.Name = new NameSingle("Grit");
                foreach ((Pawn beast, string what, bool named, string attacker) in new[]
                {
                    (wild, "a wild " + wild.KindLabel, false, (string)null),
                    (tame, "the colony's " + tame.KindLabel + ", " + tame.Name?.ToStringShort, tame.Name != null && !tame.Name.Numerical, tame.LabelShortCap),
                    (pet, "Kip's bonded " + pet.KindLabel + ", Grit", true, "Grit"),
                })
                {
                    if (!Check(TryFindMeleeCells(cells, Open, out IntVec3 target, out IntVec3 beside),
                            "the map has two open cells side by side for Kip and " + what, "map " + map.Size))
                    {
                        continue;
                    }
                    Pawn bitten = MakeColonist("Kip", map, position: target);
                    if (beast == pet)
                    {
                        bitten.relations.AddDirectRelation(PawnRelationDefOf.Bond, pet);
                    }
                    List<Hediff> hits = AnimalAttack(beast, bitten, map, beside);
                    Hediff hit = hits.FirstOrDefault();
                    string tip = hit != null ? Tip(hit, bitten) : "";
                    Check(hit != null && Cause(hit) is WoundCause c && c.Evidence == Evidence.Observed && c.AttackerNamed == named
                        && (attacker != null ? c.Attacker == attacker : c.Attacker.Contains(wild.KindLabel)) && CountOf(tip, "Cause:") == 1,
                        what + " attacks Kip, and the wound records it as the game names it", hit != null ? string.Join("; ", hits.Select(Describe)) + "\n" + tip : "no wound");
                }

                // Each of its kinds of damage, dealt on Kip's torso and carried on as a hit's, by an animal of the mod that attacks
                // with it, as some need theirs, and otherwise by the wild one; and its extra damage against insects and mechanoids.
                Pawn kip = MakeColonist("Kip", map);
                Dictionary<DamageDef, PawnKindDef> dealers = new Dictionary<DamageDef, PawnKindDef>();
                foreach (PawnKindDef kind in kinds)
                {
                    IEnumerable<DamageDef> melee = (kind.race.tools ?? new List<Tool>()).SelectMany(t => t.capacities ?? new List<ToolCapacityDef>())
                        .SelectMany(c => DefDatabase<ManeuverDef>.AllDefs.Where(m => m.requiredCapacity == c)).Select(m => m.verb?.meleeDamageDef);
                    IEnumerable<DamageDef> ranged = (kind.race.Verbs ?? new List<VerbProperties>()).Select(v => v.defaultProjectile?.projectile?.damageDef);
                    foreach (DamageDef d in melee.Concat(ranged).Where(d => d != null && !dealers.ContainsKey(d)))
                    {
                        dealers[d] = kind;
                    }
                }
                List<string> unnamed = new List<string>(), threw = new List<string>(), ours = new List<string>();
                int dealt = 0;
                foreach (DamageDef damage in DefDatabase<DamageDef>.AllDefs.Where(d => Ours(d) && d.harmsHealth && d.workerClass != null
                    && !d.workerClass.Name.Contains("SwallowWhole")).OrderBy(d => d.defName, StringComparer.Ordinal))
                {
                    Pawn dealer = dealers.TryGetValue(damage, out PawnKindDef kind) ? Make(kind, null, map.Center) : wild;
                    List<Hediff> before = kip.health.hediffSet.hediffs.ToList();
                    try
                    {
                        kip.TakeDamage(Propagating(damage, 3f, dealer, kip.RaceProps.body.corePart));
                    }
                    catch (Exception e)
                    {
                        string failed = damage.defName + " from a " + dealer.KindLabel + ": " + e.GetType().Name + " in " + e.TargetSite?.DeclaringType?.FullName;
                        // Thrown in Old Wounds' code, or in what it called.
                        (e.ToString().Contains(" OldWounds.") ? ours : threw).Add(failed);
                    }
                    PutOutFires(map);
                    List<Hediff> left = kip.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                    dealt += left.Count > 0 ? 1 : 0;
                    unnamed.AddRange(left.Where(h => !(Cause(h) is WoundCause c && c.Attacker != null && c.Attacker.Contains(dealer.KindLabel)))
                        .Select(h => damage.defName + " from a " + dealer.KindLabel + ": " + Describe(h)));
                    // Healed at once, as some damage downs Kip: removing wounds one by one stands Kip up again, a new job each time,
                    // which the game, in one tick, takes for a loop.
                    kip.health.Reset();
                }
                Check(dealt > 0 && unnamed.Count == 0, "each of Alpha Animals' kinds of damage that wounds Kip names the animal that dealt it, on each wound ("
                    + dealt + " kinds, " + dealers.Count(d => Ours(d.Key)) + " from an animal that attacks with it)", string.Join(" / ", unnamed));
                Check(ours.Count == 0, "none of Alpha Animals' kinds of damage fails in Old Wounds' code", string.Join(" / ", ours));
                if (threw.Count > 0)
                {
                    Log.Message(P + "NOTE Alpha Animals' kinds of damage that fail in its own code or its framework's, dealt this way: " + string.Join(" / ", threw));
                }
                ExtraDamageChecks(map, wild, "AA_ExtraDamageInsectoidsClaws", null, "Megaspider", "Megascarab");
                ExtraDamageChecks(map, wild, "AA_ExtraDamageMechanoidsClaws", Faction.OfMechanoids, "Mech_Lancer", "Mech_Scyther");
            }
            finally
            {
                foreach (Pawn beast in made)
                {
                    if (beast.Spawned)
                    {
                        beast.DeSpawn();
                    }
                    beast.Corpse?.Destroy();
                    if (!beast.Destroyed && !Find.WorldPawns.Contains(beast))
                    {
                        Find.WorldPawns.PassToWorld(beast, PawnDiscardDecideMode.Discard);
                    }
                }
            }
        }

        // RandomClosewalkCellNear can return its blocked starting cell. Choose both positions together,
        // sharing an edge so that even a corner between two rocks cannot prevent the attack.
        private static bool TryFindMeleeCells(IEnumerable<IntVec3> cells, Func<IntVec3, bool> open, out IntVec3 target, out IntVec3 beside)
        {
            foreach (IntVec3 cell in cells)
            {
                if (!open(cell))
                {
                    continue;
                }
                foreach (IntVec3 offset in GenAdj.CardinalDirections)
                {
                    if (open(cell + offset))
                    {
                        target = cell;
                        beside = cell + offset;
                        return true;
                    }
                }
            }
            target = beside = IntVec3.Invalid;
            return false;
        }

        /// <summary>
        /// The animal's melee attack on the target, on map, from beside it, as a surprise, which always lands; the new
        /// wounds. With the attack given, or the game's choice. The map is given, as a target the attack kills is on none.
        /// </summary>
        private static List<Hediff> AnimalAttack(Pawn beast, Pawn target, Map map, IntVec3 beside, Verb with = null)
        {
            beast.Position = beside;
            beast.Notify_Teleported();
            List<Hediff> before = target.health.hediffSet.hediffs.ToList();
            for (int i = 0; i < 10 && !target.Dead && target.health.hediffSet.hediffs.All(h => before.Contains(h) || !OldWounds.Capture.Eligible(h)); i++)
            {
                beast.stances.SetStance(new Stance_Mobile());
                beast.meleeVerbs.TryMeleeAttack(target, with, surpriseAttack: true);
            }
            PutOutFires(map);
            return target.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
        }

        /// <summary>
        /// Alpha Animals' extra damage against insects or mechanoids: a hit that, on one, deals a second hit of its own,
        /// which names no one, inside the first. Each names the animal, the second as the first's.
        /// </summary>
        private void ExtraDamageChecks(Map map, Pawn beast, string damageName, Faction faction, params string[] kindNames)
        {
            DamageDef damage = DefDatabase<DamageDef>.GetNamedSilentFail(damageName);
            PawnKindDef kind = kindNames.Select(k => DefDatabase<PawnKindDef>.GetNamedSilentFail(k)).FirstOrDefault(k => k != null);
            // An update of the mod that renames its damage fails here, rather than leaving the check out.
            if (!Check(damage != null && kind != null, "Alpha Animals' " + damageName + " is loaded, and a " + string.Join(" or a ", kindNames)
                + " to deal it on", (damage == null ? "no " + damageName : "") + (damage == null && kind == null ? ", " : "")
                + (kind == null ? "none of " + string.Join(", ", kindNames) : "")))
            {
                return;
            }
            Pawn target = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, faction, forceGenerateNewPawn: true));
            target.health.Reset();
            GenSpawn.Spawn(target, CellFinder.RandomClosewalkCellNear(map.Center, map, 6), map);
            try
            {
                // Five hits, as armor can stop the second. The claws deal 2 here, and armor only less; the second hit deals
                // 20 or 30, so what it leaves is a part lost, or more than 2.
                bool Named(Hediff h) => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker?.Contains(beast.KindLabel) == true;
                bool FromSecond(Hediff h) => h is Hediff_MissingPart || h.Severity > 2f;
                List<Hediff> before = target.health.hediffSet.hediffs.ToList();
                for (int i = 0; i < 5 && !target.Dead; i++)
                {
                    target.TakeDamage(Propagating(damage, 2f, beast, target.RaceProps.body.corePart));
                }
                List<Hediff> left = target.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                // The parts lost with one the second hit takes off, which the health tab doesn't list, record nothing. One that
                // an earlier hit of these took off first keeps that hit.
                List<Hediff> under = UnderLostParts(target, left);
                left = left.Except(under).ToList();
                if (left.FirstOrDefault(FromSecond) is Hediff second)
                {
                    Sample("the second hit of Alpha Animals' " + damage.label + " on a " + target.KindLabel, Tip(second, target));
                }
                Check(left.Any(FromSecond) && left.All(Named) && under.All(h => Cause(h) == null || Named(h)), "Alpha Animals' " + damage.label + " on a "
                    + target.KindLabel + ", and the second hit it deals inside the first, which names no one, each name the animal; the parts lost with one it takes off record nothing",
                    string.Join("; ", left.Concat(under).Select(Describe)));
            }
            finally
            {
                if (target.Spawned)
                {
                    target.DeSpawn();
                }
                target.Corpse?.Destroy();
                if (!target.Destroyed && !Find.WorldPawns.Contains(target))
                {
                    Find.WorldPawns.PassToWorld(target, PawnDiscardDecideMode.Discard);
                }
            }
        }

        // Damage at a part, past armor, that the damage worker carries on as it would a hit: to other parts, and to what
        // the worker adds, as a mod's does.
        private static DamageInfo Propagating(DamageDef def, float amount, Thing instigator, BodyPartRecord part)
        {
            DamageInfo dinfo = new DamageInfo(def, amount, 0f, -1f, instigator, part);
            dinfo.SetIgnoreArmor(ignoreArmor: true);
            return dinfo;
        }

        // Vanilla Expanded Framework's outposts, on which Vanilla Outposts Expanded and other mods build theirs. An outpost
        // keeps its pawns itself: on no map, in no caravan and off the world's pawns, where the game places them nowhere.
        private const string FrameworkId = "OskarPotocki.VanillaFactionsExpanded.Core";
        private const string OutpostsId = "vanillaexpanded.outposts";
        private const string OutpostClass = "Outposts.Outpost";
        private const string CampName = "Cedar Ford";

        /// <summary>
        /// An outpost's def, with Vanilla Expanded Framework and a mod with outposts loaded: the encampment's if there is
        /// one, as it needs no skill and makes nothing. Null without them.
        /// </summary>
        private static WorldObjectDef OutpostDef()
        {
            Type outpost = ModLister.GetActiveModWithIdentifier(FrameworkId, ignorePostfix: true) != null ? AccessTools.TypeByName(OutpostClass) : null;
            return outpost == null ? null : DefDatabase<WorldObjectDef>.AllDefs
                .Where(d => d.worldObjectClass != null && outpost.IsAssignableFrom(d.worldObjectClass))
                .OrderBy(d => d.defName != "Outpost_Encampment").ThenBy(d => d.defName, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>The pawns every outpost holds, none without Vanilla Expanded Framework.</summary>
        private static List<Pawn> OutpostPawns()
        {
            Type outpost = ModLister.GetActiveModWithIdentifier(FrameworkId, ignorePostfix: true) != null ? AccessTools.TypeByName(OutpostClass) : null;
            System.Reflection.PropertyInfo all = outpost != null ? AccessTools.Property(outpost, "AllPawns") : null;
            return all == null ? new List<Pawn>() : Find.WorldObjects.AllWorldObjects.Where(outpost.IsInstanceOfType)
                .SelectMany(o => (IEnumerable<Pawn>)all.GetValue(o)).ToList();
        }

        /// <summary>
        /// With an outpost mod loaded: Zed cuts Sol's arm at the colony, then she goes by caravan to a camp, Cedar Ford, on
        /// a free tile a few tiles off, or the first in the world with none near, where the game places her nowhere. A cut Zed deals her leg there records the camp's name, its
        /// tile and the date there, and the cut from the colony keeps the colony. She stays at the camp, and load compares
        /// her wounds too.
        /// </summary>
        private void OutpostChecks(Map map, Pawn zed)
        {
            Type outpostClass = AccessTools.TypeByName(OutpostClass);
            Pawn sol = MakeColonist("Sol", map);
            BodyPartRecord arm = PartNamed(sol, "Arm");
            BodyPartRecord leg = PartNamed(sol, "Leg");
            string home = map.Parent.LabelCap;
            sol.TakeDamage(Plain(DamageDefOf.Cut, 6f, zed, arm));
            Hediff_Injury armCut = sol.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == arm);
            Check(armCut != null && Cause(armCut)?.Attacker == "Zed" && Cause(armCut).Place == home,
                "Zed's cut on Sol's arm at the colony records the colony", Describe(armCut));

            PlanetTile tile = FreeTile(map);
            if (!Check(tile.Valid, "a free tile for the camp")) return;
            sol.DeSpawn();
            Caravan caravan = CaravanMaker.MakeCaravan(new[] { sol }, Faction.OfPlayer, tile, addToWorldPawnsIfNotAlready: true);
            WorldObject camp = WorldObjectMaker.MakeWorldObject(OutpostDef());
            AccessTools.Field(outpostClass, "Name").SetValue(camp, CampName);
            camp.Tile = tile;
            camp.SetFaction(Faction.OfPlayer);
            Find.WorldObjects.Add(camp);
            bool joined = (bool)AccessTools.Method(outpostClass, "AddPawn", new[] { typeof(Pawn) }).Invoke(camp, new object[] { sol });
            if (!Check(joined && caravan.Destroyed && OutpostPawns().Contains(sol) && !sol.Spawned && sol.GetCaravan() == null
                && !Find.WorldPawns.Contains(sol) && !sol.Tile.Valid,
                "Sol's caravan joins " + CampName + ", where the game places her on no map, in no caravan and on no tile",
                "joined " + joined + ", caravan gone " + caravan.Destroyed + ", tile " + sol.Tile)) return;

            sol.TakeDamage(Plain(DamageDefOf.Cut, 6f, zed, leg));
            Hediff_Injury legCut = sol.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == leg);
            WoundCause cause = Cause(legCut);
            Check(cause != null && cause.Evidence == Evidence.Observed && cause.Attacker == "Zed" && cause.Tick == Find.TickManager.TicksGame
                && cause.Place == camp.LabelCap && cause.tile == tile.ToString() && cause.hasLongitude && cause.longitude == Find.WorldGrid.LongLatOf(tile).x,
                "Zed's cut on Sol's leg at the camp records the camp's name and tile", Describe(legCut));
            string tip = Tip(legCut, sol);
            string date = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(tile));
            Check(tip != null && tip.Contains(date) && HasTimeSince(tip) && tip.Contains(CampName),
                "its tooltip gives the date at the camp, with how long ago, and the camp's name", tip);
            Check(Cause(armCut)?.Place == home, "the cut from the colony still records the colony", Describe(armCut));
        }

        /// <summary>
        /// Whether a tooltip says when: the date with how long ago in brackets after it, or how long ago alone, as "Just
        /// now", for a pawn on no tile, as a clone is before the editor places it.
        /// </summary>
        private static bool Dated(string tip) => HasTimeSince(tip) || Regex.IsMatch(tip ?? "", @"(?i)\bjust now\b|\bago\b");

        /// <summary>
        /// The part's health left plus twice an estimate of its full health, damage the game doesn't reduce to spare it. The
        /// estimate is the health left plus the injuries on it, from the game's own reading of a part's health, which has a
        /// mod's change to the maximum, as Elite Bionics Framework's; that mod reports any mod asking the part's def for its
        /// maximum, the same for every part of a kind. The game rounds the health left, so the estimate can be up to half a
        /// point under the maximum, and is over it where an injury that destroys no part leaves the part at 1. Either way,
        /// twice it past the health left is well past the game's bar to destroy the part, at most 0.7 of the maximum.
        /// </summary>
        private static float PastHealth(Pawn pawn, BodyPartRecord part)
        {
            HediffSet set = pawn.health.hediffSet;
            float left = set.GetPartHealth(part);
            float full = left + set.hediffs.OfType<Hediff_Injury>().Where(i => i.Part == part).Sum(i => i.Severity);
            return left + 2f * full;
        }

        /// <summary>A shot of more than twice the part's health, which the game doesn't reduce to spare it.</summary>
        private static Hediff_MissingPart ShootOff(Pawn pawn, BodyPartRecord part, Pawn by, ThingDef weapon)
        {
            float damage = PastHealth(pawn, part);
            DamageInfo shot = new DamageInfo(DamageDefOf.Bullet, damage, 2f, -1f, by, part, weapon, weaponQuality: QualityCategory.Good);
            shot.SetAllowDamagePropagation(false);
            pawn.TakeDamage(shot);
            return MissingPart(pawn, part);
        }

        /// <summary>What is on the part and the parts under it, with any cause.</summary>
        private static string Parts(Pawn pawn, BodyPartRecord part) => string.Join("; ", pawn.health.hediffSet.hediffs
            .Where(h => h.Part != null && (h.Part == part || IsUnder(h.Part, part))).Select(h => h.LabelCap + " on " + h.Part.Label + ": " + Describe(h)));

        // Vanilla Weapons Expanded and its Heavy Weapons, which need Vanilla Expanded Framework: guns, flamethrowers,
        // missiles and a mortar, some of them with the framework's own projectiles.
        private const string VanillaWeaponsId = "VanillaExpanded.VWE";
        private const string HeavyWeaponsId = "VanillaExpanded.VWEHW";

        // Not the swarm missile launcher, whose missiles' wounds record the shot too: a colony saved after its missiles
        // have hit logs an error from Vanilla Expanded Framework as it loads ("Null key while loading dictionary of
        // Verse.Projectile"), whether Old Wounds is loaded then or not, which load and remove would count. `fire`: a
        // flamethrower, whose flames start fires that burn on after the shot.
        private static readonly (string mod, string weapon, string target, bool fire)[] ModWeapons =
        {
            (VanillaWeaponsId, "VWE_Gun_BattleRifle", "Abe", false),
            (VanillaWeaponsId, "VWE_Gun_Flamethrower", "Dot", true),
            (VanillaWeaponsId, "VWE_Gun_ChargeRocketLauncher", "Fox", false),
            (HeavyWeaponsId, "VWE_Gun_HeavyFlamer", "Jet", true),
            (HeavyWeaponsId, "VWE_Gun_HandheldMortar", "Lin", false),
        };

        // Follow each wound through one burst. A CE rocket can send several fragments into the same
        // wound on different ticks. Count those hits only when the game also made the wound worse.
        private sealed class BurstMerges
        {
            private readonly Pawn target;
            private readonly Dictionary<Hediff, int> atStart;
            private readonly Dictionary<Hediff, (int count, float severity, int laterFragments)> seen = new();
            private readonly List<string> problems = new();

            private IEnumerable<Hediff> Eligible => target.health.hediffSet.hediffs.Where(OldWounds.Capture.Eligible);

            internal BurstMerges(Pawn target)
            {
                this.target = target;
                atStart = Eligible.ToDictionary(h => h, h => Cause(h)?.Merges ?? 0);
                foreach (var (h, count) in atStart) seen[h] = (count, h.Severity, 0);
            }

            internal void Watch(int tick)
            {
                foreach (Hediff h in Eligible)
                {
                    WoundCause first = Cause(h);
                    int now = first?.Merges ?? 0;
                    bool known = seen.TryGetValue(h, out var before);
                    if (now > before.count + (known ? 1 : 0))
                    {
                        problems.Add("tick " + tick + ": " + Describe(h) + " made worse " + (now - before.count)
                            + " times in one tick" + (known ? "" : ", the one it was made in"));
                    }
                    int later = before.laterFragments;
                    if (known && now == before.count + 1 && h.Severity > before.severity
                        && h.sourceDef?.projectile?.damageDef?.defName == "Fragment" && WithCombatExtended
                        && first?.damageDef == "Fragment" && first.Tick < tick && first.Last is WoundCause last
                        && last.damageDef == "Fragment" && last.Tick == tick
                        && last.Attacker == first.Attacker && last.WeaponDef == first.WeaponDef)
                    {
                        later++;
                    }
                    seen[h] = (now, h.Severity, later);
                }
            }

            internal IEnumerable<string> Problems(int burst, int shots)
            {
                foreach (string problem in problems) yield return problem;
                foreach (Hediff h in Eligible)
                {
                    bool old = atStart.TryGetValue(h, out int was);
                    int increase = (Cause(h)?.Merges ?? 0) - was;
                    int limit = Math.Max(0, old ? shots : shots - 1);
                    if (shots > 0 && seen.TryGetValue(h, out var hits)) limit = Math.Max(limit, hits.laterFragments);
                    if (increase > limit)
                    {
                        yield return "burst " + burst + " of " + shots + " shots: " + Describe(h) + " made worse " + increase + " times";
                    }
                }
            }
        }

        /// <summary>
        /// With Vanilla Weapons Expanded or its Heavy Weapons loaded: Wes, a crack shot, fires each of their weapons here,
        /// of good quality, at a colonist of his own, through the weapon's own verb, as a colonist ordered to attack does:
        /// warm-up, burst, the projectiles flying and any blast spreading while the game runs; from far enough for the
        /// weapon's minimum range. Until one of the weapon's shots wounds the colonist, twelve bursts at most, each from the
        /// same distance. Each wound of every burst, and the latest injury merged into it, records Wes and the weapon.
        /// Only a flamethrower's wounds can lack the weapon: burns from a fire it started, which record that fire, or Wes
        /// where the fire knows who lit it. With no flame, only a later shot or a fragment arriving on a later tick can
        /// make a wound worse, at most once per tick.
        /// </summary>
        private void ModWeaponChecks(Map map)
        {
            List<(ModMetaData mod, ThingDef weapon, string target, bool fire)> shots = ModWeapons
                .Select(w => (mod: ModLister.GetActiveModWithIdentifier(w.mod, ignorePostfix: true),
                    weapon: DefDatabase<ThingDef>.GetNamedSilentFail(w.weapon), w.target, w.fire))
                .Where(w => w.mod != null)
                .ToList();
            if (shots.Count == 0)
            {
                testChecks.Skip("the checks of another mod's weapons", "python3 -I Tests/run.py game --with-mod <Vanilla Expanded Framework's folder>"
                    + " --with-mod <Vanilla Weapons Expanded's> loads them");
                return;
            }
            string aFire = ThingDefOf.Fire.label;
            // The Pyromaniac thought scans the weapon's full range, which can exceed the radial search limit in Combat Extended.
            Pawn wes = MakeColonist("Wes", map, violent: true, prohibitedTraits: new[] { TraitDefOf.Pyromaniac });
            Check(!wes.story.traits.HasTrait(TraitDefOf.Pyromaniac), "Wes can fire the long-range weapons without a Pyromaniac thought");
            wes.skills.GetSkill(SkillDefOf.Shooting).Level = SkillRecord.MaxLevel;
            List<IntVec3> lanes = new List<IntVec3>();
            foreach ((ModMetaData mod, ThingDef weapon, string name, bool fire) in shots)
            {
                if (!Check(weapon != null, mod.Name + " has its weapon " + ModWeapons.First(w => w.target == name).weapon))
                {
                    continue;
                }
                // A puddle or soaked pawn left by a previous test can start a new fire during the
                // next weapon's warm-up. Clear the fuel before taking the bystanders' baseline.
                if (WithCombatExtended)
                {
                    ClearIncendiaries(map, "before firing the " + weapon.label);
                    PutOutFires(map);
                }
                VerbProperties verb = weapon.Verbs[0];
                // The CE charged rocket's blast reaches eight cells and its fragments travel much farther.
                // Keep Wes outside their reach and allow for the other pawns walking during the warm-up.
                bool rocket = WithCombatExtended && weapon.defName == "VWE_Gun_ChargeRocketLauncher";
                List<Pawn> bystanders = rocket ? TestPawns(map).Where(p => p != wes).ToList() : null;
                // The two Combat Extended flamers can miss with an entire burst at eight cells.
                int length = Math.Max(rocket ? 40 : WithCombatExtended && fire ? 5 : 8, Mathf.CeilToInt(verb.minRange) + 2);
                IntVec3 from = IntVec3.Invalid, to = IntVec3.Invalid;
                if (!Check(length < verb.range && TryFindLane(map, lanes, length, bystanders, out from, out to),
                        "the map has room to fire the " + weapon.label + " from " + length + " cells", "map " + map.Size))
                {
                    continue;
                }
                lanes.Add(from);
                Pawn target = MakeColonist(name, map);
                List<string> problems = new List<string>();
                // The shot's record in a wound: its cause, or the latest injury merged into it, as where a flame lands on
                // a burn the fire it started gave.
                WoundCause ByWeapon(Hediff h) => Cause(h) is WoundCause c
                    ? c.WeaponDef == weapon.defName ? c : c.Merges > 0 && c.Last?.WeaponDef == weapon.defName ? c.Last : null
                    : null;
                // A shot can miss, a flame stop short, and a mortar's shell land up to four cells from where it was
                // aimed, its blast reaching the target only a little over half the time: up to twelve bursts, each logged,
                // until one of the weapon's shots wounds. A flame can miss and the fire it started burn the target all
                // the same: the wounds of every burst are checked. Someone on fire runs off, and only the lane is sure to be
                // clear, so both are put back in their cells before each burst.
                List<Hediff> wounds = new List<Hediff>();
                List<int> bursts = new List<int>();
                // Compare the game's own health data even if the mod misses the attacker, the weapon or the whole wound.
                IEnumerable<Hediff> Injuries(Pawn p) => p.health.hediffSet.hediffs.Where(h => h is Hediff_Injury or Hediff_MissingPart);
                var beforeRocket = bystanders?.Append(wes).ToDictionary(p => p, p => Injuries(p).ToDictionary(h => h, h => h.Severity));
                for (int burst = 0; burst < 12 && !wounds.Any(h => ByWeapon(h) != null); burst++)
                {
                    // Other pawns can walk into the lane. A refused cast advances no time, so
                    // repeating it in those cells can use up every retry without firing a shot.
                    if (WithCombatExtended && burst > 0 && bursts[burst - 1] == 0)
                    {
                        if (!Check(TryFindLane(map, lanes, length, bystanders, out from, out to),
                            "a fresh lane is clear for the " + weapon.label + " after no shots fired"))
                        {
                            break;
                        }
                        lanes.Add(from);
                    }
                    Stand(wes, from);
                    Stand(target, to);
                    var merges = fire ? null : new BurstMerges(target);
                    wounds.AddRange(Shoot(wes, weapon, target, tick => merges?.Watch(tick), out int burstShots).Except(wounds));
                    bursts.Add(burstShots);
                    if (merges != null) problems.AddRange(merges.Problems(burst + 1, burstShots));
                }
                Log.Message(P + "the " + weapon.label + " (" + verb.verbClass?.FullName + ") gave " + name + ", in bursts of "
                    + string.Join(", ", bursts) + " shots: " + (wounds.Count == 0 ? "nothing" : string.Join("; ", wounds.Select(Describe))));
                if (beforeRocket != null)
                {
                    var struck = beforeRocket.Keys.Where(p => p.Dead || Injuries(p).Any(h =>
                        !beforeRocket[p].TryGetValue(h, out float severity) || h.Severity > severity)).ToList();
                    Check(struck.Count == 0, "the charged rocket misses Wes and the other checks' pawns",
                        string.Join("; ", struck.Select(p => p.LabelShort + " " + Details(p))));
                }
                if (!Check(wounds.Count > 0, "Wes's shots with the " + weapon.label + " (" + mod.Name + ") wound " + name, Whereabouts(name)))
                {
                    continue;
                }
                string all = string.Join("; ", wounds.Select(Describe));
                List<Hediff> its = wounds.Where(h => ByWeapon(h) != null).ToList();
                Check(its.Count > 0 && its.All(h => ByWeapon(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Wes"
                    && c.quality == (int)QualityCategory.Good),
                    "its wounds on " + name + " record Wes and the good " + weapon.label, all);
                // Each wound, and the latest injury merged into it, is the shot's, or a flamethrower's fire's burn. The
                // parts lost with another, which the health tab doesn't show, record nothing. One that an earlier hit took off
                // first keeps that hit.
                bool Shots(Hediff h, WoundCause c) => c != null && c.Evidence == Evidence.Observed
                    && (c.WeaponDef == weapon.defName ? c.Attacker == "Wes"
                        : fire && c.WeaponDef == null && h.def == DamageDefOf.Burn.hediff && (c.Attacker == "Wes" || c.Attacker == aFire));
                List<Hediff> under = wounds.Where(h => h is Hediff_MissingPart && h.Part.parent != null
                    && target.health.hediffSet.PartIsMissing(h.Part.parent)).ToList();
                Check(wounds.Except(under).All(h => Shots(h, Cause(h)) && (Cause(h).Merges == 0 || Shots(h, Cause(h).Last)))
                    && under.All(h => Cause(h) == null || Shots(h, Cause(h))),
                    "every wound it gave " + name + ", and the latest merged into it, records the shot"
                    + (fire ? ", or is a burn from a fire it started" : ""), all);
                // Pieces of a blast hitting the same wound at once are one event.
                Check(problems.Count == 0 && wounds.All(h => !(Cause(h) is WoundCause m) || m.Merges == 0
                    || m.Last != null && (m.Last.Tick != m.Tick || m.Last.Attacker != m.Attacker || m.Last.WeaponDef != m.WeaponDef)),
                    "no wound it gave " + name + " counts the same hit twice" + (fire ? "" : " or more than one later hit per tick"),
                    all + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : ""));
                string tip = its.Count > 0 ? Tip(its[0], target) : "";
                Check(CountOf(tip, "Cause:") == 1 && HasTimeSince(tip), "the tooltip of " + name + "'s wound from it has one cause line and the time since", tip);
            }
            // The last shot can land before the cooldown ends. Clear the stance so the save won't refer to the
            // destroyed weapon's verb.
            wes.stances.CancelBusyStanceHard();
            wes.equipment.DestroyAllEquipment();
            Check((wes.stances.curStance as Stance_Busy)?.verb == null, "Wes's stance no longer refers to a discarded weapon before saving");
        }

        /// <summary>
        /// A straight lane east from its first cell, <paramref name="length"/> cells to its last, in the open: a pawn can
        /// stand on each cell, no roof is over any, and no pawn is near it; away from the map's middle, where the other
        /// checks' pawns stand, and from the lanes used. The trees on it are cut, as they would stop a shot.
        /// </summary>
        private static bool TryFindLane(Map map, List<IntVec3> used, int length, List<Pawn> bystanders, out IntVec3 from, out IntVec3 to)
        {
            foreach (IntVec3 start in MiddleFirst(map, 50f))
            {
                IntVec3 end = start + new IntVec3(length, 0, 0);
                if (start.DistanceTo(map.Center) < 22f || end.DistanceTo(map.Center) < 22f || used.Any(u => u.DistanceTo(start) < 20f)
                    || !end.InBounds(map) || bystanders != null && (end.CloseToEdge(map, 10)
                        || bystanders.Any(p => p.Position.InHorDistOf(end, 55f))))
                {
                    continue;
                }
                bool clear = true;
                for (int i = 0; i <= length && clear; i++)
                {
                    IntVec3 c = start + new IntVec3(i, 0, 0);
                    clear = c.InBounds(map) && c.Standable(map) && !c.Roofed(map) && c.DistanceTo(map.Center) >= 15f
                        && !map.mapPawns.AllPawnsSpawned.Any(p => p.Position.DistanceTo(c) < 6f);
                }
                if (clear)
                {
                    for (int i = 1; i < length; i++)
                    {
                        foreach (Plant tree in (start + new IntVec3(i, 0, 0)).GetThingList(map).OfType<Plant>().Where(p => p.def.fillPercent > 0f).ToList())
                        {
                            tree.Destroy();
                        }
                    }
                    from = start;
                    to = end;
                    return true;
                }
            }
            from = to = IntVec3.Invalid;
            return false;
        }

        /// <summary>Puts the colonist at the cell, drafted, so that they stay there.</summary>
        private static void Stand(Pawn pawn, IntVec3 cell)
        {
            pawn.Position = cell;
            pawn.Notify_Teleported();
            pawn.drafter.Drafted = true;
        }

        /// <summary>
        /// One burst of the weapon, of good quality, in the shooter's hands, at the target, through its own verb, as a
        /// colonist ordered to attack fires it; the game runs until the warm-up and burst are over and the projectiles
        /// and any blast are gone, calling <paramref name="eachTick"/> after each tick, and then what they set alight is
        /// put out. The target's new wounds, and the shots fired; with no wound, the burst is logged.
        /// </summary>
        private static List<Hediff> Shoot(Pawn shooter, ThingDef weaponDef, Pawn target, Action<int> eachTick, out int shots)
        {
            Map map = shooter.Map;
            ThingWithComps weapon = (ThingWithComps)ThingMaker.MakeThing(weaponDef, GenStuff.DefaultStuffFor(weaponDef));
            weapon.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Good, ArtGenerationContext.Colony);
            shooter.equipment.DestroyAllEquipment();
            shooter.equipment.AddEquipment(weapon);
            // Fresh weapons have empty magazines under CE. This test orders an attack without a reload job.
            if (WithCombatExtended && weapon.AllComps.FirstOrDefault(c => c.GetType().FullName == "CombatExtended.CompAmmoUser") is ThingComp magazine)
            {
                FillMagazine(magazine);
            }
            List<Hediff> before = target.health.hediffSet.hediffs.ToList();
            float shotsBefore = shooter.records.GetValue(RecordDefOf.ShotsFired);
            Verb verb = weapon.TryGetComp<CompEquippable>()?.PrimaryVerb;
            bool started = verb != null && verb.TryStartCastOn(target);
            int tick = 0;
            if (started)
            {
                for (; tick < 2000; tick++)
                {
                    Find.TickManager.DoSingleTick();
                    eachTick(Find.TickManager.TicksGame);
                    if (verb.state != VerbState.Bursting && !(shooter.stances.curStance is Stance_Warmup)
                        && map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).Count == 0
                        && !map.listerThings.AllThings.OfType<Explosion>().Any())
                    {
                        break;
                    }
                }
            }
            PutOutFires(map);
            shots = (int)(shooter.records.GetValue(RecordDefOf.ShotsFired) - shotsBefore);
            List<Hediff> wounds = target.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
            if (wounds.Count == 0)
            {
                Log.Message(P + "the " + weaponDef.label + " missed " + target.LabelShort + ": verb " + verb?.GetType().FullName + ", started " + started
                    + ", " + tick + " ticks, " + shots + " shots, shooter at " + shooter.Position + ", target at " + target.Position);
            }
            return wounds;
        }

        /// <summary>
        /// Merges where the later injuries hit with other weapons, on Cal's other leg, whose burn's label names Vex's
        /// incendiary launcher: each later weapon shows unless it is the one the label names; a weapon's quality comes
        /// from the attacker's hands, and is unknown, not Normal, when the damage doesn't say it; and a burn the player
        /// isn't shown, merging in, changes nothing (DESIGN.md, section 4.6).
        /// </summary>
        private void MergeWeaponChecks(Pawn cal, Pawn vex, Pawn zed, ThingDef rifle)
        {
            BodyPartRecord leg = cal.RaceProps.body.AllParts.Last(p => p.def.defName == "Leg");
            ThingDef launcher = ThingDef.Named("Gun_IncendiaryLauncher");
            ThingDef revolver = ThingDef.Named("Gun_Revolver");
            string legendary = Strip(QualityCategory.Legendary.GetLabel());
            cal.TakeDamage(Plain(DamageDefOf.Burn, 2f, vex, leg, launcher));
            Hediff_Injury burn = cal.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.def.defName == "Burn" && h.Part == leg);
            if (!Check(burn != null && burn.sourceDef == launcher, "Vex's incendiary launcher burns Cal's other leg, and the burn's label names it",
                burn != null ? Describe(burn) : "no burn"))
            {
                return;
            }
            string tip = Tip(burn, cal);
            Check(tip.Contains("Cause: Vex (") && !tip.Contains("with " + launcher.label), "its cause line doesn't name the launcher again", tip);
            // Another mod changes the burn's source after it was shown: the line follows at once, within the tick, both ways.
            burn.sourceDef = null;
            tip = Tip(burn, cal);
            Check(tip.Contains("Cause: Vex (") && tip.Contains("with " + launcher.label),
                "with the burn's source cleared, as another mod could, the line names the launcher, within the tick", tip);
            burn.sourceDef = launcher;
            tip = Tip(burn, cal);
            Check(tip.Contains("Cause: Vex (") && !tip.Contains("with " + launcher.label), "and with it put back, no longer", tip);

            // Zed holds a legendary assault rifle, and his burn's damage doesn't say its quality, as a bullet's extra damage doesn't.
            ThingWithComps held = (ThingWithComps)ThingMaker.MakeThing(rifle);
            held.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Legendary, null);
            zed.equipment.AddEquipment(held);
            Hediff shotArm = null;
            try
            {
                cal.TakeDamage(Plain(DamageDefOf.Burn, 2f, zed, leg, rifle));
                // A shot whose damage says its weapon's quality: the weapon in Zed's hands may not be the one that fired it.
                BodyPartRecord arm = PartNamed(cal, "Arm");
                DamageInfo said = new DamageInfo(DamageDefOf.Bullet, 1f, 0f, -1f, zed, arm, rifle, weaponQuality: QualityCategory.Excellent);
                said.SetAllowDamagePropagation(false);
                // Past armor, as Plain's: a 1-damage shot that a sleeve stopped made no gunshot in one run.
                said.SetIgnoreArmor(ignoreArmor: true);
                List<Hediff> calBefore = cal.health.hediffSet.hediffs.ToList();
                cal.TakeDamage(said);
                shotArm = cal.health.hediffSet.hediffs.FirstOrDefault(h => !calBefore.Contains(h) && h is Hediff_Injury);
            }
            finally
            {
                zed.equipment.DestroyAllEquipment();
            }
            Check(Cause(shotArm)?.quality == (int)QualityCategory.Excellent,
                "a shot whose damage says the rifle is excellent records that, though the one in Zed's hands is legendary",
                shotArm != null ? Describe(shotArm) : "no gunshot");
            WoundCause cause = Cause(burn);
            tip = Tip(burn, cal);
            Check(cause?.Last != null && cause.Last.WeaponDef == rifle.defName && cause.Last.quality == (int)QualityCategory.Legendary
                && tip.Contains("Made worse since: Zed (") && tip.Contains("), with " + rifle.label + " (" + legendary + ")"),
                "Zed's burn merges in, and the tooltip names his assault rifle, with the quality of the one in his hands", tip);

            // A burn from a revolver with no attacker: the weapon is all there is, and its quality isn't known.
            cal.TakeDamage(Plain(DamageDefOf.Burn, 2f, null, leg, revolver));
            tip = Tip(burn, cal);
            Check(cause?.Last != null && cause.Last.WeaponDef == revolver.defName && cause.Last.quality < 0
                && tip.Contains("Made worse 2 times since, the last: " + revolver.label) && tip.IndexOf(revolver.label + " (", StringComparison.OrdinalIgnoreCase) < 0,
                "a revolver's burn with no attacker reads as the revolver, with no quality", tip);

            // Zed again, with the launcher the label names: no need to name it.
            cal.TakeDamage(Plain(DamageDefOf.Burn, 2f, zed, leg, launcher));
            tip = Tip(burn, cal);
            string lastLine = tip.Split('\n').FirstOrDefault(l => l.StartsWith("Made worse 3 times since", StringComparison.Ordinal)) ?? "";
            Check(cause?.Merges == 3 && lastLine.Contains("the last: Zed (") && !lastLine.Contains(", with "),
                "Zed's burn with the launcher the label names reads as Zed's alone", tip);

            // A burn the player isn't shown, as a mod's could be, merges in: nothing about it shows. Its severity does, in
            // the game's own lines, so only the mod's are compared.
            string before = ModLines(tip);
            HiddenBurn hidden = new HiddenBurn { def = HediffDef.Named("Burn"), pawn = cal, loadID = Find.UniqueIDsManager.GetNextHediffID() };
            hidden.Part = leg;
            hidden.PostMake();
            hidden.Severity = 1f;
            cal.health.AddHediff(hidden, leg, Plain(DamageDefOf.Burn, 1f, vex, leg, revolver));
            bool merged = !cal.health.hediffSet.hediffs.Contains(hidden);
            if (!merged)
            {
                // Not saved: the game couldn't load its class without the harness.
                cal.health.RemoveHediff(hidden);
            }
            tip = Tip(burn, cal);
            Check(merged && cause?.Merges == 3 && cause.Last?.WeaponDef == launcher.defName && ModLines(tip) == before,
                "a hidden burn merges in, and the wound records nothing of it: the same count, the same last cause, the same tooltip", tip);
        }

        /// <summary>
        /// Another mod's prefix that skips a method the mod frames, as one returning false does: Harmony then skips the
        /// mod's prefix too, but runs its finalizer, which must leave the frames around it alone (DESIGN.md, section 4.4).
        /// </summary>
        private void SkippedPrefixChecks(Pawn patient, Pawn doctor)
        {
            HediffGiver_Heat giver = patient.RaceProps.hediffGiverSets?.SelectMany(s => s.hediffGivers).OfType<HediffGiver_Heat>().FirstOrDefault();
            if (!Check(giver != null, "a human has the game's heat check, to run inside an operation"))
            {
                return;
            }
            int token = ActionContexts.Push(WoundContext.Operation, patient, doctor, new SavedOperation("test operation"));
            Harmony harmony = new Harmony("owtest.skip");
            System.Reflection.MethodInfo original = AccessTools.Method(typeof(HediffGiver_Heat), nameof(HediffGiver_Heat.OnIntervalPassed));
            DamageInfo? none = null;
            try
            {
                giver.OnIntervalPassed(patient, null);
                Check(ActionContexts.Depth == 1 && ActionContexts.TryFind(patient, null, ref none, out ActionContexts.Frame frame) && frame.operation?.Now == "test operation",
                    "the heat check inside an operation pushes and pops its own frame, and leaves the operation's", "depth " + ActionContexts.Depth);
                harmony.Patch(original, prefix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(SkipOriginal))) { priority = Priority.First });
                giver.OnIntervalPassed(patient, null);
                Check(ActionContexts.Depth == 1 && ActionContexts.TryFind(patient, null, ref none, out frame) && frame.operation?.Now == "test operation",
                    "with another mod's prefix skipping the heat check, the operation's frame is still there", "depth " + ActionContexts.Depth);
            }
            finally
            {
                harmony.Unpatch(original, HarmonyPatchType.Prefix, harmony.Id);
                ActionContexts.PopTo(token);
            }
            Check(ActionContexts.Depth == 0, "the operation's frame pops", "depth " + ActionContexts.Depth);
        }

        private static bool SkipOriginal() => false;

        /// <summary>One blast in three pieces, then others by someone else, all on Eli's torso.</summary>
        private void BlastPiecesCheck(Pawn eli, Pawn zed, Pawn ash)
        {
            BodyPartRecord torso = eli.RaceProps.body.corePart;
            HediffDef shredded = DamageDefOf.Bomb.hediff;
            ThingDef grenade = ThingDef.Named("Weapon_GrenadeFrag");
            List<Hediff> OnTorso() => eli.health.hediffSet.hediffs.Where(h => h.def == shredded && h.Part == torso).ToList();

            // Enough to split, as the game splits a blast of at least the def's minimum; nothing that scales it first
            // scales a blast.
            DamageInfo blast = new DamageInfo(DamageDefOf.Bomb, DamageDefOf.Bomb.minDamageToFragment + 1, 0f, -1f, zed, torso, grenade);
            blast.SetAllowDamagePropagation(true, new IntRange(3, 3));
            blast.SetIgnoreArmor(ignoreArmor: true);
            DamageWorker.DamageResult result = eli.TakeDamage(blast);
            List<Hediff> wounds = OnTorso();
            int pieces = result.hediffs.Count(h => h.def == shredded && h.Part == torso);
            if (!Check(pieces == 3 && wounds.Count == 1, "Zed's grenade wounds Eli's torso in three pieces, which merge into one wound",
                    pieces + " pieces; " + string.Join("; ", wounds.Select(Describe))))
            {
                return;
            }
            Hediff wound = wounds[0];
            string tip = Tip(wound, eli);
            Check(Cause(wound) is WoundCause c && c.Attacker == "Zed" && c.WeaponDef == grenade.defName && c.Merges == 0
                && CountOf(tip, "Cause:") == 1 && !tip.Contains("Made worse"),
                "the wound records the one blast, Zed's grenade: not made worse since by its own pieces", Describe(wound) + "\n" + tip);
            Sample("one blast in three pieces on one part", tip);

            // A piece of Ash's grenade, in the same tick: another cause. Then another of the same moment.
            eli.TakeDamage(Plain(DamageDefOf.Bomb, 2f, ash, torso, grenade));
            Check(OnTorso().Count == 1 && Cause(wound) is WoundCause ac && ac.Merges == 1 && ac.Last?.Attacker == "Ash",
                "a piece of Ash's grenade in the same tick makes it worse: the same moment, another cause", Describe(wound));
            WoundCause last = Cause(wound)?.Last;
            eli.TakeDamage(Plain(DamageDefOf.Bomb, 2f, ash, torso, grenade));
            Check(OnTorso().Count == 1 && Cause(wound) is WoundCause sc && sc.Merges == 1 && sc.Last == last,
                "another piece of it, of the same moment, isn't counted again", Describe(wound));

            // An hour after: the same cause, not the same moment.
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            eli.TakeDamage(Plain(DamageDefOf.Bomb, 2f, ash, torso, grenade));
            tip = Tip(wound, eli);
            Check(Cause(wound) is WoundCause hc && hc.Merges == 2 && hc.Last?.Attacker == "Ash" && hc.Last != last
                && tip.Contains("Made worse 2 times since, the last: Ash ("), "Ash's grenade an hour after makes it worse again", Describe(wound) + "\n" + tip);
        }

        /// <summary>
        /// Several injuries from one event that merge into one wound: they are that wound's event, not later ones that made
        /// it worse. Zed's grenade on Eli's torso, its blast split in three, as the game splits an explosion's damage
        /// between parts, all on the torso. Then a piece of Ash's in the same tick, which counts, and another of the same
        /// moment, which doesn't; then Ash's again an hour after. Two fires that burn Eli's arm in the same tick, each "a
        /// fire": two sources, so two events. And a failed operation's two crush wounds on one kidney.
        /// </summary>
        private void SameEventChecks(Map map, Pawn zed, Pawn doctor)
        {
            Pawn eli = MakeColonist("Eli", map);
            Pawn ash = MakeAttacker("Ash", zed.Faction);
            string tip;
            // Combat Extended's blast wounds never merge.
            if (Check(DamageDefOf.Bomb.hediff.injuryProps.canMerge != WithCombatExtended, "a blast's wounds merge, but not with Combat Extended") && !WithCombatExtended)
            {
                BlastPiecesCheck(eli, zed, ash);
            }

            // Two fires burn Eli's arm in the same tick: the cause line reads "a fire" for each, as for two mini-turrets,
            // but they are two sources, so two events. The second's again, of the same moment, isn't another.
            string aFire = ThingDefOf.Fire.label;
            BodyPartRecord arm = PartNamed(eli, "Arm");
            Thing fireA = ThingMaker.MakeThing(ThingDefOf.Fire);
            Thing fireB = ThingMaker.MakeThing(ThingDefOf.Fire);
            eli.TakeDamage(Plain(DamageDefOf.Burn, 2f, fireA, arm));
            eli.TakeDamage(Plain(DamageDefOf.Burn, 2f, fireB, arm));
            List<Hediff> burns = BurnsOn(eli, arm);
            Check(burns.Count == 1 && Cause(burns[0]) is WoundCause fc && fc.Attacker == aFire && fc.Merges == 1 && fc.Last?.Attacker == aFire
                && CauseText.Description(fc, null) == "a " + aFire,
                "two fires burn Eli's arm in the same tick, each \"a " + aFire + "\": the burn records two events", string.Join("; ", burns.Select(Describe)));
            WoundCause fireLast = burns.Count == 1 ? Cause(burns[0])?.Last : null;
            eli.TakeDamage(Plain(DamageDefOf.Burn, 2f, fireB, arm));
            Check(burns.Count == 1 && Cause(burns[0]) is WoundCause gc && gc.Merges == 1 && gc.Last == fireLast,
                "the second fire's burn again, of the same moment, isn't counted again", string.Join("; ", burns.Select(Describe)));

            // A failed operation that crushes one organ twice, as one can: one event. A crush on a part with skin is a
            // cut, which doesn't merge.
            BodyPartRecord kidney = PartNamed(eli, "Kidney");
            int token = ActionContexts.Push(WoundContext.Operation, eli, doctor, new SavedOperation("test operation"));
            ActionContexts.MarkFailed(eli);
            int crushPieces = 0;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    DamageWorker.DamageResult crushed = eli.TakeDamage(Plain(DamageDefOf.Crush, 3f, null, kidney));
                    crushPieces += crushed.hediffs.Count(h => h.def == DamageDefOf.Crush.hediff && h.Part == kidney);
                }
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            List<Hediff> crushes = eli.health.hediffSet.hediffs.Where(h => h.def == DamageDefOf.Crush.hediff && h.Part == kidney).ToList();
            tip = crushes.Count == 1 ? Tip(crushes[0], eli) : "";
            Check(crushPieces == 2 && crushes.Count == 1 && Cause(crushes[0]) is WoundCause oc && oc.Context == WoundContext.Operation
                && oc.Doctor == "Mara" && oc.Failed && oc.Merges == 0 && !tip.Contains("Made worse"),
                "a failed operation's two crush wounds on Eli's kidney merge into one, which records the failed operation once",
                crushPieces + " pieces; " + string.Join("; ", crushes.Select(Describe)) + "\n" + tip);
        }

        /// <summary>
        /// One injury that merges into two wounds, as the game tries every wound on the pawn, where another mod's
        /// treatment wears off and leaves two burns on a part apart: each wound keeps it, as its own copy. Ida's arm: Zed's
        /// burn, tended, then another of his apart, the first then untended, then Ash's. Her leg: the same with her list
        /// reversed for Ash's. Her other arm: a burn of a test def that can be hidden, shown, then a hidden one after it in
        /// the list: the hidden wound gets nothing, the shown one Ash's.
        /// </summary>
        private void MultiMergeChecks(Map map, Pawn zed)
        {
            Pawn ida = MakeColonist("Ida", map);
            Pawn ash = MakeAttacker("Ash", zed.Faction);
            HediffDef burn = DamageDefOf.Burn.hediff;
            void Untend(Hediff h)
            {
                if (h?.TryGetComp<HediffComp_TendDuration>() is HediffComp_TendDuration tend)
                {
                    tend.tendTicksLeft = 0;
                }
            }
            (Hediff, Hediff) TwoApart(BodyPartRecord part)
            {
                Hediff first = Burn(ida, zed, part);
                first?.Tended(1f, 1f);
                Hediff second = Burn(ida, zed, part);
                Untend(first);
                return (first, second);
            }
            bool Got(Hediff h) => Cause(h) is WoundCause c && c.Attacker == "Zed" && c.Merges == 1 && c.Last?.Attacker == "Ash";

            BodyPartRecord arm = PartNamed(ida, "Arm");
            (Hediff a1, Hediff a2) = TwoApart(arm);
            if (!Check(a1 != null && a2 != null && !a1.IsTended() && BurnsOn(ida, arm).Count == 2, "Ida has two of Zed's burns apart on her arm, neither tended",
                    string.Join("; ", BurnsOn(ida, arm).Select(Describe))))
            {
                return;
            }
            // Each grows, by however much of the burn the game lets through: a gene of Ida's can lessen it.
            float before1 = a1.Severity, before2 = a2.Severity;
            Burn(ida, ash, arm);
            Check(BurnsOn(ida, arm).Count == 2 && a1.Severity > before1 && a2.Severity > before2 && Got(a1) && Got(a2) && Cause(a1).Last != Cause(a2).Last,
                "Ash's burn merges into both, and each records it, as its own copy", Describe(a1) + "; " + Describe(a2)
                + "; severity " + before1 + " to " + a1.Severity + ", " + before2 + " to " + a2.Severity);
            Check(Cause(a1)?.sharedMerges is List<int> s1 && s1.Count == 1 && Cause(a2)?.sharedMerges is List<int> s2 && s2.SequenceEqual(s1),
                "both note Ash's burn as shared, by the same ID", string.Join(",", Cause(a1)?.sharedMerges ?? new List<int>()) + " / "
                + string.Join(",", Cause(a2)?.sharedMerges ?? new List<int>()));

            BodyPartRecord leg = PartNamed(ida, "Leg");
            (Hediff l1, Hediff l2) = TwoApart(leg);
            List<Hediff> list = ida.health.hediffSet.hediffs;
            list.Reverse();
            try
            {
                Burn(ida, ash, leg);
            }
            finally
            {
                list.Reverse();
            }
            Check(Got(l1) && Got(l2), "with her list reversed, both burns on her leg record Ash's", Describe(l1) + "; " + Describe(l2));

            HediffDef shyDef = new HediffDef
            {
                defName = "OWTest_ShyTendedBurn",
                label = "shy burn",
                hediffClass = typeof(Hediff_Injury),
                injuryProps = burn.injuryProps,
                comps = burn.comps,
                initialSeverity = 0.1f,
                maxSeverity = 10f,
                stages = new List<HediffStage> { new HediffStage { becomeVisible = false }, new HediffStage { minSeverity = 0.5f } },
            };
            BodyPartRecord otherArm = ida.RaceProps.body.AllParts.Where(p => p.def == arm.def).Skip(1).FirstOrDefault();
            Hediff shown = HediffMaker.MakeHediff(shyDef, ida, otherArm);
            shown.Severity = 1f;
            Hediff hidden = HediffMaker.MakeHediff(shyDef, ida, otherArm);
            hidden.Severity = 0.1f;
            Hediff arriving = HediffMaker.MakeHediff(shyDef, ida, otherArm);
            arriving.Severity = 1f;
            try
            {
                ida.health.AddHediff(shown, otherArm, new DamageInfo(DamageDefOf.Burn, 1f, 0f, -1f, zed, otherArm));
                shown.Tended(1f, 1f);
                ida.health.AddHediff(hidden, otherArm);
                Untend(shown);
                List<Hediff> shy = ida.health.hediffSet.hediffs.Where(h => h.def == shyDef).ToList();
                if (Check(otherArm != null && shy.Count == 2 && shy[0] == shown && shy[1] == hidden && shown.Visible && !hidden.Visible
                        && Cause(hidden)?.Evidence == Evidence.Hidden, "on her other arm, a shown burn of a test def, then a hidden one apart, after it",
                        string.Join("; ", shy.Select(Describe))))
                {
                    ida.health.AddHediff(arriving, otherArm, new DamageInfo(DamageDefOf.Burn, 1f, 0f, -1f, ash, otherArm));
                    Check(Got(shown) && Cause(hidden)?.Evidence == Evidence.Hidden && Cause(hidden).Merges == 0,
                        "Ash's merges into both: the shown one records it, the hidden one nothing", Describe(shown) + "; " + Describe(hidden));
                }
            }
            finally
            {
                // No game could load a wound of a def made here.
                foreach (Hediff h in ida.health.hediffSet.hediffs.Where(h => h.def == shyDef).ToList())
                {
                    ida.health.RemoveHediff(h);
                }
            }
        }

        /// <summary>
        /// Another mod's hit inside an operation or an emergence, as a trap's, names its attacker and is theirs, and one
        /// naming only a weapon, a rifle or a power claw, is the weapon's; damage naming no one, as the game's own there,
        /// is the operation's or the emergence's, and a hit by the doctor is the operation's, also during an emergence
        /// inside it. Frames opened by hand: an operation, an emergence, and an emergence inside an operation.
        /// </summary>
        private void ProcedureClaimChecks(Map map, Pawn doctor, Pawn zed)
        {
            Pawn ann = MakeColonist("Ann", map);
            string[] cuttable = { "Arm", "Leg", "Hand", "Foot", "Finger", "Toe" };
            List<BodyPartRecord> parts = ann.RaceProps.body.AllParts.Where(p => cuttable.Contains(p.def.defName)).ToList();
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            HediffDef claw = DefDatabase<HediffDef>.GetNamed("PowerClaw");
            if (!Check(parts.Count >= 14, "Ann has fourteen parts to cut", parts.Count + " parts"))
            {
                return;
            }
            int next = 0;
            Hediff Cut(Pawn attacker, ThingDef weapon = null, HediffDef weaponHediff = null)
            {
                BodyPartRecord part = parts[next++];
                List<Hediff> before = ann.health.hediffSet.hediffs.ToList();
                DamageInfo dinfo = Plain(DamageDefOf.Cut, 1f, attacker, part, weapon);
                if (weaponHediff != null)
                {
                    dinfo.SetWeaponHediff(weaponHediff);
                }
                ann.TakeDamage(dinfo);
                return ann.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury && h.Part == part);
            }
            Hediff zedsInOperation, plainInOperation, doctorsInOperation, rifleInOperation, clawInOperation, zedsInEmergence, plainInEmergence,
                rifleInEmergence, clawInEmergence, zedsInBoth, plainInBoth, rifleInBoth, clawInBoth, doctorsInBoth;
            int token = ActionContexts.Push(WoundContext.Operation, ann, doctor, new SavedOperation("test operation"));
            try
            {
                zedsInOperation = Cut(zed);
                plainInOperation = Cut(null);
                doctorsInOperation = Cut(doctor);
                rifleInOperation = Cut(null, rifle);
                clawInOperation = Cut(null, weaponHediff: claw);
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            token = ActionContexts.Push(WoundContext.Emergence, ann);
            try
            {
                zedsInEmergence = Cut(zed);
                plainInEmergence = Cut(null);
                rifleInEmergence = Cut(null, rifle);
                clawInEmergence = Cut(null, weaponHediff: claw);
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            token = ActionContexts.Push(WoundContext.Operation, ann, doctor, new SavedOperation("test operation"));
            try
            {
                ActionContexts.Push(WoundContext.Emergence, ann, operation: new SavedOperation("test operation"));
                zedsInBoth = Cut(zed);
                plainInBoth = Cut(null);
                rifleInBoth = Cut(null, rifle);
                clawInBoth = Cut(null, weaponHediff: claw);
                doctorsInBoth = Cut(doctor);
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            bool Zeds(Hediff h) => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.Context == WoundContext.None;
            bool In(Hediff h, WoundContext context) => Cause(h) is WoundCause c && c.Evidence == Evidence.Contextual && c.Context == context && c.Attacker == null;
            Check(Zeds(zedsInOperation) && In(plainInOperation, WoundContext.Operation) && In(doctorsInOperation, WoundContext.Operation),
                "inside an operation, Zed's cut is Zed's, and one naming no one and the doctor's are the operation's",
                Describe(zedsInOperation) + "; " + Describe(plainInOperation) + "; " + Describe(doctorsInOperation));
            Check(Zeds(zedsInEmergence) && In(plainInEmergence, WoundContext.Emergence),
                "inside an emergence, Zed's cut is Zed's, and one naming no one is the emergence's", Describe(zedsInEmergence) + "; " + Describe(plainInEmergence));
            Check(Zeds(zedsInBoth) && In(plainInBoth, WoundContext.Emergence) && Cause(plainInBoth).Operation == "test operation",
                "inside an emergence during an operation, Zed's cut is Zed's, not the operation's, and one naming no one is the emergence's",
                Describe(zedsInBoth) + "; " + Describe(plainInBoth));
            // Named by its weapon alone, with no attacker: the weapon's, as a hit outside any frame.
            bool Rifles(Hediff h) => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Context == WoundContext.None && c.Attacker == null
                && c.WeaponDef == rifle.defName;
            bool Claws(Hediff h) => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Context == WoundContext.None && c.Attacker == null
                && c.bodyWeaponHediff == claw.defName;
            Check(Rifles(rifleInOperation) && Claws(clawInOperation), "inside an operation, a rifle's cut and a power claw's with no attacker are theirs",
                Describe(rifleInOperation) + "; " + Describe(clawInOperation));
            Check(Rifles(rifleInEmergence) && Claws(clawInEmergence), "inside an emergence, a rifle's cut and a power claw's with no attacker are theirs",
                Describe(rifleInEmergence) + "; " + Describe(clawInEmergence));
            Check(Rifles(rifleInBoth) && Claws(clawInBoth), "inside an emergence during an operation, a rifle's cut and a power claw's with no attacker are theirs, not the operation's",
                Describe(rifleInBoth) + "; " + Describe(clawInBoth));
            Check(Cause(doctorsInBoth) is WoundCause dc && dc.Evidence == Evidence.Contextual && dc.Context == WoundContext.Operation,
                "inside an emergence during an operation, the doctor's cut is the operation's", Describe(doctorsInBoth));
            Check(ActionContexts.Depth == 0, "no action frame is left open after the procedures' claims");
        }

        /// <summary>Logs the mod's lines of a tooltip, for a reader of the log to see how a kind of wound reads.</summary>
        private static void Sample(string what, string tip) => Log.Message(P + "SAMPLE " + what + ":\n" + ModLines(tip));

        // The mod's lines of a tooltip: from its cause line on.
        private static string ModLines(string tip) => tip.IndexOf("Cause:", StringComparison.Ordinal) is int at && at >= 0 ? tip.Substring(at) : "";

        private void PreExistingChecks(Faction enemy)
        {
            // Old pawns, until one was made with a part missing. Only about one in a hundred is, as the game takes only fingers
            // and toes from them, so the limit is high enough for chance alone never to reach it. The wounds are picked by the
            // game's own list of missing parts, not by their having a cause: a missing part under an added one, as a peg leg's,
            // isn't in it, and gets none (DESIGN.md, 4.4). None gets a backstory: now and then the game's random picks for a
            // tribal hunter include no adult one that suits the childhood, and it logs an error.
            Pawn old = null;
            List<Hediff> wounds = null;
            List<string> wrong = new List<string>();
            int made = 0, all = 0, missing = 0;
            while (made < 2000 && missing == 0)
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(enemy), enemy, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, fixedBiologicalAge: 75f, fixedChronologicalAge: 80f, forceNoBackstory: true));
                made++;
                List<Hediff> has = p.health.hediffSet.hediffs.OfType<Hediff_Injury>().Concat<Hediff>(p.health.hediffSet.GetMissingPartsCommonAncestors()).ToList();
                all += has.Count;
                missing += has.Count(h => h is Hediff_MissingPart);
                wrong.AddRange(has.Where(h => !(Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting && c.Tick < 0)).Select(Describe));
                if (old == null && has.Count > 0)
                {
                    old = p;
                    wounds = has;
                }
                else
                {
                    Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Discard);
                }
            }
            if (!Check(old != null && missing > 0, "old pawns are made with old wounds, one with a part missing", made + " pawns, " + all + " wounds"))
            {
                return;
            }
            Check(wrong.Count == 0, "each wound the old pawns were made with, a missing part too, is recorded as older than their arrival, with no time",
                string.Join("; ", wrong));
            string tip = wounds.Count > 0 ? Tip(wounds[0], old) : "";
            Check(tip.Contains("Cause: unknown, from before " + old.LabelShort + " was first seen") && !HasTimeSince(tip),
                "its tooltip says the cause is unknown, without a date", tip);
            if (old.Name is NameTriple name && wounds.Count > 0)
            {
                old.Name = new NameTriple(name.First, "Renamed", name.Last);
                string renamed = Tip(wounds[0], old);
                Check(renamed.Contains("from before Renamed was first seen"), "renamed, in the same tick, the pawn has its new name there", renamed);
                // What a translation asks of the pawn is as the pawn is now.
                Gender gender = old.gender;
                old.Name = new NameTriple(name.First, "Other", name.Last);
                string[] asked = WithTexts(new Dictionary<string, string>
                {
                    ["OldWounds.PreExisting"] = "{PAWN}: {PAWN_gender ? he : she}, {PAWN_possessive}, a {PAWN_humanlike ? person : beast}",
                }, () => new[] { Gender.Male, Gender.Female }.Select(g =>
                {
                    old.gender = g;
                    return Tip(wounds[0], old);
                }).ToArray());
                old.gender = gender;
                Check(asked[0].Contains("Cause: Other: he, his, a person") && asked[1].Contains("Cause: Other: she, her, a person"),
                    "a translation can word it by the pawn's gender, and what else the game's own texts can ask of a pawn, as it is now", string.Join("\n", asked));
            }
            Find.WorldPawns.PassToWorld(old, PawnDiscardDecideMode.Discard);
        }

        /// <summary>Runs with these keyed texts in the language's own places, as a translation would have them, then puts those back.</summary>
        private static T WithTexts<T>(Dictionary<string, string> texts, Func<T> run)
        {
            Dictionary<string, LoadedLanguage.KeyedReplacement> keyed = LanguageDatabase.activeLanguage.keyedReplacements;
            Dictionary<string, LoadedLanguage.KeyedReplacement> was = texts.Keys.Where(keyed.ContainsKey).ToDictionary(k => k, k => keyed[k]);
            try
            {
                foreach (KeyValuePair<string, string> text in texts)
                {
                    keyed[text.Key] = new LoadedLanguage.KeyedReplacement { key = text.Key, value = text.Value };
                }
                return run();
            }
            finally
            {
                foreach (string key in texts.Keys)
                {
                    if (was.TryGetValue(key, out LoadedLanguage.KeyedReplacement own))
                    {
                        keyed[key] = own;
                    }
                    else
                    {
                        keyed.Remove(key);
                    }
                }
            }
        }

        private const string TestTable = "owtest";

        /// <summary>Runs with this language's rules in place of English's and a lookup table of the test's own, then puts English's back.</summary>
        private static T WithLanguage<T>(LanguageWorker rules, Dictionary<string, string[]> table, Func<T> run)
        {
            LoadedLanguage language = LanguageDatabase.activeLanguage;
            Dictionary<string, Dictionary<string, string[]>> tables =
                (Dictionary<string, Dictionary<string, string[]>>)AccessTools.Field(typeof(LanguageWordInfo), "lookupTables").GetValue(language.WordInfo);
            System.Reflection.FieldInfo worker = AccessTools.Field(typeof(LoadedLanguage), "workerInt");
            LanguageWorker own = language.Worker;
            try
            {
                tables[TestTable] = table;
                worker.SetValue(language, rules ?? own);
                return run();
            }
            finally
            {
                worker.SetValue(language, own);
                tables.Remove(TestTable);
            }
        }

        /// <summary>
        /// What an attacker was reads in the labels of the time, as in another language: a wild animal's kind, a young one's
        /// life stage and a trap's, with what it was made of; and as saved where its def is gone. And causes saved by
        /// development builds from before the kind was saved by itself read as they did.
        /// </summary>
        private void SavedLabelChecks(Pawn wild)
        {
            PawnKindDef young = DefDatabase<PawnKindDef>.AllDefs.FirstOrDefault(k => k.RaceProps != null && k.RaceProps.Animal && !k.RaceProps.Dryad
                && k.lifeStages.Count > 1 && !k.lifeStages[0].label.NullOrEmpty() && k.lifeStages[0].labelMale == null && k.lifeStages[0].labelFemale == null);
            ThingDef trapDef = DefDatabase<ThingDef>.GetNamedSilentFail("TrapSpike");
            if (!Check(young != null && trapDef != null, "the game has an animal whose young have their own label, and the spike trap"))
            {
                return;
            }
            Pawn calf = PawnGenerator.GeneratePawn(new PawnGenerationRequest(young, null, forceGenerateNewPawn: true, fixedBiologicalAge: 0.001f, fixedChronologicalAge: 0.001f));
            Thing trap = ThingMaker.MakeThing(trapDef, ThingDefOf.WoodLog);
            string Reads(SavedLabel what) => CauseText.Description(new WoundCause { evidence = Evidence.Observed, attackerIs = what }, null);
            string A(string label) => Find.ActiveLanguageWorker.WithIndefiniteArticlePostProcessed(label);
            SavedLabel wildWas = SavedLabel.Of(wild), calfWas = SavedLabel.Of(calf), trapWas = SavedLabel.Of(trap);
            string[] expected = { A(wild.KindLabel), A(calf.KindLabel), A(trap.LabelNoCount) };
            string[] then = { Reads(wildWas), Reads(calfWas), Reads(trapWas) };
            string wildLabel = wild.kindDef.label, calfLabel = young.lifeStages[0].label, trapLabel = trapDef.label;
            string[] now;
            try
            {
                wild.kindDef.label = "OWTest beast";
                young.lifeStages[0].label = "OWTest young";
                trapDef.label = "OWTest trap";
                // As the game does when its language changes.
                GenLabel.ClearCache();
                now = new[] { Reads(wildWas), Reads(calfWas), Reads(trapWas) };
            }
            finally
            {
                wild.kindDef.label = wildLabel;
                young.lifeStages[0].label = calfLabel;
                trapDef.label = trapLabel;
                GenLabel.ClearCache();
            }
            Check(then.SequenceEqual(expected) && calf.KindLabel == calfLabel && trap.LabelNoCount != trapLabel && now[0] == "an OWTest beast" && now[1] == "an OWTest young"
                && now[2].EndsWith("OWTest trap", StringComparison.Ordinal) && now[2] != "an OWTest trap",
                "relabeled, as in another language, a wild animal, a young one and a wooden trap that attacked read in the new labels",
                string.Join(", ", then) + " / " + string.Join(", ", now));
            Find.WorldPawns.PassToWorld(calf, PawnDiscardDecideMode.Discard);
            WordedLabelChecks(trapWas);

            string path = Path.Combine(GenFilePaths.SaveDataFolderPath, "OWTestCauses.xml");
            File.WriteAllText(path, "<causes>"
                + "<gone><attackerIsLabel>old turret</attackerIsLabel><attackerIsThing>OWTest_NoSuchThing</attackerIsThing></gone>"
                + "<warg><attacker>a warg</attacker></warg>"
                + "<vex><attacker>Vex</attacker><attackerNamed>True</attackerNamed><attackerDetails>pirate gunner, Red Fang Band</attackerDetails></vex>"
                + "<medic><evidence>Contextual</evidence><context>Operation</context><operation>remove part</operation><doctor>a paramedic</doctor><doctorNamed>False</doctorNamed></medic>"
                + "<mara><evidence>Contextual</evidence><context>Operation</context><operation>remove part</operation><doctor>Mara</doctor></mara>"
                + "</causes>");
            Dictionary<string, string> read = new Dictionary<string, string>();
            Dictionary<string, bool> doctorNamed = new Dictionary<string, bool>();
            try
            {
                Scribe.loader.InitLoading(path);
                foreach (string node in new[] { "gone", "warg", "vex", "medic", "mara" })
                {
                    if (Scribe.EnterNode(node))
                    {
                        WoundCause cause = new WoundCause();
                        cause.ExposeData();
                        Scribe.ExitNode();
                        read[node] = Strip(CauseText.Description(cause, null));
                        doctorNamed[node] = cause.DoctorNamed;
                    }
                }
            }
            finally
            {
                Scribe.loader.ForceStop();
                File.Delete(path);
            }
            string all = string.Join(" / ", read.Select(r => r.Key + ": " + r.Value));
            Check(all == "gone: an old turret / warg: a warg / vex: Vex (pirate gunner, Red Fang Band) / medic: operation by a paramedic: remove part"
                + " / mara: operation by Mara: remove part",
                "an attacker whose def is gone reads as saved, and causes a development build saved before read as they did", all);
            Check(doctorNamed.TryGetValue("mara", out bool named) && named && doctorNamed.TryGetValue("medic", out named) && !named
                && doctorNamed.TryGetValue("vex", out named) && !named && !new WoundCause().DoctorNamed,
                "a doctor saved before it was noted whether they were named is taken for a name, and no doctor is not",
                string.Join(", ", doctorNamed.Select(d => d.Key + " " + d.Value)));
            SavedFormatChecks();
        }

        // A whole save node, as this version writes it: every field a cause has, each with a value of its own that isn't its
        // default, so not a cause any wound could have. Never change one of these names or values: saves have them. Add a
        // new field here, in SavedFields and in Fields.
        private const string SavedNode = "<oldWounds><v>1</v><evidence>Contextual</evidence><context>Operation</context>"
            + "<contextDef>OWTestContext</contextDef><contextLabel>test context</contextLabel>"
            + "<performer>Sol</performer><performerNamed>True</performerNamed><performerIsLabel>muffalo</performerIsLabel>"
            + "<performerIsKind>Muffalo</performerIsKind><performerIsGender>Female</performerIsGender><performerIsStage>2</performerIsStage>"
            + "<tick>1201</tick><absTick>3601202</absTick><hasLongitude>True</hasLongitude><longitude>12.5</longitude><age>34</age>"
            + "<place>Fort: alpha</place><tile>1204,0</tile>"
            + "<attacker>Vex</attacker><attackerNamed>True</attackerNamed><attackerIsLabel>wooden spike trap</attackerIsLabel>"
            + "<attackerIsThing>TrapSpike</attackerIsThing><attackerIsStuff>WoodLog</attackerIsStuff><attackerFaction>Red Fang Band</attackerFaction>"
            + "<unseen>True</unseen><weaponDef>Gun_Revolver</weaponDef><weaponLabel>revolver</weaponLabel><quality>3</quality>"
            + "<bodyWeapon>power claw</bodyWeapon><bodyWeaponHediff>PowerClaw</bodyWeaponHediff><bodyWeaponGroup>Teeth</bodyWeaponGroup>"
            + "<damageDef>Bullet</damageDef><damageLabel>gunshot</damageLabel>"
            + "<explodedIsLabel>IED trap</explodedIsLabel><explodedIsThing>TrapIED_HighExplosive</explodedIsThing><blastWeapon>True</blastWeapon>"
            + "<operation>amputate (left arm)</operation><operationRecipe>RemoveBodyPart</operationRecipe><operationBody>Human</operationBody>"
            + "<operationIndex>22</operationIndex><operationPart>Arm</operationPart><operationSide>left arm</operationSide>"
            + "<operationWording>Amputate</operationWording><operationImplant>BionicArm</operationImplant>"
            + "<doctor>Paramedic 1</doctor><doctorNamed>False</doctorNamed><doctorIsLabel>paramedic</doctorIsLabel>"
            + "<doctorIsGender>Male</doctorIsGender><doctorIsAnimal>True</doctorIsAnimal><failed>True</failed>"
            + "<terrainDef>LavaShallow</terrainDef><terrainLabel>shallow lava</terrainLabel><merges>2</merges>"
            + "<sharedMerges><li>701</li><li>702</li></sharedMerges>"
            + "<last><v>1</v><evidence>Unrecorded</evidence><tick>1300</tick></last></oldWounds>";

        // The least a node has: every other field at its default, which a save leaves out, so it can't change either.
        private const string BareNode = "<oldWounds><v>1</v></oldWounds>";

        // What Fields gives for that node, and for the whole one.
        private static readonly string BareFields = string.Join("|", "Observed", "None", "-1", "-1", "False", "0", "-1", "", "",
            "", "False", "", "", "False", "", "", "-1", "", "", "", "", "",
            "", "False", "", "", "True", "", "False", "", "", "", "", "", "False", "", "0", "-");

        private static readonly string SavedFields = string.Join("|", "Contextual", "Operation", "1201", "3601202", "True", "12.5", "34", "Fort: alpha", "1204,0",
            "Vex", "True", "wooden spike trap///-1/False/TrapSpike/WoodLog", "Red Fang Band", "True", "Gun_Revolver", "revolver", "3",
            "power claw", "PowerClaw", "Teeth", "Bullet", "gunshot", "IED trap///-1/False/TrapIED_HighExplosive/", "True",
            new SavedOperation("amputate (left arm)", "RemoveBodyPart", "Human", 22, "Arm", "left arm", "Amputate", "BionicArm"),
            "Paramedic 1", "False", "paramedic//Male/-1/True//", "True", "LavaShallow", "shallow lava", "OWTestContext", "test context",
            "Sol", "True", "muffalo/Muffalo/Female/2/False//", "2", "701,702")
            + "|last:" + BareFields.Replace("Observed|None|-1|", "Unrecorded|None|1300|");

        // The names a save has for a cause's evidence and its context, and for an explosion's.
        private static readonly string[] SavedEvidence = { "Observed", "Contextual", "PreExisting", "Unrecorded", "Hidden", "BeforeMod", "Inferred" };
        private static readonly string[] SavedContexts =
        {
            "None", "Operation", "Cold", "Heat", "BurningGround", "Vacuum", "Emergence", "Downed", "PorcupineDefense", "Blinding", "Scarification",
            "FoundWounded", "Quest", "Disease", "PsychicRitual", "BioferriteExtraction", "Electroharvester", "OrganDecay", "CasketDestroyed",
            "Fishing", "CorpseEaten", "Luciferium", "SkullExtraction", "Ripscanner", "PowerCellDepleted", "DeathAcidifier", "HarbingerTree",
            "VoidAwakening", "RoofCollapse", "Lightning", "ShortCircuit", "BatteryExplosion", "SkyfallerImpact",
            "Regrowth", "DeathExplosion", "UnnaturalDarkness", "Tutorial", "EarlierShelling", "Prometheum",
        };

        /// <summary>
        /// The form a save has a cause in, against nodes written here once and for all, as a cause of this version read by a
        /// later one: read as the game reads a wound, every field has its value or its default, and written again, the node is
        /// the same, name for name. The other checks save and load with the same code, so a name changed in both would pass
        /// them, and lose what players' saves have.
        /// </summary>
        private void SavedFormatChecks()
        {
            foreach ((string node, string fields, string what) in new[] { (SavedNode, SavedFields, "with every field"), (BareNode, BareFields, "with only its version") })
            {
                Hediff wound = new Hediff_Injury { def = HediffDefOf.Cut };
                string written = Rewritten(node, () => WoundCauses.Expose(wound));
                Check(Fields(Cause(wound)) == fields, "a cause saved " + what + " reads as it was saved", Fields(Cause(wound)) + " / expected " + fields);
                Check(written == node, "and one saved " + what + " is written again as it was", written);
                if (node == SavedNode && Cause(wound) is WoundCause cause)
                {
                    // A field added since, which the node here must have too. Those left out here are never saved.
                    WoundCause none = new WoundCause();
                    List<string> left = typeof(WoundCause).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Public).Where(f => !f.Name.StartsWith("cached", StringComparison.Ordinal) && f.Name != nameof(WoundCause.sourceId)
                        && f.Name != nameof(WoundCause.eventId) && Equals(f.GetValue(cause), f.GetValue(none))).Select(f => f.Name).ToList();
                    Check(left.Count == 0, "the node with every field has every field a cause saves", string.Join(", ", left));
                }
            }
            foreach (string node in new[]
            {
                "<oldWoundsBlast>Lightning</oldWoundsBlast>",
                "<oldWoundsCombinedBy>0</oldWoundsCombinedBy>",
                "<oldWoundsCombinedBy>712</oldWoundsCombinedBy>",
                "<oldWoundsWeapon>CE_GrenadeLauncher</oldWoundsWeapon><oldWoundsWeaponLabel>M79</oldWoundsWeaponLabel>"
                    + "<oldWoundsWeaponQuality>3</oldWoundsWeaponQuality><oldWoundsAnonymousWeapon>True</oldWoundsAnonymousWeapon>",
                "<oldWoundsWeapon>Artillery_Mortar</oldWoundsWeapon><oldWoundsWeaponLabel>mortar</oldWoundsWeaponLabel>"
                    + "<oldWoundsFromRound>True</oldWoundsFromRound>",
                "<oldWoundsBlast>SkyfallerImpact</oldWoundsBlast><oldWoundsIncoming>ShipChunkIncoming</oldWoundsIncoming>",
                "<oldWoundsExplodedLabel>IED trap</oldWoundsExplodedLabel><oldWoundsExplodedThing>TrapIED_HighExplosive</oldWoundsExplodedThing>",
                "<oldWoundsExplodedLabel>IED trap</oldWoundsExplodedLabel><oldWoundsExplodedThing>TrapIED_HighExplosive</oldWoundsExplodedThing>"
                    + "<oldWoundsExplodedFallback>True</oldWoundsExplodedFallback><oldWoundsCombinedBy>712</oldWoundsCombinedBy>",
                "<oldWoundsWeapon>Gun_HellcatRifle</oldWoundsWeapon><oldWoundsWeaponLabel>hellcat rifle</oldWoundsWeaponLabel>"
                    + "<oldWoundsWeaponQuality>3</oldWoundsWeaponQuality>",
            })
            {
                Explosion blast = (Explosion)ThingMaker.MakeThing(ThingDefOf.Explosion);
                string written = Rewritten(node, () => BlastSource.Expose(blast));
                Check(written == node, "an explosion's source is read and written as it was saved: " + Regex.Replace(node, "<[^>]+>", " ").Trim(), written);
            }
            string launched = "<oldWoundsWeapon>Gun_AssaultRifle_Unique</oldWoundsWeapon><oldWoundsWeaponLabel>unique assault rifle</oldWoundsWeaponLabel>"
                + "<oldWoundsWeaponQuality>3</oldWoundsWeaponQuality>";
            var round = new Projectile_Explosive();
            string rewritten = Rewritten(launched, () => BlastSource.ExposeRound(round));
            Check(rewritten == launched, "the weapon of a launched round is read and written as it was saved", rewritten);
            const string fired = "<oldWoundsHadLauncher>True</oldWoundsHadLauncher>";
            var bullet = new Bullet();
            AccessTools.Field(typeof(Projectile), "equipmentDef").SetValue(bullet, ThingDef.Named("Gun_AssaultRifle"));
            string savedBullet = Rewritten(fired, () => BlastSource.ExposeRound(bullet));
            Check(savedBullet == fired, "a bullet that lost its shooter remembers that across another save", savedBullet);
            if (WithCombatExtended)
            {
                Thing grenade = ThingMaker.MakeThing(GrenadeRound);
                AccessTools.Field(ProjectileCE, "equipmentDef").SetValue(grenade, GrenadeLauncher);
                string again = Rewritten(fired, () => CombatExtended.ExposeLauncher(grenade, false));
                Check(again == fired, "a local round without its shooter keeps that fact across another save", again);
                foreach (string origin in new[]
                {
                    "<oldWoundsWeapon>VWE_Gun_ChargeRocketLauncher</oldWoundsWeapon><oldWoundsWeaponLabel>charge missile launcher</oldWoundsWeaponLabel>"
                        + "<oldWoundsWeaponQuality>4</oldWoundsWeaponQuality>",
                    "<oldWoundsExplodedLabel>IED trap</oldWoundsExplodedLabel><oldWoundsExplodedThing>TrapIED_HighExplosive</oldWoundsExplodedThing>"
                })
                {
                    Thing fragment = ThingMaker.MakeThing(ThingDef.Named(DelayedShell));
                    AccessTools.Field(ProjectileCE, "equipmentDef").SetValue(fragment, fragment.def);
                    AccessTools.Field(ProjectileCE, "equipment").SetValue(fragment, fragment);
                    string node = "<oldWoundsFragmentOf>539</oldWoundsFragmentOf>" + origin;
                    string saved = Rewritten(node, () => CombatExtended.ExposeLauncher(fragment, false));
                    Check(saved == node, "an explosive fragment keeps its parent and source across another save", saved);
                }
            }
            string[] evidence = Enum.GetNames(typeof(Evidence)), contexts = Enum.GetNames(typeof(WoundContext));
            Check(evidence.OrderBy(n => n).SequenceEqual(SavedEvidence.OrderBy(n => n)) && contexts.OrderBy(n => n).SequenceEqual(SavedContexts.OrderBy(n => n)),
                "the kinds of evidence and context have the names saves have, with any new one added to the lists here",
                string.Join(", ", evidence.Concat(contexts).Except(SavedEvidence.Concat(SavedContexts))) + " new; "
                    + string.Join(", ", SavedEvidence.Concat(SavedContexts).Except(evidence.Concat(contexts))) + " gone");
        }

        /// <summary>
        /// Reads these nodes as the game reads a save's, then writes what it read as it writes one, both with
        /// <paramref name="expose"/>, and gives the nodes written.
        /// </summary>
        private static string Rewritten(string nodes, Action expose)
        {
            string path = Path.Combine(GenFilePaths.SaveDataFolderPath, "OWTestFormat.xml");
            try
            {
                File.WriteAllText(path, "<saved>" + nodes + "</saved>");
                Scribe.loader.InitLoading(path);
                expose();
                Scribe.loader.ForceStop();
                Scribe.saver.InitSaving(path, "saved");
                expose();
                Scribe.saver.FinalizeSaving();
                // It leaves out the lines and tabs the game puts between nodes.
                XmlDocument saved = new XmlDocument();
                saved.Load(path);
                return saved.DocumentElement?.InnerXml;
            }
            finally
            {
                Scribe.ForceStop();
                File.Delete(path);
            }
        }

        // The pawns another mod would word the label of, for the checks.
        private static readonly Dictionary<Pawn, string> Worded = new Dictionary<Pawn, string>();

        private static void WordLabel(Pawn pawn, ref string __result)
        {
            if (pawn != null && Worded.TryGetValue(pawn, out string label))
            {
                __result = label;
            }
        }

        /// <summary>
        /// Pawns whose label another mod words, which is saved as text with no def: a mech is still of no gender and an
        /// animal still an animal, when a translation asks it of the number they have, as recorded and after a save and a
        /// load. A trap's gender isn't known, so it goes by the word.
        /// </summary>
        private void WordedLabelChecks(SavedLabel trap)
        {
            Pawn lancer = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named("Mech_Lancer"), Faction.OfMechanoids, forceGenerateNewPawn: true));
            Pawn cow = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named("Muffalo"), null, forceGenerateNewPawn: true, fixedGender: Gender.Female));
            System.Reflection.MethodInfo method = AccessTools.Method(typeof(GenLabel), nameof(GenLabel.BestKindLabel),
                new[] { typeof(Pawn), typeof(bool), typeof(bool), typeof(bool), typeof(int) });
            Harmony harmony = new Harmony("owtest.worded");
            SavedLabel mech, animal;
            try
            {
                Worded[lancer] = "OWTest sentry";
                Worded[cow] = "OWTest cow";
                harmony.Patch(method, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(WordLabel))));
                mech = SavedLabel.Of(lancer);
                animal = SavedLabel.Of(cow);
            }
            finally
            {
                harmony.Unpatch(method, HarmonyPatchType.Postfix, harmony.Id);
                Worded.Clear();
            }
            WoundCause[] causes =
            {
                new WoundCause { evidence = Evidence.Observed, attacker = "Sentry 1", attackerIs = mech, doctor = "Sentry 1", doctorIs = mech },
                new WoundCause { evidence = Evidence.Observed, attacker = "Cow 2", attackerIs = animal },
                new WoundCause { evidence = Evidence.Observed, attacker = "Trap 3", attackerIs = trap },
            };
            string path = Path.Combine(GenFilePaths.SaveDataFolderPath, "OWTestWorded.xml");
            List<WoundCause> loaded = new List<WoundCause>();
            try
            {
                Scribe.saver.InitSaving(path, "causes");
                for (int i = 0; i < causes.Length; i++)
                {
                    if (Scribe.EnterNode("cause" + i))
                    {
                        causes[i].ExposeData();
                        Scribe.ExitNode();
                    }
                }
                Scribe.saver.FinalizeSaving();
                Scribe.loader.InitLoading(path);
                for (int i = 0; i < causes.Length; i++)
                {
                    if (Scribe.EnterNode("cause" + i))
                    {
                        WoundCause cause = new WoundCause();
                        cause.ExposeData();
                        Scribe.ExitNode();
                        loaded.Add(cause);
                    }
                }
            }
            finally
            {
                Scribe.loader.ForceStop();
                File.Delete(path);
            }
            string[] Read(IEnumerable<WoundCause> of) => WithTexts(new Dictionary<string, string>
            {
                ["OldWounds.Attacker"] = "{NAME}: {NAME_gender}, {NAME_gender ? he : she : it}, {NAME_pronoun}", ["FemaleAnimal"] = "cow",
            }, () => of.Select(c => CauseText.Description(c, null)).ToArray());
            string[] expected = { "Sentry 1: " + Gender.None.GetLabel() + ", it, it", "Cow 2: cow, she, she", "Trap 3: " + Gender.Male.GetLabel() + ", he, he" };
            string[] now = Read(causes), after = Read(loaded);
            Check(mech.ToString().StartsWith("OWTest sentry//", StringComparison.Ordinal) && lancer.gender == Gender.None && now.SequenceEqual(expected)
                && after.SequenceEqual(expected) && causes.Zip(loaded, (a, b) => Fields(a) == Fields(b)).All(same => same),
                "a mech whose label another mod words is still of no gender, an animal so worded still an animal, and a trap's gender its word's, also after a save and a load",
                string.Join(" / ", now) + " // " + string.Join(" / ", after) + " // " + mech + " " + animal);
            Find.WorldPawns.PassToWorld(lancer, PawnDiscardDecideMode.Discard);
            Find.WorldPawns.PassToWorld(cow, PawnDiscardDecideMode.Discard);
        }

        /// <summary>
        /// Wounds from before the mod: no cause, until a later injury merges into one. The wound then records that, and
        /// only that, under what the game knows of the wound itself (DESIGN.md, section 4.7).
        /// </summary>
        private void BeforeModChecks(Map map, Pawn vex, Pawn zed)
        {
            Pawn fay = MakeColonist("Fay", map);
            ThingDef launcher = ThingDef.Named("Gun_IncendiaryLauncher");
            List<BodyPartRecord> legs = fay.RaceProps.body.AllParts.Where(p => p.def.defName == "Leg").ToList();
            // A burn with no cause, as one in a save from before the mod.
            Hediff_Injury burn = (Hediff_Injury)HediffMaker.MakeHediff(HediffDef.Named("Burn"), fay, legs[0]);
            burn.Severity = 2f;
            fay.health.AddHediff(burn, legs[0]);
            WoundCauses.Remove(burn);
            string tip = Tip(burn, fay);
            Check(Cause(burn) == null && tip.Contains("Cause: not recorded") && tip.Contains("On record for"),
                "a burn on Fay's leg from before the mod has no cause, and says how long the game has had it", tip);

            // The heat burns the leg again: the burn merges in, and the wound records it.
            int token = ActionContexts.Push(WoundContext.Heat, fay);
            try
            {
                fay.TakeDamage(Plain(DamageDefOf.Burn, 1f, null, legs[0]));
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            WoundCause cause = Cause(burn);
            tip = Tip(burn, fay);
            Check(cause != null && cause.Evidence == Evidence.BeforeMod && cause.Tick < 0 && cause.Merges == 1 && cause.Last?.Context == WoundContext.Heat
                && tip.Contains("Cause: not recorded") && tip.Contains("On record for") && tip.Contains("Further damage: extreme heat")
                && HasTimeSince(tip) && !tip.Contains("Made worse"),
                "a burn from the heat merges in: the wound still gives only how long the game has had it, then the heat's burn, dated", tip);

            // Then Zed's: the count is of what the mod has seen.
            fay.TakeDamage(Plain(DamageDefOf.Burn, 1f, zed, legs[0], launcher));
            tip = Tip(burn, fay);
            Check(cause?.Merges == 2 && tip.Contains("Further damage recorded 2 times, the last: Zed ("),
                "then Zed's: \"Further damage recorded 2 times, the last: Zed\"", tip);
            Sample("a wound from before the mod, burned twice since", tip);

            // One with the game's battle log sentence keeps it as its cause, once the log has dropped the fight.
            DamageWorker.DamageResult result = fay.TakeDamage(Plain(DamageDefOf.Burn, 2f, vex, legs[1], launcher));
            BattleLogEntry_RangedImpact entry = new BattleLogEntry_RangedImpact(vex, fay, fay, launcher, launcher.Verbs[0].defaultProjectile, null);
            Find.BattleLog.Add(entry);
            result.AssociateWithLog(entry);
            Hediff_Injury logged = fay.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == legs[1]);
            string sentence = logged != null ? Strip(logged.combatLogText) : null;
            if (!Check(logged != null && !sentence.NullOrEmpty(), "a logged burn on Fay's other leg has the game's sentence", logged != null ? Describe(logged) : "no burn"))
            {
                return;
            }
            WoundCauses.Remove(logged);
            logged.combatLogEntry = null;
            token = ActionContexts.Push(WoundContext.Heat, fay);
            try
            {
                fay.TakeDamage(Plain(DamageDefOf.Burn, 1f, null, legs[1]));
            }
            finally
            {
                ActionContexts.PopTo(token);
            }
            tip = Tip(logged, fay);
            Check(Cause(logged)?.Evidence == Evidence.BeforeMod && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence)
                && tip.Contains("Further damage: extreme heat"), "a burn from the heat merges into it, and the game's sentence is still its cause", tip);
        }

        /// <summary>
        /// Anomaly: a metalhorror's emergence wounds its host with no attacker. During the surgical inspection that found
        /// it, its wounds are the emergence's, and the inspection's own incision is the operation's (DESIGN.md, section
        /// 4.6). Nothing tells of the infection itself.
        /// </summary>
        private void EmergenceChecks(Map map, Pawn doctor)
        {
            RecipeDef inspection = DefDatabase<RecipeDef>.GetNamedSilentFail("SurgicalInspection");
            if (!ModsConfig.AnomalyActive || inspection == null)
            {
                testChecks.Skip("the emergence checks", "they need Anomaly");
                return;
            }
            string doctorName = ((NameTriple)doctor.Name).Nick;
            Pawn gus = MakeColonist("Gus", map);
            Hediff_MetalhorrorImplant implant = Infect(gus);
            if (!Check(implant != null && Cause(implant) == null, "Gus carries a metalhorror, which has no cause"))
            {
                return;
            }
            // Found already, so the inspection makes it emerge.
            implant.SetVisible();
            List<Hediff> before = gus.health.hediffSet.hediffs.ToList();
            Operate(gus, doctor, inspection, null, null);
            List<Hediff> added = gus.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
            // The parts lost with another, as the tongue with a jaw the incision takes off, record nothing. One taken off
            // first keeps its record.
            bool First(Hediff h) => Cause(h) is WoundCause c && (c.Context == WoundContext.Emergence || c.damageDef == DamageDefOf.SurgicalCut.defName);
            List<Hediff> under = UnderLostParts(gus, added);
            added = added.Except(under).ToList();
            // The inspection's incision is a cut too, from its own kind of damage.
            List<Hediff> emerged = added.Where(h => Cause(h)?.damageDef != DamageDefOf.SurgicalCut.defName).ToList();
            Hediff incision = added.FirstOrDefault(h => Cause(h)?.damageDef == DamageDefOf.SurgicalCut.defName);
            Check(implant.Emerging && emerged.Count > 0 && emerged.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Contextual
                    && c.Context == WoundContext.Emergence && c.Operation == inspection.label && c.Doctor == null && c.Attacker == null)
                    && under.All(h => Cause(h) == null || First(h)),
                "the metalhorror emerges during Gus's surgical inspection, and its wounds are the emergence's, not " + doctorName
                + "'s; the parts lost with one taken off record nothing", string.Join("; ", added.Concat(under).Select(Describe)));
            string tip = emerged.Count > 0 ? Tip(emerged[0], gus) : "";
            Check(tip.Contains("Cause: a metalhorror emerged during " + inspection.label) && !tip.Contains(doctorName) && HasTimeSince(tip),
                "their tooltip says a metalhorror emerged during the inspection, dated, and doesn't name " + doctorName, tip);
            Sample("a wound from a metalhorror's emergence during an inspection", tip);
            CheckOperationLanguage(emerged.FirstOrDefault(), inspection, null);
            tip = incision != null ? Tip(incision, gus) : "no incision";
            Check(Cause(incision) is WoundCause ic && ic.Context == WoundContext.Operation && ic.Doctor == doctorName
                && tip.Contains("Cause: operation by " + doctorName + ": " + inspection.label), "the inspection's own incision is still " + doctorName + "'s operation", tip);
            // Not saved: a metalhorror would burst out of Gus once the game runs.
            gus.health.RemoveHediff(implant);

            // An emergence outside an operation.
            Pawn hal = MakeColonist("Hal", map);
            implant = Infect(hal);
            if (!Check(implant != null, "Hal carries a metalhorror"))
            {
                return;
            }
            before = hal.health.hediffSet.hediffs.ToList();
            implant.Emerge("test");
            emerged = hal.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
            under = UnderLostParts(hal, emerged);
            emerged = emerged.Except(under).ToList();
            tip = emerged.Count > 0 ? Tip(emerged[0], hal) : "";
            Check(emerged.Count > 0 && emerged.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Emergence && c.Operation == null)
                && under.All(h => Cause(h) == null || First(h)) && tip.Contains("Cause: a metalhorror emerged") && !tip.Contains("emerged during"),
                "outside an operation, Hal's wounds say only that a metalhorror emerged; the parts lost with one taken off record nothing", tip);
            Sample("a wound from a metalhorror's emergence", tip);
            hal.health.RemoveHediff(implant);
            Check(ActionContexts.Depth == 0, "no action frame is left open after the emergences");
        }

        private static Hediff_MetalhorrorImplant Infect(Pawn pawn)
        {
            MetalhorrorUtility.Infect(pawn);
            return pawn.health.hediffSet.GetFirstHediff<Hediff_MetalhorrorImplant>();
        }

        /// <summary>
        /// Biotech: a raider who can't die otherwise loses his brain as he is downed, if the game rolls his death. The
        /// missing brain's cause is the downing, and what downed him; a part shot off is still the shot's.
        /// </summary>
        private void DownedChecks(Map map, Faction enemy, Pawn zed, ThingDef rifle)
        {
            if (!ModsConfig.BiotechActive || GeneDefOf.Deathless == null)
            {
                testChecks.Skip("the downed checks", "they need Biotech");
                return;
            }
            if (WithCombatExtended)
            {
                Log.Message(P + "NOTE Combat Extended leaves the game no chance of a death on being downed, so nobody loses a brain to it");
                return;
            }
            Pawn rook = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(enemy), enemy, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, forceNoGear: true));
            rook.Name = new NameTriple("Rook", "Rook", LastName);
            rook.health.Reset();
            GenSpawn.Spawn(rook, CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
            rook.genes.AddGene(GeneDefOf.Deathless, xenogene: true);
            rook.health.overrideDeathOnDownedChance = 1f;
            List<BodyPartRecord> legs = rook.RaceProps.body.AllParts.Where(p => p.def.defName == "Leg").ToList();
            foreach (BodyPartRecord leg in legs)
            {
                if (rook.Downed || rook.Dead)
                {
                    break;
                }
                float damage = PastHealth(rook, leg);
                DamageInfo shot = new DamageInfo(DamageDefOf.Bullet, damage, 2f, -1f, zed, leg, rifle, weaponQuality: QualityCategory.Good);
                shot.SetAllowDamagePropagation(false);
                rook.TakeDamage(shot);
            }
            BodyPartRecord brain = rook.RaceProps.body.AllParts.First(p => p.def.tags.Contains(BodyPartTagDefOf.ConsciousnessSource));
            Hediff_MissingPart lost = MissingPart(rook, brain);
            WoundCause cause = Cause(lost);
            Check(lost != null && cause != null && cause.Evidence == Evidence.Contextual && cause.Context == WoundContext.Downed && cause.Attacker == "Zed"
                && cause.WeaponDef == rifle.defName && cause.quality == (int)QualityCategory.Good,
                "Zed downs Rook, a deathless raider, and the game destroys his brain: the cause is the downing, by Zed",
                "dead: " + rook.Dead + "; " + string.Join("; ", rook.health.hediffSet.hediffs.Where(OldWounds.Capture.Eligible).Select(Describe)));
            string tip = lost != null ? Tip(lost, rook) : "";
            string good = Strip(QualityCategory.Good.GetLabel());
            Check(tip.Contains("Cause: " + brain.Label + " destroyed when Rook was downed") && tip.Contains("Downed by: Zed (")
                && tip.Contains("), with " + rifle.label + " (" + good + ")") && HasTimeSince(tip), "its tooltip says so, then \"Downed by: Zed\", with the rifle, dated", tip);
            Sample("a brain destroyed as its deathless owner was downed", tip);
            Hediff_MissingPart legLost = MissingPart(rook, legs[0]);
            Check(Cause(legLost) is WoundCause lc && lc.Evidence == Evidence.Observed && lc.Attacker == "Zed",
                "the leg Zed shot off is still his hit", legLost != null ? Describe(legLost) : "no missing leg");
            Check(ActionContexts.Depth == 0, "no action frame is left open after the downing");
        }

        /// <summary>
        /// A part another mod removes while the game checks whether a pawn is downed, as a test patch does here: only the
        /// brain is lost as a pawn is downed, so the arm is the hit it came with, Zed's.
        /// </summary>
        private void ArmInDowningCheck(Map map, Pawn zed)
        {
            Pawn gil = MakeColonist("Gil", map);
            BodyPartRecord arm = PartNamed(gil, "Arm");
            Harmony harmony = new Harmony("owtest.arm");
            System.Reflection.MethodInfo original = AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.CheckForStateChange));
            armTarget = gil;
            armPart = arm;
            armDamage = Plain(DamageDefOf.Cut, 5f, zed, arm);
            try
            {
                harmony.Patch(original, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(RemoveArm))));
                gil.health.CheckForStateChange(null, null);
            }
            finally
            {
                harmony.Unpatch(original, HarmonyPatchType.Postfix, harmony.Id);
                armTarget = null;
            }
            Hediff_MissingPart lost = MissingPart(gil, arm);
            WoundCause cause = Cause(lost);
            string tip = lost != null ? Tip(lost, gil) : "";
            Check(lost != null && !gil.Downed && cause != null && cause.Evidence == Evidence.Observed && cause.Context == WoundContext.None
                && cause.Attacker == "Zed" && !tip.Contains("destroyed when") && !tip.Contains("Downed by"),
                "an arm another mod removes while the game checks whether Gil is downed is Zed's cut, not lost as he was downed",
                lost != null ? Describe(lost) + "\n" + tip : "no missing arm");
            Check(ActionContexts.Depth == 0, "no action frame is left open after the arm");
        }

        /// <summary>
        /// A condition that isn't a wound gets no cause of its own, only the game's sentence where it wrote one, kept once
        /// the log drops it, and how long the game has had it: a psychic shock from a psychic shock lance, as the game
        /// adds it. One with no sentence, as sand in the eyes added directly, gets nothing.
        /// </summary>
        private void OtherConditionChecks(Map map, Pawn zed)
        {
            Pawn ivy = MakeColonist("Ivy", map);
            ThingWithComps lance = (ThingWithComps)ThingMaker.MakeThing(ThingDef.Named("Apparel_PsychicShockLance"));
            lance.GetComp<CompTargetEffect_PsychicShock>().DoEffectOn(zed, ivy);
            Hediff shock = ivy.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicShock);
            string sentence = shock != null ? Strip(shock.combatLogText) : null;
            if (!Check(shock != null && shock.Visible && !sentence.NullOrEmpty(), "a psychic shock lance gives Ivy a psychic shock with the game's sentence",
                    shock != null ? Describe(shock) : "no psychic shock"))
            {
                return;
            }
            string tip = Tip(shock, ivy);
            Check(CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence) && OnRecordShown(tip) && Cause(shock) == null,
                "Ivy's psychic shock shows the game's sentence once while the log has it, and how long she has had it, with no cause of its own", tip);
            // As the log drops the entry.
            shock.combatLogEntry = null;
            tip = Tip(shock, ivy);
            Check(CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence) && OnRecordShown(tip),
                "Ivy's psychic shock still shows the game's sentence once the log drops it", tip);
            Sample("a psychic shock from a psychic shock lance, the log entry gone", tip);
            Hediff sand = ivy.health.AddHediff(HediffDef.Named("SandInEyes"), ivy.RaceProps.body.corePart);
            string sandTip = sand != null ? Tip(sand, ivy) : "";
            Check(sand != null && sand.Visible && !sandTip.Contains("Cause:") && !sandTip.Contains("On record for") && Cause(sand) == null,
                "sand in Ivy's eyes with no sentence gets nothing from Old Wounds", sand != null ? Describe(sand) + "\n" + sandTip : "no sand");
            // A sentence of spaces only, and one changed within the tick.
            shock.combatLogText = "   ";
            tip = Tip(shock, ivy);
            Check(NothingShown(tip), "a psychic shock whose sentence is only spaces gets nothing from Old Wounds", tip);
            shock.combatLogText = "Zed changed the sentence.";
            tip = Tip(shock, ivy);
            Check(CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed changed the sentence."), "a sentence changed within the tick shows at once", tip);
            HiddenConditionChecks(ivy);
            HiddenWoundChecks(ivy, zed);
            WithheldTooltipChecks(ivy, zed, shock);
            if (ModsConfig.OdysseyActive)
            {
                QuillChecks(map, ivy);
            }
            else
            {
                testChecks.Skip("the porcupine quill checks", "they need Odyssey");
            }
            Check(ActionContexts.Depth == 0, "no action frame is left open after Ivy's conditions");
        }

        /// <summary>
        /// Claws whose hit deals a second hit of its own inside the first, at <see cref="At"/>, that names no one, as Alpha
        /// Animals' claws do on an insect or a mechanoid.
        /// </summary>
        private sealed class SecondHitWorker : DamageWorker_AddInjury
        {
            internal static BodyPartRecord At;

            protected override void ApplySpecialEffectsToPart(Pawn pawn, float totalDamage, DamageInfo dinfo, DamageResult result)
            {
                base.ApplySpecialEffectsToPart(pawn, totalDamage, dinfo, result);
                pawn.TakeDamage(Plain(DamageDefOf.Cut, 5f, null, At));
            }
        }

        /// <summary>
        /// A second hit that names no one, dealt to the pawn inside Zed's hit, as another mod's damage can deal it, is
        /// Zed's; inside a hit that names no one either, and after Zed's, such a cut is not recorded. The claws are the
        /// game's cut with the worker above, the test's own; a wound saves no damage def, and its cause only the name.
        /// Each hit on a part of its own, so that none merges into another.
        /// </summary>
        private Pawn SecondHitChecks(Map map, Pawn zed, out Tale wounded)
        {
            Pawn yul = MakeColonist("Yul", map);
            DamageDef claws = (DamageDef)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(DamageDefOf.Cut, null);
            claws.defName = "OWTest_SecondHitClaws";
            claws.label = "test claws";
            claws.workerClass = typeof(SecondHitWorker);
            AccessTools.Field(typeof(DamageDef), "workerInt").SetValue(claws, null);
            BodyPartRecord torso = yul.RaceProps.body.corePart;
            BodyPartRecord leg = PartNamed(yul, "Leg");
            try
            {
                SecondHitWorker.At = leg;
                List<Hediff> before = yul.health.hediffSet.hediffs.ToList();
                DamageInfo hit = new DamageInfo(claws, 3f, 0f, -1f, zed, torso);
                hit.SetIgnoreArmor(ignoreArmor: true);
                yul.TakeDamage(hit);
                Hediff second = yul.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && OldWounds.Capture.Eligible(h) && h.Part == leg);
                string tip = second != null ? Tip(second, yul) : "";
                Check(second != null && Cause(second) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Zed"
                    && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed"),
                    "Zed's claws deal Yul a second hit, which names no one, inside the first: the cut it leaves is Zed's",
                    (second != null ? Describe(second) + "\n" + tip : "no cut on the leg: " + Parts(yul, leg)));
                Sample("a second hit, which names no one, dealt inside Zed's", tip);

                // A wild animal's, named by what it is: the article is the language's, "an elephant".
                Pawn elephant = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named("Elephant"), null, forceGenerateNewPawn: true));
                float ignoreChance = TaleDefOf.Wounded.ignoreChance;
                try
                {
                    BodyPartRecord otherLeg = yul.RaceProps.body.AllParts.Last(p => p.def.defName == "Leg");
                    SecondHitWorker.At = otherLeg;
                    before = yul.health.hediffSet.hediffs.ToList();
                    DamageInfo wild = new DamageInfo(claws, 3f, 0f, -1f, elephant, yul.RaceProps.body.AllParts.Last(p => p.def.defName == "Arm"));
                    wild.SetIgnoreArmor(ignoreArmor: true);
                    TaleDefOf.Wounded.ignoreChance = 0f;
                    yul.TakeDamage(wild);
                    second = yul.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && OldWounds.Capture.Eligible(h) && h.Part == otherLeg);
                    tip = second != null ? Tip(second, yul) : "";
                    Check(elephant.Name == null && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: an elephant"),
                        "a wild elephant's claws deal Yul a second hit too, and it reads \"Cause: an elephant\"",
                        (second != null ? Describe(second) + "\n" + tip : "no cut on the other leg: " + Parts(yul, otherLeg)));
                }
                finally
                {
                    TaleDefOf.Wounded.ignoreChance = ignoreChance;
                    // Yul's Wounded tale refers to this attacker even though the elephant never spawned on the map.
                    Find.WorldPawns.PassToWorld(elephant, PawnDiscardDecideMode.KeepForever);
                }
                wounded = Find.TaleManager.AllTalesListForReading.FirstOrDefault(t =>
                    t.def == TaleDefOf.Wounded && t.DominantPawn == yul && t.Concerns(elephant));
                Check(wounded != null && Find.WorldPawns.Contains(elephant) && Find.WorldPawns.ForcefullyKeptPawns.Contains(elephant),
                    "the world keeps the wild elephant named in Yul's Wounded tale after the second hit", elephant.ThingID);

                before = yul.health.hediffSet.hediffs.ToList();
                SecondHitWorker.At = PartNamed(yul, "Neck");
                DamageInfo anonymous = new DamageInfo(claws, 3f, 0f, -1f, null, PartNamed(yul, "Arm"));
                anonymous.SetIgnoreArmor(ignoreArmor: true);
                yul.TakeDamage(anonymous);
                List<Hediff> unnamed = yul.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                Check(unnamed.Count >= 2 && unnamed.All(h => Cause(h)?.Evidence == Evidence.Unrecorded),
                    "inside claws that name no one, the second hit isn't recorded either", string.Join("; ", unnamed.Select(Describe)));

                before = yul.health.hediffSet.hediffs.ToList();
                yul.TakeDamage(Plain(DamageDefOf.Cut, 4f, null, PartNamed(yul, "Jaw")));
                List<Hediff> after = yul.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
                Check(after.Count == 1 && Cause(after[0])?.Evidence == Evidence.Unrecorded && ActionContexts.Depth == 0,
                    "after Zed's hit, a cut on Yul that names no one isn't Zed's, and no frame is left open", string.Join("; ", after.Select(Describe)));
                return elephant;
            }
            finally
            {
                SecondHitWorker.At = null;
            }
        }

        /// <summary>
        /// An injury of a kind the game doesn't count as bad, as the one another mod puts on a part growing back, which no
        /// one dealt, is no wound: it gets nothing, even added with Zed's damage. The def is the test's own, so the injury
        /// is removed before the game is saved.
        /// </summary>
        private void NotBadCheck(Map map, Pawn zed)
        {
            Pawn nell = MakeColonist("Nell", map);
            HediffDef growingDef = new HediffDef
            {
                defName = "OWTest_Regrowing",
                label = "regrowing",
                hediffClass = typeof(Hediff_Injury),
                injuryProps = DamageDefOf.Cut.hediff.injuryProps,
                isBad = false,
                maxSeverity = 10f,
            };
            BodyPartRecord arm = PartNamed(nell, "Arm");
            Hediff growing = HediffMaker.MakeHediff(growingDef, nell, arm);
            growing.Severity = 2f;
            try
            {
                nell.health.AddHediff(growing, arm, new DamageInfo(DamageDefOf.Cut, 2f, 0f, -1f, zed, arm));
                string tip = Tip(growing, nell);
                Check(nell.health.hediffSet.hediffs.Contains(growing) && !OldWounds.Capture.Eligible(growing) && Cause(growing) == null
                    && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                    "an injury the game doesn't count as bad, as on a part growing back, gets nothing from Old Wounds, even added with Zed's damage",
                    Describe(growing) + "\n" + tip);
            }
            finally
            {
                if (nell.health.hediffSet.hediffs.Contains(growing))
                {
                    nell.health.RemoveHediff(growing);
                }
            }
        }

        /// <summary>
        /// A condition of a def that can be hidden, as another mod's hidden infection, gets nothing, before and after it
        /// shows: its sentence may name a source the player never saw. The def is the test's own, so the condition is
        /// removed before the game is saved.
        /// </summary>
        private void HiddenConditionChecks(Pawn ivy)
        {
            HediffDef secretDef = new HediffDef
            {
                defName = "OWTest_Secret",
                label = "secret condition",
                hediffClass = typeof(HediffWithComps),
                initialSeverity = 0.1f,
                maxSeverity = 1f,
                stages = new List<HediffStage> { new HediffStage { becomeVisible = false }, new HediffStage { minSeverity = 0.5f } },
            };
            Hediff secret = HediffMaker.MakeHediff(secretDef, ivy);
            ivy.health.AddHediff(secret);
            try
            {
                secret.combatLogText = "Ivy caught it from a secret person.";
                string tip = Tip(secret, ivy);
                Check(!secret.Visible && NothingShown(tip), "a hidden condition with a sentence gets nothing from Old Wounds", tip);
                secret.Severity = 0.6f;
                tip = Tip(secret, ivy);
                Check(secret.Visible && NothingShown(tip) && Cause(secret) == null,
                    "a condition that was hidden when its sentence was written gets nothing once it shows", tip);
            }
            finally
            {
                ivy.health.RemoveHediff(secret);
            }
        }

        /// <summary>
        /// A wound of a def that can be hidden, as another mod's, added hidden with a sentence, which shows once it does
        /// with its hidden marker lost, as when the colony was saved without Old Wounds: neither its sentence nor its time
        /// on record, also once a hit merges into it; that hit is still shown. An ordinary wound in the same state, the
        /// control, shows both. The defs and wounds are the test's own, removed before the game is saved.
        /// </summary>
        private void HiddenWoundChecks(Pawn ivy, Pawn zed)
        {
            HediffDef burn = DamageDefOf.Burn.hediff;
            HediffDef shyDef = new HediffDef
            {
                defName = "OWTest_ShyBurn",
                label = "shy burn",
                hediffClass = typeof(Hediff_Injury),
                injuryProps = burn.injuryProps,
                initialSeverity = 0.1f,
                maxSeverity = 10f,
                stages = new List<HediffStage> { new HediffStage { becomeVisible = false }, new HediffStage { minSeverity = 0.5f } },
            };
            BodyPartRecord leg = PartNamed(ivy, "Leg");
            BodyPartRecord arm = PartNamed(ivy, "Arm");
            int added = System.Math.Max(1, Find.TickManager.TicksGame - GenDate.TicksPerDay);
            Hediff shy = HediffMaker.MakeHediff(shyDef, ivy, leg);
            shy.Severity = 0.1f;
            Hediff plain = HediffMaker.MakeHediff(burn, ivy, arm);
            plain.Severity = 1f;
            try
            {
                ivy.health.AddHediff(shy, leg);
                ivy.health.AddHediff(plain, arm);
                Check(!shy.Visible && Cause(shy)?.Evidence == Evidence.Hidden, "a shy burn added hidden gets a hidden marker", Describe(shy));
                foreach (Hediff h in new[] { shy, plain })
                {
                    // As in a colony saved without Old Wounds: the game's sentence and when it added the wound, no cause.
                    h.combatLogText = "Ivy was burned by a secret person.";
                    h.tickAdded = added;
                    OldWounds.WoundCauses.Remove(h);
                }
                shy.Severity = 0.6f;
                string tip = Tip(shy, ivy);
                string plainTip = Tip(plain, ivy);
                // With "Who shot my leg off?", that mod gives the sentence and how long ago, whatever Old Wounds withholds.
                Check(shy.Visible && (WhoShotLoaded ? NothingShown(tip) : !tip.Contains("secret person") && !tip.Contains("On record for") && tip.Contains("Cause: not recorded")),
                    WhoShotLoaded ? "shown with its hidden marker lost, a wound of a kind that can be hidden has Who shot my leg off?'s cause line, and nothing of Old Wounds'"
                        : "shown with its hidden marker lost, a wound of a kind that can be hidden has neither its sentence nor its time on record", tip);
                Check(CountOf(plainTip, "Cause:") == 1 && plainTip.Contains("Cause: Ivy was burned by a secret person.") && OnRecordShown(plainTip),
                    "an ordinary wound in the same state shows both", plainTip);
                Hediff more = HediffMaker.MakeHediff(shyDef, ivy, leg);
                more.Severity = 0.6f;
                ivy.health.AddHediff(more, leg, new DamageInfo(DamageDefOf.Burn, 1f, 0f, -1f, zed, leg));
                tip = Tip(shy, ivy);
                Check(Cause(shy) is WoundCause sc && sc.Evidence == Evidence.BeforeMod && sc.Merges == 1 && sc.Last?.Attacker == "Zed"
                    && CountOf(tip, "secret person") == (WhoShotLoaded ? 1 : 0) && !tip.Contains("On record for") && tip.Contains("Further damage: Zed"),
                    WhoShotLoaded ? "with Zed's burn merged into it, it shows Zed's, and Old Wounds still gives neither"
                        : "with Zed's burn merged into it, it still has neither, and shows Zed's", Describe(shy) + "\n" + tip);
            }
            finally
            {
                ivy.health.RemoveHediff(shy);
                ivy.health.RemoveHediff(plain);
            }
        }

        private static Hediff withheld;
        private static string withheldText;

        /// <summary>
        /// A tooltip another mod's prefix replaces, as a mod that masks a condition, or empties, is left as it is: Harmony
        /// runs Old Wounds' postfix even when a prefix skips the game's method.
        /// </summary>
        private void WithheldTooltipChecks(Pawn ivy, Pawn zed, Hediff shock)
        {
            BodyPartRecord leg = PartNamed(ivy, "Leg");
            ivy.TakeDamage(Plain(DamageDefOf.Cut, 3f, zed, leg));
            Hediff cut = ivy.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == leg && Cause(h)?.Attacker == "Zed");
            if (!Check(cut != null, "Zed's cut on Ivy's leg has a cause", "no cut"))
            {
                return;
            }
            Harmony harmony = new Harmony("owtest.withhold");
            System.Reflection.MethodInfo original = AccessTools.Method(typeof(Hediff), nameof(Hediff.GetTooltip));
            try
            {
                harmony.Patch(original, prefix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(Withhold))));
                foreach ((Hediff hediff, string what) in new[] { (cut, "Zed's cut"), (shock, "the psychic shock") })
                {
                    withheld = hediff;
                    withheldText = "Condition withheld";
                    string tip = hediff.GetTooltip(ivy, false);
                    Check(tip == "Condition withheld", "a tooltip another mod's prefix replaced on " + what + " is left as that mod made it", tip);
                    withheldText = "";
                    tip = hediff.GetTooltip(ivy, false);
                    Check(tip == "", "a tooltip another mod's prefix emptied on " + what + " stays empty", tip);
                }
            }
            finally
            {
                harmony.Unpatch(original, HarmonyPatchType.Prefix, harmony.Id);
                withheld = null;
            }
            string after = Tip(cut, ivy);
            Check(CountOf(after, "Cause:") == 1 && after.Contains("Cause: Zed (") && after.Contains("just now"),
                "Zed's cut shows its cause and date again once the prefix is gone", after);
        }

        /// <summary>The test prefix: replaces the chosen condition's tooltip and skips the game's method, as another mod could.</summary>
        private static bool Withhold(Hediff __instance, ref string __result)
        {
            if (__instance != withheld)
            {
                return true;
            }
            __result = withheldText;
            return false;
        }

        /// <summary>
        /// Odyssey's porcupine quills, which are wounds with a cause. One from a porcupine's scratch is the porcupine's,
        /// with the melee hit's sentence, as the game's melee attack writes it, kept once the log drops it. One the
        /// porcupine's defense leaves in Jun as she hits it has no sentence and no damage: it is the defense's, and more
        /// join it, counted as quills. Jun, as a second quill on a part merges into the first. A porcupine the player can't
        /// see leaves one that names no animal (QuillUnseenCheck), and quills another mod adds there are not the
        /// defense's (QuillOtherModChecks).
        /// </summary>
        private void QuillChecks(Map map, Pawn ivy)
        {
            Pawn porcupine = PawnGenerator.GeneratePawn(PawnKindDef.Named("Porcupine"));
            GenSpawn.Spawn(porcupine, CellFinder.RandomClosewalkCellNear(ivy.Position, map, 3), map);
            try
            {
                BodyPartRecord leg = PartNamed(ivy, "Leg");
                ManeuverDef scratch = DefDatabase<ManeuverDef>.AllDefs.First(m => m.requiredCapacity?.defName == "PorcupineScratch");
                BattleLogEntry_MeleeCombat entry = new BattleLogEntry_MeleeCombat(scratch.combatLogRulesHit, true, porcupine, ivy,
                    ImplementOwnerTypeDefOf.Bodypart, "left claw", null, null, scratch.logEntryDef);
                Find.BattleLog.Add(entry);
                DamageInfo scratched = new DamageInfo(DefDatabase<DamageDef>.GetNamed("PorcupineScratch"), 2f, 0f, -1f, porcupine, leg);
                scratched.SetIgnoreArmor(ignoreArmor: true);
                DamageWorker.DamageResult result = ivy.TakeDamage(scratched);
                result.AssociateWithLog(entry);
                Hediff quill = result.hediffs?.FirstOrDefault(h => h.def == HediffDefOf.PorcupineQuill);
                string sentence = quill != null ? Strip(quill.combatLogText) : null;
                if (Check(quill != null && quill.Visible && !sentence.NullOrEmpty(), "a porcupine's scratch leaves a quill in Ivy's leg with the game's sentence",
                        quill != null ? Describe(quill) : "no quill"))
                {
                    quill.combatLogEntry = null;
                    string tip = Tip(quill, ivy);
                    Check(CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence) && !tip.Contains("On record for")
                        && HasOneTimeSince(tip)
                        && Cause(quill) is WoundCause qc && qc.Evidence == Evidence.Observed && qc.Attacker.IndexOf("porcupine", StringComparison.OrdinalIgnoreCase) >= 0,
                        "the quill from the scratch is the porcupine's, dated, and still shows the game's sentence once the log drops it",
                        Describe(quill) + "\n" + tip);
                    Sample("a porcupine quill from a scratch, the log entry gone", tip);
                }
                Pawn jun = MakeColonist("Jun", map);
                List<Hediff> before = jun.health.hediffSet.hediffs.ToList();
                HitPorcupine(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, jun));
                List<Hediff> added = jun.health.hediffSet.hediffs.Where(h => !before.Contains(h)).ToList();
                Hediff defense = added.FirstOrDefault(h => h.def == HediffDefOf.PorcupineQuill);
                string defenseTip = defense != null ? Tip(defense, jun) : "";
                string defended = "injured by a " + porcupine.def.label + "'s defensive quills";
                // A cut, as a blunt hit may stun, which the game deals as a second hit from the same attacker: a second quill.
                Check(defense != null && added.Count == 1 && Cause(defense)?.Merges == 0 && defense.Visible && defense.combatLogText.NullOrEmpty()
                    && Cause(defense) is WoundCause dc && dc.Evidence == Evidence.Contextual && dc.Context == WoundContext.PorcupineDefense
                    && dc.WeaponDef == porcupine.def.defName && !dc.Unseen && CountOf(defenseTip, "Cause:") == 1 && defenseTip.Contains("Cause: " + defended)
                    && HasTimeSince(defenseTip) && defenseTip.Contains("at " + map.Parent.LabelCap) && !defenseTip.Contains("On record for"),
                    "a quill the porcupine's defense leaves in Jun is the defense's, dated and placed", defense != null ? Describe(defense) + "\n" + defenseTip : "no quill");
                Sample("a porcupine quill from its defense", defenseTip);
                Check(!Log.Messages.Any(m => m.text.StartsWith("[Old Wounds] No cause recorded for " + HediffDefOf.PorcupineQuill.defName, StringComparison.Ordinal)),
                    "no quill is logged as a wound without a cause");
                HitPorcupine(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, jun));
                defenseTip = defense != null ? Tip(defense, jun) : "";
                Check(defense != null && jun.health.hediffSet.hediffs.Count(h => h.def == HediffDefOf.PorcupineQuill) == 1 && Cause(defense)?.Merges == 1
                    && defenseTip.Contains("Another quill since: " + defended) && !defenseTip.Contains("Made worse"),
                    "a second quill from the defense joins Jun's first, and the tooltip counts it as another quill, not as worse", defenseTip);
                HitPorcupine(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, jun));
                defenseTip = defense != null ? Tip(defense, jun) : "";
                Check(Cause(defense)?.Merges == 2 && defenseTip.Contains("2 more quills since, the last: " + defended),
                    "a third makes two more quills since the first", defenseTip);
                Sample("a porcupine quill from its defense, with two more since", defenseTip);
                QuillBeforeModCheck(map, porcupine, defended);
                QuillUnseenCheck(map);
                QuillOtherModChecks(map, porcupine, ivy, defended);
            }
            finally
            {
                porcupine.Destroy();
            }
        }

        /// <summary>
        /// The porcupine takes this damage, unhurt until then: the checks hit one porcupine many times, which can kill one the game
        /// made with a bad wound already, and the game ignores a hit on a dead one, whose defense then leaves no quill.
        /// </summary>
        private static void HitPorcupine(Pawn porcupine, DamageInfo dinfo)
        {
            porcupine.health.Reset();
            porcupine.TakeDamage(dinfo);
        }

        private static Pawn armTarget;
        private static BodyPartRecord armPart;
        private static DamageInfo armDamage;

        /// <summary>The test patch: removes the arm once, from inside the game's check, as another mod could.</summary>
        private static void RemoveArm(Pawn ___pawn)
        {
            if (___pawn == null || ___pawn != armTarget)
            {
                return;
            }
            armTarget = null;
            ___pawn.health.AddHediff(HediffDefOf.MissingBodyPart, armPart, armDamage);
        }

        private void UnseenChecks(Faction enemy, Pawn victim)
        {
            HediffDef invisibility = DefDatabase<HediffDef>.GetNamedSilentFail("HoraxianInvisibility");
            if (!ModsConfig.AnomalyActive || invisibility == null)
            {
                testChecks.Skip("the unseen attacker checks", "they need Anomaly");
                return;
            }
            Pawn ghost = MakeAttacker("Ghost", enemy);
            ghost.health.AddHediff(invisibility);
            // Faded out long ago, so the player can't see it now.
            ghost.mindState.lastBecameVisibleTick = -999999;
            ghost.mindState.lastBecameInvisibleTick = Find.TickManager.TicksGame - 100000;
            if (!Check(ghost.IsHiddenFromPlayer(), "an attacker with Horaxian invisibility is hidden from the player"))
            {
                return;
            }
            BodyPartRecord leg = PartNamed(victim, "Leg");
            List<Hediff> before = victim.health.hediffSet.hediffs.ToList();
            victim.TakeDamage(Plain(DamageDefOf.Cut, 3f, ghost, leg));
            Hediff cut = victim.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
            WoundCause cause = Cause(cut);
            Check(cause != null && cause.Unseen && cause.Attacker == null && cause.attackerIs == null && cause.attackerFaction == null && cause.WeaponDef == null && cause.bodyWeapon == null,
                "the unseen attacker's cut records nothing about it", cut != null ? Describe(cut) : "no cut");
            string tip = cut != null ? Tip(cut, victim) : "";
            Check(tip.Contains("Cause: an unseen attacker") && !tip.Contains("Ghost") && !tip.Contains(enemy.Name), "its tooltip says only \"an unseen attacker\"", tip);

            int token = ActionContexts.Push(WoundContext.BioferriteExtraction, victim, source: ghost);
            try
            {
                WoundCause extraction = OldWounds.Capture.Record(victim, cut, Plain(DamageDefOf.SurgicalCut, 2f, null, leg), false);
                Check(extraction.Performer == null && extraction.performerIs == null && extraction.sourceId == -1
                    && CauseText.Description(extraction, cut) == "bioferrite extraction",
                    "a hidden worker leaves no identity on the extraction record or in its tooltip");
            }
            finally { ActionContexts.PopTo(token); }
        }

        private void SaveColony(Map map)
        {
            // The game saves its own <c>tickAdded</c>: one after the clock, as a test that put the clock back would leave, keeps a
            // wound's "On record for" line from showing until the clock catches up.
            List<string> ahead = DatedAfterClock(map);
            Check(ahead.Count == 0, "no test wound is dated after the clock the colony is saved at", string.Join("; ", ahead));
            // One of these would grow a part back once the game runs, before or after the load compares the wounds.
            List<string> growing = AllTestPawns(map).Where(p => p.health.hediffSet.HasRegeneration && p.health.hediffSet.hediffs.Any(h => h is Hediff_MissingPart))
                .Select(p => p.LabelShort).ToList();
            Check(growing.Count == 0, "no test pawn with a lost part is saved regenerating", string.Join(", ", growing));
            // A pending blast would lose an attacker whom nothing saves.
            List<string> lost = attackers.Where(p => !p.Destroyed && !p.Spawned && p.ParentHolder == null && !Find.WorldPawns.Contains(p))
                .Select(p => p.LabelShort).ToList();
            Check(lost.Count == 0, "the world still holds every test attacker who will be saved", string.Join(", ", lost));
            Hediff stale = StaleCause(map);
            List<string> expected = Signatures(map);
            File.WriteAllLines(ExpectFile, expected);
            // Saved without this component, so that the loader without the mod can load the colony with no error about
            // a missing class. The game adds the component back when the harness loads the colony.
            List<GameComponent> components = Current.Game.components;
            int index = components.IndexOf(this);
            components.RemoveAt(index);
            try
            {
                GameDataSaveLoader.SaveGame(SaveName);
            }
            finally
            {
                components.Insert(index, this);
            }
            string path = GenFilePaths.FilePathForSavedGame(SaveName);
            if (!Check(File.Exists(path), "the colony is saved"))
            {
                return;
            }
            string text = File.ReadAllText(path);
            MatchCollection nodes = Regex.Matches(text, "<oldWounds>.*?</oldWounds>", RegexOptions.Singleline);
            long bytes = nodes.Sum(m => (long)Encoding.UTF8.GetByteCount(m.Value));
            long fileBytes = new FileInfo(path).Length;
            Log.Message(P + "the save has " + nodes.Count + " oldWounds nodes, " + bytes + " bytes in all, of " + fileBytes + " ("
                + (100.0 * bytes / fileBytes).ToString("0.0") + "%)");
            // Each test wound's own node, found by its load ID: with a cause node where it has a cause, without where not.
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(text);
            Dictionary<string, XmlNode> hediffNodes = doc.SelectNodes("//hediffs/li[loadID]").Cast<XmlNode>().GroupBy(n => n["loadID"].InnerText)
                .ToDictionary(g => g.Key, g => g.First());
            List<string> wrong = expected.Where(line =>
            {
                string loadID = line.Split('|')[3];
                bool hasCause = !line.EndsWith("|none", StringComparison.Ordinal);
                return !hediffNodes.TryGetValue(loadID, out XmlNode node) || (node["oldWounds"] != null) != hasCause;
            }).ToList();
            Check(expected.Count > 0 && wrong.Count == 0, "each test wound's node in the save has a cause where the wound has one, and none where not",
                string.Join("; ", wrong));
            Check(stale != null && hediffNodes.TryGetValue(stale.loadID.ToString(), out XmlNode staleNode) && staleNode["oldWounds"] != null,
                "Sal's bad back is saved with the cause it was given, as an earlier build could have saved one", stale != null ? Describe(stale) : "no bad back");
            Check(!text.Contains("Class=\"OWTest."), "the save names no class of the harness");
            List<int> notGone = goneLoadIDs.Where(id => hediffNodes.ContainsKey(id.ToString())).ToList();
            Check(goneLoadIDs.Count > 0 && notGone.Count == 0, "the " + goneLoadIDs.Count + " healed and cured wounds have no node in the save",
                string.Join(", ", notGone));
        }

        /// <summary>
        /// Sal's bad back, with a cause, as a build before this one could have recorded and saved for a condition that
        /// gets none now: an injury of a kind the game doesn't count as bad, as on a part growing back. The game has no
        /// such injury, and the save can't name a def the tests made, so a bad back, which gets no cause either, stands
        /// in. The load must drop it. Null if the check fails.
        /// </summary>
        private Hediff StaleCause(Map map)
        {
            Pawn sal = MakeColonist("Sal", map);
            Hediff back = sal.health.AddHediff(HediffDef.Named("BadBack"), PartNamed(sal, "Spine"));
            WoundCause cause = AllTestPawns(map).SelectMany(p => p.health.hediffSet.hediffs).Select(Cause).FirstOrDefault(c => c != null);
            if (!Check(back != null && !OldWounds.Capture.Eligible(back) && Cause(back) == null && cause != null,
                "Sal has a bad back, which gets no cause", back != null ? Describe(back) : Parts(sal, sal.RaceProps.body.corePart)))
            {
                return null;
            }
            WoundCauses.Set(back, cause.Copy());
            return back;
        }

        /// <summary>
        /// Lena's quill, from before the mod, which has no cause: more from the porcupine's defense join it, and the tooltip
        /// counts those the mod has seen. And a quill whose animal isn't known says so.
        /// </summary>
        private void QuillBeforeModCheck(Map map, Pawn porcupine, string defended)
        {
            Pawn lena = MakeColonist("Lena", map);
            void Hit() => HitPorcupine(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, lena));
            Hit();
            Hediff quill = lena.health.hediffSet.hediffs.FirstOrDefault(h => h.def == HediffDefOf.PorcupineQuill);
            if (!Check(quill != null, "the porcupine's defense leaves a quill in Lena"))
            {
                return;
            }
            WoundCauses.Remove(quill);
            Hit();
            string tip = Tip(quill, lena);
            Check(Cause(quill) is WoundCause one && one.Evidence == Evidence.BeforeMod && one.Merges == 1 && tip.Contains("Cause: not recorded")
                && tip.Contains("On record for") && tip.Contains("\nAnother quill: " + defended) && !tip.Contains("Further damage"),
                "a quill from the defense joins Lena's, from before the mod, and the tooltip gives it as another quill", tip);
            Hit();
            tip = Tip(quill, lena);
            Check(Cause(quill)?.Merges == 2 && tip.Contains("\n2 more quills recorded, the last: " + defended) && !tip.Contains("Further damage"),
                "a second makes two more quills recorded", tip);
            string unknown = CauseText.Description(new WoundCause { evidence = Evidence.Contextual, context = WoundContext.PorcupineDefense }, null);
            Check(unknown == "injured by an animal's defensive quills", "a quill from an animal whose kind isn't known says only that", unknown);
        }

        /// <summary>
        /// A porcupine the player can't see when it is hit, as a mod's invisible creature with the porcupine's defense
        /// would be: a test condition with the game's invisibility comp hides it, as Anomaly's Horaxian invisibility
        /// does. The quill it leaves in Kai names no animal.
        /// </summary>
        private void QuillUnseenCheck(Map map)
        {
            HediffDef cloakDef = new HediffDef
            {
                defName = "OWTest_Cloak",
                label = "test cloak",
                hediffClass = typeof(HediffWithComps),
                comps = new List<HediffCompProperties> { new HediffCompProperties_Invisibility { visibleToPlayer = false, fadeDurationTicks = 1 } },
            };
            Pawn hidden = PawnGenerator.GeneratePawn(PawnKindDef.Named("Porcupine"));
            Pawn kai = MakeColonist("Kai", map);
            GenSpawn.Spawn(hidden, CellFinder.RandomClosewalkCellNear(kai.Position, map, 3), map);
            try
            {
                hidden.health.AddHediff(cloakDef);
                // Faded out long ago.
                hidden.mindState.lastBecameVisibleTick = -999999;
                hidden.mindState.lastBecameInvisibleTick = Find.TickManager.TicksGame - 100000;
                if (!Check(hidden.IsHiddenFromPlayer(), "a porcupine with the game's invisibility comp is hidden from the player"))
                {
                    return;
                }
                hidden.TakeDamage(new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, kai));
                Hediff quill = kai.health.hediffSet.hediffs.FirstOrDefault(h => h.def == HediffDefOf.PorcupineQuill);
                string tip = quill != null ? Tip(quill, kai) : "";
                Check(Cause(quill) is WoundCause uc && uc.Context == WoundContext.PorcupineDefense && uc.Unseen && uc.WeaponDef == null
                    && tip.Contains("Cause: injured by an unseen animal's defensive quills") && HasTimeSince(tip),
                    "the quill a porcupine the player can't see leaves in Kai names no animal, and is dated",
                    quill != null ? Describe(quill) + "\n" + tip : "no quill");
            }
            finally
            {
                // The game keeps a destroyed animal as a world pawn, which is saved: without the test cloak, which no
                // game could load.
                foreach (Hediff cloak in hidden.health.hediffSet.hediffs.Where(h => h.def == cloakDef).ToList())
                {
                    hidden.health.RemoveHediff(cloak);
                }
                hidden.Destroy();
            }
        }

        private static Pawn otherModTarget;
        private static Action<Pawn> otherModAdds;

        /// <summary>The test patch, as another mod's postfix on the porcupine's defense: what it adds to the pawn hitting it.</summary>
        private static void OtherModQuills(DamageInfo dinfo)
        {
            if (otherModTarget != null && dinfo.Instigator == otherModTarget)
            {
                otherModAdds?.Invoke(otherModTarget);
            }
        }

        /// <summary>The porcupine takes this damage while the test patch adds what <paramref name="adds"/> does to its attacker.</summary>
        private static void WithOtherModQuills(Pawn porcupine, DamageInfo dinfo, Action<Pawn> adds)
        {
            Harmony harmony = new Harmony("owtest.quills");
            System.Reflection.MethodInfo method = AccessTools.Method(typeof(CompPorcupine), nameof(CompPorcupine.PostPostApplyDamage));
            try
            {
                harmony.Patch(method, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(OtherModQuills))));
                otherModTarget = (Pawn)dinfo.Instigator;
                otherModAdds = adds;
                HitPorcupine(porcupine, dinfo);
            }
            finally
            {
                otherModTarget = null;
                otherModAdds = null;
                harmony.Unpatch(method, HarmonyPatchType.Postfix, harmony.Id);
            }
        }

        /// <summary>
        /// Quills another mod's postfix adds while the porcupine's defense runs: only the game's own, of its own def with
        /// no damage on the torso, where the game adds one, is the defense's. One with Ivy's damage, merged into it, is
        /// Ivy's; one on an arm, one on a ranged hit, where the game adds none, and one of a def of the mod's own with
        /// the quill's class are not recorded.
        /// </summary>
        private void QuillOtherModChecks(Map map, Pawn porcupine, Pawn ivy, string defended)
        {
            Pawn uma = MakeColonist("Uma", map);
            WithOtherModQuills(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, uma), pawn =>
            {
                pawn.health.AddHediff(HediffDefOf.PorcupineQuill, pawn.RaceProps.body.corePart,
                    new DamageInfo(DamageDefOf.Stab, 1f, 0f, -1f, ivy, pawn.RaceProps.body.corePart));
                pawn.health.AddHediff(HediffDefOf.PorcupineQuill, PartNamed(pawn, "Arm"));
            });
            List<Hediff> quills = uma.health.hediffSet.hediffs.Where(h => h.def == HediffDefOf.PorcupineQuill).ToList();
            Hediff torso = quills.FirstOrDefault(h => h.Part == uma.RaceProps.body.corePart);
            Hediff arm = quills.FirstOrDefault(h => h.Part != uma.RaceProps.body.corePart);
            string ivyName = ((NameTriple)ivy.Name).Nick;
            Check(quills.Count == 2 && Cause(torso) is WoundCause tc && tc.Context == WoundContext.PorcupineDefense && tc.Merges == 1
                && tc.Last?.Evidence == Evidence.Observed && tc.Last.Attacker == ivyName,
                "a quill with Ivy's damage, added in the defense by another mod and merged into its quill in Uma's torso, is Ivy's",
                string.Join("; ", quills.Select(Describe)));
            string tip = arm != null ? Tip(arm, uma) : "";
            Check(Cause(arm) is WoundCause ac && ac.Evidence == Evidence.Unrecorded && !tip.Contains(defended),
                "a quill another mod adds in the defense on Uma's arm is not the defense's", arm != null ? Describe(arm) + "\n" + tip : "no quill on the arm");

            // A ranged hit, for which the game adds no quill: one another mod adds on the torso with no damage isn't the defense's.
            Pawn max = MakeColonist("Max", map);
            WithOtherModQuills(porcupine, new DamageInfo(DamageDefOf.Bullet, 1f, 0f, -1f, max, null, ThingDef.Named("Gun_Revolver")),
                pawn => pawn.health.AddHediff(HediffDefOf.PorcupineQuill, pawn.RaceProps.body.corePart));
            quills = max.health.hediffSet.hediffs.Where(h => h.def == HediffDefOf.PorcupineQuill).ToList();
            Check(quills.Count == 1 && Cause(quills[0]) is WoundCause rc && rc.Evidence == Evidence.Unrecorded,
                "on a ranged hit, a quill another mod adds in Max's torso is not the defense's", string.Join("; ", quills.Select(Describe)));

            // A quill def of another mod's own, with the game's quill class, on the torso with no damage.
            HediffDef modQuill = new HediffDef
            {
                defName = "OWTest_Quill",
                label = "test quill",
                hediffClass = typeof(Hediff_PorcupineQuill),
            };
            Pawn rob = MakeColonist("Rob", map);
            WithOtherModQuills(porcupine, new DamageInfo(DamageDefOf.Cut, 1f, 0f, -1f, rob),
                pawn => pawn.health.AddHediff(modQuill, pawn.RaceProps.body.corePart));
            Hediff own = rob.health.hediffSet.hediffs.FirstOrDefault(h => h.def == HediffDefOf.PorcupineQuill);
            Hediff mod = rob.health.hediffSet.hediffs.FirstOrDefault(h => h.def == modQuill);
            Check(Cause(own)?.Context == WoundContext.PorcupineDefense && Cause(mod) is WoundCause mc && mc.Evidence == Evidence.Unrecorded,
                "in Rob's torso, the game's quill is the defense's and another mod's quill def, of the same class, is not",
                Describe(own) + "; " + Describe(mod));
            if (mod != null)
            {
                // No game could load a condition of a def made here.
                rob.health.RemoveHediff(mod);
            }
            Check(ActionContexts.Depth == 0, "no action frame is left open after the porcupine's defense");
        }

        // ----- main: healing, cures and exposure

        /// <summary>The load IDs of wounds that healed or were cured, which the save must not have.</summary>
        private static readonly List<int> goneLoadIDs = new List<int>();

        /// <summary>A cut from the attacker on the pawn's first part of this def, or null.</summary>
        private static Hediff_Injury Wound(Pawn pawn, Pawn attacker, string partDef)
        {
            BodyPartRecord part = PartNamed(pawn, partDef);
            List<Hediff> before = pawn.health.hediffSet.hediffs.ToList();
            pawn.TakeDamage(Plain(DamageDefOf.Cut, 4f, attacker, part));
            return pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => !before.Contains(h) && h.Part == part);
        }

        /// <summary>A scar: a cut from the attacker made permanent, as the game makes one, or null.</summary>
        private static Hediff_Injury Scar(Pawn pawn, Pawn attacker, string partDef)
        {
            Hediff_Injury cut = Wound(pawn, attacker, partDef);
            HediffComp_GetsPermanent permanent = cut?.TryGetComp<HediffComp_GetsPermanent>();
            if (permanent == null)
            {
                return null;
            }
            permanent.IsPermanent = true;
            return cut.IsPermanent() ? cut : null;
        }

        /// <summary>Removes every bad condition but this one, as a pawn made for the test may have old ones, so a cure has only it.</summary>
        private static void OnlyBadCondition(Pawn pawn, Hediff keep)
        {
            foreach (Hediff h in pawn.health.hediffSet.hediffs.Where(h => h != keep && h.def.isBad).ToList())
            {
                if (pawn.health.hediffSet.hediffs.Contains(h))
                {
                    pawn.health.RemoveHediff(h);
                }
            }
        }

        /// <summary>Checks that a wound a cure should take is gone, and notes it for the save.</summary>
        private void CheckGone(Pawn pawn, Hediff wound, string what)
        {
            if (Check(wound != null && !pawn.health.hediffSet.hediffs.Contains(wound), what, Describe(wound)))
            {
                goneLoadIDs.Add(wound.loadID);
            }
        }

        /// <summary>
        /// Resurrection, as a resurrector mech serum, a ritual or another mod's power does it (ResurrectionUtility.TryResurrect,
        /// then Pawn_HealthTracker.Notify_Resurrected): the open wounds close and a lost part grows back, each taking its
        /// cause with it, while a scar stays, the same condition, with the cause it had. A resurrection may also turn an
        /// open wound into a scar, which keeps its cause too.
        /// </summary>
        private void ResurrectionChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle)
        {
            Pawn noa = MakeColonist("Noa", map);
            Hediff_Injury scar = Scar(noa, zed, "Leg");
            Hediff_Injury cut = Wound(noa, zed, "Torso");
            Hediff_MissingPart finger = ShootOff(noa, PartNamed(noa, "Finger"), vex, rifle);
            WoundCause scarCause = Cause(scar);
            if (!Check(scar != null && scarCause?.Attacker == "Zed" && Cause(cut)?.Attacker == "Zed" && Cause(finger)?.Attacker == "Vex",
                "Noa has a scar and a cut from Zed, and a finger Vex shot off, each recorded",
                string.Join("; ", noa.health.hediffSet.hediffs.Select(Describe))))
            {
                return;
            }
            noa.Kill(null);
            bool back = noa.Dead && ResurrectionUtility.TryResurrect(noa);
            string tip = back ? Tip(scar, noa) : "";
            Check(back && !noa.Dead && noa.health.hediffSet.hediffs.Contains(scar) && Cause(scar) == scarCause
                && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed"),
                "Noa dies and is resurrected: the scar stays, with Zed's cause", (back ? "" : "not resurrected; ") + Describe(scar) + "\n" + tip);
            CheckGone(noa, cut, "the open cut closes as Noa comes back, with its cause");
            CheckGone(noa, finger, "the finger grows back, and its loss goes, with its cause");

            // Again, with every open wound turned into a scar, as a resurrection with side effects may do.
            Hediff_Injury fresh = Wound(noa, zed, "Arm");
            WoundCause freshCause = Cause(fresh);
            noa.Kill(null);
            back = noa.Dead && ResurrectionUtility.TryResurrect(noa, new ResurrectionParams { gettingScarsChance = 1f });
            tip = back && fresh != null ? Tip(fresh, noa) : "";
            Check(back && fresh != null && freshCause?.Attacker == "Zed" && noa.health.hediffSet.hediffs.Contains(fresh) && fresh.IsPermanent()
                && Cause(fresh) == freshCause && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: Zed"),
                "resurrected again, with every open wound scarring, Zed's new cut on Noa's arm is a scar, and keeps its cause",
                (back ? "" : "not resurrected; ") + Describe(fresh) + "\n" + tip);
        }

        /// <summary>
        /// Section 6, test 2: a cut heals fully, and a scar is cured with a healer mech serum. Each goes, and its cause with
        /// it: the save has no node for either (SaveColony).
        /// </summary>
        private void HealingChecks(Map map, Pawn zed)
        {
            Pawn pia = MakeColonist("Pia", map);
            Hediff_Injury cut = Wound(pia, zed, "Leg");
            if (Check(cut != null && Cause(cut)?.Attacker == "Zed", "Zed's cut on Pia's leg has a cause", Describe(cut)))
            {
                cut.Heal(cut.Severity + 1f);
                // The game's tick removes a wound that has healed.
                pia.health.HealthTick();
                CheckGone(pia, cut, "Pia's cut heals fully and is gone, with its cause");
            }
            Hediff_Injury scar = Scar(pia, zed, "Arm");
            if (Check(scar != null && Cause(scar)?.Attacker == "Zed", "Zed's cut on Pia's arm becomes a scar, with its cause", Describe(scar)))
            {
                OnlyBadCondition(pia, scar);
                ThingWithComps serum = (ThingWithComps)ThingMaker.MakeThing(ThingDef.Named("MechSerumHealer"));
                serum.GetComp<CompUseEffect_FixWorstHealthCondition>().DoEffect(pia);
                CheckGone(pia, scar, "a healer mech serum cures the scar on Pia's arm, and its cause goes with it");
            }
        }

        private static Pawn temperatureOf;
        private static float temperature;
        /// <summary>The pawn and attacker of the test patch on the heat's giver, as another mod could deal damage there.</summary>
        private static Pawn inHeatOf;
        private static Pawn inHeatAttacker;

        /// <summary>The test patch: the chosen pawn's ambient temperature, as the weather or a room could make it.</summary>
        private static bool FixedTemperature(Thing __instance, ref float __result)
        {
            if (__instance != temperatureOf)
            {
                return true;
            }
            __result = temperature;
            return false;
        }

        /// <summary>
        /// The test patch: as another mod could, after the heat's giver has run, Zed cuts the pawn, and a cut is added
        /// with no damage at all, both while the heat's frame is still open.
        /// </summary>
        private static void HitInHeat(Pawn pawn)
        {
            if (pawn != inHeatOf || inHeatAttacker == null)
            {
                return;
            }
            pawn.TakeDamage(Plain(DamageDefOf.Cut, 2f, inHeatAttacker, PartNamed(pawn, "Arm")));
            Hediff cut = HediffMaker.MakeHediff(DamageDefOf.Cut.hediff, pawn, PartNamed(pawn, "Leg"));
            cut.Severity = 2f;
            pawn.health.AddHediff(cut);
            // A power claw's scratch with no attacker, as no vanilla damage is, but a mod's could be.
            if (DefDatabase<HediffDef>.GetNamedSilentFail("PowerClaw") is HediffDef claw)
            {
                DamageInfo clawed = Plain(DamageDefOf.Scratch, 2f, null, PartNamed(pawn, "Torso"));
                clawed.SetWeaponHediff(claw);
                pawn.TakeDamage(clawed);
            }
        }

        /// <summary>
        /// Cold and heat, from the givers of Oz's own race, with the temperature a test patch gives him. Frostbite comes by
        /// chance once hypothermia is serious, so the cold giver runs until it does, the hypothermia held where it is. A
        /// heat burn comes on one tick in seven of the pawn's, so the game's clock is set to one for the call. Inside that
        /// call, another test patch has Zed cut Oz's arm, adds a cut to his leg with no damage, and scratches his torso
        /// with a power claw no one wields: none is the heat's.
        /// </summary>
        private void ExposureChecks(Map map, Pawn zed)
        {
            Pawn oz = MakeColonist("Oz", map);
            // The game can dress Oz even with forceNoGear, and warm enough clothes would keep the cold out.
            oz.apparel.DestroyAll();
            List<HediffGiver> givers = oz.RaceProps.hediffGiverSets.SelectMany(s => s.hediffGivers).ToList();
            HediffGiver_Hypothermia cold = givers.OfType<HediffGiver_Hypothermia>().FirstOrDefault();
            HediffGiver_Heat heat = givers.OfType<HediffGiver_Heat>().FirstOrDefault();
            if (!Check(cold != null && heat != null, "Oz's race has the game's cold and heat givers"))
            {
                return;
            }
            Harmony harmony = new Harmony("owtest.temperature");
            System.Reflection.MethodInfo getter = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.AmbientTemperature));
            System.Reflection.FieldInfo ticks = AccessTools.Field(typeof(TickManager), "ticksGameInt");
            int now = Find.TickManager.TicksGame;
            System.Reflection.MethodInfo heatGiver = AccessTools.Method(typeof(HediffGiver_Heat), nameof(HediffGiver_Heat.OnIntervalPassed));
            Hediff frostbite = null;
            List<Hediff> burns = new List<Hediff>();
            Hediff zedsCut = null;
            Hediff bareCut = null;
            Hediff clawScratch = null;
            try
            {
                harmony.Patch(getter, prefix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(FixedTemperature))));
                temperatureOf = oz;
                temperature = -60f;
                List<Hediff> before = oz.health.hediffSet.hediffs.ToList();
                for (int i = 0; i < 3000 && frostbite == null && !oz.Dead; i++)
                {
                    Hediff hypothermia = oz.health.hediffSet.GetFirstHediffOfDef(cold.hediff);
                    if (hypothermia == null)
                    {
                        HealthUtility.AdjustSeverity(oz, cold.hediff, 0.9f);
                    }
                    else
                    {
                        hypothermia.Severity = 0.9f;
                    }
                    cold.OnIntervalPassed(oz, null);
                    frostbite = oz.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
                }
                if (oz.health.hediffSet.GetFirstHediffOfDef(cold.hediff) is Hediff hypothermiaLeft)
                {
                    oz.health.RemoveHediff(hypothermiaLeft);
                }
                temperature = oz.ComfortableTemperatureRange().max + 300f;
                for (int k = 0; k < 7; k++)
                {
                    // Forward: a new game's clock is near 0. The burn is dated up to six minutes on, still "just now". The
                    // clock stays there: put back, it would be before the burn, which the game saves as added later.
                    ticks.SetValue(Find.TickManager, now + 60 * k);
                    if (oz.IsNestedHashIntervalTick(60, 420))
                    {
                        break;
                    }
                }
                before = oz.health.hediffSet.hediffs.ToList();
                harmony.Patch(heatGiver, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(HitInHeat))));
                inHeatOf = oz;
                inHeatAttacker = zed;
                PastArmor(oz, () => heat.OnIntervalPassed(oz, null));
                List<Hediff> added = oz.health.hediffSet.hediffs.Where(h => !before.Contains(h) && h is Hediff_Injury).ToList();
                burns = added.Where(h => h.def == DamageDefOf.Burn.hediff).ToList();
                zedsCut = added.FirstOrDefault(h => h.def == DamageDefOf.Cut.hediff && h.Part?.def.defName == "Arm");
                bareCut = added.FirstOrDefault(h => h.def == DamageDefOf.Cut.hediff && h.Part?.def.defName == "Leg");
                clawScratch = added.FirstOrDefault(h => h.def == DamageDefOf.Scratch.hediff);
                if (oz.health.hediffSet.GetFirstHediffOfDef(heat.hediff) is Hediff heatstroke)
                {
                    oz.health.RemoveHediff(heatstroke);
                }
            }
            finally
            {
                harmony.Unpatch(getter, HarmonyPatchType.Prefix, harmony.Id);
                harmony.Unpatch(heatGiver, HarmonyPatchType.Postfix, harmony.Id);
                temperatureOf = null;
                inHeatOf = null;
                inHeatAttacker = null;
            }
            string tip = frostbite != null ? Tip(frostbite, oz) : "";
            Check(Cause(frostbite) is WoundCause fc && fc.Evidence == Evidence.Contextual && fc.Context == WoundContext.Cold
                && tip.Contains("Cause: extreme cold") && HasTimeSince(tip), "frostbite from the cold is extreme cold's, dated",
                frostbite != null ? Describe(frostbite) + "\n" + tip : "no frostbite");
            Sample("frostbite from the cold", tip);
            tip = burns.Count > 0 ? Tip(burns[0], oz) : "";
            Check(burns.Count > 0 && burns.All(h => Cause(h) is WoundCause hc && hc.Evidence == Evidence.Contextual && hc.Context == WoundContext.Heat)
                && tip.Contains("Cause: extreme heat") && HasTimeSince(tip), "burns from the heat are extreme heat's, dated",
                burns.Count == 0 ? "no burn on Oz" : string.Join("; ", burns.Select(Describe)) + "\n" + tip);
            Sample("a burn from the heat", tip);
            string zedTip = zedsCut != null ? Tip(zedsCut, oz) : "";
            string bareTip = bareCut != null ? Tip(bareCut, oz) : "";
            Check(Cause(zedsCut) is WoundCause zc && zc.Evidence == Evidence.Observed && zc.Context == WoundContext.None && zedTip.Contains("Cause: Zed")
                && Cause(bareCut) is WoundCause bc && bc.Evidence == Evidence.Unrecorded && !bareTip.Contains("extreme heat"),
                "inside the heat, Zed's cut is Zed's, and a cut added with no damage isn't the heat's",
                Describe(zedsCut) + "\n" + zedTip + "\n" + Describe(bareCut) + "\n" + bareTip);
            string clawTip = clawScratch != null ? Tip(clawScratch, oz) : "";
            Check(Cause(clawScratch) is WoundCause cc && cc.Evidence == Evidence.Observed && cc.Context == WoundContext.None && cc.Attacker == null
                && clawTip.Contains("Cause: power claw") && !clawTip.Contains("extreme heat"),
                "and a power claw's scratch with no attacker is the claw's, not the heat's",
                (clawScratch != null ? Describe(clawScratch) : "no scratch") + "\n" + clawTip);
            Check(ActionContexts.Depth == 0, "no action frame is left open after the cold and the heat");
        }

        /// <summary>
        /// Zed's own weapons: a power claw, an implant, and his teeth, a body part group, with no tool. Dan has two wounds
        /// from each, all made before the labels of the claw and the teeth change, as a change of the game's language
        /// relabels them: the game's own label for each wound follows, as it keeps their defs. A tooltip asked for before
        /// the change, and one after, each names the weapon once, in the labels of the time, and a cause line naming the
        /// weapon uses the new label. The labels are put back after; the wounds stay for the save.
        /// </summary>
        private void BodyWeaponChecks(Map map, Pawn zed)
        {
            WoundCause Fresh(WoundCause c) => c == null ? null : new WoundCause
            {
                evidence = c.evidence, attacker = c.attacker, attackerNamed = c.attackerNamed, attackerIs = c.attackerIs, attackerFaction = c.attackerFaction,
                bodyWeapon = c.bodyWeapon, bodyWeaponHediff = c.bodyWeaponHediff, bodyWeaponGroup = c.bodyWeaponGroup,
            };
            Pawn dan = MakeColonist("Dan", map);
            HediffDef claw = DefDatabase<HediffDef>.GetNamedSilentFail("PowerClaw");
            BodyPartGroupDef teeth = DefDatabase<BodyPartGroupDef>.GetNamedSilentFail("Teeth");
            if (!Check(claw != null && teeth != null, "the game has the power claw and teeth"))
            {
                return;
            }
            List<BodyPartRecord> arms = dan.RaceProps.body.AllParts.Where(p => p.def.defName == "Arm").ToList();
            List<BodyPartRecord> legs = dan.RaceProps.body.AllParts.Where(p => p.def.defName == "Leg").ToList();
            Hediff Hit(DamageDef def, BodyPartRecord part, HediffDef implant, BodyPartGroupDef group)
            {
                List<Hediff> before = dan.health.hediffSet.hediffs.ToList();
                DamageInfo dinfo = Plain(def, 2f, zed, part, zed.def);
                if (implant != null)
                {
                    dinfo.SetWeaponHediff(implant);
                }
                if (group != null)
                {
                    dinfo.SetWeaponBodyPartGroup(group);
                }
                dan.TakeDamage(dinfo);
                return dan.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
            }
            Hediff clawCut = Hit(DamageDefOf.Scratch, arms[0], claw, null);
            Hediff clawCutLater = Hit(DamageDefOf.Scratch, arms[1], claw, null);
            Hediff bite = Hit(DamageDefOf.Bite, legs[0], null, teeth);
            Hediff biteLater = Hit(DamageDefOf.Bite, legs[1], null, teeth);
            if (!Check(clawCut != null && clawCutLater != null && bite != null && biteLater != null, "Dan has two scratches from Zed's power claw and two bites"))
            {
                return;
            }
            string clawName = claw.label;
            string teethName = teeth.LabelShort;
            string clawTip = Tip(clawCut, dan);
            string biteTip = Tip(bite, dan);
            Check(clawTip.Contains("Cause: Zed") && CountOf(clawTip, clawName) == 1 && biteTip.Contains("Cause: Zed") && CountOf(biteTip, teethName) == 1,
                "the power claw's scratch and the bite each name their weapon once, in the game's label", clawTip + "\n" + biteTip);
            string clawLabel = claw.label;
            string teethLabel = teeth.label;
            string teethShort = teeth.labelShort;
            string clawLaterTip;
            string biteLaterTip;
            string clawLine;
            string biteLine;
            try
            {
                claw.label = "OWTest claw";
                teeth.label = "OWTest teeth";
                teeth.labelShort = "OWTest teeth";
                clawLaterTip = Tip(clawCutLater, dan);
                biteLaterTip = Tip(biteLater, dan);
                // New causes with the saved fields: a cause keeps the text last built for it, here its own wound's,
                // whose label already names the weapon.
                clawLine = Strip(CauseText.Description(Fresh(Cause(clawCutLater)), null));
                biteLine = Strip(CauseText.Description(Fresh(Cause(biteLater)), null));
            }
            finally
            {
                claw.label = clawLabel;
                teeth.label = teethLabel;
                teeth.labelShort = teethShort;
            }
            Check(CountOf(clawLaterTip, "OWTest claw") == 1 && !clawLaterTip.Contains(clawName) && CountOf(biteLaterTip, "OWTest teeth") == 1
                && CountOf(biteLaterTip, teethName) == 1,
                "relabeled, as in another language, the claw and the teeth are each named once, in the new label",
                clawLaterTip + "\n" + biteLaterTip);
            Check(clawLine.EndsWith(", with OWTest claw", StringComparison.Ordinal) && biteLine.EndsWith(", with OWTest teeth", StringComparison.Ordinal),
                "a cause line naming the claw or the teeth uses the new label", clawLine + " / " + biteLine);
        }

        // Finders a test registers, as another mod could, each asked for one pawn alone and only while its check runs.
        private static bool findersAdded;
        private static Pawn findFor;
        private static WorldObject findBad;
        private static WorldObject findGood;
        private static bool findThrows;
        private static HoldingLodge lodgeNow;

        // Registered finders live for the process. They must be inert before the next colony loads.
        internal static bool FindersIdle => findFor == null && findBad == null && findGood == null && !findThrows && lodgeNow == null;
        private const string FinderThrowText = "a test finder's own exception";

        // A passable tile on the surface with no world object, for one the tests add: 2 to 6 tiles from the colony, as
        // the game's own search finds one, or else the first in the world. The colony's tile changes from run to run,
        // and some have none near: in one run of all, none of the tiles 2 to 6 away was both passable and free.
        private static PlanetTile FreeTile(Map map)
        {
            if (TileFinder.TryFindPassableTileWithTraversalDistance(map.Tile, 2, 6, out PlanetTile near, t => !Find.WorldObjects.AnyWorldObjectAt(t)))
            {
                return near;
            }
            PlanetLayer surface = Find.WorldGrid.Surface;
            for (int i = 0; i < surface.TilesCount; i++)
            {
                PlanetTile tile = surface.PlanetTileForID(i);
                if (!Find.World.Impassable(tile) && !Find.WorldObjects.AnyWorldObjectAt(tile))
                {
                    Log.Message(P + "no free tile 2 to 6 tiles from the colony, at " + map.Tile + "; the first free one in the world is " + tile);
                    return tile;
                }
            }
            return PlanetTile.Invalid;
        }

        /// <summary>
        /// Finders another mod could add for a pawn the game places nowhere, as Wyn, taken off the map, that give no usable
        /// place: a world object destroyed since, one on a layer the world doesn't have, and one past its layer's last tile;
        /// and one that throws. Each is passed over for the finder after it, which gives the colony: each of Zed's cuts
        /// records Zed, at the tick it was dealt, with the colony's name, tile and longitude, nothing is logged, and the
        /// throw is reported once. Then the lookup of Vanilla Expanded Framework's outposts' finder, on outpost classes of
        /// the harness's own, Wyn held by a world object, which gives Wyn its tile, and by holders that give no usable one.
        /// </summary>
        private void FinderChecks(Map map, Pawn zed)
        {
            if (!findersAdded)
            {
                OldWounds.Whereabouts.Register(p => p != null && p == findFor ? findBad : null);
                OldWounds.Whereabouts.Register(p => p != null && p == findFor && findThrows ? throw new InvalidOperationException(FinderThrowText) : (WorldObject)null);
                OldWounds.Whereabouts.Register(p => p != null && p == findFor ? findGood : null);
                OldWounds.Whereabouts.Register(p => p != null && lodgeNow != null && lodgeNow.guests.Contains(p) ? lodgeNow : null);
                findersAdded = true;
            }
            PlanetTile free = FreeTile(map);
            if (!Check(free.Valid, "a free tile for the finders' world objects")) return;
            WorldObject gone = WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement);
            gone.Tile = free;
            Find.WorldObjects.Add(gone);
            gone.Destroy();
            WorldObject probe = WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement);
            probe.Tile = free;
            Find.WorldObjects.Add(probe);
            // Its tile set past the setter, which looks the tile up and would throw.
            System.Reflection.FieldInfo tileField = AccessTools.Field(typeof(WorldObject), "tile");
            PlanetLayer surface = Find.WorldGrid.Surface;
            Pawn wyn = MakeColonist("Wyn", map);
            IntVec3 cell = wyn.Position;
            wyn.DeSpawn();
            findFor = wyn;
            findGood = map.Parent;
            try
            {
                Hediff_Injury Cut(WorldObject bad, PlanetTile tile, string part)
                {
                    findBad = bad;
                    if (bad == probe)
                    {
                        tileField.SetValue(probe, tile);
                    }
                    try
                    {
                        return Wound(wyn, zed, part);
                    }
                    finally
                    {
                        tileField.SetValue(probe, free);
                    }
                }
                void Expect(Hediff_Injury cut, string what)
                {
                    WoundCause c = Cause(cut);
                    Check(c != null && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.tick == Find.TickManager.TicksGame
                        && c.Place == map.Parent.LabelCap && c.tile == map.Tile.ToString() && c.hasLongitude
                        && c.longitude == Find.WorldGrid.LongLatOf(map.Tile).x,
                        what + " is passed over: Wyn's cut records Zed, at this tick, with the next finder's colony", cut != null ? Describe(cut) : "no cut");
                }
                if (!Check(!wyn.Tile.Valid && wyn.MapHeld == null && gone.Destroyed && probe.Spawned, "Wyn, off the map, is on no tile")) return;
                Expect(Cut(gone, free, "Leg"), "a finder that gives a world object destroyed since");
                Expect(Cut(probe, new PlanetTile(free.tileId, 9999), "Arm"), "a finder that gives a world object on a layer the world doesn't have");
                Expect(Cut(probe, new PlanetTile(surface.TilesCount + 5, surface), "Neck"), "a finder that gives a world object past its layer's last tile");

                // One that throws, with its report taken here, as an error in the log would fail the run.
                List<string> reports = new List<string>();
                Hediff_Injury thrown;
                findThrows = true;
                OldWounds.WoundCauses.reportTo = (where, e) => reports.Add(where + ": " + e.GetType().Name + ": " + e.Message);
                try
                {
                    thrown = Cut(null, free, "Shoulder");
                }
                finally
                {
                    OldWounds.WoundCauses.reportTo = null;
                    findThrows = false;
                }
                Expect(thrown, "a finder that throws");
                Check(reports.Count == 1 && reports[0].StartsWith("whereabouts from OWTest.", StringComparison.Ordinal)
                    && reports[0].EndsWith(": InvalidOperationException: " + FinderThrowText, StringComparison.Ordinal),
                    "a finder's exception is reported, naming the finder, and nothing else is", string.Join(" / ", reports));

                OutpostLookupChecks(wyn, zed, free);
                HeldChecks(wyn, zed, free);
                UnusableHolderChecks(wyn, zed, free);
            }
            finally
            {
                findFor = null;
                findBad = findGood = null;
                probe.Destroy();
                GenSpawn.Spawn(wyn, cell, map);
            }
        }

        // Outpost classes as an update of Vanilla Expanded Framework could leave its own: the finder is made only for a map
        // parent with a `bool Has(Pawn)` of its own, as the framework's outposts have.
        private class HeldOutpost : MapParent
        {
            public Pawn held;
            public bool Has(Pawn pawn) => pawn != null && pawn == held;
        }

        private class NoHasOutpost : MapParent { }

        private class StaticHasOutpost : MapParent
        {
            public static bool Has(Pawn pawn) => true;
        }

        private class CountHasOutpost : MapParent
        {
            public int Has(Pawn pawn) => 1;
        }

        private class ThingHasOutpost : MapParent
        {
            public bool Has(Thing thing) => true;
        }

        private class TwoHasOutpost : MapParent
        {
            public bool Has(Pawn pawn, bool alive) => alive;
        }

        private class LooseOutpost : WorldObject
        {
            public bool Has(Pawn pawn) => true;
        }

        private class GenericHasOutpost : MapParent
        {
            public bool Has<T>(Pawn pawn) => true;
        }

        // The ordinary Has beside a generic one and a static one, which are passed over.
        private class BesideHasOutpost : MapParent
        {
            public Pawn held;
            public bool Has(Pawn pawn) => pawn != null && pawn == held;
            public bool Has<T>(Pawn pawn) => true;
            public static bool Has(Pawn pawn, int unused) => true;
        }

        /// <summary>
        /// The lookup of Vanilla Expanded Framework's outposts' finder, which with the framework loaded runs on its class
        /// as the game starts: on a class of the harness's own with a <c>bool Has(Pawn)</c>, alone or beside a generic and a
        /// static one, the finder gives the outpost that has Wyn, and none for Zed; on no class, or one that isn't a map
        /// parent or whose Has is missing, static, generic, or takes or gives anything else, there is no finder, nothing
        /// throws, and what is missing is named, as the warning names it.
        /// </summary>
        private void OutpostLookupChecks(Pawn wyn, Pawn zed, PlanetTile free)
        {
            string Has(Type type) => "method bool " + type.FullName + ".Has(Pawn)";
            foreach ((Type type, string what, string missing) in new (Type, string, string)[]
            {
                (null, "no class", "map parent class Outposts.Outpost"),
                (typeof(LooseOutpost), "a world object that isn't a map parent", "map parent class " + typeof(LooseOutpost).FullName),
                (typeof(NoHasOutpost), "a class with no Has", Has(typeof(NoHasOutpost))),
                (typeof(StaticHasOutpost), "a static Has", Has(typeof(StaticHasOutpost))),
                (typeof(CountHasOutpost), "a Has that gives a number", Has(typeof(CountHasOutpost))),
                (typeof(ThingHasOutpost), "a Has that takes any thing", Has(typeof(ThingHasOutpost))),
                (typeof(TwoHasOutpost), "a Has that takes two arguments", Has(typeof(TwoHasOutpost))),
                (typeof(GenericHasOutpost), "a generic Has", Has(typeof(GenericHasOutpost))),
            })
            {
                Func<Pawn, WorldObject> none = Lookup(type, out string said, out string thrown);
                Check(none == null && said == missing && thrown == null, "no outposts' finder is made for " + what + ", and the " + missing + " is named",
                    thrown ?? said ?? "nothing named");
            }
            HeldOutpost held = (HeldOutpost)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement, new HeldOutpost());
            held.held = wyn;
            BesideHasOutpost beside = (BesideHasOutpost)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement, new BesideHasOutpost());
            beside.held = wyn;
            foreach ((MapParent outpost, string what) in new (MapParent, string)[] { (held, "alone"), (beside, "beside a generic and a static one") })
            {
                outpost.Tile = free;
                Find.WorldObjects.Add(outpost);
                try
                {
                    Func<Pawn, WorldObject> finder = Lookup(outpost.GetType(), out string said, out string thrown);
                    WorldObject forWyn = null, forZed = null;
                    try
                    {
                        forWyn = finder?.Invoke(wyn);
                        forZed = finder?.Invoke(zed);
                    }
                    catch (Exception e)
                    {
                        thrown = e.GetType().Name + ": " + e.Message;
                    }
                    Check(finder != null && said == null && thrown == null && forWyn == outpost && forZed == null,
                        "the outposts' finder is made for a map parent with a bool Has(Pawn) " + what + ", and gives the outpost that has the pawn", thrown ?? said);
                }
                finally
                {
                    outpost.Destroy();
                }
            }

            Func<Pawn, WorldObject> Lookup(Type type, out string said, out string thrown)
            {
                thrown = null;
                try
                {
                    return OldWounds.Whereabouts.OutpostFinder(type, out said);
                }
                catch (Exception e)
                {
                    said = null;
                    thrown = e.GetType().Name + ": " + e.Message;
                    return null;
                }
            }
        }

        // A world object that holds its pawns as the game's own holders do, as transport pods in flight hold theirs, so
        // the game gives them its tile.
        private class HoldingLodge : WorldObject, IThingHolder
        {
            public readonly ThingOwner<Pawn> guests;

            public HoldingLodge() => guests = new ThingOwner<Pawn>(this);

            public override string Label => "Pine Lodge";

            public ThingOwner GetDirectlyHeldThings() => guests;

            public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, guests);
        }

        /// <summary>
        /// Wyn held by a world object of the harness's own, Pine Lodge, on no map and in no caravan, where the game gives
        /// Wyn the lodge's tile. The finder that gives the colony, on another tile, is passed over: with no finder for
        /// the lodge, Zed's cut has the lodge's tile and date, and no place; with one, the lodge's name too, and still the
        /// game's tile.
        /// </summary>
        private void HeldChecks(Pawn wyn, Pawn zed, PlanetTile free)
        {
            HoldingLodge lodge = (HoldingLodge)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement, new HoldingLodge());
            lodge.Tile = free;
            Find.WorldObjects.Add(lodge);
            try
            {
                if (!Check(lodge.guests.TryAdd(wyn) && wyn.Tile == free && wyn.MapHeld == null && wyn.GetCaravan() == null,
                    "Wyn, held by a world object, is on its tile, on no map and in no caravan", wyn.Tile.ToString()))
                {
                    return;
                }
                float longitude = Find.WorldGrid.LongLatOf(free).x;
                bool Placed(WoundCause c, string place) => c != null && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.Place == place
                    && c.tile == free.ToString() && c.hasLongitude && c.longitude == longitude;
                Hediff_Injury unnamed = Wound(wyn, zed, "Foot");
                Check(Placed(Cause(unnamed), null),
                    "held on a world object's tile, Wyn's cut has its tile and date, and no place: the finder's colony, on another tile, is passed over",
                    unnamed != null ? Describe(unnamed) : "no cut");
                lodgeNow = lodge;
                Hediff_Injury named = Wound(wyn, zed, "Hand");
                Check(Placed(Cause(named), "Pine Lodge"), "with a finder that gives the world object holding Wyn, the cut has its name too, with the game's tile and date",
                    named != null ? Describe(named) : "no cut");
            }
            finally
            {
                lodgeNow = null;
                lodge.guests.Remove(wyn);
                lodge.Destroy();
            }
        }

        private const string HolderThrowText = "a test holder's own exception";

        // A holder of the harness's own that throws when asked what holds it, once told to, as the game asks of a pawn's
        // holders to find its map and tile.
        private class ThrowingHolder : IThingHolder
        {
            public readonly ThingOwner<Pawn> held;
            public bool throwing;

            public ThrowingHolder() => held = new ThingOwner<Pawn>(this);

            public IThingHolder ParentHolder => throwing ? throw new InvalidOperationException(HolderThrowText) : null;

            public ThingOwner GetDirectlyHeldThings() => held;

            public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, held);
        }

        /// <summary>
        /// Wyn held by world objects of the harness's own, not in the world, on tiles the world doesn't have, as another
        /// mod's holder could give: one on a layer the world doesn't have, and one past its layer's last tile. The game
        /// gives Wyn that tile, which Old Wounds takes for none: Zed's cut records Zed at this tick, nothing is reported,
        /// and the finder that gives the colony is asked, as for a pawn on no tile. Then a holder that throws when asked
        /// what holds it: the cause of a cut being added keeps Zed and its tick, has no place, and the throw is reported.
        /// </summary>
        private void UnusableHolderChecks(Pawn wyn, Pawn zed, PlanetTile free)
        {
            System.Reflection.FieldInfo tileField = AccessTools.Field(typeof(WorldObject), "tile");
            PlanetLayer surface = Find.WorldGrid.Surface;
            WorldObject colony = findGood;
            List<string> reports = new List<string>();
            foreach ((PlanetTile bad, string what, string part) in new[]
            {
                (new PlanetTile(free.tileId, 9999), "on a layer the world doesn't have", "Jaw"),
                (new PlanetTile(surface.TilesCount + 5, surface), "past its layer's last tile", "Nose"),
            })
            {
                HoldingLodge stray = (HoldingLodge)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement, new HoldingLodge());
                // Its tile set past the setter, which would compare it with its last.
                tileField.SetValue(stray, bad);
                reports.Clear();
                OldWounds.WoundCauses.reportTo = (where, e) => reports.Add(where + ": " + e.GetType().Name + ": " + e.Message);
                try
                {
                    if (!Check(stray.guests.TryAdd(wyn) && wyn.Tile.tileId == bad.tileId && wyn.MapHeld == null && wyn.GetCaravan() == null,
                        "Wyn, held by a world object " + what + ", is given its tile", wyn.Tile.ToString()))
                    {
                        continue;
                    }
                    Hediff_Injury cut = Wound(wyn, zed, part);
                    WoundCause c = Cause(cut);
                    Check(c != null && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.tick == Find.TickManager.TicksGame && c.age >= 0
                        && c.Place == colony.LabelCap && c.tile == colony.Tile.ToString() && c.hasLongitude
                        && c.longitude == Find.WorldGrid.LongLatOf(colony.Tile).x && reports.Count == 0,
                        "held by a world object " + what + ", Wyn's cut records Zed at this tick, and the tile is taken for none: the finder's colony is asked",
                        (cut != null ? Describe(cut) : "no cut") + (reports.Count > 0 ? " / " + string.Join(" / ", reports) : ""));
                }
                finally
                {
                    OldWounds.WoundCauses.reportTo = null;
                    stray.guests.Remove(wyn);
                }
            }

            ThrowingHolder holder = new ThrowingHolder();
            reports.Clear();
            try
            {
                if (!Check(holder.held.TryAdd(wyn), "Wyn is held by a holder of the harness's own"))
                {
                    return;
                }
                holder.throwing = true;
                BodyPartRecord ear = PartNamed(wyn, "Ear");
                Hediff cut = HediffMaker.MakeHediff(HediffDefOf.Cut, wyn, ear);
                OldWounds.WoundCauses.reportTo = (where, e) => reports.Add(where + ": " + e.GetType().Name + ": " + e.Message);
                WoundCause c = null;
                string thrown = null;
                try
                {
                    c = OldWounds.Capture.Record(wyn, cut, Plain(DamageDefOf.Cut, 4f, zed, ear), false);
                }
                catch (Exception e)
                {
                    thrown = e.GetType().Name + ": " + e.Message;
                }
                Check(c != null && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.tick == Find.TickManager.TicksGame && c.age >= 0
                    && c.Place == null && c.tile == null && !c.hasLongitude && reports.Count == 1
                    && reports[0] == "place: InvalidOperationException: " + HolderThrowText,
                    "where Wyn's holder throws when asked what holds it, a cut's cause keeps Zed and its tick, has no place, and the throw is reported",
                    thrown ?? (c == null ? "no cause" : "attacker=" + c.Attacker + " tick=" + c.tick + " place=" + c.Place + " tile=" + c.tile)
                        + " / " + string.Join(" / ", reports));
            }
            finally
            {
                OldWounds.WoundCauses.reportTo = null;
                holder.throwing = false;
                holder.held.Remove(wyn);
            }
        }

        // Methods as an update of Character Editor could leave its own: the lookup takes only a static void Set(Pawn, string).
        private static class ExactTool
        {
            internal static void Set(Pawn p, string s) { }
        }

        private static class OverloadTool
        {
            internal static void Set(Pawn p, string s) { }
            internal static void Set(Pawn p, int n) { }
        }

        private static class BareTool
        {
            internal static void Set() { }
            internal static void Set(Pawn p, string s) { }
        }

        private static class ReversedTool
        {
            internal static void Set(string s, Pawn p) { }
        }

        private static class GenericTool
        {
            internal static void Set<T>(Pawn p, string s) { }
        }

        private class InstanceTool
        {
            internal void Set(Pawn p, string s) { }
        }

        private static class GivingTool
        {
            internal static bool Set(Pawn p, string s) => true;
        }

        /// <summary>
        /// The lookup of another mod's method by its exact signature, as of Character Editor's for its presets, on classes
        /// of the harness's own: with the mod loaded, the method is found alone or beside an overload, taking other
        /// parameters or none; for no class, or a method with its parameters reversed, generic, an instance one or one that
        /// gives a value, there is none, nothing throws, and a warning, once, says what goes without it. With the mod not
        /// loaded, none, and nothing said. Old Wounds itself stands for the loaded mod.
        /// </summary>
        private void OptionalChecks()
        {
            const string own = "githubcreaker.OldWounds";
            const string without = "nothing, as only the tests look for it.";
            Type[] takes = { typeof(Pawn), typeof(string) };
            int Warned(TestLogMark mark, string text) => mark.Count(m => m.type == LogMessageType.Warning && m.text.Contains(text));
            System.Reflection.MethodInfo Look(string package, string type, out string thrown)
            {
                thrown = null;
                try
                {
                    return OldWounds.Optional.Method(package, type, "Set", true, typeof(void), takes, without);
                }
                catch (Exception e)
                {
                    thrown = e.GetType().Name + ": " + e.Message;
                    return null;
                }
            }
            foreach ((Type type, string what) in new (Type, string)[]
            {
                (typeof(ExactTool), "alone"), (typeof(OverloadTool), "beside an overload with other parameters"),
                (typeof(BareTool), "beside an overload with none"),
            })
            {
                TestLogMark before = new();
                System.Reflection.MethodInfo found = Look(own, type.FullName, out string thrown);
                Check(found != null && thrown == null && found.DeclaringType == type && found.GetParameters().Select(p => p.ParameterType).SequenceEqual(takes)
                    && Warned(before, type.FullName + ".Set") == 0,
                    "a loaded mod's static void Set(Pawn, string) is found " + what + ", and nothing is said", thrown ?? found?.ToString() ?? "none");
            }
            foreach ((string type, string what) in new (string, string)[]
            {
                ("OldWounds.NoSuchType", "no class"), (typeof(ReversedTool).FullName, "a method with its parameters reversed"),
                (typeof(GenericTool).FullName, "a generic method"), (typeof(InstanceTool).FullName, "an instance method"),
                (typeof(GivingTool).FullName, "a method that gives a value"),
            })
            {
                string warning = "[Old Wounds] Old Wounds is loaded, but has no method static void " + type + ".Set(Pawn, string): " + without;
                TestLogMark before = new();
                System.Reflection.MethodInfo first = Look(own, type, out string thrown);
                System.Reflection.MethodInfo second = Look(own, type, out string thrownAgain);
                int warned = Warned(before, warning);
                Check(first == null && second == null && thrown == null && thrownAgain == null && warned == 1,
                    "for " + what + ", none is found, nothing throws, and the missing method is warned of once, with what goes without it",
                    thrown ?? thrownAgain ?? warned + " warning(s)");
            }
            System.Reflection.MethodInfo absent = Look("owtest.nosuchmod", typeof(ExactTool).FullName, out string notLoaded);
            Check(absent == null && notLoaded == null && Warned(TestLogMark.FromStart, "owtest.nosuchmod") == 0, "a method of a mod not loaded isn't looked for, and nothing is said");
        }

        private const string PatchThrowText = "a test patch's own exception";

        /// <summary>What the developer summary's first line ends with, after the version.</summary>
        private const string SummaryMark = ", as started (shown in developer mode):";

        private static class PatchedTool
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static int Count() => 1;

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static int Bare() => 1;

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static int Owned() => 1;
        }

        private static void OwnedPostfix()
        {
        }

        /// <summary>A patch class whose target can't be found: it throws, as a lookup in another mod's changed code could.</summary>
        [HarmonyPatch]
        private static class FailingPatch
        {
            private static System.Reflection.MethodBase TargetMethod() => throw new InvalidOperationException(PatchThrowText);

            private static void Postfix()
            {
            }
        }

        [HarmonyPatch(typeof(PatchedTool), nameof(PatchedTool.Count))]
        private static class WorkingPatch
        {
            private static void Postfix(ref int __result) => __result++;
        }

        /// <summary>
        /// The developer summary. The game put it in the log once as it started, in developer mode, as the tests run it:
        /// Old Wounds' version, the same in About.xml and the DLL; the methods it patched, the game's and Character
        /// Editor's where that is loaded, with none failed; the other mods it uses, Character Editor and Vanilla Expanded
        /// Framework where loaded, and none otherwise; and the mods whose finders of a pawn's place are registered, in the
        /// order they are asked: Old Wounds' own for outposts where the framework is loaded, the three the harness registers
        /// as the game starts, as another mod would, after it, and any other mod's, as one built on the guide's example; one
        /// whose code is in an assembly no mod has is named by that assembly, and one in none as from an unknown one. Without
        /// developer mode, nothing is said. Then the patches going in class by class, as Old Wounds puts in its own: a class
        /// that fails is reported once, and the one after it still goes in.
        /// </summary>
        private void DiagnosticsChecks()
        {
            ModMetaData self = ModLister.GetActiveModWithIdentifier("githubcreaker.OldWounds", ignorePostfix: true);
            string version = self?.ModVersion ?? "";
            string dll = typeof(OldWounds.OldWoundsMod).Assembly.GetName().Version?.ToString(3);
            Check(version != "" && version == dll, "Old Wounds' version in About.xml is the one in its DLL", version + " in About.xml, " + dll + " in the DLL");

            ModMetaData editor = ModLister.GetActiveModWithIdentifier("void.charactereditor", ignorePostfix: true);
            ModMetaData framework = ModLister.GetActiveModWithIdentifier("OskarPotocki.VanillaFactionsExpanded.Core", ignorePostfix: true);
            ModMetaData combat = ModLister.GetActiveModWithIdentifier(CombatExtendedId, ignorePostfix: true);
            List<string> patched = Patched.Select(p => p.type.Name + "." + p.method)
                .Concat(editor != null ? new[] { "HealthTool.SetHediffsFromSeparatedString" } : new string[0])
                .Concat(combat != null ? ActiveCombatExtendedPatches : new string[0])
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            List<string> uses = new List<string>();
            if (editor != null)
            {
                uses.Add(editor.Name + ": a wound a preset gives a pawn again reads as one the pawn arrived with");
            }
            if (combat != null)
            {
                uses.AddRange(CombatExtendedUses.Select(use => combat.Name + ": " + use));
            }
            if (framework != null)
            {
                uses.Add(framework.Name + ": a wound dealt at one of its outposts gets the outpost's name, tile and date");
            }

            // The finders registered as the game started, as nothing registers one before these checks: Old Wounds' own
            // where the framework is loaded, the harness's three, after it, and any other loaded mod's. Each is named by the
            // mod its code is in; by its assembly where no mod has that, as the runtime's for the interpreted one; and as
            // an unknown assembly where its code is in none, as for the one compiled at run time.
            List<Func<Pawn, WorldObject>> finders = new List<Func<Pawn, WorldObject>>(
                (List<Func<Pawn, WorldObject>>)AccessTools.Field(typeof(OldWounds.Whereabouts), "finders").GetValue(null));
            System.Reflection.Assembly own = typeof(OldWounds.Whereabouts).Assembly;
            int ownAt = finders.FindIndex(f => f.Method.DeclaringType?.Assembly == own);
            int harnessAt = finders.FindIndex(f => f.Method == ((Func<Pawn, WorldObject>)StartupFinder.NoOne).Method);
            int compiledAt = finders.IndexOf(StartupFinder.Compiled);
            int interpretedAt = finders.IndexOf(StartupFinder.Interpreted);
            Check(finders.Count(f => f.Method.DeclaringType?.Assembly == own) == (framework != null ? 1 : 0)
                && finders.Count(f => f.Method.DeclaringType == typeof(StartupFinder)) == 1 && harnessAt > ownAt
                && compiledAt > harnessAt && interpretedAt > compiledAt,
                "Old Wounds registered its own finder for outposts " + (framework != null ? "once, as the framework is loaded" : "not at all, without the framework")
                + ", and the harness's three, registered as the game started, come after it",
                string.Join(", ", finders.Select(f => f.Method.DeclaringType?.FullName + "." + f.Method.Name)));
            string harnessName = ModLister.GetActiveModWithIdentifier("owtest.harness", ignorePostfix: true)?.Name;
            List<string> from = finders.Select(f => f.Method.DeclaringType?.Assembly).Select(a => a == own ? self.Name
                : a == typeof(StartupFinder).Assembly ? harnessName
                : LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.assemblies.loadedAssemblies.Contains(a))?.Name
                    ?? a?.GetName().Name ?? "an unknown assembly").ToList();
            string runtime = typeof(System.Linq.Expressions.Expression).Assembly.GetName().Name;
            Check(compiledAt >= 0 && interpretedAt >= 0 && StartupFinder.Compiled.Method.DeclaringType == null
                && from[compiledAt] == "an unknown assembly" && from[interpretedAt] == runtime,
                "a finder whose code is in no assembly, compiled at run time, is named as from an unknown assembly, and one in an"
                + " assembly no mod has, the runtime's interpreter, by that assembly's name",
                compiledAt + ": " + (compiledAt >= 0 ? from[compiledAt] : "-") + "; " + interpretedAt + ": " + (interpretedAt >= 0 ? from[interpretedAt] : "-")
                + " (" + runtime + ")");
            string header = "[Old Wounds] " + version + ", as started";
            string expected = "[Old Wounds] " + version + SummaryMark
                + "\n  Patched " + patched.Count + " method(s): " + string.Join(", ", patched)
                + "\n  Other mods: " + (uses.Count > 0 ? string.Join("; ", uses) : "none that Old Wounds uses is loaded")
                + "\n  Finders of a pawn's place: " + from.Count + (from.Count > 0 ? ", from " + string.Join(", ", from) : "");
            // The game's log folds a message the same as the one before it into that one's count of repeats.
            List<LogMessage> logged = Log.Messages.Where(m => m.type == LogMessageType.Message && m.text.StartsWith(header, StringComparison.Ordinal)).ToList();
            List<string> said = logged.Select(m => m.text).ToList();
            Check(logged.Sum(m => m.repeats) == 1 && said[0] == expected,
                "as the game started, in developer mode, Old Wounds summed up once its version, patches, other mods and finders",
                logged.Sum(m => m.repeats) + " summary(ies):\n" + string.Join("\n--\n", said) + "\nexpected:\n" + expected);
            Check(OldWounds.Diagnostics.Summary() == expected, "the summary, put together again, is the one in the log", OldWounds.Diagnostics.Summary());

            int Said(TestLogMark mark) => mark.Count(m => m.text.StartsWith(header, StringComparison.Ordinal));
            TestLogMark before = new();
            OldWounds.Diagnostics.Report(false);
            int withoutDevMode = Said(before);
            before = new TestLogMark();
            OldWounds.Diagnostics.Report(true);
            int withDevMode = Said(before);
            Check(withoutDevMode == 0 && withDevMode == 1, "the summary is put in the log in developer mode only",
                withoutDevMode + " without developer mode, " + withDevMode + " with it");

            Harmony harmony = new Harmony("owtest.isolation");
            List<string> reports = new List<string>();
            OldWounds.WoundCauses.reportTo = (where, e) => reports.Add(where + ": " + e);
            try
            {
                List<string> failed = null;
                string thrown = null;
                try
                {
                    failed = OldWounds.Patches.Apply(harmony, new[] { typeof(FailingPatch), typeof(WorkingPatch) });
                }
                catch (Exception e)
                {
                    thrown = e.GetType().Name + ": " + e.Message;
                }
                int count = PatchedTool.Count();
                Check(thrown == null && failed != null && failed.SequenceEqual(new[] { nameof(FailingPatch) }) && count == 2
                    && reports.Count == 1 && reports[0].StartsWith("patching " + nameof(FailingPatch) + ": ", StringComparison.Ordinal)
                    && reports[0].Contains(PatchThrowText),
                    "patch classes go in one by one: one that fails is reported once and named, and the next still goes in",
                    (thrown ?? "failed: " + string.Join(", ", failed ?? new List<string>())) + "; count " + count + "; reports:\n" + string.Join("\n", reports));

                // A mod counts as used only where Old Wounds' own patch is on its method: not on one with no patch, as
                // after a patch that failed, nor on one with another mod's patch alone. Old Wounds stands for the mod.
                const string what = "only the tests' own methods";
                string line = self.Name + ": " + what;
                System.Reflection.MethodInfo bare = AccessTools.Method(typeof(PatchedTool), nameof(PatchedTool.Bare));
                System.Reflection.MethodInfo others = AccessTools.Method(typeof(PatchedTool), nameof(PatchedTool.Count));
                System.Reflection.MethodInfo owned = AccessTools.Method(typeof(PatchedTool), nameof(PatchedTool.Owned));
                bool forBare = OldWounds.Optional.UsedIfPatched("githubcreaker.OldWounds", bare, what);
                bool forOthers = OldWounds.Optional.UsedIfPatched("githubcreaker.OldWounds", others, what);
                bool notedEarly = OldWounds.Optional.Uses.Contains(line);
                Harmony asOldWounds = new Harmony(OldWounds.OldWoundsMod.HarmonyId);
                bool forOwned;
                try
                {
                    asOldWounds.Patch(owned, postfix: new HarmonyMethod(AccessTools.Method(typeof(OWTestComponent), nameof(OwnedPostfix))));
                    Check(!OldWounds.Optional.UsedIfPatched("githubcreaker.OldWounds", owned, what, owned, bare)
                        && !OldWounds.Optional.UsedIfPatched("githubcreaker.OldWounds", owned, what, others)
                        && !OldWounds.Optional.Uses.Contains(line), "an incomplete chain of patches doesn't claim support");
                    forOwned = OldWounds.Optional.UsedIfPatched("githubcreaker.OldWounds", owned, what);
                }
                finally
                {
                    // That method alone: Old Wounds' other patches stay.
                    asOldWounds.Unpatch(owned, HarmonyPatchType.Postfix, asOldWounds.Id);
                }
                Check(!forBare && !forOthers && !notedEarly && forOwned && OldWounds.Optional.Uses.Count(u => u == line) == 1,
                    "a mod is noted as used only where Old Wounds' own patch is on its method, not with none or with another mod's alone",
                    "no patch: " + forBare + ", another mod's: " + forOthers + ", noted before: " + notedEarly + ", Old Wounds': " + forOwned);
            }
            finally
            {
                OldWounds.WoundCauses.reportTo = null;
                harmony.UnpatchAll(harmony.Id);
            }
        }

        /// <summary>
        /// A wound where the pawn is on no tile of the planet, as Nia, taken off the map: no place and no longitude, so no
        /// date, which would be the place's own; how long ago and the age still show.
        /// </summary>
        private void NoPlaceCheck(Map map, Pawn zed)
        {
            Pawn nia = MakeColonist("Nia", map);
            IntVec3 cell = nia.Position;
            nia.DeSpawn();
            try
            {
                if (!Check(!nia.Tile.Valid && nia.MapHeld == null, "Nia, off the map, is on no tile"))
                {
                    return;
                }
                Hediff_Injury cut = Wound(nia, zed, "Leg");
                WoundCause cause = Cause(cut);
                string tip = cut != null ? Tip(cut, nia) : "";
                string line = tip.Split('\n').FirstOrDefault(l => l.StartsWith("Just now", StringComparison.Ordinal)) ?? "";
                Check(cause != null && !cause.hasLongitude && cause.place == null && cause.tick >= 0 && cause.age >= 0
                    && line == "Just now · age " + cause.age && !HasTimeSince(tip) && !tip.Contains(GenDate.DateFullStringAt(cause.absTick, Vector2.zero)),
                    "with no place on the planet, Nia's cut has no date, only how long ago and her age", cut != null ? Describe(cut) + "\n" + tip : "no cut");
                Sample("a wound with no place on the planet", tip);
            }
            finally
            {
                GenSpawn.Spawn(nia, cell, map);
            }
        }

        /// <summary>
        /// A wound dealt to a pawn in a caravan, away from the colony: the caravan's name, its tile, and the date there. The
        /// name is as the player wrote it, whatever the game's formatting or the language would make of it: a small first
        /// letter, one after a colon, an "A" before a vowel, two spaces. A caravan without one is what it is, with a
        /// capital. Rhea is back at the colony for the save, and her cuts still have the caravan's names.
        /// </summary>
        private void CaravanCheck(Map map, Pawn zed)
        {
            PlanetTile free = FreeTile(map);
            if (!Check(free.Valid, "a free tile for the caravan"))
            {
                return;
            }
            Pawn rhea = MakeColonist("Rhea", map);
            IntVec3 cell = rhea.Position;
            rhea.DeSpawn();
            Caravan caravan = CaravanMaker.MakeCaravan(new[] { rhea }, Faction.OfPlayer, free, addToWorldPawnsIfNotAlready: false);
            try
            {
                caravan.Name = "Salt road: north";
                if (!Check(rhea.GetCaravan() == caravan && rhea.MapHeld == null && rhea.Tile == free && free != map.Tile, "Rhea travels in a caravan, away from the colony",
                    rhea.Tile + ", the colony on " + map.Tile))
                {
                    return;
                }
                Hediff_Injury cut = Wound(rhea, zed, "Leg");
                float longitude = Find.WorldGrid.LongLatOf(free).x;
                Check(Cause(cut) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.Tick == Find.TickManager.TicksGame
                    && c.Place == "Salt road: north" && c.tile == free.ToString() && c.hasLongitude && c.longitude == longitude,
                    "Rhea's cut in the caravan records Zed, the caravan's name and its tile", cut != null ? Describe(cut) : "no cut");
                string tip = cut != null ? Tip(cut, rhea) : "";
                string date = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(free));
                Check(tip.Contains(date) && tip.Contains(" · age " + Cause(cut)?.age + " · at Salt road: north"), "its tooltip gives the date there and the caravan's name, as the player wrote it", tip);
                Sample("a wound dealt in a caravan", tip);
                foreach ((string named, string part) in new[] { ("fort: alpha", "Arm"), ("Sector A east", "Hand"), ("Camp  Oak", "Foot") })
                {
                    caravan.Name = named;
                    Hediff_Injury at = Wound(rhea, zed, part);
                    string line = at != null ? Tip(at, rhea) : "no cut";
                    Check(Cause(at)?.Place == named && (line + "\n").Contains(" · at " + named + "\n"),
                        "a cut in a caravan the player named \"" + named + "\" records the name, and its tooltip shows it, as it is", Cause(at)?.Place + " / " + line);
                }
                caravan.Name = null;
                string kind = caravan.def.label;
                Hediff_Injury unnamed = Wound(rhea, zed, "Shoulder");
                Check(!kind.NullOrEmpty() && char.IsLower(kind[0]) && Cause(unnamed)?.Place == char.ToUpperInvariant(kind[0]) + kind.Substring(1),
                    "a cut in a caravan without a name records what it is, with a capital", Cause(unnamed)?.Place + ", for " + kind);
            }
            finally
            {
                caravan.RemovePawn(rhea);
                caravan.Destroy();
                GenSpawn.Spawn(rhea, cell, map);
            }
        }

        // A world object with a label of its own that isn't a name.
        private class LabeledObject : WorldObject
        {
            public override string Label => "old A outpost";
        }

        /// <summary>
        /// What a wound calls each kind of place: a settlement, a caravan and a place in orbit by their names as they were
        /// entered; one with no name, or with a label that isn't one, as the game labels it, with a capital.
        /// </summary>
        private void PlaceNameChecks()
        {
            const string named = "fort: A east";
            string label = WorldObjectDefOf.AbandonedSettlement.label;
            string capital = label.CapitalizeFirst();
            WorldObject Made(WorldObject of) => WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.AbandonedSettlement, of);
            (string what, WorldObject at, string expected)[] places =
            {
                ("a named settlement", Made(new Settlement { Name = named }), named),
                ("one without a name", Made(new Settlement()), capital),
                ("a named caravan", Made(new Caravan { Name = named }), named),
                ("one without a name", Made(new Caravan()), capital),
                ("a named place in orbit", Made(new SpaceMapParent { Name = named }), named),
                ("one without a name", Made(new SpaceMapParent()), capital),
                ("a place whose label isn't a name", Made(new LabeledObject()), "Old A outpost"),
            };
            List<string> wrong = places.Where(p => OldWounds.Whereabouts.NameOf(p.at) != p.expected)
                .Select(p => p.what + ": " + OldWounds.Whereabouts.NameOf(p.at) + ", not " + p.expected).ToList();
            Check(char.IsLower(label[0]) && wrong.Count == 0, "a place is called by its name as it was entered, or, without one, by the game's label with a capital",
                label + "; " + string.Join("; ", wrong));
        }

        /// <summary>
        /// A place's name as it is in other languages too, where the words beside it still take the language's own fixes:
        /// French's "de" before a vowel and before "Le", a German "'s" in a name and after one, a Korean particle after a
        /// quotation mark. A translation that starts the line with the name leaves its small letter, and one that asks a
        /// lookup table for another form of the place gets it.
        /// </summary>
        private void PlaceLanguageChecks()
        {
            OldWoundsSettings only = new OldWoundsSettings { showTime = false, showAge = false };
            string At(string template, string place, OldWoundsSettings with = null) => WithTexts(new Dictionary<string, string> { ["OldWounds.Place"] = template },
                () => TimeLine.Format(with ?? only, "date", 0, 34, place));
            Dictionary<string, string[]> forms = new Dictionary<string, string[]> { ["caravan"] = new[] { "caravan", "caravane" } };
            TestLogMark errorMark = TestLogMark.ForErrors();
            string[] french = WithLanguage(new LanguageWorker_French(), forms, () => new[]
            {
                At("près de {PLACE}", "Alix  de Anna"), At("près de {PLACE}", "Le Havre"), At("près de {PLACE}", "Camp de Alix"),
            });
            Check(french.SequenceEqual(new[] { "Près d'Alix  de Anna", "Près de Le Havre", "Près de Camp de Alix" }) && errorMark.ErrorCount == 0,
                "in French, \"de\" before a place is shortened as the language wants, and the place's own name stays as it is", string.Join(" / ", french));
            string[] german = WithLanguage(new LanguageWorker_German(), forms, () => new[]
            {
                At("bei {PLACE}", "Rowan's Rest"), At("bei {PLACE}", "Oscar's"), At("{PLACE}'s Lager", "Rowan's Rest"), At("{PLACE}'s Lager", "Camp Alice"), At("{PLACE}'s Lager", "Max"),
            });
            Check(german.SequenceEqual(new[] { "Bei Rowan's Rest", "Bei Oscar's", "Rowan's Rests Lager", "Camp Alice' Lager", "Max' Lager" }) && errorMark.ErrorCount == 0,
                "in German, an \"'s\" after a place is written as the language wants, and one in its name stays", string.Join(" / ", german));
            string[] korean = WithLanguage(new LanguageWorker_Korean(), forms, () => new[]
            {
                At("{PLACE}(으)로", "큰  산"), At("{PLACE}(으)로", "바다"), At("{PLACE}(으)로", "'산'"), At("{PLACE}(으)로", "산(을)를 바다"),
            });
            Check(korean.SequenceEqual(new[] { "큰  산으로", "바다로", "'산'으로", "산(을)를 바다로" }) && errorMark.ErrorCount == 0,
                "in Korean, the particle after a place goes by its last letter, and one in its name stays", string.Join(" / ", korean));

            OldWoundsSettings first = new OldWoundsSettings { showTime = false };
            first.Move(2, -1);
            string[] english =
            {
                At("{PLACE}", "fort: alpha", first), At("at {PLACE}", "fort: alpha", first), At("at {PLACE}", "a", first), At("{PLACE}", null, first),
                At("{PLACE}", "<b>fort</b>: A east"), At("{PLACE} or {PLACE}", "a  A east"), At("at {PLACE} now", "Camp "),
            };
            Check(english.SequenceEqual(new[]
                {
                    "fort: alpha · age 34", "At fort: alpha · age 34", "At a · age 34", "Age 34", "<b>fort</b>: A east", "a  A east or a  A east", "At Camp  now",
                }) && errorMark.ErrorCount == 0,
                "a line that starts with a place's name keeps its small letter, and any other starts with a capital", string.Join(" / ", english));
            string[] asked = WithLanguage(null, forms, () => new[]
            {
                At("in {lookup: {PLACE}; owtest; 1}", "caravan"), At("in {lookup: {PLACE}; owtest; 1}", "Sector A east"), At("in {PLACE_definite}", "sector A  east"),
                At("in {replace: {PLACE}; \"east\"-\"west\"}", "Sector A east"),
            });
            Check(asked.SequenceEqual(new[] { "In caravane", "In Sector A east", "In the sector A  east", "In Sector A west" }) && errorMark.ErrorCount == 0,
                "a form a translation asks for of a place is given, with nothing else of it changed", string.Join(" / ", asked));
        }

        /// <summary>
        /// A pawn duplicated as Anomaly's duplication does it (GameComponent_PawnDuplicator, which runs without Anomaly
        /// too): each copied wound keeps the original's cause, as its own object, with its date, not the copy's. Ora's
        /// cut from Zed; her burns from him an hour apart, one merged into the other; and a cut from before the mod, with
        /// no cause, whose copy has none either. The duplication is two days later, on the game's clock set forward for
        /// it, as a new game's clock is near 0. The copy, also named Ora, stays for the save.
        /// </summary>
        private void DuplicateChecks(Map map, Pawn zed)
        {
            Pawn ora = MakeColonist("Ora", map);
            BodyPartRecord arm = PartNamed(ora, "Arm");
            ora.TakeDamage(Plain(DamageDefOf.Burn, 2f, zed, arm));
            // Zed's second burn an hour after his first: one of the same moment would be the same event. The cut comes
            // after, so it is two days old at the duplication.
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            ora.TakeDamage(Plain(DamageDefOf.Burn, 2f, zed, arm));
            Hediff_Injury cut = Wound(ora, zed, "Leg");
            WoundCause cutCause = Cause(cut);
            Hediff burn = ora.health.hediffSet.hediffs.FirstOrDefault(h => h.def == DamageDefOf.Burn.hediff && h.Part == arm);
            Hediff_Injury old = Wound(ora, zed, "Torso");
            if (old != null)
            {
                OldWounds.WoundCauses.Remove(old);
            }
            if (!Check(cutCause != null && Cause(burn)?.Merges == 1 && old != null && Cause(old) == null,
                "Ora has a cut from Zed, a merged burn and a cut from before the mod", Describe(cut) + "; " + Describe(burn) + "; " + Describe(old)))
            {
                return;
            }
            // Two days on: a new game's clock is near 0. It stays there: put back, it would be before the copies, which the
            // game saves as added at the duplication, and their "On record for" lines would wait for it to catch up.
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + 2 * GenDate.TicksPerDay);
            Pawn copy = Find.PawnDuplicator.Duplicate(ora);
            Hediff cutCopy = copy.health.hediffSet.hediffs.FirstOrDefault(c => c.def == cut.def && c.Part == cut.Part);
            string tip = cutCopy != null ? Tip(cutCopy, copy) : "";
            // The game added the copy at the duplication, which is how long it has had it.
            Hediff oldCopy = copy.health.hediffSet.hediffs.FirstOrDefault(c => c.def == old.def && c.Part == old.Part);
            string oldTip = oldCopy != null ? Tip(oldCopy, copy) : "";
            GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(ora.Position, map, 3), map);
            Hediff Same(Hediff h) => copy.health.hediffSet.hediffs.FirstOrDefault(c => c.def == h.def && c.Part == h.Part);
            Hediff burnCopy = Same(burn);
            Check(Cause(cutCopy) is WoundCause cc && cc != cutCause && Fields(cc) == Fields(cutCause) && tip.Contains("Cause: Zed") && tip.Contains("2 days ago"),
                "the copy of Ora's cut keeps its cause, Zed's, as its own object, dated two days ago, not at the copy",
                cutCopy != null ? Describe(cutCopy) + "\n" + tip : "no copy of the cut");
            Sample("a duplicated pawn's copy of a wound from two days before", tip);
            Check(Cause(burnCopy) is WoundCause bc && bc != Cause(burn) && Fields(bc) == Fields(Cause(burn)) && bc.Last != null && bc.Last != Cause(burn).Last,
                "the copy of Ora's merged burn keeps its cause and its merge, as its own objects", Describe(burnCopy));
            copy.TakeDamage(Plain(DamageDefOf.Burn, 2f, zed, arm));
            Check(Cause(burnCopy)?.Merges == 2 && Cause(burn)?.Merges == 1, "another burn on the copy counts on the copy alone",
                Describe(burnCopy) + "; " + Describe(burn));
            Check(oldCopy != null && Cause(oldCopy) == null && oldTip.Contains("On record for less than an hour"),
                "the copy of a cut from before the mod has no cause either, and shows how long the game has had it", oldTip);
            Check(!Log.Messages.Any(m => m.text.StartsWith("[Old Wounds] No cause recorded", StringComparison.Ordinal) && m.text.Contains("Duplicat")),
                "no copied wound is logged as a wound without a cause");
        }

        /// <summary>A burn from the attacker on the part, or null if it merged into one the pawn had.</summary>
        private static Hediff Burn(Pawn pawn, Pawn attacker, BodyPartRecord part)
        {
            List<Hediff> before = pawn.health.hediffSet.hediffs.ToList();
            pawn.TakeDamage(Plain(DamageDefOf.Burn, 2f, attacker, part));
            return pawn.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h.def == DamageDefOf.Burn.hediff && h.Part == part);
        }

        private static List<Hediff> BurnsOn(Pawn pawn, BodyPartRecord part) =>
            pawn.health.hediffSet.hediffs.Where(h => h.def == DamageDefOf.Burn.hediff && h.Part == part).ToList();

        /// <summary>
        /// Burns the original keeps apart, as the game merges no tended injury, merge on the copy, as Hediff.CopyFrom
        /// doesn't copy tending: the copy's burn keeps all that both recorded, in the order it happened, whichever the game
        /// copies first. Pip: Zed's burn, tended, then Ash's apart, with Kim's merged into it. Tam: Zed's burn, tended,
        /// then one from before the mod apart, with Ash's merged into it. Rue: Zed's burn, tended, then Ash's an hour
        /// later, with her list reversed, as another mod could. Bea: a burn she was made with, tended, then one from before
        /// the mod apart, with Ash's merged into it, and on her leg the same without Ash's, her list reversed. Lou: Zed's
        /// burn, tended, then Kim's apart, then Zed's untended, as when another mod's treatment wears off, and Ash's merged
        /// into both: on the copy, Ash's counts once. Ari: the same, with Ash's in four pieces of one moment, the first
        /// merged into Kim's alone, the others into both. Mia, Noa and Ola: three burns apart, given Ash's in three pieces
        /// that merge into one, two, then all three, in a different order for each. The copies stay for the save, and Ari
        /// is duplicated again after the load.
        /// </summary>
        private void DuplicateMergeChecks(Map map, Pawn zed)
        {
            Pawn ash = MakeAttacker("Ash", zed.Faction);
            Pawn kim = MakeAttacker("Kim", zed.Faction);

            Pawn pip = MakeColonist("Pip", map);
            BodyPartRecord arm = PartNamed(pip, "Arm");
            Hediff zeds = Burn(pip, zed, arm);
            zeds?.Tended(1f, 1f);
            Hediff ashs = Burn(pip, ash, arm);
            Burn(pip, kim, arm);
            if (Check(zeds != null && zeds.IsTended() && ashs != null && BurnsOn(pip, arm).Count == 2 && Cause(ashs)?.Merges == 1
                    && Cause(ashs).Last?.Attacker == "Kim",
                    "Pip has Zed's burn, tended, and Ash's apart from it, with Kim's merged into Ash's", string.Join("; ", BurnsOn(pip, arm).Select(Describe))))
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(pip);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(pip.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Attacker == "Zed" && c.Merges == 2 && c.Last?.Attacker == "Kim"
                    && tip.Contains("Made worse 2 times since, the last: Kim"),
                    "on Pip's copy the burns merge into one that keeps all three: Zed's, then two more, the last Kim's",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
                Sample("a duplicated pawn's burns, kept apart on the original, merged on the copy", tip);
            }

            Pawn tam = MakeColonist("Tam", map);
            arm = PartNamed(tam, "Arm");
            zeds = Burn(tam, zed, arm);
            zeds?.Tended(1f, 1f);
            Hediff old = Burn(tam, kim, arm);
            if (old != null)
            {
                OldWounds.WoundCauses.Remove(old);
            }
            Burn(tam, ash, arm);
            if (Check(zeds != null && old != null && BurnsOn(tam, arm).Count == 2 && Cause(old) is WoundCause oc && oc.Evidence == Evidence.BeforeMod
                    && oc.Merges == 1 && oc.Last?.Attacker == "Ash",
                    "Tam has Zed's burn, tended, and one from before the mod apart from it, with Ash's merged into it",
                    string.Join("; ", BurnsOn(tam, arm).Select(Describe))))
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(tam);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(tam.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                // Copied second, the burn from before the mod still came first: before anything the mod recorded.
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Evidence == Evidence.BeforeMod && c.Merges == 2 && c.Last?.Attacker == "Ash"
                    && tip.Contains("Cause: not recorded") && tip.Contains("Further damage recorded 2 times, the last: Ash ("),
                    "on Tam's copy the burn from before the mod comes first, though copied second, and Zed's and Ash's after it, Ash's the latest",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
            }

            Pawn rue = MakeColonist("Rue", map);
            arm = PartNamed(rue, "Arm");
            zeds = Burn(rue, zed, arm);
            zeds?.Tended(1f, 1f);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            ashs = Burn(rue, ash, arm);
            if (Check(zeds != null && ashs != null && BurnsOn(rue, arm).Count == 2 && Cause(ashs)?.Tick > Cause(zeds)?.Tick,
                    "Rue has Zed's burn, tended, and Ash's an hour later apart from it", string.Join("; ", BurnsOn(rue, arm).Select(Describe))))
            {
                List<Hediff> list = rue.health.hediffSet.hediffs;
                list.Reverse();
                Pawn copy;
                try
                {
                    copy = Find.PawnDuplicator.Duplicate(rue);
                }
                finally
                {
                    list.Reverse();
                }
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(rue.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Attacker == "Zed" && c.Merges == 1 && c.Last?.Attacker == "Ash"
                    && tip.Contains("Cause: Zed") && tip.Contains("Made worse since: Ash"),
                    "with Rue's list reversed, Ash's later burn is copied first, yet the copy's is Zed's, made worse since by Ash",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
            }

            // Neither burn has an event of its own: the one she was made with came first, as it is recorded only as a
            // pawn is made with the mod there, before any wound without a cause.
            Pawn bea = MakeColonist("Bea", map);
            arm = PartNamed(bea, "Arm");
            Hediff made = Burn(bea, zed, arm);
            made?.Tended(1f, 1f);
            if (made != null)
            {
                OldWounds.WoundCauses.Set(made, new WoundCause { evidence = Evidence.PreExisting });
            }
            old = Burn(bea, kim, arm);
            if (old != null)
            {
                OldWounds.WoundCauses.Remove(old);
            }
            Burn(bea, ash, arm);
            // On her leg, nothing merged into the one from before the mod, which has no cause at all.
            BodyPartRecord leg = PartNamed(bea, "Leg");
            Hediff madeLeg = Burn(bea, zed, leg);
            madeLeg?.Tended(1f, 1f);
            if (madeLeg != null)
            {
                OldWounds.WoundCauses.Set(madeLeg, new WoundCause { evidence = Evidence.PreExisting });
            }
            Hediff oldLeg = Burn(bea, kim, leg);
            if (oldLeg != null)
            {
                OldWounds.WoundCauses.Remove(oldLeg);
            }
            Check(madeLeg != null && oldLeg != null && BurnsOn(bea, leg).Count == 2 && Cause(madeLeg)?.Evidence == Evidence.PreExisting && Cause(oldLeg) == null,
                "on her leg, Bea has a burn she was made with, tended, and one from before the mod apart from it, with no cause",
                string.Join("; ", BurnsOn(bea, leg).Select(Describe)));
            if (Check(made != null && old != null && BurnsOn(bea, arm).Count == 2 && Cause(made)?.Evidence == Evidence.PreExisting
                    && Cause(old) is WoundCause bc && bc.Evidence == Evidence.BeforeMod && bc.Merges == 1 && bc.Last?.Attacker == "Ash",
                    "Bea has a burn she was made with, tended, and one from before the mod apart from it, with Ash's merged into it",
                    string.Join("; ", BurnsOn(bea, arm).Select(Describe))))
            {
                List<Hediff> list = bea.health.hediffSet.hediffs;
                list.Reverse();
                Pawn copy;
                try
                {
                    copy = Find.PawnDuplicator.Duplicate(bea);
                }
                finally
                {
                    list.Reverse();
                }
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(bea.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Evidence == Evidence.PreExisting && c.Merges == 1 && c.Last?.Attacker == "Ash"
                    && tip.Contains("Cause: unknown, from before") && tip.Contains("Made worse since: Ash"),
                    "with Bea's list reversed, the burn from before the mod is copied first, yet the copy's is the one she was made with, made worse since by Ash",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
                copied = BurnsOn(copy, leg);
                tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause lc && lc.Evidence == Evidence.PreExisting && lc.Merges == 0
                    && tip.Contains("Cause: unknown, from before"),
                    "on her leg too, with no cause to add to, the copy's burn is the one she was made with",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
            }

            Pawn lou = MakeColonist("Lou", map);
            arm = PartNamed(lou, "Arm");
            zeds = Burn(lou, zed, arm);
            zeds?.Tended(1f, 1f);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            Hediff kims = Burn(lou, kim, arm);
            if (zeds?.TryGetComp<HediffComp_TendDuration>() is HediffComp_TendDuration tend)
            {
                tend.tendTicksLeft = 0;
            }
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            Burn(lou, ash, arm);
            if (Check(zeds != null && kims != null && !zeds.IsTended() && BurnsOn(lou, arm).Count == 2 && Cause(zeds)?.Merges == 1 && Cause(kims)?.Merges == 1
                    && Cause(zeds).Last?.Attacker == "Ash" && Cause(kims).Last?.Attacker == "Ash",
                    "Lou has Zed's burn and Kim's apart, neither tended, and Ash's merged into both", string.Join("; ", BurnsOn(lou, arm).Select(Describe))))
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(lou);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(lou.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Attacker == "Zed" && c.Merges == 2 && c.Last?.Attacker == "Ash"
                    && tip.Contains("Made worse 2 times since, the last: Ash"),
                    "on Lou's copy the burns merge into one that counts Ash's once: Zed's, then Kim's and Ash's, the last Ash's",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
            }

            // Ari: the same, but Ash's burn comes in four pieces of one moment, as a blast's: the first merges into Kim's
            // alone, Zed's still tended; his treatment then wears off, and the others merge into both. Kim's counts them
            // as the same event, but notes it as shared all the same, and both note it once, however many pieces, so
            // that on the copy Ash's counts once.
            Pawn ari = MakeColonist("Ari", map);
            arm = PartNamed(ari, "Arm");
            zeds = Burn(ari, zed, arm);
            zeds?.Tended(1f, 1f);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            kims = Burn(ari, kim, arm);
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
            Burn(ari, ash, arm);
            bool firstPieceInKims = Cause(kims)?.Merges == 1 && Cause(zeds)?.Merges == 0;
            if (zeds?.TryGetComp<HediffComp_TendDuration>() is HediffComp_TendDuration ariTend)
            {
                ariTend.tendTicksLeft = 0;
            }
            for (int piece = 0; piece < 3; piece++)
            {
                Burn(ari, ash, arm);
            }
            if (Check(firstPieceInKims && zeds != null && kims != null && !zeds.IsTended() && BurnsOn(ari, arm).Count == 2
                    && Cause(zeds)?.Merges == 1 && Cause(kims)?.Merges == 1 && Cause(zeds).Last?.Attacker == "Ash" && Cause(kims).Last?.Attacker == "Ash"
                    && Cause(zeds).sharedMerges is List<int> zs && zs.Count == 1 && Cause(kims).sharedMerges is List<int> ks && ks.SequenceEqual(zs),
                    "Ari has Zed's burn and Kim's apart, Ash's first piece merged into Kim's, the three others into both, each counting"
                    + " Ash's once, both noting it as shared once", string.Join("; ", BurnsOn(ari, arm).Select(Describe))
                    + "; shared " + string.Join(",", Cause(zeds)?.sharedMerges ?? new List<int>()) + " / "
                    + string.Join(",", Cause(kims)?.sharedMerges ?? new List<int>())))
            {
                Pawn copy = Find.PawnDuplicator.Duplicate(ari);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(ari.Position, map, 3), map);
                List<Hediff> copied = BurnsOn(copy, arm);
                string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
                Check(copied.Count == 1 && Cause(copied[0]) is WoundCause c && c.Attacker == "Zed" && c.Merges == 2 && c.Last?.Attacker == "Ash"
                    && tip.Contains("Made worse 2 times since, the last: Ash"),
                    "on Ari's copy the burns merge into one that counts Ash's four pieces once: Zed's, then Kim's and Ash's",
                    string.Join("; ", copied.Select(Describe)) + "\n" + tip);
            }

            // Mia, Noa and Ola: three burns kept apart on an arm, Zed's, Kim's and Rio's, given Ash's in three pieces of one
            // moment, as another mod could change which wounds can merge between them: the first merges into Zed's alone,
            // the second into Kim's and Rio's, the third into all three, tried in a different order for each. Each counts
            // Ash's once, all note it as shared by one ID, and on the copy it counts once.
            Pawn rio = MakeAttacker("Rio", zed.Faction);
            void ThreeApart(string name, int[] order)
            {
                Pawn three = MakeColonist(name, map);
                BodyPartRecord threeArm = PartNamed(three, "Arm");
                Hediff[] apart = new Hediff[3];
                Pawn[] by = { zed, kim, rio };
                for (int i = 0; i < 3; i++)
                {
                    apart[i] = Burn(three, by[i], threeArm);
                    apart[i]?.Tended(1f, 1f);
                }
                if (!Check(apart.All(h => h != null) && BurnsOn(three, threeArm).Count == 3, name + " has Zed's, Kim's and Rio's burns apart on an arm",
                        string.Join("; ", BurnsOn(three, threeArm).Select(Describe))))
                {
                    return;
                }
                // Only the untended merge.
                void Open(params int[] which)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (which.Contains(i) && apart[i].TryGetComp<HediffComp_TendDuration>() is HediffComp_TendDuration open)
                        {
                            open.tendTicksLeft = 0;
                        }
                        else if (!which.Contains(i) && !apart[i].IsTended())
                        {
                            apart[i].Tended(1f, 1f);
                        }
                    }
                }
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerHour);
                Open(0);
                Burn(three, ash, threeArm);
                Open(1, 2);
                Burn(three, ash, threeArm);
                // What the third piece must mend: Zed's burn holds the event by the first piece's ID, and Kim's and Rio's
                // by the second's, which they note as shared.
                WoundCause[] before = apart.Select(Cause).ToArray();
                int EventOf(WoundCause c) => c?.Last?.eventId ?? -1;
                string Ids(WoundCause c) => c == null ? "none" : "event " + EventOf(c) + ", shared " + string.Join(",", c.sharedMerges ?? new List<int>());
                int kimsId = EventOf(before[1]);
                if (!Check(before.All(c => c != null && c.Merges == 1 && c.Last?.Attacker == "Ash") && EventOf(before[0]) >= 0 && kimsId >= 0
                        && EventOf(before[2]) == kimsId && EventOf(before[0]) != kimsId && (before[0].sharedMerges?.Count ?? 0) == 0
                        && before.Skip(1).All(c => c.sharedMerges != null && c.sharedMerges.SequenceEqual(new[] { kimsId })),
                        "before the third piece, " + name + "'s burn from Zed holds Ash's by one event ID, and Kim's and Rio's by another,"
                        + " which they note as shared", string.Join("; ", apart.Select(h => Describe(h) + " " + Ids(Cause(h))))))
                {
                    return;
                }
                Open(0, 1, 2);
                List<Hediff> list = three.health.hediffSet.hediffs;
                List<Hediff> was = list.ToList();
                int[] slots = apart.Select(h => list.IndexOf(h)).OrderBy(i => i).ToArray();
                for (int k = 0; k < 3; k++)
                {
                    list[slots[k]] = apart[order[k]];
                }
                try
                {
                    Burn(three, ash, threeArm);
                }
                finally
                {
                    for (int k = 0; k < 3; k++)
                    {
                        list[slots[k]] = was[slots[k]];
                    }
                }
                string order3 = string.Join(", ", order.Select(i => by[i].LabelShort));
                List<int> ids = Cause(apart[0])?.sharedMerges;
                if (!Check(BurnsOn(three, threeArm).Count == 3 && apart.All(h => Cause(h) is WoundCause c3 && c3.Merges == 1 && c3.Last?.Attacker == "Ash"
                        && c3.sharedMerges?.Count == 1 && c3.sharedMerges.SequenceEqual(ids)),
                        name + "'s three burns, tried " + order3 + " for the third piece, each count Ash's once, and note it as shared by one ID",
                        string.Join("; ", apart.Select(h => Describe(h) + " shared " + string.Join(",", Cause(h)?.sharedMerges ?? new List<int>())))))
                {
                    return;
                }
                Pawn dup = Find.PawnDuplicator.Duplicate(three);
                GenSpawn.Spawn(dup, CellFinder.RandomClosewalkCellNear(three.Position, map, 3), map);
                List<Hediff> merged3 = BurnsOn(dup, threeArm);
                string tip3 = merged3.Count == 1 ? Tip(merged3[0], dup) : "";
                Check(merged3.Count == 1 && Cause(merged3[0]) is WoundCause m3 && m3.Merges == 3 && m3.Last?.Attacker == "Ash"
                    && tip3.Contains("Made worse 3 times since, the last: Ash"),
                    "on " + name + "'s copy the three burns merge into one that counts Ash's once: the first, then two more and Ash's",
                    string.Join("; ", merged3.Select(Describe)) + "\n" + tip3);
            }
            ThreeApart("Mia", new[] { 0, 1, 2 });
            ThreeApart("Noa", new[] { 1, 0, 2 });
            ThreeApart("Ola", new[] { 2, 1, 0 });
            Check(ActionContexts.Depth == 0, "no action frame is left open after the duplications");
        }

        /// <summary>
        /// A wound of another mod's class that shows on the original but is hidden on the copy when it is added: the
        /// copy gets only a hidden marker, never the original's cause, which would show once it does. Una's cut from Zed.
        /// </summary>
        private void DuplicateHiddenCheck(Map map, Pawn zed)
        {
            HediffDef cutDef = DamageDefOf.Cut.hediff;
            HediffDef shyDef = new HediffDef
            {
                defName = "OWTest_ShyCut",
                label = "shy cut",
                hediffClass = typeof(ShyCut),
                injuryProps = cutDef.injuryProps,
                displayWound = true,
            };
            Pawn una = MakeColonist("Una", map);
            BodyPartRecord leg = PartNamed(una, "Leg");
            Pawn copy = null;
            try
            {
                ShyCut.ShownOn = una;
                Hediff shy = HediffMaker.MakeHediff(shyDef, una, leg);
                shy.Severity = 3f;
                una.health.AddHediff(shy, leg, Plain(DamageDefOf.Cut, 3f, zed, leg));
                if (!Check(Cause(shy)?.Attacker == "Zed", "Una's shy cut, shown on her, is Zed's", Describe(shy)))
                {
                    return;
                }
                copy = Find.PawnDuplicator.Duplicate(una);
                GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(una.Position, map, 3), map);
                Hediff copied = copy.health.hediffSet.hediffs.FirstOrDefault(h => h.def == shyDef);
                // Now shown on the copy too.
                ShyCut.ShownOn = null;
                string tip = copied != null ? Tip(copied, copy) : "";
                Check(copied != null && Cause(copied)?.Evidence == Evidence.Hidden && !tip.Contains("Zed") && !tip.Contains("Cause:") && !tip.Contains("On record for"),
                    "the copy of Una's cut, hidden on the copy when added, gets only a hidden marker: once shown, it tells nothing of Zed or when",
                    copied != null ? Describe(copied) + "\n" + tip : "no copy of the cut");
            }
            finally
            {
                ShyCut.ShownOn = null;
                // No game could load a condition of a def made here.
                foreach (Pawn p in new[] { una, copy }.Where(p => p != null))
                {
                    foreach (Hediff h in p.health.hediffSet.hediffs.Where(h => h.def == shyDef).ToList())
                    {
                        p.health.RemoveHediff(h);
                    }
                }
            }
        }

        // ----- main: the metalhorror's other cases, and each expansion's own sources

        /// <summary>A failure that always happens, with its injuries on one finger and its hand (FingerFailure).</summary>
        private static SurgeryOutcomeEffectDef FailureOutcome(string name) => new SurgeryOutcomeEffectDef
        {
            defName = "OWTest_" + name,
            outcomes = new List<SurgeryOutcome> { new FingerFailure { chance = 1f, totalDamage = 6, failure = true, applyEffectsToPart = true } },
        };

        /// <summary>
        /// The new wounds the health tab shows: not the missing parts under a missing part, which get no cause, as when a
        /// failed operation destroys an arm.
        /// </summary>
        private static List<Hediff> NewWounds(Pawn pawn, List<Hediff> before) => pawn.health.hediffSet.hediffs
            .Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)
                && !(h is Hediff_MissingPart && pawn.health.hediffSet.hediffs.Any(o => o is Hediff_MissingPart && o.Part == h.Part?.parent)))
            .ToList();

        /// <summary>The tooltips of a pawn's visible conditions, joined.</summary>
        private static string VisibleTips(Pawn pawn) =>
            string.Join("\n", pawn.health.hediffSet.hediffs.Where(h => h.Visible).Select(h => Tip(h, pawn)));

        /// <summary>
        /// Anomaly: an undiscovered metalhorror shows nowhere and logs nothing; an inspection that finds nothing and a
        /// failed one are only the operation's; an infected surgeon passes it on unseen (section 4.6).
        /// </summary>
        private void MetalhorrorCaseChecks(Map map, Pawn doctor)
        {
            RecipeDef inspection = DefDatabase<RecipeDef>.GetNamedSilentFail("SurgicalInspection");
            if (!ModsConfig.AnomalyActive || inspection == null)
            {
                testChecks.Skip("the metalhorror case checks", "they need Anomaly");
                return;
            }
            string doctorName = ((NameTriple)doctor.Name).Nick;
            Pawn lev = MakeColonist("Lev", map);
            Hediff_MetalhorrorImplant implant = Infect(lev);
            if (!Check(implant != null, "Lev carries a metalhorror"))
            {
                return;
            }
            Check(!implant.Visible && Cause(implant) == null && VisibleTips(lev).IndexOf("metalhorror", StringComparison.OrdinalIgnoreCase) < 0,
                "Lev's undiscovered metalhorror shows in no tooltip and has no cause", VisibleTips(lev));

            // An inspection that finds nothing, as one does before the metalhorror's biosignature is studied.
            List<Hediff> before = lev.health.hediffSet.hediffs.ToList();
            Operate(lev, doctor, inspection, null, null);
            List<Hediff> added = lev.health.hediffSet.hediffs.Where(h => !before.Contains(h) && OldWounds.Capture.Eligible(h)).ToList();
            string tip = added.Count > 0 ? Tip(added[0], lev) : "";
            Check(added.Count > 0 && !implant.Visible && !implant.Emerging && added.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && !c.Failed)
                && tip.Contains("Cause: operation by " + doctorName + ": " + inspection.label) && VisibleTips(lev).IndexOf("metalhorror", StringComparison.OrdinalIgnoreCase) < 0,
                "an inspection that finds nothing on Lev is only the operation, and tells nothing of the metalhorror",
                string.Join("; ", added.Select(Describe)) + "\n" + tip);

            // A failed inspection.
            before = lev.health.hediffSet.hediffs.ToList();
            Operate(lev, doctor, inspection, null, FailureOutcome("FailedInspection"));
            added = NewWounds(lev, before);
            tip = added.Count > 0 ? Tip(added[0], lev) : "";
            Check(added.Count > 0 && !implant.Visible && added.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && c.Failed && c.Doctor == doctorName)
                && tip.Contains("Cause: failed operation by " + doctorName + ": " + inspection.label)
                && VisibleTips(lev).IndexOf("metalhorror", StringComparison.OrdinalIgnoreCase) < 0,
                "a failed inspection's wounds on Lev are the failed operation's, and tell nothing of the metalhorror",
                string.Join("; ", added.Select(Describe)) + "\n" + tip + "\nLev dead=" + lev.Dead + " downed=" + lev.Downed
                + " implant visible=" + implant.Visible + "\n" + VisibleTips(lev));
            if (!lev.Dead)
            {
                lev.health.RemoveHediff(implant);
            }

            // An infected surgeon: the game passes the metalhorror on in half of the operations, here an anesthetic.
            Pawn moe = MakeColonist("Moe", map);
            Pawn ned = MakeColonist("Ned", map);
            Hediff_MetalhorrorImplant moeImplant = Infect(moe);
            RecipeDef anesthetize = DefDatabase<RecipeDef>.GetNamed("Anesthetize");
            Hediff_MetalhorrorImplant nedImplant = null;
            for (int i = 0; i < 30 && nedImplant == null && moeImplant != null; i++)
            {
                Operate(ned, moe, anesthetize, null, null);
                nedImplant = ned.health.hediffSet.GetFirstHediff<Hediff_MetalhorrorImplant>();
            }
            Check(nedImplant != null && !nedImplant.Visible && Cause(nedImplant) == null
                && VisibleTips(ned).IndexOf("metalhorror", StringComparison.OrdinalIgnoreCase) < 0 && VisibleTips(ned).IndexOf("Moe", StringComparison.Ordinal) < 0,
                "Moe, infected, passes the metalhorror to Ned unseen: no tooltip tells of it or of Moe", VisibleTips(ned));
            // The developer summary names the method of the metalhorror's that Old Wounds patches, which tells of no pawn.
            Check(!Log.Messages.Any(m => m.text.StartsWith("[Old Wounds]", StringComparison.Ordinal) && !m.text.Contains(SummaryMark)
                    && m.text.IndexOf("Metalhorror", StringComparison.OrdinalIgnoreCase) >= 0),
                "Old Wounds logs nothing about a metalhorror, even in dev mode, but its summary's patched method");
            if (moeImplant != null)
            {
                moe.health.RemoveHediff(moeImplant);
            }
            if (nedImplant != null)
            {
                ned.health.RemoveHediff(nedImplant);
            }
            Check(ActionContexts.Depth == 0, "no action frame is left open after the metalhorror cases");
        }

        /// <summary>Run the outcome of a completed bestowing ceremony, without waiting for a quest or a shuttle.</summary>
        private void BestowingCheck(Map map)
        {
            Faction empire = Faction.OfEmpire;
            Pawn recipient = MakeColonist("Yara", map);
            RoyalTitleDef title = DefDatabase<RoyalTitleDef>.GetNamed("Yeoman");
            int honor = empire.def.RoyalTitlesAwardableInSeniorityOrderForReading
                .Where(t => t.seniority <= title.seniority).Sum(t => t.favorCost);
            recipient.royalty.SetFavor(empire, honor, notifyOnFavorChanged: false);
            Pawn bestower = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Empire_Royal_Bestower, empire,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, forceNoGear: true));
            GenSpawn.Spawn(bestower, CellFinder.RandomClosewalkCellNear(recipient.Position, map, 4), map);
            Thing amplifier = ThingMaker.MakeThing(ThingDefOf.PsychicAmplifier);
            if (!Check(recipient.GetMainPsylinkSource() == null && recipient.royalty.GetCurrentTitle(empire) == null
                && recipient.royalty.GetTitleAwardedWhenUpdating(empire, honor) == title
                && bestower.inventory.innerContainer.TryAdd(amplifier), "Yara starts without a psylink and is due her first psylink at the ceremony"))
            {
                return;
            }
            // The outcome uses the lord's map for the room score. No AI or jobs need to run.
            var ceremony = new LordJob_BestowingCeremony(bestower, recipient, recipient.Position, bestower.Position)
            {
                lord = new Lord { lordManager = map.lordManager }
            };
            RitualOutcomeEffectDefOf.BestowingCeremony.GetInstance().Apply(1f, new Dictionary<Pawn, int>(), ceremony);
            Hediff psylink = recipient.GetMainPsylinkSource();
            string tip = psylink != null ? Tip(psylink, recipient) : "";
            Check(amplifier.Destroyed && recipient.royalty.GetCurrentTitle(empire) == title && recipient.GetPsylinkLevel() > 0
                && psylink != null && recipient.health.hediffSet.hediffs.Contains(psylink),
                "the bestowing ceremony consumes the amplifier, grants the title and gives Yara a psylink", tip);
            Check(psylink != null && Cause(psylink) == null && !tip.Contains("Cause:") && !tip.Contains("On record for") && !Dated(tip),
                "the psylink from the ceremony has no wound cause or time", tip);
        }

        /// <summary>Each expansion's own sources (section 6), where it is loaded.</summary>
        private void ExpansionChecks(Map map, Pawn doctor, Pawn zed)
        {
            string doctorName = ((NameTriple)doctor.Name).Nick;
            if (ModsConfig.RoyaltyActive)
            {
                // A psylink is no wound.
                Pawn quin = MakeColonist("Quin", map);
                quin.ChangePsylinkLevel(1, sendLetter: false);
                Hediff psylink = quin.GetMainPsylinkSource();
                string tip = psylink != null ? Tip(psylink, quin) : "";
                Check(psylink != null && Cause(psylink) == null && !tip.Contains("Cause:") && !tip.Contains("On record for") && !HasTimeSince(tip),
                    "Quin's psylink gets no cause and nothing in its tooltip", tip);
                BestowingCheck(map);
            }
            else
            {
                testChecks.Skip("the Royalty checks", "they need Royalty");
            }
            if (ModsConfig.IdeologyActive)
            {
                IdeologyChecks(map, doctorName, doctor, zed);
            }
            else
            {
                testChecks.Skip("the Ideology checks", "they need Ideology");
            }
            if (ModsConfig.BiotechActive)
            {
                BiotechChecks(map, doctorName, doctor, zed);
            }
            else
            {
                testChecks.Skip("the Biotech source checks", "they need Biotech");
            }
            if (ModsConfig.OdysseyActive)
            {
                OrbitChecks(map);
            }
            else
            {
                testChecks.Skip("the orbit checks", "they need Odyssey");
            }
            Check(ActionContexts.Depth == 0, "no action frame is left open after the expansions' sources");
        }

        /// <summary>
        /// Ideology. Blinding and scarification can identify a performer. A biosculpter's regeneration
        /// cycle cures a scar, and its cause goes with it.
        /// </summary>
        private void IdeologyChecks(Map map, string doctorName, Pawn doctor, Pawn zed)
        {
            Pawn kit = MakeColonist("Kit", map);
            List<Hediff> before = kit.health.hediffSet.hediffs.ToList();
            JobDriver_Blind.Blind(kit, doctor);
            Hediff eye = kit.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && OldWounds.Capture.Eligible(h) && h.Part?.def == BodyPartDefOf.Eye);
            string tip = eye != null ? Tip(eye, kit) : "";
            Check(Cause(eye) is WoundCause bc && bc.Evidence == Evidence.Contextual && bc.Context == WoundContext.Blinding
                && bc.Performer == doctorName && bc.Attacker == null && bc.Doctor == null
                && tip.Contains("Cause: ritual blinding by " + doctorName) && HasTimeSince(tip),
                "the blinded eye names the ritual and " + doctorName + " as performer, with the date",
                eye != null ? Describe(eye) + "\n" + tip : "no eye wound");
            Sample("an eye lost to a blinding", tip);

            before = kit.health.hediffSet.hediffs.ToList();
            JobDriver_Scarify.Scarify(kit, kit.RaceProps.body.corePart);
            Hediff scarification = kit.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h.def == HediffDefOf.Scarification);
            tip = scarification != null ? Tip(scarification, kit) : "";
            Check(Cause(scarification) is WoundCause sc && sc.Evidence == Evidence.Contextual && sc.Context == WoundContext.Scarification
                && sc.Performer == null && tip.Contains("Cause: ritual scarification\n") && HasTimeSince(tip),
                "direct scarification names the ritual with its date and no invented performer", Describe(scarification) + "\n" + tip);
            ScarificationJobCheck(map, doctor);

            Pawn lux = MakeColonist("Lux", map);
            Hediff_Injury scar = Scar(lux, zed, "Arm");
            if (Check(scar != null, "Zed's cut on Lux's arm becomes a scar", Describe(scar)))
            {
                OnlyBadCondition(lux, scar);
                ThingDef podDef = ThingDef.Named("BiosculpterPod");
                ThingWithComps pod = (ThingWithComps)ThingMaker.MakeThing(podDef, GenStuff.DefaultStuffFor(podDef));
                pod.GetComp<CompBiosculpterPod_RegenerationCycle>().CycleCompleted(lux);
                CheckGone(lux, scar, "a biosculpter's regeneration cycle cures the scar on Lux's arm, and its cause goes with it");
            }
        }

        /// <summary>
        /// Biotech. The scarless gene cures a scar, and its cause goes with it. A failed sterilization's wounds are the
        /// failed operation's.
        /// </summary>
        private void BiotechChecks(Map map, string doctorName, Pawn doctor, Pawn zed)
        {
            Pawn rex = MakeColonist("Rex", map);
            Hediff_Injury scar = Scar(rex, zed, "Arm");
            GeneDef scarless = DefDatabase<GeneDef>.GetNamedSilentFail("TotalHealing");
            if (Check(scar != null && scarless != null, "Zed's cut on Rex's arm becomes a scar, and the game has the scarless gene", Describe(scar)))
            {
                OnlyBadCondition(rex, scar);
                Gene gene = rex.genes.AddGene(scarless, xenogene: true);
                // Its time to heal comes 15 to 30 days on: past it at once.
                gene.TickInterval(2000000);
                CheckGone(rex, scar, "the scarless gene cures the scar on Rex's arm, and its cause goes with it");
            }

            Pawn sid = MakeColonist("Sid", map);
            RecipeDef sterilize = DefDatabase<RecipeDef>.GetNamed(sid.gender == Gender.Female ? "TubalLigation" : "Vasectomy");
            List<Hediff> before = sid.health.hediffSet.hediffs.ToList();
            Operate(sid, doctor, sterilize, null, FailureOutcome("FailedSterilization"));
            List<Hediff> added = NewWounds(sid, before);
            string tip = added.Count > 0 ? Tip(added[0], sid) : "";
            Check(added.Count > 0 && added.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Operation && c.Failed && c.Doctor == doctorName)
                && tip.Contains("Cause: failed operation by " + doctorName + ": " + sterilize.label),
                "the wounds of a failed sterilization (" + sterilize.label + ") on Sid are " + doctorName + "'s failed operation's", string.Join("; ", added.Select(Describe)) + "\n" + tip);

            // A Paramedic, a mech its Doctor work lets operate, which no one has named: the game numbers it, "Paramedic 1",
            // as it does a colony's animals (Pawn.GenerateNecessaryName), which is no name, though it tells one mech from
            // another. Its failed operation's wounds read so, not in the color for names. Then, renamed as the player can,
            // by its name, in that color.
            PawnKindDef paramedic = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mech_Paramedic");
            if (!Check(paramedic != null, "the game has the Paramedic"))
            {
                return;
            }
            Pawn medic = PawnGenerator.GeneratePawn(new PawnGenerationRequest(paramedic, Faction.OfPlayer, forceGenerateNewPawn: true));
            // Kept for the save: the patient's memory of the botched surgery names it.
            Find.WorldPawns.PassToWorld(medic, PawnDiscardDecideMode.KeepForever);
            void FailedBy(string patientName, string doctorLabel, bool named, string shown = null)
            {
                shown = shown ?? doctorLabel;
                Pawn patient = MakeColonist(patientName, map);
                RecipeDef recipe = DefDatabase<RecipeDef>.GetNamed(patient.gender == Gender.Female ? "TubalLigation" : "Vasectomy");
                List<Hediff> was = patient.health.hediffSet.hediffs.ToList();
                Operate(patient, medic, recipe, null, FailureOutcome("FailedByMech"));
                List<Hediff> wounds = NewWounds(patient, was);
                string raw = wounds.Count > 0 ? wounds[0].GetTooltip(patient, false) : "";
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Failed && c.Doctor == doctorLabel && c.DoctorNamed == named)
                    && Strip(raw).Contains("Cause: failed operation by " + shown + ": " + recipe.label)
                    && raw.Contains(" by " + (named ? Named(shown) : shown) + ": "),
                    "the wounds of a failed operation by " + (named ? "the Paramedic, renamed " + shown + ", show its name in the color for names"
                        : "a Paramedic no one has named read \"" + shown + "\", not in the color for names"),
                    string.Join("; ", wounds.Select(Describe)) + "\n" + raw);
            }
            Check(medic.Name != null && medic.Name.Numerical, "a new Paramedic of the colony has no name, only a number", medic.Name?.ToStringFull);
            FailedBy("Teo", medic.LabelShortCap, false);
            medic.Name = new NameSingle("Medi");
            FailedBy("Wes", "Medi", true);
            // With no number either, as one another mod makes could be: what it is.
            medic.Name = null;
            FailedBy("Una", medic.KindLabel, false, "a " + medic.KindLabel);
            medic.Name = new NameSingle("Medi");
        }

        /// <summary>
        /// Odyssey: a space map in orbit, made as the game makes one, where Pax is burned by the vacuum, from the giver
        /// of his own race. The burn is the vacuum's, at the orbit's place. Pax then goes home and the map is removed.
        /// </summary>
        private void OrbitChecks(Map home)
        {
            PlanetLayer orbit = Find.WorldGrid.Orbit;
            PlanetTile tile = PlanetTile.Invalid;
            for (int i = 0; orbit != null && i < orbit.TilesCount && !tile.Valid; i++)
            {
                PlanetTile candidate = orbit.PlanetTileForID(i);
                if (!Find.WorldObjects.AnyWorldObjectAt(candidate))
                {
                    tile = candidate;
                }
            }
            if (!Check(tile.Valid, "the world has a free tile in orbit"))
            {
                return;
            }
            Map space = MapGenerationChecks(home, tile);
            if (!Check(space != null && space.Biome.inVacuum, "a space map in orbit is made, in vacuum"))
            {
                return;
            }
            string orbitPlace = space.Parent.LabelCap;
            Pawn pax = MakeColonist("Pax", home);
            pax.DeSpawn();
            GenSpawn.Spawn(pax, space.Center, space);
            HediffGiver_VacuumBurn vacuum = pax.RaceProps.hediffGiverSets.SelectMany(s => s.hediffGivers).OfType<HediffGiver_VacuumBurn>().FirstOrDefault()
                ?? new HediffGiver_VacuumBurn();
            List<Hediff> before = pax.health.hediffSet.hediffs.ToList();
            pax.lastVacuumBurntTick = -1000000;
            vacuum.OnIntervalPassed(pax, null);
            Hediff burn = pax.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
            string tip = burn != null ? Tip(burn, pax) : "";
            Check(Cause(burn) is WoundCause vc && vc.Evidence == Evidence.Contextual && vc.Context == WoundContext.Vacuum && vc.Place == orbitPlace
                && tip.Contains("Cause: exposure to vacuum") && tip.Contains("at " + orbitPlace) && HasTimeSince(tip),
                "a vacuum burn in orbit is the vacuum's, dated and placed at " + orbitPlace, burn != null ? Describe(burn) + "\n" + tip : "no vacuum burn");
            Sample("a vacuum burn in orbit", tip);
            if (WithCombatExtended)
            {
                WithExplosionMerging(true, () => RemoteShooterCheck(home, pax));
            }
            pax.DeSpawn();
            GenSpawn.Spawn(pax, CellFinder.RandomClosewalkCellNear(home.Center, home, 10), home);
            MapParent parent = space.Parent;
            Current.Game.DeinitAndRemoveMap(space, false);
            if (parent != null && !parent.Destroyed)
            {
                parent.Destroy();
            }
            tip = burn != null ? Tip(burn, pax) : "";
            Check(tip.Contains("at " + orbitPlace), "home again, Pax's vacuum burn is still placed in orbit", tip);
        }

        // ----- main: the time line's settings

        private void SettingsChecks(Map map, string place)
        {
            OldWoundsSettings live = OldWoundsMod.Settings;
            Check(live != null && live.IsDefault, "the time line's settings start as the mod ships them");
            string title = LoadedModManager.GetMod<OldWoundsMod>().SettingsCategory();
            Check(title == "Old Wounds", "Options lists the mod as Old Wounds", title);

            MissingWeaponChecks();
            PlaceholderNameChecks();
            SubSymbolChecks();
            NounChecks(map);
            PlaceLanguageChecks();
            TokenChecks(map);
            UnknownQualityCheck(map);

            // On plain values: the preview's example wound, from 1 year, 2 quadrums, 3 days and 5 hours ago.
            string date = GenDate.DateFullStringAt(SettingsWindow.SampleAbsTicks, Vector2.zero);
            int ago = SettingsWindow.SampleTicksAgo;
            Check(date == "12th of Septober, 5502" && ago.ToStringTicksToPeriodVerbose() == "1 year, 2 quadrums", "the example wound is from the 12th of Septober, 5502, a year and two quadrums ago",
                date + "; " + ago.ToStringTicksToPeriodVerbose());
            OldWoundsSettings s = new OldWoundsSettings();
            Expect(s, date, ago, 34, "Hope", date + " (1 year, 2 quadrums ago) · age 34 · at Hope", "as the mod ships");
            Expect(s, date, 600, 34, "Hope", date + " (just now) · age 34 · at Hope", "under an hour ago, as the mod ships");
            Expect(s, date, ago, -1, null, date + " (1 year, 2 quadrums ago)", "with no age or place known");
            // The game's own formatting would make a capital of what follows the marks in these; its rules for English would
            // write "an" for the A, make one space of two, and more.
            foreach (string named in new[] { "Fort: alpha", "St. mary", "What? no", "Ho! there", "fort: alpha", "Sector A east", "Camp  Oak", "A east", "an unique a hour" })
            {
                Expect(s, date, ago, 34, named, date + " (1 year, 2 quadrums ago) · age 34 · at " + named, "a place the player named \"" + named + "\", as it is");
            }
            s.timeStyle = TimeStyle.SinceAndDate;
            Expect(s, date, ago, 34, "Hope", "1 year, 2 quadrums ago (" + date + ") · age 34 · at Hope", "time since (date)");
            s.timeStyle = TimeStyle.DateOnly;
            Expect(s, date, ago, 34, "Hope", date + " · age 34 · at Hope", "date only");
            s.timeStyle = TimeStyle.SinceOnly;
            Expect(s, date, ago, 34, "Hope", "1 year, 2 quadrums ago · age 34 · at Hope", "time since only");
            Expect(s, date, 600, 34, "Hope", "Just now · age 34 · at Hope", "time since only, under an hour ago, which starts the line with a capital");
            s.precision = SincePrecision.OneUnit;
            Expect(s, date, ago, 34, "Hope", "1 year ago · age 34 · at Hope", "the largest unit only");
            int days = 3 * GenDate.TicksPerDay + 5 * GenDate.TicksPerHour;
            Expect(s, date, days, -1, null, "3 days ago", "the largest unit only, of 3 days and 5 hours");
            Expect(s, date, 5 * GenDate.TicksPerHour + 400, -1, null, "5 hours ago", "the largest unit only, of 5 hours");
            s.precision = SincePrecision.TwoUnits;
            Expect(s, date, days, -1, null, "3 days, 5 hours ago", "two units, of 3 days and 5 hours");
            // Decimal, as the game writes periods elsewhere: no quadrums, so two of them are 30 days.
            s.precision = SincePrecision.Decimal;
            Expect(s, date, ago, 34, "Hope", "1.6 years ago · age 34 · at Hope", "decimal");
            Expect(s, date, days, -1, null, "3.2 days ago", "decimal, of 3 days and 5 hours");
            Expect(s, date, 2 * GenDate.TicksPerQuadrum, -1, null, "30 days ago", "decimal, of 2 quadrums");
            Expect(s, date, GenDate.TicksPerDay, -1, null, "1 day ago", "decimal, of a day");
            Expect(s, date, 5 * GenDate.TicksPerHour + 400, -1, null, "5 hours ago", "decimal, of 5 hours");
            Expect(s, date, 12 * GenDate.TicksPerYear + GenDate.TicksPerQuadrum, -1, null, "12 years ago", "decimal, of 12 years and a quadrum");
            Expect(s, date, 600, -1, null, "Just now", "decimal, under an hour ago");

            // The colors: only the time since, or "just now", and nothing with highlighting off.
            s.Reset();
            ExpectRaw(s, date, ago, 34, "Hope", date + " (" + Timed("1 year, 2 quadrums") + " ago) · age 34 · at Hope", "as the mod ships, the period");
            ExpectRaw(s, date, 600, 34, "Hope", date + " (" + Timed("just now") + ") · age 34 · at Hope", "as the mod ships, just now");
            s.timeStyle = TimeStyle.SinceOnly;
            ExpectRaw(s, date, 600, 34, "Hope", Timed("Just now") + " · age 34 · at Hope", "starting the line, with its capital inside the color");
            s.highlightTime = false;
            ExpectRaw(s, date, ago, 34, "Hope", "1 year, 2 quadrums ago · age 34 · at Hope", "with the time not highlighted");

            s.Reset();
            Check(s.IsDefault, "Reset puts every setting back");
            s.Move(2, -1);
            s.Move(0, 1);
            Check(s.order.SequenceEqual(new[] { TimeLinePart.Place, TimeLinePart.Time, TimeLinePart.Age }), "the parts move up and down", string.Join(", ", s.order));
            s.Move(0, -1);
            s.Move(2, 1);
            s.Move(5, -1);
            Check(s.order.SequenceEqual(new[] { TimeLinePart.Place, TimeLinePart.Time, TimeLinePart.Age }), "a part can't move past either end", string.Join(", ", s.order));
            s.separator = " | ";
            Expect(s, date, ago, 34, "Hope", "At Hope | " + date + " (1 year, 2 quadrums ago) | age 34", "in another order, with another separator");
            s.SetShown(TimeLinePart.Time, false);
            Expect(s, date, ago, 34, "Hope", "At Hope | age 34", "without the time");
            Expect(s, date, ago, 34, null, "Age 34", "without the time, at no known place");
            s.SetShown(TimeLinePart.Age, false);
            s.SetShown(TimeLinePart.Place, false);
            Expect(s, date, ago, 34, "Hope", null, "with every part off");

            s.Reset();
            Check(TimeLine.OnRecord(s, ago) == "On record for " + Timed("1 year, 2 quadrums"), "a wound from before the mod is on record for its time, as the mod ships",
                TimeLine.OnRecord(s, ago));
            Check(TimeLine.OnRecord(s, 100) == "On record for " + Timed("less than an hour"), "and for less than an hour", TimeLine.OnRecord(s, 100));
            s.highlightTime = false;
            s.precision = SincePrecision.OneUnit;
            Check(TimeLine.OnRecord(s, ago) == "On record for 1 year", "and to the largest unit only, not highlighted", TimeLine.OnRecord(s, ago));
            s.precision = SincePrecision.Decimal;
            Check(TimeLine.OnRecord(s, ago) == "On record for 1.6 years", "and as a decimal", TimeLine.OnRecord(s, ago));
            s.timeStyle = TimeStyle.DateOnly;
            Check(TimeLine.OnRecord(s, ago) == null, "with date only, there is no time on record to give");
            s.timeStyle = TimeStyle.SinceOnly;
            s.showTime = false;
            Check(TimeLine.OnRecord(s, ago) == null, "with the time off, nor then");

            // On a wound: Cal's merged burn has two time lines, which both follow the settings.
            Pawn cal = TestPawn(map, "Cal");
            Hediff burn = cal?.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "Burn" && Cause(h)?.Merges == 1);
            Check(burn != null, "Cal still has the merged burn");
            if (burn != null && live != null)
            {
                try
                {
                    live.order = new List<TimeLinePart> { TimeLinePart.Place, TimeLinePart.Time, TimeLinePart.Age };
                    live.timeStyle = TimeStyle.SinceOnly;
                    live.showAge = false;
                    live.separator = " | ";
                    string tip = Tip(burn, cal);
                    // Whole lines: a faction's name, as "The Savage Tigers", can hold "age ". The time since is whatever the
                    // clock, which earlier checks move on, makes it: both of the burn's are the same.
                    string[] lines = tip.Split('\n').Select(l => l.Trim()).ToArray();
                    string[] timeLines = lines.Where(l => l.StartsWith("At " + place + " | ", StringComparison.Ordinal)).ToArray();
                    string since = timeLines.Length > 0 ? timeLines[0].Substring(("At " + place + " | ").Length) : "";
                    // The color is on the time, as "2 days, 1 hour", not on "ago".
                    string timed = Timed(since.EndsWith(" ago", StringComparison.Ordinal) ? since.Substring(0, since.Length - 4) : since);
                    Check(timeLines.Length == 2 && timeLines[1] == timeLines[0] && Regex.IsMatch(since, "^(just now|.+ ago)$") && !lines.Any(l => l.Contains(" · ")),
                        "with the settings changed, both of the merged burn's time lines follow them at once", tip);
                    live.Reset();
                    string raw = burn.GetTooltip(cal, false);
                    Check(since.Length > 0 && CountOf(raw, timed) == 2 && raw.Contains("Cause: " + Named("Vex") + " (") && raw.Contains(": " + Named("Zed") + " ("),
                        "as the mod ships, both of the burn's attackers are in the color for names and both of its times in the color for times", raw);
                    live.highlightNames = live.highlightTime = false;
                    string plain = burn.GetTooltip(cal, false);
                    Check(!plain.Contains(Named("Vex")) && !plain.Contains(Named("Zed")) && !plain.Contains(timed) && Strip(plain) == Strip(raw),
                        "with highlighting off, the same tooltip has neither color, and reads the same", plain);
                    live.showTime = live.showAge = live.showPlace = false;
                    tip = Tip(burn, cal);
                    // The cause, then what made it worse, and nothing after.
                    lines = tip.Split('\n').Select(l => l.Trim()).ToArray();
                    int cause = Array.FindIndex(lines, l => l.StartsWith("Cause: Vex (", StringComparison.Ordinal));
                    Check(cause >= 0 && cause + 1 < lines.Length && lines[cause + 1].StartsWith("Made worse since: Zed (", StringComparison.Ordinal)
                        && lines.Skip(cause + 2).All(l => l.Length == 0),
                        "with every part off, the causes stay and the time lines go", tip);
                }
                finally
                {
                    live.Reset();
                }
            }

            // The settings file: written and read again as the game does at startup.
            OldWoundsMod mod = LoadedModManager.GetMod<OldWoundsMod>();
            if (live == null || mod == null)
            {
                return;
            }
            try
            {
                live.order = new List<TimeLinePart> { TimeLinePart.Place, TimeLinePart.Age, TimeLinePart.Time };
                live.showAge = false;
                live.timeStyle = TimeStyle.SinceAndDate;
                live.precision = SincePrecision.Decimal;
                live.highlightNames = false;
                live.highlightTime = false;
                foreach (string separator in new[] { " / ", "  ", "[x]", "" })
                {
                    live.separator = separator;
                    mod.WriteSettings();
                    OldWoundsSettings read = ReadSettings(mod);
                    Check(Same(read, live), "the settings come back from their file, with the separator \"" + separator + "\"", Show(read) + " / " + Show(live));
                }
                live.Reset();
                mod.WriteSettings();
                OldWoundsSettings defaults = ReadSettings(mod);
                Check(defaults.IsDefault && defaults.separator == null, "settings as the mod ships them come back so, following the language's separator", Show(defaults));

                // A file another version wrote: a part twice, one missing, and a separator without the brackets.
                string path = SettingsFile(mod);
                File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<SettingsBlock>\n  <ModSettings Class=\"OldWounds.OldWoundsSettings\">\n"
                    + "    <order><li>Place</li><li>Place</li></order>\n    <separator>plain</separator>\n  </ModSettings>\n</SettingsBlock>\n");
                OldWoundsSettings odd = ReadSettings(mod);
                Check(odd.order.SequenceEqual(new[] { TimeLinePart.Place, TimeLinePart.Time, TimeLinePart.Age }) && odd.separator == "plain",
                    "a file with a part twice and one missing gives each part once, and takes a separator without brackets as it is", Show(odd));
            }
            finally
            {
                live.Reset();
                mod.WriteSettings();
            }
        }

        // The line's text, whatever its colors.
        private void Expect(OldWoundsSettings s, string date, int ago, int age, string place, string expected, string what)
        {
            string line = Strip(TimeLine.Format(s, date, ago, age, place));
            Check(line == expected, "the time line reads right: " + what, (line ?? "null") + " / expected " + (expected ?? "null"));
        }

        // The line with its colors.
        private void ExpectRaw(OldWoundsSettings s, string date, int ago, int age, string place, string expected, string what)
        {
            string line = TimeLine.Format(s, date, ago, age, place);
            Check(line == expected, "the time line is colored right: " + what, (line ?? "null") + " / expected " + (expected ?? "null"));
        }

        /// <summary>Opens the mod's settings window, as a click on the mod in Options does.</summary>
        private void OpenSettingsPage()
        {
            GenCommandLine.TryGetCommandLineArg("owtestshots", out shots);
            // The messages the checks left on screen go first: the game draws each over every window for 13 seconds, so
            // the dozen it keeps reach the page's top rows, and the clicks meant for those went to them.
            ClearMessages(log: true);
            dialog = new Dialog_ModSettings(LoadedModManager.GetMod<OldWoundsMod>());
            Find.WindowStack.Add(dialog);
            frames = 0;
        }

        private static string SettingsFile(OldWoundsMod mod) =>
            Path.Combine(GenFilePaths.ConfigFolderPath, GenText.SanitizeFilename("Mod_" + mod.Content.FolderName + "_" + nameof(OldWoundsMod) + ".xml"));

        // As the game reads them when it makes the mod.
        private static OldWoundsSettings ReadSettings(OldWoundsMod mod) => LoadedModManager.ReadModSettings<OldWoundsSettings>(mod.Content.FolderName, nameof(OldWoundsMod));

        private static bool Same(OldWoundsSettings a, OldWoundsSettings b) => Show(a) == Show(b);

        private static string Show(OldWoundsSettings s) =>
            string.Join(",", s.order) + " time=" + s.showTime + " age=" + s.showAge + " place=" + s.showPlace + " " + s.timeStyle + " " + s.precision
            + " separator=" + (s.separator == null ? "null" : "\"" + s.separator + "\"") + " names=" + s.highlightNames + " times=" + s.highlightTime;

        // The page as the open window drew it last.
        private void PageChecks()
        {
            Check(Find.WindowStack.IsOpen(dialog), "the settings window opened and stayed open for 30 frames");
            Vector2 size = SettingsWindow.LastSize;
            Check(SettingsWindow.LastHeight > 0f && SettingsWindow.LastHeight <= size.y && !SettingsWindow.LastScrolls, "the page fits its window without scrolling",
                "used " + SettingsWindow.LastHeight + " of " + size.y);
            Rect partBox = SettingsWindow.LastControls.TryGetValue("show.Time", out Rect pb) ? pb : default;
            Check(new[] { "highlightNames", "highlightTime" }.All(n => SettingsWindow.LastControls.TryGetValue(n, out Rect sw) && sw.xMin == partBox.xMin
                    && sw.width == partBox.width) && partBox.width == LabelColumn,
                "in English the switches' boxes line up with the parts' boxes, in the labels' column", string.Join(", ", SettingsWindow.LastControls));
            List<string> outside = SettingsWindow.LastControls.Where(c => c.Value.xMin < 0f || c.Value.yMin < 0f || c.Value.xMax > size.x || c.Value.yMax > size.y)
                .Select(c => c.Key).ToList();
            bool whoShot = OldWounds.WhoShot.Loaded;
            int controls = whoShot ? 17 : 16;
            Check(SettingsWindow.LastControls.Count == controls && outside.Count == 0, "the page's " + controls + " controls are inside it",
                SettingsWindow.LastControls.Count + " controls; outside: " + string.Join(", ", outside));
            if (whoShot)
            {
                Rect warning = SettingsWindow.LastControls.TryGetValue("warning", out Rect w) ? w : default;
                Check(SettingsWindow.LastWarning != null && SettingsWindow.LastWarning.StartsWith(OldWounds.WhoShot.LoadedName + " is also loaded",
                        StringComparison.Ordinal) && warning.yMin == 0f && warning.height > 0f && SettingsWindow.LastControls.Values.All(c => c == warning || c.yMin >= warning.yMax),
                    "with Who shot my leg off? loaded, the page warns first, above everything else, that it takes over part of the tooltip",
                    (SettingsWindow.LastWarning ?? "no warning") + " at " + warning);
            }
            else
            {
                Check(SettingsWindow.LastWarning == null && !SettingsWindow.LastControls.ContainsKey("warning"), "without Who shot my leg off?, the page has no warning",
                    SettingsWindow.LastWarning);
            }
            string date = GenDate.DateFullStringAt(SettingsWindow.SampleAbsTicks, Vector2.zero);
            string[] expected =
            {
                date + " (1 year, 2 quadrums ago) · age 34 · at New Hope", date + " (just now) · age 34 · at New Hope", "On record for 1 year, 2 quadrums",
            };
            Check(SettingsWindow.LastPreview.Select(Strip).SequenceEqual(expected), "the preview shows the example wounds as the mod ships",
                string.Join(" / ", SettingsWindow.LastPreview));
            string cause = SettingsWindow.LastPreviewCause;
            Check(Strip(cause) == "Cause: Vex (mercenary gunner, Red Fang Band), with " + ThingDef.Named("Gun_AssaultRifle").label + " (good)" && cause.Contains(Named("Vex") + " (")
                && cause.Contains(ThingDef.Named("Gun_AssaultRifle").label + " (" + QualityCategory.Good.GetLabel() + ")")
                && SettingsWindow.LastPreview[0].Contains(Timed("1 year, 2 quadrums")) && SettingsWindow.LastPreview[1].Contains(Timed("just now")),
                "the preview's older wound has its cause, with the name and the times in the game's colors, and the quality as the game labels it", cause + " / " + string.Join(" / ", SettingsWindow.LastPreview));
        }

        /// <summary>
        /// A weapon whose def isn't loaded, as where a mod removed it, shows its saved label; with none saved, no weapon,
        /// rather than its quality alone, "with (good)". The settings preview's example, its rifle pointed at a def that
        /// doesn't exist, names the weapon its language file gives.
        /// </summary>
        private void MissingWeaponChecks()
        {
            const string missing = "OWTest_NoSuchGun";
            WoundCause Shot(string attacker, string label) => new WoundCause
            {
                evidence = Evidence.Observed, attacker = attacker, attackerNamed = true, weaponDef = missing, weaponLabel = label, quality = (int)QualityCategory.Good,
            };
            // Without the color a mod such as Quality Colors gives the label, as the text it is compared with.
            string good = Strip(QualityCategory.Good.GetLabel());
            string saved = Strip(CauseText.Description(Shot("Vex", "old rifle"), null));
            string none = Strip(CauseText.Description(Shot("Vex", null), null));
            string nobody = Strip(CauseText.Description(Shot(null, null), null));
            Check(saved == "Vex, with old rifle (" + good + ")" && none == "Vex" && nobody == "not recorded",
                "a weapon no longer loaded shows its saved label, and with none saved, no weapon, not its quality alone",
                saved + " / " + none + " / " + nobody);

            WoundCause sample = (WoundCause)AccessTools.Field(typeof(SettingsWindow), "SampleCause").GetValue(null);
            string weaponDef = sample.weaponDef;
            string line;
            try
            {
                sample.weaponDef = missing;
                sample.cachedLanguage = null;
                line = Strip((string)AccessTools.Method(typeof(SettingsWindow), "SampleCauseLine").Invoke(null, null));
            }
            finally
            {
                sample.weaponDef = weaponDef;
                sample.cachedLanguage = null;
            }
            string fallback = "OldWounds.Settings.SampleWeapon".Translate().RawText;
            Check(!fallback.NullOrEmpty() && line.EndsWith(", with " + fallback + " (" + good + ")", StringComparison.Ordinal),
                "with the assault rifle removed, the preview's example still names a weapon, the one its language file gives", line);
        }

        /// <summary>
        /// Names that hold a text's later placeholder, as a player could type: each shows as it is, as the game's own
        /// formatting would show it, not with that argument put inside it.
        /// </summary>
        private void PlaceholderNameChecks()
        {
            string operation = Strip(CauseText.Description(new WoundCause
            {
                evidence = Evidence.Contextual, context = WoundContext.Operation, operation = new SavedOperation("remove part"), doctor = "{OPERATION}", doctorNamed = true,
            }, null));
            string attack = Strip(CauseText.Description(new WoundCause
            {
                evidence = Evidence.Observed, attacker = "{DETAILS}", attackerNamed = true, attackerFaction = "farmer, {WEAPON} Union",
                weaponDef = "OWTest_NoSuchGun", weaponLabel = "{NAME} gun",
            }, null));
            Check(operation == "operation by {OPERATION}: remove part" && attack == "{DETAILS} (farmer, {WEAPON} Union), with {NAME} gun",
                "a doctor named {OPERATION}, an attacker named {DETAILS} and a faction named {WEAPON} Union show their names as they are",
                operation + " / " + attack);
        }

        /// <summary>
        /// What a translation can ask of an argument, as of the game's own: a count's "{COUNT_multiple ? times : time}" and
        /// a cause's "{CAUSE_indefinite}", resolved as the game resolves them, but with nothing after a colon capitalized,
        /// and the language's finishing touches on the whole line, as English makes "a operation" "an operation". A name
        /// holding such a token still shows as it is. Each text is a keyed string added for the check, then removed.
        /// </summary>
        private void SubSymbolChecks()
        {
            LoadedLanguage language = LanguageDatabase.activeLanguage;
            System.Reflection.MethodInfo fill = AccessTools.Method(typeof(CauseText), "Fill");
            const string key = "OldWounds.OWTestSubSymbol";
            string Run(string template, params NamedArgument[] args)
            {
                language.keyedReplacements[key] = new LoadedLanguage.KeyedReplacement { key = key, value = template };
                try
                {
                    return (string)fill.Invoke(null, new object[] { key, args });
                }
                finally
                {
                    language.keyedReplacements.Remove(key);
                }
            }
            TestLogMark errorMark = TestLogMark.ForErrors();
            string many = Run("{COUNT} {COUNT_multiple ? times : time}", 3.Named("COUNT"));
            string once = Run("{COUNT} {COUNT_multiple ? times : time}", 1.Named("COUNT"));
            string article = Run("{CAUSE_indefinite}, then {CAUSE}", "operation by Mara: install arm".Named("CAUSE"));
            string named = Run("{CAUSE} ({COUNT})", "{COUNT_multiple ? x : y}".Named("CAUSE"), 2.Named("COUNT"));
            Check(many == "3 times" && once == "1 time" && article == "an operation by Mara: install arm, then operation by Mara: install arm"
                && named == "{COUNT_multiple ? x : y} (2)" && errorMark.ErrorCount == 0,
                "a translation's {COUNT_multiple ? ...} and {CAUSE_indefinite} resolve as the game's own, nothing after a colon capitalized, and a name holding one shows as it is",
                many + " / " + once + " / " + article + " / " + named);
            // A token inside another's arguments, as the game's own translations write them.
            errorMark = TestLogMark.ForErrors();
            string nestedMany = Run("{COUNT_multiple ? {COUNT} hits : one hit}", 2.Named("COUNT"));
            string nestedOnce = Run("{COUNT_multiple ? {COUNT} hits : one hit}", 1.Named("COUNT"));
            string nestedName = Run("{COUNT_multiple ? {NAME} hits : one hit}", 2.Named("COUNT"), "{COUNT}".Named("NAME"));
            string unknown = Run("{NOPE}, {NOPE_x ? a : b}");
            Check(nestedMany == "2 hits" && nestedOnce == "one hit" && nestedName == "{COUNT} hits" && unknown == "{NOPE}, {NOPE_x ? a : b}" && errorMark.ErrorCount == 0,
                "a token inside another's arguments resolves as in the game's own texts, a name in it shows as it is, and a token with no argument stays",
                nestedMany + " / " + nestedOnce + " / " + nestedName + " / " + unknown);
        }

        /// <summary>
        /// What a translation can do with a name or a label, and with a highlighted one as with a plain one: articles on a
        /// label and not on a name; the gender of the one named; the language's lookup tables; and its own fixes, here
        /// French's "de Alix" to "d'Alix". Each text is put in for the check, then taken out.
        /// </summary>
        private void NounChecks(Map map)
        {
            const string key = "OldWounds.OWTestNoun";
            string Run(string template, params NamedArgument[] args) => WithTexts(new Dictionary<string, string> { [key] = template }, () => CauseText.Fill(key, args));
            TestLogMark errorMark = TestLogMark.ForErrors();
            Noun vex = Noun.Name("Vex", ColoredText.NameColor, Gender.Female);
            string[] asked = new[] { Noun.Label("warg"), Noun.Label("elephant"), vex, Noun.Name("Warg 3", null, Gender.Male) }
                .Select(n => Run("{NAME}, {NAME_indefinite}, {NAME_definite}, {NAME_gender ? he : she}, {NAME_possessive}", n.Named("NAME"))).ToArray();
            string n1 = Named("Vex");
            Check(asked.SequenceEqual(new[] { "warg, a warg, the warg, he, his", "elephant, an elephant, the elephant, he, his", n1 + ", " + n1 + ", " + n1 + ", she, her",
                    "Warg 3, Warg 3, Warg 3, he, his" }) && errorMark.ErrorCount == 0,
                "a label takes the language's articles, a name and a number none, and each its gender", string.Join(" / ", asked));
            string nested = Run("{COUNT_multiple ? {COUNT} by {NAME_definite}, {NAME_gender ? his : her} own : one}", 2.Named("COUNT"), vex.Named("NAME"));
            Pawn pawn = map.mapPawns.FreeColonists.First(p => p.Name != null);
            string live = Run("{PAWN_labelShort} is a {PAWN_humanlike ? person : beast}", Noun.Name(pawn.LabelShort, ColoredText.NameColor, pawn: pawn).Named("PAWN"));
            Check(nested == "2 by " + n1 + ", her own" && live == Named(pawn.LabelShort) + " is a person" && errorMark.ErrorCount == 0,
                "the same inside another's options, and a pawn still there takes what it does in the game's texts", nested + " / " + live);

            string found = null, missed = null, french = null, frenchNested = null, period = null, finished = null;
            WithLanguage(null, new Dictionary<string, string[]> { ["vex"] = new[] { "vex", "Vexa" } }, () =>
            {
                found = Run("by {lookup: {NAME}; owtest; 1}", vex.Named("NAME"));
                return missed = Run("by {lookup: {NAME}; owtest; 1}", Noun.Name("Mara", ColoredText.NameColor).Named("NAME"));
            });
            WithLanguage(new LanguageWorker_French(), new Dictionary<string, string[]>(), () =>
            {
                NamedArgument alix = Noun.Name("Alix", ColoredText.NameColor).Named("NAME");
                french = Run("opération de {NAME}, par {ANIMAL_definite}", alix, Noun.Label("éléphant").Named("ANIMAL"));
                frenchNested = Run("à cause de {CAUSE}", Run("{NAME} (Union)", alix).Named("CAUSE"));
                finished = WithTexts(new Dictionary<string, string> { ["OldWounds.CauseLine"] = "[{CAUSE}]" }, () => CauseText.CauseLine("de Alix"));
                return period = WithTexts(new Dictionary<string, string> { ["OldWounds.OnRecord"] = "moins de {PERIOD}", ["OldWounds.LessThanAnHour"] = "une heure" },
                    () => TimeLine.OnRecord(new OldWoundsSettings(), 1));
            });
            Check(found == "by " + Named("Vexa") && missed == "by " + Named("Mara") && errorMark.ErrorCount == 0,
                "a highlighted name is found in a lookup table, its form highlighted, and one not there stays as it is", found + " / " + missed);
            Check(french == "opération d'" + Named("Alix") + ", par l'éléphant" && frenchNested == "à cause d'" + Named("Alix") + " (Union)"
                && period == "moins d'" + Timed("une heure") && errorMark.ErrorCount == 0,
                "French's own fixes reach a highlighted name, one inside a cause and a highlighted time", french + " / " + frenchNested + " / " + period);
            Check(finished == "[de Alix]", "the cause line leaves a finished sentence unchanged", finished);

            // The last brackets and comma that were in the code: a translation's own.
            string reworded = WithTexts(new Dictionary<string, string> { ["OldWounds.WeaponQuality"] = "{QUALITY} {WEAPON}", ["OldWounds.KindAndFaction"] = "{FACTION}; {KIND}" },
                () => CauseText.Description(new WoundCause
                {
                    evidence = Evidence.Observed, attacker = "Vex", attackerNamed = true, attackerIs = SavedLabel.Of(pawn), attackerFaction = "Red Fang Band",
                    weaponDef = "OWTest_NoSuchGun", weaponLabel = "old rifle", quality = (int)QualityCategory.Good,
                }, null));
            Check(reworded == n1 + " (Red Fang Band; " + pawn.KindLabel + "), with " + QualityCategory.Good.GetLabel() + " old rifle",
                "a translation words a weapon with its quality, and an attacker's kind with its faction", reworded);
        }

        /// <summary>
        /// Placeholders inside a placeholder's options or a function's arguments, as a translation may nest them: what goes
        /// in is never read as the text's own marks, its highlight stays wherever it shows, a form a translation or a table
        /// gives keeps its capitals, and the gender of the one named is the same however it is asked for.
        /// </summary>
        private void TokenChecks(Map map)
        {
            const string key = "OldWounds.OWTestToken";
            string Run(string template, params NamedArgument[] args) => WithTexts(new Dictionary<string, string> { [key] = template }, () => CauseText.Fill(key, args));
            TestLogMark errorMark = TestLogMark.ForErrors();
            string n1 = Named("Vex");

            // A cause with a colon in it, as an operation has, and a name a player gave a colon, a semicolon and braces.
            string operation = CauseText.Description(new WoundCause
            {
                evidence = Evidence.Contextual, context = WoundContext.Operation, operation = new SavedOperation("remove part"), doctor = "Mara", doctorNamed = true,
            }, null);
            NamedArgument cause = operation.Named("CAUSE");
            const string odd = "Vex: the; {NAME}";
            NamedArgument oddName = Noun.Name(odd, ColoredText.NameColor, Gender.Female).Named("NAME");
            Pawn pawn = map.mapPawns.FreeColonists.First(p => p.Name != null);
            const string many = "{COUNT_multiple ? {COUNT} times by {CAUSE} : once}";
            string[] nested =
            {
                Run(many, 3.Named("COUNT"), cause),
                Run(many, 1.Named("COUNT"), cause),
                Run("{NAME_gender ? he, {NAME} : she, {NAME} : it, {NAME}}", oddName),
                Run("{PAWN_humanlike ? person by {CAUSE} : beast by {CAUSE}}", Noun.Name(pawn.LabelShort, pawn: pawn).Named("PAWN"), cause),
                Run("{COUNT_multiple ? {NAME_gender ? his {CAUSE} : her {CAUSE}} : once}", 2.Named("COUNT"), cause, oddName),
                WithLanguage(new LanguageWorker_Russian(), new Dictionary<string, string[]>(),
                    () => Run("{COUNT_numCase ? раз, {CAUSE} : раза, {CAUSE} : раз, {CAUSE}}", 3.Named("COUNT"), cause)),
            };
            Check(operation == "operation by " + Named("Mara") + ": remove part" && nested[0] == "3 times by " + operation && nested[1] == "once"
                && nested[2] == "she, " + Named(odd) && nested[3] == "person by " + operation
                && nested[4] == "her " + operation && nested[5] == "3 раза, " + operation && errorMark.ErrorCount == 0,
                "a colon, a semicolon or a brace in a cause or a name doesn't end the option it is put in", string.Join(" / ", nested));
            Dictionary<string, string[]> forms = new Dictionary<string, string[]>
            {
                ["vex"] = new[] { "vex", "Vexa" }, ["thing"] = new[] { "thing", "Thing" }, ["same"] = new[] { "same", "same" },
                ["a;b"] = new[] { "a;b", "c;d" }, ["old rifle"] = new[] { "old rifle", "new rifle" },
            };
            string[] functions = WithLanguage(null, forms, () => new[]
            {
                Run("{replace: {NAME}; \"Vex\"-\"Rex\"}", oddName),
                Run("{lookup: {NAME}; owtest; 1}", "a;b".Named("NAME")),
                Run("{COUNT_multiple ? {lookup: {NAME}; owtest; 1}; {CAUSE} : once}", 2.Named("COUNT"), "a;b".Named("NAME"), cause),
                Run("{lookup: {replace: {NAME}; \"Rex\"-\"Vex\"}; owtest; 1}", "Rex".Named("NAME")),
            });
            Check(functions.SequenceEqual(new[] { Named("Rex: the; {NAME}"), "c;d", "c;d; " + operation, "Vexa" }) && errorMark.ErrorCount == 0,
                "nor does one end a function's argument, and a function inside another resolves first", string.Join(" / ", functions));

            // An escape ends at the first closing brace. The next separator or placeholder still belongs to the surrounding text.
            NamedArgument name = Noun.Name("Vex", gender: Gender.Female).Named("NAME");
            string[] escaped =
            {
                Run("{{NAME}} / {NAME}", name),
                Run("{replace: {{X}; \"X\"-\"Y\"} / {NAME}", name),
                Run("{NAME_replace ? \"{{X}\"-\"Y\" : \"Vex\"-\"OK\"}", name),
                Run("{NAME_gender ? he : {{X} : it}", name),
                Run("{COUNT_multiple ? {replace: {{X}; \"X\"-\"Y\"} : once}", 2.Named("COUNT")),
                Run("{replace: {{X}; unfinished", name),
            };
            Check(escaped.SequenceEqual(new[] { "{NAME} / Vex", "{Y / Vex", "OK", "{X", "{Y", "{replace: {{X}; unfinished" }) && errorMark.ErrorCount == 0,
                "escaped braces inside functions and choices leave later arguments and placeholders intact", string.Join(" / ", escaped));

            // Capitals: what the translation or the table gives stays, with names highlighted or not; what a lookup has no
            // entry for stays as it was, though Russian's gives it back in lower case.
            foreach (Color? color in new Color?[] { null, ColoredText.NameColor })
            {
                string Shown(string text) => color.HasValue ? text.Colorize(color.Value) : text;
                string Ask(string template, string name) => Run(template, Noun.Name(name, color).Named("NAME"));
                const string lookup = "{lookup: {NAME}; owtest; 1}";
                string[] Asked() => new[]
                {
                    Ask("{replace: {NAME}; \"Vex\"-\"vex\"}", "Vex"), Ask("{NAME_replace ? \"Vex\"-\"vex\"}", "Vex"), Ask(lookup, "thing"), Ask(lookup, "Vex"),
                    Ask(lookup, "Same"), Ask(lookup, "Mara"), Ask("{lookup: {NAME}; owtest; 5}", "Vex"),
                };
                string[] expected = new[] { "vex", "vex", "Thing", "Vexa", "same", "Mara", "Vex" }.Select(Shown).ToArray();
                string[] english = WithLanguage(null, forms, Asked);
                string[] russian = WithLanguage(new LanguageWorker_Russian(), forms, () => Asked().Append(Ask(lookup, "Vex (Red Band)")).ToArray());
                Check(english.SequenceEqual(expected) && russian.SequenceEqual(expected.Append(Shown("Vexa (Red Band)"))) && errorMark.ErrorCount == 0,
                    "a form a translation or a table gives keeps its capitals, and a word with no entry its own, " + (color.HasValue ? "highlighted" : "not highlighted"),
                    string.Join(" / ", english) + " // " + string.Join(" / ", russian));
            }

            // Highlights: each time an argument shows, and on the part of one that a change of form leaves as it was.
            NamedArgument two = 2.Named("COUNT");
            string repeated = Run("{COUNT_multiple ? {CAUSE} + {CAUSE} : none}", two, Noun.Name("Vex", ColoredText.NameColor).Named("CAUSE"));
            string mixed = Run("{COUNT_multiple ? {NAME}, {CAUSE}, {NAME_definite} : none}", two, Noun.Name("Vex", ColoredText.NameColor).Named("NAME"), cause);
            string good = "good".Colorize(Color.green);
            NamedArgument rifle = Run("{WEAPON} ({QUALITY})", "old rifle".Named("WEAPON"), good.Named("QUALITY")).Named("WEAPON");
            string form = WithLanguage(new LanguageWorker_Russian(), forms, () => Run("{NAME}: {lookup: {WEAPON}; owtest; 1}", Noun.Name("Vex", ColoredText.NameColor).Named("NAME"), rifle));
            string replaced = Run("{replace: {WEAPON}; \"old\"-\"very old\"}", rifle);
            Check(repeated == n1 + " + " + n1 && mixed == n1 + ", " + operation + ", " + n1 && form == n1 + ": new rifle (" + good + ")"
                && replaced == "very old rifle (" + good + ")" && errorMark.ErrorCount == 0,
                "a highlight stays each time its name shows, and on a weapon's quality with the weapon in another form", string.Join(" / ", repeated, mixed, form, replaced));

            // Gender, asked for by itself: that of the one named, from the game's own words for it.
            string[] genders = WithTexts(new Dictionary<string, string>
            {
                ["FemaleAnimal"] = "cow", ["OldWounds.Attacker"] = "{NAME_gender}: {NAME}", ["OldWounds.OperationBy"] = "{DOCTOR_gender}, {DOCTOR_gender ? he : she : it}: {DOCTOR}, {OPERATION}",
            }, () =>
            {
                string Asked(Noun noun) => Run("{NAME_gender}, {NAME_gender ? he : she : it}, {NAME_pronoun}", noun.Named("NAME"));
                Gender was = pawn.gender;
                try
                {
                    pawn.gender = Gender.Female;
                    return new[]
                    {
                        Asked(Noun.Name("Vex", ColoredText.NameColor, Gender.Female)), Asked(Noun.Name("Rover", null, Gender.Female, animal: true)), Asked(Noun.Label("warg")),
                        Run("{PAWN_gender}", Noun.Name("Vex", pawn: pawn).Named("PAWN")),
                        CauseText.Description(new WoundCause { evidence = Evidence.Observed, attacker = "Rat 1", attackerIs = SavedLabel.Of(pawn) }, null),
                        CauseText.Description(new WoundCause
                        {
                            evidence = Evidence.Contextual, context = WoundContext.Operation, operation = new SavedOperation("remove part"), doctor = "Lancer 1", doctorNamed = false,
                            doctorIs = SavedLabel.Of(PawnKindDef.Named("Mech_Lancer")),
                        }, null),
                    };
                }
                finally
                {
                    pawn.gender = was;
                }
            });
            string female = Gender.Female.GetLabel();
            string none = Gender.None.GetLabel();
            Check(genders.SequenceEqual(new[] { female + ", she, she", "cow, she, she", Gender.Male.GetLabel() + ", he, he", female, female + ": Rat 1", none + ", it: Lancer 1, remove part" })
                && SavedLabel.Of(PawnKindDef.Named("Muffalo")).Animal && !SavedLabel.Of(pawn).Animal && errorMark.ErrorCount == 0,
                "a gender asked for by itself is that of the one named, as its choices and pronouns have it, and a label's its word's", string.Join(" / ", genders));

            // The preview keeps its example across draws. Invalidate its description around the temporary translation.
            WoundCause sample = (WoundCause)AccessTools.Field(typeof(SettingsWindow), "SampleCause").GetValue(null);
            try
            {
                sample.cachedLanguage = null;
                string preview = WithTexts(new Dictionary<string, string>
                {
                    ["OldWounds.AttackerDetails"] = "{NAME} ({NAME_gender ? male : female}, {NAME_gender ? M : F : N}, {NAME_pronoun}) {DETAILS}",
                }, () => Strip((string)AccessTools.Method(typeof(SettingsWindow), "SampleCauseLine").Invoke(null, null)));
                Check(preview.Contains("Vex (female, F, she)") && errorMark.ErrorCount == 0,
                    "the preview uses Vex's gender for both choices and for her pronoun", preview);
                SavedLabel missing = SavedLabel.Of(null, Gender.Female);
                Check(missing.Gender == Gender.Female && missing.Now == null, "the example keeps its gender even without the gunner kind");
            }
            finally
            {
                sample.cachedLanguage = null;
            }
        }

        /// <summary>
        /// A weapon quality the game can't label, as one a removed mod added: the game's own label throws for it. Yan's
        /// cut, given such a cause, still shows it, the weapon without a quality, and nothing is logged.
        /// </summary>
        private void UnknownQualityCheck(Map map)
        {
            Pawn yan = MakeColonist("Yan", map);
            BodyPartRecord leg = PartNamed(yan, "Leg");
            List<Hediff> before = yan.health.hediffSet.hediffs.ToList();
            yan.TakeDamage(Plain(DamageDefOf.Cut, 2f, null, leg));
            Hediff cut = yan.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
            if (!Check(cut != null, "Yan has a cut on the leg"))
            {
                return;
            }
            OldWounds.WoundCauses.Set(cut, new WoundCause
            {
                evidence = Evidence.Observed, attacker = "Vex", attackerNamed = true, weaponDef = "OWTest_NoSuchGun", weaponLabel = "old rifle",
                quality = (int)QualityCategory.Legendary + 3, tick = Find.TickManager.TicksGame,
            });
            TestLogMark errorMark = TestLogMark.ForErrors();
            string tip = Tip(cut, yan);
            Check(tip.Contains("Cause: Vex, with old rifle") && !tip.Contains("old rifle (") && errorMark.ErrorCount == 0,
                "a weapon quality the game can't label is left out, and the tooltip still shows the cause, with nothing logged", tip);
            // One beyond the byte the game keeps a quality in, as from a damaged save, would wrap round to "good".
            if (Cause(cut) is WoundCause wrapped)
            {
                wrapped.quality = byte.MaxValue + 1 + (int)QualityCategory.Good;
            }
            tip = Tip(cut, yan);
            Check(tip.Contains("Cause: Vex, with old rifle") && !tip.Contains("old rifle (") && errorMark.ErrorCount == 0,
                "a weapon quality beyond the game's range is left out too, not wrapped round to another", tip);
            // Gone before the save, which then holds no cause the game couldn't have recorded.
            yan.health.RemoveHediff(cut);
        }

        private const string SwitchKey = "OldWounds.Settings.HighlightTime";

        /// <summary>
        /// The page in a window too short for it, as at a large UI scale or in a translation that takes more lines, with a
        /// switch's label too long for the labels' column, as a translation's could be: the page scrolls, and the label
        /// takes more of its row. The label is a keyed string put in for the check, then put back.
        /// </summary>
        private void OpenShortPage()
        {
            Dictionary<string, LoadedLanguage.KeyedReplacement> keyed = LanguageDatabase.activeLanguage.keyedReplacements;
            keyed.TryGetValue(SwitchKey, out savedSwitchLabel);
            keyed[SwitchKey] = new LoadedLanguage.KeyedReplacement { key = SwitchKey, value = "Highlight the time since in the color for times" };
            SettingsWindow.Scroll = Vector2.zero;
            shortPage = new ShortSettingsWindow();
            Find.WindowStack.Add(shortPage);
        }

        private void ShortPageChecks()
        {
            Vector2 size = SettingsWindow.LastSize;
            Rect reset = SettingsWindow.LastControls.TryGetValue("reset", out Rect r) ? r : default;
            Rect window = shortPage.windowRect;
            Rect shown = SettingsWindow.LastResetOnScreen;
            Check(Find.WindowStack.IsOpen(shortPage) && SettingsWindow.LastScrolls && SettingsWindow.LastHeight > size.y
                && reset.yMax <= SettingsWindow.LastHeight && reset.xMax <= size.x - GenUI.ScrollBarWidth && shown.y >= window.yMax,
                "in a window too short for it, the page scrolls, its reset button below the window until scrolled to",
                "contents " + SettingsWindow.LastHeight + " high in " + size + "; reset " + reset + ", on screen " + shown + "; window " + window);
            Check(shortPage.labelWidth > LabelColumn - 24f && shortPage.labelRoom >= shortPage.labelWidth,
                "a switch's label too long for the labels' column takes more of its row, on one line",
                "label " + shortPage.labelWidth + " wide, room for " + shortPage.labelRoom);
            // As far down as it goes, as the player would scroll it.
            SettingsWindow.Scroll = new Vector2(0f, SettingsWindow.LastHeight - size.y);
        }

        private void ScrolledPageChecks()
        {
            try
            {
                Rect window = shortPage.windowRect;
                Rect shown = SettingsWindow.LastResetOnScreen;
                Check(shown.y >= window.y && shown.yMax <= window.yMax && shown.x >= window.x && shown.xMax <= window.xMax,
                    "scrolled to the bottom, the reset button shows in the window",
                    "on screen " + shown + "; window " + window);
            }
            finally
            {
                shortPage.Close(doCloseSound: false);
                SettingsWindow.Scroll = Vector2.zero;
                Dictionary<string, LoadedLanguage.KeyedReplacement> keyed = LanguageDatabase.activeLanguage.keyedReplacements;
                if (savedSwitchLabel != null)
                {
                    keyed[SwitchKey] = savedSwitchLabel;
                }
                else
                {
                    keyed.Remove(SwitchKey);
                }
            }
        }

        // Labels longer than English's, as a translation's may be, for each part of the page that has a usual width.
        private static readonly Dictionary<string, string> LongLabels = new Dictionary<string, string>
        {
            ["OldWounds.Settings.Age"] = "How old the pawn was at the time",
            ["OldWounds.Settings.Precision"] = "How precisely to show the time since injury",
            ["OldWounds.Settings.Separator"] = "Text between the parts of the time line",
            ["OldWounds.Settings.SinceAndDate"] = "How long ago it was, then the date in brackets",
            ["OldWounds.Settings.Decimal"] = "One unit with a decimal fraction, as the game has it elsewhere, \"{EXAMPLE}\"",
            ["OldWounds.Settings.SeparatorDefault"] = "As the language has it",
            ["OldWounds.Settings.Reset"] = "Put every setting back as it came",
        };

        private Dictionary<string, LoadedLanguage.KeyedReplacement> savedLabels;
        private ShortSettingsWindow longPage;

        /// <summary>The page in a window of its usual size, with the long labels, which are put back after.</summary>
        private void OpenLongPage()
        {
            Dictionary<string, LoadedLanguage.KeyedReplacement> keyed = LanguageDatabase.activeLanguage.keyedReplacements;
            savedLabels = LongLabels.Keys.ToDictionary(k => k, k => keyed[k]);
            foreach (KeyValuePair<string, string> label in LongLabels)
            {
                keyed[label.Key] = new LoadedLanguage.KeyedReplacement { key = label.Key, value = label.Value };
            }
            longPage = new ShortSettingsWindow { size = new Vector2(900f, 700f) };
            Find.WindowStack.Add(longPage);
        }

        private void LongPageChecks()
        {
            try
            {
                Dictionary<string, Rect> controls = SettingsWindow.LastControls;
                Vector2 size = SettingsWindow.LastSize;
                Text.Font = GameFont.Small;
                // The room each label has in its control: beside the checkbox, or in the button.
                (string control, string key, float beside)[] labels =
                {
                    ("show.Age", "OldWounds.Settings.Age", 24f), ("separatorDefault", "OldWounds.Settings.SeparatorDefault", 0f), ("reset", "OldWounds.Settings.Reset", 0f),
                    ("style", "OldWounds.Settings.SinceAndDate", 0f),
                };
                List<string> cut = labels.Where(l => !controls.TryGetValue(l.control, out Rect r) || r.width - l.beside < Text.CalcSize(l.key.Translate()).x)
                    .Select(l => l.control + " " + (controls.TryGetValue(l.control, out Rect r) ? r.width : 0f) + " for " + Text.CalcSize(l.key.Translate()).x).ToList();
                string longest = "OldWounds.Settings.Decimal".Translate(TimeLine.Period(SettingsWindow.SampleTicksAgo, SincePrecision.Decimal).Named("EXAMPLE"));
                if (controls["precision"].width < Text.CalcSize(longest).x)
                {
                    cut.Add("precision " + controls["precision"].width + " for " + Text.CalcSize(longest).x);
                }
                // These two labels have the full column to themselves, with no checkbox beside the text.
                Rect column = controls["show.Age"];
                foreach (string key in new[] { "OldWounds.Settings.Precision", "OldWounds.Settings.Separator" })
                {
                    string label = key.Translate();
                    Vector2 single = Text.CalcSize(label);
                    float height = Text.CalcHeight(label, column.width);
                    Check(single.x > LabelColumn && single.x <= column.width && height <= single.y && height <= column.height,
                        key + " fits on one line in the wider column", single + " in " + column + " takes " + height);
                }
                float left = controls["style"].xMin;
                Check(cut.Count == 0 && controls["show.Age"].width > LabelColumn && new[] { "show.Time", "show.Place", "highlightNames", "highlightTime" }.All(c => controls[c].width == controls["show.Age"].width)
                    && controls["precision"].xMin == left && controls["separator"].xMin == left && left >= controls["show.Age"].xMax
                    && controls.Values.All(r => r.xMin >= 0f && r.xMax <= size.x),
                    "with a translation's longer labels, the labels' column and the buttons widen to fit them, still in line and inside the page",
                    string.Join("; ", cut) + " / " + string.Join(", ", controls));
            }
            finally
            {
                longPage.Close(doCloseSound: false);
                Dictionary<string, LoadedLanguage.KeyedReplacement> keyed = LanguageDatabase.activeLanguage.keyedReplacements;
                foreach (KeyValuePair<string, LoadedLanguage.KeyedReplacement> label in savedLabels)
                {
                    keyed[label.Key] = label.Value;
                }
            }
        }

        // The labels' column, as the page lays it out, which the switches keep where their labels fit.
        private const float LabelColumn = 200f;

        /// <summary>The settings page in a window too short for it, or of another size; it measures the long switch label as drawn.</summary>
        private sealed class ShortSettingsWindow : Window
        {
            internal float labelWidth = -1f;
            internal float labelRoom = -1f;

            internal Vector2 size = new Vector2(520f, 340f);

            public override Vector2 InitialSize => size;

            public override void DoWindowContents(Rect inRect)
            {
                LoadedModManager.GetMod<OldWoundsMod>().DoSettingsWindowContents(inRect);
                if (SettingsWindow.LastControls.TryGetValue("highlightTime", out Rect check))
                {
                    Text.Font = GameFont.Small;
                    labelWidth = Text.CalcSize(SwitchKey.Translate()).x;
                    labelRoom = check.width - 24f;
                }
            }
        }

        private sealed class PageClick
        {
            internal string control;
            internal string what;
            // What to set first, with the page drawn again before the click.
            internal Action prepare;
            // Null when the click did what it should, else what is wrong.
            internal Func<string> verify;
            // The preview's first line once the page is drawn again after that.
            internal string preview;
            // A screenshot to take after it, with -owtestshots.
            internal string shot;
        }

        private PageClick[] PageClicks()
        {
            OldWoundsSettings s = OldWoundsMod.Settings;
            string date = GenDate.DateFullStringAt(SettingsWindow.SampleAbsTicks, Vector2.zero);
            string since = Timed("1 year, 2 quadrums") + " ago";
            return new[]
            {
                new PageClick
                {
                    control = "down.0", what = "the first row's down arrow",
                    verify = () => s.order.SequenceEqual(new[] { TimeLinePart.Age, TimeLinePart.Time, TimeLinePart.Place }) ? null : string.Join(", ", s.order),
                    preview = "Age 34 · " + date + " (" + since + ") · at New Hope",
                },
                new PageClick
                {
                    control = "up.1", what = "the second row's up arrow",
                    verify = () => s.order.SequenceEqual(new[] { TimeLinePart.Time, TimeLinePart.Age, TimeLinePart.Place }) ? null : string.Join(", ", s.order),
                },
                new PageClick
                {
                    control = "up.2", what = "the last row's up arrow",
                    verify = () => s.order.SequenceEqual(new[] { TimeLinePart.Time, TimeLinePart.Place, TimeLinePart.Age }) ? null : string.Join(", ", s.order),
                    preview = date + " (" + since + ") · at New Hope · age 34",
                },
                new PageClick
                {
                    control = "separatorDefault", what = "the separator's default button, with a separator of the player's own", prepare = () => s.separator = " | ",
                    verify = () => s.separator == null ? null : "still \"" + s.separator + "\"",
                    preview = date + " (" + since + ") · at New Hope · age 34",
                },
                new PageClick
                {
                    control = "show.Place", what = "the Where switch",
                    verify = () => !s.showPlace ? null : "still shown",
                    preview = date + " (" + since + ") · age 34",
                },
                new PageClick
                {
                    control = "show.Age", what = "the Age switch",
                    verify = () => !s.showAge ? null : "still shown",
                    preview = date + " (" + since + ")",
                },
                new PageClick
                {
                    control = "precision", what = "the time since button, then each choice in its menu,",
                    verify = () => Choose(() => s.precision, SincePrecision.OneUnit, (SincePrecision.TwoUnits, "Two units, as \"1 year, 2 quadrums\""),
                        (SincePrecision.OneUnit, "Largest unit only, as \"1 year\""), (SincePrecision.Decimal, "Decimal, as \"1.6 years\"")),
                    preview = date + " (" + Timed("1 year") + " ago)",
                    shot = "settings-page-changed.png",
                },
                new PageClick
                {
                    control = "style", what = "the time style button, then each choice in its menu,",
                    verify = () => Choose(() => s.timeStyle, TimeStyle.SinceAndDate, (TimeStyle.DateAndSince, "Date (time since)"),
                        (TimeStyle.SinceAndDate, "Time since (date)"), (TimeStyle.DateOnly, "Date only"), (TimeStyle.SinceOnly, "Time since only")),
                    preview = Timed("1 year") + " ago (" + date + ")",
                },
                new PageClick
                {
                    control = "highlightNames", what = "the names' highlight switch",
                    verify = () => !s.highlightNames && !SettingsWindow.LastPreviewCause.Contains(NameHex) ? null : Show(s) + "; " + SettingsWindow.LastPreviewCause,
                },
                new PageClick
                {
                    control = "highlightTime", what = "the time's highlight switch",
                    verify = () => !s.highlightTime && !SettingsWindow.LastPreview.Any(l => l != null && l.Contains(TimeHex))
                        ? null : Show(s) + "; " + string.Join(" / ", SettingsWindow.LastPreview),
                },
                new PageClick
                {
                    control = "show.Time", what = "the When switch",
                    verify = () => !s.showTime ? null : "still shown",
                },
                new PageClick
                {
                    control = "highlightTime", what = "the time's highlight switch, dimmed with the time off",
                    verify = () => !s.highlightTime ? null : "it turned on",
                },
                new PageClick
                {
                    control = "style", what = "the time style button, dimmed with the time off",
                    verify = () => Find.WindowStack.WindowOfType<FloatMenu>() == null && !s.showTime ? null : "a menu opened",
                },
                new PageClick
                {
                    control = "reset", what = "the reset button",
                    verify = () => s.IsDefault && SettingsWindow.LastPreview.FirstOrDefault() == date + " (" + Timed("1 year, 2 quadrums") + " ago) · age 34 · at New Hope"
                        ? null : Show(s) + "; preview: " + string.Join(" / ", SettingsWindow.LastPreview),
                },
            };
        }

        /// <summary>
        /// Takes each choice in the menu a click opened, as a click on it does: the one set already only once another is, so
        /// that each has something to change, and <paramref name="last"/>, the one to leave set, at the end. Null when the
        /// menu reads as expected, with every choice there is, and each set what its label says, else what is wrong.
        /// </summary>
        private static string Choose<T>(Func<T> chosen, T last, params (T choice, string label)[] expected) where T : struct, Enum
        {
            if (!(Find.WindowStack.WindowOfType<FloatMenu>() is FloatMenu menu))
            {
                return "no menu opened";
            }
            List<FloatMenuOption> options = (List<FloatMenuOption>)AccessTools.Field(typeof(FloatMenu), "options").GetValue(menu);
            if (!expected.Select(e => e.choice).OrderBy(c => c).SequenceEqual(Enum.GetValues<T>().OrderBy(c => c)))
            {
                return "the check doesn't expect each choice there is: " + string.Join(", ", Enum.GetNames<T>());
            }
            if (!options.Select(o => o.Label).SequenceEqual(expected.Select(e => e.label)))
            {
                return "the menu reads " + string.Join(" / ", options.Select(o => o.Label)) + ", not " + string.Join(" / ", expected.Select(e => e.label));
            }
            T was = chosen();
            foreach ((T choice, string label) in expected.OrderBy(e => e.choice.Equals(last) ? 2 : e.choice.Equals(was) ? 1 : 0))
            {
                T before = chosen();
                if (before.Equals(choice))
                {
                    return label + " was set already, so picking it would show nothing";
                }
                options.Single(o => o.Label == label).Chosen(false, menu);
                if (!chosen().Equals(choice))
                {
                    return label + ", picked with " + before + " set, left " + chosen() + ", not " + choice;
                }
            }
            return null;
        }

        // The clicks, one step a frame, through the game's own input, as a player's mouse gives it: the mouse goes to the
        // control's center and presses, then lets go. Each frame the engine runs what was posted to the main thread, then
        // reads the mouse's buttons, then updates the game, so each change is posted from here for the next frame. After
        // the release the page gets a few frames to take it and draw again. A menu a click opened is closed after its
        // check, so it doesn't take the next click. Then the preview, drawn again, has to follow. Returns true once every
        // click is done, or one wasn't taken.
        private bool ClickStep()
        {
            if (clickIndex >= clicks.Length)
            {
                return true;
            }
            PageClick click = clicks[clickIndex];
            switch (clickPhase)
            {
                case 0:
                    if (click.prepare != null)
                    {
                        click.prepare();
                        click.prepare = null;
                        clickPhase = 5;
                        frames = 0;
                        return false;
                    }
                    if (mainThread == null || !SettingsWindow.LastControls.TryGetValue(click.control, out Rect control))
                    {
                        Check(false, "the harness can click " + click.what, mainThread == null ? "no main-thread context to post to" : "the page drew no " + click.control);
                        clickIndex = clicks.Length;
                        return true;
                    }
                    Vector2 down = clickAt = MouseAt(control);
                    clickUi = UiAt(control);
                    // The game is paused under the page, but a message could still come, and take the click.
                    ClearMessages(log: true);
                    mainThread.Post(_ =>
                    {
                        EngineInput.QueueMouseMove(down);
                        EngineInput.QueueMouseButton(0, true, down);
                    }, null);
                    clickPhase = 1;
                    frames = 0;
                    return false;
                case 1:
                    if (EngineMouse.current.leftButton.isPressed)
                    {
                        Window over = Find.WindowStack.GetWindowAt(clickUi);
                        pressedOver = over == null ? "none" : over == dialog ? "the page" : over.GetType().Name + " " + over.windowRect;
                        Vector2 up = clickAt;
                        mainThread.Post(_ => EngineInput.QueueMouseButton(0, false, up), null);
                        clickPhase = 2;
                        frames = 0;
                    }
                    else if (++frames > 60)
                    {
                        Check(false, "the game took the click on " + click.what, "the mouse button was never down after 60 frames");
                        clickIndex = clicks.Length;
                        return true;
                    }
                    return false;
                case 2:
                    if (EngineMouse.current.leftButton.isPressed)
                    {
                        if (++frames > 60)
                        {
                            Check(false, "the game took the click on " + click.what, "the mouse button was still down after 60 frames");
                            clickIndex = clicks.Length;
                            return true;
                        }
                        return false;
                    }
                    clickPhase = 3;
                    frames = 0;
                    return false;
                case 3:
                    if (++frames < 3)
                    {
                        return false;
                    }
                    string wrong = click.verify();
                    if (wrong != null)
                    {
                        // Where the control is now, where the click went, and the windows over it, topmost first.
                        wrong += "; the control at " + (SettingsWindow.LastControls.TryGetValue(click.control, out Rect now) ? MouseAt(now).ToString() : "none")
                            + ", clicked at " + clickAt + ", under the mouse at the press " + pressedOver + ", windows " + string.Join(", ", Find.WindowStack.Windows.Reverse().Select(w => w.GetType().Name));
                    }
                    Check(wrong == null, "clicking " + click.what + " on the settings page does what it says", wrong);
                    if (click.shot != null && shots != null)
                    {
                        Shot(click.shot);
                    }
                    clickPhase = 4;
                    frames = 0;
                    return false;
                case 5:
                    // The page draws what was set first, before the click.
                    if (++frames >= 3)
                    {
                        clickPhase = 0;
                    }
                    return false;
                default:
                    if (++frames < 3)
                    {
                        return false;
                    }
                    Find.WindowStack.TryRemove(typeof(FloatMenu), doCloseSound: false);
                    if (click.preview != null)
                    {
                        string line = SettingsWindow.LastPreview.FirstOrDefault();
                        Check(line == click.preview, "the page's preview follows " + click.what, line + " / expected " + click.preview);
                    }
                    clickIndex++;
                    clickPhase = 0;
                    return false;
            }
        }

        // The center of a control of the open settings page, given from the page's corner, as the game's input takes the
        // mouse: in the game window's pixels, from its bottom left corner.
        private Vector2 MouseAt(Rect control)
        {
            Vector2 ui = UiAt(control);
            return new Vector2(ui.x * Prefs.UIScale, (UI.screenHeight - ui.y) * Prefs.UIScale);
        }

        // The same center, as the game's windows place themselves: in UI units, from the screen's top left.
        private Vector2 UiAt(Rect control) => dialog.windowRect.position + PageOffset + control.center;

        // The game draws each message on screen as a window over every other, the newest at the top left and the older
        // ones below it, until it fades after 13 seconds.
        private static void ClearMessages(bool log)
        {
            if (log && AccessTools.Field(typeof(Messages), "liveMessages")?.GetValue(null) is List<Message> live && live.Count > 0)
            {
                Log.Message(P + "cleared " + live.Count + " message(s) still on screen, over the settings page: " + string.Join(" / ", live.Select(m => m.text)));
            }
            Messages.Clear();
        }

        private static void Shot(string name)
        {
            string path = Path.Combine(GenCommandLine.TryGetCommandLineArg("owtestshots", out string folder) ? folder : GenFilePaths.SaveDataFolderPath, name);
            ScreenCapture.CaptureScreenshot(path);
            Log.Message(P + "screenshot: " + path);
        }

        // ----- main: how Old Wounds handles each condition def the game loaded

        // Core and the expansions, whose conditions are in the reviewed list.
        private static readonly string[] OfficialPackages =
        {
            "ludeon.rimworld", "ludeon.rimworld.royalty", "ludeon.rimworld.ideology", "ludeon.rimworld.biotech", "ludeon.rimworld.anomaly",
            "ludeon.rimworld.odyssey",
        };

        // The mods every run loads besides those: with any other, a difference is logged, not failed, as that mod may
        // change an official def.
        private static readonly string[] TestPackages = { "brrainz.harmony", "githubcreaker.oldwounds", "owtest.harness" };

        // Each condition def the game loaded, one per line, as the reviewed list has them but for its last column, needs;
        // The runner keeps it in its results as <config>-coverage.tsv.
        private static string CoverageFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "owtest-coverage.tsv");

        /// <summary>
        /// How Old Wounds handles a condition def, from the def alone, by capture's own rules: "recorded", a wound that
        /// gets a cause; "recorded, can be hidden", one that gets a hidden marker instead if it is hidden when added;
        /// "sentence", another condition, which shows the game's sentence where an addition gave it one; "nothing",
        /// another condition that can be hidden, which shows no sentence.
        /// </summary>
        private static string Handling(HediffDef def)
        {
            bool hidden = OldWounds.Capture.CanBeHidden(def);
            if (OldWounds.Capture.EligibleDef(def))
            {
                return hidden ? "recorded, can be hidden" : "recorded";
            }
            return hidden ? "nothing" : "sentence";
        }

        /// <summary>
        /// The reviewed list, built into the harness from coverage.tsv beside it: package, <c>defName</c>, class,
        /// handling, "wound" where the game shows the condition as a wound, else "-", and needs: "-", or the packages the
        /// def is loaded with only, any one of them, separated by |, as the <c>MayRequire</c> or <c>MayRequireAnyOf</c>
        /// in its XML gives. Lines starting with # are comments.
        /// </summary>
        /// <summary>
        /// The tested mods' wounds: for each mod in coverage-mods.tsv that is loaded, each of its conditions that Old Wounds
        /// records or that the game shows as a wound, against that list, so that an update of the mod that adds a kind of
        /// wound, or makes a condition one, fails until the list is reviewed again. Its other conditions get no cause and
        /// are only counted, above: an update that adds a buff fails nothing. The mods it checks.
        /// </summary>
        private HashSet<string> ModCoverageChecks(List<string[]> rows, List<string> running)
        {
            List<string[]> lines = ReviewedCoverage("coverage-mods.tsv").Select(l => l.Split('\t')).ToList();
            HashSet<string> mods = new HashSet<string>(lines.Where(f => f.Length == 6).Select(f => f[0]));
            foreach (string mod in mods.Where(running.Contains).OrderBy(m => m, StringComparer.Ordinal))
            {
                Dictionary<string, string> now = rows.Where(r => r[0] == mod && (r[3].StartsWith("recorded", StringComparison.Ordinal) || r[4] == "wound"))
                    .ToDictionary(r => r[1], r => string.Join("\t", r));
                // A line with "-" for its def says the mod has none.
                Dictionary<string, string> reviewed = lines.Where(f => f.Length == 6 && f[0] == mod && f[1] != "-" && (f[5] == "-" || f[5].Split('|').Any(running.Contains)))
                    .GroupBy(f => f[1]).ToDictionary(g => g.Key, g => string.Join("\t", g.First().Take(5)));
                List<string> differences = now.Where(n => !reviewed.ContainsKey(n.Key)).Select(n => "new: " + n.Value)
                    .Concat(reviewed.Where(r => !now.ContainsKey(r.Key)).Select(r => "gone: " + r.Value))
                    .Concat(now.Where(n => reviewed.TryGetValue(n.Key, out string was) && was != n.Value).Select(n => "changed: " + reviewed[n.Key] + " -> " + n.Value))
                    .ToList();
                Check(differences.Count == 0 && lines.All(f => f.Length == 6),
                    (now.Count == 0 ? "as the reviewed list says, " + mod + " defines no condition that Old Wounds records or the game shows as a wound"
                        : (now.Count == 1 ? "the one condition " : "each of the " + now.Count + " conditions ") + mod
                        + " defines that Old Wounds records or the game shows as a wound is in the reviewed list, handled as it says"),
                    differences.Count + " difference(s)" + (lines.Any(f => f.Length != 6) ? ", and lines without six fields" : "") + ": "
                    + string.Join(" / ", differences.Take(20)));
            }
            return mods;
        }

        private static List<string> ReviewedCoverage(string resource = "coverage.tsv")
        {
            using (Stream stream = typeof(OWTestComponent).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null)
                {
                    return new List<string>();
                }
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r'))
                        .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToList();
                }
            }
        }

        private static List<string> RunningMods() =>
            LoadedModManager.RunningModsListForReading.Select(m => m.PackageId.ToLowerInvariant()).ToList();

        /// <summary>The mods loaded besides the game, its expansions and those every test needs.</summary>
        private static List<string> OtherMods() =>
            RunningMods().Where(id => !OfficialPackages.Contains(id) && !TestPackages.Contains(id)).ToList();

        /// <summary>
        /// Every condition def Core and the loaded expansions define, with how Old Wounds handles it, against the reviewed
        /// list, so that a game update that adds or removes a condition, or changes one's class or whether it can be
        /// hidden, fails until the list is reviewed again. Another mod's conditions are counted, not checked, so that
        /// adding a mod doesn't fail the run; one the game shows as a wound but that gets no cause is named for review.
        /// Defs only: no pawn and nothing of the save.
        /// </summary>
        private void CoverageChecks()
        {
            List<string> running = RunningMods();
            HashSet<string> loaded = new HashSet<string>(running.Where(id => OfficialPackages.Contains(id)));
            List<string> otherMods = OtherMods();
            List<string[]> rows = DefDatabase<HediffDef>.AllDefsListForReading
                .Select(d => new[]
                {
                    d.modContentPack?.PackageId?.ToLowerInvariant() ?? "-", d.defName, d.hediffClass?.FullName ?? "-", Handling(d),
                    d.displayWound ? "wound" : "-",
                })
                .OrderBy(r => r[0], StringComparer.Ordinal).ThenBy(r => r[1], StringComparer.Ordinal).ToList();
            File.WriteAllLines(CoverageFile, rows.Select(r => string.Join("\t", r)));

            Dictionary<string, string> now = rows.Where(r => loaded.Contains(r[0])).ToDictionary(r => r[0] + "\t" + r[1], r => string.Join("\t", r));
            Dictionary<string, string> reviewed = new Dictionary<string, string>();
            int malformed = 0;
            foreach (string line in ReviewedCoverage())
            {
                string[] fields = line.Split('\t');
                if (fields.Length != 6)
                {
                    malformed++;
                }
                else if (loaded.Contains(fields[0]) && (fields[5] == "-" || fields[5].Split('|').Any(loaded.Contains)))
                {
                    reviewed[fields[0] + "\t" + fields[1]] = string.Join("\t", fields.Take(5));
                }
            }
            List<string> differences = now.Where(n => !reviewed.ContainsKey(n.Key)).Select(n => "new: " + n.Value)
                .Concat(reviewed.Where(r => !now.ContainsKey(r.Key)).Select(r => "gone: " + r.Value))
                .Concat(now.Where(n => reviewed.TryGetValue(n.Key, out string was) && was != n.Value).Select(n => "changed: " + reviewed[n.Key] + " -> " + n.Value))
                .ToList();
            string what = "each of the " + now.Count + " conditions " + string.Join(", ", OfficialPackages.Where(loaded.Contains))
                + " define is in the reviewed list, handled as it says";
            string detail = reviewed.Count == 0 ? "no reviewed list"
                : differences.Count + " difference(s)" + (malformed > 0 ? ", " + malformed + " line(s) without six fields" : "") + ": "
                    + string.Join(" / ", differences.Take(20));
            if (otherMods.Count == 0)
            {
                Check(reviewed.Count > 0 && malformed == 0 && differences.Count == 0, what, detail);
            }
            else if (differences.Count > 0)
            {
                Log.Message(P + "NOTE coverage, with " + string.Join(", ", otherMods) + " loaded: " + detail);
            }

            List<string[]> others = rows.Where(r => !OfficialPackages.Contains(r[0])).ToList();
            Log.Message(P + "coverage: " + others.Count + " condition(s) from other mods"
                + (others.Count > 0 ? ": " + string.Join(", ", others.GroupBy(r => r[3]).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Count() + " " + g.Key)) : ""));
            HashSet<string> reviewedMods = ModCoverageChecks(rows, running);
            foreach (string[] r in others.Where(r => !reviewedMods.Contains(r[0]) && r[4] == "wound" && !r[3].StartsWith("recorded", StringComparison.Ordinal)))
            {
                Log.Message(P + "NOTE coverage: " + r[1] + " (" + r[0] + ", " + r[2] + ") is shown as a wound, but gets no cause; review it");
            }
        }

        // ----- preview: a scene for the Workshop's preview image, made with game --preview

        // A colonist who lost her left leg to a raider's rifle at New Hope, with scars from the same fight higher up;
        // then the game's clock moves on a year and a half, so the wounds' tooltips say how long ago. The leg's row is
        // the health tab's last, as it lists the lowest parts last, so its tooltip covers no other row. Selected, with
        // the camera on her, and dev mode off, as a player has it.
        private Pawn PreviewScene()
        {
            Map map = Find.CurrentMap;
            Faction enemy = Find.FactionManager.FirstFactionOfDef(FactionDefOf.Pirate) ?? Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false);
            if (!Check(enemy != null, "the world has an enemy faction for the scene"))
            {
                return null;
            }
            enemy.Name = "Red Fang Band";
            if (map.Parent is Settlement home)
            {
                home.Name = "New Hope";
            }
            PawnKindDef gunner = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner") ?? MemberKind(enemy);
            Pawn vex = PawnGenerator.GeneratePawn(new PawnGenerationRequest(gunner, enemy, forceGenerateNewPawn: true, canGeneratePawnRelations: false, forceNoGear: true));
            vex.Name = new NameTriple("Vex", "Vex", "Moreau");
            Find.WorldPawns.PassToWorld(vex, PawnDiscardDecideMode.KeepForever);

            Pawn hana = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, fixedBiologicalAge: 34f, fixedChronologicalAge: 34f, fixedGender: Gender.Female));
            hana.Name = new NameTriple("Hana", "Hana", "Ito");
            hana.health.Reset();
            GenSpawn.Spawn(hana, CellFinder.RandomClosewalkCellNear(map.Center, map, 4), map);

            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            BodyPartRecord leg = PartNamed(hana, "Leg");
            float damage = PastHealth(hana, leg);
            DamageInfo shot = new DamageInfo(DamageDefOf.Bullet, damage, 2f, -1f, vex, leg, rifle, weaponQuality: QualityCategory.Good);
            shot.SetAllowDamagePropagation(false);
            hana.TakeDamage(shot);
            Hediff_MissingPart missingLeg = MissingPart(hana, leg);
            Check(missingLeg != null && Cause(missingLeg)?.Attacker == "Vex", "Vex's shot takes Hana's leg off");
            if (missingLeg != null)
            {
                missingLeg.IsFresh = false;
            }
            Scar(hana, hana.RaceProps.body.AllParts.Last(p => p.def.defName == "Arm"), "Gunshot", DamageDefOf.Bullet, vex, rifle);
            BodyPartRecord head = PartNamed(hana, "Head");
            Scar(hana, head, "Cut", DamageDefOf.Cut, vex, null);
            // With -owpreviewgrouped (game --preview --grouped): two more cut scars on her head, from later fights a
            // quadrum apart, Rook's knife and Vex's gladius, all three as painful, so that the health tab lists them in
            // one row, as the game does wounds with one label and another mod can wounds of one kind. The clock's jump
            // below is shorter by as much, so the leg's time since stays the image's.
            bool grouped = GenCommandLine.CommandLineArgPassed("owpreviewgrouped");
            int later = 0;
            if (grouped)
            {
                Pawn rook = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(enemy), enemy, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, forceNoGear: true));
                rook.Name = new NameTriple("Rook", "Rook", "Varga");
                Find.WorldPawns.PassToWorld(rook, PawnDiscardDecideMode.KeepForever);
                foreach ((Pawn by, string weapon) in new[] { (rook, "MeleeWeapon_Knife"), (vex, "MeleeWeapon_Gladius") })
                {
                    Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + GenDate.TicksPerQuadrum);
                    later += GenDate.TicksPerQuadrum;
                    Scar(hana, head, "Cut", DamageDefOf.Cut, by, ThingDef.Named(weapon));
                }
                foreach (Hediff cut in hana.health.hediffSet.hediffs.Where(h => h.Part == head && h.def.defName == "Cut"))
                {
                    cut.TryGetComp<HediffComp_GetsPermanent>()?.SetPainCategory(PainCategory.LowPain);
                }
            }

            // A year, two quadrums, three days and five hours on.
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + SettingsWindow.SampleTicksAgo - later);
            Prefs.DevMode = false;
            // Half as large again, so the tooltip reads in the preview image: game --preview opens a window large enough
            // for it. Set here, as the game takes no scale from Prefs.xml for a window of that size.
            Prefs.UIScale = 1.5f;
            foreach (Letter letter in Find.LetterStack.LettersListForReading.ToList())
            {
                Find.LetterStack.RemoveLetter(letter);
            }
            Find.Selector.ClearSelection();
            Find.Selector.Select(hana, playSound: false);
            CameraJumper.TryJump(new GlobalTargetInfo(hana), CameraJumper.MovementMode.Cut);
            if (missingLeg != null)
            {
                Log.Message(P + "the missing leg's tooltip: " + Tip(missingLeg, hana).Replace("\n", " / "));
            }
            if (grouped)
            {
                List<Hediff> cuts = hana.health.hediffSet.hediffs.Where(h => h.Part == head && h.def.defName == "Cut").ToList();
                // By when each was made: Vex's, with the leg; then, a quadrum apart, Rook's knife and Vex's gladius. Each
                // tooltip names its own attacker and weapon.
                (string attacker, string weapon)[] expected = { ("Vex", null), ("Rook", "MeleeWeapon_Knife"), ("Vex", "MeleeWeapon_Gladius") };
                List<Hediff> inOrder = cuts.Where(h => Cause(h) != null).OrderBy(h => Cause(h).Tick).ToList();
                int legTick = missingLeg != null ? Cause(missingLeg)?.Tick ?? -1 : -1;
                bool Shows(Hediff h) => Tip(h, hana) is string tip && tip.Contains("Cause: " + Cause(h).Attacker + " (")
                    && (Cause(h).WeaponDef == null ? !tip.Contains(", with ") : tip.Contains(", with " + ThingDef.Named(Cause(h).WeaponDef).label + " (good)"));
                Check(cuts.Count == 3 && inOrder.Count == 3 && cuts.All(h => Cause(h).Evidence == Evidence.Observed)
                    && inOrder.Select(h => (Cause(h).Attacker, Cause(h).WeaponDef)).SequenceEqual(expected)
                    && Cause(inOrder[0]).Tick == legTick && Cause(inOrder[1]).Tick - Cause(inOrder[0]).Tick == GenDate.TicksPerQuadrum
                    && Cause(inOrder[2]).Tick - Cause(inOrder[1]).Tick == GenDate.TicksPerQuadrum
                    && cuts.Select(h => h.Label).Distinct().Count() == 1 && cuts.All(Shows),
                    "Hana has three cut scars on her head, with one label: Vex's, with the leg, then a quadrum apart Rook's knife and"
                    + " Vex's gladius, each named in its tooltip", string.Join("; ", cuts.Select(h => h.Label + ": " + Describe(h))) + "; the leg at " + legTick);
                foreach (Hediff cut in cuts)
                {
                    Log.Message(P + "a head scar's tooltip: " + Tip(cut, hana).Replace("\n", " / "));
                }
            }
            return hana;
        }

        // A healed scar, from an attack with the given damage and weapon.
        private static void Scar(Pawn pawn, BodyPartRecord part, string injury, DamageDef damage, Pawn attacker, ThingDef weapon)
        {
            Hediff_Injury scar = (Hediff_Injury)HediffMaker.MakeHediff(HediffDef.Named(injury), pawn, part);
            scar.Severity = 4f;
            pawn.health.AddHediff(scar, part, new DamageInfo(damage, 4f, 0f, -1f, attacker, part, weapon, weaponQuality: QualityCategory.Good));
            scar.TryGetComp<HediffComp_GetsPermanent>().IsPermanent = true;
        }

        // ----- load: the colony main saved, with the mod

        private void CheckElephantAfterLoad(Map map)
        {
            string path = ExpectFile + ".elephant";
            string[] ids = File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
            if (!Check(ids.Length == 2, "main recorded the elephant and whether its tale reached the save")) return;
            Pawn elephant = Find.WorldPawns.ForcefullyKeptPawns.FirstOrDefault(p => p.ThingID == ids[0]);
            if (!Check(elephant != null && Find.WorldPawns.Contains(elephant),
                "the world still keeps the same wild elephant after reload", ids[0])) return;
            if (ids[1].Length == 0) return;
            Pawn yul = TestPawn(map, "Yul");
            Check(yul != null && Find.TaleManager.AllTalesListForReading.Any(t => t.GetUniqueLoadID() == ids[1]
                    && t.def == TaleDefOf.Wounded && t.DominantPawn == yul && t.Concerns(elephant)),
                "Yul's saved Wounded tale still refers to the same elephant after reload", ids[1] + " / " + ids[0]);
        }

        private void LoadChecks()
        {
            Check(LoadedFromMenu.Done, "the colony was loaded from the main menu");
            Map map = Find.CurrentMap;
            if (!Check(File.Exists(ExpectFile), "main left what the load must find"))
            {
                return;
            }
            List<string> expected = File.ReadAllLines(ExpectFile).ToList();
            List<string> found = Signatures(map);
            List<string> lost = expected.Except(found).ToList();
            List<string> gained = found.Except(expected).ToList();
            Check(lost.Count == 0 && gained.Count == 0 && expected.Count > 0, "every test wound has the cause it was saved with (" + expected.Count + " wounds)",
                "lost: " + string.Join(" / ", lost) + "; gained: " + string.Join(" / ", gained));
            CheckAttackerHealthAfterLoad();
            CheckElephantAfterLoad(map);
            CheckNamingFamily();
            CheckSourceReload(map);
            CheckDeathRecords(map, true);
            CheckAttributionRecords(map, true);
            EnvironmentReload(map);
            if (WithCombatExtended)
            {
                PrometheumAfterReload();
                InterceptionRecord(AllTestPawns(map).SingleOrDefault(p => ((NameTriple)p.Name).Nick == "FallenPod"), destroyed: true, reload: true);
            }
            Pawn sal = TestPawn(map, "Sal");
            Hediff back = sal?.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "BadBack");
            Check(back != null && Cause(back) == null, "Sal's bad back loads without the cause it was saved with, as a condition of its kind gets none",
                back != null ? Describe(back) : "no bad back");
            Pawn bob = TestPawn(map, "Bob");
            Hediff missing = bob != null ? MissingPart(bob, PartNamed(bob, "Arm").parent) : null;
            string tip = missing != null ? Tip(missing, bob) : "";
            Check(tip.Contains("Cause: operation by Mara: ") && HasTimeSince(tip), "Bob's missing shoulder still shows Mara's operation, with its date", tip);
            Pawn cal = TestPawn(map, "Cal");
            Hediff merged = cal?.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "Burn" && Cause(h)?.Merges == 1);
            tip = merged != null ? Tip(merged, cal) : "";
            Check(tip.Contains("Made worse since: Zed ("), "Cal's merged burn still shows Zed as the latest", tip);
            List<string> ahead = DatedAfterClock(map);
            Check(ahead.Count == 0, "no test wound is dated after the loaded clock", string.Join("; ", ahead));
            CustomRaceReload(map);
            LovinReload(map);
            OraFallbackCheck(map);
            SharedEventReloadCheck(map);
            NewWoundCheck(map);
        }

        // ----- german: the colony main saved, in a game in German

        private IDisposable germanTexts;

        private const string TitleKey = "OldWounds.Settings.Title";

        // How long ago, by the tests' German file, then the age and the place, which that leaves in English.
        private const string GermanWhen = @"\((gerade eben|vor \d[^()]*)\) · age \d+ · at ";

        /// <summary>
        /// The game is in German, from startup or after a change at the menu, with its own German files, and with Tests/InGame/Languages/German for a
        /// few of Old Wounds' texts, as a translation mod would give: those read in German and the rest in English, on
        /// wounds saved in English and on new ones, with the game's German names and articles in both.
        /// </summary>
        private void GermanChecks()
        {
            Check(LoadedFromMenu.Done, "the colony was loaded from the main menu");
            CheckElephantAfterLoad(Find.CurrentMap);
            GermanTextChecks();
            GermanWoundChecks();
        }

        /// <summary>
        /// language with other mods loaded, at the main menu: every check that needs no colony. Many mods set themselves
        /// up once, as the game starts, so a language change leaves them incomplete until a restart. A colony loaded then tests
        /// those mods, not Old Wounds: with Character Editor the save names a def that is gone, and with Vanilla Psycasts
        /// Expanded the game can fail to make an attacker.
        /// </summary>
        internal void MenuLanguageChecks()
        {
            try
            {
                Begin(TestBatch.RunId("owtest"));
                Check(GenScene.InEntryScene && Current.Game == null, "with other mods loaded, the checks are made at the main menu");
                GermanTextChecks();
                string preview = LoadedFromMenu.Preview();
                Check(preview.StartsWith("Ursache: ", StringComparison.Ordinal) && preview.Contains("Sturmgewehr") && preview != LoadedFromMenu.EnglishPreview,
                    "the settings page's sample cause is in German after the change", preview);
                Finish(null);
            }
            catch (Exception e)
            {
                Finish("exception: " + e);
            }
            Root.Shutdown();
        }

        private void GermanTextChecks()
        {
            // As players have it: with developer mode on, the game puts accents on a text it shows in English.
            Prefs.DevMode = false;
            LoadedLanguage german = LanguageDatabase.activeLanguage;
            LoadedLanguage english = LanguageDatabase.defaultLanguage;
            Check(german != english && german.folderName == "German (Deutsch)" && german.Worker is LanguageWorker_German && "Cause".Translate().RawText == "Ursache",
                "the game is in German, with its own German text and grammar", german.folderName + ", " + german.Worker.GetType().Name);

            string harness = LoadedModManager.RunningModsListForReading.First(m => string.Equals(m.PackageId, "owtest.harness", StringComparison.OrdinalIgnoreCase)).RootDir;
            // Keep the fixture in place until the last frame of the settings page, even if the mod ships German too.
            germanTexts = TestLanguage.Only(harness, "OldWounds.");
            if (scenario == "language")
            {
                HediffDef current = DefDatabase<HediffDef>.GetNamed("Cut");
                Check(LoadedFromMenu.EnglishAtMenu && LoadedFromMenu.Before != null && current != LoadedFromMenu.Before,
                    "the game replaced the English definitions after the change at the main menu", LoadedFromMenu.EnglishPreview);
                Check(OldWounds.Capture.CanBeHidden(current) == LoadedFromMenu.HiddenBefore, "the new cut has the same visibility rules");
                CheckLanguage(TestLanguage.StaleDefs(typeof(OldWoundsMod).Assembly), "Old Wounds holds no definition from before the language change");
            }
            List<string> translated = TranslationKeys.All.Where(k => german.HaveTextForKey(k)).ToList();
            List<string> untranslated = TranslationKeys.All.Except(translated).ToList();
            Check(translated.Count == 8 && translated.Contains(TitleKey),
                "the game loaded the tests' German for " + translated.Count + " of Old Wounds' texts, from its file", string.Join(", ", translated));
            List<string> wrong = untranslated.SelectMany(TestLanguage.Fallback).ToList();
            Check(untranslated.Count > 0 && wrong.Count == 0, "the " + untranslated.Count + " texts with no German read in English", string.Join(", ", wrong));

            GermanSettingsChecks(german);
        }

        /// <summary>The mod's name in Options, and that the settings' file doesn't go by it.</summary>
        private void GermanSettingsChecks(LoadedLanguage german)
        {
            OldWoundsMod mod = LoadedModManager.GetMod<OldWoundsMod>();
            string title = mod.SettingsCategory();
            LoadedLanguage.KeyedReplacement own = german.keyedReplacements[TitleKey];
            string fallback;
            try
            {
                german.keyedReplacements.Remove(TitleKey);
                fallback = mod.SettingsCategory();
            }
            finally
            {
                german.keyedReplacements[TitleKey] = own;
            }
            Check(title == "Alte Wunden" && fallback == "Old Wounds", "Options lists the mod by its German name, and by its English one where a translation has none",
                title + " / " + fallback);

            OldWoundsSettings live = OldWoundsMod.Settings;
            string[] files;
            OldWoundsSettings read;
            try
            {
                live.showAge = false;
                mod.WriteSettings();
                read = ReadSettings(mod);
                files = Directory.GetFiles(GenFilePaths.ConfigFolderPath, "Mod_*" + nameof(OldWoundsMod) + ".xml");
            }
            finally
            {
                live.Reset();
                mod.WriteSettings();
            }
            Check(!read.showAge && files.Length == 1 && Path.GetFileName(files[0]) == Path.GetFileName(SettingsFile(mod)),
                "with the German name, the settings are still in the one file named by the mod's folder and class", string.Join(", ", files));
        }

        private void GermanWoundChecks()
        {
            Map map = Find.CurrentMap;
            if (!Check(File.Exists(ExpectFile), "main left what the load must find"))
            {
                return;
            }
            // The third field is the part's label, which the game gives in German now.
            string NoPart(string line) => string.Join("|", line.Split('|').Where((_, i) => i != 2));
            List<string> expected = File.ReadAllLines(ExpectFile).Select(NoPart).ToList();
            List<string> found = Signatures(map).Select(NoPart).ToList();
            Check(expected.Count > 0 && !expected.Except(found).Any() && !found.Except(expected).Any(),
                "every test wound has the cause it was saved with in English (" + expected.Count + " wounds)",
                "lost: " + string.Join(" / ", expected.Except(found)) + "; gained: " + string.Join(" / ", found.Except(expected)));

            Pawn bob = TestPawn(map, "Bob");
            Hediff missing = bob != null ? MissingPart(bob, PartNamed(bob, "Arm").parent) : null;
            string tip = missing != null ? Tip(missing, bob) : "";
            // main checked the bill before removal. The comparison above checks the original and all its fields again.
            SavedOperation removal = Cause(missing)?.operation;
            bool custom = removal != null && removal.Recipe == null;
            string arm = custom ? removal.Original : missing != null ? StandardArmBill(missing.Part).Original : null;
            Check(removal != null && !arm.NullOrEmpty() && Cause(missing).Operation == arm && (custom || removal.Original != arm)
                && tip.Contains("Ursache: Operation durch Mara: " + Strip(arm)) && Regex.IsMatch(tip, GermanWhen),
                custom ? "Mara's operation in German keeps the custom wording of the bill"
                    : "with no cause line translation, the game's German label precedes Mara's operation, implant and shoulder in German", tip + " / " + arm);
            Pawn cal = TestPawn(map, "Cal");
            Hediff merged = cal?.health.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "Burn" && Cause(h)?.Merges == 1);
            tip = merged != null ? Tip(merged, cal) : "";
            Check(tip.Contains("Seitdem verschlimmert: Zed ("), "Cal's merged burn shows Zed as the latest, in German", tip);

            // What the wounds were saved with in English, the attacker's kind and the weapon, is the game's German now.
            List<WoundCause> shots = AllTestPawns(map).SelectMany(p => p.health.hediffSet.hediffs).Select(Cause)
                .Where(c => c != null && c.Evidence == Evidence.Observed && c.AttackerNamed && c.attackerIs != null && c.WeaponDef == "Gun_AssaultRifle").ToList();
            List<string> read = shots.Select(c => Strip(CauseText.Description(c, null))).ToList();
            // A generated faction name can include a possessive. The game's German grammar changes it in the
            // displayed text even though the saved name stays in English.
            bool GermanShot(WoundCause c, string text)
            {
                string prefix = c.Attacker + " (" + GermanKind(c.attackerIs) + ", " + c.attackerFaction + "), mit Sturmgewehr";
                return text.StartsWith(Find.ActiveLanguageWorker.PostProcessed(prefix), StringComparison.Ordinal);
            }
            Check(shots.Count > 0 && (WithCombatExtended || shots.All(c => c.weaponLabel == "assault rifle"))
                && shots.Zip(read, GermanShot).All(same => same),
                "the " + shots.Count + " gunshots saved in English name the attacker's kind and the assault rifle in the game's German", string.Join(" / ", read));

            WoundCause example = new WoundCause
            {
                evidence = Evidence.Observed, attacker = "Vex", attackerNamed = true, attackerIs = SavedLabel.Of(PawnKindDef.Named("Mercenary_Gunner"), Gender.Female),
                attackerFaction = "Rowan's Dragons", weaponDef = "Gun_AssaultRifle", weaponLabel = "assault rifle",
            };
            string displayed = Strip(CauseText.Description(example, null));
            Check(GermanShot(example, displayed) && displayed.Contains("Rowans Dragons") && example.attackerFaction == "Rowan's Dragons",
                "the German possessive in a faction name changes only on display", displayed);

            Pawn ora = TestPawns(map).Where(p => ((NameTriple)p.Name).Nick == "Ora").OrderBy(p => p.thingIDNumber).FirstOrDefault();
            Hediff old = ora?.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && h.Part?.def.defName == "Torso");
            tip = old != null ? Tip(old, ora) : "";
            Check(tip.Contains("Ursache: not recorded") && Regex.IsMatch(tip, @"On record for \d+ Tage"),
                "Ora's cut from before the mod reads in English, with the game's German in it", tip);

            NewWoundCheck(map);
            if (bob == null)
            {
                return;
            }
            // Old Wounds' English text for an attacker asks for an article, and gets German's, by the gender the game's
            // German files give the word.
            foreach ((string kind, string part, string cause) in new[] { ("Warg", "Leg", "ein Warg"), ("Rat", "Torso", "eine Ratte") })
            {
                Pawn beast = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named(kind), null, forceGenerateNewPawn: true,
                    fixedBiologicalAge: 3f, fixedChronologicalAge: 3f));
                List<Hediff> before = bob.health.hediffSet.hediffs.ToList();
                bob.TakeDamage(Plain(DamageDefOf.Cut, 2f, beast, PartNamed(bob, part)));
                Hediff cut = bob.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
                tip = cut != null ? Tip(cut, bob) : "";
                Check(tip.Contains("Ursache: " + cause + "\n") && Regex.IsMatch(tip, GermanWhen), "a new cut from a wild animal reads \"Ursache: " + cause + "\"", tip);
                Find.WorldPawns.PassToWorld(beast, PawnDiscardDecideMode.KeepForever);
            }
        }

        /// <summary>What an attacker was, by the game's own label for the kind and gender saved, now.</summary>
        private static string GermanKind(SavedLabel saved)
        {
            string[] fields = saved.ToString().Split('/');
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(fields[1]);
            return kind != null && Enum.TryParse(fields[2], out Gender gender) ? GenLabel.BestKindLabel(kind, gender) : fields[0];
        }

        private void GermanPageChecks()
        {
            Check(Find.WindowStack.IsOpen(dialog), "the settings window opened in German and stayed open for 30 frames");
            Vector2 size = SettingsWindow.LastSize;
            List<string> outside = SettingsWindow.LastControls.Where(c => c.Value.xMin < 0f || c.Value.yMin < 0f || c.Value.xMax > size.x || c.Value.yMax > size.y)
                .Select(c => c.Key).ToList();
            Check(SettingsWindow.LastControls.Count > 0 && outside.Count == 0 && !SettingsWindow.LastScrolls, "the page's controls are inside it, without scrolling",
                SettingsWindow.LastControls.Count + " controls; outside: " + string.Join(", ", outside) + "; used " + SettingsWindow.LastHeight + " of " + size.y);
            string[] expected =
            {
                "12. Septober 5502 (vor 1 Jahr, 2 Quartale) · age 34 · at New Hope", "12. Septober 5502 (gerade eben) · age 34 · at New Hope",
                "On record for 1 Jahr, 2 Quartale",
            };
            Check(SettingsWindow.LastPreview.Select(Strip).SequenceEqual(expected), "the preview's lines are German where the tests' file has them, with the game's German dates, and English elsewhere",
                string.Join(" / ", SettingsWindow.LastPreview));
            string cause = Strip(SettingsWindow.LastPreviewCause);
            Check(cause == "Ursache: Vex (Söldnerschützin, Red Fang Band), mit Sturmgewehr (gut)",
                "the preview uses the game's German for a female gunner, the weapon and its quality", cause);
        }

        // ----- reinstall: the colony saved again without the mod

        private void ReinstallChecks()
        {
            Check(LoadedFromMenu.Done, "the colony was loaded from the main menu");
            Map map = Find.CurrentMap;
            List<Pawn> pawns = TestPawns(map).ToList();
            List<Hediff> wounds = pawns.SelectMany(p => p.health.hediffSet.hediffs).Where(OldWounds.Capture.Eligible).ToList();
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) == null), "saved without the mod, the test wounds have no recorded cause", wounds.Count + " wounds");
            Pawn bob = TestPawn(map, "Bob");
            Hediff missing = bob != null ? MissingPart(bob, PartNamed(bob, "Arm").parent) : null;
            string tip = missing != null ? Tip(missing, bob) : "";
            Check(tip.Contains("Cause: not recorded") && tip.Contains("On record for "), "Bob's missing shoulder falls back to how long it has been on record", tip);
            Pawn dee = TestPawn(map, "Dee");
            Hediff gunshot = dee?.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && !h.combatLogText.NullOrEmpty());
            string sentence = gunshot != null ? Strip(gunshot.combatLogText) : null;
            tip = gunshot != null ? Tip(gunshot, dee) : "";
            Check(gunshot != null && CountOf(tip, "Cause:") == 1 && tip.Contains("Cause: " + sentence), "Dee's gunshot still shows the game's sentence, once", tip);
            LovinReload(map);
            OraFallbackCheck(map);
            NewWoundCheck(map);
        }

        /// <summary>The test pawns' conditions the game, or a recorded cause or merge, dates after the clock.</summary>
        private static List<string> DatedAfterClock(Map map)
        {
            int now = Find.TickManager.TicksGame;
            return AllTestPawns(map)
                .SelectMany(p => p.health.hediffSet.hediffs.Where(h => h.tickAdded > now || (Cause(h) is WoundCause c && (c.Tick > now || c.Last?.Tick > now)))
                    .Select(h => p.LabelShort + ": " + Describe(h) + " tickAdded=" + h.tickAdded))
                .ToList();
        }

        /// <summary>
        /// Ora and her copy, made two days later, both still show how long the game has had the cut from before the mod,
        /// after a load, each from its own <c>tickAdded</c>: the original's from before the duplication, two days and more,
        /// and the copy's from the duplication, less than a day.
        /// </summary>
        private void OraFallbackCheck(Map map)
        {
            // The copy was made after Ora, so its ID is the higher. The game keeps its own record of whom a pawn
            // duplicates only with Anomaly.
            List<Pawn> oras = TestPawns(map).Where(p => ((NameTriple)p.Name).Nick == "Ora").OrderBy(p => p.thingIDNumber).ToList();
            Pawn original = oras.FirstOrDefault();
            Pawn copy = oras.Skip(1).FirstOrDefault();
            Hediff OldCut(Pawn p) => p?.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_Injury && h.Part?.def.defName == "Torso");
            Hediff cut = OldCut(original);
            Hediff cutCopy = OldCut(copy);
            if (!Check(oras.Count == 2 && cut != null && cutCopy != null, "Ora and her copy still have the cut from before the mod", oras.Count + " Oras"))
            {
                return;
            }
            int now = Find.TickManager.TicksGame;
            string Expected(Hediff h) => Strip(TimeLine.OnRecord(TimeLine.Settings, now - h.tickAdded));
            string Shown(string tip) => tip.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("On record for ", StringComparison.Ordinal));
            string tip = Tip(cut, original);
            string tipCopy = Tip(cutCopy, copy);
            string shown = Shown(tip);
            string shownCopy = Shown(tipCopy);
            Check(tip.Contains("Cause: not recorded") && tipCopy.Contains("Cause: not recorded")
                && cutCopy.tickAdded - cut.tickAdded >= 2 * GenDate.TicksPerDay && now - cutCopy.tickAdded < GenDate.TicksPerDay
                && shown != null && shown == Expected(cut) && shown.Contains(" day") && shownCopy != null && shownCopy == Expected(cutCopy) && !shownCopy.Contains(" day"),
                "Ora's cut from before the mod is on record from before the duplication, for days, and her copy's from the duplication, for less than a day",
                "Ora: " + shown + " (expected " + Expected(cut) + ", added " + cut.tickAdded + "); copy: " + shownCopy + " (expected " + Expected(cutCopy)
                + ", added " + cutCopy.tickAdded + "); now " + now + "\n" + tip + "\n" + tipCopy);
        }

        /// <summary>
        /// After a load, Ari's two burns, kept apart, still note Ash's burn as shared, by one ID, though it came in four
        /// pieces: duplicated again, her new copy's merged burn counts it once, as her copy from before the save still does.
        /// </summary>
        private void SharedEventReloadCheck(Map map)
        {
            List<Pawn> aris = TestPawns(map).Where(p => ((NameTriple)p.Name).Nick == "Ari").OrderBy(p => p.thingIDNumber).ToList();
            Pawn ari = aris.FirstOrDefault();
            BodyPartRecord arm = ari != null ? PartNamed(ari, "Arm") : null;
            List<Hediff> burns = ari != null ? BurnsOn(ari, arm) : new List<Hediff>();
            if (!Check(aris.Count == 2 && burns.Count == 2 && burns.All(b => Cause(b) is WoundCause c && c.Merges == 1 && c.Last?.Attacker == "Ash"
                    && c.sharedMerges?.Count == 1) && Cause(burns[0]).sharedMerges.SequenceEqual(Cause(burns[1]).sharedMerges),
                    "after the load Ari and her copy are there, and Ari's two burns still note Ash's as shared, by one ID",
                    aris.Count + " Aris; " + string.Join("; ", burns.Select(b => Describe(b) + " shared "
                        + string.Join(",", Cause(b)?.sharedMerges ?? new List<int>())))))
            {
                return;
            }
            bool Once(Hediff h) => Cause(h) is WoundCause c && c.Attacker == "Zed" && c.Merges == 2 && c.Last?.Attacker == "Ash";
            List<Hediff> before = BurnsOn(aris[1], arm);
            Pawn copy = Find.PawnDuplicator.Duplicate(ari);
            GenSpawn.Spawn(copy, CellFinder.RandomClosewalkCellNear(ari.Position, map, 3), map);
            List<Hediff> copied = BurnsOn(copy, arm);
            string tip = copied.Count == 1 ? Tip(copied[0], copy) : "";
            Check(before.Count == 1 && Once(before[0]) && copied.Count == 1 && Once(copied[0]) && tip.Contains("Made worse 2 times since, the last: Ash"),
                "duplicated again after the load, Ari's new copy counts Ash's burn once, as her first copy does",
                string.Join("; ", before.Concat(copied).Select(Describe)) + "\n" + tip);
        }

        /// <summary>After a load, a new wound is recorded as before.</summary>
        private void NewWoundCheck(Map map)
        {
            // An attacker made now, after the load. The cut goes to Bob, whom the checks before this need too: Ann may have
            // died in main's failed operation.
            Pawn bob = TestPawn(map, "Bob");
            Faction enemy = Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false);
            Check(enemy != null, "the loaded world has an enemy faction");
            if (!Check(bob != null, "Bob is in the loaded colony", Whereabouts("Bob")) || enemy == null)
            {
                return;
            }
            Pawn ivo = MakeAttacker("Ivo", enemy);
            List<Hediff> before = bob.health.hediffSet.hediffs.ToList();
            bob.TakeDamage(Plain(DamageDefOf.Cut, 2f, ivo, PartNamed(bob, "Leg")));
            Hediff cut = bob.health.hediffSet.hediffs.FirstOrDefault(h => !before.Contains(h) && h is Hediff_Injury);
            Check(Cause(cut) is WoundCause c && c.Attacker == "Ivo" && c.Tick == Find.TickManager.TicksGame, "a new cut from Ivo is recorded", cut != null ? Describe(cut) : "no cut");
        }

        // ----- Helpers

        // Where the test pawns with this name are, alive or dead, for a check's detail.
        private static string Whereabouts(string name)
        {
            List<Pawn> found = PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead.Where(p => (p.Name as NameTriple)?.Nick == name && (p.Name as NameTriple)?.Last == LastName).ToList();
            List<Corpse> corpses = Find.Maps.SelectMany(m => m.listerThings.ThingsInGroup(ThingRequestGroup.Corpse)).OfType<Corpse>()
                .Where(c => (c.InnerPawn?.Name as NameTriple)?.Nick == name).ToList();
            return name + ": " + (found.Count == 0 ? "nowhere" : string.Join(", ", found.Select(p => (p.Dead ? "dead" : p.Downed ? "downed" : "alive")
                + (p.Spawned ? " on " + p.Map : " unspawned in " + p.ParentHolder) + (p.Faction != Faction.OfPlayer ? ", of " + p.Faction?.Name : "")
                + (p.Dead ? ", killed by " + p.health.hediffSet.hediffs.Where(h => h.CauseDeathNow()).Select(h => h.LabelCap).ToCommaList() : ""))))
                + (corpses.Count > 0 ? "; corpses: " + corpses.Count : "");
        }

        private static WoundCause Cause(Hediff hediff) => WoundCauses.TryGet(hediff, out WoundCause cause) ? cause : null;

        private static Pawn MakeColonist(string name, Map map, bool violent = false, IntVec3? position = null,
            IEnumerable<TraitDef> prohibitedTraits = null)
        {
            Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, mustBeCapableOfViolence: violent, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f,
                forceNoGear: true, prohibitedTraits: prohibitedTraits));
            pawn.Name = new NameTriple(name, name, LastName);
            // Without the wounds and conditions it was made with, so that each check sees only its own.
            pawn.health.Reset();
            GenSpawn.Spawn(pawn, position ?? CellFinder.RandomClosewalkCellNear(map.Center, map, 10), map);
            return pawn;
        }

        // Everyone MakeAttacker made in this launch.
        private static readonly List<Pawn> attackers = new List<Pawn>();

        private static Pawn MakeAttacker(string name, Faction faction, Action<Pawn> onGenerated = null)
        {
            Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(MemberKind(faction), faction, forceGenerateNewPawn: true,
                canGeneratePawnRelations: false, forceNoGear: true, fixedBiologicalAge: 30f, fixedChronologicalAge: 30f));
            pawn.Name = new NameTriple(name, name, LastName);
            // Off-map attackers still get health updates. A generated carcinoma cost Ash an arm on the first tick after loading.
            onGenerated?.Invoke(pawn);
            pawn.health.Reset();
            Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
            attackers.Add(pawn);
            return pawn;
        }

        internal static bool IsTestPawn(Pawn pawn) => (pawn?.Name as NameTriple)?.Last == LastName;

        /// <summary>A humanlike kind of the faction's: not every faction has a basic member kind.</summary>
        private static PawnKindDef MemberKind(Faction faction) => faction.def.basicMemberKind ?? faction.RandomPawnKind() ?? PawnKindDefOf.Villager;

        private static IEnumerable<Pawn> TestPawns(Map map) => map.mapPawns.AllPawns.Where(p => (p.Name as NameTriple)?.Last == LastName);

        /// <summary>
        /// Every test pawn, wherever the game holds it: on the map, in a corpse there, among the world's pawns, in a caravan
        /// or anything else the game counts its pawns in, and at an outpost, which keeps its pawns itself.
        /// </summary>
        private static List<Pawn> AllTestPawns(Map map)
        {
            IEnumerable<Pawn> dead = map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>().Select(c => c.InnerPawn);
            return TestPawns(map).Concat(dead).Concat(Find.WorldPawns.AllPawnsAliveOrDead).Concat(PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead)
                .Concat(OutpostPawns()).Where(p => (p?.Name as NameTriple)?.Last == LastName).Distinct().ToList();
        }

        private static Pawn TestPawn(Map map, string name) => TestPawns(map).FirstOrDefault(p => ((NameTriple)p.Name).Nick == name);

        private static BodyPartRecord PartNamed(Pawn pawn, string defName) => pawn.RaceProps.body.AllParts.First(p => p.def.defName == defName);

        private static Hediff_MissingPart MissingPart(Pawn pawn, BodyPartRecord part) =>
            pawn.health.hediffSet.hediffs.OfType<Hediff_MissingPart>().FirstOrDefault(h => h.Part == part);

        private static bool IsUnder(BodyPartRecord part, BodyPartRecord ancestor)
        {
            for (BodyPartRecord p = part; p != null; p = p.parent)
            {
                if (p == ancestor)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A hit on the part, all of it there: past armor, which the clothes the game dresses a test pawn in could
        /// otherwise stop or lessen at random, so the hit would make no wound.
        /// </summary>
        private static DamageInfo Plain(DamageDef def, float amount, Thing instigator, BodyPartRecord part, ThingDef weapon = null)
        {
            DamageInfo dinfo = new DamageInfo(def, amount, 0f, -1f, instigator, part, weapon);
            dinfo.SetAllowDamagePropagation(false);
            dinfo.SetIgnoreArmor(ignoreArmor: true);
            return dinfo;
        }

        private static Pawn unarmored;

        // Keep everything else about the hit as the game deals it.
        private static void IgnoreArmor(Thing __instance, ref DamageInfo dinfo)
        {
            if (__instance == unarmored)
            {
                dinfo.SetIgnoreArmor(ignoreArmor: true);
            }
        }

        /// <summary>
        /// Runs an action in which the game itself hits the victim, with that hit going past armor. The game can dress a
        /// colonist even with forceNoGear, and a gene can harden the skin: either can stop the hit, which then leaves no
        /// wound to check. The victim stays dressed.
        /// </summary>
        private static void PastArmor(Pawn victim, Action action)
        {
            var harmony = new Harmony("owtest.armor");
            var hit = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
            unarmored = victim;
            try
            {
                harmony.Patch(hit, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(IgnoreArmor)) { priority = Priority.First });
                action();
            }
            finally
            {
                harmony.Unpatch(hit, HarmonyPatchType.Prefix, harmony.Id);
                unarmored = null;
            }
        }

        private static Pawn armored;

        // The game's own rule for armor that takes half of a hit, which turns a sharp one blunt. It normally depends on chance:
        // try seeds until it does, and leave a point of damage so that every piece of the hit wounds.
        private static bool HalveSharp(Pawn pawn, float amount, ref DamageDef damageDef, ref float __result,
            ref bool deflectedByMetalArmor, ref bool diminishedByMetalArmor)
        {
            if (pawn != armored || damageDef.armorCategory != DamageArmorCategoryDefOf.Sharp)
            {
                return true;
            }
            DamageDef dealt = damageDef;
            var rule = AccessTools.Method(typeof(ArmorUtility), "ApplyArmor");
            for (int seed = 1; seed <= 100 && damageDef == dealt; seed++)
            {
                object[] args = { amount, 0f, 1f, null, dealt, pawn, false };
                Rand.PushState(seed);
                try { rule.Invoke(null, args); }
                finally { Rand.PopState(); }
                __result = UnityEngine.Mathf.Max((float)args[0], 1f);
                damageDef = (DamageDef)args[4];
            }
            deflectedByMetalArmor = false;
            diminishedByMetalArmor = false;
            return false;
        }

        /// <summary>Runs an action in which the game hits the victim, with armor taking half of each sharp hit.</summary>
        private static void ThroughArmor(Pawn victim, Action action)
        {
            var harmony = new Harmony("owtest.halfarmor");
            var rule = AccessTools.Method(typeof(ArmorUtility), nameof(ArmorUtility.GetPostArmorDamage));
            armored = victim;
            try
            {
                harmony.Patch(rule, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(HalveSharp)));
                action();
            }
            finally
            {
                harmony.Unpatch(rule, HarmonyPatchType.Prefix, harmony.Id);
                armored = null;
            }
        }

        private static Pawn struckPawn;
        private static Action insideHit;

        // By position: the damage workers' Apply methods name the thing they hit differently.
        private static void InsideHit(Thing __1)
        {
            if (__1 == struckPawn && insideHit is Action action)
            {
                insideHit = null;
                action();
            }
        }

        /// <summary>
        /// Runs an action in which the game hits the victim, and deals them more inside that hit, before it wounds them, as
        /// another mod's patch could: an anonymous cut and bite to the torso and a cut and a bomb's damage to any part. It
        /// also adds a bruise with no hit, from damage that ignores armor, which armor can't have made blunt. Checks that
        /// each of them wounds, and returns the wounds.
        /// </summary>
        private List<Hediff> WithStrayHits(Pawn victim, Action action)
        {
            var stray = new List<Hediff>();
            var wounded = new List<string>();
            var harmony = new Harmony("owtest.strayhits");
            var apply = AccessTools.Method(typeof(DamageWorker_AddInjury), nameof(DamageWorker_AddInjury.Apply));
            struckPawn = victim;
            insideHit = () =>
            {
                var before = victim.health.hediffSet.hediffs.ToList();
                BodyPartRecord torso = victim.RaceProps.body.corePart;
                foreach (var (damage, part) in new[] { (DamageDefOf.Cut, torso), (DamageDefOf.Bite, torso), (DamageDefOf.Cut, null), (DamageDefOf.Bomb, null) })
                {
                    var own = victim.health.hediffSet.hediffs.ToList();
                    victim.TakeDamage(Plain(damage, 2f, null, part));
                    if (ListedWounds(victim).Except(own).Any(h => Cause(h)?.damageDef == damage.defName))
                    {
                        wounded.Add(damage.defName);
                    }
                }
                Hediff bruise = HediffMaker.MakeHediff(HediffDef.Named("Bruise"), victim, torso);
                bruise.Severity = 2f;
                victim.health.AddHediff(bruise, torso, Plain(DamageDefOf.Blunt, 2f, null, torso));
                stray.AddRange(ListedWounds(victim).Except(before));
                if (stray.Contains(bruise))
                {
                    wounded.Add("Bruise");
                }
                // The game merges nothing into a tended wound, so the hit these are inside gets wounds of its own.
                foreach (Hediff wound in stray)
                {
                    wound.Tended(1f, 1f);
                }
            };
            try
            {
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(InsideHit)));
                action();
            }
            finally
            {
                harmony.Unpatch(apply, HarmonyPatchType.Prefix, harmony.Id);
                struckPawn = null;
                insideHit = null;
            }
            Check(string.Join(" ", wounded) == "Cut Bite Cut Bomb Bruise", "each stray hit inside the one on " + victim.LabelShort + " wounds them, and so does the bruise",
                string.Join(" ", wounded) + " / " + string.Join("; ", stray.Select(Describe)));
            return stray;
        }

        private sealed class CustomBill : Bill_Medical
        {
            public override string Label => "custom {OPERATION}";
        }

        private static SavedOperation StandardArmBill(BodyPartRecord shoulder)
        {
            string label = "RemovePart".Translate(HediffDef.Named("BionicArm").label).RawText + " (" + shoulder.Label + ")";
            return new SavedOperation(label, "RemoveBodyPart", shoulder.body.defName, shoulder.Index, shoulder.def.defName,
                shoulder.untranslatedCustomLabel, Implant: "BionicArm");
        }

        private SavedOperation RemoveBionicArm(Pawn patient, Pawn doctor, BodyPartRecord shoulder)
        {
            // Compare with the bill the doctor saw. Extra text such as a health multiplier belongs to the
            // original bill and cannot be rebuilt from the implant and shoulder alone.
            SavedOperation standard = StandardArmBill(shoulder);
            string label = null;
            Operate(patient, doctor, RecipeDefOf.RemoveBodyPart, shoulder, null, bill => label = bill.Label);
            Check(!label.NullOrEmpty() && label.Contains(HediffDef.Named("BionicArm").label) && label.Contains(shoulder.Label),
                "the bill names the bionic arm and the shoulder before removal", label);
            return label == standard.Original ? standard : new SavedOperation(label);
        }

        private void OperationChecks(Hediff wound, SavedOperation removal)
        {
            // Exercise the guards for a standard bill even when another mod gave this removal custom wording.
            SavedOperation standard = StandardArmBill(wound.Part);
            const string original = "as recorded";
            SavedOperation saved = standard with { Original = original };
            BodyPartRecord other = wound.Part.body.AllParts.First(p => p.def == wound.Part.def && p != wound.Part);
            Check(saved.Now == standard.Original && (saved with { Recipe = "OWTest_NoRecipe" }).Now == original
                && (saved with { Body = "OWTest_NoBody" }).Now == original && (saved with { Index = int.MaxValue }).Now == original
                && (saved with { Index = other.Index }).Now == original && (saved with { Implant = "OWTest_NoImplant" }).Now == original,
                "a missing recipe, body, part or implant, or the opposite shoulder at the saved index, keeps the original bill", standard.ToString());

            CustomBill bill = new CustomBill { recipe = DefDatabase<RecipeDef>.GetNamed("InstallBionicArm"), Part = wound.Part };
            Check(SavedOperation.Of(bill) == new SavedOperation(bill.Label), "another mod's custom bill keeps its wording");

            // Ask a real bill for its wording without putting it on the patient's list of pending operations.
            Bill_Medical harvest = new Bill_Medical(RecipeDefOf.RemoveBodyPart, null);
            new BillStack(wound.pawn).AddBill(harvest);
            harvest.Part = PartNamed(wound.pawn, "Kidney");
            SavedOperation organ = SavedOperation.Of(harvest);
            string translated = WithTexts(new Dictionary<string, string> { ["HarvestOrgan"] = "translated harvest" }, () => organ.Now);
            Check(organ.Original == harvest.Label && translated == "translated harvest (" + harvest.Part.Label + ")",
                "the label of a harvest follows its own translation", organ + " / " + translated);
            harvest.uniqueRequiredIngredients = new List<Thing> { wound.pawn };
            Check(SavedOperation.Of(harvest) == new SavedOperation(harvest.Label),
                "a bill with unique ingredients keeps its wording even when it matches a standard operation");

            // A different tick bypasses the tooltip cached with the original translation.
            int tick = Find.TickManager.TicksGame;
            try
            {
                Find.TickManager.DebugSetTicksGame(tick + 1);
                string[] lines = WithTexts(new Dictionary<string, string> { ["OldWounds.CauseLine"] = "[{CAUSE}] / why" }, () => new[]
                {
                    Tip(wound, wound.pawn), Strip((string)AccessTools.Method(typeof(SettingsWindow), "SampleCauseLine").Invoke(null, null)),
                    CauseText.CauseLine("Mara: {CAUSE}"),
                });
                Check(lines[0].Contains("[operation by Mara: " + Strip(removal.Original) + "] / why") && !lines[0].Contains("Cause: ")
                    && lines[1].StartsWith("[") && lines[1].EndsWith("] / why") && lines[2] == "[Mara: {CAUSE}] / why",
                    "a translator can put the cause before its label in a tooltip and the preview, braces intact", string.Join(" / ", lines));
            }
            finally
            {
                Find.TickManager.DebugSetTicksGame(tick);
            }
        }

        private void CheckOperationLanguage(Hediff wound, RecipeDef recipe, BodyPartRecord part)
        {
            string label = recipe.label;
            try
            {
                recipe.label = "translated procedure";
                string expected = part == null || recipe.hideBodyPartNames ? recipe.label : recipe.label + " (" + part.Label + ")";
                WoundCause copy = wound == null ? null : Cause(wound)?.Copy();
                Check(copy?.Operation == expected && CauseText.Description(copy, wound).Contains(expected)
                    && copy.operation.Original != expected, "an operation follows a change of recipe label, including on a copied wound",
                    copy?.context + " / " + copy?.operation + " / " + copy?.Operation);
            }
            finally
            {
                recipe.label = label;
            }
        }

        /// <summary>Completes an operation as a doctor would, with the outcome given (null: always succeeds).</summary>
        private void Operate(Pawn patient, Pawn doctor, RecipeDef recipe, BodyPartRecord part, SurgeryOutcomeEffectDef outcome,
            Action<Bill_Medical> beforeOperation = null)
        {
            SurgeryOutcomeEffectDef saved = recipe.surgeryOutcomeEffect;
            recipe.surgeryOutcomeEffect = outcome;
            try
            {
                // Otherwise the game deletes the bill without applying it. An operation on no part, as an inspection, has none.
                if (part != null)
                {
                    Check(recipe.Worker.GetPartsToApplyOn(patient, recipe).Contains(part), recipe.defName + " can be done on " + patient.LabelShort + "'s " + part.Label);
                }
                Bill_Medical bill = new Bill_Medical(recipe, null);
                patient.BillStack.AddBill(bill);
                bill.Part = part;
                beforeOperation?.Invoke(bill);
                bill.Notify_IterationCompleted(doctor, new List<Thing>());
            }
            finally
            {
                recipe.surgeryOutcomeEffect = saved;
            }
        }

        /// <summary>The tooltip as text, without its color tags.</summary>
        private static string Tip(Hediff hediff, Pawn pawn) => Strip(hediff.GetTooltip(pawn, false));

        /// <summary>
        /// "Who shot my leg off?" is loaded: the game's cause line shows on every condition with the game's sentence, with
        /// that mod's "Occurred … ago", in place of what Old Wounds gives there without it (WhoShotChecks).
        /// </summary>
        private static bool WhoShotLoaded => OldWounds.WhoShot.Loaded;

        /// <summary>
        /// How long the game has had a condition with the game's sentence, from before Old Wounds: Old Wounds' "On record
        /// for", or, with "Who shot my leg off?", that mod's "Occurred … ago" and none of Old Wounds'.
        /// </summary>
        private static bool OnRecordShown(string tip) =>
            WhoShotLoaded ? CountOf(tip, "Occurred ") == 1 && !tip.Contains("On record for") : tip.Contains("On record for");

        /// <summary>
        /// Nothing of Old Wounds' on a condition with the game's sentence that it leaves alone: no cause line and no time on
        /// record; with "Who shot my leg off?", that mod's cause line alone, once.
        /// </summary>
        private static bool NothingShown(string tip) =>
            !tip.Contains("On record for") && CountOf(tip, "Cause:") == (WhoShotLoaded ? 1 : 0) && (!WhoShotLoaded || CountOf(tip, "Occurred ") == 1);

        private static string Strip(string text) => text == null ? null : Regex.Replace(text, "<[^>]+>", "");

        // As the game colors a name, and a time.
        private static string Named(string name) => name.Colorize(ColoredText.NameColor);

        private static string Timed(string time) => time.Colorize(ColoredText.DateTimeColor);

        private static readonly string NameHex = "#" + ColorUtility.ToHtmlStringRGBA(ColoredText.NameColor);

        private static readonly string TimeHex = "#" + ColorUtility.ToHtmlStringRGBA(ColoredText.DateTimeColor);

        /// <summary>
        /// The time since, once, on a wound with the game's sentence: Old Wounds' own, or with "Who shot my leg off?" loaded
        /// that mod's line in its place.
        /// </summary>
        private static bool HasOneTimeSince(string tip) =>
            WhoShotLoaded ? CountOf(tip, "Occurred ") == 1 && !HasTimeSince(tip) : HasTimeSince(tip);

        // Whether a tooltip says how long ago, as the mod ships: "(just now)" or "(... ago)".
        private static bool HasTimeSince(string tip) => tip != null && Regex.IsMatch(tip, @"\((just now|[^()]+ ago)\)");

        private static int CountOf(string text, string part) => text == null ? 0 : Regex.Matches(text, Regex.Escape(part)).Count;

        /// <summary>
        /// The missing parts among these that the health tab doesn't list, as the tongue under a jaw taken off. Those lost
        /// with the part above record nothing, as Old Wounds records a cause only for the part the tab lists. Those lost
        /// before it keep their own.
        /// </summary>
        private static List<Hediff> UnderLostParts(Pawn pawn, IEnumerable<Hediff> hediffs)
        {
            List<Hediff_MissingPart> listed = pawn.health.hediffSet.GetMissingPartsCommonAncestors();
            return hediffs.Where(h => h is Hediff_MissingPart missing && !listed.Contains(missing)).ToList();
        }

        private static string Describe(Hediff hediff)
        {
            if (hediff == null)
            {
                return "no hediff";
            }
            WoundCause c = Cause(hediff);
            return hediff.def.defName + " on " + (hediff.Part?.Label ?? "body") + ": " + (c == null ? "no cause"
                : c.Evidence + "/" + c.Context + " attacker=" + c.Attacker + " is=" + c.attackerIs + " faction=" + c.attackerFaction + " weapon=" + c.WeaponDef + " quality=" + c.quality
                + " doctor=" + c.Doctor + " failed=" + c.Failed + " op=" + c.Operation + " tick=" + c.Tick + " place=" + c.Place + " merges=" + c.Merges);
        }

        /// <summary>A line for each eligible wound of the test pawns, which main saves and load compares.</summary>
        private static List<string> Signatures(Map map)
        {
            List<string> lines = new List<string>();
            foreach (Pawn pawn in AllTestPawns(map))
            {
                foreach (Hediff h in pawn.health.hediffSet.hediffs.Where(OldWounds.Capture.Eligible))
                {
                    string head = ((NameTriple)pawn.Name).Nick + "|" + h.def.defName + "|" + (h.Part?.Label ?? "body") + "|" + h.loadID;
                    lines.Add(head + "|" + Fields(Cause(h)));
                }
            }
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>Every field a cause saves, and the latest merged cause's, in one line, or "none".</summary>
        private static string Fields(WoundCause c) => c == null ? "none" : string.Join("|", new object[]
        {
            c.evidence, c.context, c.tick, c.absTick, c.hasLongitude, c.longitude.ToString("R"), c.age, c.place, c.tile, c.attacker, c.attackerNamed,
            c.attackerIs, c.attackerFaction, c.unseen, c.weaponDef, c.weaponLabel, c.quality, c.bodyWeapon, c.bodyWeaponHediff, c.bodyWeaponGroup, c.damageDef, c.damageLabel, c.explodedIs, c.blastWeapon, c.operation, c.doctor, c.doctorNamed, c.doctorIs, c.failed,
            c.terrainDef, c.terrainLabel, c.contextDef, c.contextLabel, c.performer, c.performerNamed, c.performerIs,
            c.merges, c.sharedMerges == null ? "-" : string.Join(",", c.sharedMerges),
        }) + (c.last != null ? "|last:" + Fields(c.last) : "");

        private bool Check(bool ok, string what, string detail = null) =>
            testChecks.Check(ok, what, string.IsNullOrEmpty(detail) ? null : detail);

        private void Finish(string abortReason)
        {
            germanTexts?.Dispose();
            germanTexts = null;
            testChecks.Finish(scenario, abortReason, runLog.ErrorCount, pass => TestBatch.ResultId("owtest", pass));
            step = 10;
            frames = 0;
        }
    }

    /// <summary>
    /// The finders of a pawn's place the harness registers as the game starts, from a static constructor, as another mod
    /// would, for the developer summary's checks, each knowing no pawn: one of its own code; one compiled at run time,
    /// whose code is in no assembly; and one the runtime interprets, whose code is the runtime's, in an assembly no mod
    /// has. Registered only in a test run.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class StartupFinder
    {
        internal static Func<Pawn, WorldObject> Compiled { get; private set; }

        internal static Func<Pawn, WorldObject> Interpreted { get; private set; }

        static StartupFinder()
        {
            if (!GenCommandLine.TryGetCommandLineArg("owtest", out string _))
            {
                return;
            }
            OldWounds.Whereabouts.Register(NoOne);
            System.Reflection.Emit.DynamicMethod method = new System.Reflection.Emit.DynamicMethod("OWTestNoOne", typeof(WorldObject), new[] { typeof(Pawn) });
            System.Reflection.Emit.ILGenerator il = method.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldnull);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            Compiled = (Func<Pawn, WorldObject>)method.CreateDelegate(typeof(Func<Pawn, WorldObject>));
            OldWounds.Whereabouts.Register(Compiled);
            System.Linq.Expressions.ParameterExpression pawn = System.Linq.Expressions.Expression.Parameter(typeof(Pawn), "pawn");
            Interpreted = System.Linq.Expressions.Expression.Lambda<Func<Pawn, WorldObject>>(
                System.Linq.Expressions.Expression.Constant(null, typeof(WorldObject)), pawn).Compile(preferInterpretation: true);
            OldWounds.Whereabouts.Register(Interpreted);
        }

        internal static WorldObject NoOne(Pawn pawn) => null;
    }

    /// <summary>
    /// Keep the harness's attackers available for pending blasts. Book descriptions and
    /// unique weapon names use a temporary Drifter. Give them a new pawn without relatives
    /// so the game cannot borrow a world pawn or leave a family link to someone it forgets.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class TestPawnsAreKept
    {
        [ThreadStatic] private static bool naming;

        static TestPawnsAreKept()
        {
            if (!GenCommandLine.TryGetCommandLineArg("owtest", out string _)) return;
            var harmony = new Harmony("owtest.keptpawns");
            harmony.Patch(AccessTools.Method(typeof(PawnGenerator), "IsValidCandidateToRedress"),
                postfix: new HarmonyMethod(typeof(TestPawnsAreKept), nameof(Refuse)));
            void GuardNaming(Type type, string method)
            {
                harmony.Patch(AccessTools.Method(type, method),
                    prefix: new HarmonyMethod(typeof(TestPawnsAreKept), nameof(BeginNaming)),
                    finalizer: new HarmonyMethod(typeof(TestPawnsAreKept), nameof(EndNaming)));
            }
            GuardNaming(typeof(Book), nameof(Book.GenerateBook));
            if (ModsConfig.OdysseyActive) GuardNaming(typeof(CompUniqueWeapon), nameof(CompUniqueWeapon.PostPostMake));
            harmony.Patch(AccessTools.Method(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), new[] { typeof(PawnGenerationRequest) }),
                prefix: new HarmonyMethod(typeof(TestPawnsAreKept), nameof(NameOnly)));
        }

        private static void BeginNaming(out bool __state)
        {
            __state = naming;
            naming = true;
        }

        private static void EndNaming(bool __state) => naming = __state;

        private static void NameOnly(ref PawnGenerationRequest request)
        {
            if (!naming || request.KindDef != PawnKindDefOf.Drifter) return;
            request.ForceGenerateNewPawn = true;
            request.CanGeneratePawnRelations = false;
        }

        private static void Refuse(Pawn pawn, ref bool __result) => __result = __result && !OWTestComponent.IsTestPawn(pawn);
    }

    /// <summary>
    /// For -owtest=load, german, language and reinstall, which start without -quicktest, at the main menu: loads the colony that main saved,
    /// or that the loader without the mod saved again.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class LoadedFromMenu
    {
        /// <summary>Whether the harness loaded the colony from the main menu, with no game running, as after a restart.</summary>
        public static bool Done { get; private set; }

        // What every launch of the harness loads besides the game and its expansions.
        private static readonly string[] Ours = { "brrainz.harmony", "githubcreaker.OldWounds", "owtest.harness" };

        internal static HediffDef Before { get; private set; }
        internal static bool HiddenBefore { get; private set; }
        internal static bool EnglishAtMenu { get; private set; }
        internal static string EnglishPreview { get; private set; }

        static LoadedFromMenu()
        {
            // Only a standalone launch loads from the command line. A batch enters through LoadOriginal.
            if (!GenCommandLine.TryGetCommandLineArg("owtest", out string scenario)) return;
            if (scenario == "language")
                LongEventHandler.QueueLongEvent(SwitchLanguage, "LoadingLongEvent", false, AbortSwitch);
            else if (scenario == "load" || scenario == "german" || scenario == "reinstall")
            {
                string name = scenario == "reinstall" ? OWTestComponent.RemovedSaveName : OWTestComponent.SaveName;
                LongEventHandler.QueueLongEvent(() => Load(name), "LoadingLongEvent", false, null);
            }
        }

        private static void SwitchLanguage()
        {
            // Exercise the visibility cache and settings preview before the game replaces every definition.
            Before = DefDatabase<HediffDef>.GetNamed("Cut");
            HiddenBefore = OldWounds.Capture.CanBeHidden(Before);
            EnglishPreview = Preview();
            EnglishAtMenu = GenScene.InEntryScene && Current.Game == null && LanguageDatabase.activeLanguage.folderName == "English"
                && LoadedModManager.GetMod<OldWoundsMod>().SettingsCategory() == "Old Wounds" && EnglishPreview.Contains(ThingDef.Named("Gun_AssaultRifle").label);
            Log.Message(OWTestComponent.P + "switching from " + LanguageDatabase.activeLanguage.folderName + " to German at the menu, preview: " + EnglishPreview);
            LanguageDatabase.SelectLanguage(LanguageDatabase.AllLoadedLanguages.Single(l => l.folderName == "German (Deutsch)"));
            bool others = ModsConfig.ActiveModsInLoadOrder.Any(m => !m.Official && !Ours.Any(id => m.SamePackageId(id, ignorePostfix: true)));
            LongEventHandler.QueueLongEvent(() =>
            {
                if (others)
                {
                    new OWTestComponent(null).MenuLanguageChecks();
                }
                else
                {
                    Load(OWTestComponent.SaveName);
                }
            }, "LoadingLongEvent", false, AbortSwitch);
        }

        internal static string Preview() => (string)AccessTools.Method(typeof(SettingsWindow), "SampleCauseLine").Invoke(null, null);

        private static void AbortSwitch(Exception error)
        {
            Log.Error(TestChecks.Abort(OWTestComponent.P, "language", error.ToString(), 1));
            Root.Shutdown();
        }

        internal static void LoadOriginal()
        {
            if (!OWTestComponent.FindersIdle)
                throw new InvalidOperationException("Test finders retained state from the first colony");
            Done = false;
            Load(OWTestComponent.SaveName);
        }

        private static void Load(string name)
        {
            string path = GenFilePaths.FilePathForSavedGame(name);
            if (!File.Exists(path))
            {
                Log.Error(TestChecks.Abort(OWTestComponent.P, null, "no colony saved at " + path, 1));
                Root.Shutdown();
                return;
            }
            Done = GenScene.InEntryScene && Current.Game == null;
            Log.Message(OWTestComponent.P + "loading the colony " + name);
            GameDataSaveLoader.LoadGame(name);
        }
    }

    /// <summary>A cut of another mod's class, shown only on one pawn: for the harness's check of a copy hidden on a duplicate.</summary>
    public class ShyCut : Hediff_Injury
    {
        public static Pawn ShownOn;

        public override bool Visible => ShownOn == null || pawn == ShownOn;
    }

    /// <summary>A burn the player isn't shown, as another mod's could be: for the harness's merge check.</summary>
    /// <summary>
    /// The game's failure, with its injuries on the patient's first finger and its hand, as for an operation on that
    /// finger, through the same SurgeryOutcome.ApplyDamage. For an operation on no part, as an inspection, the game
    /// spreads them over the whole body, each up to a part's full health, past the protection from instant death: they
    /// can kill, and a dead host's metalhorror emerges.
    /// </summary>
    public class FingerFailure : SurgeryOutcome_Failure
    {
        public override bool Apply(float quality, RecipeDef recipe, Pawn surgeon, Pawn patient, BodyPartRecord part) =>
            base.Apply(quality, recipe, surgeon, patient,
                part ?? patient.health.hediffSet.GetNotMissingParts().FirstOrDefault(p => p.def.defName == "Finger"));
    }

    public class HiddenBurn : Hediff_Injury
    {
        public override bool Visible => false;
    }
}
