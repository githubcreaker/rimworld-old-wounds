using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// Where a pawn is when the game can't say: on no map and in no caravan, at a world object of another mod's that keeps
    /// its pawns itself, as Vanilla Expanded Framework's outposts do (DESIGN.md, section 4.4). A wound dealt there gets
    /// that object's name, tile and date, as one dealt on a map gets the map's.
    ///
    /// A finder is given the pawn and gives the world object it is at, or null; the first to give one on a valid tile
    /// wins. Old Wounds brings one for Vanilla Expanded Framework's outposts, which covers those of every mod built on
    /// them, as Vanilla Outposts Expanded, and another mod can add its own with <see cref="Register"/>. A finder that
    /// throws is reported once and the next one asked, so that no finder can stop a wound being recorded.
    /// </summary>
    public static class Whereabouts
    {
        private const string FrameworkId = "OskarPotocki.VanillaFactionsExpanded.Core";
        private const string OutpostType = "Outposts.Outpost";

        private static readonly List<Func<Pawn, WorldObject>> finders = new List<Func<Pawn, WorldObject>>();

        /// <summary>
        /// Adds a finder for the pawns a world object of the calling mod's holds on no map and in no caravan: given a
        /// pawn, it gives the object the pawn is at, or null. Call it once, as the mod loads. It runs only for a wound
        /// dealt to a pawn the game places nowhere, and must not change anything.
        /// </summary>
        public static void Register(Func<Pawn, WorldObject> finder)
        {
            if (finder != null && !finders.Contains(finder))
            {
                finders.Add(finder);
            }
        }

        /// <summary>
        /// The finders for the mods loaded, from the mod's constructor, which the game calls with every mod's assemblies
        /// loaded. Each is looked up once, by its type's full name and its method's exact signature, and only from the
        /// mod that has it: an outpost has a pawn when it holds it, which a method of the same name elsewhere needn't mean.
        /// </summary>
        internal static void RegisterBuiltIn()
        {
            if (ModLister.GetActiveModWithIdentifier(FrameworkId, ignorePostfix: true) == null)
            {
                return;
            }
            Type outpost = AccessTools.TypeByName(OutpostType);
            if (outpost == null || !typeof(WorldObject).IsAssignableFrom(outpost))
            {
                return;
            }
            MethodInfo has = AccessTools.Method(outpost, "Has", new[] { typeof(Pawn) });
            if (has == null || has.IsStatic || has.ReturnType != typeof(bool))
            {
                Log.Warning("[Old Wounds] Vanilla Expanded Framework's outposts have no " + OutpostType
                    + ".Has(Pawn): a wound dealt at an outpost will have no place or date.");
                return;
            }
            Register(pawn =>
            {
                object[] args = { pawn };
                foreach (MapParent parent in Find.WorldObjects.MapParents)
                {
                    if (outpost.IsInstanceOfType(parent) && (bool)has.Invoke(parent, args))
                    {
                        return parent;
                    }
                }
                return null;
            });
        }

        /// <summary>
        /// The world object a pawn the game places nowhere is at, by the first finder to give one on a valid tile: its tile
        /// and its name. False with no finder, or none that knows.
        /// </summary>
        internal static bool TryFind(Pawn pawn, out PlanetTile tile, out string label)
        {
            // By index, as a finder could register another.
            for (int i = 0; i < finders.Count; i++)
            {
                Func<Pawn, WorldObject> finder = finders[i];
                try
                {
                    WorldObject found = finder(pawn);
                    PlanetTile at = found?.Tile ?? PlanetTile.Invalid;
                    if (at.Valid)
                    {
                        label = found.LabelCap;
                        tile = at;
                        return true;
                    }
                }
                catch (Exception e)
                {
                    MethodInfo method = finder.Method;
                    WoundCauses.ReportOnce("whereabouts from " + method.DeclaringType?.FullName + "." + method.Name, e);
                }
            }
            tile = PlanetTile.Invalid;
            label = null;
            return false;
        }
    }
}
