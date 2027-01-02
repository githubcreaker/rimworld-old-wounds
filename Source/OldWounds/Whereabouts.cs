using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// Where a pawn is when the game can't say: on no map and in no caravan, at a world object of another mod's that keeps
    /// its pawns itself, as Vanilla Expanded Framework's outposts do (DESIGN.md, section 4.4). A wound dealt there gets
    /// that object's name, tile and date, as one dealt on a map gets the map's. Where the game gives the pawn a tile, as
    /// that of a world object holding it, the wound has that tile and its date, and a finder can still give its name.
    ///
    /// A finder is given the pawn and gives the world object it is at, or null. The first to give one that is in the world,
    /// not destroyed and on a tile the world has wins, and any other is passed over. Old Wounds brings one for Vanilla
    /// Expanded Framework's outposts, which covers those of every mod built on them, as Vanilla Outposts Expanded, and
    /// another mod can add its own with <see cref="Register"/>. A finder that throws is reported once and the next one
    /// asked, so that no finder can stop a wound being recorded.
    /// </summary>
    public static class Whereabouts
    {
        private const string FrameworkId = "OskarPotocki.VanillaFactionsExpanded.Core";
        private const string OutpostType = "Outposts.Outpost";

        private static readonly List<Func<Pawn, WorldObject?>> finders = new List<Func<Pawn, WorldObject?>>();

        /// <summary>
        /// Adds a finder for the pawns a world object of the calling mod's holds on no map and in no caravan: given a
        /// pawn, it gives the object the pawn is at, or null. Call it once, as the mod loads. It runs only for a wound
        /// dealt to a pawn on no map and in no caravan, whether or not the game gives the pawn a tile, and must not change
        /// anything.
        /// </summary>
        public static void Register(Func<Pawn, WorldObject?>? finder)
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
        /// With that mod loaded but without them, as after an update of it, a warning says so once.
        /// </summary>
        internal static void RegisterBuiltIn()
        {
            if (Optional.Active(FrameworkId) == null)
            {
                return;
            }
            Func<Pawn, WorldObject?>? finder = OutpostFinder(AccessTools.TypeByName(OutpostType), out string? missing);
            if (missing != null)
            {
                Optional.Missing(FrameworkId, missing, "a wound dealt at an outpost will have no place or date.");
                return;
            }
            Register(finder);
            Optional.Used(FrameworkId, "a wound dealt at one of its outposts gets the outpost's name, tile and date");
        }

        /// <summary>
        /// For the developer summary: the mod each finder registered is from, in the order they are asked, by the assembly
        /// its code is in; the assembly's own name for one no loaded mod has, and "an unknown assembly" for code in none,
        /// as a method compiled at run time.
        /// </summary>
        internal static List<string> FinderMods() =>
            finders.Select(finder => finder.Method.DeclaringType?.Assembly).Select(assembly =>
                LoadedModManager.RunningModsListForReading.FirstOrDefault(mod => mod.assemblies.loadedAssemblies.Contains(assembly))?.Name
                    ?? assembly?.GetName().Name ?? "an unknown assembly").ToList();

        /// <summary>
        /// The finder for a class of outposts, which hold their pawns themselves: a map parent, as an outpost on the
        /// planet is, whose <c>Has(Pawn)</c> says whether it holds a pawn. Null, with what the class lacks, for a class
        /// that isn't one, or has no such method: none, a static one, a generic one, or one that takes or gives anything
        /// else. A generic one or a static one beside it is passed over.
        /// </summary>
        internal static Func<Pawn, WorldObject?>? OutpostFinder(Type? outpost, out string? missing)
        {
            if (outpost == null || !typeof(MapParent).IsAssignableFrom(outpost))
            {
                missing = "map parent class " + (outpost?.FullName ?? OutpostType);
                return null;
            }
            MethodInfo? has = HasMethod(outpost);
            if (has == null)
            {
                missing = "method bool " + outpost.FullName + ".Has(Pawn)";
                return null;
            }
            missing = null;
            return pawn =>
            {
                object[] args = { pawn };
                foreach (MapParent parent in Find.WorldObjects.MapParents)
                {
                    if (outpost.IsInstanceOfType(parent) && has.Invoke(parent, args) is true)
                    {
                        return parent;
                    }
                }
                return null;
            };
        }

        /// <summary>
        /// The class's own <c>bool Has(Pawn)</c>, an instance method and not generic, or else the nearest of its base
        /// classes'; null with none, or more than one in one class. Never throws: a lookup that does is taken for none.
        /// </summary>
        private static MethodInfo? HasMethod(Type outpost)
        {
            try
            {
                for (Type? type = outpost; type != null; type = type.BaseType)
                {
                    MethodInfo[] found = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Where(m => m.Name == "Has" && !m.ContainsGenericParameters && m.ReturnType == typeof(bool)
                            && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Pawn) }))
                        .ToArray();
                    if (found.Length > 0)
                    {
                        return found.Length == 1 ? found[0] : null;
                    }
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// The world object a pawn on no map and in no caravan is at, by the first finder to give a usable one: in the
        /// world, not destroyed, on a tile the world has, and, where the game gives the pawn a tile, as that of a world
        /// object that holds it, on that tile. Its tile, the tile's longitude, for the date there, and its name. A finder
        /// that gives anything else is passed over for the next. False with no finder, or none that knows.
        /// </summary>
        internal static bool TryFind(Pawn pawn, PlanetTile on, out PlanetTile tile, out float longitude, out string? label)
        {
            // By index, as a finder could register another.
            for (int i = 0; i < finders.Count; i++)
            {
                Func<Pawn, WorldObject?> finder = finders[i];
                try
                {
                    WorldObject? found = finder(pawn);
                    if (found == null || found.Destroyed || !found.Spawned || !OnPlanet(found.Tile) || (on.Valid && found.Tile != on))
                    {
                        continue;
                    }
                    PlanetTile at = found.Tile;
                    float x = Find.WorldGrid.LongLatOf(at).x;
                    label = NameOf(found);
                    longitude = x;
                    tile = at;
                    return true;
                }
                catch (Exception e)
                {
                    MethodInfo method = finder.Method;
                    WoundCauses.ReportOnce("whereabouts from " + method.DeclaringType?.FullName + "." + method.Name, e);
                }
            }
            tile = PlanetTile.Invalid;
            longitude = 0f;
            label = null;
            return false;
        }

        /// <summary>
        /// What a wound calls the place: its name as it was entered, "fort: alpha", or, for one with no name, what it is,
        /// with a capital, as the game labels it: "Caravan". The game's own <c>LabelCap</c> makes a capital of a name's
        /// first letter too. A named place in orbit doesn't say it has a name, so its label is compared with its name.
        /// </summary>
        internal static string NameOf(WorldObject at)
        {
            string label = at.Label;
            return at.HasName || at is INameableWorldObject named && !label.NullOrEmpty() && named.Name == label ? label : at.LabelCap;
        }

        /// <summary>
        /// Whether the world has the tile: a valid ID, on a layer it has, within that layer's tiles. <c>PlanetTile.Valid</c>
        /// tests the ID alone, and the game's own lookup of a layer the world doesn't have throws, as its comparison of two
        /// tiles with one ID on different layers does.
        /// </summary>
        internal static bool OnPlanet(PlanetTile tile)
        {
            if (!tile.Valid)
            {
                return false;
            }
            PlanetLayer layer;
            try
            {
                layer = tile.Layer;
            }
            catch (KeyNotFoundException)
            {
                return false;
            }
            return layer != null && layer.InBounds(tile.tileId);
        }
    }
}
