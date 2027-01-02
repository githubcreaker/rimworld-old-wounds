using System.Collections.Generic;
using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The parts already missing when the part above them is lost, as a hand shot off before its arm. The game replaces
    /// their conditions with new ones, which the health tab doesn't list until the part above grows back. Keep what was
    /// known of each, or the hand would then name whoever took the arm (<see cref="Regrowth"/>).
    /// </summary>
    internal static class LostParts
    {
        /// <summary>
        /// What the condition of a missing part had: its record, null for one that went with a part above it, and what the
        /// game knew of it. A copy has none of the last, as the game doesn't copy it.
        /// </summary>
        internal sealed record EarlierLoss(BodyPartRecord Part, WoundCause? Cause, GameRecord? Known);

        /// <summary>The game's battle sentence on a condition, or null for none, and when the game added the condition.</summary>
        internal sealed record GameRecord(string? Sentence, int TickAdded);

        /// <summary>
        /// The parts missing under this one, or null for none. A part the health tab lists with no record, as one lost
        /// before the mod was added, gets one that says so: it wasn't lost with this one.
        /// </summary>
        internal static List<EarlierLoss>? Under(HediffSet? set, BodyPartRecord? part, bool forCopy = false)
        {
            if (set == null || part == null || part.parts.Count == 0)
            {
                return null;
            }
            List<EarlierLoss>? found = null;
            foreach (Hediff hediff in set.hediffs)
            {
                if (!(hediff is Hediff_MissingPart) || !IsUnder(hediff.Part, part))
                {
                    continue;
                }
                WoundCause? cause = WoundCauses.TryGet(hediff, out WoundCause? known) ? known.Copy()
                    : !Capture.TabShowsMissing(set, hediff.Part) ? null
                    // One that may have been hidden shows no time on record either, and its new condition can't be hidden.
                    : Capture.CanBeHidden(hediff.def) ? new WoundCause() : WoundCause.BeforeModMarker();
                (found ??= new List<EarlierLoss>()).Add(new EarlierLoss(hediff.Part, cause, forCopy ? null : Known(hediff)));
            }
            return found;
        }

        /// <summary>
        /// Gives all this to the conditions with no record that the game has put on those parts since. Where the part above
        /// was lost by copying another pawn's condition, <paramref name="copied"/> are that pawn's losses: they count only
        /// for parts this one still had.
        /// </summary>
        internal static void Restore(HediffSet set, List<EarlierLoss>? earlier, List<EarlierLoss>? copied)
        {
            if (earlier == null && copied == null)
            {
                return;
            }
            foreach (Hediff hediff in set.hediffs)
            {
                if (!(hediff is Hediff_MissingPart) || WoundCauses.TryGet(hediff, out _))
                {
                    continue;
                }
                EarlierLoss? loss = earlier?.Find(l => l.Part == hediff.Part) ?? copied?.Find(l => l.Part == hediff.Part);
                if (loss?.Cause != null)
                {
                    WoundCauses.Set(hediff, loss.Cause);
                    SetKnown(hediff, loss.Known);
                }
            }
        }

        /// <summary>
        /// What the game knew of a condition, or null for one that is or may have been hidden from the player, as its tooltip
        /// then leaves both out (section 4.6). The new condition can't be hidden: without its hidden marker, as after a save
        /// made without the mod, its tooltip would show them.
        /// </summary>
        internal static GameRecord? Known(Hediff hediff)
        {
            bool hidden = WoundCauses.TryGet(hediff, out WoundCause? cause) && cause.evidence != Evidence.BeforeMod
                ? cause.evidence == Evidence.Hidden : !hediff.Visible || Capture.CanBeHidden(hediff.def);
            return hidden ? null : new GameRecord(hediff.combatLogText, hediff.tickAdded);
        }

        /// <summary>
        /// Puts what the game knew of the old condition on the new one, the one place where Old Wounds writes the game's own
        /// fields (DESIGN.md, section 4.1). The game itself only saves the time, but Old Wounds and other mods show how long
        /// ago it was. The text is enough for the sentence: the battle log's own entry stays with the old condition. With
        /// null the new one keeps its own time, when the part above it was lost.
        /// </summary>
        internal static void SetKnown(Hediff hediff, GameRecord? known)
        {
            if (known == null)
            {
                return;
            }
            if (hediff.combatLogText.NullOrEmpty())
            {
                hediff.combatLogText = known.Sentence;
            }
            hediff.tickAdded = known.TickAdded;
        }

        private static bool IsUnder(BodyPartRecord? part, BodyPartRecord above)
        {
            for (BodyPartRecord? p = part?.parent; p != null; p = p.parent)
            {
                if (p == above)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
