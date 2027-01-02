using System;
using System.Collections.Generic;
using System.Linq;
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
        private static readonly List<string> uses = new List<string>();

        /// <summary>
        /// For the developer summary: each loaded mod Old Wounds uses, with what it does with it, or with what it lacks
        /// where it is loaded without what Old Wounds looks for. A mod not loaded isn't in it.
        /// </summary>
        internal static IReadOnlyList<string> Uses => uses;

        /// <summary>Notes, for the developer summary, that Old Wounds uses this loaded mod: what it does with it.</summary>
        internal static void Used(string packageId, string what) => Note(NameOf(packageId) + ": " + what);

        /// <summary>
        /// Notes this loaded mod as used, as <see cref="Used"/>, where its <paramref name="method"/> holds a patch of Old
        /// Wounds' own; a method Old Wounds found but failed to patch, or another mod's patch on it alone, isn't use.
        /// Whether it was noted.
        /// </summary>
        internal static bool UsedIfPatched(string packageId, MethodBase? method, string what, params MethodBase?[] required)
        {
            static bool Installed(MethodBase? target) => target != null && Harmony.GetPatchInfo(target)?.Owners.Contains(OldWoundsMod.HarmonyId) == true;
            if (!Installed(method) || !required.All(Installed))
            {
                return false;
            }
            Used(packageId, what);
            return true;
        }

        /// <summary>The active mod with this package ID, or null.</summary>
        internal static ModMetaData? Active(string packageId) => ModLister.GetActiveModWithIdentifier(packageId, ignorePostfix: true);

        /// <summary>
        /// A method of a loaded mod's, declared by the type of that full name, with that name and exactly that signature:
        /// static or not, giving <paramref name="returns"/> and taking <paramref name="parameters"/>, and not generic.
        /// Another of the same name, an overload, is passed over. Null with that mod not loaded, or with no such method or
        /// more than one, as after an update that changed it, which is warned of once, with what goes without it. Never
        /// throws: a lookup that does is taken for none.
        /// </summary>
        internal static MethodInfo? Method(string packageId, string type, string name, bool isStatic, Type returns, Type[] parameters, string without)
        {
            if (Active(packageId) == null)
            {
                return null;
            }
            MethodInfo? method = null;
            int matches = 0;
            try
            {
                Type? declaring = AccessTools.TypeByName(type);
                BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic
                    | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
                foreach (MethodInfo candidate in declaring?.GetMethods(flags) ?? Array.Empty<MethodInfo>())
                {
                    if (candidate.Name == name && !candidate.ContainsGenericParameters && candidate.ReturnType == returns
                        && candidate.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
                    {
                        method = candidate;
                        matches++;
                    }
                }
            }
            catch (Exception)
            {
                matches = 0;
            }
            if (matches != 1)
            {
                Missing(packageId, "method " + (isStatic ? "static " : "") + TypeName(returns) + " " + type + "." + name
                    + "(" + string.Join(", ", parameters.Select(TypeName)) + ")", without);
                return null;
            }
            return method;
        }

        /// <summary>A type's name in a warning, as C# writes the common ones.</summary>
        private static string TypeName(Type type) =>
            type == typeof(void) ? "void" : type == typeof(string) ? "string" : type == typeof(bool) ? "bool" : type == typeof(int) ? "int" : type.Name;

        /// <summary>
        /// The warning, once, that a loaded mod has no <paramref name="what"/>, so <paramref name="without"/>; noted for the
        /// developer summary too.
        /// </summary>
        internal static void Missing(string packageId, string what, string without)
        {
            string name = NameOf(packageId);
            Log.WarningOnce("[Old Wounds] " + name + " is loaded, but has no " + what + ": " + without, ("OldWounds.missing." + packageId + what).GetHashCode());
            Note(name + ": not used, as it has no " + what);
        }

        private static string NameOf(string packageId) => Active(packageId)?.Name ?? packageId;

        private static void Note(string line)
        {
            if (!uses.Contains(line))
            {
                uses.Add(line);
            }
        }
    }
}
