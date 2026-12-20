using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The settings page, in Options > Mod options: a warning first where "Who shot my leg off?" is loaded, which takes
    /// over part of the tooltip (WhoShot); a row for each part of the time line, with a switch and arrows to move it; how
    /// the time reads; what goes between the parts; what to highlight; and a preview on example wounds.
    /// </summary>
    internal static class SettingsWindow
    {
        private const float RowHeight = 30f;
        private const float ButtonHeight = 28f;
        private const float ArrowSize = 24f;
        private const float LabelWidth = 200f;
        private const float Gap = 12f;

        // A checkbox at the end of its label, as the game's CheckboxLabeled draws one, and the gap it leaves before it.
        private const float BoxWidth = 24f + 10f;

        // Two columns: the labels, after the arrows that move a part, and the buttons and the separator's field. The labels'
        // is as wide as LabelWidth, or as the longest label in it, as a translation's may be, where that leaves the controls
        // this much.
        private const float LabelX = 2f * ArrowSize + 4f + Gap;
        private const float ControlRoom = 260f;

        // The example wounds in the preview. The older one: a year, two quadrums, three days and five hours ago, on the
        // 12th of Septober 5502 at longitude 0, when the pawn was 34, at an example place. The fresh one: a quarter of an
        // hour ago. The one saved before the mod: on record as long as the older one.
        internal const int SampleTicksAgo = GenDate.TicksPerYear + 2 * GenDate.TicksPerQuadrum + 3 * GenDate.TicksPerDay + 5 * GenDate.TicksPerHour;
        internal const long SampleAbsTicks = 2L * GenDate.TicksPerYear + 2L * GenDate.TicksPerQuadrum + 11L * GenDate.TicksPerDay + 9L * GenDate.TicksPerHour;
        internal const int SampleFreshTicks = GenDate.TicksPerHour / 4;
        internal const int SampleAge = 34;

        /// <summary>
        /// For the tests: each control the last draw made, from the page's corner, by name: <c>show.Time</c>, <c>up.1</c>,
        /// <c>down.0</c> (by row), <c>style</c>, <c>precision</c>, <c>separator</c>, <c>separatorDefault</c>,
        /// <c>highlightNames</c>, <c>highlightTime</c>, <c>reset</c>, and <c>warning</c> where there is one.
        /// </summary>
        internal static readonly Dictionary<string, Rect> LastControls = new Dictionary<string, Rect>();

        /// <summary>For the tests: the preview's time lines the last draw showed, in its order, as drawn.</summary>
        internal static readonly List<string> LastPreview = new List<string>();

        /// <summary>
        /// For the tests: the warning the last draw showed at the top, where "Who shot my leg off?" is loaded, or null; its
        /// box is <c>LastControls["warning"]</c>.
        /// </summary>
        internal static string LastWarning { get; private set; }

        /// <summary>For the tests: the cause line the last draw showed over the older example wound's time line.</summary>
        internal static string LastPreviewCause { get; private set; }

        // The older example wound's cause: a named attacker, of a faction, with a good assault rifle.
        private static readonly WoundCause SampleCause = new WoundCause
        {
            evidence = Evidence.Observed, attackerNamed = true, weaponDef = "Gun_AssaultRifle", quality = (int)QualityCategory.Good,
        };

        /// <summary>
        /// For the tests: the space the last draw had, the height its contents took, and whether they scrolled, as they do
        /// where they don't fit: at a large UI scale, or in a translation that takes more lines.
        /// </summary>
        internal static Vector2 LastSize { get; private set; }

        internal static float LastHeight { get; private set; }

        internal static bool LastScrolls { get; private set; }

        /// <summary>For the tests: where the reset button was drawn, scrolled as the page was, in the windows' coordinates.</summary>
        internal static Rect LastResetOnScreen { get; private set; }

        /// <summary>Where the page is scrolled to.</summary>
        internal static Vector2 Scroll;

        // The height the contents took the draw before: the view needs it before they are drawn.
        private static float contentHeight;

        /// <summary>
        /// Draws the page, in a view that scrolls where it doesn't fit, sized from the height of the draw before; returns
        /// the height its contents took. Control positions are from the contents' corner, the page's when not scrolled.
        /// </summary>
        internal static float Draw(Rect inRect, OldWoundsSettings settings)
        {
            LastControls.Clear();
            LastPreview.Clear();
            LastSize = inRect.size;
            LastScrolls = contentHeight > inRect.height;
            Rect view = new Rect(0f, 0f, inRect.width - (LastScrolls ? GenUI.ScrollBarWidth : 0f), Mathf.Max(contentHeight, inRect.height));
            Widgets.BeginScrollView(inRect, ref Scroll, view);
            // One column: a listing that runs out of height otherwise goes on in a second, to the right, where the page
            // cuts it off, and reports only the first's height.
            Listing_Standard listing = new Listing_Standard { maxOneColumn = true };
            listing.Begin(view);
            LastWarning = null;
            if (WhoShot.Loaded)
            {
                // Filled as the tooltip's texts are, so that nothing after the name's question mark is capitalized.
                LastWarning = CauseText.Fill("OldWounds.Settings.WhoShot", WhoShot.LoadedName.Named("MOD"));
                Warning(listing, LastWarning);
                listing.Gap(4f);
            }
            listing.Label("OldWounds.Settings.Intro".Translate());
            listing.GapLine();

            float labels = LabelsWidth(listing.ColumnWidth);
            for (int i = 0; i < settings.order.Count; i++)
            {
                PartRow(listing.GetRect(RowHeight), labels, settings, i);
            }
            listing.Gap(6f);
            PrecisionRow(listing.GetRect(RowHeight), labels, settings);
            SeparatorRow(listing.GetRect(RowHeight), labels, settings);
            listing.Gap(6f);
            Switch(listing.GetRect(RowHeight), labels, "highlightNames", ref settings.highlightNames, true);
            Switch(listing.GetRect(RowHeight), labels, "highlightTime", ref settings.highlightTime, settings.ShowsSince);

            listing.GapLine();
            listing.Label("OldWounds.Settings.Preview".Translate());
            string date = GenDate.DateFullStringAt(SampleAbsTicks, Vector2.zero);
            string place = "OldWounds.Settings.SamplePlace".Translate();
            LastPreviewCause = SampleCauseLine();
            Preview(listing, "OldWounds.Settings.PreviewOld", TimeLine.Format(settings, date, SampleTicksAgo, SampleAge, place), LastPreviewCause);
            Preview(listing, "OldWounds.Settings.PreviewFresh", TimeLine.Format(settings, date, SampleFreshTicks, SampleAge, place));
            Preview(listing, "OldWounds.Settings.PreviewBeforeMod", TimeLine.OnRecord(settings, SampleTicksAgo));

            listing.GapLine();
            Rect reset = listing.GetRect(ButtonHeight);
            string resetLabel = "OldWounds.Settings.Reset".Translate();
            reset.width = ButtonWidth(220f, reset.width, resetLabel);
            LastControls["reset"] = reset;
            LastResetOnScreen = UI.GUIToScreenRect(reset);
            if (Button(reset, resetLabel, !settings.IsDefault))
            {
                settings.Reset();
                // A focused text field keeps showing what it had: let go of the separator's.
                GUI.FocusControl(null);
            }

            LastHeight = contentHeight = listing.CurHeight;
            listing.End();
            Widgets.EndScrollView();
            return LastHeight;
        }

        /// <summary>A warning, in the game's readable red, in a box of its own across the page.</summary>
        private static void Warning(Listing_Standard listing, string text)
        {
            const float Across = 8f;
            const float Down = 5f;
            float height = Text.CalcHeight(text, listing.ColumnWidth - 2f * Across) + 2f * Down;
            Rect box = listing.GetRect(height);
            LastControls["warning"] = box;
            Color red = ColorLibrary.RedReadable;
            Widgets.DrawBoxSolid(box, new Color(red.r, red.g, red.b, 0.12f));
            GUI.color = red;
            Widgets.DrawBox(box);
            Widgets.Label(box.ContractedBy(Across, Down), text);
            GUI.color = Color.white;
        }

        /// <summary>The labels' column's width, on a page this wide.</summary>
        private static float LabelsWidth(float page)
        {
            float longest = Mathf.Max(Text.CalcSize(PrecisionRowLabel).x, Text.CalcSize(SeparatorRowLabel).x);
            foreach (TimeLinePart part in OldWoundsSettings.DefaultOrder)
            {
                longest = Mathf.Max(longest, Text.CalcSize(PartLabel(part)).x + BoxWidth);
            }
            return Mathf.Max(LabelWidth, Mathf.Min(longest, page - LabelX - Gap - ControlRoom));
        }

        /// <summary>
        /// A button's width: its usual one, or what the longest label it can show takes, as in a translation, so that it
        /// doesn't change with the choice; and no more than the room there is.
        /// </summary>
        private static float ButtonWidth(float usual, float room, params string[] labels)
        {
            const float Padding = 10f;
            foreach (string label in labels)
            {
                usual = Mathf.Max(usual, Text.CalcSize(label).x + 2f * Padding);
            }
            return Mathf.Min(usual, room);
        }

        private static void PartRow(Rect row, float labels, OldWoundsSettings settings, int index)
        {
            TimeLinePart part = settings.order[index];
            Widgets.DrawHighlightIfMouseover(row);

            Rect up = new Rect(row.x, row.y + (row.height - ArrowSize) / 2f, ArrowSize, ArrowSize);
            Rect down = new Rect(up.xMax + 4f, up.y, ArrowSize, ArrowSize);
            LastControls["up." + index] = up;
            LastControls["down." + index] = down;
            if (Arrow(up, TexButton.ReorderUp, index > 0, "OldWounds.Settings.MoveUp"))
            {
                settings.Move(index, -1);
            }
            if (Arrow(down, TexButton.ReorderDown, index < settings.order.Count - 1, "OldWounds.Settings.MoveDown"))
            {
                settings.Move(index, 1);
            }

            Rect check = new Rect(row.x + LabelX, row.y, labels, row.height);
            LastControls["show." + part] = check;
            bool shown = settings.Shows(part);
            Widgets.CheckboxLabeled(check, PartLabel(part), ref shown);
            if (shown != settings.Shows(part))
            {
                settings.SetShown(part, shown);
            }

            if (part == TimeLinePart.Time)
            {
                float left = LabelX + labels + Gap;
                float width = ButtonWidth(260f, row.width - left, Array.ConvertAll((TimeStyle[])Enum.GetValues(typeof(TimeStyle)), StyleLabel));
                Rect style = new Rect(row.x + left, row.y + (row.height - ButtonHeight) / 2f, width, ButtonHeight);
                LastControls["style"] = style;
                if (Button(style, StyleLabel(settings.timeStyle), settings.showTime))
                {
                    List<FloatMenuOption> options = new List<FloatMenuOption>();
                    foreach (TimeStyle choice in Enum.GetValues(typeof(TimeStyle)))
                    {
                        options.Add(new FloatMenuOption(StyleLabel(choice), () => settings.timeStyle = choice));
                    }
                    Find.WindowStack.Add(new FloatMenu(options));
                }
            }
        }

        private static void PrecisionRow(Rect row, float labels, OldWoundsSettings settings)
        {
            Label(new Rect(row.x + LabelX, row.y, labels, row.height), PrecisionRowLabel, settings.ShowsSince);
            float left = LabelX + labels + Gap;
            float width = ButtonWidth(360f, row.width - left, Array.ConvertAll((SincePrecision[])Enum.GetValues(typeof(SincePrecision)), PrecisionLabel));
            Rect button = new Rect(row.x + left, row.y + (row.height - ButtonHeight) / 2f, width, ButtonHeight);
            LastControls["precision"] = button;
            if (Button(button, PrecisionLabel(settings.precision), settings.ShowsSince))
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>();
                foreach (SincePrecision choice in Enum.GetValues(typeof(SincePrecision)))
                {
                    options.Add(new FloatMenuOption(PrecisionLabel(choice), () => settings.precision = choice));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
        }

        private static void SeparatorRow(Rect row, float labels, OldWoundsSettings settings)
        {
            Label(new Rect(row.x + LabelX, row.y, labels, row.height), SeparatorRowLabel, true);
            Rect field = new Rect(row.x + LabelX + labels + Gap, row.y + (row.height - 24f) / 2f, 100f, 24f);
            LastControls["separator"] = field;
            TooltipHandler.TipRegion(field, "OldWounds.Settings.SeparatorTip".Translate());
            string shown = settings.Separator;
            string typed = Widgets.TextField(field, shown, 12);
            if (typed != shown)
            {
                // Typing the language's own separator goes back to following it.
                settings.separator = typed == "OldWounds.Separator".Translate().ToString() ? null : typed;
            }
            string label = "OldWounds.Settings.SeparatorDefault".Translate();
            float width = ButtonWidth(120f, row.xMax - field.xMax - Gap, label);
            Rect reset = new Rect(field.xMax + Gap, row.y + (row.height - ButtonHeight) / 2f, width, ButtonHeight);
            LastControls["separatorDefault"] = reset;
            if (Button(reset, label, settings.separator != null))
            {
                settings.separator = null;
                GUI.FocusControl(null);
            }
            TooltipHandler.TipRegion(reset, "OldWounds.Settings.SeparatorDefaultTip".Translate());
        }

        /// <summary>
        /// A switch in the labels' column, dimmed and not taking clicks when it would change nothing shown. Nothing is to
        /// its right, so a label too long for the column, as in a translation, takes more of the row, on one line.
        /// </summary>
        private static void Switch(Rect row, float labels, string name, ref bool value, bool enabled)
        {
            Widgets.DrawHighlightIfMouseover(row);
            string key = "OldWounds.Settings." + char.ToUpperInvariant(name[0]) + name.Substring(1);
            string label = key.Translate();
            // As CheckboxLabeled sizes the label, beside the box, and its own gap when it fits the label.
            float width = Mathf.Min(row.width - LabelX, Mathf.Max(labels, Text.CalcSize(label).x + BoxWidth));
            Rect check = new Rect(row.x + LabelX, row.y, width, row.height);
            LastControls[name] = check;
            Widgets.CheckboxLabeled(check, label, ref value, disabled: !enabled);
            TooltipHandler.TipRegion(check, (key + "Tip").Translate());
        }

        /// <summary>"Cause: " and the older example wound's cause, as a tooltip shows it with these settings.</summary>
        private static string SampleCauseLine()
        {
            // Set each time, as they follow the language; the cause's text is cached per language and highlighting.
            SampleCause.attacker = "OldWounds.Settings.SampleAttacker".Translate().RawText;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner");
            SampleCause.attackerIs = kind != null ? SavedLabel.Of(kind) : null;
            SampleCause.attackerFaction = "OldWounds.Settings.SampleFaction".Translate().RawText;
            // The game's own label for the rifle, or this, where a mod has removed it.
            SampleCause.weaponLabel = "OldWounds.Settings.SampleWeapon".Translate().RawText;
            return "Cause".Translate().RawText + ": " + CauseText.Description(SampleCause, null);
        }

        private static void Preview(Listing_Standard listing, string key, string line, string cause = null)
        {
            LastPreview.Add(line);
            listing.Label(key.Translate());
            if (cause != null)
            {
                listing.Label(cause.Colorize(ColoredText.SubtleGrayColor));
            }
            listing.Label((line ?? "OldWounds.Settings.NoLine".Translate().RawText).Colorize(ColoredText.SubtleGrayColor));
            listing.Gap(2f);
        }

        /// <summary>A text button, dimmed and not taking clicks when it would change nothing.</summary>
        private static bool Button(Rect rect, string label, bool enabled)
        {
            Color color = GUI.color;
            if (!enabled)
            {
                GUI.color = Widgets.InactiveColor;
            }
            bool clicked = Widgets.ButtonText(rect, label, active: enabled);
            GUI.color = color;
            return clicked && enabled;
        }

        private static bool Arrow(Rect rect, Texture2D texture, bool enabled, string tipKey)
        {
            if (!enabled)
            {
                Color color = GUI.color;
                GUI.color = Widgets.InactiveColor;
                GUI.DrawTexture(rect, texture);
                GUI.color = color;
                return false;
            }
            return Widgets.ButtonImage(rect, texture, tooltip: tipKey.Translate());
        }

        private static void Label(Rect rect, string text, bool enabled)
        {
            TextAnchor anchor = Text.Anchor;
            Color color = GUI.color;
            Text.Anchor = TextAnchor.MiddleLeft;
            if (!enabled)
            {
                GUI.color = Widgets.InactiveColor;
            }
            Widgets.Label(rect, text);
            GUI.color = color;
            Text.Anchor = anchor;
        }

        private static string PrecisionRowLabel => "OldWounds.Settings.Precision".Translate();

        private static string SeparatorRowLabel => "OldWounds.Settings.Separator".Translate();

        private static string PartLabel(TimeLinePart part) => ("OldWounds.Settings." + part).Translate();

        private static string StyleLabel(TimeStyle style) => ("OldWounds.Settings." + style).Translate();

        private static string PrecisionLabel(SincePrecision precision) =>
            ("OldWounds.Settings." + precision).Translate(TimeLine.Period(SampleTicksAgo, precision).Named("EXAMPLE"));
    }
}
