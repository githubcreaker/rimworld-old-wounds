using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// Combat Extended fires its own bullets and makes its own explosions and fragments. Their damage names the bullet
    /// where the game's names the gun, a shell that went off where the game's names who fired it, and for fragments
    /// nothing of the trap or the grenade they flew from. What its projectiles know of that is read here, as they hit.
    /// Everything of it is found by name, only where it is loaded (<see cref="Optional"/>).
    /// </summary>
    internal static class CombatExtended
    {
        internal const string PackageId = "CETeam.CombatExtended";

        internal const string Explosion = "CombatExtended.ExplosionCE";
        internal const string Fragments = "CombatExtended.CompFragments";
        internal const string Bullet = "CombatExtended.BulletCE";
        internal const string Projectile = "CombatExtended.ProjectileCE";
        internal const string Interceptor = "CombatExtended.ProjectileCE_CIWS";
        internal const string WorldDamage = "CombatExtended.WorldObjectDamageWorker";
        internal const string TravelingShell = "CombatExtended.TravelingShell";

        // What a projectile holds of the shot: who fired it, the weapon, and the weapon's def, which outlives a weapon used
        // up or lost. All null unless Combat Extended is loaded and has all three.
        private static Type? projectileType;
        private static AccessTools.FieldRef<object, Thing>? launcher;
        private static AccessTools.FieldRef<object, Thing>? equipment;
        private static AccessTools.FieldRef<object, ThingDef>? equipmentDef;
        private static bool searched;

        /// <summary>
        /// Whether Combat Extended is loaded, with the fields Old Wounds reads from its projectiles. Looked for once, with a
        /// warning where it is loaded without them.
        /// </summary>
        internal static bool Readable
        {
            get
            {
                if (!searched)
                {
                    searched = true;
                    FindFields();
                }
                return projectileType != null;
            }
        }

        private static void FindFields()
        {
            if (Optional.Active(PackageId) == null)
            {
                return;
            }
            Type? type = AccessTools.TypeByName(Projectile);
            FieldInfo? by = Field("launcher", typeof(Thing));
            FieldInfo? with = Field("equipment", typeof(Thing));
            FieldInfo? withDef = Field("equipmentDef", typeof(ThingDef));
            if (by == null || with == null || withDef == null)
            {
                Optional.Missing(PackageId, "fields launcher, equipment and equipmentDef in " + Projectile,
                    "a wound will name its bullet or shell instead of the weapon, and its fragments won't say where they came from.");
                return;
            }
            launcher = AccessTools.FieldRefAccess<object, Thing>(by);
            equipment = AccessTools.FieldRefAccess<object, Thing>(with);
            equipmentDef = AccessTools.FieldRefAccess<object, ThingDef>(withDef);
            projectileType = type;

            FieldInfo? Field(string name, Type of) =>
                type?.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is FieldInfo field && field.FieldType == of ? field : null;
        }

        // Readable gates the projectile patches. A field can still hold null on a particular shot.
        private static T? Read<T>(AccessTools.FieldRef<object, T>? field, Thing projectile) where T : class
        {
            System.Diagnostics.Debug.Assert(field != null);
            return field(projectile);
        }

        private static bool IsProjectile([NotNullWhen(true)] Thing? thing) => projectileType != null && projectileType.IsInstanceOfType(thing);

        private static int QualityOf(Thing projectile) =>
            Read(equipment, projectile) is Thing weapon ? BlastSource.QualityOf(weapon) : -1;

        /// <summary>The verified source of a round, including a fragment that can itself explode or throw fragments.</summary>
        private static BlastSource? FiredFrom(Thing projectile)
        {
            if (Read(equipmentDef, projectile) is ThingDef weapon)
            {
                if (weapon == projectile.def)
                {
                    return OriginOf(projectile)?.source;
                }
                // Ammunition cooking off supplies its own stack as the gun.
                Thing? by = Read(launcher, projectile);
                return weapon == by?.def ? null : BlastSource.Of(weapon, QualityOf(projectile), anonymous: by == null && !HadLauncher(projectile));
            }
            return ArrivedFrom(projectile) is ThingDef gun ? BlastSource.FromRound(gun, -1) : null;
        }

        /// <summary>The weapon that fired a shell from another map, while its shooter is known; null for any other projectile.</summary>
        private static ThingDef? ArrivedFrom(Thing projectile) =>
            Read(launcher, projectile) != null && arrivals.TryGetValue(projectile, out var gun) ? gun : null;

        // Combat Extended's ordinary explosive rounds pass their gun definition to the explosion, but leave its quality behind.
        // The blast of a round that hits a wall can start in the next cell, inside the wall, so the cells aren't compared.
        [ThreadStatic] internal static Thing? impacting;

        internal static BlastSource? ProjectileWeapon(Explosion blast) =>
            impacting != null && blast.projectile == impacting.def && blast.weapon == Read(equipmentDef, impacting)
                && blast.instigator == Read(launcher, impacting) && blast.Map == impacting.Map ? FiredFrom(impacting) : null;

        // A stack detonating in place names the stack as attacker and its definition as projectile.
        // A cooked-off round in flight, a shot at the stack or a projectile alone isn't evidence of that.
        internal static Thing? DetonatingAmmo(Explosion blast) =>
            blast.weapon == null && blast.intendedTarget == null && blast.instigator is Thing ammo
            && blast.projectile == ammo.def && ammo.Map == blast.Map && ammo.Position == blast.Position
            && ammo.GetType().FullName == "CombatExtended.AmmoThing" ? ammo : null;

        // A world shell brings the gun's definition to the map, but no item to read a quality from.
        // Keep it on the one arriving projectile, without changing the projectile or its damage.
        private static readonly ConditionalWeakTable<Thing, ThingDef> arrivals = new();
        [ThreadStatic] internal static (Map? map, IntVec3 cell, Thing? by, ThingDef? shell, ThingDef? gun) arriving;

        // CE can clear the launcher during saving, before its references are written. Remember only that there
        // was one, never who it was. A round launched without a shooter can still name a supplied weapon.
        private static readonly ConditionalWeakTable<Thing, ThingDef> fired = new();
        private static bool HadLauncher(Thing projectile) =>
            fired.TryGetValue(projectile, out var gun) && gun == Read(equipmentDef, projectile);

        internal static void ExposeLauncher(Thing projectile, bool hadLauncher)
        {
            if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)
                || Read(equipmentDef, projectile) is not ThingDef gun)
            {
                return;
            }
            if (gun == projectile.def)
            {
                Origin.Expose(projectile);
                return;
            }
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                hadLauncher |= HadLauncher(projectile);
            }
            Scribe_Values.Look(ref hadLauncher, "oldWoundsHadLauncher");
            if (hadLauncher && (Scribe.mode == LoadSaveMode.LoadingVars || Read(launcher, projectile) == null))
            {
                fired.AddOrUpdate(projectile, gun);
            }
        }

        internal static bool HasLauncher(Thing projectile) => Read(launcher, projectile) != null;

        internal static void ExposeArrival(Thing projectile)
        {
            if (Scribe.mode == LoadSaveMode.Saving && arrivals.TryGetValue(projectile, out var gun))
            {
                string? name = gun.defName;
                Scribe_Values.Look(ref name, "oldWoundsArtillery");
            }
            else if (Scribe.mode == LoadSaveMode.LoadingVars && Read(equipmentDef, projectile) == null)
            {
                string? name = null;
                Scribe_Values.Look(ref name, "oldWoundsArtillery");
                if (name != null && DefDatabase<ThingDef>.GetNamedSilentFail(name) is ThingDef weapon)
                {
                    arrivals.AddOrUpdate(projectile, weapon);
                }
            }
        }

        /// <summary>Where a fragment came from: a trap or a building that went off, or the weapon that fired the shell.</summary>
        internal sealed class Origin
        {
            internal readonly BlastSource source;
            internal readonly int id;

            private Origin(BlastSource source, int id)
            {
                this.source = source;
                this.id = id;
            }

            /// <summary>
            /// For the fragments of this thing, whose damage blames <paramref name="blamed"/>. Null where that says it all,
            /// as for a shell that goes off by itself, or for one the player can't see.
            /// </summary>
            internal static Origin? Of(Thing exploding, Thing? blamed)
            {
                BlastSource? source = IsProjectile(exploding) ? FiredFrom(exploding)
                    : exploding == blamed ? null : BlastSource.Of(BlastSource.LabelOf(exploding));
                return source == null ? null : new Origin(source, exploding.thingIDNumber);
            }

            // A fragment may already have landed, with its fuse still counting down. Its equipment
            // reference resolves after LoadingVars, so check that reference when using the origin.
            internal static void Expose(Thing projectile)
            {
                ThingDef def = projectile.def;
                if (!(def.projectile?.explosionRadius > 0f || def.projectile?.explosionDelay > 0
                    || def.comps?.Exists(c => c.compClass?.FullName == "CombatExtended.CompExplosiveCE") == true))
                {
                    return;
                }
                Origin? origin = null;
                if (Scribe.mode == LoadSaveMode.Saving && (Read(equipment, projectile) != projectile
                    || !origins.TryGetValue(projectile, out origin)))
                {
                    return;
                }
                int parent = origin?.id ?? -1;
                Scribe_Values.Look(ref parent, "oldWoundsFragmentOf", -1);
                if (parent >= 0 && BlastSource.LookNamed(origin?.source) is BlastSource saved && !saved.Combined)
                {
                    origins.AddOrUpdate(projectile, new Origin(saved, parent));
                }
            }
        }

        // Ordinary shrapnel only keeps this extra detail until reload.
        private static readonly ConditionalWeakTable<Thing, Origin> origins = new();

        private static Origin? OriginOf(Thing projectile) =>
            Read(equipment, projectile) == projectile && origins.TryGetValue(projectile, out var origin) ? origin : null;

        // The thing throwing fragments now, for the routine it starts, and the one the fragments launched now came from.
        [ThreadStatic] internal static Origin? thrower;
        [ThreadStatic] private static Throwing? launching;

        /// <summary>
        /// Combat Extended launches fragments a few at a time, over several frames, from a routine it leaves to run. This
        /// runs it, with each step's fragments known as those of one origin.
        /// </summary>
        internal sealed class Throwing : IEnumerator
        {
            private readonly IEnumerator routine;
            internal readonly Origin? origin;
            internal readonly Thing? by;
            internal readonly ThingDef? fragment;

            internal Throwing(IEnumerator routine, Origin? origin, Thing? by, ThingDef? fragment)
            {
                this.routine = routine;
                this.origin = origin;
                this.by = by;
                this.fragment = fragment;
            }

            public object Current => routine.Current;

            public bool MoveNext()
            {
                Throwing? outer = launching;
                launching = this;
                try { return routine.MoveNext(); }
                finally { launching = outer; }
            }

            public void Reset() => routine.Reset();
        }

        internal static void OnLaunch(Thing projectile)
        {
            if (arriving.gun != null && arriving.by != null && projectile.def == arriving.shell && projectile.Map == arriving.map
                && projectile.Position == arriving.cell && Read(launcher, projectile) == arriving.by && Read(equipmentDef, projectile) == null)
            {
                arrivals.AddOrUpdate(projectile, arriving.gun);
                arriving = default;
            }
            // A fragment supplies itself as its equipment. Another mod can fire an ordinary shot during this step.
            if (launching?.origin != null && projectile.def == launching.fragment && Read(launcher, projectile) == launching.by
                && Read(equipment, projectile) == projectile)
            {
                origins.AddOrUpdate(projectile, launching.origin);
            }
        }

        // The bullet hitting now. One can set off another inside its own hit, as by detonating what it kills.
        [ThreadStatic] private static Shot? current;

        /// <summary>A bullet or a fragment as it hits, with what its damage leaves out.</summary>
        internal sealed class Shot
        {
            private readonly Shot? outer;
            private readonly ThingDef bullet;
            private readonly Thing? shooter;
            private readonly Thing? target;
            private readonly List<Thing>? passengers;
            internal readonly bool selfEquipped;
            internal readonly bool lostLauncher;
            internal readonly ThingDef? gun;
            internal readonly int quality;
            internal readonly Origin? origin;

            internal Shot(Thing projectile, Thing? target, bool interception = false)
            {
                this.target = target;
                if (interception && target is IThingHolder transport)
                {
                    // A destroyed pod drops its passengers before they take damage. Remember them
                    // at impact, without descending into anyone's inventory.
                    passengers = new List<Thing>();
                    ThingOwnerUtility.GetAllThingsRecursively(transport, passengers,
                        passCheck: h => h is Skyfaller or IActiveTransporter or ActiveTransporterInfo);
                }
                bullet = projectile.def;
                shooter = Read(launcher, projectile);
                selfEquipped = Read(equipment, projectile) == projectile;
                lostLauncher = shooter == null && HadLauncher(projectile);
                gun = selfEquipped ? null : Read(equipmentDef, projectile) ?? ArrivedFrom(projectile);
                quality = QualityOf(projectile);
                if (selfEquipped)
                {
                    origins.TryGetValue(projectile, out origin);
                }
                outer = current;
                current = this;
            }

            /// <summary>Whether this is the bullet's damage, by its name or, as a round's extra damage is, by the gun's.</summary>
            internal bool Dealt(Pawn patient, DamageInfo dinfo) =>
                dinfo.Weapon != null && (dinfo.Weapon == bullet || dinfo.Weapon == gun) && dinfo.Instigator == shooter
                && (target == patient || passengers?.Contains(patient) == true);

            // Ammunition that goes off in a fire is both.
            internal bool GunIsShooter => shooter != null && gun == shooter.def;
            internal bool LooseFragment => shooter == null && gun == null && bullet.projectile?.damageDef?.defName == "Fragment";

            internal void End()
            {
                if (current == this)
                {
                    current = outer;
                }
            }
        }

        /// <summary>
        /// Puts right what the damage says, where Combat Extended dealt it: the gun for the bullet; for a fragment, what it
        /// came from; and for a shell, who fired it and with what. Damage of any other kind stays as it is.
        /// </summary>
        internal static void Complete(Pawn patient, DamageInfo dinfo, ref Thing? attacker, ref ThingDef? weapon, ref int? quality, ref BlastSource? blast, ref int sourceId)
        {
            if (projectileType == null || blast?.Combined == true)
            {
                return;
            }
            if (current?.Dealt(patient, dinfo) == true)
            {
                if (current.origin != null)
                {
                    blast = current.origin.source;
                    sourceId = current.origin.id;
                    weapon = null;
                }
                else if (current.selfEquipped || current.gun != null)
                {
                    weapon = current.GunIsShooter || current.lostLauncher ? null : current.gun;
                    // -1 means the original item is unavailable. A replacement of the same kind says nothing about it.
                    quality = current.quality;
                }
            }
            else if (riposte.shield != null && patient == riposte.target && attacker == riposte.defender
                && dinfo.Def == DamageDefOf.Blunt && weapon == riposte.shield.def && riposte.shield.TryGetQuality(out QualityCategory rating))
            {
                quality = (int)rating;
            }
            attacker = Shooter(attacker, weapon, ref blast);
        }

        [ThreadStatic] internal static (Pawn? defender, Thing? target, Apparel? shield) riposte;

        // A shell's charge and fragments blame the shell. Resolve this before comparing two blasts too,
        // since two different shells can have come from the same launcher.
        internal static Thing? Shooter(Thing? attacker, ThingDef? weapon, ref BlastSource? blast)
        {
            for (int i = 0; i < 4 && IsProjectile(attacker); i++)
            {
                if (Read(launcher, attacker) is not Thing by)
                {
                    // A bomblet with a charge of its own takes the blame for its blast and fragments. Once whoever
                    // set it off is gone, a trap can still be named. A gun can't (BlastSource.PublicWeapon).
                    if (OriginOf(attacker) is Origin thrown)
                    {
                        if (blast == null && weapon == null)
                        {
                            blast = thrown.source;
                        }
                        return null;
                    }
                    return HadLauncher(attacker) ? null : attacker;
                }
                if (blast == null && weapon == null)
                {
                    blast = FiredFrom(attacker);
                }
                attacker = by;
            }
            return attacker;
        }

        [ThreadStatic] internal static (Pawn? patient, BodyPartRecord? part) armor;
        internal static Pawn? ArmorPatient => armor.patient;

        // CE puts the bruise on the first outside part, in the direction of the original hit. An independent
        // blow can land on that same part during armor processing, even from the same attacker.
        internal static bool IsArmorBlow(DamageInfo hit, DamageInfo dinfo) =>
            armor.part != null && dinfo.HitPart == armor.part && dinfo.Def == DamageDefOf.Blunt && dinfo.Weapon == null && dinfo.Instigator != null
            && !dinfo.IgnoreArmor && dinfo.Angle == hit.Angle
            && dinfo.Instigator == hit.Instigator && dinfo.WeaponLinkedHediff == hit.WeaponLinkedHediff
            && hit.Def?.armorCategory != null && hit.Def.armorCategory == DamageArmorCategoryDefOf.Sharp;

        // Combat Extended deals a second hit with fixed penetration, in the same direction and from the same source as the EMP.
        // The game can pick a part between TakeDamage and adding the burn.
        internal static bool IsEmpBurn(DamageInfo emp, DamageInfo burn) =>
            projectileType != null && emp.Def == DamageDefOf.EMP && burn.Def?.defName == "Electrical"
            && burn.ArmorPenetrationInt == 9999f && burn.Angle == emp.Angle && burn.Category == emp.Category
            && burn.Instigator == emp.Instigator && burn.Weapon == emp.Weapon && burn.WeaponLinkedHediff == null
            && (emp.HitPart == null || burn.HitPart == emp.HitPart);

        [ThreadStatic] internal static Map? replay;
        [ThreadStatic] internal static (Pawn? patient, DamageDef? damage) shellHit;
        [ThreadStatic] internal static bool replayFragments;

        // Only the two kinds of damage used to reconstruct earlier raids. Live rounds fired during generation
        // have launchers, and a shot on a map already in play never enters the generation step. The bruise that armor lets
        // through beside a fragment's wound names nothing, and can spread to other parts, so it goes by the pawn whose
        // armor the fragment is hitting.
        internal static bool EarlierShelling(Pawn pawn, DamageInfo? damage) =>
            replay != null && pawn.MapHeld == replay && damage is DamageInfo hit && hit.Instigator == null
            && hit.WeaponLinkedHediff == null && (shellHit.patient == pawn && hit.Weapon == null
                && (hit.Def == shellHit.damage || shellHit.damage == DamageDefOf.EMP && ActionContexts.FromEmp(pawn, hit))
                || replayFragments && current?.LooseFragment == true
                    && (current.Dealt(pawn, hit) || ArmorPatient == pawn && hit.Def == DamageDefOf.Blunt && hit.Weapon == null));

        /// <summary>One of Combat Extended's methods, or null; <paramref name="without"/> is what the wounds then lack.</summary>
        internal static MethodInfo? Method(string type, string name, bool isStatic, Type returns, Type[] parameters, string without) =>
            Readable ? Optional.Method(PackageId, type, name, isStatic, returns, parameters, without) : null;
    }

    internal static partial class Patches
    {
        // A shield is worn, not held. Only the defender's counterattack uses this item's quality.
        [HarmonyPatch]
        private static class CombatExtended_Parry
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method("CombatExtended.Verb_MeleeAttackCE", "DoParry", false,
                typeof(void), new[] { typeof(Pawn), typeof(Thing), typeof(bool), typeof(bool) }, "a shield strike won't name the shield's quality.")) != null;
            private static MethodBase? TargetMethod() => target;

            private static void Prefix(Verb __instance, Pawn __0, Thing __1, bool __2, out (Pawn?, Thing?, Apparel?) __state)
            {
                __state = CombatExtended.riposte;
                CombatExtended.riposte = __2 && __1 is Apparel shield ? (__0, __instance.caster, shield) : default;
            }

            private static void Finalizer((Pawn?, Thing?, Apparel?) __state) => CombatExtended.riposte = __state;
        }

        // Odyssey's pulser is centered on the user. A pawn can use an identical ability without the weapon.
        [HarmonyPatch]
        private static class CombatExtended_Pulse
        {
            private static MethodBase? target;
            private static bool Prepare() => ModsConfig.OdysseyActive && (target ??= CombatExtended.Method("CombatExtended.CompAbilityEffect_ExplosionCE",
                "Apply", false, typeof(void), new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo) }, "an EMP pulse won't name the weapon that fired it.")) != null;
            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompAbilityEffect __instance, out BlastSource.Creation? __state)
            {
                __state = null;
                try
                {
                    Ability ability = __instance.parent;
                    if (ability?.def?.defName == "EMPPulse" && ability.pawn != null)
                    {
                        __state = BlastSource.Creation.Firing(WeaponOf(ability), ability.pawn, ability.pawn.PositionHeld, DamageDefOf.EMP);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("EMP pulser", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        /// <summary>A trap's or any other explosive's blast, which Combat Extended starts by a method of its own.</summary>
        [HarmonyPatch]
        private static class CombatExtended_StartExplosionCE
        {
            private static MethodBase? target;

            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Explosion, "StartExplosionCE", false, typeof(void),
                new[] { typeof(SoundDef), typeof(List<Thing>) }, "a blast's wounds won't name the trap or other thing that exploded.")) != null;

            private static MethodBase? TargetMethod() => target;

            internal static void NoteUse() =>
                Optional.UsedIfPatched(CombatExtended.PackageId, target, "a blast's wounds name the trap or other thing that exploded");

            private static void Prefix(Explosion __instance)
            {
                try { BlastSource.OnStartScaled(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's explosion source", e); }
            }
        }

        /// <summary>Two blasts close together at the same moment, which Combat Extended makes one.</summary>
        [HarmonyPatch]
        private static class CombatExtended_MergeWith
        {
            private static MethodBase? target;

            private static bool Prepare()
            {
                if (target == null && CombatExtended.Readable && AccessTools.TypeByName(CombatExtended.Explosion) is Type explosion)
                {
                    target = CombatExtended.Method(CombatExtended.Explosion, "MergeWith", false, typeof(bool),
                        new[] { explosion, explosion.MakeByRefType(), explosion.MakeByRefType() },
                        "two different things that explode together can be taken for one of them.");
                }
                return target != null;
            }

            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Explosion __instance, Explosion __0, out BlastSource? __state)
            {
                __state = null;
                try { if (__0 != null) __state = BlastSource.Common(__instance, __0); }
                catch (Exception e) { WoundCauses.ReportOnce("comparing Combat Extended explosions", e); }
            }

            // The blast left of the two.
            private static void Postfix(bool __result, Explosion __1, BlastSource? __state)
            {
                try
                {
                    if (__result && __1 != null && __state != null)
                    {
                        BlastSource.OnMerge(__1, __state);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's merged explosions", e); }
            }
        }

        /// <summary>A bullet's or a fragment's hit, whose damage names itself and not the gun.</summary>
        [HarmonyPatch]
        private static class CombatExtended_BulletImpact
        {
            internal static MethodBase? target;

            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Bullet, "Impact", false, typeof(void),
                new[] { typeof(Thing) }, "a gunshot wound will name its bullet instead of the gun.")) != null;

            private static MethodBase? TargetMethod() => target;

            internal static void NoteUse() =>
                Optional.UsedIfPatched(CombatExtended.PackageId, target, "a gunshot wound names the gun and not its bullet");

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Thing __instance, Thing __0, out CombatExtended.Shot? __state)
            {
                __state = null;
                try { __state = new CombatExtended.Shot(__instance, __0); }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's bullet", e); }
            }

            private static void Finalizer(CombatExtended.Shot? __state) => __state?.End();
        }

        // A CIWS round can hit a pawn in the incoming transport that it intercepts. It bypasses BulletCE.
        [HarmonyPatch]
        private static class CombatExtended_Intercept
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Interceptor, "Impact", false, typeof(void),
                new[] { typeof(Thing) }, "an interception wound will name the round instead of the gun.")) != null;
            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Thing __instance, Thing __0, out CombatExtended.Shot? __state)
            {
                __state = null;
                try { __state = new CombatExtended.Shot(__instance, __0, interception: true); }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's interception", e); }
            }

            private static void Finalizer(CombatExtended.Shot? __state) => __state?.End();
        }

        [HarmonyPatch]
        private static class CombatExtended_Impact
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Projectile, "Impact", false, typeof(void),
                new[] { typeof(Thing) }, "an explosive round may lose the quality of its gun.")) != null;
            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Thing __instance, out Thing? __state)
            {
                __state = CombatExtended.impacting;
                CombatExtended.impacting = __instance;
            }

            private static void Finalizer(Thing? __state) => CombatExtended.impacting = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_Armor
        {
            private static MethodBase? target;
            private static readonly Type flag = typeof(bool).MakeByRefType();
            private static bool Prepare() => (target ??= CombatExtended.Method("CombatExtended.ArmorUtilityCE", "GetAfterArmorDamage", true,
                typeof(DamageInfo), new[] { typeof(DamageInfo), typeof(Pawn), typeof(BodyPartRecord), flag, flag, flag },
                "a bruise under armor won't name the weapon that struck it.")) != null;
            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Pawn __1, BodyPartRecord __2, out (Pawn?, BodyPartRecord?) __state)
            {
                __state = CombatExtended.armor;
                BodyPartRecord? outside = __2;
                while (outside?.depth == BodyPartDepth.Inside && outside.parent != null)
                {
                    outside = outside.parent;
                }
                CombatExtended.armor = (__1, outside);
            }

            private static void Finalizer((Pawn?, BodyPartRecord?) __state) => CombatExtended.armor = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_Site
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method("CombatExtended.GenStep_Attrition", "Generate", false, typeof(void),
                new[] { typeof(Map), typeof(GenStepParams) }, "wounds from earlier shelling at a site won't name it as their cause.")) != null;
            private static MethodBase? TargetMethod() => target;
            private static void Prefix(Map __0, out Map? __state)
            {
                __state = CombatExtended.replay;
                CombatExtended.replay = __0;
            }
            private static void Finalizer(Map? __state) => CombatExtended.replay = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_SiteBlast
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.WorldDamage, "DamagePawn", false, typeof(void),
                new[] { typeof(Pawn), typeof(ThingDef) }, "blast wounds from earlier shelling at a site won't name it as their cause.")) != null;
            private static MethodBase? TargetMethod() => target;
            private static void Prefix(Pawn __0, ThingDef __1, out (Pawn?, DamageDef?) __state)
            {
                __state = CombatExtended.shellHit;
                CombatExtended.shellHit = (__0, __1?.projectile?.damageDef);
            }
            private static void Finalizer((Pawn?, DamageDef?) __state) => CombatExtended.shellHit = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_SiteFragments
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.WorldDamage, "ProcessFragmentsComp", false, typeof(void),
                new[] { typeof(ThingDef) }, "fragment wounds from earlier shelling at a site won't name it as their cause.")) != null;
            private static MethodBase? TargetMethod() => target;
            private static void Prefix(out bool __state)
            {
                __state = CombatExtended.replayFragments;
                CombatExtended.replayFragments = true;
            }
            private static void Finalizer(bool __state) => CombatExtended.replayFragments = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_Prometheum
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method("CombatExtended.HediffComp_Prometheum", "CompPostTickInterval", false,
                typeof(void), new[] { typeof(float).MakeByRefType(), typeof(int) }, "internal burns won't name burning prometheum.")) != null;
            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(HediffComp __instance, out int __state)
            {
                __state = 0;
                try
                {
                    Pawn? pawn = __instance.parent?.pawn;
                    if (pawn?.Spawned == true && pawn.RaceProps.IsMechanoid)
                    {
                        __state = ActionContexts.Push(WoundContext.Prometheum, null, source: pawn);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's prometheum", e); }
            }
            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>A trap, a shell or a grenade that throws fragments as it goes off.</summary>
        [HarmonyPatch]
        private static class CombatExtended_ThrowFragments
        {
            internal static MethodBase? target;

            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Fragments, "Throw", false, typeof(void),
                new[] { typeof(Vector3), typeof(Map), typeof(Thing), typeof(float) }, "a fragment's wound won't name what it came from.")) != null;

            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(ThingComp __instance, Thing __2, out CombatExtended.Origin? __state)
            {
                __state = CombatExtended.thrower;
                CombatExtended.thrower = null;
                try { CombatExtended.thrower = CombatExtended.Origin.Of(__instance.parent, __2); }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's fragments", e); }
            }

            private static void Finalizer(CombatExtended.Origin? __state) => CombatExtended.thrower = __state;
        }

        /// <summary>The routine that launches one kind of the fragments, over several frames.</summary>
        [HarmonyPatch]
        private static class CombatExtended_FragRoutine
        {
            internal static MethodBase? target;

            private static bool Prepare()
            {
                target ??= CombatExtended.Method(CombatExtended.Fragments, "FragRoutine", true, typeof(IEnumerator),
                    new[] { typeof(Vector3), typeof(Map), typeof(float), typeof(Thing), typeof(ThingDefCountClass), typeof(float), typeof(float),
                        typeof(FloatRange), typeof(FloatRange), typeof(float), typeof(bool) }, "a fragment's wound won't name what it came from.");
                return target != null;
            }

            private static MethodBase? TargetMethod() => target;

            private static void Postfix(Thing __3, ThingDefCountClass __4, ref IEnumerator __result)
            {
                if (__result != null)
                {
                    __result = new CombatExtended.Throwing(__result, CombatExtended.thrower, __3, __4?.thingDef);
                }
            }
        }

        [HarmonyPatch]
        private static class CombatExtended_Arrival
        {
            private static MethodBase? target;
            private const string Without = "a shell from another map won't name the weapon that fired it.";

            private static bool Prepare()
            {
                if (target != null)
                {
                    return true;
                }
                var method = CombatExtended.Method(CombatExtended.TravelingShell, "LaunchProjectile", false, typeof(void),
                    new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(Map) }, Without);
                if (method == null)
                {
                    return false;
                }
                const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                Type? type = method.DeclaringType;
                if (type?.GetField("launcher", fields)?.FieldType != typeof(Thing)
                    || type.GetField("shellDef", fields)?.FieldType != typeof(ThingDef)
                    || type.GetField("equipmentDef", fields)?.FieldType != typeof(ThingDef))
                {
                    Optional.Missing(CombatExtended.PackageId, "fields launcher, shellDef and equipmentDef in " + CombatExtended.TravelingShell, Without);
                    return false;
                }
                target = method;
                return true;
            }

            private static MethodBase? TargetMethod() => target;

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(IntVec3 __0, Map __2, Thing ___launcher, ThingDef ___shellDef, ThingDef ___equipmentDef,
                out (Map?, IntVec3, Thing?, ThingDef?, ThingDef?) __state)
            {
                __state = CombatExtended.arriving;
                CombatExtended.arriving = (__2, __0, ___launcher, ___shellDef, ___equipmentDef);
            }

            private static void Finalizer((Map?, IntVec3, Thing?, ThingDef?, ThingDef?) __state) => CombatExtended.arriving = __state;
        }

        [HarmonyPatch]
        private static class CombatExtended_SaveArrival
        {
            private static MethodBase? target;
            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Projectile, "ExposeData", false,
                typeof(void), Type.EmptyTypes, "a loaded round or explosive fragment may lose its weapon or name it after losing the shooter.")) != null;
            private static MethodBase? TargetMethod() => target;

            private static void Prefix(Thing __instance, out bool __state) =>
                __state = Scribe.mode == LoadSaveMode.Saving && CombatExtended.HasLauncher(__instance);

            private static void Postfix(Thing __instance, bool __state)
            {
                try
                {
                    CombatExtended.ExposeLauncher(__instance, __state);
                    CombatExtended.ExposeArrival(__instance);
                }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's projectile", e); }
            }
        }

        /// <summary>Each fragment or arriving shell as it is launched.</summary>
        [HarmonyPatch]
        private static class CombatExtended_Launch
        {
            private static MethodBase? target;

            private static bool Prepare() => (target ??= CombatExtended.Method(CombatExtended.Projectile, "Launch", false, typeof(void),
                new[] { typeof(Thing), typeof(Vector2), typeof(Thing) }, "a fragment or arriving shell won't name its source.")) != null;

            private static MethodBase? TargetMethod() => target;

            internal static void NoteUse() =>
                Optional.UsedIfPatched(CombatExtended.PackageId, target, "a fragment's wound names what threw it",
                    CombatExtended_ThrowFragments.target, CombatExtended_FragRoutine.target, CombatExtended_BulletImpact.target);

            private static void Postfix(Thing __instance)
            {
                try { CombatExtended.OnLaunch(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("Combat Extended's projectile launch", e); }
            }
        }
    }
}
