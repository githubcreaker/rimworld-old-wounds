using System;
using HarmonyLib;
using Verse;

namespace OldWounds
{
    // Regeneration (Anomaly) takes away a missing part, then puts a plain wound on the part that came back. Neither
    // step says why. They follow each other at once on one part, so remember the last part to come back, on any pawn. A
    // mod that takes away several before it wounds any is recognized only for the last (INJURY-SOURCES.md).
    internal static class Regrowth
    {
        // Only IDs and the body's own record of the part. Never hold the pawn or its wound here.
        [ThreadStatic] private static BodyPartRecord part;
        [ThreadStatic] private static int pawnId;
        [ThreadStatic] private static int tick;

        /// <summary>After the game removed a missing part on its own, without the parts under it.</summary>
        internal static void Returned(Hediff_MissingPart lost)
        {
            Pawn pawn = lost.pawn;
            if (pawn == null || lost.Part == null || Current.ProgramState != ProgramState.Playing)
            {
                return;
            }
            part = lost.Part;
            pawnId = pawn.thingIDNumber;
            tick = Find.TickManager.TicksGame;
            // The hand and fingers go with an arm. They have no record while the health tab lists only the arm. Once it
            // is back the tab lists the hand, which the same event took. A hand lost before the arm kept its own record
            // (LostParts). An arm from before the mod has only the game's sentence and time to give.
            bool known = WoundCauses.TryGet(lost, out WoundCause cause);
            string sentence = LostParts.Sentence(lost);
            foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
            {
                if (hediff is Hediff_MissingPart under && under.Part?.parent == lost.Part && !WoundCauses.TryGet(under, out _))
                {
                    if (known)
                    {
                        WoundCauses.Set(under, cause.Copy());
                    }
                    LostParts.SetSentence(under, sentence, lost.tickAdded);
                }
            }
        }

        /// <summary>Whether this wound, added with no damage, is on the part that just came back. True once for each part.</summary>
        internal static bool Matches(Pawn pawn, Hediff hediff)
        {
            if (part == null || hediff.def != RimWorld.HediffDefOf.Misc || hediff.Part != part || pawn.thingIDNumber != pawnId
                || Find.TickManager.TicksGame != tick)
            {
                return false;
            }
            part = null;
            return true;
        }
    }

    internal static partial class Patches
    {
        [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.RemoveHediff))]
        private static class PartReturned
        {
            private static void Postfix(Hediff hediff)
            {
                try
                {
                    if (hediff is Hediff_MissingPart lost)
                    {
                        Regrowth.Returned(lost);
                    }
                }
                catch (Exception e) { WoundCauses.ReportOnce("regrowth", e); }
            }
        }
    }
}
