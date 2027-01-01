using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OldWounds;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace OWTest
{
    public partial class OWTestComponent
    {
        private static ThingDef Mortar => ThingDef.Named("Artillery_Mortar");
        private static ThingDef MortarRound => ThingDef.Named("Bullet_81mmMortarShell_HE");

        // Bob's first checkpoint is used by load alone. Give the shots enough height to survive the first ticks
        // after loading. Clear them out of main so they can't hit anyone in the other scenarios.
        private void SaveWithShotsInFlight(Map map, ThingDef rifle)
        {
            var before = Flying(map);
            Pawn shooter = MakeColonist("Slinger", map, violent: true);
            shooter.equipment.DestroyAllEquipment();
            ThingWithComps original = Rated(rifle, QualityCategory.Good);
            shooter.equipment.AddEquipment(original);
            try
            {
                Fired(map, rifle.Verbs[0].defaultProjectile, shooter, original, CombatCell(map), height: 5f);
                shooter.equipment.DestroyAllEquipment();
                shooter.equipment.AddEquipment(Rated(rifle, QualityCategory.Legendary));
                ArrivingRound(map, shooter, Mortar, MortarRound);
                Check(original.Destroyed && Flying(map).Except(before).Count() == 2, "the fired rifle is gone with both shots still in flight");
                LandFragment(map, shooter);
                if (ModsConfig.AnomalyActive)
                {
                    FireBeforeDeath(map, rifle);
                }
                SaveArmCheckpoint(ArmStage.Scar);
            }
            finally { Clear(map, before); }
        }

        private void ShotsAfterReload(Map map)
        {
            FusedFragmentsAfterReload(map);
            if (ModsConfig.AnomalyActive)
            {
                LostShooterAfterReload(map);
            }
            Pawn shooter = TestPawn(map, "Slinger");
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            var rounds = Flying(map).Where(t => AccessTools.Field(ProjectileCE, "launcher").GetValue(t) == shooter).ToList();
            Thing bullet = rounds.SingleOrDefault(t => t.def == rifle.Verbs[0].defaultProjectile);
            Thing shell = rounds.SingleOrDefault(t => t.def == MortarRound);
            if (!Check(shooter != null && bullet != null && shell != null && rounds.Count == 2,
                "both of Slinger's projectiles survived a full reload", string.Join(", ", rounds.Select(t => t.def.defName))))
            {
                return;
            }
            Check(AccessTools.Field(ProjectileCE, "equipment").GetValue(bullet) == null && AccessTools.Field(ProjectileCE, "equipmentDef").GetValue(bullet) == rifle
                && shooter.equipment.Primary.def == rifle && shooter.equipment.Primary.TryGetQuality(out var rating) && rating == QualityCategory.Legendary,
                "only the replacement rifle has a quality to read");
            Pawn target = MakeColonist("Flintlock", map, position: Over(bullet, CombatCell(map)));
            PastArmor(target, () => Hit(bullet, target));
            var wounds = ListedWounds(target);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Slinger" && c.WeaponDef == rifle.defName
                && c.quality == -1 && c.damageDef == "Bullet" && WithoutSentence(h, () => Tip(h, target)) is string tip
                && tip.Contains(", with " + rifle.label) && !tip.Contains("legendary")),
                "a loaded bullet never borrows the replacement rifle's quality", Details(target));

            Over(shell, CombatCell(map));
            Explosion blast = null;
            HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(shell, null)).Single());
            Pawn victim = Strike(map, "Flintstone", blast, 14);
            var injuries = ListedWounds(victim);
            Check(injuries.Count > 0 && injuries.All(h => Cause(h) is WoundCause c && c.Attacker == "Slinger" && c.WeaponDef == Mortar.defName
                && c.quality == -1 && c.blastWeapon && c.damageDef == "Bomb" && c.Place == map.Parent.LabelCap
                && WithoutSentence(h, () => Tip(h, victim)).Contains(", with " + Mortar.label)),
                "a shell loaded in flight keeps its mortar and shooter", Details(victim));
        }

        private static ThingDef GrenadeRound => ThingDef.Named("Bullet_40x46mmGrenade_HE");
        private static ThingDef GrenadeLauncher => ThingDef.Named("CE_GrenadeLauncher");

        private Pawn HiddenShooter(Map map, string name, Faction faction)
        {
            Pawn ghost = MakeAttacker(name, faction);
            GenSpawn.Spawn(ghost, CombatCell(map), map);
            ghost.health.AddHediff(HediffDef.Named("HoraxianInvisibility"));
            ghost.mindState.lastBecameVisibleTick = -999999;
            ghost.mindState.lastBecameInvisibleTick = Find.TickManager.TicksGame - 100000;
            Check(ghost.IsHiddenFromPlayer(), name + " is hidden when firing");
            return ghost;
        }

        private void FireBeforeDeath(Map map, ThingDef rifle)
        {
            Pawn ghost = HiddenShooter(map, "Shaded", Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false));
            ThingWithComps gun = Rated(rifle, QualityCategory.Good);
            ThingWithComps launcher = Rated(GrenadeLauncher, QualityCategory.Good);
            ghost.equipment.DestroyAllEquipment();
            ghost.equipment.AddEquipment(gun);
            Fired(map, rifle.Verbs[0].defaultProjectile, ghost, gun, CombatCell(map), height: 5f);
            ghost.equipment.Remove(gun);
            GenSpawn.Spawn(gun, ghost.Position, map);
            ghost.equipment.AddEquipment(launcher);
            Fired(map, GrenadeRound, ghost, launcher, CombatCell(map), height: 5f);
            LandFragment(map, ghost);
            ghost.Kill(null);
            Check(ghost.Dead && ghost.Destroyed && gun.Spawned && launcher.Spawned, "both guns survive the hidden shooter");
        }

        private void LostShooterAfterReload(Map map)
        {
            ThingDef rifle = ThingDef.Named("Gun_AssaultRifle");
            Thing Lost(ThingDef round, ThingDef gun)
            {
                var shot = Flying(map).SingleOrDefault(t => t.def == round && AccessTools.Field(ProjectileCE, "launcher").GetValue(t) == null);
                return Check(shot != null && AccessTools.Field(ProjectileCE, "equipment").GetValue(shot) is Thing item
                    && item.def == gun && item.TryGetQuality(out var q) && q == QualityCategory.Good,
                    "the loaded " + round.label + " has its good weapon and no shooter") ? shot : null;
            }
            if (Lost(rifle.Verbs[0].defaultProjectile, rifle) is Thing bullet)
            {
                Pawn victim = MakeColonist("Stray", map, position: Over(bullet, CombatCell(map)));
                PastArmor(victim, () => Hit(bullet, victim));
                NoWeapon(victim, rifle);
            }
            if (Lost(GrenadeRound, GrenadeLauncher) is Thing grenade)
            {
                Over(grenade, CombatCell(map));
                Explosion blast = null;
                var held = HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(grenade, null)).Single());
                Pawn victim = MakeColonist("Spall", map);
                if (Check(HitWithFragment(map, held, victim), "the grenade with a missing shooter throws fragments"))
                {
                    NoWeapon(victim, GrenadeLauncher);
                }
                Pawn lost = Strike(map, "Absent", blast, 52, (pawn, hit) =>
                    AimHit(pawn, PartNamed(pawn, "Arm"), () => PastArmor(pawn, hit)));
                Check(ListedWounds(lost).Any(h => h is Hediff_MissingPart), "the loaded grenade takes off an arm");
                NoWeapon(lost, GrenadeLauncher);
            }
        }

        private void NoWeapon(Pawn victim, ThingDef gun)
        {
            // CE can still name its weapon in the game's injury label, above our cause.
            var wounds = ListedWounds(victim);
            string Fallback(Hediff h) => WithoutSentence(h, () => ModLines(Tip(h, victim)));
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded
                && c.Attacker == null && c.WeaponDef == null && c.quality == -1 && !c.blastWeapon && !c.Unseen
                && !Tip(h, victim).Contains("Blast source:") && Fallback(h) is string text
                && text.StartsWith("Cause: not recorded", StringComparison.Ordinal) && !text.Contains(gun.label)),
                victim.LabelShort + "'s wounds disclose no weapon after losing the shooter",
                string.Join("\n", wounds.Select(h => Describe(h) + "\n" + Fallback(h))));
        }

        // Keep the live explosion. Require a fresh source from our saved fields.
        private void ReloadBlast(Explosion blast)
        {
            var table = (ConditionalWeakTable<Explosion, BlastSource>)AccessTools.Field(typeof(BlastSource), "sources").GetValue(null);
            ReloadFields(() => BlastSource.Expose(blast), () =>
            {
                Check(table.Remove(blast), "the pending blast has an in-memory source to discard");
                BlastSource.Expose(blast);
                Check(table.TryGetValue(blast, out _), "the saved fields alone restored the pending blast's source");
            });
        }

        private void LocalShooterChecks(Map map, Pawn hidden, Pawn visible)
        {
            Explosion Grenade(Pawn by, IntVec3 cell)
            {
                Thing shot = Fired(map, GrenadeRound, by, Rated(GrenadeLauncher, QualityCategory.Good), cell);
                Explosion blast = null;
                HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(shot, null)).Single());
                return blast;
            }

            Explosion anonymous = Grenade(null, CombatCell(map));
            ReloadBlast(anonymous);
            Pawn victim = Strike(map, "Unmanned", anonymous, 14);
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == null
                && c.WeaponDef == GrenadeLauncher.defName && c.quality == (int)QualityCategory.Good),
                "a grenade launched without a shooter retains its known weapon", Details(victim));

            foreach (bool merge in new[] { false, true })
            {
                IntVec3 cell = CombatCell(map);
                Explosion first = Grenade(hidden, cell);
                Check(first.instigator == hidden && first.weapon == GrenadeLauncher, "the local blast has both weapon and shooter");
                ReloadBlast(first);
                first.instigator = null;
                if (merge)
                {
                    Explosion both = Grenade(visible, cell);
                    Check(WasMerged(first), "a visible shooter's grenade joins the restored local blast");
                    DropBlast(first);
                    first = both;
                }
                NoWeapon(Strike(map, merge ? "Cloud" : "Haze", first, 15), GrenadeLauncher);
            }
        }

        private Explosion MortarBlast(Map map, IntVec3 cell, Pawn shooter)
        {
            Thing shell = ArrivingRound(map, shooter, Mortar, MortarRound, cell);
            Over(shell, cell);
            Explosion blast = null;
            HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(shell, null)).Single());
            return blast;
        }

        // Use a mortar whose local blast has neither a gun nor a shooter after merging. Only Old Wounds
        // knows the shared gun, so the game's label cannot conceal a mistake in the test.
        private Explosion MergedMortars(Map map, Pawn by, Pawn third = null)
        {
            IntVec3 cell = CombatCell(map);
            Explosion first = MortarBlast(map, cell, by);
            Explosion merged = MortarBlast(map, cell, by);
            Check(WasMerged(first) && merged.instigator == null && merged.weapon == null, "the combined mortar blast has no local shooter or weapon");
            DropBlast(first);
            ReloadBlast(merged);
            if (third != null)
            {
                Explosion next = MortarBlast(map, cell, third);
                Check(WasMerged(merged), "a third shell joined the restored blast");
                DropBlast(merged);
                merged = next;
            }
            return merged;
        }

        // This time the save comes before the first merge. Restore our fields and simulate the game
        // dropping its reference to a shooter who died. Only the second, visible shooter is still known.
        private void LostBeforeMergeCheck(Map map, Pawn hidden, Pawn visible)
        {
            IntVec3 cell = CombatCell(map);
            Explosion first = MortarBlast(map, cell, hidden);
            Check(first.instigator == hidden && hidden.IsHiddenFromPlayer() && first.weapon == null,
                "the first shell names its hidden shooter and has no local weapon");
            ReloadBlast(first);
            first.instigator = null;
            Explosion merged = MortarBlast(map, cell, visible);
            Check(WasMerged(first) && !visible.IsHiddenFromPlayer(), "a visible shooter's shell joins the single restored blast");
            DropBlast(first);
            NoSharedWeapon(Strike(map, "Shroud", merged, 15), "the first shell lost its shooter before merging");
        }

        private static bool WasMerged(Explosion blast) => (bool)AccessTools.Field(blast.GetType(), "toBeMerged").GetValue(blast);

        private void RemoteShooterCheck(Map map, Pawn shooter)
        {
            Check(shooter.Spawned && shooter.Map != map, "the mortar's shooter is on another map");
            NoSharedWeapon(Strike(map, "FarSide", MergedMortars(map, shooter), 15), "the attacker is on a different map");
        }

        private void NoSharedWeapon(Pawn victim, string reason)
        {
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.damageDef == "Bomb"
                && c.Attacker == null && c.WeaponDef == null && c.quality == -1 && !c.blastWeapon && !Tip(h, victim).Contains("Blast source:")
                && !WithoutSentence(h, () => Tip(h, victim)).Contains(Mortar.label)), "no weapon disclosed when " + reason, Details(victim));
        }

        private void SharedShooterChecks(Map map, Pawn zed)
        {
            Pawn visible = MakeColonist("Beacon", map, violent: true);
            Explosion single = MortarBlast(map, CombatCell(map), visible);
            ReloadBlast(single);
            Pawn lone = Strike(map, "Lens", single, 15);
            var singleHits = ListedWounds(lone);
            Check(singleHits.Count > 0 && singleHits.All(h => Cause(h) is WoundCause c && c.Attacker == "Beacon"
                && c.WeaponDef == Mortar.defName && c.blastWeapon && c.quality == -1
                && WithoutSentence(h, () => Tip(h, lone)).Contains(", with " + Mortar.label)),
                "a single restored blast keeps a visible shooter and mortar", Details(lone));

            Pawn seen = Strike(map, "Glass", MergedMortars(map, visible), 15);
            var hits = ListedWounds(seen);
            Check(hits.Count > 0 && hits.All(h => Cause(h) is WoundCause c && c.Attacker == "Beacon" && c.WeaponDef == Mortar.defName
                && c.blastWeapon && WithoutSentence(h, () => Tip(h, seen)).Contains(", with " + Mortar.label)),
                "a restored merged blast finds its visible shooter on the map", Details(seen));

            // Two distinct, visible turrets can merge without a common attacker. Their common gun remains public.
            IntVec3 cell = CombatCell(map);
            ThingDef launcher = ThingDef.Named("CE_GrenadeLauncher");
            Explosion Grenade(Thing by, QualityCategory quality)
            {
                Thing shot = Fired(map, ThingDef.Named("Bullet_40x46mmGrenade_EMP"), by, Rated(launcher, quality), cell);
                return CreatedBlasts(map, () => Hit(shot, null)).Single();
            }
            Thing turret = ThingMaker.MakeThing(ThingDef.Named("Turret_AutoChargeBlaster"));
            Explosion first = Grenade(turret, QualityCategory.Good);
            Explosion both = Grenade(ThingMaker.MakeThing(turret.def), QualityCategory.Good);
            Check(WasMerged(first), "blasts from two different turrets merged");
            DropBlast(first);
            ReloadBlast(both);
            Pawn shared = Strike(map, "Bridge", both, 22);
            var burns = ListedWounds(shared);
            Check(burns.Count > 0 && burns.All(h => Cause(h) is WoundCause c && c.Attacker == null && c.WeaponDef == launcher.defName
                && c.quality == (int)QualityCategory.Good && c.blastWeapon && !c.Unseen), "different visible shooters keep the shared weapon", Details(shared));

            // The same shooter fired the same kind of gun, but neither item's quality is common.
            foreach (bool reverse in new[] { false, true })
            foreach (bool reload in new[] { false, true })
            {
                cell = CombatCell(map);
                Explosion a = Grenade(visible, reverse ? QualityCategory.Legendary : QualityCategory.Good);
                Explosion b = Grenade(visible, reverse ? QualityCategory.Good : QualityCategory.Legendary);
                Check(WasMerged(a), "two EMP blasts from guns of different qualities merge");
                DropBlast(a);
                if (reload)
                {
                    ReloadBlast(b);
                }
                string name = (reverse ? "Amber" : "Copper") + (reload ? "Saved" : "Live");
                Pawn mixed = Strike(map, name, b, 22);
                var injuries = ListedWounds(mixed);
                Check(injuries.Count > 0 && injuries.All(h => Cause(h) is WoundCause c && c.Attacker == "Beacon"
                    && c.WeaponDef == launcher.defName && c.blastWeapon && c.quality == -1
                    && WithoutSentence(h, () => ModLines(Tip(h, mixed))) is string tip
                    && !tip.Contains("(good)") && !tip.Contains("(legendary)")),
                    name + " keeps the shared shooter and launcher without either quality", Details(mixed));
            }

            if (!ModsConfig.AnomalyActive)
            {
                return;
            }
            Pawn ghost = HiddenShooter(map, "Veil", zed.Faction);
            LocalShooterChecks(map, ghost, visible);
            Pawn unseen = Strike(map, "Mist", MergedMortars(map, ghost), 15);
            var wounds = ListedWounds(unseen);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Unseen && c.Attacker == null && c.WeaponDef == null
                && !Tip(h, unseen).Contains("Blast source:") && WithoutSentence(h, () => Tip(h, unseen)).Contains("Cause: an unseen attacker")),
                "a restored blast with a hidden shooter keeps them unseen", Details(unseen));
            LostBeforeMergeCheck(map, ghost, visible);
            ghost.DeSpawn();
            NoSharedWeapon(Strike(map, "Fog", MergedMortars(map, ghost), 15), "the hidden shooter is absent");
            // From someone in plain sight: a third shell of the ghost's own would keep the weapon out by itself.
            NoSharedWeapon(Strike(map, "ThirdShell", MergedMortars(map, ghost, third: visible), 15), "a visible shooter's shell joins those of the missing one");
            Find.WorldPawns.PassToWorld(ghost, PawnDiscardDecideMode.KeepForever);
        }
    }
}
