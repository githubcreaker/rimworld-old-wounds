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

        internal readonly WoundContext Context;
        internal readonly string SkyfallerDef;

        private BlastSource(WoundContext context, string skyfallerDef)
        {
            Context = context;
            SkyfallerDef = skyfallerDef;
        }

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
            _ => null
        };

        private static string KnownObject(string name) => ImpactKey(name) != null ? name : null;

        private static bool Anonymous(Explosion blast) =>
            blast.instigator == null && blast.weapon == null && blast.projectile == null && blast.intendedTarget == null;

        internal static int OnDamage(Explosion blast, Thing target)
        {
            if (target is Pawn pawn && sources.TryGetValue(blast, out var source) && Anonymous(blast))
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
                    || !Anonymous(blast) || (radius > 0 && Math.Abs(blast.radius - radius) > 0.001f))
                {
                    return;
                }
                bool anyOccupiedCell = thing != null && context != WoundContext.SkyfallerImpact;
                if (anyOccupiedCell ? !thing.OccupiedRect().Contains(blast.Position) : cell.IsValid && blast.Position != cell)
                {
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
