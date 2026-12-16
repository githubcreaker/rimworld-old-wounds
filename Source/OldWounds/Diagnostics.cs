using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// What Old Wounds started with, for whoever looks into a problem with it: in developer mode, one message in the log
    /// as the game finishes starting gives its version, the methods it patched, the other mods it uses and the finders of
    /// a pawn's place registered (DESIGN.md, section 4.8). Without developer mode, nothing is said. It lists Old Wounds'
    /// own patches only: another mod's patch on one of those methods says nothing of what that mod changes.
    /// </summary>
    internal static class Diagnostics
    {
        /// <summary>
        /// The message in the log, where <paramref name="devMode"/>, as developer mode is on as the game starts. Never
        /// throws: a summary that can't be put together is reported once instead.
        /// </summary>
        internal static void Report(bool devMode)
        {
            if (!devMode)
            {
                return;
            }
            try
            {
                Log.Message(Summary());
            }
            catch (Exception e)
            {
                WoundCauses.ReportOnce("summary", e);
            }
        }

        /// <summary>
        /// The summary's text: the version in About.xml; the game's and other mods' methods Old Wounds patched, by type
        /// and name, and the patch classes that failed; what it does with each other mod it uses, or would but can't;
        /// and the mods whose finders of a pawn's place are registered, in the order they are asked.
        /// </summary>
        internal static string Summary()
        {
            StringBuilder text = new StringBuilder("[Old Wounds] " + OldWoundsMod.Version + ", as started (shown in developer mode):");

            List<string> patched = new Harmony(OldWoundsMod.HarmonyId).GetPatchedMethods().Select(MethodName)
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            text.Append("\n  Patched ").Append(patched.Count).Append(" method(s): ").Append(string.Join(", ", patched));
            if (OldWoundsMod.FailedPatches.Count > 0)
            {
                text.Append("\n  Failed to patch, as reported: ").Append(string.Join(", ", OldWoundsMod.FailedPatches));
            }

            IReadOnlyList<string> uses = Optional.Uses;
            text.Append("\n  Other mods: ").Append(uses.Count > 0 ? string.Join("; ", uses) : "none that Old Wounds uses is loaded");

            List<string> finders = Whereabouts.FinderMods();
            text.Append("\n  Finders of a pawn's place: ").Append(finders.Count);
            if (finders.Count > 0)
            {
                text.Append(", from ").Append(string.Join(", ", finders));
            }
            return text.ToString();
        }

        /// <summary>A patched method's type and name, as <c>HediffSet.AddDirect</c>.</summary>
        internal static string MethodName(MethodBase method) => (method.DeclaringType?.Name ?? "?") + "." + method.Name;

        /// <summary>
        /// Puts the summary in the log once every mod has started. It is queued from the game's static constructors, so
        /// that it runs after all of them, and a finder another mod registers from one of its own is counted.
        /// </summary>
        [StaticConstructorOnStartup]
        private static class AtStartup
        {
            static AtStartup()
            {
                LongEventHandler.ExecuteWhenFinished(() => Report(Prefs.DevMode));
            }
        }
    }
}
