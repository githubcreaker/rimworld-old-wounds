using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OldWounds;
using RimWorld;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
        private const string DelayedShell = "Bullet_164x284mmDemo_ASB";

        // Save a real fragment after it lands and before it goes off. Neither the parent shell
        // nor the launcher's item will be available to reconstruct its origin on load.
        private void LandFragment(Map map, Pawn shooter)
        {
            WithExplosionMerging(false, () =>
            {
                ThingDef cannon = ThingDef.Named("Gun_ThumpCannon");
                Thing shell = Fired(map, cannon.Verbs[0].defaultProjectile, shooter, Rated(cannon, QualityCategory.Normal), CombatCell(map));
                var held = HoldingFragments(() => CreatedBlasts(map, () => Hit(shell, null)).ForEach(DropBlast));
                var fragments = held.SelectMany(r => LaunchBatch(map, r)).ToList();
                Thing delayed = fragments.Single(t => t.def.defName == DelayedShell);
                foreach (Thing other in fragments.Where(t => t != delayed))
                {
                    other.Destroy();
                }
                Over(delayed, CombatCell(map));
                if (!Landed(delayed))
                {
                    Hit(delayed, null);
                }
                Check(shell.Destroyed && delayed.Spawned && Landed(delayed) && Fuse(delayed) > 0,
                    shooter.LabelShort + "'s thump cannon fragment is on the ground with its fuse running");
            });
        }

        private static bool Landed(Thing fragment) => (bool)AccessTools.Field(ProjectileCE, "landed").GetValue(fragment);

        private static int Fuse(Thing fragment) => (int)AccessTools.Field(fragment.GetType(), "ticksToDetonation").GetValue(fragment);

        private void FusedFragmentsAfterReload(Map map)
        {
            ThingDef cannon = ThingDef.Named("Gun_ThumpCannon");
            Pawn shooter = TestPawn(map, "Slinger");
            var shells = Flying(map).Where(t => t.def.defName == DelayedShell).ToList();
            WithExplosionMerging(false, () =>
            {
                Detonate(false);
                if (ModsConfig.AnomalyActive)
                {
                    Detonate(true);
                }
            });

            void Detonate(bool lost)
            {
                Thing fragment = shells.SingleOrDefault(t => AccessTools.Field(ProjectileCE, "launcher").GetValue(t) == (lost ? null : shooter));
                string name = lost ? "Shadowfall" : "Echo";
                if (!Check(shooter != null && fragment != null && Landed(fragment) && Fuse(fragment) > 0,
                    name + "'s fragment survived reload " + (lost ? "without its shooter" : "with its shooter")))
                {
                    return;
                }
                Explosion blast = DetonateFragment(map, fragment, CombatCell(map));
                Pawn victim = Strike(map, name, blast, 54, (pawn, hit) =>
                    AimHit(pawn, PartNamed(pawn, "Arm"), () => PastArmor(pawn, hit)));
                var wounds = ListedWounds(victim);
                Check(wounds.Any(h => h is Hediff_MissingPart && h.Part.def.defName == "Arm"),
                    name + " lost an arm to the loaded fragment", Details(victim));
                if (lost)
                {
                    NoWeapon(victim, cannon);
                }
                else
                {
                    Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                        && c.Attacker == "Slinger" && c.WeaponDef == cannon.defName && c.blastWeapon && c.quality == -1
                        && WithoutSentence(h, () => ModLines(Tip(h, victim))) is string tip && tip.Contains(cannon.label)
                        && !tip.Contains(fragment.def.label)), "the lost arm names Slinger's cannon after reload", Details(victim));
                }
            }
        }

        // Run one batch at a time, including the second batch of the second generation. A fragment
        // can have landed on its first tick, with its fuse still counting down.
        private static List<Thing> LaunchBatch(Map map, IEnumerator routine)
        {
            var before = Flying(map);
            routine.MoveNext();
            return Flying(map).Except(before).ToList();
        }

        private static Explosion DetonateFragment(Map map, Thing fragment, IntVec3 cell)
        {
            Over(fragment, cell);
            return CreatedBlasts(map, () =>
            {
                if (!Landed(fragment))
                {
                    Hit(fragment, null);
                }
                for (int i = 0; !fragment.Destroyed && i <= fragment.def.projectile.explosionDelay; i++)
                {
                    fragment.DoTick();
                }
            }).Single();
        }

        // A bomblet carries a charge of its own, which blames the bomblet for its blast and for the fragments it throws.
        // Combat Extended throws bomblets only for other mods, so lend them to its trap and grenade, with fragments added.
        private void BombletChecks(Map map, Pawn zed, Pawn vex)
        {
            ThingDef bomblet = ThingDef.Named("Fragment_Bomblet"), trap = ThingDef.Named("TrapIED_HighExplosive");
            CompProperties Throws(ThingDef def) => def.comps.First(c => c.GetType().Name == "CompProperties_Fragments");
            var list = AccessTools.Field(Throws(trap).GetType(), "fragments");
            List<ThingDefCountClass> One(ThingDef def) => new List<ThingDefCountClass> { new ThingDefCountClass(def, 1) };
            var pieces = (CompProperties)Activator.CreateInstance(Throws(trap).GetType());
            list.SetValue(pieces, One(ThingDef.Named("Fragment_Small")));
            var origins = (ConditionalWeakTable<Thing, CombatExtended.Origin>)AccessTools.Field(typeof(CombatExtended), "origins").GetValue(null);
            var launcher = AccessTools.Field(ProjectileCE, "launcher");
            var before = Flying(map);
            bomblet.comps.Add(pieces);
            try
            {
                WithExplosionMerging(false, () =>
                {
                    Burst(trap, lost: false, "Cluster", "Scatter");
                    Burst(trap, lost: true, "Remnant", "Leftover");
                    Burst(GrenadeRound, lost: false, "Fusillade", "Splinter");
                    Burst(GrenadeRound, lost: true, "Foundling", "Castoff");
                });
            }
            finally
            {
                bomblet.comps.Remove(pieces);
                Clear(map, before);
            }

            void Burst(ThingDef thrower, bool lost, string inBlast, string byPiece)
            {
                Thing thrown = Throw(thrower);
                if (!Check(thrown != null, thrower.label + " throws a bomblet"))
                {
                    return;
                }
                if (lost)
                {
                    // As after a save without the shooter: only the saved fields, and no launcher.
                    ReloadFields(() => CombatExtended.ExposeLauncher(thrown, true), () =>
                    {
                        origins.Remove(thrown);
                        CombatExtended.ExposeLauncher(thrown, false);
                    });
                    launcher.SetValue(thrown, null);
                }
                Explosion blast = null;
                var held = HoldingFragments(() => blast = DetonateFragment(map, thrown, CombatCell(map)));
                // The fragment moves once before its routine yields. Keep the center empty until
                // it has hit its own target, or it can hit the blast victim first.
                Pawn victim = MakeColonist(byPiece, map);
                if (Check(HitWithFragment(map, held, victim), "the bomblet throws a fragment at " + byPiece))
                {
                    CheckBomblet(victim, thrower, lost);
                }
                CheckBomblet(Strike(map, inBlast, blast, 14), thrower, lost);
            }

            Thing Throw(ThingDef thrower)
            {
                object usual = list.GetValue(Throws(thrower));
                list.SetValue(Throws(thrower), One(bomblet));
                try
                {
                    IntVec3 cell = CombatCell(map);
                    return HoldingFragments(() =>
                    {
                        if (thrower == trap)
                        {
                            DropBlast(SetOffTrap(map, cell, trap.defName, Faction.OfPlayer, zed));
                            return;
                        }
                        Thing shot = Fired(map, thrower, vex, Rated(GrenadeLauncher, QualityCategory.Good), cell);
                        CreatedBlasts(map, () => Hit(shot, null)).ForEach(DropBlast);
                    }).SelectMany(r => LaunchBatch(map, r)).FirstOrDefault(t => t.def == bomblet);
                }
                finally { list.SetValue(Throws(thrower), usual); }
            }

            void CheckBomblet(Pawn victim, ThingDef thrower, bool lost)
            {
                if (thrower != trap && lost)
                {
                    NoWeapon(victim, GrenadeLauncher);
                    return;
                }
                var wounds = ListedWounds(victim);
                bool named = thrower == trap
                    ? wounds.All(h => Cause(h) is WoundCause c && c.Attacker == (lost ? null : "Zed") && c.Exploded == trap.label && c.WeaponDef == null
                        && WithoutSentence(h, () => ModLines(Tip(h, victim))) is string tip && tip.Contains(trap.label) && !tip.Contains(bomblet.label))
                    : wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Vex" && c.WeaponDef == GrenadeLauncher.defName
                        && c.quality == (int)QualityCategory.Good && c.Exploded == null);
                Check(wounds.Count > 0 && named, victim.LabelShort + "'s wounds name the " + (thrower == trap ? trap.label : GrenadeLauncher.label)
                    + " behind the bomblet" + (lost ? ", without whoever set it off" : ""), Details(victim));
            }
        }

        // Fox took fragments from a single charged rocket on consecutive ticks. Direct four pieces
        // from one batch at two torsos so neither the scatter nor the frame rate decides the timing.
        private void FragmentMergeChecks(Map map, Pawn vex)
        {
            Rand.PushState(142147);
            try
            {
                // The HE-C round belongs to Combat Extended. Supply a launcher even without Vanilla Weapons Expanded.
                ThingDef launcher = DefDatabase<ThingDef>.GetNamedSilentFail("VWE_Gun_ChargeRocketLauncher") ?? ThingDef.Named("Gun_TripleRocket");
                Thing rocket = Fired(map, ThingDef.Named("Bullet_AntiGrainRocket"), vex, Rated(launcher, QualityCategory.Good), CombatCell(map), height: 4f);
                var held = HoldingFragments(() => CreatedBlasts(map, () => Hit(rocket, null)).ForEach(DropBlast));
                var pieces = held.SelectMany(r => LaunchBatch(map, r)).Where(t => t.def.defName == "Fragment_Small").ToList();
                if (!Check(pieces.Count >= 4, "one HE-C rocket provides four small fragments for the merge checks")) return;
                Pair("Tandem", pieces[0], pieces[1], delayed: false);
                Pair("Stagger", pieces[2], pieces[3], delayed: true);

                void Pair(string name, Thing first, Thing second, bool delayed)
                {
                    Pawn target = MakeColonist(name, map, position: CombatCell(map));
                    BodyPartRecord torso = PartNamed(target, "Torso");
                    var burst = new BurstMerges(target);
                    var withoutSecondTick = new BurstMerges(target);
                    int tick = Find.TickManager.TicksGame;
                    void Land(Thing fragment)
                    {
                        Over(fragment, target.Position);
                        AimHit(target, torso, () => PastArmor(target, () => Hit(fragment, target)));
                    }

                    Land(first);
                    Hediff wound = ListedWounds(target).SingleOrDefault(h => h.Part == torso && h.def.defName == "Shredded");
                    if (!Check(wound != null, name + "'s first fragment tore the torso", Details(target))) return;
                    float severity = wound.Severity;
                    if (delayed)
                    {
                        burst.Watch(tick);
                        withoutSecondTick.Watch(tick);
                        Find.TickManager.DebugSetTicksGame(tick + 1);
                    }
                    Land(second);
                    burst.Watch(Find.TickManager.TicksGame);
                    bool FromRocket(WoundCause c) => c?.Evidence == Evidence.Observed && c.Attacker == "Vex"
                        && c.WeaponDef == launcher.defName && c.quality == (int)QualityCategory.Good && c.damageDef == "Fragment";
                    WoundCause cause = Cause(wound);
                    Check(target.health.hediffSet.hediffs.Contains(wound) && wound.Severity > severity
                        && FromRocket(cause) && cause.Tick == tick && (delayed
                            ? cause.Merges == 1 && FromRocket(cause.Last) && cause.Last.Tick == tick + 1
                            : cause.Merges == 0 && cause.Last == null),
                        delayed ? "a fragment arriving one tick later worsens the same wound exactly once"
                            : "two fragments hitting the same wound in one tick count as one event", Details(target));
                    var problems = burst.Problems(1, 1).ToList();
                    Check(problems.Count == 0, name + "'s fragment hits pass the one-shot burst check", string.Join("\n", problems));
                    if (delayed)
                    {
                        Check(withoutSecondTick.Problems(1, 1).Any() && burst.Problems(1, 0).Any(),
                            "a fragment merge still needs a shot and an observed later hit");
                    }
                }
            }
            finally { Rand.PopState(); }
        }

        private void ExplosiveFragmentChecks(Map map, Pawn vex)
        {
            var before = Flying(map);
            try
            {
                WithExplosionMerging(false, () =>
                {
                    FragmentMergeChecks(map, vex);
                    ThingDef cannon = ThingDef.Named("Gun_ThumpCannon");
                    Thing shell = Fired(map, cannon.Verbs[0].defaultProjectile, vex, Rated(cannon, QualityCategory.Normal), CombatCell(map));
                    var held = HoldingFragments(() => CreatedBlasts(map, () => Hit(shell, null)).ForEach(DropBlast));
                    var first = held.SelectMany(r => LaunchBatch(map, r)).ToList();
                    if (!Check(first.Count == 2 && first.Count(t => t.def.projectile.explosionDelay > 0) == 1,
                        "the thump cannon shell throws one immediate and one delayed explosive fragment",
                        string.Join(", ", first.Select(t => t.def.defName))))
                    {
                        return;
                    }
                    Thing instant = first.Single(t => t.def.projectile.explosionDelay == 0);
                    Explosion wave = null;
                    var next = HoldingFragments(() => wave = DetonateFragment(map, instant, CombatCell(map)));
                    CheckGun(Strike(map, "Hammerfall", wave, 14), cannon, -1);
                    Explosion delayed = DetonateFragment(map, first.Single(t => t != instant), CombatCell(map));
                    CheckGun(Strike(map, "Aftershock", delayed, 14), cannon, -1);

                    if (!Check(next.Count == 1, "the first fragment throws explosive fragments of its own"))
                    {
                        return;
                    }
                    var early = LaunchBatch(map, next[0]);
                    var late = LaunchBatch(map, next[0]);
                    if (Check(early.Count == 1 && late.Count == 1, "the next two fragments fly in separate batches"))
                    {
                        WithExplosionMerging(true, () =>
                        {
                            IntVec3 cell = CombatCell(map);
                            Explosion a = DetonateFragment(map, early[0], cell);
                            Explosion b = DetonateFragment(map, late[0], cell);
                            Check(WasMerged(a), "the second generation's two delayed blasts merge");
                            DropBlast(a);
                            CheckGun(Strike(map, "Reverb", b, 14), cannon, -1);
                        });
                    }
                    if (DefDatabase<ThingDef>.GetNamedSilentFail("VWE_Gun_ChargeRocketLauncher") is ThingDef launcher)
                    {
                        Slag(launcher);
                    }
                });
            }
            finally { Clear(map, before); }

            void Slag(ThingDef launcher)
            {
                Thing rocket = Fired(map, ThingDef.Named("Bullet_PrometheumRocket"), vex, Rated(launcher, QualityCategory.Excellent), CombatCell(map));
                var held = HoldingFragments(() => CreatedBlasts(map, () => Hit(rocket, null)).ForEach(DropBlast));
                var slag = held.SelectMany(r => LaunchBatch(map, r)).FirstOrDefault(t => t.def.defName == "Bullet_MoltenSlag");
                if (!Check(slag != null, "the charged rocket throws molten slag"))
                {
                    return;
                }
                Pawn direct = MakeColonist("Cinder", map, position: Over(slag, CombatCell(map)));
                Explosion blast = CreatedBlasts(map, () => PastArmor(direct, () => Hit(slag, direct))).Single();
                CheckGun(direct, launcher, (int)QualityCategory.Excellent);
                direct.Position = CombatCell(map);
                Pawn victim = Strike(map, "Scoria", blast, 47, (pawn, hit) =>
                    AimHit(pawn, PartNamed(pawn, "Arm"), () => PastArmor(pawn, hit)));
                CheckGun(victim, launcher, (int)QualityCategory.Excellent);
                Check(ListedWounds(victim).Any(h => h is Hediff_MissingPart
                    && WithoutSentence(h, () => Tip(h, victim)).Contains(launcher.label + " (excellent)")),
                    "the arm lost to exploding slag names the excellent launcher in the fallback", Details(victim));
            }

            void CheckGun(Pawn victim, ThingDef gun, int quality)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                    && c.Attacker == "Vex" && c.WeaponDef == gun.defName && c.quality == quality && c.blastWeapon && c.Exploded == null),
                    victim.LabelShort + "'s wounds name Vex and the original " + gun.label, Details(victim));
            }
        }
    }
}
