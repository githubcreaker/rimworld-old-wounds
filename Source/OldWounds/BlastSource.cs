using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace OldWounds
{
    // The explosion reaches its victims later, sometimes after a save and reload.
    // Keep just the cause on that object. Never hold the map, building or victim here.
    internal sealed class BlastSource
    {
        private static readonly ConditionalWeakTable<Explosion, BlastSource> sources = new();

        // An anonymous blast: what set it off.
        internal readonly WoundContext Context;
        internal readonly string? SkyfallerDef;

        // A blast whose damage names only who set it off or fired it: the thing that exploded, such as an IED trap, or the
        // weapon, such as a hellcat rifle's burner. The context is None, as the attacker is the cause.
        internal readonly SavedLabel? Exploded;
        internal readonly string? Weapon;
        internal readonly string? WeaponLabel;
        internal readonly int Quality = -1;
        // When the explosive itself is the attacker, its label is needed only if the game loses that reference.
        private readonly bool fallbackOnly;
        // The round knows the weapon and the game's blast doesn't: one a weapon's ability launched, or an arriving CE shell.
        private readonly bool fromRound;
        // A round can have a gun but no shooter even at launch.
        private readonly bool anonymousWeapon;
        // A CE merge can erase the attacker or choose one side. -1 for an ordinary blast, 0 for no common
        // attacker. Remember a shared attacker weakly so visibility can still be checked when the blast hits.
        private int combinedBy = -1;
        private System.WeakReference<Thing?>? shared;
        internal bool Combined => combinedBy >= 0;

        private BlastSource(WoundContext context, string? skyfallerDef)
        {
            Context = context;
            SkyfallerDef = skyfallerDef;
        }

        private BlastSource(SavedLabel? exploded, string? weapon, string? weaponLabel, int quality, bool fallbackOnly = false,
            bool fromRound = false, bool anonymousWeapon = false)
        {
            Exploded = exploded;
            Weapon = weapon;
            WeaponLabel = weaponLabel;
            Quality = quality;
            this.fallbackOnly = fallbackOnly;
            this.fromRound = fromRound;
            this.anonymousWeapon = anonymousWeapon;
        }

        /// <summary>For damage that leaves out the weapon it was dealt with.</summary>
        internal static BlastSource Of(ThingDef weapon, int quality, bool anonymous = false) =>
            new BlastSource(null, weapon.defName, weapon.label, quality, anonymousWeapon: anonymous);

        /// <summary>For a round that names whoever fired it, and not the weapon.</summary>
        internal static BlastSource FromRound(ThingDef weapon, int quality) => new BlastSource(null, weapon.defName, weapon.label, quality, fromRound: true);

        internal static int QualityOf(Thing weapon) => weapon.TryGetQuality(out QualityCategory quality) ? (int)quality : -1;

        /// <summary>For damage that leaves out the thing that exploded; null for no label.</summary>
        internal static BlastSource? Of(SavedLabel? exploded) => exploded == null ? null : new BlastSource(exploded, null, null, -1);

        /// <summary>
        /// What an exploding thing is, by its defs alone, as its own label can hold how damaged it is; null for a pawn the
        /// player can't see.
        /// </summary>
        internal static SavedLabel? LabelOf(Thing exploding) => exploding is Pawn pawn ? pawn.IsHiddenFromPlayer() ? null : SavedLabel.Of(pawn)
            : SavedLabel.Of(exploding.def, exploding.Stuff);

        internal bool HasAttacker => Context == WoundContext.None;

        internal static bool IsBlast(WoundContext context) => context is WoundContext.Lightning
            or WoundContext.ShortCircuit or WoundContext.BatteryExplosion or WoundContext.SkyfallerImpact or WoundContext.DeathExplosion;

        // The incoming def is public. Never inspect the cargo, the obelisk subtype or a
        // mod's private identifiers. Other incoming objects get a generic description.
        internal static string? ImpactKey(string? name) => name switch
        {
            "MeteoriteIncoming" or "MeteoriteCraterIncoming" => "OldWounds.Meteorite",
            "ShipChunkIncoming" or "ShipChunkIncoming_SmallExplosion" => "OldWounds.ShipChunk",
            "CrashedShipPartIncoming" => "OldWounds.CrashedShipPart",
            "LavaRockIncoming" => "OldWounds.LavaRock",
            "WarpedObeliskIncoming" => "OldWounds.Obelisk",
            "NoctolithIncoming" => "OldWounds.Noctolith",
            "ShuttleCrashing" => "OldWounds.CrashingShuttle",
            "ShuttleCrashing_Mechanitor" => "OldWounds.CrashingMechanitorShip",
            _ => null
        };

        private static string? KnownObject(string? name) => ImpactKey(name) != null ? name : null;

        private static bool Anonymous(Explosion blast) =>
            blast.instigator == null && blast.weapon == null && blast.projectile == null && blast.intendedTarget == null;

        private static bool NamesOnlyAttacker(Explosion blast) =>
            blast.instigator != null && blast.weapon == null && blast.projectile == null;

        // The game saves no reference to an attacker who has died or a fire that has gone out, so the loaded blast can have
        // lost its attacker. What exploded still holds, and tells nothing of who set it off. A weapon could tell what a
        // hidden attacker was. Keep the match even then so PublicWeapon can suppress the gun in the damage too.
        // A CE fragment registered at launch gives its blast the same def for projectile and weapon.
        private static bool Holds(BlastSource source, Explosion blast) => source.Combined
            || (blast.instigator == null && blast.weapon == null && blast.projectile != null
                && source.Exploded?.IsThing(blast.projectile) == true)
            || (blast.projectile != null && blast.weapon == blast.projectile && (source.Weapon != null || source.Exploded != null))
            || (source.Weapon != null && blast.projectile != null && (source.fromRound
                ? blast.weapon == null && blast.instigator != null : blast.weapon?.defName == source.Weapon))
            || (!source.HasAttacker || source.fallbackOnly ? Anonymous(blast)
                : NamesOnlyAttacker(blast) || source.Exploded != null && Anonymous(blast));

        internal static int OnDamage(Explosion blast, Thing target)
        {
            if (target is Pawn pawn && sources.TryGetValue(blast, out var source) && Holds(source, blast))
            {
                return ActionContexts.PushBlast(pawn, blast, source);
            }
            return 0;
        }

        internal static void Expose(Explosion blast)
        {
            if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            {
                return;
            }
            sources.TryGetValue(blast, out var source);
            WoundContext context = source?.Context ?? WoundContext.None;
            Scribe_Values.Look(ref context, "oldWoundsBlast");
            if (!IsBlast(context))
            {
                ExposeNamed(blast, source);
                return;
            }
            string? name = source?.SkyfallerDef;
            if (context == WoundContext.SkyfallerImpact)
            {
                Scribe_Values.Look(ref name, "oldWoundsIncoming");
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                sources.AddOrUpdate(blast, new BlastSource(context, KnownObject(name)));
            }
        }

        private static void ExposeNamed(Explosion blast, BlastSource? source)
        {
            BlastSource? saved = LookNamed(source);
            if (saved != null)
            {
                sources.AddOrUpdate(blast, saved);
            }
        }

        // A CE fragment can outlive its parent and detonate after a save. Use the same fields and
        // visibility rules as a pending explosion. Only loading creates a source.
        internal static BlastSource? LookNamed(BlastSource? source)
        {
            SavedLabel? exploded = source?.Exploded;
            int combined = source?.combinedBy ?? -1;
            bool fromRound = source?.fromRound == true;
            bool anonymous = source?.anonymousWeapon == true;
            bool fallback = source?.fallbackOnly == true;
            SavedLabel.Look(ref exploded, "oldWoundsExploded");
            if (exploded != null)
            {
                // Scribe drops a destroyed attacker. The label still has to know that it stood for that attacker.
                Scribe_Values.Look(ref fallback, "oldWoundsExplodedFallback");
            }
            LookWeapon(source, out string? weapon, out string? weaponLabel, out int quality);
            Scribe_Values.Look(ref combined, "oldWoundsCombinedBy", -1);
            if (weapon != null)
            {
                Scribe_Values.Look(ref fromRound, "oldWoundsFromRound");
                Scribe_Values.Look(ref anonymous, "oldWoundsAnonymousWeapon");
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars && (exploded != null || weapon != null || combined >= 0))
            {
                return new BlastSource(exploded, weapon, weaponLabel, quality, fallbackOnly: exploded != null && fallback,
                    fromRound: fromRound, anonymousWeapon: anonymous) { combinedBy = combined };
            }
            return null;
        }

        private static void LookWeapon(BlastSource? source, out string? weapon, out string? label, out int quality)
        {
            weapon = source?.Weapon;
            label = source?.WeaponLabel;
            quality = source?.Quality ?? -1;
            Scribe_Values.Look(ref weapon, "oldWoundsWeapon");
            Scribe_Values.Look(ref label, "oldWoundsWeaponLabel");
            Scribe_Values.Look(ref quality, "oldWoundsWeaponQuality", -1);
        }

        // The weapon whose ability launched a round, which the game gives none. Kept until the round explodes: a grenade
        // lies there for a while first.
        private static readonly ConditionalWeakTable<Projectile_Explosive, BlastSource> rounds = new();

        // A canceled ability must leave earlier projectiles alone. Watch the actual launch, with a separate
        // scope even for a pawn's own ability if it runs inside the weapon's. Never guess between two matches.
        internal sealed class Launch
        {
            [ThreadStatic] private static Launch? current;
            private readonly Launch? outer;
            private readonly BlastSource? source;
            private readonly Pawn shooter;
            private readonly ThingDef round;
            private readonly LocalTargetInfo target;
            private Projectile_Explosive? launched;
            private bool ambiguous;

            private Launch(Thing? weapon, Pawn shooter, ThingDef round, LocalTargetInfo target)
            {
                source = weapon != null ? FromRound(weapon.def, QualityOf(weapon)) : null;
                this.shooter = shooter;
                this.round = round;
                this.target = target;
                outer = current;
                current = this;
            }

            internal static Launch? Begin(Thing? weapon, Pawn shooter, ThingDef round, LocalTargetInfo target) =>
                weapon == null && current == null ? null : new Launch(weapon, shooter, round, target);

            internal static void Fired(Projectile shot)
            {
                Launch? scan = current;
                if (scan?.source != null && shot is Projectile_Explosive explosive && shot.def == scan.round
                    && shot.Launcher == scan.shooter && shot.EquipmentDef == null && shot.intendedTarget == scan.target
                    && shot.Spawned && shot.Map == scan.shooter.Map && shot.Position == scan.shooter.Position)
                {
                    scan.ambiguous |= scan.launched != null && scan.launched != explosive;
                    scan.launched = explosive;
                }
            }

            internal void End(bool completed)
            {
                if (current == this)
                {
                    current = outer;
                    if (completed && !ambiguous && launched != null && source != null)
                    {
                        rounds.AddOrUpdate(launched, source);
                    }
                }
            }
        }

        // RimWorld saves the gun and its quality, but can lose the shooter. Keep only the fact
        // that there was one, tied to that gun. The reference itself resolves after LoadingVars.
        private static readonly ConditionalWeakTable<Projectile, ThingDef> fired = new();
        private static bool LostShooter(Projectile shot) => shot.Launcher == null
            && fired.TryGetValue(shot, out var gun) && shot.EquipmentDef == gun;

        internal static void ExposeRound(Projectile shot)
        {
            if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)
                || shot is not (Bullet or Projectile_Explosive or Projectile_DoomsdayRocket or Projectile_HellsphereCannon))
            {
                return;
            }
            if (shot.EquipmentDef is ThingDef gun)
            {
                bool hadLauncher = shot.Launcher != null || LostShooter(shot);
                Scribe_Values.Look(ref hadLauncher, "oldWoundsHadLauncher");
                if (Scribe.mode == LoadSaveMode.LoadingVars && hadLauncher)
                {
                    fired.AddOrUpdate(shot, gun);
                }
                return;
            }
            if (shot is not Projectile_Explosive round)
            {
                return;
            }
            rounds.TryGetValue(round, out var source);
            LookWeapon(source, out string? weapon, out string? label, out int quality);
            if (Scribe.mode == LoadSaveMode.LoadingVars && weapon != null)
            {
                rounds.AddOrUpdate(round, new BlastSource(null, weapon, label, quality, fromRound: true));
            }
        }

        // A bullet sets the primary hit's quality, even Normal. Its extra damage can leave that field unset.
        // Restrict the launch information to this bullet's victim and gun, including inside nested impacts.
        [ThreadStatic] internal static (Bullet? shot, Pawn? target, QualityCategory grade) bullet;

        internal static void CompleteBullet(Pawn patient, DamageInfo damage, ref ThingDef? weapon, ref int? quality)
        {
            if (bullet.target != patient || weapon == null || bullet.shot == null || bullet.shot.EquipmentDef != weapon
                || bullet.shot.Launcher != damage.Instigator || damage.WeaponLinkedHediff != null)
            {
                return;
            }
            if (LostShooter(bullet.shot))
            {
                weapon = null;
            }
            else if (damage.WeaponQuality == QualityCategory.Normal)
            {
                quality = (int)bullet.grade;
            }
        }

        // Only open while the game creates an explosion. Nested events get their own
        // scope. Take at most one matching blast, plus the bomb from a large discharge.
        [ThreadStatic] private static Creation? current;

        internal sealed class Creation
        {
            private readonly Creation? previous;
            private readonly WoundContext context;
            private readonly Map? map;
            private readonly IntVec3 cell;
            private readonly Thing? thing;
            // For a blast that names an attacker: its source, and the attacker it has to name.
            private readonly BlastSource? named;
            private readonly Thing? attacker;
            private readonly ThingDef? projectile;
            private readonly ThingDef? gun;
            private int fireBlasts;
            private DamageDef? expected;
            private float radius;

            internal Creation(WoundContext context, Map? map, IntVec3 cell, DamageDef damage, float radius = 0, Thing? thing = null)
            {
                this.context = context;
                this.map = map;
                this.cell = cell;
                this.thing = thing;
                this.radius = radius;
                expected = damage;
                previous = current;
                current = this;
            }

            private Creation(BlastSource named, Thing? attacker, Map? map, IntVec3 cell, DamageDef damage, float radius, ThingDef? projectile = null,
                ThingDef? gun = null)
                : this(WoundContext.None, map, cell, damage, radius)
            {
                this.named = named;
                this.attacker = attacker;
                this.projectile = projectile;
                this.gun = gun;
            }

            /// <summary>
            /// Match the attacker CompExplosive.Detonate will name, before it destroys the thing and clears its wick.
            /// The game credits the explosive itself if it goes off alone or an enemy of its non-player owner sets it off.
            /// </summary>
            internal static Creation? Detonating(Thing exploding, Thing? setOffBy, Map? map, DamageDef damage, float radius)
            {
                bool self = setOffBy == null || setOffBy == exploding
                    || exploding.Faction != Faction.OfPlayer && setOffBy.HostileTo(exploding.Faction);
                // A pawn's own label would identify a lost attacker who might have been hidden when the blast landed.
                if (self && exploding is Pawn)
                {
                    return null;
                }
                SavedLabel? label = LabelOf(exploding);
                // Out of a container or a pawn's hands, the game takes its place only once it is destroyed.
                IntVec3 cell = exploding.Spawned ? exploding.Position : IntVec3.Invalid;
                return label == null ? null : new Creation(new BlastSource(label, null, null, -1, fallbackOnly: self),
                    self ? exploding : setOffBy, map, cell, damage, radius);
            }

            /// <summary>A weapon that sprays fire or emits an EMP pulse, omitted from the damage. Null for no weapon.</summary>
            internal static Creation? Firing(Thing? weapon, Thing? shooter, IntVec3 cell, DamageDef damage)
            {
                if (weapon == null || shooter == null)
                {
                    return null;
                }
                return new Creation(Of(weapon.def, QualityOf(weapon)), shooter, shooter.MapHeld, cell, damage, 0);
            }

            /// <summary>
            /// Ordinary rounds carry their gun. An ability's round needs the weapon noted by <see cref="Launch"/>.
            /// </summary>
            internal static Creation? Exploding(Projectile round, QualityCategory grade)
            {
                if (round.EquipmentDef is ThingDef gun)
                {
                    var source = Of(gun, gun.HasComp<CompQuality>() ? (int)grade : -1,
                        anonymous: round.Launcher == null && !LostShooter(round));
                    bool doomsday = round is Projectile_DoomsdayRocket;
                    return new Creation(source, round.Launcher, round.Map, round.Position, doomsday ? DamageDefOf.Bomb : round.DamageDef,
                        0, round.def, gun) { fireBlasts = doomsday ? 3 : 0 };
                }
                return round is Projectile_Explosive explosive && round.Launcher != null && rounds.TryGetValue(explosive, out var weapon)
                    ? new Creation(weapon, round.Launcher, round.Map, round.Position, round.DamageDef, 0, round.def) : null;
            }

            internal void End()
            {
                if (current == this)
                {
                    current = previous;
                }
            }

            /// <param name="scaled">Combat Extended's blasts, which are larger for a stack of what exploded.</param>
            internal void Match(Explosion blast, bool scaled = false)
            {
                if (expected == null || blast.damType != expected || map == null || blast.Map != map
                    || !(named != null ? blast.instigator == attacker && blast.weapon == gun && blast.projectile == projectile : Anonymous(blast))
                    || (radius > 0 && !(scaled && named != null) && Math.Abs(blast.radius - radius) > 0.001f))
                {
                    return;
                }
                bool anyOccupiedCell = thing != null && context != WoundContext.SkyfallerImpact;
                // A doomsday rocket follows the central bomb with three fires within five cells on either axis.
                bool secondary = fireBlasts > 0 && expected == DamageDefOf.Flame;
                if (secondary ? !CellRect.CenteredOn(cell, 5).Contains(blast.Position)
                    : anyOccupiedCell ? !thing.OccupiedRect().Contains(blast.Position) : cell.IsValid && blast.Position != cell)
                {
                    return;
                }
                if (named != null)
                {
                    if (secondary)
                    {
                        fireBlasts--;
                    }
                    expected = fireBlasts > 0 ? DamageDefOf.Flame : null;
                    sources.AddOrUpdate(blast, named);
                    return;
                }
                string? name = context == WoundContext.SkyfallerImpact ? KnownObject(thing?.def.defName) : null;
                if (context == WoundContext.ShortCircuit && thing == null && expected == DamageDefOf.Flame && blast.radius > 3.5f)
                {
                    expected = DamageDefOf.Bomb;
                    radius = blast.radius * 0.3f;
                }
                else
                {
                    expected = null;
                }
                sources.AddOrUpdate(blast, new BlastSource(context, name));
            }
        }

        internal static void OnStart(Explosion blast)
        {
            sources.Remove(blast);
            current?.Match(blast);
        }

        /// <summary>A blast of Combat Extended's, which starts again after another merges into it: it keeps its source.</summary>
        internal static void OnStartScaled(Explosion blast)
        {
            if (!sources.TryGetValue(blast, out _))
            {
                if (CombatExtended.ProjectileWeapon(blast) is BlastSource fired)
                {
                    sources.AddOrUpdate(blast, fired);
                }
                else if (CombatExtended.DetonatingAmmo(blast) is Thing ammo && LabelOf(ammo) is SavedLabel label)
                {
                    // The stack is the live attacker. The label only applies once a save has dropped it.
                    sources.AddOrUpdate(blast, new BlastSource(label, null, null, -1, fallbackOnly: true));
                }
                else
                {
                    current?.Match(blast, scaled: true);
                }
            }
        }

        internal Thing? SharedAttacker(Explosion? blast)
        {
            if (combinedBy <= 0)
            {
                return null;
            }
            // Only after loading a pending merge. Never look outside its map or guess from names.
            if (shared == null && blast?.Map != null)
            {
                Thing? found = null;
                foreach (Thing candidate in blast.Map.listerThings.AllThings)
                {
                    if (candidate.thingIDNumber == combinedBy)
                    {
                        found = candidate;
                        break;
                    }
                }
                // Cache a miss too. Keep the ID across more hits and saves: zero would mean there never
                // was a shared attacker whose visibility needed checking.
                shared = new System.WeakReference<Thing?>(found);
            }
            return shared != null && shared.TryGetTarget(out Thing? by) ? by : null;
        }

        // A weapon can identify a hidden attacker. When a shared attacker can't be found, even a later
        // merge mustn't promote that weapon to one shared by different, visible shooters.
        internal string? PublicWeapon(Thing? attacker) => attacker != null || combinedBy == 0 || anonymousWeapon ? Weapon : null;

        /// <summary>What exploded, unless it is the attacker itself: two merged blasts of one ammunition stack share both.</summary>
        internal SavedLabel? ExplodedBesides(Thing? attacker) => fallbackOnly && attacker != null ? null : Exploded;

        // Read the original attribution before CE changes either explosion. A third merge must compare against
        // the facts common to the first two, even when all of those facts were lost.
        internal static BlastSource Common(Explosion a, Explosion b)
        {
            sources.TryGetValue(a, out var left);
            sources.TryGetValue(b, out var right);
            Thing? Attacker(Explosion blast, ref BlastSource? source) =>
                source?.Combined == true ? source.SharedAttacker(blast) : CombatExtended.Shooter(blast.instigator, blast.weapon, ref source);
            string? Gun(Explosion blast, BlastSource? source, Thing? attacker)
            {
                if (source?.Combined == true || source?.Weapon != null || source?.Exploded != null)
                {
                    return source.PublicWeapon(attacker);
                }
                return blast.weapon == attacker?.def ? null : blast.weapon?.defName;
            }

            Thing? first = Attacker(a, ref left);
            Thing? second = Attacker(b, ref right);
            Thing? by = first == second ? first : null;
            SavedLabel? exploded = left?.Exploded != null && SavedLabel.Same(left.Exploded, right?.Exploded) ? left.Exploded : null;
            string? weapon = Gun(a, left, first);
            // If there's no shared shooter, there won't be a visibility check on them when the damage lands.
            bool sameGun = weapon != null && weapon == Gun(b, right, second) && (by != null
                || !(first is Pawn p && p.IsHiddenFromPlayer() || second is Pawn q && q.IsHiddenFromPlayer()));
            return new BlastSource(exploded, sameGun ? weapon : null, sameGun ? left?.WeaponLabel ?? a.weapon?.label : null,
                sameGun && left != null && left.Quality == right?.Quality ? left.Quality : -1,
                fallbackOnly: exploded != null && (left?.fallbackOnly == true || right?.fallbackOnly == true))
            {
                combinedBy = by?.thingIDNumber ?? 0,
                shared = by != null ? new System.WeakReference<Thing?>(by) : null
            };
        }

        /// <summary>
        /// For the blast that is left. The other keeps its own source until the game removes it: it can be in the middle of a
        /// cell, having just set off the ammunition whose blast takes it over, with others there still to hit.
        /// </summary>
        internal static void OnMerge(Explosion merged, BlastSource common) => sources.AddOrUpdate(merged, common);
    }

    internal static partial class Patches
    {
        [HarmonyPatch(typeof(RoofCollapserImmediate), "DropRoofInCellPhaseOne")]
        private static class FallingRoof
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Map map, IntVec3 c, out int __state)
            {
                __state = 0;
                try { __state = ActionContexts.BeginRoof(map, c); }
                catch (Exception e) { WoundCauses.ReportOnce("roof collapse", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(ref int __state)
            {
                ActionContexts.PopTo(__state);
                __state = 0;
            }
            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(WeatherEvent_LightningStrike), nameof(WeatherEvent_LightningStrike.DoStrike))]
        private static class Lightning
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Map map, IntVec3 strikeLoc, out BlastSource.Creation? __state) =>
                __state = new BlastSource.Creation(WoundContext.Lightning, map, strikeLoc, DamageDefOf.Flame, 1.9f);
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ShortCircuitUtility), "DrainBatteriesAndCauseExplosion")]
        private static class Discharge
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Building culprit, out BlastSource.Creation? __state)
            {
                __state = null;
                try { __state = new BlastSource.Creation(WoundContext.ShortCircuit, culprit.Map, culprit.Position, DamageDefOf.Flame); }
                catch (Exception e) { WoundCauses.ReportOnce("short circuit", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ShortCircuitUtility), nameof(ShortCircuitUtility.TryShortCircuitInRain))]
        private static class RainShort
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Thing thing, out BlastSource.Creation? __state)
            {
                __state = null;
                try { __state = new BlastSource.Creation(WoundContext.ShortCircuit, thing.Map, thing.Position, DamageDefOf.Flame, 1.9f, thing); }
                catch (Exception e) { WoundCauses.ReportOnce("rain short circuit", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Building_Battery), "Tick")]
        private static class Battery
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Building_Battery __instance, int ___ticksToExplode, out BlastSource.Creation? __state)
            {
                __state = null;
                if (___ticksToExplode != 1)
                {
                    return;
                }
                try
                {
                    __state = new BlastSource.Creation(WoundContext.BatteryExplosion, __instance.MapHeld, __instance.PositionHeld,
                        DamageDefOf.Flame, thing: __instance.Spawned ? __instance : null);
                }
                catch (Exception e) { WoundCauses.ReportOnce("battery explosion", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Skyfaller), "Impact")]
        private static class Impact
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Skyfaller __instance, out BlastSource.Creation? __state)
            {
                __state = null;
                try
                {
                    var props = __instance.def.skyfaller;
                    if (props.CausesExplosion)
                    {
                        __state = new BlastSource.Creation(WoundContext.SkyfallerImpact, __instance.Map, __instance.Position,
                            props.explosionDamage, props.explosionRadius, __instance);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("skyfaller impact", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ScenPart_OnPawnDeathExplode), nameof(ScenPart_OnPawnDeathExplode.Notify_PawnDied))]
        private static class DeathExplosion
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Corpse corpse, float ___radius, DamageDef ___damage, out BlastSource.Creation? __state)
            {
                __state = null;
                try
                {
                    if (corpse?.Spawned == true)
                    {
                        __state = new BlastSource.Creation(WoundContext.DeathExplosion, corpse.Map, corpse.Position, ___damage, ___radius);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("explosion on death", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        // Traps, shells, turrets and anything else that explodes when damaged. The game blames whoever set it off, or the
        // thing itself where no one did, or where it isn't the colony's and an enemy of its faction did.
        [HarmonyPatch(typeof(CompExplosive), "Detonate")]
        private static class Detonation
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompExplosive __instance, Thing ___instigator, Map map, out BlastSource.Creation? __state)
            {
                __state = null;
                try { __state = BlastSource.Creation.Detonating(__instance.parent, ___instigator, map, __instance.Props.explosiveDamageType, __instance.ExplosiveRadius()); }
                catch (Exception e) { WoundCauses.ReportOnce("detonation", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        // The burner of a hellcat rifle or an incinerator (Anomaly), and with Odyssey too of a unique weapon, by its def or
        // a trait. A pawn's own ability to spew fire (Biotech) uses the same effect with no weapon.
        [HarmonyPatch(typeof(CompAbilityEffect_FireSpew), nameof(CompAbilityEffect_FireSpew.Apply), typeof(LocalTargetInfo), typeof(LocalTargetInfo))]
        private static class Burner
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompAbilityEffect_FireSpew __instance, LocalTargetInfo target, out BlastSource.Creation? __state)
            {
                __state = null;
                try
                {
                    Ability ability = __instance.parent;
                    __state = BlastSource.Creation.Firing(WeaponOf(ability), ability.pawn, target.Cell, DamageDefOf.Flame);
                }
                catch (Exception e) { WoundCauses.ReportOnce("burner", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        // The grenade and incendiary launchers of unique weapons (Odyssey). The game gives their round no weapon. A pawn's
        // own ability to launch something, such as a piercing spine (Biotech), uses the same effect with no weapon.
        [HarmonyPatch(typeof(CompAbilityEffect_LaunchProjectile), nameof(CompAbilityEffect_LaunchProjectile.Apply), typeof(LocalTargetInfo), typeof(LocalTargetInfo))]
        private static class WeaponLauncher
        {
            // Before it fires: a mod's weapon can be used up by it.
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompAbilityEffect_LaunchProjectile __instance, LocalTargetInfo __0, out BlastSource.Launch? __state)
            {
                __state = null;
                try
                {
                    Ability ability = __instance.parent;
                    __state = BlastSource.Launch.Begin(WeaponOf(ability), ability.pawn, __instance.Props.projectileDef, __0);
                }
                catch (Exception e) { WoundCauses.ReportOnce("weapon launcher", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(bool __runOriginal, BlastSource.Launch? __state)
            {
                try { __state?.End(__runOriginal); }
                catch (Exception e) { WoundCauses.ReportOnce("weapon launcher", e); }
            }
            private static void Finalizer(BlastSource.Launch? __state) => __state?.End(false);
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch), typeof(Thing), typeof(UnityEngine.Vector3), typeof(LocalTargetInfo),
            typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef))]
        private static class RoundLaunched
        {
            private static void Postfix(Projectile __instance, bool __runOriginal)
            {
                try { if (__runOriginal) BlastSource.Launch.Fired(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("launched round", e); }
            }
        }

        [HarmonyPatch(typeof(Bullet), "Impact")]
        private static class BulletImpact
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Bullet __instance, Thing __0, QualityCategory ___equipmentQuality,
                out (Bullet?, Pawn?, QualityCategory) __state)
            {
                __state = BlastSource.bullet;
                BlastSource.bullet = (__instance, __0 as Pawn, ___equipmentQuality);
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix((Bullet?, Pawn?, QualityCategory) __state) => BlastSource.bullet = __state;
            private static void Finalizer((Bullet?, Pawn?, QualityCategory) __state) => BlastSource.bullet = __state;
        }

        [HarmonyPatch]
        private static class RoundExplodes
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Projectile_Explosive), "Explode");
                yield return AccessTools.Method(typeof(Projectile_DoomsdayRocket), "Impact");
                yield return AccessTools.Method(typeof(Projectile_HellsphereCannon), "Impact");
            }

            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Projectile __instance, QualityCategory ___equipmentQuality, out BlastSource.Creation? __state)
            {
                __state = null;
                try { __state = BlastSource.Creation.Exploding(__instance, ___equipmentQuality); }
                catch (Exception e) { WoundCauses.ReportOnce("launched round", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.ExposeData))]
        private static class RoundSaved
        {
            private static void Postfix(Projectile __instance)
            {
                try { BlastSource.ExposeRound(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("saving a launched round", e); }
            }
        }

        /// <summary>The weapon in the pawn's hands that gives it this very ability, or null.</summary>
        private static ThingWithComps? WeaponOf(Ability ability)
        {
            var held = ability.pawn?.equipment?.AllEquipmentListForReading;
            for (int i = 0; held != null && i < held.Count; i++)
            {
                if (held[i].GetComp<CompEquippableAbility>()?.AbilityForReading == ability)
                {
                    return held[i];
                }
            }
            return null;
        }

        // The scorcher's mini-flameblaster (Biotech).
        [HarmonyPatch(typeof(Verb_SpewFire), "TryCastShot")]
        private static class FlameSpray
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Verb_SpewFire __instance, out BlastSource.Creation? __state)
            {
                __state = null;
                try
                {
                    Thing caster = __instance.caster;
                    if (caster != null)
                    {
                        __state = BlastSource.Creation.Firing(__instance.EquipmentSource, caster, caster.Position, DamageDefOf.Flame);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("flame spray", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation? __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation? __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Explosion), nameof(Explosion.StartExplosion))]
        private static class BlastCreated
        {
            private static void Prefix(Explosion __instance)
            {
                try { BlastSource.OnStart(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("explosion source", e); }
            }
        }

        [HarmonyPatch(typeof(Explosion), nameof(Explosion.ExposeData))]
        private static class BlastSaved
        {
            private static void Postfix(Explosion __instance)
            {
                try { BlastSource.Expose(__instance); }
                catch (Exception e) { WoundCauses.ReportOnce("saving explosion source", e); }
            }
        }

        [HarmonyPatch(typeof(DamageWorker), "ExplosionDamageThing")]
        private static class BlastDamage
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Explosion explosion, Thing t, out int __state)
            {
                __state = 0;
                try { __state = BlastSource.OnDamage(explosion, t); }
                catch (Exception e) { WoundCauses.ReportOnce("explosion damage", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(ref int __state)
            {
                ActionContexts.PopTo(__state);
                __state = 0;
            }
            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }
    }
}
