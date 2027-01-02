using System;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// Tixiv's "Who shot my leg off?", or its 1.7 port, loaded alongside (DESIGN.md, section 4.8). It shows the game's
    /// cause line on every wound the game wrote a sentence for, once the battle log has dropped the fight too, and adds how
    /// long ago to it. Old Wounds reads what the game's cause line shows as the game does, so it doesn't give the sentence
    /// a second time, and, with this mod loaded, leaves out its own time since where the line has more than the sentence.
    /// The player is told on the settings page, and the log says so once as the game starts.
    /// </summary>
    internal static class WhoShot
    {
        /// <summary>The package ID of the original and of its 1.7 port, which keeps it.</summary>
        internal const string PackageId = "Tixiv.WhoShotMyLegOff";

        private const string Name = "Who shot my leg off?";

        private static bool looked;
        private static ModMetaData? mod;

        /// <summary>
        /// The loaded mod, or null. Looked for once: the active mods don't change while the game runs.
        /// </summary>
        internal static ModMetaData? Mod
        {
            get
            {
                if (!looked)
                {
                    looked = true;
                    try
                    {
                        mod = Optional.Active(PackageId);
                    }
                    catch (Exception e)
                    {
                        WoundCauses.ReportOnce("whoshot", e);
                    }
                }
                return mod;
            }
        }

        internal static bool Loaded => Mod != null;

        /// <summary>The mod's name as the player's mod list shows it.</summary>
        internal static string LoadedName => Mod?.Name ?? Name;

        /// <summary>
        /// The message in the log, once, as the game starts, where the mod is loaded: what Old Wounds leaves to it. Never
        /// throws.
        /// </summary>
        internal static void Report()
        {
            try
            {
                if (Loaded)
                {
                    Log.Message("[Old Wounds] " + LoadedName + " is loaded. On a wound it shows the game's cause line for, with how long"
                        + " ago, Old Wounds leaves out its own cause line and time since, and its settings for the time since don't"
                        + " apply. Old Wounds still records every wound's cause, and shows the date, age and place, and the cause where"
                        + " the game wrote none.");
                }
            }
            catch (Exception e)
            {
                WoundCauses.ReportOnce("whoshot", e);
            }
        }
    }
}
