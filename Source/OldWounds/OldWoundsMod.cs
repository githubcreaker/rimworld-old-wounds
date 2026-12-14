using HarmonyLib;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The mod's entry point. The game creates it after loading the mods' assemblies and before loading any def, and the
    /// patches go in then, so that they see every hediff added from the first game on. See DESIGN.md.
    /// </summary>
    public class OldWoundsMod : Mod
    {
        internal const string HarmonyId = "githubcreaker.OldWounds";

        public OldWoundsMod(ModContentPack content) : base(content)
        {
            new Harmony(HarmonyId).PatchAll(typeof(OldWoundsMod).Assembly);
        }
    }
}
