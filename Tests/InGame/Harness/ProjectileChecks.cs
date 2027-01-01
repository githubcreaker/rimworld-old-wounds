using System;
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
        // Real launch and impact, with control over the interval in which the gun can change hands.
        private static Projectile ShootAt(Map map, IntVec3 at, Pawn by, ThingDef gun, QualityCategory grade)
        {
            var item = Rated(gun, grade);
            if (by != null)
            {
                by.equipment.DestroyAllEquipment();
                by.equipment.AddEquipment(item);
            }
            var shot = (Projectile)GenSpawn.Spawn(gun.Verbs[0].defaultProjectile, at, map);
            shot.Launch(by, (at + IntVec3.West * 5).ToVector3Shifted(), at, at, ProjectileHitFlags.IntendedTarget, false, item);
            return shot;
        }

        private static Explosion DetonateRound(Map map, Projectile round) => CreatedBlasts(map, () =>
            AccessTools.Method(typeof(Projectile_Explosive), "Explode").Invoke(round, null)).Single();

        private static void BulletHit(Projectile bullet, Pawn victim)
        {
            AimHit(victim, PartNamed(victim, "Finger"), () => PastArmor(victim, () =>
                AccessTools.Method(typeof(Bullet), "Impact").Invoke(bullet, new object[] { victim, false })));
        }

        // A surviving finger can name the rifle in the wound label. Exercise the same
        // fallback as a lost finger, where neither the label nor the sentence supplies it.
        private static string RifleFallback(Hediff wound)
        {
            var injury = wound as Hediff_Injury;
            var source = injury?.sourceDef;
            try
            {
                if (injury != null)
                {
                    injury.sourceDef = null;
                }
                return WithoutSentence(wound, () => ModLines(Tip(wound, wound.pawn)));
            }
            finally
            {
                if (injury != null)
                {
                    injury.sourceDef = source;
                }
            }
        }

        // The game can't compose its ranged sentence without an initiator. Skip just that
        // association for this one shot, after it has dealt its damage and recorded the wound.
        private static bool KeepOtherSentences(DamageWorker.DamageResult __instance, LogEntry_DamageResult __0) =>
            __0 is not BattleLogEntry_RangedImpact || __instance.hitThing != aimedVictim;

        private void LostBullet(Projectile shot, Pawn victim)
        {
            var harmony = new Harmony("owtest.lostbullet");
            var associate = AccessTools.Method(typeof(DamageWorker.DamageResult), nameof(DamageWorker.DamageResult.AssociateWithLog));
            try
            {
                harmony.Patch(associate, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(KeepOtherSentences)));
                BulletHit(shot, victim);
            }
            finally { harmony.Unpatch(associate, HarmonyPatchType.Prefix, harmony.Id); }
            NoWeapon(victim, shot.EquipmentDef);
        }

        public sealed class CustomQuality : CompQuality { }

        // A mod can supply its own quality component. Restore the def before saving, so the
        // recorded grade has to survive the change back to the ordinary launcher as well.
        private Explosion CustomQualityChecks(Map map, IntVec3 at, Pawn user, ThingDef gun)
        {
            var original = gun.comps;
            try
            {
                gun.comps = original.Select(c => typeof(CompQuality).IsAssignableFrom(c.compClass)
                    ? new CompProperties(typeof(CustomQuality)) : c).ToList();
                var hit = new DamageInfo(DamageDefOf.Bullet, 1f, angle: 0f, weapon: gun, weaponQuality: QualityCategory.Excellent);
                var cause = OldWounds.Capture.Record(user, null, hit, report: false);
                Check(cause.WeaponDef == gun.defName && cause.quality == (int)QualityCategory.Excellent,
                    "a direct hit keeps the grade of a weapon with a custom quality component");

                Projectile shot = ShootAt(map, at, user, gun, QualityCategory.Excellent);
                Check(user.equipment.Primary.compQuality is CustomQuality { Quality: QualityCategory.Excellent },
                    "the launcher fired with an excellent custom quality component");
                user.equipment.DestroyAllEquipment();
                return DetonateRound(map, shot);
            }
            finally { gun.comps = original; }
        }

        private void ProjectileChecks(Map map, Pawn attacker, Func<IntVec3> area, Action<Explosion, string> pending)
        {
            var user = MakeColonist("Quinn", map, true);
            var rifle = ThingDef.Named("Gun_AssaultRifle");
            var gun = ThingDef.Named("Gun_IncendiaryLauncher");
            foreach (QualityCategory grade in new[] { QualityCategory.Normal, QualityCategory.Good })
            {
                Pawn victim = MakeColonist("Grade" + grade, map, position: area());
                Projectile bullet = ShootAt(map, victim.Position, user, rifle, grade);
                user.equipment.DestroyAllEquipment();
                user.equipment.AddEquipment(Rated(rifle, QualityCategory.Legendary));
                BulletHit(bullet, victim);
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(w => Cause(w) is WoundCause c && c.Attacker == "Quinn"
                    && c.WeaponDef == rifle.defName && c.quality == (int)grade && !c.blastWeapon
                    && RifleFallback(w).Contains(rifle.label + " (" + Strip(grade.GetLabel()) + ")")),
                    "the " + grade + " rifle keeps its launch quality after a switch to a legendary rifle",
                    string.Join("\n", wounds.Select(w => Describe(w) + "\n" + RifleFallback(w))));
            }
            Check(BlastSource.bullet.shot == null, "the bullet impact left no current shot");
            SpecialRound(map, user, area(), "Gun_DoomsdayRocket", 4);
            if (ModsConfig.BiotechActive)
            {
                SpecialRound(map, user, area(), "Gun_HellsphereCannon", 1);
            }

            Projectile good = ShootAt(map, area(), user, gun, QualityCategory.Good);
            user.equipment.DestroyAllEquipment();
            user.equipment.AddEquipment(Rated(gun, QualityCategory.Legendary));
            Explosion wave = DetonateRound(map, good);
            CheckBurn(map, MakeColonist("Singe", map, position: wave.Position), wave, QualityCategory.Good);

            // The excellent launcher is gone before the blast begins. Its weapon and quality must survive a save.
            pending(CustomQualityChecks(map, area(), user, gun), "Ashfall");
            pending(DetonateRound(map, ShootAt(map, area(), null, gun, QualityCategory.Good)), "Outset");

            // Unlike the previous blast, these had a shooter. Lose it both before and after the blast begins.
            Pawn ghost = ModsConfig.AnomalyActive ? HiddenShooter(map, "Fogbound", attacker.Faction)
                : (Pawn)GenSpawn.Spawn(MakeAttacker("Fogbound", attacker.Faction), area(), map);
            pending(DetonateRound(map, ShootAt(map, area(), ghost, gun, QualityCategory.Good)), "LostFlash");
            var shots = new[] { ShootAt(map, area(), ghost, rifle, QualityCategory.Good),
                ShootAt(map, area(), ghost, gun, QualityCategory.Good) };
            foreach (Projectile shot in shots)
            {
                AccessTools.Field(typeof(Projectile), "ticksToImpact").SetValue(shot, 1000000);
            }
            File.WriteAllLines(ExpectFile + ".ordinary", shots.Select(s => s.ThingID));
            ghost.Kill(null);
            Check(ghost.Destroyed, "the shooter is gone before the save");
            PutOutFires(map);
        }

        // These two rounds create blasts in their own impact methods. Inspect the source on every
        // wave before it can hit anything, including all three fires around the doomsday rocket.
        private void SpecialRound(Map map, Pawn user, IntVec3 cell, string weapon, int count)
        {
            ThingDef gun = ThingDef.Named(weapon);
            Projectile shot = ShootAt(map, cell, user, gun, QualityCategory.Good);
            var blasts = CreatedBlasts(map, () => AccessTools.Method(shot.GetType(), "Impact").Invoke(shot, new object[] { null, false }));
            Check(blasts.Count == count, weapon + " produced " + count + " blasts", blasts.Count.ToString());
            foreach (Explosion blast in blasts)
            {
                int token = BlastSource.OnDamage(blast, user);
                try
                {
                    var hit = new DamageInfo(blast.damType, 1, instigator: user, weapon: gun);
                    int nested = ActionContexts.PushHit(user, hit);
                    if (token == 0)
                    {
                        token = nested;
                    }
                    BlastSource source = ActionContexts.BlastOf(user, hit, out Thing origin);
                    Check(source != null && origin == blast && source.PublicWeapon(user) == weapon && source.PublicWeapon(null) == null,
                        weapon + "'s " + blast.damType.defName + " blast withholds the weapon if it loses its shooter");
                }
                finally
                {
                    ActionContexts.PopTo(token);
                    DropBlast(blast);
                }
            }
        }

        private void ProjectileReload(Map map, Func<string, Explosion> waiting)
        {
            var gun = ThingDef.Named("Gun_IncendiaryLauncher");
            foreach (string name in new[] { "Ashfall", "Outset", "LostFlash" })
            {
                Explosion blast = waiting(name);
                Pawn victim = TestPawn(map, name);
                if (!Check(blast != null && blast.weapon == gun && ListedWounds(victim).Count == 0
                    && (name == "Ashfall" ? blast.instigator == TestPawn(map, "Quinn") : blast.instigator == null),
                    name + "'s pending round has the expected gun and shooter after reload"))
                {
                    continue;
                }
                blast.propagationSpeed = 3f;
                if (name == "Outset")
                {
                    AdvanceBlast(blast, victim);
                    var wounds = ListedWounds(victim);
                    Check(wounds.Count > 0 && wounds.All(w => Cause(w) is WoundCause c && c.Attacker == null
                        && c.WeaponDef == gun.defName && c.quality == (int)QualityCategory.Good && !c.blastWeapon),
                        "a launcher supplied without a shooter from the start survives reload", Details(victim));
                }
                else
                {
                    CheckBurn(map, victim, blast, name == "Ashfall" ? QualityCategory.Excellent : null);
                }
            }

            foreach (string id in File.ReadAllLines(ExpectFile + ".ordinary"))
            {
                Projectile shot = map.listerThings.AllThings.OfType<Projectile>().SingleOrDefault(p => p.ThingID == id);
                if (!Check(shot != null && shot.Launcher == null && shot.EquipmentDef != null,
                    id + " lost its shooter in flight but still carries the gun"))
                {
                    continue;
                }
                if (shot is Bullet)
                {
                    // A nearby animal can try to flee from the missing launcher on impact.
                    // Keep the shot outside the game's 12-cell hearing radius.
                    var animals = map.mapPawns.AllPawnsSpawned.Where(p => p.IsAnimal).ToList();
                    shot.Position = MiddleFirst(map, 50f).First(c => c.Standable(map) && c.GetFirstPawn(map) == null
                        && !animals.Any(p => p.Position.InHorDistOf(c, 12f)));
                    Pawn victim = MakeColonist("Tracer", map, position: shot.Position);
                    LostBullet(shot, victim);
                }
                else
                {
                    NoWeapon(Strike(map, "Ghostshot", DetonateRound(map, shot)), gun);
                }
            }
        }

        // The game's first sentence can conceal a wrong quality. Force the visible further damage line too.
        private void CheckBurn(Map map, Pawn victim, Explosion blast, QualityCategory? grade)
        {
            var arm = PartNamed(victim, "Arm");
            victim.TakeDamage(Plain(DamageDefOf.Burn, 2, TestPawn(map, "Mara"), arm));
            blast.damAmount = 6;
            AdvanceBlast(blast, victim, (pawn, hit) => AimHit(pawn, arm, () => PastArmor(pawn, hit)));
            Hediff burn = ListedWounds(victim).SingleOrDefault(w => w.Part == arm && w.def.defName == "Burn");
            string tip = burn != null ? Tip(burn, victim) : "";
            ThingDef gun = ThingDef.Named("Gun_IncendiaryLauncher");
            Check(burn != null && Cause(burn) is WoundCause c && c.Attacker == "Mara" && c.Merges == 1
                && c.Last is WoundCause last && !last.blastWeapon && last.Tick == Find.TickManager.TicksGame
                && (grade.HasValue ? last.Attacker == "Quinn" && last.WeaponDef == gun.defName && last.quality == (int)grade.Value
                    && tip.Contains("Made worse since: Quinn (") && tip.Contains("with " + gun.label + " (" + Strip(grade.Value.GetLabel()) + ")")
                    : last.Evidence == Evidence.Unrecorded && last.Attacker == null && last.WeaponDef == null && last.quality == -1
                        && tip.Contains("Made worse since: not recorded") && !tip.Contains(gun.label) && !tip.Contains("Fogbound")),
                victim.LabelShort + "'s merged burn " + (grade.HasValue ? "names the original " + grade + " launcher"
                    : "withholds the lost shooter's weapon"), Details(victim) + "\n" + tip);
        }
    }
}
