using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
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
        private void NestedLaunchCheck(Map map, IntVec3 cell, Pawn zed, Pawn vex)
        {
            var held = HoldingFragments(() => DropBlast(SetOffTrap(map, cell, "TrapIED_HighExplosive", Faction.OfPlayer, zed)));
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
            Clear(map, before);
        }

        // A launcher is used up as it fires, so only the rocket knows its quality. Flying west or south, its blast starts
        // one cell past its own, inside the wall it hits. Combat Extended remembers each cell's cover for a tick, which all
        // of this takes, so the four walls stand before the first rocket flies, and each rocket gets its own. The victims
        // come once the walls are gone: suppressing a pawn inside a wall makes Combat Extended throw an exception.
        private void RocketWallCheck(Map map, Pawn vex)
        {
            ThingDef rockets = ThingDef.Named("Gun_TripleRocket");
            ThingDef round = rockets.Verbs[0].defaultProjectile;
            var launch = AccessTools.Method(ProjectileCE, "Launch", new[] { typeof(Thing), typeof(Vector2), typeof(float), typeof(float), typeof(float), typeof(float), typeof(Thing), typeof(float) });
            IntVec3 cell = CombatCell(map);
            var flights = new[] { ("north", 0f, IntVec3.North), ("west", 90f, IntVec3.West), ("south", 180f, IntVec3.South), ("east", 270f, IntVec3.East) };
            List<Thing> walls = flights.Select(f => GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), cell + f.Item3 * 2, map)).ToList();
            var landed = new List<(string way, IntVec3 wall, List<Explosion> blasts)>();
            WithExplosionMerging(false, () => HoldingFragments(() =>
            {
                foreach (var (way, rotation, direction) in flights)
                {
                    Thing rocket = GenSpawn.Spawn(ThingMaker.MakeThing(round), cell, map);
                    launch.Invoke(rocket, new object[] { vex, new Vector2(cell.x + 0.5f, cell.z + 0.5f), 0f, rotation, 1f, round.projectile.speed, Rated(rockets, QualityCategory.Excellent), -1f });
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

        private void InterceptionCheck(Map map)
        {
            IntVec3 cell = CombatCell(map);
            Pawn occupant = MakeColonist("Inbound", map);
            occupant.DeSpawn();
            var info = new ActiveTransporterInfo();
            info.innerContainer.TryAdd(occupant);
            DropPodUtility.MakeDropPodAt(cell, map, info);
            Skyfaller pod = cell.GetThingList(map).OfType<Skyfaller>().Single();
            var handler = pod.AllComps.Single(c => c.GetType().Name == "CompCIWSImpactHandler_Skyfaller");
            // Leave the pod intact so the occupant takes the interceptor's own hit.
            AccessTools.Property(handler.GetType(), "HP").SetValue(handler, 200f);
            Thing turret = ThingMaker.MakeThing(ThingDef.Named("Turret_AutoChargeBlaster"));
            Thing gun = Rated(ThingDef.Named("Gun_ChargeBlasterHeavyTurret"), QualityCategory.Normal);
            Thing round = Fired(map, ThingDef.Named("Bullet_8x35mmChargedCIWS"), turret, gun, cell);
            var impact = AccessTools.Method(round.GetType(), "Impact", new[] { typeof(Thing) });
            AimHit(occupant, PartNamed(occupant, "Leg"), () => PastArmor(occupant, () => impact.Invoke(round, new object[] { pod })));
            var wounds = ListedWounds(occupant);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == turret.def.label && c.WeaponDef == gun.def.defName
                && WithoutSentence(h, () => Tip(h, occupant)).Contains(gun.def.label)), "interception of a pod records the turret and its gun",
                string.Join("; ", wounds.Select(Describe)));
            info.innerContainer.Remove(occupant);
            Remove(pod);
            GenSpawn.Spawn(occupant, cell, map);
        }

        // Supply the two victims deterministically. Run Combat Extended's damage and a fragment impact without a launcher
        // inside its generation step without shelling the whole test colony.
        private static Action duringReplay, duringShrapnel;
        private static void ReplayHits() => duringReplay();
        private static void ReplayShrapnel() => duringShrapnel();

        private void EarlierShellingCheck(Map map, Pawn vex, Thing gun)
        {
            Pawn blast = MakeColonist("Pumice", map), fragment = MakeColonist("Tuff", map), current = MakeColonist("Fresh", map);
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
            foreach (Pawn victim in new[] { blast, fragment, armored })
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
            PastArmor(mech, () => comp.CompPostTickInterval(ref adjustment, 60));
            var burns = ListedWounds(mech).Except(before).ToList();
            Check(burns.Count > 0 && burns.All(h => Cause(h) is WoundCause c && c.Context == WoundContext.Prometheum
                && c.Attacker == null && c.Tick >= 0 && c.damageDef == "Flame_Secondary" && Tip(h, mech).Contains("Cause: burning prometheum")),
                "internal burns on a mech name burning prometheum without guessing who ignited it", string.Join("; ", burns.Select(Describe)));
            mech.health.RemoveHediff(soaked);
            PutOutFires(map);
            if (mech.Spawned)
            {
                mech.DeSpawn();
            }
        }
    }
}
