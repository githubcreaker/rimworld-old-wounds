using HarmonyLib;
using UnityEngine;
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

        /// <summary>How the time line reads, loaded when the game creates the mod.</summary>
        internal static OldWoundsSettings Settings { get; private set; }

        public OldWoundsMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<OldWoundsSettings>();
            new Harmony(HarmonyId).PatchAll(typeof(OldWoundsMod).Assembly);
            try
            {
                Whereabouts.RegisterBuiltIn();
            }
            catch (System.Exception e)
            {
                WoundCauses.ReportOnce("whereabouts", e);
            }
        }

        /// <summary>The mod's name in Options > Mod options, and the title of its settings window.</summary>
        public override string SettingsCategory() => "Old Wounds";

        public override void DoSettingsWindowContents(Rect inRect) => SettingsWindow.Draw(inRect, Settings);
    }
}
