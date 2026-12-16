using System.Reflection;
using HarmonyLib;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// What Old Wounds uses of another mod's code where that mod is loaded, found by name as the game starts: with the mod
    /// not loaded, nothing is looked up and nothing is said; with it loaded but without what Old Wounds looks for, as after
    /// an update of it, a warning says once what Old Wounds can't do without it. Wounds are recorded all the same.
    /// </summary>
    internal static class Optional
    {
        /// <summary>The active mod with this package ID, or null.</summary>
        internal static ModMetaData Active(string packageId) => ModLister.GetActiveModWithIdentifier(packageId, ignorePostfix: true);

        /// <summary>
        /// A method of a loaded mod's, by its "Type:Method" name, as Harmony takes it; null with that mod not loaded, or
        /// without the method, which is warned of once, with what goes without it.
        /// </summary>
        internal static MethodInfo Method(string packageId, string target, string without)
        {
            if (Active(packageId) == null)
            {
                return null;
            }
            MethodInfo method = AccessTools.Method(target);
            if (method == null)
            {
                Missing(packageId, "method " + target.Replace(':', '.'), without);
            }
            return method;
        }

        /// <summary>The warning, once, that a loaded mod has no <paramref name="what"/>, so <paramref name="without"/>.</summary>
        internal static void Missing(string packageId, string what, string without)
        {
            string name = Active(packageId)?.Name ?? packageId;
            Log.WarningOnce("[Old Wounds] " + name + " is loaded, but has no " + what + ": " + without, ("OldWounds.missing." + packageId + what).GetHashCode());
        }
    }
}
