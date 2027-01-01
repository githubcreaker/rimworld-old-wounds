using System;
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
        // The loaded list of wound defs says which kinds get records. Deal the damage too, so that e.g. a
        // beanbag that stops naming its gun or a venomous bite that loses its attacker fails here.
        private void SpecialistChecks(Map map, Pawn vex)
        {
            Shoot("Bean", "Bullet_12Gauge_Beanbag", "Gun_PumpShotgun", "Leg", "BruiseBeanbag");
            Shoot("Bag", "Bullet_12Gauge_Beanbag", "Gun_PumpShotgun", "Skull", "CrackBeanbag");
            Shoot("Fletch", "Projectile_Arrow_Venom", "Bow_Recurve", "Leg", "VenomousArrow");
            Venom("Fang", "ToxicBite", "VenomousBite", "teeth");
            Venom("Talon", "ScratchToxic", "VenomousScratch", "claw");

            // The damage is available in CE alone. With a taser installed, check the round and gun as well.
            Pawn target = MakeColonist("Prong", map);
            target.TakeDamage(Plain(DefDatabase<DamageDef>.GetNamed("Taser"), 4, vex, PartNamed(target, "Leg")));
            var stabs = ListedWounds(target);
            Check(stabs.Any(h => h.def.defName == "TaserStab") && stabs.All(h => Cause(h) is WoundCause c && c.Attacker == "Vex"
                && c.WeaponDef == null && c.damageDef == "Taser" && c.Tick >= 0), "a taser stab with no gun supplied keeps Vex", Details(target));
            ThingDef taser = DefDatabase<ThingDef>.GetNamedSilentFail("VWE_Gun_Taser");
            if (taser != null)
            {
                Shoot("Volt", "Bullet_Taser", taser.defName, "Leg", "TaserStab");
            }

            void Shoot(string name, string projectile, string gun, string part, string wound)
            {
                Pawn victim = MakeColonist(name, map);
                Thing weapon = Rated(ThingDef.Named(gun), QualityCategory.Good);
                AimHit(victim, PartNamed(victim, part), () => PastArmor(victim, () =>
                    Hit(Fired(map, ThingDef.Named(projectile), vex, weapon, victim.Position), victim)));
                var wounds = ListedWounds(victim);
                Check(wounds.Any(h => h.def.defName == wound) && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                    && c.Tick >= 0 && c.Attacker == "Vex" && c.WeaponDef == gun && c.quality == (int)QualityCategory.Good
                    && WithoutSentence(h, () => Tip(h, victim)).Contains(", with " + weapon.def.label + " (good)")),
                    wound + " names Vex and the good " + weapon.def.label, Details(victim));
            }

            void Venom(string name, string damage, string wound, string tool)
            {
                Pawn victim = MakeColonist(name, map);
                DamageInfo hit = Plain(DefDatabase<DamageDef>.GetNamed(damage), 5, vex, PartNamed(victim, "Leg"), vex.def);
                hit.SetTool(new Tool { label = tool });
                victim.TakeDamage(hit);
                var wounds = ListedWounds(victim);
                Check(wounds.Any(h => h.def.defName == wound) && wounds.All(h => Cause(h) is WoundCause c && c.Tick >= 0
                    && c.Attacker == "Vex" && c.damageDef == damage && c.WeaponDef == null && c.bodyWeapon == tool),
                    wound + " names the attacker and the " + tool, Details(victim));
            }
        }

        private static string Details(Pawn pawn) => string.Join("; ", ListedWounds(pawn).Select(Describe));

        private void ShieldCheck(Map map)
        {
            IntVec3 at = CombatCell(map);
            Pawn defender = MakeColonist("Buckler", map, violent: true, position: at);
            Pawn victim = MakeColonist("Riposte", map, violent: true, position: at + IntVec3.North);
            defender.apparel.DestroyAll();
            defender.equipment.DestroyAllEquipment();
            victim.equipment.DestroyAllEquipment();
            var shield = (Apparel)ThingMaker.MakeThing(ThingDef.Named("CE_Apparel_MeleeShield"), ThingDefOf.Steel);
            shield.GetComp<CompQuality>().SetQuality(QualityCategory.Excellent, ArtGenerationContext.Colony);
            defender.apparel.Wear(shield);
            // Choose the attack, the parry and the riposte deterministically. Let CE deal the actual shield blow. The game's own
            // choice can be to kick sand or dirt, which can't be parried.
            Type melee = AccessTools.TypeByName("CombatExtended.Verb_MeleeAttackCE");
            Verb attack = victim.meleeVerbs.GetUpdatedAvailableVerbsList(terrainTools: false).Select(e => e.verb).First(melee.IsInstanceOfType);
            var parry = AccessTools.Method(melee, "DoParry");
            AimHit(victim, PartNamed(victim, "Leg"), () => PastArmor(victim, () =>
                parry.Invoke(attack, new object[] { defender, shield, true, true })));
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Buckler" && c.damageDef == "Blunt"
                && c.WeaponDef == shield.def.defName && c.quality == (int)QualityCategory.Excellent
                && Strip(CauseText.Description(c, null)).Contains(shield.def.label + " (excellent)")),
                "a riposte records the excellent shield the defender wore", Details(victim));
            Pawn other = MakeColonist("Parry", map);
            other.TakeDamage(Plain(DamageDefOf.Blunt, 3, defender, PartNamed(other, "Arm"), shield.def));
            Check(ListedWounds(other).Count > 0 && ListedWounds(other).All(h => Cause(h)?.quality == -1),
                "a later blow with only the shield type doesn't borrow the worn item's quality", Details(other));
        }

        private void PulserCheck(Map map)
        {
            ThingDef gun = ThingDef.Named("Gun_ChargeRifle_Unique");
            Pawn user = MakeColonist("Ampere", map, violent: true, position: CombatCell(map));
            Ability pulse = Arm(user, gun, DefDatabase<WeaponTraitDef>.GetNamed("EMPPulser"));
            Fire(pulse, "Watt", true);
            // Exactly the same ability def, on the same pawn holding the same rifle, from another source.
            Fire(new Ability(user, pulse.def), "Ohm", false);

            void Fire(Ability ability, string name, bool fromGun)
            {
                IntVec3 at = user.Position;
                Explosion blast = CreatedBlasts(map, () => ability.Activate(new LocalTargetInfo(user), LocalTargetInfo.Invalid)).Single();
                user.Position = CombatCell(map);
                user.Notify_Teleported();
                // The pulse skips its center. Apply just the victim's cell so the wave can't hit another test pawn.
                Pawn victim = MakeColonist(name, map, position: at + IntVec3.North * 2);
                PastArmor(victim, () => AccessTools.Method(typeof(Explosion), "AffectCell").Invoke(blast, new object[] { victim.Position }));
                DropBlast(blast);
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Ampere" && c.damageDef == "Electrical"
                    && c.Tick >= 0 && c.WeaponDef == (fromGun ? gun.defName : null) && c.quality == (fromGun ? (int)QualityCategory.Good : -1)
                    && c.blastWeapon == fromGun && WithoutSentence(h, () => Tip(h, victim)).Contains(gun.label + " (good)") == fromGun),
                    fromGun ? "an EMP pulser names its unique charge rifle and quality" : "a separate EMP ability doesn't name the rifle",
                    Details(victim));
            }
        }

        private static void FillMagazine(object magazine) =>
            AccessTools.Method(magazine.GetType(), "ResetAmmoCount").Invoke(magazine, new object[] { null });

        // Use the actual attachment, magazine and firing verb. Switch back before the round lands and
        // put a better rifle in the shooter's hands so that reading the current weapon would fail.
        private void UnderbarrelChecks(Map map)
        {
            Pawn user = MakeColonist("Breech", map, violent: true, position: CombatCell(map));
            Shoot("GrenadeLauncher", "Bullet_40x46mmGrenade_HE", "Bomb", "Lob");
            Shoot("IncendiaryLauncher", "Bullet_30x64mmFuel_Incendiary", "PrometheumFlame", "Stoker");

            void Shoot(string trait, string projectile, string damage, string name)
            {
                ThingWithComps gun = EquipWeapon(user, LauncherGun, DefDatabase<WeaponTraitDef>.GetNamed(trait));
                var barrel = gun.AllComps.Single(c => c.GetType().FullName == "CombatExtended.CompUnderBarrel");
                Type type = barrel.GetType();
                Verb verb = gun.GetComp<CompEquippable>().PrimaryVerb;
                ThingDef original = verb.verbProps.defaultProjectile;
                var before = Flying(map);
                try
                {
                    AccessTools.Method(type, "SwitchToUB").Invoke(barrel, null);
                    object magazine = AccessTools.Property(type, "CompAmmo").GetValue(barrel);
                    FillMagazine(magazine);
                    var target = new LocalTargetInfo(user.Position + IntVec3.East * 2);
                    AccessTools.Field(typeof(Verb), "currentTarget").SetValue(verb, target);
                    bool fired = (bool)AccessTools.Method(verb.GetType(), "TryCastShot").Invoke(verb, null);
                    var shots = Flying(map).Except(before).ToList();
                    if (!Check(fired && shots.Count == 1 && shots[0].def.defName == projectile
                        && AccessTools.Field(ProjectileCE, "equipment").GetValue(shots[0]) == gun,
                        trait + " fires its own round from the unique rifle", string.Join(", ", shots.Select(s => s.def.defName))))
                    {
                        return;
                    }
                    Thing shot = shots[0];
                    // CE spells the method this way.
                    AccessTools.Method(type, "SwithToB").Invoke(barrel, null);
                    Check(!(bool)AccessTools.Field(type, "usingUnderBarrel").GetValue(barrel)
                        && verb.verbProps.defaultProjectile == original && shot.Spawned, trait + " switches back to the rifle before impact");
                    user.equipment.Remove(gun);
                    user.equipment.AddEquipment(Rated(LauncherGun, QualityCategory.Legendary));
                    Over(shot, CombatCell(map));
                    Explosion blast = null;
                    var held = HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(shot, null)).Single());
                    if (trait == "GrenadeLauncher")
                    {
                        Pawn chip = MakeColonist("LobChip", map);
                        if (Check(HitWithFragment(map, held, chip), "the underbarrel grenade throws fragments"))
                        {
                            CheckHit(chip, "Fragment");
                        }
                    }
                    // The injury label can name the weapon already. A missing arm makes the tooltip
                    // show the saved quality even when the explosion supplied a weapon definition.
                    Pawn victim = Strike(map, name, blast, 50, (pawn, hit) =>
                        AimHit(pawn, PartNamed(pawn, "Arm"), () => PastArmor(pawn, hit)));
                    CheckHit(victim, damage);
                }
                finally { Clear(map, before); }
            }

            void CheckHit(Pawn victim, string damage)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                    && c.Attacker == "Breech" && c.WeaponDef == LauncherGun.defName && c.quality == (int)QualityCategory.Good
                    && c.blastWeapon && c.damageDef == damage && c.Tick >= 0)
                    && wounds.Any(h => (damage == "Fragment" || h is Hediff_MissingPart)
                        && WithoutSentence(h, () => Tip(h, victim)).Contains(LauncherGun.label + " (good)")),
                    damage + " from the attachment names Breech and the original good rifle",
                    string.Join("\n", wounds.Select(h => Describe(h) + "\n" + WithoutSentence(h, () => Tip(h, victim)))));
            }
        }

        // A stack can detonate directly, without firing a projectile. Keep the live explosion and
        // round-trip our fields, as for the other pending CE blasts in CombatExtendedReload.
        private void StoredAmmoChecks(Map map)
        {
            ThingDef def = ThingDef.Named("Ammo_30x29mmGrenade_HE");
            Rand.PushState(593482);
            try
            {
                foreach (string name in new[] { "Magazine", "Depot", "Mismatch" })
                {
                    Thing ammo = AmmoStack(map, def, CombatCell(map));
                    List<Explosion> blasts;
                    try { blasts = Detonated(map, ammo); }
                    finally { Remove(ammo); }
                    if (!Check(blasts.Count == 1 && blasts[0].instigator == ammo && blasts[0].weapon == null
                        && blasts[0].projectile == def, name + "'s stack detonates directly"))
                    {
                        blasts.ForEach(DropBlast);
                        continue;
                    }
                    Explosion blast = blasts.Single();
                    if (name != "Magazine")
                    {
                        ReloadBlast(blast);
                        blast.instigator = null;
                        if (name == "Mismatch")
                        {
                            blast.projectile = GrenadeRound;
                        }
                    }
                    Pawn victim = Strike(map, name, blast, 15);
                    var wounds = ListedWounds(victim);
                    bool Correct(Hediff wound)
                    {
                        WoundCause c = Cause(wound);
                        if (c == null || c.WeaponDef != null || c.Tick != Find.TickManager.TicksGame || c.damageDef != "Bomb")
                        {
                            return false;
                        }
                        return name == "Mismatch" ? c.Evidence == Evidence.Unrecorded && c.Exploded == null
                                && !WithoutSentence(wound, () => ModLines(Tip(wound, victim))).Contains(def.label)
                            : NamesAmmoOnce(wound, victim, def, attacker: name == "Magazine");
                    }
                    Check(wounds.Count > 0 && wounds.All(Correct), name + "'s direct detonation names only verified ammunition",
                        Details(victim) + "\n" + string.Join("\n", wounds.Select(w => Tip(w, victim))));
                }
            }
            finally { Rand.PopState(); }
        }

        private static Thing AmmoStack(Map map, ThingDef def, IntVec3 cell)
        {
            Thing ammo = GenSpawn.Spawn(ThingMaker.MakeThing(def), cell, map);
            ammo.HitPoints = 1;
            return ammo;
        }

        // Combat Extended leaves each detonation to chance, so keep trying. Only the blast matters here, not the fragments.
        private static List<Explosion> Detonated(Map map, Thing ammo)
        {
            var detonate = AccessTools.Method(ammo.GetType(), "TryDetonate");
            var blasts = new List<Explosion>();
            HoldingFragments(() =>
            {
                for (int i = 0; i < 24 && blasts.Count == 0; i++)
                {
                    blasts = CreatedBlasts(map, () => detonate.Invoke(ammo, new object[] { 1f }));
                }
            });
            return blasts;
        }

        /// <summary>The ammunition is either the attacker or what exploded, never both.</summary>
        private static bool NamesAmmoOnce(Hediff wound, Pawn victim, ThingDef def, bool attacker) => Cause(wound) is WoundCause c
            && c.Attacker == (attacker ? def.label : null) && c.Exploded == (attacker ? null : def.label)
            && CountOf(WithoutSentence(wound, () => ModLines(Tip(wound, victim))), def.label) == 1
            && Tip(wound, victim).Contains("Blast source: " + def.label) == !attacker;

        // Combat Extended merges blasts unless the player turns that off. A stack that detonates again before its first
        // blast lands is both what exploded and the attacker the two blasts share.
        private void MergedAmmoChecks(Map map)
        {
            ThingDef def = ThingDef.Named("Ammo_30x29mmGrenade_HE");
            Rand.PushState(593483);
            try
            {
                // One stack, then one restored and joined by a third blast, one destroyed before the save, and two stacks.
                foreach (string name in new[] { "Pallet", "Silo", "Bunker", "Annex" })
                {
                    IntVec3 cell = CombatCell(map);
                    Thing ammo = AmmoStack(map, def, cell);
                    Explosion Another(Explosion earlier)
                    {
                        Explosion blast = Detonated(map, ammo).SingleOrDefault();
                        bool merged = earlier != null && blast != null && WasMerged(earlier);
                        if (earlier != null)
                        {
                            DropBlast(earlier);
                        }
                        return Check(merged, name + "'s ammunition detonates again and the blasts merge") ? blast : null;
                    }
                    try
                    {
                        Explosion first = Detonated(map, ammo).SingleOrDefault();
                        if (name == "Annex")
                        {
                            Remove(ammo);
                            ammo = AmmoStack(map, def, cell);
                        }
                        Explosion both = Another(first);
                        if (name is "Bunker" or "Annex")
                        {
                            Remove(ammo);
                        }
                        if (both != null && (name is "Silo" or "Bunker"))
                        {
                            ReloadBlast(both);
                        }
                        if (name == "Silo")
                        {
                            both = Another(both);
                        }
                        if (both == null)
                        {
                            continue;
                        }
                        Pawn victim = StruckAlone(name, both);
                        NamedOnce(victim, name is "Pallet" or "Silo", name + "'s merged detonations name the ammunition once");
                    }
                    finally { Remove(ammo); }
                }

                // Here the blast reaches another stack just before the victim in the same cell. That stack detonates at once, and
                // the first blast merges into the new one while it is still dealing damage. It must keep its own source.
                bool tookOver = false;
                for (int i = 1; i <= 6 && !tookOver; i++)
                {
                    IntVec3 cell = CombatCell(map);
                    Thing ammo = AmmoStack(map, def, cell);
                    Explosion blast = Detonated(map, ammo).SingleOrDefault();
                    Remove(ammo);
                    if (!Check(blast != null, "the first stack detonates, attempt " + i))
                    {
                        continue;
                    }
                    ReloadBlast(blast);
                    blast.instigator = null;
                    ammo = AmmoStack(map, def, cell);
                    Pawn victim = StruckAlone("Cellar" + i, blast);
                    tookOver = WasMerged(blast);
                    Remove(ammo);
                    NamedOnce(victim, false, "Cellar" + i + "'s blast names its ammunition" + (tookOver ? " though another takes over" : ""));
                }
                Check(tookOver, "ammunition set off by a blast takes that blast over");
            }
            finally { Rand.PopState(); }

            // The stack can lie in the same cell and go off too. Leave out its fragments and the blast it starts.
            Pawn StruckAlone(string name, Explosion blast)
            {
                Pawn victim = null;
                HoldingFragments(() => CreatedBlasts(map, () => victim = Strike(map, name, blast, 15)).ForEach(DropBlast));
                return victim;
            }

            void NamedOnce(Pawn victim, bool attacker, string what)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.WeaponDef == null && c.damageDef == "Bomb"
                    && c.Tick == Find.TickManager.TicksGame && NamesAmmoOnce(h, victim, def, attacker)), what,
                    Details(victim) + "\n" + string.Join("\n", wounds.Select(w => Tip(w, victim))));
            }
        }

        private void CookOffChecks(Map map)
        {
            object settings = AccessTools.Field(AccessTools.TypeByName("CombatExtended.Controller"), "settings").GetValue(null);
            var field = AccessTools.Field(settings.GetType(), "realisticCookOff");
            object original = field.GetValue(settings);
            try
            {
                field.SetValue(settings, false);
                Cook("HE");
                Cook("HEDP");
            }
            finally { field.SetValue(settings, original); }

            void Cook(string kind)
            {
                Thing ammo = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDef.Named("Ammo_30x113mmBGrenade_" + kind)), CombatCell(map), map);
                var before = Flying(map);
                try
                {
                    AccessTools.Method(ammo.GetType(), "TryLaunchCookOffProjectile").Invoke(ammo, null);
                    Thing round = Flying(map).Except(before).Single();
                    Over(round, CombatCell(map));
                    Explosion blast = null;
                    var held = HoldingFragments(() => blast = CreatedBlasts(map, () => Hit(round, null)).Single());
                    Pawn chip = MakeColonist("Chip" + kind, map);
                    if (Check(HitWithFragment(map, held, chip), kind + " ammunition throws fragments"))
                    {
                        Once(chip, ammo.def, "Fragment");
                    }
                    Once(Strike(map, "Cook" + kind, blast, 22), ammo.def, "Bomb");
                }
                finally
                {
                    Clear(map, before);
                    Remove(ammo);
                }
            }

            void Once(Pawn victim, ThingDef ammo, string damage)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.damageDef == damage
                    && c.Attacker == ammo.label && c.WeaponDef == null && !c.blastWeapon && c.Exploded == null
                    && !Tip(h, victim).Contains("Blast source:") && CountOf(CauseText.Description(c, h), ammo.label) == 1
                    && WithoutSentence(h, () => Tip(h, victim)).Contains("Cause: " + CauseText.Description(c, h))),
                    damage + " damage from " + ammo.label + " names the ammunition once as the cause", Details(victim));
            }
        }
    }
}
