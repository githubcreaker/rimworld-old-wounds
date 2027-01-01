using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
        // Its blast is still spreading when the game is saved.
        private const string DelayedObject = "ShipChunkIncoming";

        private static IEnumerable<(string def, string label)> IncomingObjects()
        {
            yield return ("MeteoriteIncoming", "meteorite impact");
            yield return ("MeteoriteCraterIncoming", "meteorite impact");
            yield return (DelayedObject, "falling ship chunk");
            yield return ("ShipChunkIncoming_SmallExplosion", "falling ship chunk");
            yield return ("CrashedShipPartIncoming", "crashed ship part");
            yield return ("ShuttleCrashing", "crashing shuttle");
            if (ModsConfig.BiotechActive)
            {
                yield return ("ShuttleCrashing_Mechanitor", "crashing mechanitor ship");
            }
            if (ModsConfig.OdysseyActive)
            {
                yield return ("LavaRockIncoming", "falling lava rock");
            }
            if (ModsConfig.AnomalyActive)
            {
                yield return ("WarpedObeliskIncoming", "obelisk impact");
                yield return ("NoctolithIncoming", "noctolith impact");
            }
        }

        // Another mod can stop one of the game's objects exploding. The tests then leave it out.
        private static bool Explodes(string def) => DefDatabase<ThingDef>.GetNamedSilentFail(def)?.skyfaller?.CausesExplosion == true;

        private static List<(string def, string label)> ExplodingObjects() => IncomingObjects().Where(o => Explodes(o.def)).ToList();

        private static List<string> IncomingDifferences()
        {
            var exploding = DefDatabase<ThingDef>.AllDefs.Where(d => d.modContentPack?.IsOfficialMod == true && d.skyfaller?.CausesExplosion == true)
                .Select(d => d.defName).ToHashSet();
            var named = IncomingObjects().Select(o => o.def).ToHashSet();
            return exploding.Except(named).Select(d => "new: " + d).Concat(named.Except(exploding).Select(d => "gone: " + d)).ToList();
        }

        /// <summary>
        /// A game update can add an object that explodes as it lands. It needs a name in IncomingObjects and BlastSource.
        /// Another mod can change the game's own objects, so with one loaded a difference is reported and doesn't fail.
        /// </summary>
        private void IncomingObjectCoverage()
        {
            List<string> differences = IncomingDifferences();
            List<string> otherMods = OtherMods();
            if (otherMods.Count == 0)
            {
                var problems = differences.Concat(IncomingObjects().Where(o => BlastSource.ImpactKey(o.def) == null).Select(o => "no name: " + o.def)).ToList();
                Check(problems.Count == 0, "each of the game's " + IncomingObjects().Count() + " objects that explode on impact has a name",
                    string.Join(", ", problems));
            }
            else if (differences.Count > 0)
            {
                Log.Message(P + "NOTE exploding objects, with " + string.Join(", ", otherMods) + " loaded: " + string.Join(", ", differences)
                    + ". Only the named objects that still explode are tested.");
            }

            // Without its blast a ship chunk must leave every list the tests use.
            SkyfallerProperties chunk = DefDatabase<ThingDef>.GetNamedSilentFail(DelayedObject)?.skyfaller;
            if (chunk == null)
            {
                return;
            }
            float radius = chunk.explosionRadius;
            chunk.explosionRadius = 0f;
            try
            {
                Check(!Explodes(DelayedObject) && ExplodingObjects().All(o => o.def != DelayedObject)
                    && IncomingDifferences().Contains("gone: " + DelayedObject),
                    "a ship chunk that another mod stops exploding is reported and left out of the tests", string.Join(", ", IncomingDifferences()));
            }
            finally { chunk.explosionRadius = radius; }
        }

        private void EnvironmentChecks(Map map, Pawn attacker)
        {
            Rand.PushState(289215);
            try
            {
                // Keep each impact clear of the colony, the other victims and their buildings.
                var used = new List<IntVec3>();
                // Mountains can leave few large clearings near the colony. Only the
                // victim and the adjacent cells need walkable ground.
                using var candidates = map.AllCells.Where(c => !c.InHorDistOf(map.Center, 23f) && !c.CloseToEdge(map, 9))
                    .OrderBy(c => c.DistanceToSquared(map.Center)).GetEnumerator();
                IntVec3 ClearArea()
                {
                    while (candidates.MoveNext())
                    {
                        IntVec3 c = candidates.Current;
                        if (used.Any(u => c.InHorDistOf(u, 12f)) || !CellRect.CenteredOn(c, 1).Cells.All(t => t.Standable(map))
                            || CellRect.CenteredOn(c, 3).Cells.Any(t => t.GetEdifice(map) != null || t.GetFirstPawn(map) != null || t.Roofed(map)))
                        {
                            continue;
                        }
                        used.Add(c);
                        map.fogGrid.Unfog(c);
                        return c;
                    }
                    throw new InvalidOperationException("No clear impact site after placing " + used.Count + " test sites on " + map.Size);
                }

                ExecutionChecks(map, attacker);
                RoofChecks(map, attacker, ClearArea);
                ElectricalChecks(map, attacker, ClearArea);
                DeathExplosionChecks(map, ClearArea);
                IncomingObjectCoverage();
                foreach (var (def, label) in ExplodingObjects())
                {
                    IntVec3 cell = ClearArea();
                    Skyfaller sky = SkyfallerMaker.SpawnSkyfaller(ThingDef.Named(def), cell, map);
                    var blasts = CreatedBlasts(map, () => AccessTools.Method(sky.GetType(), "Impact").Invoke(sky, null));
                    if (Check(blasts.Count == 1 && blasts[0].Position == cell, def + " produced its impact blast"))
                    {
                        Strike(map, def, blasts[0]);
                        if (sky is LavaRockIncoming)
                        {
                            // On its first tick the rock's pool would spread under the victim and could add a burn on reload.
                            Thing lava = cell.GetFirstThing(map, ThingDefOf.LavaEmergenceImmediate);
                            lava?.Destroy();
                            Check(lava?.Destroyed == true && cell.GetTerrain(map).burnDamage == 0,
                                "the lava rock's blast leaves no lava to burn its victim after loading");
                        }
                    }
                }
                var unknown = new WoundCause { evidence = Evidence.Contextual, context = WoundContext.SkyfallerImpact };
                Check(BlastSource.ImpactKey("OtherMod_PrivateCargo") == null
                    && CauseText.Description(unknown, null) == "falling object",
                    "an unfamiliar incoming object has a generic description");
                CheckEnvironmentRecords(map, false);
                NamedBlastChecks(map, attacker, ClearArea);
                // The loader can tick the map before comparing the save. Let the center
                // go off now and slow the wave so the adjacent pawn is still untouched.
                void Pending(Explosion blast, string name)
                {
                    if (SavedWithErrors(blast))
                    {
                        Check(WithCombatExtended, name + "'s blast is one the game saves and loads without an error");
                        DropBlast(blast);
                        return;
                    }
                    blast.damAmount = 6;
                    blast.propagationSpeed = 0.01f;
                    Pawn victim = MakeColonist(name, map, position: blast.Position + IntVec3.East);
                    blast.DoTick();
                    Check(blast.Spawned && ListedWounds(victim).Count == 0 && !victim.IsBurning(),
                        name + " is safe before the delayed blast arrives");
                }
                if (!WithCombatExtended)
                {
                    ProjectileChecks(map, attacker, ClearArea, Pending);
                }
                Pending(LightningAt(map, ClearArea()).Single(), "Afterglow");
                if (Explodes(DelayedObject))
                {
                    var chunk = SkyfallerMaker.SpawnSkyfaller(ThingDef.Named(DelayedObject), ClearArea(), map);
                    Pending(CreatedBlasts(map, () => AccessTools.Method(typeof(Skyfaller), "Impact").Invoke(chunk, null)).Single(), "Drift");
                }
                Pending(SetOffTrap(map, ClearArea(), "TrapIED_HighExplosive", Faction.OfPlayer, attacker), "Scree");
                // The game blames the explosive itself in both cases. Its reference lasts only until the reload.
                Pawn user = TestPawn(map, "Dray");
                Explosion enemyTrap = SetOffTrap(map, ClearArea(), "TrapIED_HighExplosive", attacker.Faction, user);
                Check(enemyTrap.instigator?.def == ThingDef.Named("TrapIED_HighExplosive") && enemyTrap.instigator.Destroyed,
                    "the game blames the destroyed enemy trap for the blast Dray set off");
                Pending(enemyTrap, "Tripwire");
                Thing shell = GenSpawn.Spawn(SelfExploding, ClearArea(), map);
                var fuse = shell.TryGetComp<CompExplosive>();
                Explosion shellBlast = Detonate(map, fuse, () => fuse.StartWick()).Single();
                Check(shellBlast.instigator == shell && shell.Destroyed, "the game blames the destroyed shell that went off by itself");
                Pending(shellBlast, "Primer");
                // A fire sets off chemfuel and goes out before the save, which then holds no reference to it.
                IntVec3 store = ClearArea();
                Thing fire = GenSpawn.Spawn(ThingDefOf.Fire, store, map);
                Explosion fuel = SetOffByDamage(map, store, ThingDefOf.Chemfuel, null, fire);
                Check(fuel.instigator == fire, "the game blames the fire for the chemfuel it sets off");
                PutOutFires(map);
                Pending(fuel, "Kindling");
                PutOutFires(map);
                if (ModsConfig.AnomalyActive && !WithCombatExtended)
                {
                    Pending(Spray(map, ClearArea(), user, Arm(user, ThingDef.Named("Gun_HellcatRifle"))), "Kiln");
                }
                if (Launchers().Count > 0)
                {
                    Pending(Burst(map, LandedGrenade(map, ClearArea(), user)), "Petard");
                    // Keep both stages across a full save. Only load resumes them. The other scenarios use this save too.
                    Projectile_Explosive grenade = LandedGrenade(map, ClearArea(), user);
                    AccessTools.Field(typeof(Projectile_Explosive), "ticksToDetonation").SetValue(grenade, 1000000);
                    Projectile_Explosive flying = Launched(map, ClearArea(), user, ArmLauncher(user, "GrenadeLauncher"));
                    AccessTools.Field(typeof(Projectile), "ticksToImpact").SetValue(flying, 1000000);
                    Check(grenade.Spawned && OnTheGround(grenade) && flying.Spawned && !OnTheGround(flying),
                        "one grenade has landed and another is in flight before the save");
                    File.WriteAllLines(ExpectFile + ".grenades", new[] { grenade.ThingID, flying.ThingID });
                    user.equipment.DestroyAllEquipment();
                }
                Check(ActionContexts.Depth == 0, "all roof and explosion actions have closed");
            }
            finally { Rand.PopState(); }
        }

        private void EnvironmentReload(Map map)
        {
            CheckEnvironmentRecords(map, true);
            if (Land("Afterglow") is Pawn struck)
            {
                CheckBlast(struck, WoundContext.Lightning, "lightning strike", null, "Flame", true);
            }
            if (Explodes(DelayedObject) && Land("Drift") is Pawn hit)
            {
                CheckImpact(hit, DelayedObject, "falling ship chunk", true);
            }
            NamedBlastRecords(map, true);
            if (!WithCombatExtended)
            {
                ProjectileReload(map, Waiting);
                string trap = ThingDef.Named("TrapIED_HighExplosive").label;
                if (Land("Scree") is Pawn caught)
                {
                    NamedBlastRecord(caught, "Scree", "Zed", trap, null, -1, trap, true);
                }
                LostAttacker("Tripwire", trap);
                LostAttacker("Primer", SelfExploding.label);
                LostAttacker("Kindling", "chemfuel");
            }
            if (ModsConfig.AnomalyActive && !WithCombatExtended && Land("Kiln") is Pawn burned)
            {
                NamedBlastRecord(burned, "Kiln", "Dray", null, "Gun_HellcatRifle", (int)QualityCategory.Good, "hellcat rifle (good)", true);
            }
            if (Launchers().Count > 0)
            {
                if (Land("Petard") is Pawn shelled)
                {
                    FromLauncher(shelled, "Petard");
                }
                string[] ids = File.ReadAllLines(ExpectFile + ".grenades");
                if (Check(ids.Length == 2 && ids[0] != ids[1], "the save identifies both grenades"))
                {
                    ResumeGrenade(ids[0], true, "Tamper");
                    ResumeGrenade(ids[1], false, "Midair");
                }
            }

            void ResumeGrenade(string id, bool landed, string name)
            {
                var grenade = map.listerThings.AllThings.OfType<Projectile_Explosive>().SingleOrDefault(t => t.ThingID == id);
                if (Check(grenade != null && OnTheGround(grenade) == landed && grenade.Launcher == TestPawn(map, "Dray")
                    && grenade.EquipmentDef == null, id + (landed ? " is still on the ground after reload" : " is still in flight after reload")))
                {
                    (landed ? AccessTools.Field(typeof(Projectile_Explosive), "ticksToDetonation")
                        : AccessTools.Field(typeof(Projectile), "ticksToImpact")).SetValue(grenade, 1);
                    FromLauncher(Strike(map, name, Burst(map, grenade)), name);
                }
            }

            void FromLauncher(Pawn victim, string name) => NamedBlastRecord(victim, name, "Dray", null, LauncherGun.defName, (int)QualityCategory.Good,
                LauncherGun.label + " (good)", true);

            void LostAttacker(string name, string explosive)
            {
                Check(Waiting(name) is Explosion blast && blast.instigator == null, "after reload " + name + "'s blast has lost its attacker");
                if (Land(name) is Pawn victim)
                {
                    NamedBlastRecord(victim, name, null, explosive, null, -1, explosive, true);
                }
            }

            Explosion Waiting(string name) => TestPawn(map, name) is Pawn victim
                ? (victim.Position + IntVec3.West).GetThingList(map).OfType<Explosion>().FirstOrDefault() : null;

            // The victim, once the blast saved on its way reaches them.
            Pawn Land(string name)
            {
                Pawn victim = TestPawn(map, name);
                Explosion blast = Waiting(name);
                if (Check(blast != null && ListedWounds(victim).Count == 0, name + "'s blast is still pending after reload"))
                {
                    blast.propagationSpeed = 3f;
                    AdvanceBlast(blast, victim);
                    return victim;
                }
                return null;
            }
        }

        private static List<Explosion> CreatedBlasts(Map map, Action create)
        {
            IEnumerable<Explosion> Blasts() => map.listerThings.AllThings.OfType<Explosion>();
            var old = Blasts().ToList();
            create();
            return Blasts().Except(old).ToList();
        }

        // Combat Extended's shells are ammunition, which explodes in its own way.
        private static ThingDef SelfExploding =>
            ThingDefOf.Shell_HighExplosive.HasComp(typeof(CompExplosive)) ? ThingDefOf.Shell_HighExplosive : ThingDefOf.Chemfuel;

        // Combat Extended's own explosions, saved before they end, make it log errors as the game loads, with Old Wounds or
        // without, which a run counts. Tested once with them saved: each kept what exploded.
        private static bool SavedWithErrors(Explosion blast) => blast.GetType().FullName == "CombatExtended.ExplosionCE";

        private static List<Explosion> LightningAt(Map map, IntVec3 cell) =>
            CreatedBlasts(map, () => new WeatherEvent_LightningStrike(map, cell).FireEvent());

        private void AdvanceBlast(Explosion blast, Pawn victim, Action<Pawn, Action> armor = null)
        {
            // The center is due immediately. Discard the outgoing wave before it reaches other tests.
            Map map = blast.Map;
            (armor ?? PastArmor)(victim, blast.DoTick);
            if (!blast.Destroyed)
            {
                blast.Destroy();
            }
            // A fire, on the victim or the ground beside them, can add a burn on the first tick after loading, before the
            // snapshot comparison.
            PutOutFires(map);
            Check(!victim.IsBurning() && !map.listerThings.ThingsOfDef(ThingDefOf.Fire).Any(), victim.LabelShort + "'s blast leaves no fire, on them or on the ground");
        }

        private Pawn Strike(Map map, string name, Explosion blast, int amount = 6, Action<Pawn, Action> armor = null)
        {
            Pawn victim = MakeColonist(name, map, position: blast.Position);
            blast.damAmount = amount;
            AdvanceBlast(blast, victim, armor);
            return victim;
        }

        private void ElectricalChecks(Map map, Pawn attacker, Func<IntVec3> clearArea)
        {
            // Start two flames before either deals damage, then resolve them in reverse order.
            var lightning = LightningAt(map, clearArea());
            Building_Battery Battery()
            {
                var building = (Building_Battery)GenSpawn.Spawn(ThingDefOf.Battery, clearArea(), map);
                building.GetComp<CompPowerBattery>().SetStoredEnergyPct(1f);
                return building;
            }
            var battery = Battery();
            AccessTools.Field(typeof(Building_Battery), "ticksToExplode").SetValue(battery, 1);
            var detonation = CreatedBlasts(map, battery.DoTick);
            if (Check(detonation.Count == 1 && lightning.Count == 1, "a battery and a lightning strike have separate pending blasts"))
            {
                Strike(map, "Glow", detonation[0]);
                Strike(map, "Storm", lightning[0]);
            }
            var wet = Battery();
            var rain = CreatedBlasts(map, () => ShortCircuitUtility.TryShortCircuitInRain(wet));
            if (Check(rain.Count == 1, "a charged battery short circuits in the rain"))
            {
                Strike(map, "Sleet", rain[0]);
            }

            // Supply enough stored energy to trigger both damage types on one circuit.
            var conduit = (Building)GenSpawn.Spawn(ThingDefOf.PowerConduit, clearArea(), map);
            var net = new PowerNet(new[] { conduit.PowerComp }) { powerNetManager = map.powerNetManager };
            for (int i = 0; i < 10; ++i)
            {
                var charge = ThingMaker.MakeThing(ThingDefOf.Battery).TryGetComp<CompPowerBattery>();
                charge.SetStoredEnergyPct(1f);
                net.batteryComps.Add(charge);
            }
            var shorts = CreatedBlasts(map, () => ShortCircuitUtility.DoShortCircuit(conduit));
            if (Check(shorts.Count == 2 && shorts.Any(b => b.damType == DamageDefOf.Flame) && shorts.Any(b => b.damType == DamageDefOf.Bomb),
                "a large discharge creates both a flame and a bomb"))
            {
                var heat = shorts.Single(b => b.damType == DamageDefOf.Flame);
                var bomb = shorts.Single(b => b.damType == DamageDefOf.Bomb);
                Pawn same = Strike(map, "Flare", heat);
                bomb.damAmount = 6;
                AdvanceBlast(bomb, same);
                Check(ListedWounds(same).Select(h => Cause(h)?.damageDef).Distinct().Count() == 2,
                    "the same pawn takes both kinds of damage from the short circuit");
            }

            IntVec3 center = clearArea();
            var plain = CreatedBlasts(map, () => GenExplosion.DoExplosion(center, map, 1.9f, DamageDefOf.Flame, null)).Single();
            Pawn other = Strike(map, "Embers", plain);
            Check(ListedWounds(other).Count > 0 && ListedWounds(other).All(h => Cause(h)?.Evidence == Evidence.Unrecorded
                && !Tip(h, other).Contains("Blast source:")), "a lookalike anonymous flame outside the strike gets no source");
            StrangerBlastChecks(map, clearArea);
            var named = LightningAt(map, clearArea()).Single();
            named.instigator = attacker;
            Pawn target = Strike(map, "Spark", named);
            Check(ListedWounds(target).Count > 0 && ListedWounds(target).All(h => Cause(h)?.Evidence == Evidence.Observed
                && Cause(h).Attacker == attacker.LabelShort && !Tip(h, target).Contains("Blast source:")),
                "an attacker supplied before a delayed blast lands takes precedence");

            // Place both strikes at one cell. Force the same part so the second burn merges.
            center = clearArea();
            var first = LightningAt(map, center).Single();
            var second = LightningAt(map, center).Single();
            Pawn repeat = MakeColonist("Thunder", map, position: center);
            AimAt(repeat, repeat.RaceProps.body.corePart, () =>
            {
                AdvanceBlast(first, repeat);
                AdvanceBlast(second, repeat);
            });
            Check(ListedWounds(repeat).Count == 1 && Cause(ListedWounds(repeat)[0]) is WoundCause cause
                && cause.Merges == 1 && cause.sourceId == first.thingIDNumber && cause.Last?.sourceId == second.thingIDNumber,
                "separate lightning blasts in one tick count as two events");
        }

        private static Action insideStrike;

        /// <summary>The test prefix, as another mod's that sets off explosions of its own as lightning strikes: once, inside Old Wounds' own.</summary>
        private static void SetOff()
        {
            Action action = insideStrike;
            insideStrike = null;
            action?.Invoke();
        }

        /// <summary>
        /// Another mod's explosions set off inside a lightning strike, before the strike's own: one wider, one of another
        /// damage and one in another cell. None is taken for the lightning's, and the lightning's own still is.
        /// </summary>
        private void StrangerBlastChecks(Map map, Func<IntVec3> clearArea)
        {
            IntVec3 struck = clearArea(), aside = clearArea();
            var scope = AccessTools.Field(typeof(BlastSource), "current");
            bool open = false;
            var harmony = new Harmony("owtest.strike");
            var strike = AccessTools.Method(typeof(WeatherEvent_LightningStrike), nameof(WeatherEvent_LightningStrike.DoStrike));
            List<Explosion> blasts;
            try
            {
                // Old Wounds' prefix is of the last priority, and one added later at the same priority runs after it.
                harmony.Patch(strike, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(SetOff)) { priority = Priority.Last });
                insideStrike = () =>
                {
                    open = scope.GetValue(null) != null;
                    GenExplosion.DoExplosion(struck, map, 2.9f, DamageDefOf.Flame, null);
                    GenExplosion.DoExplosion(struck, map, 1.9f, DamageDefOf.Bomb, null);
                    GenExplosion.DoExplosion(aside, map, 1.9f, DamageDefOf.Flame, null);
                };
                blasts = LightningAt(map, struck);
            }
            finally
            {
                insideStrike = null;
                harmony.Unpatch(strike, HarmonyPatchType.Prefix, harmony.Id);
            }
            if (!Check(open && blasts.Count == 4 && scope.GetValue(null) == null, "a lightning strike with three other explosions set off inside it, before its own",
                "inside " + open + ", " + blasts.Count + " blasts"))
            {
                return;
            }
            foreach (var (name, what, blast) in new[]
            {
                ("Soot", "a wider flame", blasts.Single(b => b.radius > 2f)),
                ("Shard", "a bomb", blasts.Single(b => b.damType == DamageDefOf.Bomb)),
                ("Haze", "a flame in another cell", blasts.Single(b => b.Position == aside)),
            })
            {
                Pawn victim = Strike(map, name, blast);
                Check(ListedWounds(victim).Count > 0 && ListedWounds(victim).All(h => Cause(h)?.Evidence == Evidence.Unrecorded
                    && !Tip(h, victim).Contains("Blast source:")), what + " set off inside a lightning strike isn't taken for the lightning's",
                    string.Join("; ", ListedWounds(victim).Select(Describe)));
            }
            Pawn hit = Strike(map, "Bolt", blasts.Single(b => b.radius < 2f && b.damType == DamageDefOf.Flame && b.Position == struck));
            Check(ListedWounds(hit).Count > 0 && ListedWounds(hit).All(h => Cause(h)?.Context == WoundContext.Lightning),
                "the strike's own blast, after those, is still the lightning's", string.Join("; ", ListedWounds(hit).Select(Describe)));
        }

        private static Pawn aimedVictim;
        private static BodyPartRecord aimedPart;

        // Only for deterministic merge cases. Keep the caller, damage def, category and log.
        private static void AimDamage(Thing __instance, ref DamageInfo dinfo)
        {
            if (__instance == aimedVictim && (dinfo.Def == DamageDefOf.Flame || dinfo.Def == DamageDefOf.Crush))
            {
                dinfo.SetHitPart(aimedPart);
                dinfo.SetAmount(3f);
                dinfo.SetAllowDamagePropagation(false);
                dinfo.SetIgnoreArmor(true);
            }
        }

        private static void AimAt(Pawn pawn, BodyPartRecord part, Action action)
        {
            var harmony = new Harmony("owtest.environment");
            var hit = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
            aimedVictim = pawn;
            aimedPart = part;
            try
            {
                harmony.Patch(hit, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(AimDamage)) { priority = Priority.First });
                action();
            }
            finally
            {
                harmony.Unpatch(hit, HarmonyPatchType.Prefix, harmony.Id);
                aimedVictim = null;
                aimedPart = null;
            }
        }

        private void RoofChecks(Map map, Pawn attacker, Func<IntVec3> clearArea)
        {
            Pawn thin = MakeColonist("Slope", map, position: clearArea());
            var kidney = PartNamed(thin, "Kidney");
            thin.TakeDamage(Plain(DamageDefOf.Crush, 2f, attacker, kidney));
            map.roofGrid.SetRoof(thin.Position, RoofDefOf.RoofConstructed);
            AimAt(thin, kidney, () => RoofCollapserImmediate.DropRoofInCells(thin.Position, map));
            var merged = ListedWounds(thin).SingleOrDefault(h => h.Part == kidney);
            Check(Cause(merged)?.Attacker == attacker.LabelShort && Cause(merged)?.Merges == 1
                && Cause(merged)?.Last?.Context == WoundContext.RoofCollapse,
                "a collapsing roof makes the attacker's crush wound worse without replacing its cause");

            Pawn fresh = MakeColonist("Rafter", map, position: clearArea());
            map.roofGrid.SetRoof(fresh.Position, RoofDefOf.RoofRockThin);
            PastArmor(fresh, () => RoofCollapserImmediate.DropRoofInCells(fresh.Position, map));
            Check(ListedWounds(fresh).Count > 0 && ListedWounds(fresh).All(h => Cause(h)?.Context == WoundContext.RoofCollapse)
                && ListedWounds(fresh).Any(h => !h.combatLogText.NullOrEmpty() && CountOf(Tip(h, fresh), Strip(h.combatLogText)) == 1),
                "a thin roof gives a roof cause and the original battle sentence once");

            Pawn thick = MakeColonist("Crag", map, position: clearArea());
            map.roofGrid.SetRoof(thick.Position, RoofDefOf.RoofRockThick);
            RoofCollapserImmediate.DropRoofInCells(thick.Position, map);
            Check(thick.Dead && ListedWounds(thick).Any(h => Cause(h)?.Context == WoundContext.RoofCollapse),
                "a collapsing overhead mountain identifies the lethal crush");

            Pawn control = MakeColonist("Gable", map, position: clearArea());
            var crush = new DamageInfo(DamageDefOf.Crush, 1f, hitPart: PartNamed(control, "Kidney"),
                category: DamageInfo.SourceCategory.Collapse);
            crush.SetIgnoreArmor(true);
            control.TakeDamage(crush);
            Check(ListedWounds(control).Count > 0 && ListedWounds(control).All(h => Cause(h)?.Evidence == Evidence.Unrecorded),
                "the collapse category alone cannot turn a blocked landing into roof damage");
        }

        /// <summary>
        /// The scenario part that makes characters explode on death, with either kind of damage it can have, a bomb that
        /// armor turns blunt and one with other hits dealt inside it.
        /// </summary>
        private void DeathExplosionChecks(Map map, Func<IntVec3> clearArea)
        {
            var parts = (List<ScenPart>)AccessTools.Field(typeof(Scenario), "parts").GetValue(Find.Scenario);
            ScenPart part = ScenarioMaker.MakeScenPart(DefDatabase<ScenPartDef>.GetNamed("OnPawnDeathExplode"));
            foreach (var (dies, hit, damage) in new[] { ("Fuse", "Keg", DamageDefOf.Bomb), ("Wick", "Torch", DamageDefOf.Flame),
                ("Kindle", "Husk", DamageDefOf.Bomb), ("Clinker", "Marl", DamageDefOf.Bomb) })
            {
                if (hit == "Husk" && WithCombatExtended)
                {
                    continue;
                }
                AccessTools.Field(typeof(ScenPart_OnPawnDeathExplode), "damage").SetValue(part, damage);
                Pawn dying = MakeColonist(dies, map, position: clearArea());
                IntVec3 cell = dying.Position;
                List<Explosion> blasts;
                parts.Add(part);
                try { blasts = CreatedBlasts(map, () => dying.Kill(null)); }
                finally { parts.Remove(part); }
                if (Check(blasts.Count == 1 && blasts[0].Position == cell && blasts[0].damType == damage, dies + " explodes on death by the scenario's rule"))
                {
                    var stray = new List<Hediff>();
                    Pawn victim = Strike(map, hit, blasts[0], hit == "Husk" ? 12 : 6, hit == "Husk" ? ThroughArmor
                        : hit == "Marl" ? (Action<Pawn, Action>)((pawn, tick) => stray = WithStrayHits(pawn, () => PastArmor(pawn, tick))) : null);
                    if (hit == "Marl")
                    {
                        var own = ListedWounds(victim).Except(stray).ToList();
                        Check(own.Count > 0 && own.All(h => Cause(h)?.Context == WoundContext.DeathExplosion)
                            && stray.All(h => Cause(h)?.Evidence == Evidence.Unrecorded && !Tip(h, victim).Contains("explosion on death")),
                            "another mod's anonymous hits and bruise inside a blast aren't the blast's, a bomb's damage among them",
                            string.Join("; ", own.Select(Describe)) + " / " + string.Join("; ", stray.Select(Describe)));
                    }
                }
            }
        }

        private void ExecutionChecks(Map map, Pawn attacker)
        {
            Pawn victim = MakeColonist("Pike", map);
            ExecutionUtility.DoExecutionByCut(attacker, victim);
            Pawn animal = DeathSubject(map, "Hare", "Briar", null);
            ExecutionUtility.DoHuntingExecution(attacker, animal);
            if (ModsConfig.BiotechActive)
            {
                Pawn deathless = MakeColonist("Vega", map);
                deathless.genes.AddGene(GeneDefOf.Deathless, xenogene: true);
                ExecutionUtility.DoExecutionByCut(attacker, deathless);
            }
        }

        private void CheckEnvironmentRecords(Map map, bool reload)
        {
            var pawns = AllTestPawns(map);
            Pawn FindVictim(string name) => pawns.FirstOrDefault(p => ((NameTriple)p.Name).Nick == name);
            string prefix = reload ? "after reload " : "";
            foreach (string name in new[] { "Pike", "Briar", "Vega" })
            {
                if (name == "Vega" && !ModsConfig.BiotechActive)
                {
                    continue;
                }
                Pawn pawn = FindVictim(name);
                var cuts = pawn == null ? new List<Hediff>() : ListedWounds(pawn).Where(h => Cause(h)?.damageDef == "ExecutionCut").ToList();
                Check(pawn?.Dead == true && cuts.Count > 0 && cuts.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                    && c.Attacker == "Zed" && c.Context == WoundContext.None && c.Tick >= 0 && c.Place == map.Parent.LabelCap
                    && Tip(h, pawn).Contains("Zed") && CountOf(Tip(h, pawn), "Cause:") == 1)
                    && (name != "Vega" || cuts.Any(h => h is Hediff_MissingPart && h.Part.def.defName == "Brain")),
                    prefix + name + "'s execution cut identifies Zed", pawn == null ? "missing pawn" : string.Join("\n", ListedWounds(pawn).Select(Describe)));
            }
            Pawn thin = FindVictim("Slope");
            Pawn fresh = FindVictim("Rafter");
            Check(fresh != null && ListedWounds(fresh).Any(h => Cause(h)?.Context == WoundContext.RoofCollapse
                && !h.combatLogText.NullOrEmpty() && CountOf(Tip(h, fresh), Strip(h.combatLogText)) == 1),
                prefix + "the roof injury keeps its ceiling sentence once");
            Check(thin != null && ListedWounds(thin).Any(h => Cause(h)?.Attacker == "Zed" && Cause(h)?.Last?.Context == WoundContext.RoofCollapse
                && Tip(h, thin).Contains("Made worse since: roof collapse")), prefix + "the latest crush names the roof collapse");
            Pawn repeat = FindVictim("Thunder");
            Check(repeat != null && ListedWounds(repeat).Any(h => Cause(h)?.Context == WoundContext.Lightning
                && Cause(h)?.Merges == 1 && Cause(h)?.Last?.Context == WoundContext.Lightning
                && Tip(h, repeat).Contains("Made worse since: lightning strike")), prefix + "the latest blast still names the lightning strike");
            CheckBlast(FindVictim("Storm"), WoundContext.Lightning, "lightning strike", null, "Flame", reload);
            CheckBlast(FindVictim("Glow"), WoundContext.BatteryExplosion, "battery explosion", null, "Flame", reload);
            CheckBlast(FindVictim("Sleet"), WoundContext.ShortCircuit, "electrical short circuit", null, "Flame", reload);
            CheckBlast(FindVictim("Flare"), WoundContext.ShortCircuit, "electrical short circuit", null, "Flame", reload);
            CheckBlast(FindVictim("Flare"), WoundContext.ShortCircuit, "electrical short circuit", null, "Bomb", reload);
            CheckBlast(FindVictim("Keg"), WoundContext.DeathExplosion, "explosion on death (scenario)", null, "Bomb", reload);
            // Combat Extended's armor lets a hit that names no one through.
            if (!WithCombatExtended)
            {
                CheckBlast(FindVictim("Husk"), WoundContext.DeathExplosion, "explosion on death (scenario)", null, "Blunt", reload);
            }
            CheckBlast(FindVictim("Torch"), WoundContext.DeathExplosion, "explosion on death (scenario)", null, "Flame", reload);
            foreach (var (def, label) in ExplodingObjects())
            {
                CheckImpact(FindVictim(def), def, label, reload);
            }
        }

        // A mod can change the damage of an impact, including the one saved on its way to Drift.
        private void CheckImpact(Pawn victim, string def, string label, bool reload) =>
            CheckBlast(victim, WoundContext.SkyfallerImpact, label, def, ThingDef.Named(def).skyfaller.explosionDamage.defName, reload);

        private void CheckBlast(Pawn victim, WoundContext context, string label, string def, string damage, bool reload)
        {
            var wounds = victim == null ? new List<Hediff>() : ListedWounds(victim);
            var affected = wounds.Where(h => Cause(h)?.damageDef == damage).ToList();
            Check(affected.Any(h => !h.combatLogText.NullOrEmpty()) && wounds.All(h => Cause(h)?.Context == context) && affected.All(h => Cause(h) is WoundCause c && c.Context == context && c.ContextDef == def
                && c.Evidence == Evidence.Contextual && c.Attacker == null && c.WeaponDef == null && c.Merges == 0
                && c.Place == victim.MapHeld.Parent.LabelCap && c.Tick >= 0 && c.hasLongitude
                && Tip(h, victim) is string tip && CountOf(tip, "Cause:") == 1 && (h.combatLogText.NullOrEmpty() ? HasTimeSince(tip) : HasOneTimeSince(tip))
                && tip.Contains(GenDate.DateFullStringAt(c.absTick, Find.WorldGrid.LongLatOf(victim.MapHeld.Tile)))
                && (h.combatLogText.NullOrEmpty() ? tip.Contains("Cause: " + label)
                    : CountOf(tip, Strip(h.combatLogText)) == 1 && CountOf(tip, "Blast source: " + label) == 1)),
                (reload ? "after reload " : "") + (def ?? victim?.LabelShort) + " records only " + label + " for " + damage,
                string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Tip(h, victim))));
            if (!reload && victim?.LabelShort == "Storm" && affected.Count > 0)
            {
                var wound = affected[0];
                Sample("lightning", Tip(wound, victim));
                var entry = wound.combatLogEntry;
                string sentence = wound.combatLogText;
                try
                {
                    wound.combatLogEntry = null;
                    wound.combatLogText = null;
                    string tip = Tip(wound, victim);
                    Check(CountOf(tip, "Cause: lightning strike") == 1 && !tip.Contains("Blast source:"),
                        "without a sentence the blast's source appears once on the cause line", tip);
                }
                finally
                {
                    wound.combatLogEntry = entry;
                    wound.combatLogText = sentence;
                }
            }
        }
    }
}
