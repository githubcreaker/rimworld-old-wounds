using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
        // Many blasts in one tick can repeatedly send a nearby wild animal fleeing.
        private static IntVec3 CombatCell(Map map) => MiddleFirst(map, 50f).First(c => c.DistanceTo(map.Center) > 25f
            && !map.mapPawns.AllPawnsSpawned.Any(p => p.Faction == null && p.Position.InHorDistOf(c, 16f))
            && CellRect.CenteredOn(c, 2).Cells.All(t => t.InBounds(map) && t.Standable(map) && !t.Roofed(map)
                && t.GetFirstPawn(map) == null && t.GetEdifice(map) == null));

        // Change only the running game's setting and restore it even if a test throws.
        private static void WithExplosionMerging(bool enabled, Action run)
        {
            if (!WithCombatExtended)
            {
                run();
                return;
            }
            object settings = AccessTools.Field(AccessTools.TypeByName("CombatExtended.Controller"), "settings").GetValue(null);
            var field = AccessTools.Field(settings.GetType(), "mergeExplosions");
            object original = field.GetValue(settings);
            try
            {
                field.SetValue(settings, enabled);
                run();
            }
            finally { field.SetValue(settings, original); }
        }

        private void MixedBlastChecks(Map map, Pawn zed)
        {
            ThingDef rockets = ThingDef.Named("Gun_TripleRocket");
            string trap = ThingDef.Named("TrapIED_HighExplosive").label;
            // A frag grenade and a trap have different falloff. A rocket and a trap really can merge.
            foreach (bool merge in new[] { true, false })
            {
                WithExplosionMerging(merge, () =>
                {
                    Pair(false, merge);
                    Pair(true, merge);
                    if (merge)
                    {
                        Pair(false, true, third: true);
                        Pair(true, true, third: true);
                        AnonymousBlast();
                    }
                });
            }

            void AnonymousBlast()
            {
                IntVec3 cell = CombatCell(map);
                Explosion first = null, second = null;
                var explode = AccessTools.Method("CombatExtended.GenExplosionCE:DoExplosion");
                HoldingFragments(() =>
                {
                    first = SetOffTrap(map, cell, "TrapIED_HighExplosive", Faction.OfPlayer, zed);
                    second = CreatedBlasts(map, () => explode.Invoke(null, explode.GetParameters().Select(p => p.Name switch
                    {
                        "center" => cell, "map" => map, "radius" => 2f, "damType" => DamageDefOf.Bomb, "instigator" => null, "damAmount" => 6, _ => p.DefaultValue,
                    }).ToArray())).Single();
                });
                Pawn victim = Strike(map, "Jumble", second);
                var wounds = ListedWounds(victim);
                Check((bool)AccessTools.Field(first.GetType(), "toBeMerged").GetValue(first) && wounds.Count > 0
                    && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.Attacker == null
                        && c.WeaponDef == null && c.Exploded == null && !Tip(h, victim).Contains("Blast source:")),
                    "a trap and an anonymous blast have no trigger or source in common", string.Join("; ", wounds.Select(Describe)));
                DropBlast(first);
            }

            void Pair(bool rocketFirst, bool merge, bool third = false)
            {
                IntVec3 cell = CombatCell(map);
                Explosion Rocket()
                {
                    Thing shot = Fired(map, rockets.Verbs[0].defaultProjectile, zed, Rated(rockets, QualityCategory.Normal), cell);
                    return CreatedBlasts(map, () => Hit(shot, null)).Single();
                }
                Explosion Trap() => SetOffTrap(map, cell, "TrapIED_HighExplosive", Faction.OfPlayer, zed);
                var blasts = new List<Explosion>();
                HoldingFragments(() =>
                {
                    blasts.Add(rocketFirst ? Rocket() : Trap());
                    blasts.Add(rocketFirst ? Trap() : Rocket());
                    if (third)
                    {
                        blasts.Add(rocketFirst ? Trap() : Rocket());
                    }
                });
                string order = rocketFirst ? "Rocket" : "Trap";
                if (merge)
                {
                    Explosion combined = blasts.Last();
                    Pawn victim = Strike(map, order + (third ? "Three" : "Two"), combined);
                    var wounds = ListedWounds(victim);
                    Check(combined.instigator == null && wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c
                        && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.WeaponDef == null && c.Exploded == null
                        && !c.blastWeapon && WithoutSentence(h, () => Tip(h, victim)).Contains("Cause: Zed (")),
                        order + " first of " + blasts.Count + " combined blasts keeps only Zed", string.Join("; ", wounds.Select(Describe)));
                }
                else
                {
                    for (int i = 0; i < blasts.Count; i++)
                    {
                        bool rocket = rocketFirst == (i == 0);
                        Pawn victim = Strike(map, order + "Separate" + i, blasts[i]);
                        var wounds = ListedWounds(victim);
                        Check(blasts[i].instigator == zed && wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c
                            && c.Attacker == "Zed" && c.WeaponDef == (rocket ? rockets.defName : null) && c.Exploded == (rocket ? null : trap)),
                            victim.LabelShort + " keeps its own source when merging is off", string.Join("; ", wounds.Select(Describe)));
                    }
                }
                blasts.ForEach(DropBlast);
            }
        }

        private static Action duringLaunch;
        private static void OtherShot()
        {
            Action fire = duringLaunch;
            duringLaunch = null;
            fire?.Invoke();
        }

        // A mod fires an ordinary round inside the first real fragment launch. Both rounds must still be identifiable.
        private void NestedLaunchCheck(Map map, IntVec3 cell, Pawn zed, Pawn vex, Action<Pawn> checkTrap)
        {
            var held = HoldingFragments(() => DropBlast(SetOffTrap(map, cell, "TrapIED_HighExplosive", Faction.OfPlayer, zed)));
            if (!Check(held.Count > 0, "the trap starts a fragment launch for the nested shot"))
            {
                return;
            }
            var before = Flying(map);
            var harmony = new Harmony("owtest.nestedshot");
            var method = AccessTools.Method(ProjectileCE, "Launch", new[] { typeof(Thing), typeof(Vector2), typeof(Thing) });
            Pawn target = MakeColonist("Volley", map);
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            Thing shot = null;
            try
            {
                duringLaunch = () => shot = Fired(map, rifle.Verbs[0].defaultProjectile, vex, Rated(rifle, QualityCategory.Good), target.Position);
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(OtherShot)) { priority = Priority.Last });
                held[0].MoveNext();
            }
            finally
            {
                harmony.Unpatch(method, HarmonyPatchType.Postfix, harmony.Id);
                duringLaunch = null;
            }
            if (Check(shot != null, "Vex fired a rifle during a fragment launch"))
            {
                PastArmor(target, () => Hit(shot, target));
                var wounds = ListedWounds(target);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Vex" && c.WeaponDef == rifle.defName
                    && c.quality == (int)QualityCategory.Good && c.Exploded == null && !c.blastWeapon),
                    "Vex's separate shot keeps its rifle, free of Zed's trap", string.Join("; ", wounds.Select(Describe)));
            }
            Thing fragment = Flying(map).Except(before).FirstOrDefault(t => t != shot);
            if (Check(fragment != null, "the original fragment survives the nested launch"))
            {
                Pawn victim = MakeColonist("Flake", map);
                PastArmor(victim, () => Hit(fragment, victim));
                checkTrap(victim);
            }
            Clear(map, before);
        }

        // A launcher is used up as it fires, so only the rocket knows its quality. Flying west or south, its blast starts
        // one cell past its own, inside the wall it hits. Combat Extended remembers each cell's cover for a tick. An earlier
        // fragment can already have crossed an empty cell where a wall is about to stand. The victims
        // come once the walls are gone: suppressing a pawn inside a wall makes Combat Extended throw an exception.
        private void RocketWallCheck(Map map, Pawn vex)
        {
            ThingDef rockets = ThingDef.Named("Gun_TripleRocket");
            ThingDef round = rockets.Verbs[0].defaultProjectile;
            var launch = AccessTools.Method(ProjectileCE, "Launch", new[] { typeof(Thing), typeof(Vector2), typeof(float), typeof(float), typeof(float), typeof(float), typeof(Thing), typeof(float) });
            IntVec3 cell = CombatCell(map);
            var flights = new[] { ("north", 0f, IntVec3.North), ("west", 90f, IntVec3.West), ("south", 180f, IntVec3.South), ("east", 270f, IntVec3.East) };
            var tracker = map.GetComponent(AccessTools.TypeByName("CombatExtended.LightingTracker"));
            var cover = AccessTools.Method(tracker.GetType(), "HighestCoverAt");
            float Height(IntVec3 at) => (float)cover.Invoke(tracker, new object[] { at });
            // Make the earlier lookup certain. Move the test clock forward without ticking the colony.
            foreach (var flight in flights)
            {
                Height(cell + flight.Item3 * 2);
            }
            List<Thing> walls = flights.Select(f => GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), cell + f.Item3 * 2, map)).ToList();
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + 1);
            Check(walls.All(w => Height(w.Position) >= 1f), "all four new walls give cover at the rockets' height after an earlier lookup");
            var landed = new List<(string way, IntVec3 wall, List<Explosion> blasts)>();
            WithExplosionMerging(false, () => HoldingFragments(() =>
            {
                foreach (var (way, rotation, direction) in flights)
                {
                    Thing rocket = GenSpawn.Spawn(ThingMaker.MakeThing(round), cell, map);
                    Thing launcher = Rated(rockets, QualityCategory.Excellent);
                    launch.Invoke(rocket, new object[] { vex, new Vector2(cell.x + 0.5f, cell.z + 0.5f), 0f, rotation, 1f, round.projectile.speed, launcher, -1f });
                    launcher.Destroy();
                    Check(launcher.Destroyed && !rocket.Destroyed, "the launcher is used up while the rocket flies " + way);
                    landed.Add((way, cell + direction * 2, CreatedBlasts(map, () =>
                    {
                        for (int i = 0; i < 300 && !rocket.Destroyed; i++)
                        {
                            rocket.DoTick();
                        }
                    })));
                }
            }));
            foreach (Thing wall in walls.Where(w => !w.Destroyed))
            {
                wall.Destroy();
            }
            foreach (var (way, wall, blasts) in landed)
            {
                if (Check(blasts.Count == 1 && blasts[0].Position.DistanceTo(wall) <= 1f, "a rocket flying " + way + " goes off at the wall it hits",
                    "wall " + wall + ", blasts " + string.Join(" ", blasts.Select(b => b.Position))))
                {
                    var wounds = ListedWounds(Strike(map, "Rubble" + way, blasts[0]));
                    Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Vex" && c.WeaponDef == rockets.defName && c.quality == (int)QualityCategory.Excellent),
                        "a rocket flying " + way + " into a wall keeps its launcher's quality", string.Join("; ", wounds.Select(Describe)));
                }
                blasts.ForEach(DropBlast);
            }
            PutOutFires(map);
        }

        private void EmpBlastChecks(Map map, Pawn zed, Pawn vex)
        {
            ThingDef launcher = ThingDef.Named("CE_GrenadeLauncher");
            ThingDef round = ThingDef.Named("Bullet_40x46mmGrenade_EMP");
            ThingWithComps gun = Rated(launcher, QualityCategory.Good);
            WithExplosionMerging(false, TrapBurn);
            WithExplosionMerging(true, () =>
            {
                IntVec3 cell = CombatCell(map);
                Explosion first = Fire(vex, cell);
                Explosion second = Fire(vex, cell);
                Check((bool)AccessTools.Field(first.GetType(), "toBeMerged").GetValue(first) && second.instigator == null,
                    "two EMP grenades merge and the blast loses its shooter");
                CheckGun(Strike(map, "Pulse", second, 22), "Vex", "a pair of merged EMP grenades");
                DropBlast(first);
            });
            WithExplosionMerging(false, () =>
            {
                Pawn user = MakeColonist("Volta", map, violent: true);
                user.equipment.DestroyAllEquipment();
                user.equipment.AddEquipment(gun);
                Thing shot = Fired(map, round, user, gun, CombatCell(map));
                user.equipment.Remove(gun);
                user.equipment.AddEquipment(Rated(launcher, QualityCategory.Legendary));
                Explosion blast = CreatedBlasts(map, () => Hit(shot, null)).Single();
                CheckGun(Strike(map, "Surge", blast, 22), "Volta", "an EMP grenade after a swap to a legendary launcher");
            });

            void TrapBurn()
            {
                Explosion trap = SetOffTrap(map, CombatCell(map), "TrapIED_EMP", Faction.OfPlayer, zed);
                string label = ThingDef.Named("TrapIED_EMP").label;
                // A separate electrical hit from the very same attacker inside the pulse, with ordinary penetration.
                Pawn other = MakeColonist("Diode", map);
                DamageInfo hit = Plain(DefDatabase<DamageDef>.GetNamed("Electrical"), 5f, zed, other.RaceProps.body.corePart);
                int token = BlastSource.OnDamage(trap, other);
                try
                {
                    Check(token > 0 && ActionContexts.PushHit(other, new DamageInfo(DamageDefOf.EMP, 20f, angle: hit.Angle, instigator: zed)) > token,
                        "the unrelated hit runs inside the EMP trap's hit");
                    other.TakeDamage(hit);
                }
                finally { ActionContexts.PopTo(token); }
                var separate = ListedWounds(other);
                Check(separate.Count > 0 && separate.All(h => Cause(h) is WoundCause c && c.damageDef == "Electrical" && c.Attacker == "Zed"
                    && c.Exploded == null && !c.blastWeapon && c.WeaponDef == null), "a separate electrical hit by Zed keeps its own cause",
                    string.Join("; ", separate.Select(Describe)));

                Pawn victim = Strike(map, "Static", trap, 22);
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.damageDef == "Electrical" && c.Tick >= 0
                    && c.Evidence == Evidence.Observed && c.Attacker == "Zed" && c.Exploded == label && c.WeaponDef == null
                    && WithoutSentence(h, () => Tip(h, victim)).Contains(label + ", set off by Zed")),
                    "an EMP burn names the trap and Zed, who set it off", string.Join("; ", wounds.Select(Describe)));
            }

            Explosion Fire(Pawn by, IntVec3 cell)
            {
                Thing shot = Fired(map, round, by, gun, cell);
                return CreatedBlasts(map, () => Hit(shot, null)).Single();
            }

            void CheckGun(Pawn victim, string who, string what)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Tick >= 0
                    && c.damageDef == "Electrical" && c.Attacker == who && c.WeaponDef == launcher.defName && c.blastWeapon
                    && c.quality == (int)QualityCategory.Good && c.Exploded == null && WithoutSentence(h, () => Tip(h, victim)).Contains("Cause: " + who)),
                    what + " keeps the shooter and good launcher on each burn", string.Join("; ", wounds.Select(Describe)));
            }
        }

        private Thing ArrivingRound(Map map, Pawn shooter, ThingDef weapon, ThingDef round, IntVec3? target = null)
        {
            Type type = AccessTools.TypeByName("CombatExtended.TravelingShell");
            object shell = Activator.CreateInstance(type);
            AccessTools.Field(type, "launcher").SetValue(shell, shooter);
            AccessTools.Field(type, "shellDef").SetValue(shell, round);
            AccessTools.Field(type, "equipmentDef").SetValue(shell, weapon);
            // At launch CE checks the roof at the entry cell on the shooter's map too. Orbit is only 50 by 50.
            IntVec3 at = shooter.Spawned && shooter.Map != map ? shooter.Map.Center : target ?? CombatCell(map);
            var before = Flying(map);
            AccessTools.Method(type, "LaunchProjectile").Invoke(shell, new object[] { at + IntVec3.South * 2, new LocalTargetInfo(at), map });
            Thing shot = Flying(map).Except(before).Single();
            Check(AccessTools.Field(ProjectileCE, "equipmentDef").GetValue(shot) == null && CombatExtended.arriving.map == null,
                "the arriving shell has no local gun and the launch scope is closed");
            return shot;
        }

        private static IntVec3 Over(Thing shot, IntVec3 cell)
        {
            AccessTools.Property(ProjectileCE, "ExactPosition").SetValue(shot, cell.ToVector3Shifted());
            shot.Position = cell;
            return cell;
        }

        // Round-trip only the extra fields. Loading a whole unfinished CE explosion can itself log errors.
        private static void ReloadFields(Action save, Action load)
        {
            string path = Path.Combine(GenFilePaths.SaveDataFolderPath, "OWTestArtillery.xml");
            try
            {
                Scribe.saver.InitSaving(path, "source");
                save();
                Scribe.saver.FinalizeSaving();
                Scribe.loader.InitLoading(path);
                load();
            }
            finally
            {
                Scribe.ForceStop();
                File.Delete(path);
            }
        }

        // Recreate the arrival at the destination, then land the projectile at a known clear cell.
        private void IncomingShellChecks(Map map, Pawn vex)
        {
            ThingDef mortar = ThingDef.Named("Artillery_Mortar");
            ThingDef round = ThingDef.Named("Bullet_81mmMortarShell_HE");
            ThingDef rocket = ThingDef.Named("Bullet_80mmRocket_HEAT_indirect");
            WithExplosionMerging(false, () =>
            {
                Thing incoming = Arrive(mortar);
                Thing unknown = Arrive(null);
                Thing reloaded = Arrive(null);
                // Only Old Wounds' extra field, read onto another projectile without the original weak-table entry.
                ReloadFields(() => CombatExtended.ExposeArrival(incoming), () => CombatExtended.ExposeArrival(reloaded));
                Land(incoming, "Gabbro", true);
                Land(unknown, "Quartz", false);
                Land(reloaded, "Slate", true);
                Direct(mortar, "Schist");
                Direct(null, "Gneiss");
            });

            Thing Arrive(ThingDef weapon, ThingDef shellDef = null) => ArrivingRound(map, vex, weapon, shellDef ?? round);

            // This rocket deals a hit of its own to whoever it strikes, beside its blast. Only an add-on's turret fires one
            // at another map. Without a known weapon the damage names the rocket.
            void Direct(ThingDef weapon, string name)
            {
                Thing shot = Arrive(weapon, rocket);
                Pawn victim = MakeColonist(name, map, position: Over(shot, CombatCell(map)));
                HoldingFragments(() => CreatedBlasts(map, () => AimHit(victim, PartNamed(victim, "Arm"), () => PastArmor(victim, () => Hit(shot, victim))))
                    .ForEach(DropBlast));
                ThingDef expected = weapon ?? rocket;
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.damageDef == "Bullet"
                    && c.Tick >= 0 && c.Place != null && c.Attacker == "Vex" && c.WeaponDef == expected.defName && c.quality == -1 && !c.blastWeapon
                    && c.Exploded == null && WithoutSentence(h, () => Tip(h, victim)) is string tip && tip.Contains("Cause: Vex (") && tip.Contains(expected.label)),
                    "a direct hit of an incoming rocket on " + name + " names Vex and the " + (weapon == null ? "rocket" : "mortar without a quality"),
                    string.Join("; ", wounds.Select(Describe)));
            }

            void Land(Thing shot, string name, bool known)
            {
                Over(shot, CombatCell(map));
                Explosion blast = null;
                var held = HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(shot, null)).Single());
                // Fragments move on launch. Keep the blast victim out of their path until the spare fragments are gone.
                Pawn fragment = MakeColonist(name + "Chip", map);
                if (Check(HitWithFragment(map, held, fragment), "a fragment from the incoming shell hits " + fragment.LabelShort))
                {
                    OfMortar(fragment, known, "Fragment");
                }
                OfMortar(Strike(map, name, blast, 15), known, "Bomb");
            }

            void OfMortar(Pawn victim, bool known, string damage)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                    && c.damageDef == damage && c.Tick >= 0 && c.Place != null && c.Attacker == "Vex" && c.WeaponDef == (known ? mortar.defName : null)
                    && c.quality == -1 && c.blastWeapon == known && c.Exploded == null
                    && WithoutSentence(h, () => Tip(h, victim)) is string tip && tip.Contains("Cause: Vex (") && tip.Contains(mortar.label) == known),
                    victim.LabelShort + "'s " + damage + " damage names Vex" + (known ? " and the mortar without a quality" : " alone"),
                    string.Join("; ", wounds.Select(Describe)));
            }
        }

        private void InterceptionCheck(Map map, bool destroy)
        {
            IntVec3 cell = CombatCell(map);
            Pawn occupant = MakeColonist(destroy ? "FallenPod" : "Inbound", map);
            occupant.DeSpawn();
            var info = new ActiveTransporterInfo();
            info.innerContainer.TryAdd(occupant);
            DropPodUtility.MakeDropPodAt(cell, map, info);
            Skyfaller pod = cell.GetThingList(map).OfType<Skyfaller>().Single();
            // CE drops the occupant at the pod's position in flight. Just after launch that can be outside the map.
            pod.ticksToImpact = 1;
            var handler = pod.AllComps.Single(c => c.GetType().Name == "CompCIWSImpactHandler_Skyfaller");
            AccessTools.Property(handler.GetType(), "HP").SetValue(handler, destroy ? 1f : 200f);
            Thing turret = ThingMaker.MakeThing(ThingDef.Named("Turret_AutoChargeBlaster"));
            Thing gun = Rated(ThingDef.Named("Gun_ChargeBlasterHeavyTurret"), QualityCategory.Normal);
            Thing round = Fired(map, ThingDef.Named("Bullet_8x35mmChargedCIWS"), turret, gun, cell);
            var impact = AccessTools.Method(round.GetType(), "Impact", new[] { typeof(Thing) });
            void Intercept() => AimHit(occupant, PartNamed(occupant, "Leg"), () => PastArmor(occupant, () => impact.Invoke(round, new object[] { pod })));
            if (destroy)
            {
                WithSeparateBurn(occupant, MakeColonist("Groundside", map), turret, round.def, null, Intercept);
            }
            else
            {
                Intercept();
            }
            Check(pod.Destroyed == destroy, destroy ? "the interceptor destroys the pod" : "the pod survives interception");
            InterceptionRecord(occupant, destroy, reload: false);
            if (!pod.Destroyed)
            {
                info.innerContainer.Remove(occupant);
                Remove(pod);
                GenSpawn.Spawn(occupant, cell, map);
            }
        }

        private void InterceptionRecord(Pawn occupant, bool destroyed, bool reload)
        {
            ThingDef gun = ThingDef.Named("Gun_ChargeBlasterHeavyTurret");
            var wounds = occupant == null ? new List<Hediff>() : ListedWounds(occupant);
            Check(occupant?.Dead == destroyed && (!destroyed || occupant.Corpse?.Spawned == true)
                && wounds.Any(h => Cause(h)?.damageDef == "Bullet") && wounds.Any(h => Cause(h)?.damageDef == "Bomb_Secondary")
                && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == ThingDef.Named("Turret_AutoChargeBlaster").label && c.WeaponDef == gun.defName
                    && WithoutSentence(h, () => Tip(h, occupant)).Contains(gun.label)),
                (reload ? "after loading, " : "") + (destroyed ? "the corpse" : "the passenger") + " names the turret and its gun for both interception wounds",
                $"dead={occupant?.Dead}, corpse on map={occupant?.Corpse?.Spawned}, " + string.Join("; ", wounds.Select(Describe)));
        }

        // Supply the victims deterministically. Run Combat Extended's damage and a fragment impact without a launcher
        // inside its generation step without shelling the whole test colony.
        private static Action duringReplay, duringShrapnel;
        private static void ReplayHits() => duringReplay();
        private static void ReplayShrapnel() => duringShrapnel();

        private void EarlierShellingCheck(Map map, Pawn vex, Thing gun)
        {
            Pawn blast = MakeColonist("Pumice", map), fragment = MakeColonist("Tuff", map), current = MakeColonist("Fresh", map);
            Pawn pulse = MakeColonist("Fulgurite", map), lost = MakeColonist("Chert", map);
            ThingDef emp = ThingDef.Named("Bullet_81mmMortarShell_EMP");
            // A large fragment goes through a flak jacket, which also lets part of the blow through as a bruise.
            Pawn armored = MakeColonist("Basalt", map);
            armored.apparel.DestroyAll();
            armored.apparel.Wear((Apparel)Rated(ThingDef.Named("Apparel_FlakJacket"), QualityCategory.Normal));
            var step = DefDatabase<GenStepDef>.GetNamed("CE_Attrition").genStep;
            var worker = AccessTools.TypeByName("CombatExtended.WorldObjectDamageWorker");
            var instance = Activator.CreateInstance(worker);
            var generate = AccessTools.Method(step.GetType(), "Generate");
            var fragments = AccessTools.Method(worker, "ProcessFragmentsComp");
            var damage = AccessTools.Method(worker, "DamagePawn");
            var harmony = new Harmony("owtest.attrition");
            ThingDef grenade = ThingDef.Named("Weapon_GrenadeFrag").Verbs[0].defaultProjectile;
            try
            {
                duringShrapnel = () =>
                {
                    Thing loose = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDef.Named("Fragment_Small")), fragment.Position, map);
                    PastArmor(fragment, () => Hit(loose, fragment));
                    Thing large = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDef.Named("Fragment_Large")), armored.Position, map);
                    AimHit(armored, armored.RaceProps.body.corePart, () => Hit(large, armored));
                    PastArmor(current, () => Hit(Fired(map, gun.def.Verbs[0].defaultProjectile, vex, gun, current.Position), current));
                };
                duringReplay = () =>
                {
                    PastArmor(blast, () => damage.Invoke(instance, new object[] { blast, grenade }));
                    var state = Current.ProgramState;
                    try
                    {
                        Current.ProgramState = ProgramState.MapInitializing;
                        PastArmor(pulse, () => damage.Invoke(instance, new object[] { pulse, emp }));
                    }
                    finally { Current.ProgramState = state; }
                    AimHit(lost, PartNamed(lost, "Finger"), () => PastArmor(lost, () => damage.Invoke(instance, new object[] { lost, emp })));
                    // The ordinary rifle round has no fragments of its own.
                    fragments.Invoke(instance, new object[] { gun.def.Verbs[0].defaultProjectile });
                };
                harmony.Patch(generate, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(ReplayHits)) { priority = Priority.Last });
                harmony.Patch(fragments, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(ReplayShrapnel)) { priority = Priority.Last });
                step.Generate(map, default);
            }
            finally
            {
                harmony.UnpatchAll(harmony.Id);
                duringReplay = duringShrapnel = null;
            }
            var pierced = ListedWounds(armored);
            Check(pierced.Any(h => h.def == DamageDefOf.Blunt.hediffSkin) && pierced.Any(h => h.def.defName == "Shredded"),
                "a fragment of earlier shelling leaves a wound and a bruise through a flak jacket", string.Join("; ", pierced.Select(Describe)));
            Check(ListedWounds(pulse).Any(h => h.def.defName == "ElectricalBurn") && ListedWounds(lost).Any(h => h is Hediff_MissingPart),
                "earlier EMP shelling leaves electrical burns during map generation and can destroy a part");
            foreach (Pawn victim in new[] { blast, fragment, armored, pulse, lost })
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.PreExisting
                    && c.Context == WoundContext.EarlierShelling && c.Tick < 0 && c.Place == null && !Dated(Tip(h, victim))
                    && WithoutSentence(h, () => Tip(h, victim)).Contains("Cause: earlier artillery shelling")),
                    victim.LabelShort + " has an undated wound from earlier shelling", string.Join("; ", wounds.Select(Describe)));
            }
            var live = ListedWounds(current);
            Check(live.Count > 0 && live.All(h => Cause(h) is WoundCause c && c.Tick >= 0 && c.Attacker == "Vex" && c.WeaponDef == gun.def.defName),
                "an ordinary shot during reconstruction keeps its date and gun", string.Join("; ", live.Select(Describe)));
        }

        private void PrometheumCheck(Map map)
        {
            Pawn mech = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named("Mech_Lancer"), Faction.OfMechanoids, forceGenerateNewPawn: true));
            GenSpawn.Spawn(mech, CombatCell(map), map);
            var soaked = (HediffWithComps)mech.health.AddHediff(HediffDef.Named("PrometheumSoaked"));
            soaked.Severity = 1f;
            var comp = soaked.comps.Single(c => c.GetType().Name == "HediffComp_Prometheum");
            float adjustment = 0f;
            var before = ListedWounds(mech);
            // RimWorld randomly skips fire tales. Always record this one to exercise its pawn reference on reload.
            float ignoreChance = TaleDefOf.WasOnFire.ignoreChance;
            try
            {
                TaleDefOf.WasOnFire.ignoreChance = 0f;
                PastArmor(mech, () => comp.CompPostTickInterval(ref adjustment, 60));
            }
            finally { TaleDefOf.WasOnFire.ignoreChance = ignoreChance; }
            var burns = ListedWounds(mech).Except(before).ToList();
            Check(burns.Count > 0 && burns.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Prometheum
                && c.Attacker == null && c.Tick >= 0 && c.damageDef == "Flame_Secondary" && Tip(h, mech).Contains("Cause: burning prometheum")),
                "internal burns on a mech name burning prometheum without guessing who ignited it", string.Join("; ", burns.Select(Describe)));
            mech.health.RemoveHediff(soaked);
            PutOutFires(map);
            if (mech.Spawned)
            {
                mech.DeSpawn();
                // An unused tale alone cannot keep the lancer through a world pawn collection before the save.
                Find.WorldPawns.PassToWorld(mech, PawnDiscardDecideMode.KeepForever);
            }
            Tale tale = Find.TaleManager.AllTalesListForReading.FirstOrDefault(t => t.def == TaleDefOf.WasOnFire && t.DominantPawn == mech);
            if (Check(tale != null, "the prometheum fire leaves a WasOnFire tale for the lancer", mech.ThingID))
            {
                File.WriteAllLines(ExpectFile + ".prometheum", new[] { tale.GetUniqueLoadID(), mech.ThingID });
            }
        }

        private void PrometheumAfterReload()
        {
            string path = ExpectFile + ".prometheum";
            string[] ids = File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
            if (!Check(ids.Length == 2, "main saved the fire tale and lancer IDs")) return;
            Tale tale = Find.TaleManager.AllTalesListForReading.FirstOrDefault(t => t.GetUniqueLoadID() == ids[0]);
            Pawn mech = tale?.DominantPawn;
            if (Check(tale?.def == TaleDefOf.WasOnFire && mech?.ThingID == ids[1] && Find.WorldPawns.Contains(mech),
                "after reload the WasOnFire tale still refers to the same prometheum lancer",
                ids[0] + " expected " + ids[1] + ", found " + (tale == null ? "no tale" : mech?.ThingID ?? "no pawn")))
            {
                Check(Find.WorldPawns.ForcefullyKeptPawns.Contains(mech), "the world keeps the lancer even when its fire tale is unused");
            }
        }
    }
}
