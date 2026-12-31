using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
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
                if (!(bool)AccessTools.Field(ProjectileCE, "landed").GetValue(fragment))
                {
                    Hit(fragment, null);
                }
                for (int i = 0; !fragment.Destroyed && i <= fragment.def.projectile.explosionDelay; i++)
                {
                    fragment.DoTick();
                }
            }).Single();
        }

        private void ExplosiveFragmentChecks(Map map, Pawn vex)
        {
            var before = Flying(map);
            try
            {
                WithExplosionMerging(false, () =>
                {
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
