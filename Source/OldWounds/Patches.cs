using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The mod's Harmony patches: prefixes, postfixes and finalizers only, no transpilers (DESIGN.md, section 4.8).
    /// Each catches its own exceptions and logs each kind once, so a fault in the mod never stops the game's own code.
    /// </summary>
    internal static partial class Patches
    {
        /// <summary>The patch classes below, each marked <c>[HarmonyPatch]</c>.</summary>
        internal static IEnumerable<Type> Classes =>
            typeof(Patches).GetNestedTypes(BindingFlags.NonPublic).Where(type => type.IsDefined(typeof(HarmonyPatch), false));

        /// <summary>
        /// Puts each patch class in on its own, as Harmony's <c>PatchAll</c> does, but so that one that fails is reported
        /// once and leaves the others in place: the patch for another mod's method, failing after an update of it, costs
        /// what it does and no more. The names of those that failed.
        /// </summary>
        internal static List<string> Apply(Harmony harmony, IEnumerable<Type> classes)
        {
            List<string> failed = new List<string>();
            foreach (Type type in classes)
            {
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception e)
                {
                    failed.Add(type.Name);
                    WoundCauses.ReportOnce("patching " + type.Name, e);
                }
            }
            return failed;
        }

        /// <summary>
        /// Notes, for the developer summary, each other mod whose method Old Wounds patched, once the patches are in: one
        /// whose method was found but couldn't be patched isn't used.
        /// </summary>
        internal static void NoteUses()
        {
            CharacterEditor_SetHediffsFromSeparatedString.NoteUse();
            CombatExtended_BulletImpact.NoteUse();
            CombatExtended_StartExplosionCE.NoteUse();
            CombatExtended_Launch.NoteUse();
        }

        /// <summary>Capture: every normal addition of a hediff passes through here (section 4.4).</summary>
        [HarmonyPatch(typeof(HediffSet), nameof(HediffSet.AddDirect))]
        private static class HediffSet_AddDirect
        {
            private static void Prefix(HediffSet __instance, Hediff hediff, DamageInfo? dinfo,
                out (HediffDef? disease, List<LostParts.EarlierLoss>? earlier) __state)
            {
                __state = default;
                try
                {
                    if (hediff is Hediff_MissingPart lost)
                    {
                        __state.earlier = LostParts.Under(__instance, lost.Part);
                    }
                    if (!dinfo.HasValue && hediff is Hediff_MissingPart missing && missing.lastInjury == null
                        && missing.def == HediffDefOf.MissingBodyPart && missing.Part != null)
                    {
                        __state.disease = Capture.PossibleDisease(__instance, missing.Part);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("lost part", e);
                }
            }

            private static void Postfix(HediffSet __instance, Hediff hediff, DamageInfo? dinfo,
                (HediffDef? disease, List<LostParts.EarlierLoss>? earlier) __state)
            {
                try
                {
                    Capture.AfterAdd(__instance, hediff, dinfo, __state.disease, __state.earlier);
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("capture", e);
                }
            }
        }

        /// <summary>
        /// Notes which wound an arriving injury merged into, as burns on one part do. The injury's own <c>TryMergeWith</c>
        /// calls this one once its checks pass.
        /// </summary>
        [HarmonyPatch(typeof(Hediff), nameof(Hediff.TryMergeWith))]
        private static class Hediff_TryMergeWith
        {
            private static void Postfix(Hediff __instance, Hediff other, bool __result)
            {
                try
                {
                    if (__result && other != null && other != __instance && Capture.Eligible(__instance))
                    {
                        WoundCauses.NoteMerge(other, __instance);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("merge", e);
                }
            }
        }

        /// <summary>
        /// Storage: the cause in the hediff's own save node. Every hediff class that overrides ExposeData in the game
        /// calls this one.
        /// </summary>
        [HarmonyPatch(typeof(Hediff), nameof(Hediff.ExposeData))]
        private static class Hediff_ExposeData
        {
            private static void Postfix(Hediff __instance)
            {
                try
                {
                    WoundCauses.Expose(__instance);
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("save", e);
                }
            }
        }

        /// <summary>
        /// A copy of a wound: Anomaly's duplication makes each of the new pawn's conditions, copies the original's state
        /// into it, then adds it (GameComponent_PawnDuplicator.CopyHediffs). The copy gets the original's cause when it
        /// is added (Capture.AfterAdd), not one dated at the copy. Every hediff class that overrides CopyFrom in the game
        /// calls this one.
        /// </summary>
        [HarmonyPatch(typeof(Hediff), nameof(Hediff.CopyFrom))]
        private static class Hediff_CopyFrom
        {
            private static void Postfix(Hediff __instance, Hediff other)
            {
                try
                {
                    if (other != null && other != __instance && Capture.Eligible(__instance))
                    {
                        WoundCauses.NoteCopy(__instance, other);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("copy", e);
                }
            }
        }

        /// <summary>
        /// Display: the cause under the game's own text in a wound's tooltip (section 4.5). Any other condition the player
        /// can see, such as a psychic shock, gets only the fallback a wound from before the mod gets: the game's battle
        /// log sentence, where it has one, still shown once the log drops it, and how long the game has had it, unless it
        /// can be hidden (Capture.ShowsSentence). A tooltip another mod's prefix replaced, or one left empty, is that
        /// mod's: Harmony runs this postfix even when a prefix skips the game's method, and the block would tell what
        /// that mod withheld.
        /// </summary>
        [HarmonyPatch(typeof(Hediff), nameof(Hediff.GetTooltip))]
        private static class Hediff_GetTooltip
        {
            private static void Postfix(Hediff __instance, bool showHediffsDebugInfo, bool __runOriginal, ref string __result)
            {
                try
                {
                    if (!__runOriginal || __result.NullOrEmpty() || !__instance.Visible
                        || !Capture.Eligible(__instance) && !Capture.ShowsSentence(__instance))
                    {
                        return;
                    }
                    string? block = CauseText.For(__instance, out bool gameShowsCause);
                    if (block.NullOrEmpty())
                    {
                        return;
                    }
                    // Under the game's own cause line where it has one, else after a blank line, as the game sets apart
                    // each part of the tooltip.
                    string separator = gameShowsCause ? "\n" : "\n\n";
                    // In dev mode the game's debug text comes last: the block goes before it, beside the cause.
                    if (showHediffsDebugInfo)
                    {
                        string? debug = __instance.DebugString()?.TrimEndNewlines().TrimEnd();
                        if (!string.IsNullOrEmpty(debug) && __result.EndsWith(debug, StringComparison.Ordinal))
                        {
                            string before = __result.Substring(0, __result.Length - debug.Length).TrimEnd();
                            __result = before + separator + block + "\n\n" + debug;
                            return;
                        }
                    }
                    __result = __result + separator + block;
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("tooltip", e);
                }
            }
        }

        /// <summary>
        /// An operation: from the start of the bill's completion to its end, wounds the patient gets are the
        /// operation's. Record the bill before the operation changes the patient and deletes the bill.
        /// </summary>
        [HarmonyPatch(typeof(Bill_Medical), nameof(Bill_Medical.Notify_IterationCompleted))]
        private static class Bill_Medical_Notify_IterationCompleted
        {
            private static void Prefix(Bill_Medical __instance, Pawn billDoer, out int __state)
            {
                __state = 0;
                try
                {
                    Pawn patient = __instance.GiverPawn;
                    if (patient != null)
                    {
                        __state = ActionContexts.Push(WoundContext.Operation, patient, billDoer, SavedOperation.Of(__instance));
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("operation", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>A failed operation's injuries, which its outcome deals before the surgery check returns.</summary>
        [HarmonyPatch(typeof(SurgeryOutcome), "ApplyDamage")]
        private static class SurgeryOutcome_ApplyDamage
        {
            private static void Prefix(SurgeryOutcome __instance, Pawn patient)
            {
                try
                {
                    if (__instance.failure)
                    {
                        ActionContexts.MarkFailed(patient);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("operation outcome", e);
                }
            }
        }

        /// <summary>Anything the operation adds after a failed check, such as the hediff a recipe gives on failure.</summary>
        [HarmonyPatch(typeof(Recipe_Surgery), "CheckSurgeryFail")]
        private static class Recipe_Surgery_CheckSurgeryFail
        {
            private static void Postfix(bool __result, Pawn patient)
            {
                try
                {
                    if (__result)
                    {
                        ActionContexts.MarkFailed(patient);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("operation check", e);
                }
            }
        }

        /// <summary>
        /// A metalhorror's emergence (Anomaly), which wounds its host with no attacker, perhaps during the surgical
        /// inspection that found it: the wounds are the emergence's, not the operation's. The class is in the game
        /// itself, so the patch applies without Anomaly.
        /// </summary>
        [HarmonyPatch(typeof(Hediff_MetalhorrorImplant), nameof(Hediff_MetalhorrorImplant.Emerge))]
        private static class Hediff_MetalhorrorImplant_Emerge
        {
            private static void Prefix(Hediff_MetalhorrorImplant __instance, out int __state)
            {
                __state = 0;
                try
                {
                    // Once emerging, the implant calls this again every interval, which does nothing.
                    Pawn host = __instance.pawn;
                    if (host != null && !__instance.Emerging)
                    {
                        __state = ActionContexts.Push(WoundContext.Emergence, host, operation: ActionContexts.Operation(host));
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("emergence", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>
        /// The game's check whether a pawn is downed or dead. A pawn that can't die otherwise, as a deathless one, may
        /// lose its brain here as it is downed: the missing brain's cause is the downing, and its attacker what downed
        /// them. Only a pawn not yet downed can get there; nothing else added here gets the frame (ActionContexts.TryFind).
        /// </summary>
        [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.CheckForStateChange))]
        private static class Pawn_HealthTracker_CheckForStateChange
        {
            private static void Prefix(Pawn_HealthTracker __instance, Pawn ___pawn, out int __state)
            {
                __state = 0;
                try
                {
                    if (___pawn != null && !__instance.Downed && !__instance.Dead)
                    {
                        __state = ActionContexts.Push(WoundContext.Downed, ___pawn);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("downing", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>
        /// A porcupine's defense (Odyssey): as it takes damage, it leaves a quill in the flesh pawn the damage came from,
        /// unless that was a ranged weapon, with no damage or log. The frame opens only where the game adds the quill, by
        /// its own test, so a quill another mod adds on a ranged hit isn't the defense's. The class is in the game itself,
        /// so the patch applies without Odyssey.
        /// </summary>
        [HarmonyPatch(typeof(CompPorcupine), nameof(CompPorcupine.PostPostApplyDamage))]
        private static class CompPorcupine_PostPostApplyDamage
        {
            private static void Prefix(CompPorcupine __instance, DamageInfo dinfo, out int __state)
            {
                __state = 0;
                try
                {
                    // CompPorcupine.PostPostApplyDamage's own test.
                    if (dinfo.Instigator is Pawn attacker && attacker.RaceProps.IsFlesh
                        && (dinfo.WeaponBodyPartGroup != null || dinfo.Weapon == null || dinfo.Weapon.IsMeleeWeapon))
                    {
                        __state = ActionContexts.Push(WoundContext.PorcupineDefense, attacker, source: __instance.parent);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("porcupine", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>
        /// A hit on a pawn, as the game applies it, if its damage names who or what dealt it. Damage another mod deals the
        /// same pawn inside it that names no one, as a second hit its damage adds to the first, is the hit's
        /// (ActionContexts.TryFind). The game's own such hits, as a blunt hit's stun, are copies of the hit's damage, which
        /// name its attacker already.
        /// </summary>
        [HarmonyPatch(typeof(Thing), nameof(Thing.TakeDamage))]
        private static class Thing_TakeDamage
        {
            private static void Prefix(Thing __instance, DamageInfo dinfo, out int __state)
            {
                __state = 0;
                try
                {
                    if (__instance is Pawn pawn)
                    {
                        __state = ActionContexts.PushHit(pawn, dinfo);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("hit", e);
                }
            }

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>Frostbite from the cold.</summary>
        [HarmonyPatch(typeof(HediffGiver_Hypothermia), nameof(HediffGiver_Hypothermia.OnIntervalPassed))]
        private static class HediffGiver_Hypothermia_OnIntervalPassed
        {
            private static void Prefix(Pawn pawn, out int __state) => __state = Exposure(WoundContext.Cold, pawn);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>Burns from the heat.</summary>
        [HarmonyPatch(typeof(HediffGiver_Heat), nameof(HediffGiver_Heat.OnIntervalPassed))]
        private static class HediffGiver_Heat_OnIntervalPassed
        {
            private static void Prefix(Pawn pawn, out int __state) => __state = Exposure(WoundContext.Heat, pawn);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>Burns from the ground, such as lava.</summary>
        [HarmonyPatch(typeof(HediffGiver_Terrain), nameof(HediffGiver_Terrain.OnIntervalPassed))]
        private static class HediffGiver_Terrain_OnIntervalPassed
        {
            private static void Prefix(Pawn pawn, out int __state) => __state = Exposure(WoundContext.BurningGround, pawn);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>Vacuum burns (Odyssey). The giver's class is in the game itself, so the patch applies without it.</summary>
        [HarmonyPatch(typeof(HediffGiver_VacuumBurn), nameof(HediffGiver_VacuumBurn.OnIntervalPassed))]
        private static class HediffGiver_VacuumBurn_OnIntervalPassed
        {
            private static void Prefix(Pawn pawn, out int __state) => __state = Exposure(WoundContext.Vacuum, pawn);

            private static void Finalizer(int __state) => ActionContexts.PopTo(__state);
        }

        /// <summary>
        /// Character Editor's presets, which it also clones pawns, imports them and changes their race through: loading
        /// one adds the pawn's wounds again from the preset's text, which holds none of Old Wounds' records, so they are
        /// recorded as wounds the pawn was made with. Patched only where Character Editor is loaded, and with a warning
        /// where it is but has no such method; a wound added in its editor one at a time is recorded as any other.
        /// </summary>
        [HarmonyPatch]
        private static class CharacterEditor_SetHediffsFromSeparatedString
        {
            // Its method, `static void SetHediffsFromSeparatedString(this Pawn, string)`, looked up once by that exact
            // signature, as Prepare runs again before patching: an overload or a changed signature is no match.
            private static MethodBase? target;

            private const string PackageId = "void.charactereditor";

            private static bool Prepare()
            {
                if (target == null)
                {
                    target = Optional.Method(PackageId, "CharacterEditor.HealthTool", "SetHediffsFromSeparatedString", true,
                        typeof(void), new[] { typeof(Pawn), typeof(string) },
                        "a wound a preset gives a pawn again will read \"not recorded\", dated the moment the preset is loaded.");
                }
                return target != null;
            }

            private static MethodBase? TargetMethod() => target;

            /// <summary>Notes Character Editor as used, for the developer summary, where Old Wounds' patch is on its method.</summary>
            internal static void NoteUse() =>
                Optional.UsedIfPatched(PackageId, target, "a wound a preset gives a pawn again reads as one the pawn arrived with");

            private static void Prefix(object[] __args, out int __state)
            {
                __state = 0;
                try
                {
                    if (__args.Length > 0 && __args[0] is Pawn pawn)
                    {
                        __state = Capture.BeginRebuild(pawn);
                    }
                }
                catch (Exception e)
                {
                    WoundCauses.ReportOnce("preset", e);
                }
            }

            private static void Finalizer(int __state) => Capture.EndRebuild(__state);
        }

        private static int Exposure(WoundContext context, Pawn pawn)
        {
            try
            {
                return pawn != null ? ActionContexts.Push(context, pawn) : 0;
            }
            catch (Exception e)
            {
                WoundCauses.ReportOnce("exposure", e);
                return 0;
            }
        }
    }
}
