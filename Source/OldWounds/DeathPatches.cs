using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Utility;
using Verse;
using Verse.AI;

namespace OldWounds
{
    // These actions can injure a pawn as it dies or change a corpse long after the
    // killing hit. Identify the action here and match the individual wound in ActionContexts.
    internal static partial class Patches
    {
        [HarmonyPatch(typeof(Corpse), "IngestedCalculateAmounts")]
        private static class CorpseEaten
        {
            private static void Prefix(Corpse __instance, Pawn ingester, out int __state)
            {
                __state = 0;
                try
                {
                    if (ingester != null && __instance.InnerPawn is Pawn pawn && pawn.Dead)
                    {
                        __state = ActionContexts.Push(WoundContext.CorpseEaten, pawn, source: ingester);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("corpse ingestion", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(Hediff), "DoMTBDeath")]
        private static class LuciferiumDeath
        {
            private static void Prefix(Hediff __instance, out int __state)
            {
                __state = 0;
                try
                {
                    // The need can disappear when the pawn dies. Read its stage and the
                    // brain before that, but accept only a loss after death.
                    if (__instance.def?.defName == "LuciferiumAddiction" && __instance.Visible
                        && __instance.CurStage?.mtbDeathDestroysBrain == true && !__instance.pawn.Dead
                        && __instance.pawn.health.hediffSet.GetBrain() is BodyPartRecord brain)
                    {
                        __state = ActionContexts.Push(WoundContext.Luciferium, __instance.pawn, part: brain);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("luciferium need", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(HediffComp_DissolveGearOnDeath), nameof(HediffComp_DissolveGearOnDeath.Notify_PawnDied))]
        private static class DeathAcidifier
        {
            private static void Prefix(HediffComp_DissolveGearOnDeath __instance, out int __state)
            {
                __state = 0;
                try
                {
                    if (__instance.parent?.def?.defName == "DeathAcidifier" && __instance.parent.Visible
                        && __instance.Props.injuryCreatedOnDeath?.defName == "ChemicalBurn" && __instance.Pawn.Dead)
                    {
                        __state = ActionContexts.Push(WoundContext.DeathAcidifier, __instance.Pawn);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("death acidifier", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(JobDriver_ExtractSkull), "MakeNewToils")]
        private static class SkullExtraction
        {
            private static void Postfix(JobDriver_ExtractSkull __instance, ref IEnumerable<Toil> __result)
            {
                if (__result != null)
                {
                    __result = WithExtraction(__instance, __result);
                }
            }

            // The iterator returns before the job runs. Only the final action is
            // bound to this driver. Resolve its target when the action starts.
            private static IEnumerable<Toil> WithExtraction(JobDriver_ExtractSkull driver, IEnumerable<Toil> toils)
            {
                foreach (Toil toil in toils)
                {
                    Action init = toil?.initAction;
                    if (init?.Target == driver)
                    {
                        toil.initAction = () =>
                        {
                            int token = 0;
                            try
                            {
                                if (driver.job?.targetA.Thing is Corpse body && body.InnerPawn is Pawn pawn && pawn.Dead)
                                {
                                    token = ActionContexts.Push(WoundContext.SkullExtraction, pawn, source: driver.pawn);
                                }
                            }
                            catch (Exception e) { WoundCauses.ReportOnce("skull extraction", e); }
                            try { init(); }
                            finally { ActionContexts.PopTo(token); }
                        };
                    }
                    yield return toil;
                }
            }
        }

        [HarmonyPatch(typeof(Building_SubcoreScanner), "KillOccupant")]
        private static class Ripscanner
        {
            private static void Prefix(Building_SubcoreScanner __instance, out int __state)
            {
                __state = 0;
                try
                {
                    if (__instance.DestroyOccupantBrain && __instance.Occupant is Pawn pawn
                        && pawn.health.hediffSet.GetBrain() is BodyPartRecord brain)
                    {
                        __state = ActionContexts.Push(WoundContext.Ripscanner, pawn, part: brain);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("ripscanner", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(CompMechPowerCell), "KillPowerProcessor")]
        private static class PowerCell
        {
            private static void Prefix(CompMechPowerCell __instance, out int __state)
            {
                __state = 0;
                try
                {
                    if (__instance.parent is Pawn pawn && __instance.PowerTicksLeft <= 0 && __instance.Props.killWhenDepleted)
                    {
                        __state = ActionContexts.Push(WoundContext.PowerCellDepleted, pawn);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("power cell", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(CompHarbingerTreeConsumable), "GetNutritionFromCorpse")]
        private static class HarbingerTreeFeeding
        {
            private static void Prefix(Corpse corpse, bool applyDigestion, out int __state)
            {
                __state = 0;
                try
                {
                    if (applyDigestion && corpse?.InnerPawn is Pawn pawn && pawn.Dead)
                    {
                        __state = ActionContexts.Push(WoundContext.HarbingerTree, pawn);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("harbinger tree", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(VoidAwakeningUtility), nameof(VoidAwakeningUtility.KillAllFreeEntities))]
        private static class VoidAwakening
        {
            private static void Prefix(Map map, out int __state)
            {
                __state = 0;
                try { __state = ActionContexts.BeginVoidAwakening(map); }
                catch (Exception e) { WoundCauses.ReportOnce("Void Awakening", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }
    }
}
