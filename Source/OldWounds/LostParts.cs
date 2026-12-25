using System.Collections.Generic;
using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The parts already missing when the part above them is lost, as a hand shot off before its arm. The game replaces
    /// their conditions with new ones, which the health tab doesn't list until the part above grows back. Keep their own
    /// records, or the hand would then name whoever took the arm (<see cref="Regrowth"/>).
    /// </summary>
    internal static class LostParts
    {
        /// <summary>
        /// A copy of the record of each part missing under this one, or null for none. A part the health tab lists with no
        /// record, as one lost before the mod was added, gets a record that says nothing: it wasn't lost with this one.
        /// </summary>
        internal static List<(BodyPartRecord part, WoundCause cause)> Under(HediffSet set, BodyPartRecord part)
        {
            if (set == null || part == null || part.parts.Count == 0)
            {
                return null;
            }
            List<(BodyPartRecord, WoundCause)> found = null;
            foreach (Hediff hediff in set.hediffs)
            {
                if (!(hediff is Hediff_MissingPart) || !IsUnder(hediff.Part, part))
                {
                    continue;
                }
                WoundCause cause = WoundCauses.TryGet(hediff, out WoundCause known) ? known.Copy()
                    : Capture.TabShowsMissing(set, hediff.Part) ? new WoundCause() : null;
                if (cause != null)
                {
                    (found ??= new List<(BodyPartRecord, WoundCause)>()).Add((hediff.Part, cause));
                }
            }
            return found;
        }

        /// <summary>Gives the records to the conditions the game has put on those parts since.</summary>
        internal static void Restore(HediffSet set, List<(BodyPartRecord part, WoundCause cause)> earlier)
        {
            if (earlier == null)
            {
                return;
            }
            foreach (Hediff hediff in set.hediffs)
            {
                if (!(hediff is Hediff_MissingPart) || WoundCauses.TryGet(hediff, out _))
                {
                    continue;
                }
                foreach ((BodyPartRecord part, WoundCause cause) in earlier)
                {
                    if (part == hediff.Part)
                    {
                        WoundCauses.Set(hediff, cause);
                        break;
                    }
                }
            }
        }

        private static bool IsUnder(BodyPartRecord part, BodyPartRecord above)
        {
            for (BodyPartRecord p = part?.parent; p != null; p = p.parent)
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
