using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OldWounds;
using RimWorld;
using UnityEngine;
using Verse;

namespace OWTest
{
    /// <summary>
    /// Combat Extended, which fires its own bullets and makes its own explosions and fragments. Everything of it is found by
    /// name. Its other wounds go through the checks of the game's.
    /// </summary>
    public partial class OWTestComponent
    {
        private const string CombatExtendedId = "CETeam.CombatExtended";

        private static bool WithCombatExtended => ModLister.GetActiveModWithIdentifier(CombatExtendedId, ignorePostfix: true) != null;

        // Its methods that Old Wounds patches, as the developer summary names them.
        private static readonly string[] CombatExtendedPatched =
        {
            "Verb_MeleeAttackCE.DoParry", "CompAbilityEffect_ExplosionCE.Apply",
            "TravelingShell.LaunchProjectile", "ProjectileCE.ExposeData",
            "ProjectileCE.Impact", "ProjectileCE_CIWS.Impact", "ArmorUtilityCE.GetAfterArmorDamage", "GenStep_Attrition.Generate",
            "WorldObjectDamageWorker.DamagePawn", "WorldObjectDamageWorker.ProcessFragmentsComp", "HediffComp_Prometheum.CompPostTickInterval",
            "ExplosionCE.StartExplosionCE", "ExplosionCE.MergeWith", "BulletCE.Impact", "CompFragments.Throw", "CompFragments.FragRoutine", "ProjectileCE.Launch",
        };

        private static IEnumerable<string> ActiveCombatExtendedPatches =>
            CombatExtendedPatched.Where(m => ModsConfig.OdysseyActive || m != "CompAbilityEffect_ExplosionCE.Apply");

        private static readonly string[] CombatExtendedUses =
        {
            "a gunshot wound names the gun and not its bullet", "a blast's wounds name the trap or other thing that exploded",
            "a fragment's wound names what threw it",
        };

        private static List<IEnumerator> heldFragments;

        // After Old Wounds' own, so that what is held is what Combat Extended would run.
        private static void HoldFragments(ref IEnumerator __result)
        {
            heldFragments.Add(__result);
            __result = Enumerable.Empty<object>().GetEnumerator();
        }

        /// <summary>
        /// Runs an action with the fragments of anything that explodes in it held back, and returns them. Combat Extended
        /// throws them over the next frames, at whoever is near, the other checks' pawns among them.
        /// </summary>
        private static List<IEnumerator> HoldingFragments(Action action)
        {
            var held = new List<IEnumerator>();
            if (!WithCombatExtended)
            {
                action();
                return held;
            }
            var harmony = new Harmony("owtest.fragments");
            var routine = AccessTools.Method("CombatExtended.CompFragments:FragRoutine");
            var outer = heldFragments;
            heldFragments = held;
            try
            {
                harmony.Patch(routine, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(HoldFragments)) { priority = Priority.Last });
                action();
            }
            finally
            {
                harmony.Unpatch(routine, HarmonyPatchType.Postfix, harmony.Id);
                heldFragments = outer;
            }
            return held;
        }

        private static Type ProjectileCE => AccessTools.TypeByName("CombatExtended.ProjectileCE");

        private static void AimAtPart(Thing __instance, ref DamageInfo dinfo)
        {
            if (__instance == aimedVictim && dinfo.HitPart == null)
            {
                dinfo.SetHitPart(aimedPart);
                dinfo.SetAllowDamagePropagation(false);
            }
        }

        /// <summary>Runs an action with every hit on the pawn that names no part landing on this one, otherwise as it was.</summary>
        private static void AimHit(Pawn pawn, BodyPartRecord part, Action action)
        {
            var harmony = new Harmony("owtest.aim");
            var hit = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
            aimedVictim = pawn;
            aimedPart = part;
            try
            {
                harmony.Patch(hit, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(AimAtPart)) { priority = Priority.First });
                action();
            }
            finally
            {
                harmony.Unpatch(hit, HarmonyPatchType.Prefix, harmony.Id);
                aimedVictim = null;
                aimedPart = null;
            }
        }

        private static List<Thing> Flying(Map map) => map.listerThings.AllThings.Where(t => ProjectileCE.IsInstanceOfType(t)).ToList();

        /// <summary>One of its projectiles, launched as its verbs launch one, just before it hits.</summary>
        private static Thing Fired(Map map, ThingDef projectile, Thing by, Thing weapon, IntVec3 at, float height = 1f)
        {
            Thing shot = GenSpawn.Spawn(ThingMaker.MakeThing(projectile), at, map);
            AccessTools.Method(ProjectileCE, "Launch", new[] { typeof(Thing), typeof(Vector2), typeof(float), typeof(float), typeof(float), typeof(float), typeof(Thing), typeof(float) })
                .Invoke(shot, new object[] { by, new Vector2(at.x + 0.5f, at.z + 0.5f), 0f, 0f, height, projectile.projectile.speed, weapon, -1f });
            return shot;
        }

        private static void Hit(Thing shot, Pawn victim) =>
            AccessTools.Method(shot.GetType(), "Impact", new[] { typeof(Thing) }).Invoke(shot, new object[] { victim });

        /// <summary>Launches the first of the held fragments and lands one on the victim; the others never fly.</summary>
        private bool HitWithFragment(Map map, List<IEnumerator> held, Pawn victim)
        {
            var before = Flying(map);
            foreach (IEnumerator routine in held)
            {
                for (int step = 0; step < 10 && routine.MoveNext(); step++)
                {
                    Thing fragment = Flying(map).Except(before).FirstOrDefault(t => !t.Destroyed);
                    if (fragment != null)
                    {
                        PastArmor(victim, () => Hit(fragment, victim));
                        Clear(map, before);
                        return true;
                    }
                }
            }
            Clear(map, before);
            return false;
        }

        private static void Clear(Map map, List<Thing> keep)
        {
            foreach (Thing thing in Flying(map).Except(keep))
            {
                thing.Destroy();
            }
        }

        private static ThingWithComps Rated(ThingDef weapon, QualityCategory quality)
        {
            var made = (ThingWithComps)ThingMaker.MakeThing(weapon, GenStuff.DefaultStuffFor(weapon));
            made.TryGetComp<CompQuality>()?.SetQuality(quality, ArtGenerationContext.Colony);
            return made;
        }

        private static ThingDef FindProjectile(string name, Func<ThingDef, bool> fits) => DefDatabase<ThingDef>.GetNamedSilentFail(name) is ThingDef named && fits(named) ? named
            : DefDatabase<ThingDef>.AllDefs.Where(d => d.projectile != null && d.thingClass != null && ProjectileCE.IsAssignableFrom(d.thingClass) && fits(d))
                .OrderBy(d => d.defName, StringComparer.Ordinal).FirstOrDefault();

        // None for a bullet another mod left with the game's own properties.
        private static float Penetration(ThingDef bullet, string kind = "Sharp") =>
            AccessTools.Field(bullet.projectile.GetType(), "armorPenetration" + kind)?.GetValue(bullet.projectile) is float value ? value : 0f;

        private static bool HasCharge(ThingDef bullet) =>
            (AccessTools.Field(bullet.projectile.GetType(), "secondaryDamage")?.GetValue(bullet.projectile) as ICollection)?.Count > 0;

        private static CompProperties Charge(ThingDef shell) =>
            shell.comps?.FirstOrDefault(c => c.GetType().FullName == "CombatExtended.CompProperties_ExplosiveCE");

        private static bool IsBullet(ThingDef def) => AccessTools.TypeByName("CombatExtended.BulletCE").IsAssignableFrom(def.thingClass);

        private void CombatExtendedChecks(Map map, Pawn zed, Pawn vex, ThingDef rifle)
        {
            foreach (string method in ActiveCombatExtendedPatches)
            {
                string[] names = method.Split('.');
                Type type = AccessTools.TypeByName("CombatExtended." + names[0]);
                Check(AccessTools.GetDeclaredMethods(type).Any(m => m.Name == names[1] && Harmony.GetPatchInfo(m)?.Owners.Contains("githubcreaker.OldWounds") == true),
                    "Old Wounds patches Combat Extended's " + method);
            }

            // The gun is a legendary one, which Vex no longer holds: only the bullet knows it.
            ThingDef round = rifle.Verbs[0].defaultProjectile;
            if (!Check(round != null && IsBullet(round), "Combat Extended's " + rifle.label + " fires its own bullets", round?.defName))
            {
                return;
            }
            ThingWithComps gun = Rated(rifle, QualityCategory.Legendary);
            string named = rifle.label + " (" + Strip(QualityCategory.Legendary.GetLabel()) + ")";
            Pawn ballard = MakeColonist("Ballard", map);
            PastArmor(ballard, () => Hit(Fired(map, round, vex, gun, ballard.Position), ballard));
            OfRifle(ballard, "a bullet's wound");
            string quality = QualityCategory.Legendary.GetLabel();
            var shots = ListedWounds(ballard);
            Check(shots.Count > 0 && shots.All(h => WithoutSentence(h, () => h.GetTooltip(ballard, false)).Contains(rifle.label + " (" + quality + ")")),
                "the bullet's tooltip uses the current rifle name and keeps the quality label's color", rifle.label + " / " + quality);

            // A round with a charge of its own deals that damage inside the bullet's hit.
            ThingDef charged = FindProjectile("Bullet_556x45mmNATO_HE", d => IsBullet(d) && HasCharge(d));
            if (Check(charged != null, "Combat Extended has a round with a charge of its own"))
            {
                Pawn hollis = MakeColonist("Hollis", map);
                AimHit(hollis, PartNamed(hollis, "Leg"), () => PastArmor(hollis, () => Hit(Fired(map, charged, vex, gun, hollis.Position), hollis)));
                OfRifle(hollis, "a wound of a round with a charge");
                Check(ListedWounds(hollis).Select(h => Cause(h)?.damageDef).Distinct().Count() > 1, "and the charge wounds beside the bullet",
                    string.Join("; ", ListedWounds(hollis).Select(Describe)));
            }

            ExtraRoundCheck(map, rifle);
            ArmorBlowCheck(map, zed, vex, gun, OfRifle);
            ExplosiveFragmentChecks(map, vex);
            BombletChecks(map, zed, vex);
            FragmentChecks(map, zed, vex);
            ShellChecks(map, zed, vex, gun, named);

            FlameCheck(map, rifle);
            RocketWallCheck(map, vex);
            EmpBlastChecks(map, zed, vex);
            IncomingShellChecks(map, vex);
            InterceptionCheck(map, destroy: false);
            InterceptionCheck(map, destroy: true);
            EarlierShellingCheck(map, vex, gun);
            PrometheumCheck(map);
            SpecialistChecks(map, vex);
            ShieldCheck(map);
            WithExplosionMerging(false, () =>
            {
                CookOffChecks(map);
                StoredAmmoChecks(map);
                if (ModsConfig.OdysseyActive)
                {
                    PulserCheck(map);
                    UnderbarrelChecks(map);
                }
            });
            WithExplosionMerging(true, () =>
            {
                MergedAmmoChecks(map);
                SharedShooterChecks(map, zed);
            });

            // Ammunition in a fire shoots by itself: the ammunition did it, with no gun.
            Thing ammo = ThingMaker.MakeThing(DefDatabase<ThingDef>.AllDefs.First(d => d.thingClass?.FullName == "CombatExtended.AmmoThing"));
            Pawn cooper = MakeColonist("Cooper", map);
            PastArmor(cooper, () => Hit(Fired(map, round, ammo, ammo, cooper.Position), cooper));
            Check(ListedWounds(cooper).Count > 0 && ListedWounds(cooper).All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                && c.Attacker == ammo.def.label && c.WeaponDef == null), "ammunition that goes off by itself is named, and no gun", string.Join("; ", ListedWounds(cooper).Select(Describe)));
            Check(ActionContexts.Depth == 0 && AccessTools.Field(typeof(CombatExtended), "current").GetValue(null) == null && CombatExtended.thrower == null
                && CombatExtended.impacting == null && CombatExtended.ArmorPatient == null && CombatExtended.replay == null
                && CombatExtended.shellHit.patient == null && !CombatExtended.replayFragments && CombatExtended.arriving.map == null
                && CombatExtended.riposte.shield == null,
                "no bullet's or explosion's frame is left open");

            void OfRifle(Pawn victim, string what)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Vex" && c.WeaponDef == rifle.defName
                    && c.quality == (int)QualityCategory.Legendary && !c.blastWeapon && c.Exploded == null),
                    what + " records Vex and the legendary " + rifle.label + ", not the bullet", string.Join("; ", wounds.Select(Describe)));
                Check(wounds.All(h => WithoutSentence(h, () => Tip(h, victim)) is string alone && CountOf(alone, "Cause: Vex (") == 1 && alone.Contains(", with " + named)
                    && !alone.Contains("Blast source:")), "without the sentence, the cause line of " + what + " names the gun",
                    string.Join("\n", wounds.Select(h => WithoutSentence(h, () => Tip(h, victim)))));
                if (wounds.Count > 0)
                {
                    Sample("Combat Extended, " + what, Tip(wounds[0], victim));
                }
            }
        }

        /// <summary>
        /// Armor that takes part of a hit leaves the wound and a bruise beside it: both are the hit's, whether it reaches an
        /// inside part, whose bruise lands on the part around it, or is a blast's.
        /// </summary>
        private void ArmorBlowCheck(Map map, Pawn zed, Pawn vex, Thing gun, Action<Pawn, string> ofRifle)
        {
            ThingDef vest = ThingDef.Named("Apparel_FlakVest");
            BodyPartRecord Dress(Pawn pawn, ThingDef worn = null)
            {
                pawn.apparel.DestroyAll();
                pawn.apparel.Wear((Apparel)Rated(worn ?? vest, QualityCategory.Normal));
                return pawn.RaceProps.body.corePart;
            }
            bool Bruised(Pawn pawn) => ListedWounds(pawn).Any(h => Cause(h)?.damageDef == "Blunt") && ListedWounds(pawn).Any(h => Cause(h)?.damageDef != "Blunt");
            string All(Pawn pawn) => string.Join("; ", ListedWounds(pawn).Select(Describe));

            Pawn mail = MakeColonist("Mail", map);
            BodyPartRecord torso = Dress(mail);
            float rating = mail.apparel.WornApparel[0].GetStatValue(StatDefOf.ArmorRating_Sharp);
            float blunt = mail.apparel.WornApparel[0].GetStatValue(StatDefOf.ArmorRating_Blunt);
            // The weakest that goes through with enough of a blow for the vest to let some of that through too.
            ThingDef piercing = DefDatabase<ThingDef>.AllDefs.Where(d => d.projectile != null && d.thingClass != null && IsBullet(d) && d.projectile.damageDef == DamageDefOf.Bullet
                && !HasCharge(d) && Penetration(d) > 1.5f * rating && Penetration(d, "Blunt") * Mathf.Pow(rating / Penetration(d), 2f) > 2f * blunt)
                .OrderBy(d => Penetration(d, "Blunt")).ThenBy(d => d.defName, StringComparer.Ordinal).FirstOrDefault();
            if (Check(rating > 0 && piercing != null, "a bullet can pierce a flak vest", "ratings " + rating + " and " + blunt))
            {
                AimHit(mail, torso, () => Hit(Fired(map, piercing, vex, gun, mail.Position), mail));
                Check(Bruised(mail), "the vest takes part of a bullet, which leaves a bruise too", piercing.defName + ": " + All(mail));
                ofRifle(mail, "a wound and a bruise of a bullet through a vest");

                Pawn baldric = MakeColonist("Baldric", map);
                torso = Dress(baldric);
                BodyPartRecord stomach = PartNamed(baldric, "Stomach");
                AimHit(baldric, stomach, () => Hit(Fired(map, piercing, vex, gun, baldric.Position), baldric));
                Check(stomach.depth == BodyPartDepth.Inside && ListedWounds(baldric).Any(h => h.Part == stomach && Cause(h)?.damageDef != "Blunt")
                    && ListedWounds(baldric).Any(h => h.Part == torso && Cause(h)?.damageDef == "Blunt"), "a bullet in the stomach leaves its bruise on the torso", All(baldric));
                ofRifle(baldric, "a wound in the stomach and its bruise on the torso");
            }

            // Fire arrows and bolts make the only sharp blasts. A trap's is blunt.
            ThingDef arrow = ThingDef.Named("Projectile_Arrow_Flame");
            Thing bow = Rated(ThingDef.Named("Bow_Short"), QualityCategory.Excellent);
            Thing flaming = Fired(map, arrow, vex, bow, CombatCell(map));
            List<Explosion> blasts = null;
            WithExplosionMerging(false, () => blasts = CreatedBlasts(map, () => Hit(flaming, null)));
            if (Check(blasts.Count == 1 && blasts[0].damType.armorCategory == DamageArmorCategoryDefOf.Sharp, "a fire arrow goes off in a sharp blast",
                string.Join(", ", blasts.Select(b => b.damType))))
            {
                Pawn tunic = MakeColonist("Tunic", map, position: blasts[0].Position);
                torso = Dress(tunic, ThingDef.Named("Apparel_Jacket"));
                AdvanceBlast(blasts[0], tunic, (pawn, blow) => AimHit(pawn, torso, blow));
                Check(Bruised(tunic), "a jacket takes part of the blast, which leaves a bruise too", All(tunic));
                Check(ListedWounds(tunic).All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Vex" && c.WeaponDef == bow.def.defName
                    && c.quality == (int)QualityCategory.Excellent && c.blastWeapon), "a fire arrow's wound and the bruise beside it both record Vex's excellent bow", All(tunic));
            }

            Pawn cuir = MakeColonist("Cuir", map);
            torso = Dress(cuir);
            ThingDef blade = ThingDef.Named("MeleeWeapon_Gladius");
            var cut = new DamageInfo(DamageDefOf.Cut, 12f, 2f * rating, -1f, zed, torso, blade, weaponQuality: QualityCategory.Excellent);
            cut.SetAllowDamagePropagation(false);
            cuir.TakeDamage(cut);
            Check(Bruised(cuir) && ListedWounds(cuir).All(h => Cause(h) is WoundCause c && c.Attacker == "Zed" && c.WeaponDef == blade.defName
                && c.quality == (int)QualityCategory.Excellent && c.Merges == 0), "a cut through a vest and the bruise beside it both record Zed's blade", All(cuir));

            SeparateBlowChecks(map, zed, vex, blade);
        }

        // Weapon traits can put a second hit on the projectile, credited to the gun instead of the bullet.
        // Use the same list on a real round. The shooter has a better rifle by the time it lands.
        private void ExtraRoundCheck(Map map, ThingDef rifle)
        {
            Pawn shooter = MakeColonist("VolleyFire", map, violent: true);
            Pawn victim = MakeColonist("Matchwood", map);
            ThingWithComps gun = Rated(rifle, QualityCategory.Good);
            shooter.equipment.DestroyAllEquipment();
            shooter.equipment.AddEquipment(gun);
            Thing shot = Fired(map, rifle.Verbs[0].defaultProjectile, shooter, gun, victim.Position);
            var extra = (List<ExtraDamage>)AccessTools.Field(ProjectileCE, "extraDamages").GetValue(shot);
            extra.Add(new ExtraDamage { def = DamageDefOf.Burn, amount = 4f, chance = 1f });
            shooter.equipment.Remove(gun);
            shooter.equipment.AddEquipment(Rated(rifle, QualityCategory.Legendary));
            // Another mod deals damage with the new rifle to someone else during the original hit.
            // Both burns name the same shooter and weapon definition.
            Pawn other = MakeColonist("Firewood", map);
            WithSeparateBurn(victim, other, shooter, rifle, QualityCategory.Legendary, () =>
                AimHit(victim, victim.RaceProps.body.corePart, () => PastArmor(victim, () => Hit(shot, victim))));
            var wounds = ListedWounds(victim);
            Check(wounds.Any(h => Cause(h)?.damageDef == "Bullet") && wounds.Any(h => Cause(h)?.damageDef == DamageDefOf.Burn.defName)
                && wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "VolleyFire" && c.WeaponDef == rifle.defName
                    && c.quality == (int)QualityCategory.Good && !c.blastWeapon),
                "a bullet and the extra burn from its weapon keep the original rifle's quality through a swap", Details(victim));
        }

        private void WithSeparateBurn(Pawn victim, Pawn other, Thing shooter, ThingDef weapon, QualityCategory? quality, Action impact)
        {
            // The rifle has a grade. The CIWS round has none and must not be replaced by the turret's gun.
            var harmony = new Harmony("owtest.separatehit");
            var method = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
            try
            {
                duringBullet = (victim, () =>
                {
                    var burn = new DamageInfo(DamageDefOf.Burn, 4f, 100f, 43f, shooter, PartNamed(other, "Arm"), weapon,
                        weaponQuality: quality ?? QualityCategory.Normal);
                    burn.SetIgnoreArmor(true);
                    burn.SetAllowDamagePropagation(false);
                    other.TakeDamage(burn);
                });
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(SeparateBurn)));
                impact();
            }
            finally
            {
                duringBullet = default;
                harmony.Unpatch(method, HarmonyPatchType.Postfix, harmony.Id);
            }
            var separate = ListedWounds(other);
            string by = shooter is Pawn pawn ? pawn.LabelShort : shooter.def.label;
            Check(separate.Count > 0 && separate.All(h => Cause(h) is WoundCause c && c.Attacker == by
                && c.damageDef == DamageDefOf.Burn.defName && c.WeaponDef == weapon.defName && c.quality == ((int?)quality ?? -1)),
                other.LabelShort + "'s separate burn during the hit keeps " + (quality.HasValue ? "its legendary rifle" : "the round alone"), Details(other));
        }

        private static (Pawn victim, Action burn) duringBullet;

        private static void SeparateBurn(Thing __instance)
        {
            if (__instance == duringBullet.victim)
            {
                Action burn = duringBullet.burn;
                duringBullet = default;
                burn();
            }
        }

        private static Action duringArmor;

        private static void AddBlow()
        {
            Action hit = duringArmor;
            duringArmor = null;
            hit?.Invoke();
        }

        // Simulate another mod dealing a separate blow while CE still has the cut's armor check open.
        private void SeparateBlowChecks(Map map, Pawn zed, Pawn vex, ThingDef blade)
        {
            var harmony = new Harmony("owtest.armor");
            var method = AccessTools.Method("CombatExtended.ArmorUtilityCE:GetAfterArmorDamage");
            try
            {
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(AddBlow)));
                Blow("Lacey", vex, "Torso", 45f);
                Blow("Linen", zed, "Leg", 45f);
                Blow("Buckram", zed, "Torso", 90f);
                Blow("Serge", zed, "Torso", 45f, ignoreArmor: true);
            }
            finally
            {
                harmony.Unpatch(method, HarmonyPatchType.Postfix, harmony.Id);
                duringArmor = null;
            }

            void Blow(string name, Pawn by, string part, float angle, bool ignoreArmor = false)
            {
                Pawn victim = MakeColonist(name, map);
                victim.apparel.DestroyAll();
                BodyPartRecord torso = victim.RaceProps.body.corePart;
                BodyPartRecord target = PartNamed(victim, part);
                bool inside = false;
                duringArmor = () =>
                {
                    inside = CombatExtended.ArmorPatient == victim && CombatExtended.armor.part == torso;
                    var punch = new DamageInfo(DamageDefOf.Blunt, 4f, 30f, angle, by, target);
                    punch.SetIgnoreArmor(ignoreArmor);
                    punch.SetAllowDamagePropagation(false);
                    victim.TakeDamage(punch);
                };
                var cut = new DamageInfo(DamageDefOf.Cut, 4f, 30f, 45f, zed, torso, blade, weaponQuality: QualityCategory.Excellent);
                cut.SetAllowDamagePropagation(false);
                victim.TakeDamage(cut);
                var wounds = ListedWounds(victim);
                var blows = wounds.Where(h => Cause(h)?.damageDef == "Blunt").ToList();
                Check(inside && wounds.Any(h => Cause(h)?.WeaponDef == blade.defName)
                    && blows.Any(h => h.Part == target) && blows.All(h => Cause(h) is WoundCause c
                        && c.Attacker == by.LabelShort && c.WeaponDef == null && c.quality == -1),
                    "a separate blow to " + name + " during the armor check keeps its attacker without the sword", Details(victim));
            }
        }

        private void FragmentChecks(Map map, Pawn zed, Pawn vex)
        {
            string trap = ThingDef.Named("TrapIED_HighExplosive").label;
            IntVec3 cell = CombatCell(map);

            Pawn briar = MakeColonist("Gravel", map);
            var held = HoldingFragments(() => DropBlast(SetOffTrap(map, cell, "TrapIED_HighExplosive", Faction.OfPlayer, zed)));
            if (Check(HitWithFragment(map, held, briar), "Combat Extended's IED trap throws fragments, one of which hits Gravel", held.Count + " kinds"))
            {
                CheckFragment(briar, "Zed", trap, null, trap);
            }

            NestedLaunchCheck(map, cell, zed, vex, p => CheckFragment(p, "Zed", trap, null, trap));

            // An enemy's trap is itself to blame, which says it all.
            Pawn dray = MakeColonist("Shingle", map);
            held = HoldingFragments(() => DropBlast(SetOffTrap(map, cell, "TrapIED_HighExplosive", zed.Faction, dray)));
            if (Check(HitWithFragment(map, held, dray), "an enemy's trap throws fragments too"))
            {
                CheckFragment(dray, trap, null, null, null);
            }

            // A grenade's, by who threw it.
            ThingDef grenades = ThingDef.Named("Weapon_GrenadeFrag");
            Pawn tatter = MakeColonist("Tatter", map);
            Thing thrown = Fired(map, grenades.Verbs[0].defaultProjectile, vex, Rated(grenades, QualityCategory.Normal), cell);
            List<Explosion> blasts = null;
            held = HoldingFragments(() => blasts = CreatedBlasts(map, () =>
            {
                Hit(thrown, null);
                for (int i = 0; i < 1000 && !thrown.Destroyed; i++)
                {
                    thrown.DoTick();
                }
            }));
            blasts.ForEach(DropBlast);
            if (Check(HitWithFragment(map, held, tatter), "a frag grenade throws fragments", held.Count + " kinds, " + blasts.Count + " blasts"))
            {
                CheckFragment(tatter, "Vex", null, grenades.defName, grenades.label);
            }

            MixedBlastChecks(map, zed);

            void CheckFragment(Pawn victim, string attacker, string exploded, string weapon, string line)
            {
                var wounds = ListedWounds(victim);
                Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == attacker && c.Exploded == exploded
                    && c.WeaponDef == weapon && c.blastWeapon == (weapon != null)),
                    "the fragment's wound on " + victim.LabelShort + " records " + attacker + (line != null ? " and the " + line : ""), string.Join("; ", wounds.Select(Describe)));
                Check(wounds.All(h => Tip(h, victim) is string tip && CountOf(tip, "Blast source:") == (line != null && !h.combatLogText.NullOrEmpty() ? 1 : 0)
                    && (line == null || h.combatLogText.NullOrEmpty() || tip.Contains("Blast source: " + line + "\n"))
                    && WithoutSentence(h, () => Tip(h, victim)) is string alone && !alone.Contains("Blast source:") && CountOf(alone, "Cause:") == 1 && (line == null || alone.Contains(line))),
                    "its tooltip " + (line != null ? "names the " + line : "adds no source"), string.Join("\n", wounds.Select(h => Tip(h, victim))));
                if (wounds.Count > 0 && line != null)
                {
                    Sample("Combat Extended, a fragment of the " + line, Tip(wounds[0], victim));
                }
            }
        }

        private static void DropBlast(Explosion blast)
        {
            if (!blast.Destroyed)
            {
                blast.Destroy();
            }
        }

        /// <summary>
        /// The game's weapons with a burner fire a round of Combat Extended's instead, whose fire names the shooter and the
        /// weapon by itself.
        /// </summary>
        private void FlameCheck(Map map, ThingDef rifle)
        {
            Pawn user = MakeColonist("Pyre", map, violent: true);
            ThingDef held = ModsConfig.AnomalyActive ? ThingDef.Named("Gun_HellcatRifle") : rifle;
            user.equipment.DestroyAllEquipment();
            ThingWithComps weapon = Rated(held, QualityCategory.Good);
            user.equipment.AddEquipment(weapon);
            IntVec3 cell = CombatCell(map);
            Thing fired = Fired(map, ThingDef.Named("Bullet_Flamethrower_Prometheum"), user, weapon, cell);
            List<Explosion> blasts = CreatedBlasts(map, () => Hit(fired, null));
            if (Check(blasts.Count == 1, "a flamethrower's round makes one blast", blasts.Count.ToString()))
            {
                Pawn burned = Strike(map, "Scorch", blasts[0]);
                Check(ListedWounds(burned).Count > 0 && ListedWounds(burned).All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed && c.Attacker == "Pyre"
                    && c.WeaponDef == held.defName && c.quality == (int)QualityCategory.Good), "the burn of a flamethrower's round records Pyre and the " + held.label,
                    string.Join("; ", ListedWounds(burned).Select(Describe)));
            }
            blasts.ForEach(DropBlast);
            PutOutFires(map);

            foreach (string name in new[] { "Swapped", "Dropped", "Changed" })
            {
                cell = CombatCell(map);
                Thing shot = Fired(map, ThingDef.Named("Bullet_Flamethrower_Prometheum"), user, weapon, cell);
                user.equipment.Remove(weapon);
                ThingWithComps replacement = name == "Dropped" ? null : Rated(name == "Swapped" ? held : ThingDef.Named("Gun_Revolver"), QualityCategory.Legendary);
                if (replacement != null)
                {
                    user.equipment.AddEquipment(replacement);
                }
                Explosion blast = CreatedBlasts(map, () => Hit(shot, null)).Single();
                Pawn victim = MakeColonist(name, map, position: blast.Position);
                blast.damAmount = 50;
                AimHit(victim, PartNamed(victim, "Arm"), () => AdvanceBlast(blast, victim));
                var wounds = ListedWounds(victim);
                Check(wounds.All(h => Cause(h) is WoundCause c && c.Attacker == "Pyre" && c.WeaponDef == held.defName && c.quality == (int)QualityCategory.Good)
                    && wounds.Any(h => h is Hediff_MissingPart && WithoutSentence(h, () => Tip(h, victim)).Contains(held.label + " (good)")),
                    name + " keeps the quality of the gun that fired before the change", string.Join("; ", wounds.Select(Describe)));
                if (replacement != null)
                {
                    user.equipment.Remove(replacement);
                }
                user.equipment.AddEquipment(weapon);
            }
        }

        // Both fuel on the ground (as it spawns on load) and a soaked pawn can start a new fire.
        // Include fuel from the other scenarios' explosions, not just the flamethrower.
        private void ClearIncendiaries(Map map, string when)
        {
            var fuel = AccessTools.TypeByName("CombatExtended.IncendiaryFuel");
            var soaked = HediffDef.Named("PrometheumSoaked");
            foreach (Thing spill in map.listerThings.AllThings.Where(fuel.IsInstanceOfType).ToList())
            {
                spill.Destroy();
            }
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                foreach (Hediff coating in pawn.health.hediffSet.hediffs.Where(h => h.def == soaked).ToList())
                {
                    pawn.health.RemoveHediff(coating);
                }
            }
            Check(!map.listerThings.AllThings.Any(fuel.IsInstanceOfType) && !map.mapPawns.AllPawnsSpawned.Any(p => p.health.hediffSet.HasHediff(soaked)),
                "no spilled fuel or soaked pawn can reignite " + when);
        }

        /// <summary>A shell with a charge blames itself for its blast and fragments. Whoever fired it did it, with that weapon.</summary>
        private void ShellChecks(Map map, Pawn zed, Pawn vex, Thing gun, string named)
        {
            ThingDef shell = FindProjectile("Bullet_RPG7Grenade_HEAT", d => d.projectile.explosionDelay == 0 && Charge(d) is CompProperties charge
                && AccessTools.Field(charge.GetType(), "explosiveDamageType").GetValue(charge) == DamageDefOf.Bomb && (float)AccessTools.Field(charge.GetType(), "explosiveRadius").GetValue(charge) > 0);
            if (!Check(shell != null, "Combat Extended has a shell with a charge"))
            {
                return;
            }
            IntVec3 cell = CombatCell(map);
            Thing fired = Fired(map, shell, vex, gun, cell);
            List<Explosion> blasts = null;
            var held = HoldingFragments(() => blasts = CreatedBlasts(map, () => Hit(fired, null)));
            Explosion own = blasts.FirstOrDefault(b => b.instigator == fired);
            if (Check(own != null && fired.Destroyed, "the shell's charge blames the shell, " + shell.label, string.Join(", ", blasts.Select(b => b.instigator))))
            {
                OfShooter(Strike(map, "Crater", own), "blast");
            }
            blasts.ForEach(DropBlast);
            Pawn fragmentVictim = MakeColonist("Sherd", map);
            if (Check(HitWithFragment(map, held, fragmentVictim), "the shell throws fragments"))
            {
                OfShooter(fragmentVictim, "fragment");
            }

            WithExplosionMerging(true, () =>
            {
                IntVec3 at = CombatCell(map);
                var charges = new List<Explosion>();
                HoldingFragments(() =>
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Thing round = Fired(map, shell, vex, gun, at);
                        charges.AddRange(CreatedBlasts(map, () => Hit(round, null)));
                    }
                });
                if (Check(charges.Count == 2 && (bool)AccessTools.Field(charges[0].GetType(), "toBeMerged").GetValue(charges[0]),
                    "the charges of two separate shells merge", charges.Count.ToString()))
                {
                    OfShooter(Strike(map, "Shale", charges[1]), "merged charge");
                }
                charges.ForEach(DropBlast);
            });

            void OfShooter(Pawn victim, string what) => Check(ListedWounds(victim).Count > 0 && ListedWounds(victim).All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                && c.Attacker == "Vex" && c.WeaponDef == gun.def.defName && c.quality == (int)QualityCategory.Legendary && c.blastWeapon && c.Exploded == null
                && WithoutSentence(h, () => Tip(h, victim)).Contains(", with " + named)), "the shell's " + what + " records Vex, who fired it, and the weapon",
                string.Join("\n", ListedWounds(victim).Select(h => Describe(h) + "\n" + Tip(h, victim))));
        }
    }
}
