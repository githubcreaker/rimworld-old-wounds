using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace OWTest
{
    /// <summary>
    /// The benchmark (run.sh --perf): one large battle, played with and without Old Wounds, timed and measured.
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
    /// Names nothing from Old Wounds, so the game can run it without the mod; it finds Old Wounds' causes by reflection.
    /// The sizes come from -owperfcolonists, -owperfraiders and -owperfticks, which run.sh passes on.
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
        private static readonly string[] Guns = { "Gun_AssaultRifle", "Gun_BoltActionRifle", "Gun_PumpShotgun", "Gun_HeavySMG", "Gun_ChainShotgun" };

        private readonly string scenario;
        private int step;
        private int frames;
        private int checks;
        private int failures;

        public OWPerfComponent(Game game)
        {
            if (GenCommandLine.TryGetCommandLineArg("owtest", out string name) && IsPerf(name))
            {
                scenario = name;
            }
        }

        internal static bool IsPerf(string name) =>
            name == "perf-setup" || name == "perf-probe" || name.StartsWith("perf-on-", StringComparison.Ordinal)
            || name.StartsWith("perf-off-", StringComparison.Ordinal);

        private bool Setup => scenario == "perf-setup";

        // Paused as the battle loads: the first frame after loading ticks the game before any component updates, and
        // at normal speed it would play a tick or two of the battle outside the benchmark.
        public override void LoadedGame()
        {
            if (scenario != null && !Setup)
            {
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
                        Log.Message(P + "start scenario=" + scenario + " run=" + run);
                        if (Setup)
                        {
                            MakeBattle();
                        }
                        else
                        {
                            PlayBattle();
                        }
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
                GenSpawn.Spawn(pawn, Near(map, home, home, 10), map);
                pawn.drafter.Drafted = true;
            }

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
                GenSpawn.Spawn(pawn, Near(map, front, home, 12), map);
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
            int ticks = Arg("owperfticks", 5000);
            int startTick = Find.TickManager.TicksGame;
            int entriesBefore = Find.BattleLog.Battles.Sum(b => b.Entries.Count);

            long heapStart = HeapAfterCollect();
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
                    for (int i = 0; i < Chunk && done + i < ticks; i++)
                    {
                        Find.TickManager.DoSingleTick();
                    }
                    watch.Stop();
                    chunks.Add(watch.ElapsedMilliseconds - before);
                    long traceStart = GC.GetTotalAllocatedBytes(true);
                    trace.Add(Fingerprint(map));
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
            string saved = File.ReadAllText(GenFilePaths.FilePathForSavedGame(saveName));
            long causesInSave = Regex.Matches(saved, "<oldWounds>.*?</oldWounds>", RegexOptions.Singleline).Cast<Match>().Sum(m => (long)m.Length);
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
                    + " timer_cost_ms=" + Math.Round(timerMs * PerfProbe.Calls(m => true), 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            Log.Message(P + "PERF scenario=" + scenario + " oldwounds=" + (probe ? "probe" : withMod ? "on" : "off") + " fighters=" + fighters.Count
                + " ticks=" + ticks + " wall_ms=" + watch.ElapsedMilliseconds + " cpu_ms=" + Math.Round(cpuMs)
                + " alloc_mb=" + Mb(allocated) + " gc=" + string.Join("/", collections)
                + " heap_start_mb=" + Mb(heapStart) + " heap_end_mb=" + Mb(heapEnd) + " heap_growth_mb=" + Mb(heapEnd - heapStart)
                + " causes=" + causes + " causes_kb=" + Math.Round(causesHeld / 1024.0, 1)
                + " save_kb=" + Math.Round(saved.Length / 1024.0) + " save_causes_kb=" + Math.Round(causesInSave / 1024.0, 1)
                + " save_ms=" + saving.ElapsedMilliseconds + " working_set_start_mb=" + Mb(workingSetStart) + " working_set_mb=" + Mb(process.WorkingSet64)
                + " battle=" + battle + " chunks_ms=" + string.Join(",", chunks) + " trace=" + string.Join(",", trace));
        }

        /// <summary>
        /// Takes every cause Old Wounds keeps out of its table, holding none, so that a collection frees them; returns how
        /// many there were. By reflection: this mod names nothing from Old Wounds.
        /// </summary>
        private int ReleaseCauses()
        {
            Type type = GenTypes.GetTypeInAnyAssembly("OldWounds.WoundCauses");
            MethodInfo tryGet = type?.GetMethod("TryGet", BindingFlags.Public | BindingFlags.Static);
            MethodInfo remove = type?.GetMethod("Remove", BindingFlags.NonPublic | BindingFlags.Static);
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
            return count;
        }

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

        private static long HeapAfterCollect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return GC.GetTotalMemory(true);
        }

        private static int[] Collections() => new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };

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

    /// <summary>For the benchmark's battles, which start at the main menu: loads the battle perf-setup saved.</summary>
    [StaticConstructorOnStartup]
    public static class PerfLoad
    {
        public static bool Done { get; private set; }

        static PerfLoad()
        {
            if (GenCommandLine.TryGetCommandLineArg("owtest", out string scenario) && OWPerfComponent.IsPerf(scenario) && scenario != "perf-setup")
            {
                LongEventHandler.QueueLongEvent(Load, "LoadingLongEvent", false, null);
            }
        }

        private static void Load()
        {
            string path = GenFilePaths.FilePathForSavedGame(OWPerfComponent.BattleSaveName);
            if (!File.Exists(path))
            {
                Log.Error("[OWTEST] RESULT FAIL checks=0 failed=0 aborted: no battle saved at " + path);
                Root.Shutdown();
                return;
            }
            Done = GenScene.InEntryScene && Current.Game == null;
            Log.Message("[OWTEST] loading the battle " + OWPerfComponent.BattleSaveName);
            GameDataSaveLoader.LoadGame(OWPerfComponent.BattleSaveName);
        }
    }
}
