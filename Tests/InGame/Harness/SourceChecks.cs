using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace OWTest
{
    public partial class OWTestComponent
    {
        private static List<Hediff> ListedWounds(Pawn pawn)
        {
            var visible = pawn.health.hediffSet.hediffs.Where(h => h.Visible && (h is Hediff_Injury || h is Hediff_MissingPart) && h.def.isBad).ToList();
            return visible.Except(UnderLostParts(pawn, visible)).ToList();
        }

        private void CasketChecks(Map map, Pawn attacker)
        {
            Rand.PushState(74810);
            try
            {
                foreach (DestroyMode mode in new[] { DestroyMode.Deconstruct, DestroyMode.KillFinalize })
                {
                    IntVec3 cell = MiddleFirst(map, 48f).First(c =>
                        CellRect.CenteredOn(c, 2).Cells.All(t => t.InBounds(map) && t.Standable(map) && t.GetFirstPawn(map) == null && t.GetEdifice(map) == null));
                    var casket = (Building_CryptosleepCasket)GenSpawn.Spawn(ThingDef.Named("CryptosleepCasket"), cell, map);
                    casket.SetFaction(Faction.OfPlayer);
                    Pawn pawn = MakeColonist(mode == DestroyMode.Deconstruct ? "Safe" : "Sleeper", map);
                    pawn.DeSpawn();
                    if (!Check(casket.TryAcceptThing(pawn, false), "a healthy pawn enters the casket for " + mode))
                    {
                        return;
                    }
                    int token = ActionContexts.BeginCasket(casket);
                    try
                    {
                        Check(ActionContexts.PushInjuries(attacker) == 0 && ActionContexts.PushInjuries(pawn, false) == 0,
                            "the casket ignores other pawns and the leg injury helper");
                        int inner = ActionContexts.PushInjuries(pawn);
                        try
                        {
                            BodyPartRecord part = PartNamed(pawn, "Arm");
                            var hit = OldWounds.Capture.Record(pawn, HediffMaker.MakeHediff(HediffDefOf.Cut, pawn, part),
                                Plain(DamageDefOf.Cut, 3f, attacker, part), false);
                            Check(inner > 0 && hit.Evidence == Evidence.Observed && hit.Attacker == attacker.LabelShort,
                                "an independent hit on the occupant still credits the attacker");
                        }
                        finally { ActionContexts.PopTo(inner); }
                    }
                    finally { ActionContexts.PopTo(token); }
                    casket.Destroy(mode);
                    var wounds = ListedWounds(pawn);
                    if (mode == DestroyMode.Deconstruct)
                    {
                        Check(pawn.Spawned && !pawn.Downed && wounds.Count == 0, "deconstructing a casket releases its occupant unharmed");
                        continue;
                    }
                    string date = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile));
                    Check(pawn.Downed && !pawn.Dead && wounds.Count > 0 && wounds.All(h =>
                        Cause(h) is WoundCause c && c.Context == WoundContext.CasketDestroyed && c.Evidence == Evidence.Contextual
                        && c.Attacker == null && c.Tick == Find.TickManager.TicksGame && c.Place == map.Parent.LabelCap
                        && c.tile == map.Tile.ToString() && c.hasLongitude && Tip(h, pawn) is string tip
                        && tip.Contains("Cause: destruction of a cryptosleep casket") && CountOf(tip, "Cause:") == 1
                        && tip.Contains(date) && tip.Contains("at " + c.Place) && HasTimeSince(tip)),
                        "every wound from the destroyed casket keeps the original map, date and cause",
                        string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, pawn))));
                    if (wounds.Count > 0)
                    {
                        Sample("destroyed cryptosleep casket", Tip(wounds[0], pawn));
                    }
                }
                Check(ActionContexts.Depth == 0, "casket destruction leaves no action in progress");
            }
            finally { Rand.PopState(); }
        }

        private static readonly string[] FishAccidents = { "PiranhaBite", "PiranhaAttack", "DogfishBite", "CatfishSpine", "MarlinAttack", "FrostfishAttack" };
        private static List<NegativeFishingOutcomeDef> fishingOptions;

        private static bool SetFishingOptions(ref List<NegativeFishingOutcomeDef> __result)
        {
            __result = fishingOptions;
            return false;
        }

        private void FishingChecks(Map map)
        {
            var damaging = DefDatabase<NegativeFishingOutcomeDef>.AllDefsListForReading
                .Where(o => o.modContentPack?.IsOfficialMod == true && o.damageDef != null).Select(o => o.defName).ToList();
            Check(new HashSet<string>(FishAccidents).SetEquals(damaging),
                "every damaging official fishing outcome has a regression case and checklist entry",
                "game outcomes: " + string.Join(", ", damaging));
            // Control the possible catches only. The real job still chooses one, deals the hit and sends the letter.
            var harmony = new Harmony("owtest.fishing");
            var pick = AccessTools.Method(typeof(FishingUtility), nameof(FishingUtility.GetNegativeFishingOutcomes));
            int previous = map.waterBodyTracker.lastNegativeCatchTick;
            Rand.PushState(41916);
            try
            {
                harmony.Patch(pick, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(SetFishingOptions)));
                foreach (string name in FishAccidents)
                {
                    NegativeFishingOutcomeDef outcome = DefDatabase<NegativeFishingOutcomeDef>.GetNamed(name);
                    Pawn angler = MakeColonist(name, map);
                    fishingOptions = new List<NegativeFishingOutcomeDef> { outcome };
                    Fish(angler);
                    var wounds = ListedWounds(angler);
                    string date = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile));
                    Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Fishing
                        && c.Evidence == Evidence.Contextual && c.Attacker == null && c.damageDef == outcome.damageDef.defName
                        && c.ContextDef == name && c.contextLabel == outcome.letterLabel && c.Tick == Find.TickManager.TicksGame
                        && Tip(h, angler) is string tip && tip.Contains("Cause: fishing accident (" + outcome.letterLabel + ")")
                        && CountOf(tip, "Cause:") == 1 && tip.Contains(date) && HasTimeSince(tip)),
                        "the fishing job identifies " + name + " on each wound and dates it",
                        string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, angler))));
                    if (wounds.Count > 0)
                    {
                        Sample(name, Tip(wounds[0], angler));
                    }
                }

                // Armor can turn a bite blunt; Combat Extended's lets it through.
                Pawn padded = MakeColonist("Tarp", map);
                fishingOptions = new List<NegativeFishingOutcomeDef> { DefDatabase<NegativeFishingOutcomeDef>.GetNamed("PiranhaBite") };
                Fish(padded, ThroughArmor);
                Check(ListedWounds(padded).Count > 0 && ListedWounds(padded).All(h => Cause(h)?.ContextDef == "PiranhaBite" && Cause(h).damageDef == (WithCombatExtended ? "Bite" : "Blunt")
                    && Tip(h, padded).Contains("Cause: fishing accident (" + fishingOptions[0].letterLabel + ")")),
                    "a fish's bite that armor turned blunt still names the fish", string.Join("; ", ListedWounds(padded).Select(Describe)));

                // Both can bite for exactly the same amount. The letter must distinguish the fish.
                Pawn choice = MakeColonist("Reed", map);
                fishingOptions = new List<NegativeFishingOutcomeDef> { DefDatabase<NegativeFishingOutcomeDef>.GetNamed("PiranhaBite"),
                    DefDatabase<NegativeFishingOutcomeDef>.GetNamed("DogfishBite") };
                var oldLetters = Find.LetterStack.LettersListForReading.ToList();
                Fish(choice);
                var sent = Find.LetterStack.LettersListForReading.Except(oldLetters).Single(l => l.lookTargets?.PrimaryTarget.Thing == choice);
                var chosen = fishingOptions.Single(o => o.letterLabel == sent.Label.RawText);
                var bites = ListedWounds(choice);
                Check(bites.Count > 0 && bites.All(h => Cause(h)?.ContextDef == chosen.defName), "the letter distinguishes two identical fishing bites");

                // Simulate a translation or another mod giving two possible catches the same title.
                Pawn unclear = MakeColonist("Brook", map);
                string saved = fishingOptions[1].letterLabel;
                try
                {
                    fishingOptions[1].letterLabel = fishingOptions[0].letterLabel;
                    Fish(unclear);
                }
                finally { fishingOptions[1].letterLabel = saved; }
                var ambiguous = ListedWounds(unclear);
                Check(ambiguous.Count > 0 && ambiguous.All(h => Cause(h)?.Context == WoundContext.Fishing
                    && Cause(h).ContextDef == null && Tip(h, unclear).Split('\n').Contains("Cause: fishing accident")),
                    "ambiguous fishing letters leave the fish unnamed");
                var stray = new DamageInfo(DamageDefOf.Bite, 5f);
                stray.SetBodyRegion(BodyPartHeight.Undefined, BodyPartDepth.Outside);
                int token = ActionContexts.PushHit(choice, stray);
                try { Check(token == 0 && !FishingInjury.Active, "a bite in the same tick after fishing has no fishing context"); }
                finally { ActionContexts.PopTo(token); }
            }
            finally
            {
                harmony.Unpatch(pick, HarmonyPatchType.Prefix, harmony.Id);
                fishingOptions = null;
                map.waterBodyTracker.lastNegativeCatchTick = previous;
                Rand.PopState();
            }

            void Fish(Pawn pawn, Action<Pawn, Action> armor = null)
            {
                var driver = new JobDriver_Fish { pawn = pawn, job = JobMaker.MakeJob(JobDefOf.Fish, map.Center, pawn.Position) };
                var finish = (Toil)AccessTools.Method(typeof(JobDriver_Fish), "CompleteFishingToil").Invoke(driver, null);
                finish.actor = pawn;
                (armor ?? PastArmor)(pawn, finish.initAction);
                driver.ClearToils();
            }
        }

        private void CheckSourceReload(Map map)
        {
            Pawn sleeper = TestPawn(map, "Sleeper");
            Check(sleeper != null && ListedWounds(sleeper).Any(h => Cause(h)?.Context == WoundContext.CasketDestroyed
                && Tip(h, sleeper).Contains("Cause: destruction of a cryptosleep casket") && Tip(h, sleeper).Contains("at " + map.Parent.LabelCap)),
                "after reload the casket wounds still name the cause and place");
            if (ModsConfig.OdysseyActive)
            {
                foreach (string name in FishAccidents)
                {
                    Pawn angler = TestPawn(map, name);
                    string title = DefDatabase<NegativeFishingOutcomeDef>.GetNamed(name).letterLabel;
                    Check(angler != null && ListedWounds(angler).Any(h => Cause(h)?.ContextDef == name
                        && Tip(h, angler).Contains("Cause: fishing accident (" + title + ")")), name + " still identifies the catch after reload");
                }
            }
        }

        // Reuse the map made by OrbitChecks. Run the real generators during map initialization
        // and inspect the surviving wounds after the game has returned to play.
        private static List<(string source, Pawn pawn)> generated;
        private static Pawn podBiteTarget;
        private static Pawn resident;

        private Map MapGenerationChecks(Map home, PlanetTile tile)
        {
            // Someone from before, whom the game brings back to live on the new map.
            Pawn returning = !ModsConfig.IdeologyActive ? null
                : PawnWhoLeft("Egret", AllTestPawns(home).First(p => ((NameTriple)p.Name).Nick == "Zed").Faction);
            resident = returning;
            var harmony = new Harmony("owtest.mapgeneration");
            var callback = AccessTools.Method(typeof(MapComponentUtility), nameof(MapComponentUtility.MapGenerated));
            generated = new List<(string, Pawn)>();
            try
            {
                harmony.Patch(callback, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(GenerateOccupants)));
                Map map = GetOrGenerateMapUtility.GetOrGenerateMap(tile, new IntVec3(50, 1, 50), DefDatabase<WorldObjectDef>.GetNamed("Space"));
                var originals = new[] { nameof(PodContentsType.AncientHalfEaten), nameof(PodContentsType.AncientIncapped),
                    nameof(PodContentsType.Slave), "a three-day-old corpse", "a simulated killing by another pawn" };
                Check(Current.ProgramState == ProgramState.Playing && originals.All(s => generated.Count(g => g.source == s) == 1),
                    "the new map generated three pod occupants and both simulated killings");
                foreach (string site in new[] { "room", "settlement", "gravship", "distress call" })
                {
                    if (site == "distress call" && !ModsConfig.AnomalyActive)
                    {
                        continue;
                    }
                    var bodies = generated.Where(g => g.source == site).ToList();
                    Check(bodies.Count > 0 && bodies.All(g => g.pawn.Dead && g.pawn.Corpse?.Map == map)
                        && (site != "settlement" || bodies.All(g => g.pawn.Corpse.Age >= GenDate.TicksPerDay))
                        && (site != "gravship" || bodies.All(g => g.pawn.RaceProps.IsMechanoid)),
                        site + " generator placed its own victims on the new map");
                }
                foreach ((string source, Pawn pawn) in generated)
                {
                    var wounds = ListedWounds(pawn);
                    if (source == nameof(PodContentsType.AncientHalfEaten))
                    {
                        Check(podBiteTarget == pawn && wounds.Any(h => h.def == HediffDefOf.Bite
                            && h.Part == pawn.RaceProps.body.corePart && !h.IsPermanent()),
                            "the pod generator gave the half-eaten soldier a fresh bite naming the soldier as its source",
                            string.Join("\n", wounds.Select(Describe)));
                    }
                    Check(wounds.Count > 0 && wounds.Any(h => !h.IsPermanent()) && wounds.All(h =>
                        Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting && c.Tick == -1 && c.absTick == -1 && c.age == -1
                        && !c.hasLongitude && c.tile == null && c.Attacker == null && c.WeaponDef == null && c.Place == null
                        && c.Merges == 0 && Tip(h, pawn) is string tip && tip.Contains("Cause: unknown, from before ")
                        && !tip.Contains("just now") && !tip.Contains("ago)") && !tip.Contains("On record for")),
                        source + " has no invented attacker or date after map generation", string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, pawn))));
                }
                if (returning != null)
                {
                    CheckOldScars(ListedWounds(returning), returning, "the scars of a pawn brought back as a map is made have a cause and no date");
                }
                return map;
            }
            finally
            {
                harmony.Unpatch(callback, HarmonyPatchType.Postfix, harmony.Id);
                resident = null;
                generated = null;
                podBiteTarget = null;
            }
        }

        // Random armor can stop every bite or turn it into blunt damage. Keep the game's
        // instigator and damage, but ensure one bite reaches a part that cannot be severed.
        private static void FirstPodBite(Thing __instance, ref DamageInfo dinfo)
        {
            if (podBiteTarget != null || !(__instance is Pawn pawn) || dinfo.Def != DamageDefOf.Bite
                || dinfo.Instigator != pawn || PawnGenerator.IsBeingGenerated(pawn))
            {
                return;
            }
            podBiteTarget = pawn;
            dinfo.SetHitPart(pawn.RaceProps.body.corePart);
            dinfo.SetAllowDamagePropagation(false);
            dinfo.SetIgnoreArmor(true);
        }

        private static void GenerateOccupants(Map map)
        {
            if (Current.ProgramState != ProgramState.MapInitializing)
            {
                return;
            }
            Rand.PushState(15468);
            try
            {
                int x = 10;
                foreach (PodContentsType type in new[] { PodContentsType.AncientHalfEaten, PodContentsType.AncientIncapped, PodContentsType.Slave })
                {
                    Building_AncientCryptosleepCasket SpawnPod() => RoomGenUtility.SpawnCryptoCasket(new IntVec3(x, 0, 12), map, Rot4.North,
                        Find.UniqueIDsManager.GetNextAncientCryptosleepCasketGroupID(), type, ThingSetMakerDefOf.MapGen_AncientPodContents);
                    Building_AncientCryptosleepCasket pod;
                    if (type == PodContentsType.AncientHalfEaten)
                    {
                        var harmony = new Harmony("owtest.podbite");
                        var hit = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
                        try
                        {
                            harmony.Patch(hit, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(FirstPodBite)));
                            pod = SpawnPod();
                        }
                        finally { harmony.Unpatch(hit, HarmonyPatchType.Prefix, harmony.Id); }
                    }
                    else
                    {
                        pod = SpawnPod();
                    }
                    x += 5;
                    Pawn person = pod.GetDirectlyHeldThings().Select(t => t is Corpse body ? body.InnerPawn : t as Pawn)
                        .First(p => p?.RaceProps.Humanlike == true);
                    generated.Add((type.ToString(), person));
                }
                for (int i = 0; i < 20 && !generated.Any(g => g.source == "a three-day-old corpse"); i++)
                {
                    var corpse = RoomGenUtility.SpawnCorpse(new IntVec3(14, 0, 18), PawnKindDefOf.Villager, GenDate.TicksPerDay * 3, map, DamageDefOf.Bullet);
                    if (WasKilled(corpse.InnerPawn))
                    {
                        generated.Add(("a three-day-old corpse", corpse.InnerPawn));
                    }
                }
                Pawn killer = PawnGenerator.GeneratePawn(PawnKindDefOf.AncientSoldier, Faction.OfAncients);
                Pawn victim = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager);
                HealthUtility.SimulateKilledByPawn(victim, killer);
                GenSpawn.Spawn(victim.Corpse, new IntVec3(16, 0, 18), map);
                Find.WorldPawns.PassToWorld(killer, PawnDiscardDecideMode.Discard);
                generated.Add(("a simulated killing by another pawn", victim));
                SiteCorpses(map);
                if (resident != null)
                {
                    AskingForScars(resident, () => PawnGenerator.RedressPawn(resident,
                        new PawnGenerationRequest(resident.kindDef, resident.Faction, tile: map.Tile, forceNoGear: true)));
                }
            }
            finally { Rand.PopState(); }
        }

        // SpawnCorpse, which the rooms use too, can be given someone who is already dead, such as of an illness of old age.
        // It then skips the killing, and the body has at most old scars. Those are rare, so another body is made instead,
        // and 20 in a row fail the check.
        private static bool WasKilled(Pawn pawn) => ListedWounds(pawn).Any(h => !h.IsPermanent());

        // Exercise the actual corpse-producing steps without generating an entire
        // settlement on the test map. Give the generators clear ground in orbit.
        private static void SiteCorpses(Map map)
        {
            IntVec3 root = new IntVec3(34, 0, 34);
            foreach (IntVec3 cell in CellRect.CenteredOn(root, 9))
            {
                map.terrainGrid.SetTerrain(cell, TerrainDefOf.Concrete);
            }
            List<Corpse> Bodies() => map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>().ToList();
            var previous = Bodies();
            void Collect(string site, Func<Pawn, bool> counts = null)
            {
                var current = Bodies();
                foreach (Corpse corpse in current.Except(previous).Where(b => counts == null || counts(b.InnerPawn)))
                {
                    generated.Add((site, corpse.InnerPawn));
                }
                previous = current;
            }
            var room = new LayoutRoom { rects = new List<CellRect> { CellRect.CenteredOn(root, 4) } };
            for (int i = 0; i < 20 && !generated.Any(g => g.source == "room"); i++)
            {
                new RoomPart_Corpse(null).FillRoom(map, room, null, 0f);
                Collect("room", WasKilled);
            }
            var settler = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager);
            AccessTools.Method(typeof(MapGenUtility), "KillSpawnCorpse").Invoke(null,
                new object[] { map, new FloatRange(3f, 4f), settler, root + IntVec3.West * 7 });
            Collect("settlement");
            // The game places no one at some wrecks: it can pick its group of centipedes alone, for points that pay for one
            // while its limit for a single mech is about half that. About one wreck in ten, so more are made until one has
            // victims, and 20 with none fail the check.
            for (int i = 0; i < 20 && !generated.Any(g => g.source == "gravship"); i++)
            {
                AccessTools.Method(typeof(GenStep_GravshipWreckage), "SpawnCorpses").Invoke(new GenStep_GravshipWreckage(),
                    new object[] { map, new GenStepParams(), root });
                Collect("gravship");
            }
            if (ModsConfig.AnomalyActive)
            {
                Pawn beast = PawnGenerator.GeneratePawn(PawnKindDefOf.Fingerspike, Faction.OfEntities);
                Pawn resident = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager);
                DistressCallUtility.SpawnCorpses(map, new[] { resident }, new[] { beast }, root, 5);
                Collect("distress call");
                Find.WorldPawns.PassToWorld(beast, PawnDiscardDecideMode.Discard);
            }
        }
    }
}
