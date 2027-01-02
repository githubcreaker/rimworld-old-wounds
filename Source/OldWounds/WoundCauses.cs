using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The causes, kept with the wounds themselves (DESIGN.md, section 4.4). In memory, a weak table keyed by the hediff
    /// object: whatever removes a hediff, healing, a cure, a part restored or replaced, or another mod editing the list,
    /// drops its cause with it, and nothing else needs to notice. In a save, the child node <c>oldWounds</c> in the hediff's own
    /// node, written and read by a postfix on <see cref="Hediff.ExposeData"/>. Without the mod, the game's loader never
    /// reads that node, and its next save drops it.
    /// </summary>
    public static class WoundCauses
    {
        internal const string NodeName = "oldWounds";

        private static readonly ConditionalWeakTable<Hediff, WoundCause> causes = new ConditionalWeakTable<Hediff, WoundCause>();

        /// <summary>
        /// For a merge: the injury that arrived, which never joins the pawn's hediffs, to the wounds it merged into, in the
        /// order the game merged it. The game tries every wound on the pawn, so one injury can merge into two, where
        /// another mod lets two such wounds stand apart. Set by a postfix on <see cref="Hediff.TryMergeWith"/>, read by
        /// the capture after the addition. A weak table, so an entry the capture never reads goes with the arriving injury.
        /// </summary>
        private static readonly ConditionalWeakTable<Hediff, List<Hediff>> mergedInto = new ConditionalWeakTable<Hediff, List<Hediff>>();

        // Copies of wounds Hediff.CopyFrom made, as a pawn's duplication does (Anomaly), until HediffSet.AddDirect adds
        // them: the source's cause, copied, or none if it had none.
        private static readonly ConditionalWeakTable<Hediff, CopiedCause> copies = new ConditionalWeakTable<Hediff, CopiedCause>();

        private sealed class CopiedCause
        {
            internal WoundCause? cause;
            /// <summary>For a lost part, the records of the parts missing under it: the game makes new conditions for them.</summary>
            internal List<LostParts.EarlierLoss>? under;
        }

        /// <summary>
        /// The cause recorded for this hediff object, if any, whether or not it is still on a pawn: a hediff another mod
        /// holds on to after the game removed it can still give its cause. A <see cref="Evidence.Hidden"/> one says
        /// nothing.
        /// </summary>
        public static bool TryGet(Hediff? hediff, [NotNullWhen(true)] out WoundCause? cause)
        {
            if (hediff == null)
            {
                cause = null;
                return false;
            }
            return causes.TryGetValue(hediff, out cause);
        }

        internal static void Set(Hediff hediff, WoundCause cause) => causes.AddOrUpdate(hediff, cause);

        internal static void Remove(Hediff hediff) => causes.Remove(hediff);

        internal static void NoteMerge(Hediff arriving, Hediff receiver)
        {
            List<Hediff> receivers = mergedInto.GetValue(arriving, _ => new List<Hediff>(1));
            if (!receivers.Contains(receiver))
            {
                receivers.Add(receiver);
            }
        }

        /// <summary>The wounds an arriving injury merged into, once: the entry is removed.</summary>
        internal static bool TakeMerge(Hediff arriving, [NotNullWhen(true)] out List<Hediff>? receivers)
        {
            if (!mergedInto.TryGetValue(arriving, out receivers))
            {
                return false;
            }
            mergedInto.Remove(arriving);
            return true;
        }

        /// <summary>From the postfix on <see cref="Hediff.CopyFrom"/>: the copy is to have the source's cause, or none.</summary>
        internal static void NoteCopy(Hediff copy, Hediff source) =>
            copies.AddOrUpdate(copy, new CopiedCause
            {
                cause = causes.TryGetValue(source, out WoundCause? cause) ? cause.Copy() : null,
                under = source is Hediff_MissingPart ? LostParts.Under(source.pawn?.health?.hediffSet, source.Part, forCopy: true) : null,
            });

        /// <summary>
        /// Whether this wound is a copy, the cause it is to have, null for none, and the records of the parts missing under
        /// it, once: the entry is removed.
        /// </summary>
        internal static bool TakeCopy(Hediff hediff, out WoundCause? cause, out List<LostParts.EarlierLoss>? under)
        {
            if (!copies.TryGetValue(hediff, out CopiedCause? copied))
            {
                cause = null;
                under = null;
                return false;
            }
            copies.Remove(hediff);
            cause = copied.cause;
            under = copied.under;
            return true;
        }

        /// <summary>From the postfix on <see cref="Hediff.ExposeData"/>: saves or loads the hediff's cause.</summary>
        internal static void Expose(Hediff hediff)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (!causes.TryGetValue(hediff, out WoundCause? cause) || !Scribe.EnterNode(NodeName))
                {
                    return;
                }
                try
                {
                    cause.ExposeData();
                }
                finally
                {
                    Scribe.ExitNode();
                }
            }
            else if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                // A hediff saved without the mod has no node: it keeps no cause, and the display falls back to the
                // game's own fields. One that gets no cause now, as an injury of a kind the game doesn't count as bad,
                // which an earlier build of the mod recorded, leaves its node unread: it keeps no cause, and the next
                // save drops the node. The game has read the def and made the hediff of its class by now.
                if (!Capture.Eligible(hediff) || !Scribe.EnterNode(NodeName))
                {
                    return;
                }
                try
                {
                    WoundCause cause = new WoundCause();
                    cause.ExposeData();
                    causes.AddOrUpdate(hediff, cause);
                }
                finally
                {
                    Scribe.ExitNode();
                }
            }
        }

        /// <summary>
        /// Where reports go in place of the log while the in-game tests set it, around a finder or holder they make throw: an error
        /// in the log fails their run. Null in play.
        /// </summary>
        internal static Action<string, Exception>? reportTo;

        internal static void ReportOnce(string where, Exception e)
        {
            if (reportTo != null)
            {
                reportTo(where, e);
                return;
            }
            Log.ErrorOnce("[Old Wounds] " + where + ": " + e, ("OldWounds." + where).GetHashCode());
        }
    }
}
