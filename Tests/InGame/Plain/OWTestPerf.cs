using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace OWTest
{
    /// <summary>
    /// The benchmark (game --perf): one large battle, played with and without Old Wounds, timed and measured.
    /// <para>
    /// -owtest=perf-setup, in a quick-test colony without Old Wounds: adds drafted, armed colonists at the map's center
    /// and a large pirate raid with orders to assault, a little way off, and saves that as the battle. -owtest=perf-on-N
    /// and perf-off-N, with and without Old Wounds: load the battle, paused before any frame can tick it, then play a set
    /// number of ticks within one frame, from one random seed, so that both modes play the same battle: Old Wounds draws
    /// no random numbers. Each logs one PERF line: the time and allocations of the ticks, the managed heap before and
    /// after, and what happened, to compare the battles; with Old Wounds, how many causes it kept and how much memory
    /// they alone hold, found by releasing them at the end; and the save's size and time. -owtest=perf-probe plays it
    /// once more with Old Wounds, with each of its patch methods timed (<see cref="PerfProbe"/>), for the share of the
    /// time that is Old Wounds' own.
    /// </para>
    /// <para>
    /// -owtest=perf-load-on-N and perf-load-off-N load, in a new launch, the colony that a battle run saved after the
    /// battle, with Old Wounds and its causes, or without either (the runner picks two runs that played the same battle and
    /// passes the save's name in -owperfsave). Each logs one LOAD line: the time from the game's start to its main menu,
    /// the time the save took to load, the heap after it, and then the tooltip of every wound a player could look at,
    /// fetched once and then over and over for a second, for its time, allocations and the memory it leaves held.
    /// -owtest=perf-load-probe does the same with Old Wounds' patch methods timed from before the load.
    /// </para>
    /// Names nothing from Old Wounds, so the game can run it without the mod; it finds Old Wounds' causes by reflection.
    /// The sizes come from -owperfcolonists, -owperfraiders and -owperfticks, which the runner passes on: 40 colonists
    /// against 80 raiders unless it names others, and 100 against 200 for game --perf --large.
    /// </summary>
    public class OWPerfComponent : GameComponent
    {
        private const string P = "[OWTEST] ";
        internal const string BattleSaveName = "OWPerf_Battle";
        private const string OldWoundsId = "githubcreaker.OldWounds";
        // One seed for every run, so that each plays the same battle.
        private const int Seed = 20261214;
        // The ticks timed together, for the time each part of the battle takes.
        private const int Chunk = 500;
        // What a tick may take at normal speed, 60 ticks a second, before the game falls behind.
        private const double TickBudgetMs = 1000.0 / 60;
        private static readonly string[] Guns = { "Gun_AssaultRifle", "Gun_BoltActionRifle", "Gun_PumpShotgun", "Gun_HeavySMG", "Gun_ChainShotgun" };

        private readonly string scenario;
        private int step;
        private int frames;
        private int checks;
        private int failures;
        // For the load runs: the heap on the first frame after the load, and the wait after it.
        private long heapAtLoad;
        private Stopwatch settling;

        public OWPerfComponent(Game game)
        {
            if (GenCommandLine.TryGetCommandLineArg("owtest", out string name) && IsPerf(name))
            {
                scenario = name;
            }
        }

        internal static bool IsPerf(string name) =>
            name == "perf-setup" || name == "perf-probe" || name.StartsWith("perf-on-", StringComparison.Ordinal)
            || name.StartsWith("perf-off-", StringComparison.Ordinal) || IsLoad(name);

        internal static bool IsLoad(string name) =>
            name == "perf-load-probe" || name.StartsWith("perf-load-on-", StringComparison.Ordinal) || name.StartsWith("perf-load-off-", StringComparison.Ordinal);

        private bool Setup => scenario == "perf-setup";

        // Paused as the colony loads: the first frame after loading ticks the game before any component updates, and
        // at normal speed it would play a tick or two of the battle outside the benchmark.
        public override void LoadedGame()
        {
            if (scenario != null && !Setup)
            {
                PerfLoad.Loaded();
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }
        }

        public override void GameComponentUpdate()
        {
            if (scenario == null)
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
                        Log.Message(P + "start scenario=" + scenario + " run=" + run + " mods=" + OWPlainComponent.ActiveMods()
                            + " oldwounds=" + OWPlainComponent.OldWoundsDll());
                        OWPlainComponent.CheckLanguage(run);
                        if (Setup)
                        {
                            MakeBattle();
                        }
                        else if (IsLoad(scenario))
                        {
                            // The heap now, and again once the game has sat paused for a while, as the loading may still
                            // hold memory it lets go of soon after.
                            heapAtLoad = HeapAfterCollect();
                            Log.Message(P + "HEAP loaded " + HeapDetail());
                            settling = Stopwatch.StartNew();
                            step = 1;
                            return;
                        }
                        else
                        {
                            PlayBattle();
                        }
                        Finish(null);
                        return;
                    case 1:
                        if (settling.ElapsedMilliseconds < 5000)
                        {
                            return;
                        }
                        MeasureLoad();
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

        private static bool OldWoundsLoaded =>
            LoadedModManager.RunningModsListForReading.Any(m => string.Equals(m.PackageId, OldWoundsId, StringComparison.OrdinalIgnoreCase));

        private static int Arg(string name, int fallback) =>
            GenCommandLine.TryGetCommandLineArg(name, out string value) && int.TryParse(value, out int n) && n > 0 ? n : fallback;

        private void MakeBattle()
        {
            Map map = Find.CurrentMap;
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            int colonists = Arg("owperfcolonists", 40);
            int raiders = Arg("owperfraiders", 80);
            Check(!OldWoundsLoaded, "Old Wounds isn't loaded, so the battle's save has nothing of it");
            Faction enemy = Find.FactionManager.FirstFactionOfDef(FactionDefOf.Pirate);
            if (!Check(enemy != null && enemy.HostileTo(Faction.OfPlayer), "the pirates are there, hostile, for the raid"))
            {
                return;
            }
            List<PawnKindDef> kinds = enemy.def.pawnGroupMakers?.Where(m => m.kindDef == PawnGroupKindDefOf.Combat)
                .SelectMany(m => m.options).Select(o => o.kind).Where(k => k.RaceProps.Humanlike).Distinct().ToList();
            List<ThingDef> guns = Guns.Select(DefDatabase<ThingDef>.GetNamedSilentFail).Where(d => d != null).ToList();
            if (!Check(kinds != null && kinds.Count > 0 && guns.Count > 0, "the pirates have fighters to send, and the colonists guns",
                (kinds?.Count ?? 0) + " kinds, " + guns.Count + " guns"))
            {
                return;
            }

            // The colonists hold the open field nearest the map's center, drafted, so that they stand and shoot. The quick-test
            // map is a new one each time, so the field is looked for.
            IntVec3 home = FindHome(map);
            if (!Check(home.IsValid, "there is a field of open ground for the colonists, open to the map's edge"))
            {
                return;
            }
            for (int i = 0; i < colonists; i++)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                    forceGenerateNewPawn: true, mustBeCapableOfViolence: true));
                pawn.equipment.DestroyAllEquipment();
                ThingDef gun = guns[i % guns.Count];
                pawn.equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(gun, GenStuff.DefaultStuffFor(gun)));
                GenSpawn.Spawn(pawn, Near(map, home, home, Spread(colonists, 10)), map);
                pawn.drafter.Drafted = true;
            }

            Check(map.mapPawns.FreeColonistsSpawnedCount >= colonists, "the colony has at least the " + colonists + " colonists asked for",
                map.mapPawns.FreeColonistsSpawnedCount.ToString());

            // The raid, about 45 cells off, on open ground from which the raiders can walk to the colonists.
            IntVec3 front = FindFront(map, home);
            if (!Check(front.IsValid, "there is a field of open ground for the raid, within reach of the colonists", "colonists at " + home))
            {
                return;
            }
            List<Pawn> raid = new List<Pawn>();
            for (int i = 0; i < raiders; i++)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kinds[i % kinds.Count], enemy, forceGenerateNewPawn: true,
                    mustBeCapableOfViolence: true));
                // Not with a single-use launcher: the game drops one that a raider who fired it dies with, already destroyed,
                // and logs errors, with Old Wounds and without.
                if (pawn.equipment?.Primary is ThingWithComps weapon && weapon.def.Verbs.Any(v => typeof(Verb_ShootOneUse).IsAssignableFrom(v.verbClass)))
                {
                    pawn.equipment.DestroyAllEquipment();
                    ThingDef rifle = DefDatabase<ThingDef>.GetNamed("Gun_AssaultRifle");
                    pawn.equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(rifle, GenStuff.DefaultStuffFor(rifle)));
                }
                GenSpawn.Spawn(pawn, Near(map, front, home, Spread(raiders, 12)), map);
                raid.Add(pawn);
            }
            // To the end: no kidnapping, stealing or fleeing, so the battle is all fighting.
            LordMaker.MakeNewLord(enemy, new LordJob_AssaultColony(enemy, canKidnap: false, canTimeoutOrFlee: false, canSteal: false), map, raid);

            GameDataSaveLoader.SaveGame(BattleSaveName);
            string path = GenFilePaths.FilePathForSavedGame(BattleSaveName);
            Check(File.Exists(path), "the battle is saved, with " + Fighters(map).Count + " fighters: " + colonists + " colonists added and "
                + raiders + " raiders");
        }

        private void PlayBattle()
        {
            Check(PerfLoad.Done, "the battle was loaded from the main menu");
            bool probe = scenario == "perf-probe";
            bool withMod = probe || scenario.StartsWith("perf-on-", StringComparison.Ordinal);
            if (!Check(OldWoundsLoaded == withMod, withMod ? "Old Wounds is loaded" : "Old Wounds isn't loaded")
                || !Check(Find.TickManager.Paused, "the game is paused, so that every tick of the battle is the benchmark's"))
            {
                return;
            }
            if (probe)
            {
                string problem = PerfProbe.Install(OldWoundsId, out int timed, out int rebuilt);
                if (!Check(problem == null, "each of Old Wounds' " + timed + " patch methods is timed, in the " + rebuilt + " game methods it patches",
                    problem))
                {
                    return;
                }
            }
            Map map = Find.CurrentMap;
            List<Pawn> fighters = Fighters(map);
            int colonists = map.mapPawns.FreeColonistsSpawnedCount;
            int ticks = Arg("owperfticks", 5000);
            // How long each tick takes, and in the probe run how much of it is Old Wounds' own code. Made before the
            // allocations are counted.
            long[] tickTimes = new long[ticks];
            long[] ownTimes = new long[probe ? ticks : 0];
            // The last tick by which the battle log had grown: how long the fighting went on.
            int foughtTicks = 0;
            int entriesSeen = Find.BattleLog.Battles.Sum(b => b.Entries.Count);
            int startTick = Find.TickManager.TicksGame;
            int entriesBefore = Find.BattleLog.Battles.Sum(b => b.Entries.Count);

            long heapStart = HeapAfterCollect();
            string detailStart = HeapDetail();
            int[] collectionsStart = Collections();
            Process process = Process.GetCurrentProcess();
            process.Refresh();
            long workingSetStart = process.WorkingSet64;
            TimeSpan cpuStart = process.TotalProcessorTime;
            long allocatedStart = GC.GetTotalAllocatedBytes(true);
            Stopwatch watch = new Stopwatch();
            List<long> chunks = new List<long>();
            // The state of the battle after each part, to see where two runs that played different battles parted.
            List<string> trace = new List<string> { Fingerprint(map) };
            long traceAllocated = 0;
            // Within one frame, from one seed: nothing between the ticks draws from the battle's random numbers.
            Rand.PushState(Seed);
            try
            {
                for (int done = 0; done < ticks; done += Chunk)
                {
                    long before = watch.ElapsedMilliseconds;
                    watch.Start();
                    long tickStart = Stopwatch.GetTimestamp();
                    for (int i = done; i < done + Chunk && i < ticks; i++)
                    {
                        long ownStart = PerfProbe.Elapsed;
                        Find.TickManager.DoSingleTick();
                        long tickEnd = Stopwatch.GetTimestamp();
                        tickTimes[i] = tickEnd - tickStart;
                        tickStart = tickEnd;
                        if (probe)
                        {
                            ownTimes[i] = PerfProbe.Elapsed - ownStart;
                        }
                    }
                    watch.Stop();
                    chunks.Add(watch.ElapsedMilliseconds - before);
                    long traceStart = GC.GetTotalAllocatedBytes(true);
                    trace.Add(Fingerprint(map));
                    int entriesNow = Find.BattleLog.Battles.Sum(b => b.Entries.Count);
                    if (entriesNow > entriesSeen)
                    {
                        foughtTicks = Math.Min(done + Chunk, ticks);
                    }
                    entriesSeen = entriesNow;
                    traceAllocated += GC.GetTotalAllocatedBytes(true) - traceStart;
                }
            }
            finally
            {
                Rand.PopState();
            }
            long allocated = GC.GetTotalAllocatedBytes(true) - allocatedStart - traceAllocated;
            process.Refresh();
            double cpuMs = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
            int[] collections = Collections().Zip(collectionsStart, (a, b) => a - b).ToArray();
            long heapEnd = HeapAfterCollect();
            string detailEnd = HeapDetail();

            int deaths = fighters.Count(p => p.Dead);
            int downed = fighters.Count(p => !p.Dead && p.Downed);
            int injuries = fighters.Sum(p => p.health.hediffSet.hediffs.Count(h => h is Hediff_Injury || h is Hediff_MissingPart));
            int entries = Find.BattleLog.Battles.Sum(b => b.Entries.Count) - entriesBefore;
            Check(Find.TickManager.TicksGame - startTick == ticks, "the game played exactly the benchmark's " + ticks + " ticks",
                (Find.TickManager.TicksGame - startTick).ToString());
            Check(injuries > fighters.Count && deaths + downed > fighters.Count / 4, "a battle took place: " + injuries + " wounds, "
                + deaths + " dead and " + downed + " down of " + fighters.Count);
            long probeTicks = PerfProbe.Elapsed;

            // The save, with Old Wounds' causes in it when it is loaded.
            string saveName = "OWPerf_After_" + scenario;
            Stopwatch saving = Stopwatch.StartNew();
            GameDataSaveLoader.SaveGame(saveName);
            saving.Stop();
            // Sizes in bytes, as the file holds them, not in the characters of the text read from it.
            string savePath = GenFilePaths.FilePathForSavedGame(saveName);
            long saveBytes = new FileInfo(savePath).Length;
            string saved = File.ReadAllText(savePath);
            long causesInSave = Regex.Matches(saved, "<oldWounds>.*?</oldWounds>", RegexOptions.Singleline).Cast<Match>()
                .Sum(m => (long)System.Text.Encoding.UTF8.GetByteCount(m.Value));
            Check(withMod == (causesInSave > 0), withMod ? "the save has Old Wounds' causes" : "the save has no causes");
            long probeSaveTicks = PerfProbe.Elapsed - probeTicks;

            // What the causes alone hold: the heap with them, then without, once every one is released.
            int causes = 0;
            long causesHeld = 0;
            if (withMod)
            {
                long withCauses = HeapAfterCollect();
                causes = ReleaseCauses();
                causesHeld = withCauses - HeapAfterCollect();
                Check(causes > fighters.Count, "Old Wounds kept a cause for the battle's wounds: " + causes);
            }

            process.Refresh();
            string battle = "deaths:" + deaths + ",downed:" + downed + ",injuries:" + injuries + ",entries:" + entries;
            if (probe)
            {
                // What the timers themselves add to each call they time.
                double timerMs = PerfProbe.TimerCostMs();
                Check(PerfProbe.Calls(m => m.Contains("AddDirect")) >= causes, "Old Wounds' patch on adding a wound was timed each time it ran",
                    PerfProbe.Calls(m => m.Contains("AddDirect")) + " calls");
                foreach (string line in PerfProbe.Report())
                {
                    Log.Message(P + "PROBE " + line);
                }
                Log.Message(P + "PROBE total ticks_ms=" + Ms(probeTicks) + " save_ms=" + Ms(probeSaveTicks) + " calls=" + PerfProbe.Calls(m => true)
                    + " timer_cost_ms=" + Math.Round(timerMs * PerfProbe.Calls(m => true), 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + TickTimes("own_tick", ownTimes));
            }
            Log.Message(P + "PERF scenario=" + scenario + " oldwounds=" + (probe ? "probe" : withMod ? "on" : "off") + " fighters=" + fighters.Count
                + " colonists=" + colonists + " fought_ticks=" + foughtTicks + " tps=" + Number(ticks * 1000.0 / watch.Elapsed.TotalMilliseconds, 1)
                + TickTimes("tick", tickTimes) + " slow_ticks=" + tickTimes.Count(t => t * 1000.0 / Stopwatch.Frequency > TickBudgetMs)
                + " ticks=" + ticks + " wall_ms=" + watch.ElapsedMilliseconds + " cpu_ms=" + Math.Round(cpuMs)
                + " alloc_mb=" + Mb(allocated) + " gc=" + string.Join("/", collections)
                + " heap_start_mb=" + Mb(heapStart) + " heap_end_mb=" + Mb(heapEnd) + " heap_growth_mb=" + Mb(heapEnd - heapStart)
                + " causes=" + causes + " causes_kb=" + Math.Round(causesHeld / 1024.0, 1)
                + " save_kb=" + Math.Round(saveBytes / 1024.0) + " save_causes_kb=" + Math.Round(causesInSave / 1024.0, 1)
                + " save_ms=" + saving.ElapsedMilliseconds + " working_set_start_mb=" + Mb(workingSetStart) + " working_set_mb=" + Mb(process.WorkingSet64)
                + " startup_ms=" + Math.Round(PerfLoad.StartupMs) + " load_ms=" + PerfLoad.LoadMs
                + " battle=" + battle + " chunks_ms=" + string.Join(",", chunks) + " trace=" + string.Join(",", trace));
            Log.Message(P + "HEAP start " + detailStart);
            Log.Message(P + "HEAP end " + detailEnd);
        }

        /// <summary>
        /// Takes every cause Old Wounds keeps out of its table, holding none, so that a collection frees them; returns how
        /// many there were. Also lets go of the causes its last tooltip blocks keep, up to 16, which would otherwise stay
        /// reachable and be left out of the count. By reflection: this mod names nothing from Old Wounds. What a
        /// collection frees is an estimate of what the causes hold: the heap moves a little on its own.
        /// </summary>
        private int ReleaseCauses()
        {
            MethodInfo tryGet = CausesMethod("TryGet");
            MethodInfo remove = CausesMethod("Remove");
            if (!Check(tryGet != null && remove != null, "Old Wounds' table of causes can be reached, to measure it"))
            {
                return 0;
            }
            int count = 0;
            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead)
            {
                foreach (Hediff hediff in pawn.health?.hediffSet?.hediffs ?? new List<Hediff>())
                {
                    object[] args = { hediff, null };
                    if ((bool)tryGet.Invoke(null, args))
                    {
                        count++;
                        remove.Invoke(null, new object[] { hediff });
                    }
                }
            }
            Type text = GenTypes.GetTypeInAnyAssembly("OldWounds.CauseText");
            if (text?.GetField("kept", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is Array kept)
            {
                foreach (object slot in kept)
                {
                    foreach (string field in new[] { "cause", "last" })
                    {
                        slot?.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.SetValue(slot, null);
                    }
                }
            }
            return count;
        }

        // A method of Old Wounds' table of causes, found by reflection.
        private static MethodInfo CausesMethod(string name) =>
            GenTypes.GetTypeInAnyAssembly("OldWounds.WoundCauses")?.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

        private void MeasureLoad()
        {
            Check(PerfLoad.Done, "the colony was loaded from the main menu");
            bool probe = scenario == "perf-load-probe";
            bool withMod = probe || scenario.StartsWith("perf-load-on-", StringComparison.Ordinal);
            if (!Check(OldWoundsLoaded == withMod, withMod ? "Old Wounds is loaded" : "Old Wounds isn't loaded")
                || !Check(Find.TickManager.Paused, "the game is paused, so that nothing changes while it is measured")
                || probe && !Check(PerfLoad.ProbeProblem == null, "each of Old Wounds' patch methods is timed from before the load",
                    PerfLoad.ProbeProblem))
            {
                return;
            }
            Map map = Find.CurrentMap;
            long heapLoaded = HeapAfterCollect();
            Log.Message(P + "HEAP settled " + HeapDetail());
            Process process = Process.GetCurrentProcess();
            process.Refresh();
            long workingSet = process.WorkingSet64;

            // What a player could look at, as an upper bound: every visible hediff of each pawn on the map, and of the dead
            // in their corpses. Conditions as well as wounds, and the missing parts under a missing part, which the health
            // tab leaves out of its rows. The battle's counts of wounds select otherwise again.
            List<Pawn> pawns = map.mapPawns.AllPawns.Concat(map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>()
                .Select(c => c.InnerPawn)).Where(p => p != null).Distinct().OrderBy(p => p.thingIDNumber).ToList();
            List<(Pawn pawn, Hediff hediff)> wounds = pawns.SelectMany(p => p.health.hediffSet.hediffs.Where(h => h.Visible).Select(h => (p, h))).ToList();
            int causes = 0;
            if (withMod)
            {
                MethodInfo tryGet = CausesMethod("TryGet");
                if (!Check(tryGet != null, "Old Wounds' table of causes can be reached, to count them"))
                {
                    return;
                }
                causes = wounds.Count(w => (bool)tryGet.Invoke(null, new object[] { w.hediff, null }));
            }
            Check(wounds.Count > 0 && (!withMod || causes > 0), "the colony has visible hediffs to look at, " + wounds.Count + ", " + causes
                + " of them with a cause");

            // Each tooltip once, as the first time a player looks at it. Then all of them over and over, in two kinds of
            // pass, taken in turn: each tooltip once, and each six times in a row, as the game asks for a tooltip's text in
            // a frame while it is up (three times each time it draws the tooltips, for at least two GUI events). Old Wounds
            // keeps the lines it adds for the last few wounds shown until the tick moves, so a single pass builds every
            // tooltip anew, as each frame does once while the game runs, and in a frame's pass the five calls after the
            // first take kept lines, as every call does while the game is paused.
            long probeStart = PerfProbe.Elapsed;
            long chars = 0;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch first = Stopwatch.StartNew();
            foreach ((Pawn pawn, Hediff hediff) in wounds)
            {
                chars += hediff.GetTooltip(pawn, false).Length;
            }
            first.Stop();
            long firstAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            long probeFirst = PerfProbe.Elapsed - probeStart;
            const int CallsPerFrame = 6;
            int passes = 0;
            long singleChars = 0, frameChars = 0, singleAllocated = 0, frameAllocated = 0, probeSingle = 0, probeFrames = 0;
            Stopwatch single = new Stopwatch(), frames = new Stopwatch();
            while (passes < 20 || single.ElapsedMilliseconds + frames.ElapsedMilliseconds < 2000)
            {
                long probeBefore = PerfProbe.Elapsed;
                allocated = GC.GetAllocatedBytesForCurrentThread();
                single.Start();
                foreach ((Pawn pawn, Hediff hediff) in wounds)
                {
                    singleChars += hediff.GetTooltip(pawn, false).Length;
                }
                single.Stop();
                singleAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;
                probeSingle += PerfProbe.Elapsed - probeBefore;
                probeBefore = PerfProbe.Elapsed;
                allocated = GC.GetAllocatedBytesForCurrentThread();
                frames.Start();
                foreach ((Pawn pawn, Hediff hediff) in wounds)
                {
                    for (int i = 0; i < CallsPerFrame; i++)
                    {
                        frameChars += hediff.GetTooltip(pawn, false).Length;
                    }
                }
                frames.Stop();
                frameAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;
                probeFrames += PerfProbe.Elapsed - probeBefore;
                passes++;
            }
            Check(singleChars == chars * passes && frameChars == chars * passes * CallsPerFrame, "each tooltip reads the same every time");
            long calls = (long)wounds.Count * passes;
            // A call that takes kept lines: what a frame's five calls after the first add to a single call.
            double keptUs = (frames.Elapsed.TotalMilliseconds - single.Elapsed.TotalMilliseconds) * 1000 / (calls * (CallsPerFrame - 1));
            long keptBytes = (frameAllocated - singleAllocated) / (calls * (CallsPerFrame - 1));

            // What the causes hold now that every tooltip has been shown, their cached texts with them: the cached texts
            // by their size, and all of it by releasing the causes, as the battle runs do.
            long cachedBytes = 0, causesHeld = 0;
            int released = 0;
            if (withMod)
            {
                cachedBytes = CachedTextBytes();
                long withCauses = HeapAfterCollect();
                released = ReleaseCauses();
                causesHeld = withCauses - HeapAfterCollect();
                Check(released >= causes, "every cause was released, to measure what they hold: " + released);
            }

            string save = GenCommandLine.TryGetCommandLineArg("owperfsave", out string name) ? name : "";
            if (probe)
            {
                double timerMs = PerfProbe.TimerCostMs();
                foreach (string line in PerfProbe.Report())
                {
                    Log.Message(P + "LOADPROBE " + line);
                }
                Log.Message(P + "LOADPROBE total load_ms=" + Ms(PerfLoad.ProbeLoadTimestamps) + " first_tooltips_ms=" + Ms(probeFirst)
                    + " single_tooltips_ms=" + Ms(probeSingle) + " frame_tooltips_ms=" + Ms(probeFrames) + " calls=" + PerfProbe.Calls(m => true) + " timer_us="
                    + Math.Round(timerMs * 1000, 3).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            Log.Message(P + "LOAD scenario=" + scenario + " oldwounds=" + (probe ? "probe" : withMod ? "on" : "off") + " save=" + save
                + " save_kb=" + Math.Round(new FileInfo(GenFilePaths.FilePathForSavedGame(save)).Length / 1024.0)
                + " startup_ms=" + Math.Round(PerfLoad.StartupMs) + " load_ms=" + PerfLoad.LoadMs + " heap_at_load_mb=" + Mb(heapAtLoad) + " heap_mb=" + Mb(heapLoaded)
                + " working_set_mb=" + Mb(workingSet) + " hediffs=" + wounds.Count + " causes=" + causes
                + " tip_chars=" + Math.Round((double)chars / wounds.Count) + " tip_first_us=" + Us(first.Elapsed.TotalMilliseconds, wounds.Count)
                + " tip_first_b=" + firstAllocated / wounds.Count + " tip_us=" + Us(single.Elapsed.TotalMilliseconds, calls)
                + " tip_b=" + singleAllocated / calls + " tip_frame_us=" + Us(frames.Elapsed.TotalMilliseconds, calls)
                + " tip_frame_b=" + frameAllocated / calls + " tip_kept_us=" + Math.Round(keptUs, 2).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " tip_kept_b=" + keptBytes + " tip_calls=" + calls + " all_causes=" + released
                + " causes_kb=" + Math.Round(causesHeld / 1024.0, 1) + " cached_kb=" + Math.Round(cachedBytes / 1024.0, 1) + " state=" + Fingerprint(map));
        }

        /// <summary>
        /// The bytes of the texts Old Wounds' causes keep once shown, of each wound's cause and the latest merged into it:
        /// the cause line, the date and the quality's label, each string counted once, at its size in memory on a 64-bit
        /// runtime (22 bytes and two a character, to a multiple of 8). An estimate: the runtime's own layout may differ. -1,
        /// and a failed check, where the mod no longer has one of the members read here, or has it as another type, whose
        /// texts would go uncounted.
        /// </summary>
        private long CachedTextBytes()
        {
            MethodInfo tryGet = CausesMethod("TryGet");
            Type type = GenTypes.GetTypeInAnyAssembly("OldWounds.WoundCause");
            List<string> wrong = new List<string>();
            FieldInfo Field(string name, Type of)
            {
                FieldInfo field = type?.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field == null || field.FieldType != of)
                {
                    wrong.Add(field == null ? "no " + name : name + " is a " + field.FieldType.Name + ", not a " + of.Name);
                }
                return field;
            }
            FieldInfo[] fields = new[] { "cachedDescription", "cachedDate", "cachedQuality" }.Select(name => Field(name, typeof(string))).ToArray();
            FieldInfo lastField = Field("last", type);
            if (tryGet == null)
            {
                wrong.Add("no TryGet");
            }
            if (!Check(wrong.Count == 0, "the causes have the members their cached texts are measured from, each of its type", string.Join(", ", wrong)))
            {
                return -1;
            }
            HashSet<object> seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            long bytes = 0;
            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead)
            {
                foreach (Hediff hediff in pawn.health?.hediffSet?.hediffs ?? new List<Hediff>())
                {
                    object[] args = { hediff, null };
                    if (!(bool)tryGet.Invoke(null, args))
                    {
                        continue;
                    }
                    // The wound's cause and the latest merged into it, which caches its own line once shown.
                    foreach (object cause in new[] { args[1], lastField.GetValue(args[1]) })
                    {
                        foreach (FieldInfo field in fields)
                        {
                            if (cause != null && field.GetValue(cause) is string text && seen.Add(text))
                            {
                                bytes += (22 + 2L * text.Length + 7) & ~7L;
                            }
                        }
                    }
                }
            }
            return bytes;
        }

        private static string Us(double ms, long calls) =>
            Math.Round(ms * 1000 / calls, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // A hash of where each pawn on the map is, whether it is down, how many hediffs it has and what it is doing.
        private static string Fingerprint(Map map)
        {
            uint hash = 2166136261;
            void Mix(int value)
            {
                hash = unchecked((hash ^ (uint)value) * 16777619);
            }
            foreach (Pawn pawn in map.mapPawns.AllPawns.OrderBy(p => p.thingIDNumber))
            {
                Mix(pawn.thingIDNumber);
                Mix(pawn.Position.x);
                Mix(pawn.Position.z);
                Mix(pawn.Downed ? 1 : 0);
                Mix(pawn.health.hediffSet.hediffs.Count);
                Mix(pawn.CurJobDef?.shortHash ?? 0);
            }
            return hash.ToString("x8");
        }

        // The colonists and the raiders, alive or not.
        private static List<Pawn> Fighters(Map map) =>
            map.mapPawns.AllPawns.Where(p => p.RaceProps.Humanlike && (p.Faction == Faction.OfPlayer || p.HostileTo(Faction.OfPlayer))).ToList();

        /// <summary>
        /// The managed heap after a full collection that compacts it, the large objects included: without compacting, the
        /// space between live objects counts too, and it varied by tens of MB between loads of one save.
        /// </summary>
        private static long HeapAfterCollect()
        {
            for (int i = 0; i < 2; i++)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }
            return GC.GetTotalMemory(false);
        }

        /// <summary>
        /// The heap's generations after the last collection, in MB: 0, 1, 2, large objects and pinned objects, and of that the
        /// space between live objects.
        /// </summary>
        private static string HeapDetail()
        {
            GCMemoryInfo info = GC.GetGCMemoryInfo();
            return "gens_mb=" + string.Join("/", info.GenerationInfo.ToArray().Select(g => Mb(g.SizeAfterBytes))) + " fragmented_mb="
                + Mb(info.FragmentedBytes) + " compacted=" + info.Compacted;
        }

        private static int[] Collections() => new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };

        // How the time of a tick spreads over the battle: half the ticks took no longer than the first, 99 in 100 no
        // longer than the third, and none longer than the last.
        private static string TickTimes(string name, long[] times)
        {
            long[] sorted = times.OrderBy(t => t).ToArray();
            string At(double share) => Number(sorted[Math.Max(0, (int)Math.Ceiling(share * sorted.Length) - 1)] * 1000.0 / Stopwatch.Frequency, 3);
            return " " + name + "_p50_ms=" + At(0.5) + " " + name + "_p95_ms=" + At(0.95) + " " + name + "_p99_ms=" + At(0.99)
                + " " + name + "_max_ms=" + At(1);
        }

        private static string Number(double value, int digits) =>
            Math.Round(value, digits).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string Ms(long timestamps) =>
            Math.Round(timestamps * 1000.0 / Stopwatch.Frequency, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string Mb(long bytes) => Math.Round(bytes / 1048576.0, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // The colonists' field: the spot nearest the map's center, on a grid, with mostly open ground around it, from which
        // the map's edge can be reached.
        private static IntVec3 FindHome(Map map)
        {
            List<IntVec3> spots = new List<IntVec3>();
            for (int x = 30; x < map.Size.x - 30; x += 5)
            {
                for (int z = 30; z < map.Size.z - 30; z += 5)
                {
                    spots.Add(new IntVec3(x, 0, z));
                }
            }
            return spots.OrderBy(c => c.DistanceToSquared(map.Center)).FirstOrDefault(c => OpenShare(map, c) >= 0.75f
                && map.reachability.CanReachMapEdge(c, TraverseParms.For(TraverseMode.PassDoors)), IntVec3.Invalid);
        }

        // The raid's field: 35 to 55 cells from the colonists', in any of eight directions, mostly open, and with a way to
        // them.
        private static IntVec3 FindFront(Map map, IntVec3 home)
        {
            foreach (int distance in new[] { 45, 40, 50, 35, 55 })
            {
                for (int angle = 0; angle < 360; angle += 45)
                {
                    IntVec3 c = home + (Vector3Utility.FromAngleFlat(angle) * distance).ToIntVec3();
                    if (c.InBounds(map) && c.DistanceToEdge(map) >= 10 && OpenShare(map, c) >= 0.6f && Open(map, c, home))
                    {
                        return c;
                    }
                }
            }
            return IntVec3.Invalid;
        }

        // How much of the ground within 8 cells of a spot is open: ground a pawn can stand on, not hidden by fog.
        private static float OpenShare(Map map, IntVec3 spot)
        {
            int open = 0, all = 0;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(spot, 8f, true))
            {
                all++;
                if (c.InBounds(map) && c.Standable(map) && !c.Fogged(map))
                {
                    open++;
                }
            }
            return (float)open / all;
        }

        // How far from their field's middle the fighters stand: farther in a large battle, so that there is room for all.
        private static int Spread(int fighters, int least) => Math.Max(least, (int)Math.Ceiling(1.1 * Math.Sqrt(fighters)));

        // A free cell of open ground near a spot, from which the colonists' field can be walked to.
        private static IntVec3 Near(Map map, IntVec3 spot, IntVec3 home, int radius) =>
            CellFinder.TryFindRandomCellNear(spot, map, radius, c => Open(map, c, home) && c.GetFirstPawn(map) == null, out IntVec3 cell) ? cell : spot;

        private static bool Open(Map map, IntVec3 c, IntVec3 home) =>
            c.Standable(map) && !c.Fogged(map) && map.reachability.CanReach(c, home, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors));

        private bool Check(bool ok, string what, string detail = null)
        {
            checks++;
            if (ok)
            {
                Log.Message(P + "PASS " + what);
            }
            else
            {
                failures++;
                Log.Warning(P + "FAIL " + what + (detail == null ? "" : " (" + detail + ")"));
            }
            return ok;
        }

        private void Finish(string abortReason)
        {
            bool pass = abortReason == null && failures == 0 && checks > 0;
            Log.Message(P + "RESULT " + (pass ? "PASS" : "FAIL") + " scenario=" + scenario + " checks=" + checks + " failed=" + failures
                + (abortReason == null ? "" : " aborted: " + abortReason));
            step = 10;
            frames = 0;
        }
    }

    /// <summary>
    /// For perf-probe: times Old Wounds' own code. Each of its patch methods, found in Harmony's records of the game's
    /// patched methods, gets a timer around it; then Harmony rebuilds those game methods, so that none still holds a copy of
    /// a patch method compiled into it, which would run without its timer. A patch method called within another is timed as part of
    /// it. By reflection: this mod builds without Harmony, which the game needn't load for it.
    /// </summary>
    public static class PerfProbe
    {
        private static int depth;
        private static readonly Dictionary<MethodBase, long[]> times = new Dictionary<MethodBase, long[]>();

        internal static long Elapsed { get; private set; }

        public static void Start(out long __state) => __state = depth++ == 0 ? Stopwatch.GetTimestamp() : -1;

        public static void Stop(long __state, MethodBase __originalMethod)
        {
            depth--;
            if (!times.TryGetValue(__originalMethod, out long[] time))
            {
                times[__originalMethod] = time = new long[2];
            }
            time[0]++;
            if (__state >= 0)
            {
                long elapsed = Stopwatch.GetTimestamp() - __state;
                time[1] += elapsed;
                Elapsed += elapsed;
            }
        }

        public static void Rebuild()
        {
        }

        internal static long Calls(Func<string, bool> which) => times.Where(t => which(Name(t.Key))).Sum(t => t.Value[0]);

        internal static IEnumerable<string> Report() => times.OrderByDescending(t => t.Value[1]).Select(t => "method=" + Name(t.Key)
            + " calls=" + t.Value[0] + " ms=" + Math.Round(t.Value[1] * 1000.0 / Stopwatch.Frequency, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));

        private static string Name(MethodBase method) => method.DeclaringType?.Name + "." + method.Name;

        // The milliseconds that one timed call's own timing takes, from a million timings of nothing.
        internal static double TimerCostMs()
        {
            const int n = 1000000;
            MethodBase self = typeof(PerfProbe).GetMethod(nameof(Rebuild));
            long elapsed = Elapsed;
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                Start(out long state);
                Stop(state, self);
            }
            watch.Stop();
            times.Remove(self);
            Elapsed = elapsed;
            return watch.Elapsed.TotalMilliseconds / n;
        }

        /// <summary>Puts the timers in place; returns what went wrong, or null.</summary>
        internal static string Install(string ownerId, out int timed, out int rebuilt)
        {
            timed = rebuilt = 0;
            Type harmonyType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("HarmonyLib.Harmony")).FirstOrDefault(t => t != null);
            Type methodType = harmonyType?.Assembly.GetType("HarmonyLib.HarmonyMethod");
            ConstructorInfo harmonyMethod = methodType?.GetConstructor(new[] { typeof(MethodInfo) });
            MethodInfo patch = harmonyType?.GetMethod("Patch", new[] { typeof(MethodBase), methodType, methodType, methodType, methodType });
            MethodInfo unpatch = harmonyType?.GetMethod("Unpatch", new[] { typeof(MethodBase), typeof(MethodInfo) });
            if (harmonyMethod == null || patch == null || unpatch == null)
            {
                return "Harmony's API wasn't found";
            }
            List<MethodBase> originals = new List<MethodBase>();
            List<MethodInfo> patchMethods = new List<MethodInfo>();
            foreach (MethodBase original in ((IEnumerable<MethodBase>)harmonyType.GetMethod("GetAllPatchedMethods").Invoke(null, null)).ToList())
            {
                object info = harmonyType.GetMethod("GetPatchInfo").Invoke(null, new object[] { original });
                foreach (string kind in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
                {
                    foreach (object each in (System.Collections.IEnumerable)info.GetType().GetField(kind).GetValue(info))
                    {
                        if ((string)each.GetType().GetField("owner").GetValue(each) == ownerId)
                        {
                            if (kind == "Transpilers")
                            {
                                return "a transpiler can't be timed: " + original;
                            }
                            originals.Add(original);
                            patchMethods.Add((MethodInfo)each.GetType().GetProperty("PatchMethod").GetValue(each));
                        }
                    }
                }
            }
            if (patchMethods.Count == 0)
            {
                return "Old Wounds has no patches in Harmony's records";
            }
            object harmony = Activator.CreateInstance(harmonyType, "owtest.perfprobe");
            object start = harmonyMethod.Invoke(new object[] { typeof(PerfProbe).GetMethod(nameof(Start)) });
            object stop = harmonyMethod.Invoke(new object[] { typeof(PerfProbe).GetMethod(nameof(Stop)) });
            foreach (MethodInfo method in patchMethods.Distinct())
            {
                patch.Invoke(harmony, new[] { method, start, stop, null, null });
                timed++;
            }
            MethodInfo rebuild = typeof(PerfProbe).GetMethod(nameof(Rebuild));
            object rebuildPatch = harmonyMethod.Invoke(new object[] { rebuild });
            foreach (MethodBase original in originals.Distinct())
            {
                patch.Invoke(harmony, new[] { original, null, rebuildPatch, null, null });
                unpatch.Invoke(harmony, new object[] { original, rebuild });
                rebuilt++;
            }
            return null;
        }
    }

    /// <summary>
    /// For the benchmark's runs, which start at the main menu: loads the battle perf-setup saved, or for the load runs the
    /// colony a battle run saved after it, and times the load: from the call that starts it to the game components'
    /// LoadedGame, which comes once the game, the world and the maps are loaded and set up. Also notes how long the game
    /// took to start: the static constructors run as it finishes loading its mods, just before the main menu.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class PerfLoad
    {
        private static readonly Stopwatch watch = new Stopwatch();

        public static bool Done { get; private set; }

        internal static double StartupMs { get; private set; }

        internal static long LoadMs { get; private set; }

        internal static string ProbeProblem { get; private set; }

        internal static long ProbeLoadTimestamps { get; private set; }

        static PerfLoad()
        {
            StartupMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            if (GenCommandLine.TryGetCommandLineArg("owtest", out string scenario) && OWPerfComponent.IsPerf(scenario) && scenario != "perf-setup")
            {
                LongEventHandler.QueueLongEvent(() => Load(scenario), "LoadingLongEvent", false, null);
            }
        }

        internal static void Loaded()
        {
            watch.Stop();
            LoadMs = watch.ElapsedMilliseconds;
            ProbeLoadTimestamps = PerfProbe.Elapsed;
        }

        private static void Load(string scenario)
        {
            string save = OWPerfComponent.BattleSaveName;
            if (OWPerfComponent.IsLoad(scenario) && !GenCommandLine.TryGetCommandLineArg("owperfsave", out save))
            {
                Log.Error("[OWTEST] RESULT FAIL checks=0 failed=0 aborted: the runner found no two battle runs that played the same battle, to load"
                    + " what they saved");
                Root.Shutdown();
                return;
            }
            string path = GenFilePaths.FilePathForSavedGame(save);
            if (!File.Exists(path))
            {
                Log.Error("[OWTEST] RESULT FAIL checks=0 failed=0 aborted: nothing saved at " + path);
                Root.Shutdown();
                return;
            }
            if (scenario == "perf-load-probe")
            {
                ProbeProblem = PerfProbe.Install("githubcreaker.OldWounds", out _, out _);
            }
            Done = GenScene.InEntryScene && Current.Game == null;
            Log.Message("[OWTEST] loading " + save);
            watch.Restart();
            GameDataSaveLoader.LoadGame(save);
        }
    }
}
