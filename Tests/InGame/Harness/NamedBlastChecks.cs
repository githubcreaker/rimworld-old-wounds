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
        // What each victim's wounds must say, checked as they are made and again after the reload: who the game blames,
        // what exploded, the weapon and its quality, and the "Blast source" line, if any.
        private static IEnumerable<(string victim, string attacker, string exploded, string weapon, int quality, string line)> NamedBlasts()
        {
            string trap = ThingDef.Named("TrapIED_HighExplosive").label;
            string turret = GenLabel.ThingLabel(MiniTurret, ThingDefOf.Steel);
            yield return ("Talus", "Zed", trap, null, -1, trap);
            yield return ("Napalm", "Zed", "chemfuel", null, -1, "chemfuel");
            if (MiniTurret.HasComp(typeof(CompExplosive)))
            {
                yield return ("Rivet", "Zed", turret, null, -1, turret);
            }
            yield return ("Snare", trap, null, null, -1, null);
            foreach (ThingDef gun in Burners())
            {
                // The incinerator has no quality.
                bool rated = gun.HasComp<CompQuality>();
                yield return (gun.defName, "Dray", null, gun.defName, rated ? (int)QualityCategory.Good : -1, gun.label + (rated ? " (good)" : ""));
            }
            if (TraitGun() is ThingDef custom)
            {
                yield return ("Fusil", "Dray", null, custom.defName, (int)QualityCategory.Good, custom.label + " (good)");
            }
            foreach (var (victim, _) in Launchers())
            {
                yield return (victim, "Dray", null, LauncherGun.defName, (int)QualityCategory.Good, LauncherGun.label + " (good)");
            }
            if (Launchers().Count > 0)
            {
                yield return ("Pitch", "Dray", null, null, -1, null);
            }
            if (ModsConfig.BiotechActive)
            {
                yield return ("Bile", "Dray", null, null, -1, null);
                if (!WithCombatExtended)
                {
                    yield return ("Slag", "scorcher", null, "Gun_MiniFlameblaster", -1, "mini-flameblaster");
                }
            }
        }

        private static ThingDef MiniTurret => ThingDef.Named("Turret_MiniTurret");

        /// <summary>
        /// The game's weapons that spray fire through an ability: Anomaly's two, and Odyssey's unique hellcat rifle. None with
        /// Combat Extended, which gives them a flamethrower's rounds (<see cref="FlameCheck"/>).
        /// </summary>
        private static List<ThingDef> Burners() => DefDatabase<ThingDef>.AllDefs.Where(d => d.modContentPack?.IsOfficialMod == true && d.comps != null && d.comps
            .OfType<CompProperties_EquippableAbility>().Any(c => c.abilityDef?.comps?.Any(e => e is CompProperties_AbilityFireSpew) == true)).ToList();

        /// <summary>A unique weapon with no burner of its own, which a trait that needs Anomaly too can give one.</summary>
        private static ThingDef TraitGun() =>
            ModsConfig.OdysseyActive && ModsConfig.AnomalyActive && !WithCombatExtended ? ThingDef.Named("Gun_AssaultRifle_Unique") : null;

        /// <summary>
        /// Blasts whose damage names who set them off or fired them, and not the trap, the explosive or the weapon.
        /// </summary>
        private void NamedBlastChecks(Map map, Pawn attacker, Func<IntVec3> clearArea)
        {
            Strike(map, "Talus", SetOffTrap(map, clearArea(), "TrapIED_HighExplosive", Faction.OfPlayer, attacker));
            Strike(map, "Napalm", SetOffByDamage(map, clearArea(), ThingDefOf.Chemfuel, null, attacker));
            // With Combat Extended it doesn't explode.
            if (Check(MiniTurret.HasComp(typeof(CompExplosive)) != WithCombatExtended, "a mini-turret explodes, but not with Combat Extended")
                && !WithCombatExtended)
            {
                Strike(map, "Rivet", SetOffByDamage(map, clearArea(), MiniTurret, ThingDefOf.Steel, attacker));
            }

            // The game blames an enemy's trap itself, not the colonist who sets it off: nothing to add.
            Pawn user = MakeColonist("Dray", map, violent: true);
            Strike(map, "Snare", SetOffTrap(map, clearArea(), "TrapIED_HighExplosive", attacker.Faction, user));

            List<ThingDef> burners = Burners();
            // Without Anomaly another mod can still give one of the game's weapons a burner.
            if (WithCombatExtended)
            {
                Check(burners.Count == 0, "with Combat Extended none of the game's weapons has a burner", string.Join(", ", burners.Select(b => b.defName)));
            }
            else if (ModsConfig.AnomalyActive)
            {
                Check(burners.Any(b => b.defName == "Gun_HellcatRifle") && burners.Any(b => b.defName == "Gun_Incinerator"),
                    "the game's weapons with a burner are found", string.Join(", ", burners.Select(b => b.defName)));
            }
            foreach (ThingDef gun in burners)
            {
                Strike(map, gun.defName, Spray(map, clearArea(), user, Arm(user, gun)));
            }
            if (TraitGun() is ThingDef custom)
            {
                Strike(map, "Fusil", Spray(map, clearArea(), user, Arm(user, custom, DefDatabase<WeaponTraitDef>.GetNamed("BioferriteBurner"))));
            }
            if (ModsConfig.BiotechActive)
            {
                // Fire from the pawn's own mouth, with a burner in hand where there is one.
                AbilityDef spew = DefDatabase<AbilityDef>.GetNamed("FireSpew");
                user.abilities.GainAbility(spew);
                Strike(map, "Bile", Spray(map, clearArea(), user, user.abilities.GetAbility(spew)));
                if (!WithCombatExtended)
                {
                    ScorcherCheck(map, clearArea());
                }
            }
            LauncherChecks(map, user, clearArea);
            NamedBlastRecords(map, false);
            WithExplosionMerging(true, () => SameAttackerCheck(map, attacker, clearArea()));
            StrangerDetonationCheck(map, attacker, user, clearArea());
            if (ModsConfig.AnomalyActive && !WithCombatExtended)
            {
                LostShooterCheck(map, user, clearArea());
            }
            InsideBlastCheck(map, attacker, user, clearArea(), "TrapIED_HighExplosive", "Splint");
            InsideBlastCheck(map, attacker, user, clearArea(), "TrapIED_EMP", "Shunt");
            UnseenTriggerCheck(map, clearArea());
        }

        /// <summary>
        /// The traits that give a unique weapon (Odyssey) a launcher whose round can wound, each with the pawn it is fired at.
        /// None with Combat Extended, which fires such an attachment as it does any gun.
        /// </summary>
        private static List<(string victim, string trait)> Launchers() => ModsConfig.OdysseyActive && !WithCombatExtended
            ? new List<(string, string)> { ("Lob", "GrenadeLauncher"), ("Stoker", "IncendiaryLauncher") } : new List<(string, string)>();

        private static ThingDef LauncherGun => ThingDef.Named("Gun_AssaultRifle_Unique");

        private static Ability ArmLauncher(Pawn user, string trait) => Arm(user, LauncherGun, DefDatabase<WeaponTraitDef>.GetNamed(trait));

        private static Ability Arm(Pawn user, ThingDef gun, WeaponTraitDef trait = null) =>
            EquipWeapon(user, gun, trait).GetComp<CompEquippableAbility>().AbilityForReading;

        private static ThingWithComps EquipWeapon(Pawn user, ThingDef gun, WeaponTraitDef trait)
        {
            user.equipment.DestroyAllEquipment();
            var held = (ThingWithComps)ThingMaker.MakeThing(gun);
            held.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Good, ArtGenerationContext.Colony);
            if (trait != null)
            {
                // Without the traits the game drew for it, one of which can come with an ability too.
                var unique = held.GetComp<CompUniqueWeapon>();
                unique.TraitsListForReading.Clear();
                AccessTools.Field(typeof(CompEquippableAbility), "ability").SetValue(held.GetComp<CompEquippableAbility>(), null);
                unique.AddTrait(trait);
                unique.Setup(fromSave: false);
            }
            user.equipment.AddEquipment(held);
            return held;
        }

        /// <summary>The blast of a trap this pawn steps on, before it reaches anyone.</summary>
        private static Explosion SetOffTrap(Map map, IntVec3 cell, string def, Faction owner, Pawn by) =>
            BlastsOfTrap(map, cell, def, owner, by).Single();

        private static List<Explosion> BlastsOfTrap(Map map, IntVec3 cell, string def, Faction owner, Pawn by)
        {
            var trap = (Building_Trap)ThingMaker.MakeThing(ThingDef.Named(def));
            trap.SetFaction(owner);
            GenSpawn.Spawn(trap, cell, map);
            var fuse = trap.GetComp<CompExplosive>();
            List<Explosion> blasts = Detonate(map, fuse, () => trap.Spring(by));
            Remove(trap);
            return blasts;
        }

        private static List<Explosion> Detonate(Map map, CompExplosive fuse, Action start) =>
            CreatedBlasts(map, () =>
            {
                start();
                for (int i = 0; i < 1000 && fuse.wickStarted; i++)
                {
                    fuse.CompTick();
                }
            });

        /// <summary>The blast of a thing this attacker destroys, already damaged, as its label then says.</summary>
        private static Explosion SetOffByDamage(Map map, IntVec3 cell, ThingDef def, ThingDef stuff, Thing by)
        {
            // Half of all mini-turrets never explode, by the number the game gives each.
            for (int i = 0; i < 60; i++)
            {
                Thing thing = ThingMaker.MakeThing(def, stuff);
                thing.stackCount = Math.Min(10, def.stackLimit);
                if (def.CanHaveFaction)
                {
                    thing.SetFaction(Faction.OfPlayer);
                }
                GenSpawn.Spawn(thing, cell, map);
                thing.HitPoints = 5;
                List<Explosion> blasts = CreatedBlasts(map, () => thing.TakeDamage(new DamageInfo(DamageDefOf.Bullet, 50f, instigator: by)));
                Remove(thing);
                if (blasts.Count > 0)
                {
                    return blasts.Single();
                }
            }
            throw new InvalidOperationException("No " + def.defName + " exploded");
        }

        // Otherwise its own blast would set it off again.
        private static void Remove(Thing thing)
        {
            if (!thing.Destroyed)
            {
                thing.Destroy();
            }
        }

        /// <summary>The fire this ability sprays at a cell from the one beside it.</summary>
        private static Explosion Spray(Map map, IntVec3 at, Pawn user, Ability ability)
        {
            user.Position = at + IntVec3.West;
            user.Notify_Teleported();
            return CreatedBlasts(map, () => ability.Activate(new LocalTargetInfo(at), LocalTargetInfo.Invalid)).Single();
        }

        /// <summary>The round this ability launches at a cell from the one beside it, still in flight.</summary>
        private static Projectile_Explosive Launched(Map map, IntVec3 at, Pawn user, Ability ability)
        {
            user.Position = at + IntVec3.West;
            user.Notify_Teleported();
            IEnumerable<Projectile_Explosive> Rounds() => map.listerThings.AllThings.OfType<Projectile_Explosive>();
            var old = Rounds().ToList();
            ability.Activate(new LocalTargetInfo(at), LocalTargetInfo.Invalid);
            return Rounds().Except(old).Single();
        }

        private static bool OnTheGround(Projectile_Explosive round) => (bool)AccessTools.Field(typeof(Projectile), "landed").GetValue(round);

        /// <summary>A launched grenade, which lies where it landed for a while before it goes off.</summary>
        private static Projectile_Explosive LandedGrenade(Map map, IntVec3 at, Pawn user)
        {
            Projectile_Explosive grenade = Launched(map, at, user, ArmLauncher(user, "GrenadeLauncher"));
            for (int i = 0; i < 100 && !OnTheGround(grenade); i++)
            {
                grenade.DoTick();
            }
            return grenade;
        }

        /// <summary>The blast of a round, once it has landed and gone off.</summary>
        private static Explosion Burst(Map map, Projectile_Explosive round) => CreatedBlasts(map, () =>
        {
            for (int i = 0; i < 1000 && !round.Destroyed; i++)
            {
                round.DoTick();
            }
        }).Single();

        /// <summary>A unique weapon's grenade and incendiary launchers, whose rounds the game gives no weapon.</summary>
        private void LauncherChecks(Map map, Pawn user, Func<IntVec3> clearArea)
        {
            var launchers = Launchers();
            if (launchers.Count > 0 && OtherMods().Count == 0)
            {
                var found = DefDatabase<WeaponTraitDef>.AllDefs.Where(t => t.abilityProps?.abilityDef?.comps?.OfType<CompProperties_AbilityLaunchProjectile>()
                    .Any(c => c.projectileDef?.projectile?.damageDef?.harmsHealth == true) == true).Select(t => t.defName).ToList();
                Check(found.OrderBy(t => t).SequenceEqual(launchers.Select(l => l.trait).OrderBy(t => t)), "every trait that launches a round that can wound is tested",
                    string.Join(", ", found));
            }
            foreach (var (name, trait) in launchers)
            {
                Projectile_Explosive round = Launched(map, clearArea(), user, ArmLauncher(user, trait));
                // So that nothing can be read off the shooter's hands once it lands.
                user.equipment.DestroyAllEquipment();
                Strike(map, name, Burst(map, round));
            }
            if (launchers.Count == 0)
            {
                return;
            }

            // The very same ability from another source, by the same pawn, from the same cell, with the weapon in hand.
            IntVec3 at = clearArea();
            Ability launch = ArmLauncher(user, "GrenadeLauncher");
            Projectile_Explosive own = Launched(map, at, user, new Ability(user, launch.def));
            Projectile_Explosive guns = Launched(map, at, user, launch);
            Explosion second = Burst(map, guns), first = Burst(map, own);
            Pawn victim = Strike(map, "Pitch", first);
            victim.Position = at + IntVec3.East;
            NamedBlastRecord(Strike(map, "Volley", second), "Volley", "Dray", null, LauncherGun.defName, (int)QualityCategory.Good, LauncherGun.label + " (good)", false);

            InterruptedLaunchChecks(map, user, clearArea);

            // As a grenade loaded after its shooter died: the weapon could tell what a hidden one was.
            Projectile_Explosive orphan = LandedGrenade(map, clearArea(), user);
            AccessTools.Field(typeof(Projectile), "launcher").SetValue(orphan, null);
            victim = Strike(map, "Orphan", Burst(map, orphan));
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.WeaponDef == null && !c.blastWeapon
                && Tip(h, victim) is string tip && !tip.Contains("Blast source:") && !tip.Contains(LauncherGun.label)),
                "a launched grenade that lost its shooter doesn't name the weapon", string.Join("; ", wounds.Select(Describe)));
        }

        private static bool cancelLaunch;
        private static Action afterLaunch;

        private static bool AllowLaunch()
        {
            if (!cancelLaunch)
            {
                return true;
            }
            cancelLaunch = false;
            return false;
        }

        private static void AfterLaunch()
        {
            Action action = afterLaunch;
            afterLaunch = null;
            action?.Invoke();
        }

        // Simulate another mod changing the launch inside Apply. Both shots match on pawn, cell, target and round.
        private void InterruptedLaunchChecks(Map map, Pawn user, Func<IntVec3> clearArea)
        {
            var harmony = new Harmony("owtest.launcher");
            var launch = AccessTools.DeclaredMethod(typeof(CompAbilityEffect_LaunchProjectile), "LaunchProjectile");
            try
            {
                harmony.Patch(launch, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(AllowLaunch)),
                    postfix: new HarmonyMethod(typeof(OWTestComponent), nameof(AfterLaunch)));
                IntVec3 at = clearArea();
                Ability rifle = ArmLauncher(user, "GrenadeLauncher");
                Projectile_Explosive earlier = Launched(map, at, user, new Ability(user, rifle.def));
                var rounds = map.listerThings.ThingsOfDef(earlier.def);
                int before = rounds.Count;
                cancelLaunch = true;
                rifle.Activate(new LocalTargetInfo(at), LocalTargetInfo.Invalid);
                Check(!cancelLaunch && rounds.Count == before && earlier.Spawned, "the canceled rifle launch left the earlier grenade in flight");
                NamedBlastRecord(Strike(map, "Earlier", Burst(map, earlier)), "Earlier", "Dray", null, null, -1, null, false);

                List<Projectile_Explosive> Pair(Action<Ability> second)
                {
                    at = clearArea();
                    Ability gun = ArmLauncher(user, "GrenadeLauncher");
                    user.Position = at + IntVec3.West;
                    user.Notify_Teleported();
                    var old = rounds.ToList();
                    afterLaunch = () => second(gun);
                    gun.Activate(new LocalTargetInfo(at), LocalTargetInfo.Invalid);
                    return rounds.Except(old).OfType<Projectile_Explosive>().ToList();
                }

                Projectile_Explosive nested = null;
                var added = Pair(gun => nested = Launched(map, at, user, new Ability(user, gun.def)));
                if (Check(added.Count == 2 && added.Contains(nested), "a separate ability fired another grenade inside the rifle launch"))
                {
                    Explosion original = Burst(map, added.Single(t => t != nested));
                    Explosion extra = Burst(map, nested);
                    Pawn victim = Strike(map, "Salvo", original);
                    NamedBlastRecord(victim, "Salvo", "Dray", null, LauncherGun.defName, (int)QualityCategory.Good, LauncherGun.label + " (good)", false);
                    victim.Position = at + IntVec3.East;
                    NamedBlastRecord(Strike(map, "Encore", extra), "Encore", "Dray", null, null, -1, null, false);
                }

                // A second matching projectile without a separate ability is ambiguous. Don't guess.
                added = Pair(gun => launch.Invoke(gun.EffectComps.OfType<CompAbilityEffect_LaunchProjectile>().Single(),
                    new object[] { new LocalTargetInfo(at) }));
                if (Check(added.Count == 2, "one use of the launcher produced two matching rounds"))
                {
                    Explosion one = Burst(map, added[0]), two = Burst(map, added[1]);
                    Pawn victim = Strike(map, "TwinA", one);
                    NamedBlastRecord(victim, "TwinA", "Dray", null, null, -1, null, false);
                    victim.Position = at + IntVec3.East;
                    NamedBlastRecord(Strike(map, "TwinB", two), "TwinB", "Dray", null, null, -1, null, false);
                }
            }
            finally
            {
                cancelLaunch = false;
                afterLaunch = null;
                harmony.Unpatch(launch, HarmonyPatchType.All, harmony.Id);
            }
        }

        private void ScorcherCheck(Map map, IntVec3 at)
        {
            Pawn scorcher = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDef.Named("Mech_Scorcher"), Faction.OfMechanoids, forceGenerateNewPawn: true));
            GenSpawn.Spawn(scorcher, at + IntVec3.West, map);
            Verb spray = scorcher.equipment.PrimaryEq.PrimaryVerb;
            AccessTools.Field(typeof(Verb), "currentTarget").SetValue(spray, new LocalTargetInfo(at));
            Explosion blast = CreatedBlasts(map, () => AccessTools.Method(typeof(Verb_SpewFire), "TryCastShot").Invoke(spray, null)).Single();
            // This one starts at the mech, not at its target.
            Pawn victim = MakeColonist("Slag", map, position: at);
            blast.damAmount = 6;
            blast.propagationSpeed = 100f;
            AdvanceBlast(blast, victim);
            scorcher.Destroy();
        }

        private void NamedBlastRecords(Map map, bool reload)
        {
            foreach (var (name, attacker, exploded, weapon, quality, line) in NamedBlasts())
            {
                NamedBlastRecord(TestPawn(map, name), name, attacker, exploded, weapon, quality, line, reload);
            }
        }

        private void NamedBlastRecord(Pawn victim, string name, string attacker, string exploded, string weapon, int quality, string line, bool reload)
        {
            string when = reload ? "after reload " : "";
            var wounds = victim == null ? new List<Hediff>() : ListedWounds(victim);
            Check(wounds.Any(h => !h.combatLogText.NullOrEmpty()) && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Observed
                && c.Context == WoundContext.None && !c.Unseen && c.Attacker == attacker && c.Exploded == exploded && c.WeaponDef == weapon && c.quality == quality
                && c.blastWeapon == (weapon != null) && c.Merges == 0 && c.Tick >= 0 && c.Place == victim.MapHeld.Parent.LabelCap),
                when + name + "'s wounds record " + (attacker ?? "no attacker") + (exploded != null ? " and the " + exploded : weapon != null ? " and the " + weapon : " alone"),
                string.Join("; ", wounds.Select(h => Describe(h) + " exploded=" + Cause(h)?.Exploded)));
            Hediff told = wounds.FirstOrDefault(h => !h.combatLogText.NullOrEmpty());
            if (told == null)
            {
                return;
            }
            string tip = Tip(told, victim);
            Check(CountOf(tip, Strip(told.combatLogText)) == 1 && CountOf(tip, "Cause:") == 1 && HasOneTimeSince(tip)
                && (line == null ? !tip.Contains("Blast source:") : CountOf(tip, "Blast source: " + line + "\n") == 1),
                when + name + "'s tooltip keeps the game's sentence and " + (line == null ? "adds no source" : "adds the " + line), tip);
            string alone = WithoutSentence(told, () => Tip(told, victim));
            string A(string label) => Find.ActiveLanguageWorker.WithIndefiniteArticlePostProcessed(label);
            string expected = "Cause: " + (exploded == null ? attacker == "Zed" || attacker == "Dray" ? attacker : A(attacker)
                : attacker == null ? A(exploded) + "\n" : A(exploded) + ", set off by " + attacker + " (");
            Check(CountOf(alone, expected) == 1 && !alone.Contains("Blast source:") && CountOf(alone, ", with ") == (weapon != null ? 1 : 0)
                && (weapon == null || alone.Contains(", with " + line + "\n")),
                when + "without the sentence, " + name + "'s cause line names all of it", alone);
            if (!reload && (name == "Talus" || name == "Gun_HellcatRifle"))
            {
                Sample(line, tip);
                Sample(line + ", without the sentence", alone);
            }
        }

        private static string WithoutSentence(Hediff wound, Func<string> read)
        {
            var entry = wound.combatLogEntry;
            string sentence = wound.combatLogText;
            try
            {
                wound.combatLogEntry = null;
                wound.combatLogText = null;
                return read();
            }
            finally
            {
                wound.combatLogEntry = entry;
                wound.combatLogText = sentence;
            }
        }

        /// <summary>Two traps one attacker sets off, whose burns land on one part at the same moment, are two events.</summary>
        private void SameAttackerCheck(Map map, Pawn attacker, IntVec3 at)
        {
            Explosion first = SetOffTrap(map, at, "TrapIED_Incendiary", Faction.OfPlayer, attacker);
            Explosion second = SetOffTrap(map, at, "TrapIED_Incendiary", Faction.OfPlayer, attacker);
            Pawn victim = MakeColonist("Tinder", map, position: at);
            AimAt(victim, victim.RaceProps.body.corePart, () =>
            {
                AdvanceBlast(first, victim);
                AdvanceBlast(second, victim);
            });
            string trap = ThingDef.Named("TrapIED_Incendiary").label;
            var wounds = ListedWounds(victim);
            if (WithCombatExtended)
            {
                Check(second.instigator == null && wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause w && w.Evidence == Evidence.Observed && w.Attacker == "Zed"
                    && w.Exploded == trap && w.Merges == 0), "two traps that Combat Extended makes one blast keep their common trigger Zed", string.Join("; ", wounds.Select(Describe)));
                return;
            }
            string tip = wounds.Count > 0 ? Tip(wounds[0], victim) : "";
            Check(wounds.Count == 1 && Cause(wounds[0]) is WoundCause c && c.Merges == 1 && c.Exploded == trap && c.Last?.Exploded == trap
                && c.sourceId == first.thingIDNumber && c.Last.sourceId == second.thingIDNumber
                && tip.Contains("Made worse since: " + Find.ActiveLanguageWorker.WithIndefiniteArticlePostProcessed(trap) + ", set off by Zed ("),
                "two traps the same attacker sets off at once count as two events", string.Join("; ", wounds.Select(Describe)) + "\n" + tip);
        }

        /// <summary>
        /// Another mod's explosions set off inside a trap's, before the trap's own, each with its damage, radius and cell: one
        /// by someone else and one by no one. Neither is taken for the trap's, and the trap's own still is.
        /// </summary>
        private void StrangerDetonationCheck(Map map, Pawn attacker, Pawn other, IntVec3 at)
        {
            var scope = AccessTools.Field(typeof(BlastSource), "current");
            var props = ThingDef.Named("TrapIED_HighExplosive").GetCompProperties<CompProperties_Explosive>();
            bool open = false;
            var harmony = new Harmony("owtest.detonation");
            var detonate = AccessTools.Method(typeof(CompExplosive), "Detonate");
            List<Explosion> blasts;
            try
            {
                // After Old Wounds' prefix, as in StrangerBlastChecks.
                harmony.Patch(detonate, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(SetOff)) { priority = Priority.Last });
                insideStrike = () =>
                {
                    open = scope.GetValue(null) != null;
                    GenExplosion.DoExplosion(at, map, props.explosiveRadius, props.explosiveDamageType, other);
                    GenExplosion.DoExplosion(at, map, props.explosiveRadius, props.explosiveDamageType, null);
                };
                blasts = BlastsOfTrap(map, at, "TrapIED_HighExplosive", Faction.OfPlayer, attacker);
            }
            finally
            {
                insideStrike = null;
                harmony.Unpatch(detonate, HarmonyPatchType.Prefix, harmony.Id);
            }
            if (!Check(open && blasts.Count == 3 && blasts.All(b => b.radius == blasts[0].radius && b.damType == blasts[0].damType && b.Position == at)
                && scope.GetValue(null) == null, "a trap goes off with two lookalike explosions set off inside it, before its own",
                "inside " + open + ", " + blasts.Count + " blasts"))
            {
                return;
            }
            Pawn theirs = Strike(map, "Cordite", blasts.Single(b => b.instigator == other));
            Check(ListedWounds(theirs).Count > 0 && ListedWounds(theirs).All(h => Cause(h) is WoundCause c && c.Attacker == "Dray" && c.Exploded == null
                && !Tip(h, theirs).Contains("Blast source:")), "someone else's explosion set off inside a trap's isn't taken for the trap's",
                string.Join("; ", ListedWounds(theirs).Select(Describe)));
            theirs.Position = at + IntVec3.East;
            Pawn nobodys = Strike(map, "Sliver", blasts.Single(b => b.instigator == null));
            Check(ListedWounds(nobodys).Count > 0 && ListedWounds(nobodys).All(h => Cause(h)?.Evidence == Evidence.Unrecorded
                && !Tip(h, nobodys).Contains("Blast source:")), "nor is one that names no one",
                string.Join("; ", ListedWounds(nobodys).Select(Describe)));
            nobodys.Position = at + IntVec3.West;
            string trap = ThingDef.Named("TrapIED_HighExplosive").label;
            NamedBlastRecord(Strike(map, "Shrapnel", blasts.Single(b => b.instigator == attacker)), "Shrapnel", "Zed", trap, null, -1, trap, false);
        }

        /// <summary>
        /// A burner's blast that has lost whoever fired it, as one saved on its way after they died is loaded: the weapon could
        /// tell what a hidden attacker was, so nothing is said of it.
        /// </summary>
        private void LostShooterCheck(Map map, Pawn user, IntVec3 at)
        {
            Explosion blast = Spray(map, at, user, Arm(user, ThingDef.Named("Gun_HellcatRifle")));
            blast.instigator = null;
            Pawn victim = Strike(map, "Brimstone", blast);
            var wounds = ListedWounds(victim);
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Evidence == Evidence.Unrecorded && c.WeaponDef == null && !c.blastWeapon
                && Tip(h, victim) is string tip && !tip.Contains("Blast source:") && !tip.Contains("hellcat")),
                "a burner's blast that lost its shooter doesn't name the weapon", string.Join("; ", wounds.Select(Describe)));
        }

        /// <summary>
        /// Inside the blast's hit, another mod's damage that names no one is the hit's, trap and all, as it is for any hit.
        /// Damage that names someone else has nothing to do with the trap.
        /// </summary>
        private void InsideBlastCheck(Map map, Pawn attacker, Pawn other, IntVec3 at, string def, string name)
        {
            Explosion blast = SetOffTrap(map, at, def, Faction.OfPlayer, attacker);
            string trap = ThingDef.Named(def).label;
            // An EMP wounds a colonist only with Combat Extended, which adds electrical burns.
            bool emp = blast.damType == DamageDefOf.EMP;
            Hediff theirs = null, anonymous = null;
            var harmony = new Harmony("owtest.insideblast");
            var apply = AccessTools.Method(blast.damType.Worker.GetType(), nameof(DamageWorker.Apply)).GetDeclaredMember();
            Pawn victim = null;
            try
            {
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(OWTestComponent), nameof(InsideHit)));
                victim = MakeColonist(name, map, position: at);
                struckPawn = victim;
                insideHit = () =>
                {
                    Hediff Deal(Thing by, string part)
                    {
                        var before = victim.health.hediffSet.hediffs.ToList();
                        victim.TakeDamage(Plain(DamageDefOf.Cut, 1f, by, PartNamed(victim, part)));
                        return ListedWounds(victim).Except(before).SingleOrDefault();
                    }
                    theirs = Deal(other, "Arm");
                    anonymous = Deal(null, "Leg");
                };
                blast.damAmount = emp ? 22 : 6;
                AdvanceBlast(blast, victim);
            }
            finally
            {
                harmony.Unpatch(apply, HarmonyPatchType.Prefix, harmony.Id);
                struckPawn = null;
                insideHit = null;
            }
            var own = ListedWounds(victim).Where(h => h != theirs && h != anonymous).ToList();
            Check(Cause(theirs) is WoundCause t && t.Attacker == "Dray" && t.Exploded == null, "a hit by someone else inside that of an " + trap + " isn't the trap's", Describe(theirs));
            Check(Cause(anonymous) is WoundCause a && a.Attacker == "Zed" && a.Exploded == trap, "one that names no one there is the " + trap + "'s", Describe(anonymous));
            Check(own.Count > 0 == (!emp || WithCombatExtended) && own.All(h => Cause(h)?.Exploded == trap && Cause(h).Attacker == "Zed"),
                "the " + trap + "'s own hit is still the trap's after both", string.Join("; ", own.Select(Describe)));
        }

        /// <summary>The player's trap, set off by someone they can't see: the trap is named, and nothing of who it was.</summary>
        private void UnseenTriggerCheck(Map map, IntVec3 at)
        {
            Pawn ghost = AllTestPawns(map).FirstOrDefault(p => ((NameTriple)p.Name).Nick == "Ghost");
            if (ghost == null || !ghost.IsHiddenFromPlayer())
            {
                Check(!ModsConfig.AnomalyActive, "the unseen attacker is still there to set off a trap");
                return;
            }
            Pawn victim = Strike(map, "Umber", SetOffTrap(map, at, "TrapIED_HighExplosive", Faction.OfPlayer, ghost));
            var wounds = ListedWounds(victim);
            string trap = ThingDef.Named("TrapIED_HighExplosive").label;
            Check(wounds.Count > 0 && wounds.All(h => Cause(h) is WoundCause c && c.Unseen && c.Attacker == null && c.attackerFaction == null
                && c.WeaponDef == null && c.Exploded == trap && WithoutSentence(h, () => Tip(h, victim)) is string tip
                && tip.Contains("Cause: " + Find.ActiveLanguageWorker.WithIndefiniteArticlePostProcessed(trap) + ", set off by an unseen attacker") && !tip.Contains("Ghost")),
                "a trap an unseen attacker sets off is named without them", string.Join("; ", wounds.Select(h => Describe(h) + " " + WithoutSentence(h, () => Tip(h, victim)))));
        }
    }
}
