using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorldTests;
using Verse;

namespace OWTest
{
    /// <summary>
    /// For -owtest=remove: in a game without Old Wounds or Harmony, loads the colony that the harness's main scenario
    /// saved, whose wounds carry Old Wounds' <c>oldWounds</c> nodes, and saves it again under another name. The runner fails the
    /// scenario on any error the game logged, so this checks that the game loads those nodes without one. It also checks
    /// that the new save drops them, as DESIGN.md (section 4.4) says. The harness's reinstall scenario then loads that
    /// save with the mod again. Names nothing from Old Wounds or the harness, so the game can run it without them.
    /// </summary>
    public class OWPlainComponent : GameComponent
    {
        private const string P = "[OWTEST] ";
        internal const string SaveName = "OWTest_Colony";
        private const string RemovedSaveName = "OWTest_Removed";

        private readonly bool active;
        private int step;
        private int frames;
        private readonly TestChecks testChecks = new(P);

        public OWPlainComponent(Game game)
        {
            active = GenCommandLine.TryGetCommandLineArg("owtest", out string scenario) && scenario == "remove";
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
                        GenCommandLine.TryGetCommandLineArg("owtestrun", out string run);
                        TestLog.Start(P, "remove", run, "oldwounds", "OldWounds");
                        CheckLanguage(run);
                        Checks();
                        Finish(null);
                        return;
                    case 10:
                        if (++frames == 30)
                        {
                            Root.Shutdown();
                        }
                        return;
                }
            }
            catch (Exception e)
            {
                Finish("exception: " + e);
            }
        }

        // Both removal and optional performance runs use this loader without a dependency on Old Wounds.
        internal static void CheckLanguage(string run)
        {
            var problems = TestLanguage.Active(P, run, "English");
            if (problems.Count != 0) throw new InvalidOperationException(string.Join("; ", problems));
        }

        private void Checks()
        {
            Check(PlainLoad.Done, "the colony was loaded from the main menu");
            Check(!LoadedModManager.RunningModsListForReading.Any(m => string.Equals(m.PackageId, "githubcreaker.OldWounds", StringComparison.OrdinalIgnoreCase)),
                "Old Wounds isn't loaded");
            string loaded = File.ReadAllText(GenFilePaths.FilePathForSavedGame(SaveName));
            Check(loaded.Contains("<oldWounds>"), "the colony loaded was saved with Old Wounds' causes");
            // The harness saves none of Combat Extended's explosions, which load with errors of its own.
            bool combat = ModLister.GetActiveModWithIdentifier("CETeam.CombatExtended", ignorePostfix: true) != null;
            Check(loaded.Contains("<oldWoundsBlast>Lightning</oldWoundsBlast>")
                && loaded.Contains("<oldWoundsExplodedThing>TrapIED_HighExplosive</oldWoundsExplodedThing>") != combat
                && loaded.Contains("<oldWoundsExplodedThing>Shell_HighExplosive</oldWoundsExplodedThing>") != combat,
                "the original save identified the pending lightning" + (combat ? "" : ", IED and shell") + " explosions");
            // The same extra mods run in main and remove. Only an exploding ship chunk leaves a blast on its way to Drift.
            bool explodes = DefDatabase<ThingDef>.GetNamedSilentFail("ShipChunkIncoming")?.skyfaller?.CausesExplosion == true;
            bool savedChunk = loaded.Contains("<oldWoundsIncoming>ShipChunkIncoming</oldWoundsIncoming>");
            Check(explodes ? savedChunk && loaded.Contains("<oldWoundsBlast>SkyfallerImpact</oldWoundsBlast>") : !savedChunk,
                explodes ? "the original save identified the pending ship chunk explosion"
                    : "the original save has no pending ship chunk explosion");
            Check(Find.CurrentMap.mapPawns.AllPawns.Any(p => (p.Name as NameTriple)?.Last == "Testwound"), "the test pawns are in the loaded colony");
            // Saved without the loader's components, this one and the benchmark's, which the game adds to every game, so
            // that the harness can load the colony with no error about a missing class.
            List<GameComponent> components = Current.Game.components;
            List<GameComponent> all = components.ToList();
            components.RemoveAll(c => c.GetType().Assembly == typeof(OWPlainComponent).Assembly);
            try
            {
                GameDataSaveLoader.SaveGame(RemovedSaveName);
            }
            finally
            {
                components.Clear();
                components.AddRange(all);
            }
            string path = GenFilePaths.FilePathForSavedGame(RemovedSaveName);
            if (!Check(File.Exists(path), "the colony is saved again"))
            {
                return;
            }
            string saved = File.ReadAllText(path);
            Check(!saved.Contains("<oldWounds>"), "the new save has none of Old Wounds' causes");
            Check(!saved.Contains("<oldWoundsBlast") && !saved.Contains("<oldWoundsIncoming") && !saved.Contains("<oldWoundsExploded")
                && !saved.Contains("<oldWoundsWeapon") && !saved.Contains("<oldWoundsHadLauncher")
                && !saved.Contains("<oldWoundsAnonymousWeapon"),
                "saving without the mod drops the explosion sources");
            Check(saved.Contains("Testwound"), "the new save has the test pawns");
            Check(!saved.Contains("Class=\"OWTest."), "the new save names no class of the loader");
        }

        private bool Check(bool ok, string what) =>
            testChecks.Check(ok, what);

        private void Finish(string abortReason)
        {
            // The runner counts the errors in the whole log, loading the colony included.
            testChecks.Finish("remove", abortReason);
            step = 10;
            frames = 0;
        }
    }

    /// <summary>For -owtest=remove, which starts at the main menu: loads the colony that the harness saved.</summary>
    [StaticConstructorOnStartup]
    public static class PlainLoad
    {
        public static bool Done { get; private set; }

        static PlainLoad()
        {
            if (GenCommandLine.TryGetCommandLineArg("owtest", out string scenario) && scenario == "remove")
            {
                LongEventHandler.QueueLongEvent(Load, "LoadingLongEvent", false, null);
            }
        }

        private static void Load()
        {
            string path = GenFilePaths.FilePathForSavedGame(OWPlainComponent.SaveName);
            if (!File.Exists(path))
            {
                Log.Error(TestChecks.Abort("[OWTEST] ", "remove", "no colony saved at " + path));
                Root.Shutdown();
                return;
            }
            Done = GenScene.InEntryScene && Current.Game == null;
            Log.Message("[OWTEST] loading the colony " + OWPlainComponent.SaveName + " without Old Wounds");
            GameDataSaveLoader.LoadGame(OWPlainComponent.SaveName);
        }
    }
}
