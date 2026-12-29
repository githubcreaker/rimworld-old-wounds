using System;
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
        internal readonly string SkyfallerDef;

        // A blast whose damage names only who set it off or fired it: the thing that exploded, such as an IED trap, or the
        // weapon, such as a hellcat rifle's burner. The context is None, as the attacker is the cause.
        internal readonly SavedLabel Exploded;
        internal readonly string Weapon;
        internal readonly string WeaponLabel;
        internal readonly int Quality = -1;
        // When the explosive itself is the attacker, its label is needed only if the game loses that reference.
        private readonly bool fallbackOnly;

        private BlastSource(WoundContext context, string skyfallerDef)
        {
            Context = context;
            SkyfallerDef = skyfallerDef;
        }

        private BlastSource(SavedLabel exploded, string weapon, string weaponLabel, int quality, bool fallbackOnly = false)
        {
            Exploded = exploded;
            Weapon = weapon;
            WeaponLabel = weaponLabel;
            Quality = quality;
            this.fallbackOnly = fallbackOnly;
        }

        internal bool HasAttacker => Context == WoundContext.None;

        internal static bool IsBlast(WoundContext context) => context is WoundContext.Lightning
            or WoundContext.ShortCircuit or WoundContext.BatteryExplosion or WoundContext.SkyfallerImpact or WoundContext.DeathExplosion;

        // The incoming def is public. Never inspect the cargo, the obelisk subtype or a
        // mod's private identifiers. Other incoming objects get a generic description.
        internal static string ImpactKey(string name) => name switch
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

        private static string KnownObject(string name) => ImpactKey(name) != null ? name : null;

        private static bool Anonymous(Explosion blast) =>
            blast.instigator == null && blast.weapon == null && blast.projectile == null && blast.intendedTarget == null;

        private static bool NamesOnlyAttacker(Explosion blast) =>
            blast.instigator != null && blast.weapon == null && blast.projectile == null;

        // The game saves no reference to an attacker who has died or a fire that has gone out, so the loaded blast can have
        // lost its attacker. What exploded still holds, and tells nothing of who set it off. A weapon could tell what a
        // hidden attacker was, so without the attacker it isn't named.
        private static bool Holds(BlastSource source, Explosion blast) => !source.HasAttacker || source.fallbackOnly ? Anonymous(blast)
            : NamesOnlyAttacker(blast) || source.Exploded != null && Anonymous(blast);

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
            string name = source?.SkyfallerDef;
            if (context == WoundContext.SkyfallerImpact)
            {
                Scribe_Values.Look(ref name, "oldWoundsIncoming");
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                sources.AddOrUpdate(blast, new BlastSource(context, KnownObject(name)));
            }
        }

        private static void ExposeNamed(Explosion blast, BlastSource source)
        {
            // Scribe drops a destroyed attacker. Only then does the backup label become an ordinary source on reload.
            if (Scribe.mode == LoadSaveMode.Saving && source?.fallbackOnly == true && blast.instigator is { Destroyed: false })
            {
                return;
            }
            SavedLabel exploded = source?.Exploded;
            string weapon = source?.Weapon, weaponLabel = source?.WeaponLabel;
            int quality = source?.Quality ?? -1;
            SavedLabel.Look(ref exploded, "oldWoundsExploded");
            Scribe_Values.Look(ref weapon, "oldWoundsWeapon");
            Scribe_Values.Look(ref weaponLabel, "oldWoundsWeaponLabel");
            Scribe_Values.Look(ref quality, "oldWoundsWeaponQuality", -1);
            if (Scribe.mode == LoadSaveMode.LoadingVars && (exploded != null || weapon != null))
            {
                sources.AddOrUpdate(blast, new BlastSource(exploded, weapon, weaponLabel, quality));
            }
        }

        // Only open while the game creates an explosion. Nested events get their own
        // scope. Take at most one matching blast, plus the bomb from a large discharge.
        [ThreadStatic] private static Creation current;

        internal sealed class Creation
        {
            private readonly Creation previous;
            private readonly WoundContext context;
            private readonly Map map;
            private readonly IntVec3 cell;
            private readonly Thing thing;
            // For a blast that names an attacker: its source, and the attacker it has to name.
            private readonly BlastSource named;
            private readonly Thing attacker;
            private DamageDef expected;
            private float radius;

            internal Creation(WoundContext context, Map map, IntVec3 cell, DamageDef damage, float radius = 0, Thing thing = null)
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

            private Creation(BlastSource named, Thing attacker, Map map, IntVec3 cell, DamageDef damage, float radius)
                : this(WoundContext.None, map, cell, damage, radius)
            {
                this.named = named;
                this.attacker = attacker;
            }

            /// <summary>
            /// Match the attacker CompExplosive.Detonate will name, before it destroys the thing and clears its wick.
            /// The game credits the explosive itself if it goes off alone or an enemy of its non-player owner sets it off.
            /// </summary>
            internal static Creation Detonating(Thing exploding, Thing setOffBy, Map map, DamageDef damage, float radius)
            {
                bool self = setOffBy == null || setOffBy == exploding
                    || exploding.Faction != Faction.OfPlayer && setOffBy.HostileTo(exploding.Faction);
                // A pawn's own label would identify a lost attacker who might have been hidden when the blast landed.
                if (self && exploding is Pawn)
                {
                    return null;
                }
                // By its defs alone: its own label can hold how damaged it is.
                SavedLabel label = exploding is Pawn pawn ? pawn.IsHiddenFromPlayer() ? null : SavedLabel.Of(pawn)
                    : SavedLabel.Of(exploding.def, exploding.Stuff);
                // Out of a container or a pawn's hands, the game takes its place only once it is destroyed.
                IntVec3 cell = exploding.Spawned ? exploding.Position : IntVec3.Invalid;
                return label == null ? null : new Creation(new BlastSource(label, null, null, -1, fallbackOnly: self),
                    self ? exploding : setOffBy, map, cell, damage, radius);
            }

            /// <summary>A weapon that sprays fire, whose damage the game deals without naming it; null for no weapon.</summary>
            internal static Creation Firing(Thing weapon, Thing shooter, IntVec3 cell, DamageDef damage)
            {
                if (weapon == null || shooter == null)
                {
                    return null;
                }
                int quality = weapon.TryGetQuality(out QualityCategory category) ? (int)category : -1;
                return new Creation(new BlastSource(null, weapon.def.defName, weapon.def.label, quality), shooter, shooter.MapHeld, cell, damage, 0);
            }

            internal void End()
            {
                if (current == this)
                {
                    current = previous;
                }
            }

            internal void Match(Explosion blast)
            {
                if (expected == null || blast.damType != expected || map == null || blast.Map != map
                    || !(named != null ? NamesOnlyAttacker(blast) && blast.instigator == attacker : Anonymous(blast))
                    || (radius > 0 && Math.Abs(blast.radius - radius) > 0.001f))
                {
                    return;
                }
                bool anyOccupiedCell = thing != null && context != WoundContext.SkyfallerImpact;
                if (anyOccupiedCell ? !thing.OccupiedRect().Contains(blast.Position) : cell.IsValid && blast.Position != cell)
                {
                    return;
                }
                if (named != null)
                {
                    expected = null;
                    sources.AddOrUpdate(blast, named);
                    return;
                }
                string name = context == WoundContext.SkyfallerImpact ? KnownObject(thing.def.defName) : null;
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
            private static void Prefix(Map map, IntVec3 strikeLoc, out BlastSource.Creation __state) =>
                __state = new BlastSource.Creation(WoundContext.Lightning, map, strikeLoc, DamageDefOf.Flame, 1.9f);
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ShortCircuitUtility), "DrainBatteriesAndCauseExplosion")]
        private static class Discharge
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Building culprit, out BlastSource.Creation __state)
            {
                __state = null;
                try { __state = new BlastSource.Creation(WoundContext.ShortCircuit, culprit.Map, culprit.Position, DamageDefOf.Flame); }
                catch (Exception e) { WoundCauses.ReportOnce("short circuit", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ShortCircuitUtility), nameof(ShortCircuitUtility.TryShortCircuitInRain))]
        private static class RainShort
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Thing thing, out BlastSource.Creation __state)
            {
                __state = null;
                try { __state = new BlastSource.Creation(WoundContext.ShortCircuit, thing.Map, thing.Position, DamageDefOf.Flame, 1.9f, thing); }
                catch (Exception e) { WoundCauses.ReportOnce("rain short circuit", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Building_Battery), "Tick")]
        private static class Battery
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Building_Battery __instance, int ___ticksToExplode, out BlastSource.Creation __state)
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
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        [HarmonyPatch(typeof(Skyfaller), "Impact")]
        private static class Impact
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Skyfaller __instance, out BlastSource.Creation __state)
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
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        [HarmonyPatch(typeof(ScenPart_OnPawnDeathExplode), nameof(ScenPart_OnPawnDeathExplode.Notify_PawnDied))]
        private static class DeathExplosion
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Corpse corpse, float ___radius, DamageDef ___damage, out BlastSource.Creation __state)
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
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        // Traps, shells, turrets and anything else that explodes when damaged. The game blames whoever set it off, or the
        // thing itself where no one did, or where it isn't the colony's and an enemy of its faction did.
        [HarmonyPatch(typeof(CompExplosive), "Detonate")]
        private static class Detonation
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompExplosive __instance, Thing ___instigator, Map map, out BlastSource.Creation __state)
            {
                __state = null;
                try { __state = BlastSource.Creation.Detonating(__instance.parent, ___instigator, map, __instance.Props.explosiveDamageType, __instance.ExplosiveRadius()); }
                catch (Exception e) { WoundCauses.ReportOnce("detonation", e); }
            }
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
        }

        // The burner of a hellcat rifle or an incinerator (Anomaly), and with Odyssey too of a unique weapon, by its def or
        // a trait. A pawn's own ability to spew fire (Biotech) uses the same effect with no weapon.
        [HarmonyPatch(typeof(CompAbilityEffect_FireSpew), nameof(CompAbilityEffect_FireSpew.Apply), typeof(LocalTargetInfo), typeof(LocalTargetInfo))]
        private static class Burner
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(CompAbilityEffect_FireSpew __instance, LocalTargetInfo target, out BlastSource.Creation __state)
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
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();

            /// <summary>The weapon in the pawn's hands that gives it this very ability, or null.</summary>
            private static Thing WeaponOf(Ability ability)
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
        }

        // The scorcher's mini-flameblaster (Biotech).
        [HarmonyPatch(typeof(Verb_SpewFire), "TryCastShot")]
        private static class FlameSpray
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Verb_SpewFire __instance, out BlastSource.Creation __state)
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
            private static void Postfix(BlastSource.Creation __state) => __state?.End();
            private static void Finalizer(BlastSource.Creation __state) => __state?.End();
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
