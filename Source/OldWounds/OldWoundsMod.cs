using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The mod's entry point. The game creates it after loading the mods' assemblies and before loading any def, and the
    /// patches go in then, so that they see every hediff added from the first game on. Each patch class goes in on its
    /// own, and the finders after them, so that one that fails, as the patch for another mod could after an update of it,
    /// leaves the rest in place. See DESIGN.md.
    /// </summary>
    public class OldWoundsMod : Mod
    {
        internal const string HarmonyId = "githubcreaker.OldWounds";

        /// <summary>How the time line reads, loaded when the game creates the mod.</summary>
        internal static OldWoundsSettings? Settings { get; private set; }

        /// <summary>The version in About.xml, or else the one in the DLL, for the developer summary.</summary>
        internal static string? Version { get; private set; }

        /// <summary>The patch classes that failed to go in, each reported once, for the developer summary.</summary>
        internal static IReadOnlyList<string> FailedPatches { get; private set; } = new List<string>();

        public OldWoundsMod(ModContentPack content) : base(content)
        {
            Version = content?.ModMetaData?.ModVersion;
            if (string.IsNullOrEmpty(Version))
            {
                Version = typeof(OldWoundsMod).Assembly.GetName().Version?.ToString(3);
            }
            Settings = GetSettings<OldWoundsSettings>();
            FailedPatches = Patches.Apply(new Harmony(HarmonyId), Patches.Classes);
            try
            {
                Patches.NoteUses();
            }
            catch (System.Exception e)
            {
                WoundCauses.ReportOnce("summary", e);
            }
            try
            {
                Whereabouts.RegisterBuiltIn();
            }
            catch (System.Exception e)
            {
                WoundCauses.ReportOnce("whereabouts", e);
            }
            // With "Who shot my leg off?" loaded, what Old Wounds leaves to it, in the log whether or not in developer mode.
            WhoShot.Report();
        }

        /// <summary>
        /// The mod's name in Options > Mod options, and the title of its settings window. Only shown: the game names the
        /// settings' file by the mod's folder and this class.
        /// </summary>
        public override string SettingsCategory() => "OldWounds.Settings.Title".Translate();

        public override void DoSettingsWindowContents(Rect inRect) => SettingsWindow.Draw(inRect, TimeLine.Settings);
    }
}
