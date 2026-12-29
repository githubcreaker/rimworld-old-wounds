using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace OldWounds
{
    internal static partial class Patches
    {
        // The extraction isn't a medical bill. Only the action bound to the job driver
        // performs the extraction. Leave the movement and waiting actions alone.
        [HarmonyPatch(typeof(JobDriver_ExtractBioferrite), "MakeNewToils")]
        private static class BioferriteExtraction
        {
            private static void Postfix(JobDriver_ExtractBioferrite __instance, ref IEnumerable<Toil> __result)
            {
                if (__result != null)
                {
                    __result = WithExtraction(__instance, __result);
                }
            }

            private static IEnumerable<Toil> WithExtraction(JobDriver_ExtractBioferrite driver, IEnumerable<Toil> toils)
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
                                if (driver.job?.targetA.Thing is Building_HoldingPlatform platform)
                                {
                                    token = ActionContexts.BeginPlatformAction(WoundContext.BioferriteExtraction, platform, driver.pawn);
                                }
                            }
                            catch (Exception e) { WoundCauses.ReportOnce("bioferrite extraction", e); }
                            try { init(); }
                            finally { ActionContexts.PopTo(token); }
                        };
                    }
                    yield return toil;
                }
            }
        }

        [HarmonyPatch(typeof(Building_HoldingPlatform), "Tick")]
        private static class Electroharvester
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Building_HoldingPlatform __instance, out int __state)
            {
                __state = 0;
                try { __state = ActionContexts.BeginPlatformAction(WoundContext.Electroharvester, __instance); }
                catch (Exception e) { WoundCauses.ReportOnce("electroharvester", e); }
            }

            // End before other mods' postfixes can deal unrelated damage. Keep the
            // finalizer for an exception in the original method.
            [HarmonyPriority(Priority.First)]
            private static void Postfix(ref int __state)
            {
                ActionContexts.PopTo(__state);
                __state = 0;
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        // The disease is removed before the organ is destroyed. Remember only the
        // affected part, never how the pawn acquired the disease or when it began.
        // A heart's decay kills first, and the game then adds the decayed organ to the body.
        [HarmonyPatch(typeof(HediffComp_DestroyOrgan), "DoDecayEffect")]
        private static class OrganDecay
        {
            private static void Prefix(HediffComp_DestroyOrgan __instance, out int __state)
            {
                __state = 0;
                try
                {
                    Hediff disease = __instance.parent;
                    if (disease?.Part != null && disease.pawn != null && disease.Visible
                        && (disease.def == HediffDefOf.OrganDecay || disease.def == HediffDefOf.OrganDecayCreepjoiner))
                    {
                        __state = ActionContexts.Push(WoundContext.OrganDecay, disease.pawn, part: disease.Part);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("organ decay", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(JobDriver_Blind), nameof(JobDriver_Blind.Blind))]
        private static class Blinding
        {
            private static void Prefix(Pawn pawn, Pawn doer, out int __state) =>
                __state = Ritual(WoundContext.Blinding, pawn, performer: doer);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        // Scarify gets a patient and a part, but no doer. Carry the driver only while its own toil
        // is executing. A direct call, including one from another mod, need not have a performer.
        [ThreadStatic] private static JobDriver_Scarify scarifying;

        [HarmonyPatch(typeof(JobDriver_Scarify), "MakeNewToils")]
        private static class ScarificationJob
        {
            private static void Postfix(JobDriver_Scarify __instance, ref IEnumerable<Toil> __result)
            {
                if (__result != null)
                {
                    __result = WithDriver(__instance, __result);
                }
            }

            private static IEnumerable<Toil> WithDriver(JobDriver_Scarify driver, IEnumerable<Toil> toils)
            {
                foreach (Toil toil in toils)
                {
                    Action init = toil?.initAction;
                    if (init != null)
                    {
                        toil.initAction = () =>
                        {
                            JobDriver_Scarify previous = scarifying;
                            scarifying = driver;
                            try { init(); }
                            finally { scarifying = previous; }
                        };
                    }
                    yield return toil;
                }
            }
        }

        [HarmonyPatch(typeof(JobDriver_Scarify), nameof(JobDriver_Scarify.Scarify))]
        private static class Scarification
        {
            private static void Prefix(Pawn pawn, BodyPartRecord part, out int __state)
            {
                __state = 0;
                try
                {
                    if (pawn != null && pawn == redressed)
                    {
                        __state = ActionContexts.PushOldScar(pawn, part);
                        return;
                    }
                    Pawn doer = scarifying?.job?.targetA.Thing == pawn ? scarifying?.pawn : null;
                    __state = Ritual(WoundContext.Scarification, pawn, part, doer);
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("scarification", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        // The game brings back a pawn who left the map as a new visitor, raider or quest pawn, and gives them the scars
        // their ideoligion asks for by then. They got those while away, so the moment the game adds them isn't their date.
        [ThreadStatic] private static Pawn redressed;

        [HarmonyPatch(typeof(PawnGenerator), nameof(PawnGenerator.RedressPawn))]
        private static class ReturningPawn
        {
            private static void Prefix(Pawn pawn, out Pawn __state)
            {
                __state = redressed;
                redressed = pawn;
            }

            // Where another mod's prefix skipped this one, the mark isn't this pawn's to end.
            private static void Finalizer(Pawn pawn, Pawn __state)
            {
                if (redressed == pawn)
                {
                    redressed = __state;
                }
            }
        }

        private static int Ritual(WoundContext context, Pawn patient, BodyPartRecord part = null, Pawn performer = null, PsychicRitual ritual = null)
        {
            try
            {
                if (patient == null)
                {
                    return 0;
                }
                if (context == WoundContext.PsychicRitual)
                {
                    part = patient.health.hediffSet.GetBrain();
                }
                return ActionContexts.PushRitual(context, patient, part, performer, ritual?.def);
            }
            catch (Exception e)
            {
                WoundCauses.ReportOnce("ritual", e);
                return 0;
            }
        }

        [HarmonyPatch(typeof(PsychicRitualToil_Chronophagy), "AgePawn")]
        private static class Chronophagy
        {
            private static void Prefix(PsychicRitual psychicRitual, Pawn pawn, out int __state) =>
                __state = Ritual(WoundContext.PsychicRitual, pawn, ritual: psychicRitual);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch]
        private static class PsychicOutcome
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(PsychicRitualToil_Philophagy), "ApplyOutcome");
                yield return AccessTools.Method(typeof(PsychicRitualToil_Psychophagy), "ApplyOutcome");
            }

            private static void Prefix(PsychicRitual psychicRitual, Pawn target, out int __state) =>
                __state = Ritual(WoundContext.PsychicRitual, target, ritual: psychicRitual);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch]
        private static class Refugee
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(DownedRefugeeQuestUtility), nameof(DownedRefugeeQuestUtility.GenerateRefugee));
                yield return AccessTools.DeclaredMethod(typeof(GenStep_DownedRefugee), "ScatterAt");
                yield return AccessTools.DeclaredMethod(typeof(ThingSetMaker_RefugeePod), "Generate",
                    new[] { typeof(ThingSetMakerParams), typeof(List<Thing>) });
            }

            private static void Prefix(out int __state)
            {
                __state = 0;
                try { __state = ActionContexts.BeginRescue(); }
                catch (Exception e) { WoundCauses.ReportOnce("refugee", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(QuestPart_DamageUntilDowned), nameof(QuestPart_DamageUntilDowned.Notify_QuestSignalReceived))]
        private static class QuestInjuries
        {
            private static void Prefix(QuestPart_DamageUntilDowned __instance, Signal signal, out int __state)
            {
                __state = 0;
                try
                {
                    if (signal.tag == __instance.inSignal)
                    {
                        __state = ActionContexts.BeginQuest(__instance.pawns);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("quest", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        // The tutorial downs its raider for the player once a colonist is down.
        [HarmonyPatch(typeof(Instruction_DownRaider), nameof(Instruction_DownRaider.LessonUpdate))]
        private static class TutorialRaider
        {
            private static void Prefix(out int __state) => __state = ActionContexts.BeginTutorial();

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(Hediff_DarknessExposure), nameof(Hediff_DarknessExposure.TickInterval))]
        private static class DarknessAttack
        {
            private static void Prefix(Hediff_DarknessExposure __instance, out int __state) =>
                __state = ActionContexts.BeginDarkness(__instance.pawn);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        // The casket is off the map by the time its occupants take damage. Only destruction
        // calls the downing helper. Deconstruction and ordinary ejection release them safely.
        [HarmonyPatch(typeof(Building_Casket), nameof(Building_Casket.Destroy))]
        private static class CasketDestruction
        {
            private static void Prefix(Building_Casket __instance, DestroyMode mode, out int __state)
            {
                __state = 0;
                try
                {
                    if (mode == DestroyMode.KillFinalize && __instance is Building_CryptosleepCasket casket)
                    {
                        __state = ActionContexts.BeginCasket(casket);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("casket", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        [HarmonyPatch(typeof(JobDriver_Fish), "CompleteFishingToil")]
        private static class FishingJob
        {
            private static void Postfix(JobDriver_Fish __instance, Toil __result)
            {
                Action finish = __result?.initAction;
                if (finish != null)
                {
                    __result.initAction = () => FishingInjury.Run(__instance.pawn, finish);
                }
            }
        }

        [HarmonyPatch(typeof(FishingUtility), nameof(FishingUtility.GetNegativeFishingOutcomes))]
        private static class FishingOutcomes
        {
            private static void Postfix(Pawn pawn, List<NegativeFishingOutcomeDef> __result)
            {
                try { FishingInjury.Candidates(pawn, __result); }
                catch (Exception e) { WoundCauses.ReportOnce("fishing outcomes", e); }
            }
        }

        [HarmonyPatch]
        private static class DowningInjuries
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(HealthUtility), nameof(HealthUtility.DamageUntilDowned));
                yield return AccessTools.Method(typeof(HealthUtility), nameof(HealthUtility.DamageLegsUntilIncapableOfMoving));
            }

            private static void Prefix(Pawn p, MethodBase __originalMethod, out int __state)
            {
                __state = 0;
                try { __state = ActionContexts.PushInjuries(p, __originalMethod.Name == nameof(HealthUtility.DamageUntilDowned)); }
                catch (Exception e) { WoundCauses.ReportOnce("downing injuries", e); }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }
    }
}
