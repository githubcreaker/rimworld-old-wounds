using System;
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
        /// For a merge: the injury that arrived, which never joins the pawn's hediffs, to the wound it merged into. Set by
        /// a postfix on <see cref="Hediff.TryMergeWith"/>, read by the capture after the addition. A weak table, so an
        /// entry the capture never reads goes with the arriving injury.
        /// </summary>
        private static readonly ConditionalWeakTable<Hediff, Hediff> mergedInto = new ConditionalWeakTable<Hediff, Hediff>();

        /// <summary>The cause recorded for a hediff, if any. A <see cref="Evidence.Hidden"/> one says nothing.</summary>
        public static bool TryGet(Hediff hediff, out WoundCause cause)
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

        internal static void NoteMerge(Hediff arriving, Hediff receiver) => mergedInto.AddOrUpdate(arriving, receiver);

        /// <summary>The wound an arriving injury merged into, once: the entry is removed.</summary>
        internal static bool TakeMerge(Hediff arriving, out Hediff receiver)
        {
            if (!mergedInto.TryGetValue(arriving, out receiver))
            {
                return false;
            }
            mergedInto.Remove(arriving);
            return true;
        }

        /// <summary>From the postfix on <see cref="Hediff.ExposeData"/>: saves or loads the hediff's cause.</summary>
        internal static void Expose(Hediff hediff)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (!causes.TryGetValue(hediff, out WoundCause cause) || !Scribe.EnterNode(NodeName))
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
                // game's own fields.
                if (!Scribe.EnterNode(NodeName))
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

        internal static void ReportOnce(string where, Exception e)
        {
            Log.ErrorOnce("[Old Wounds] " + where + ": " + e, ("OldWounds." + where).GetHashCode());
        }
    }
}
