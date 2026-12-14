using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The settings page, in Options > Mod options: a row for each part of the time line, with a switch and arrows to move
    /// it; how the time reads; what goes between the parts; what to highlight; and a preview on example wounds.
    /// </summary>
    internal static class SettingsWindow
    {
        private const float RowHeight = 30f;
        private const float ButtonHeight = 28f;
        private const float ArrowSize = 24f;
        private const float LabelWidth = 200f;
        private const float Gap = 12f;

        // Two columns: the labels, after the arrows that move a part, and the buttons and the separator's field.
        private const float LabelX = 2f * ArrowSize + 4f + Gap;
        private const float ControlX = LabelX + LabelWidth + Gap;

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
        /// <c>highlightNames</c>, <c>highlightTime</c> and <c>reset</c>.
        /// </summary>
        internal static readonly Dictionary<string, Rect> LastControls = new Dictionary<string, Rect>();

        /// <summary>For the tests: the preview's time lines the last draw showed, in its order, as drawn.</summary>
        internal static readonly List<string> LastPreview = new List<string>();

        /// <summary>For the tests: the cause line the last draw showed over the older example wound's time line.</summary>
        internal static string LastPreviewCause { get; private set; }

        // The older example wound's cause: a named attacker, of a faction, with a good assault rifle.
        private static readonly WoundCause SampleCause = new WoundCause
        {
            evidence = Evidence.Observed, attackerNamed = true, weaponDef = "Gun_AssaultRifle", quality = (int)QualityCategory.Good,
        };

        /// <summary>For the tests: the space the last draw had, and the height it used of it.</summary>
        internal static Vector2 LastSize { get; private set; }

        internal static float LastHeight { get; private set; }

        /// <summary>Draws the page; returns the height it used.</summary>
        internal static float Draw(Rect inRect, OldWoundsSettings settings)
        {
            LastControls.Clear();
            LastPreview.Clear();
            LastSize = inRect.size;
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);
            listing.Label("OldWounds.Settings.Intro".Translate());
            listing.GapLine();

            for (int i = 0; i < settings.order.Count; i++)
            {
                PartRow(listing.GetRect(RowHeight), settings, i);
            }
            listing.Gap(6f);
            PrecisionRow(listing.GetRect(RowHeight), settings);
            SeparatorRow(listing.GetRect(RowHeight), settings);
            listing.Gap(6f);
            Switch(listing.GetRect(RowHeight), "highlightNames", ref settings.highlightNames, true);
            Switch(listing.GetRect(RowHeight), "highlightTime", ref settings.highlightTime, settings.ShowsSince);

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
            reset.width = Mathf.Min(reset.width, 220f);
            LastControls["reset"] = reset;
            if (Button(reset, "OldWounds.Settings.Reset".Translate(), !settings.IsDefault))
            {
                settings.Reset();
                // A focused text field keeps showing what it had: let go of the separator's.
                GUI.FocusControl(null);
            }

            LastHeight = listing.CurHeight;
            listing.End();
            return LastHeight;
        }

        private static void PartRow(Rect row, OldWoundsSettings settings, int index)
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

            Rect check = new Rect(row.x + LabelX, row.y, LabelWidth, row.height);
            LastControls["show." + part] = check;
            bool shown = settings.Shows(part);
            Widgets.CheckboxLabeled(check, PartLabel(part), ref shown);
            if (shown != settings.Shows(part))
            {
                settings.SetShown(part, shown);
            }

            if (part == TimeLinePart.Time)
            {
                Rect style = new Rect(row.x + ControlX, row.y + (row.height - ButtonHeight) / 2f, Mathf.Min(260f, row.width - ControlX), ButtonHeight);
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

        private static void PrecisionRow(Rect row, OldWoundsSettings settings)
        {
            Label(new Rect(row.x + LabelX, row.y, LabelWidth, row.height), "OldWounds.Settings.Precision".Translate(), settings.ShowsSince);
            Rect button = new Rect(row.x + ControlX, row.y + (row.height - ButtonHeight) / 2f, Mathf.Min(360f, row.width - ControlX), ButtonHeight);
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

        private static void SeparatorRow(Rect row, OldWoundsSettings settings)
        {
            Label(new Rect(row.x + LabelX, row.y, LabelWidth, row.height), "OldWounds.Settings.Separator".Translate(), true);
            Rect field = new Rect(row.x + ControlX, row.y + (row.height - 24f) / 2f, 100f, 24f);
            LastControls["separator"] = field;
            TooltipHandler.TipRegion(field, "OldWounds.Settings.SeparatorTip".Translate());
            string shown = settings.Separator;
            string typed = Widgets.TextField(field, shown, 12);
            if (typed != shown)
            {
                // Typing the language's own separator goes back to following it.
                settings.separator = typed == "OldWounds.Separator".Translate().ToString() ? null : typed;
            }
            Rect reset = new Rect(field.xMax + Gap, row.y + (row.height - ButtonHeight) / 2f, 120f, ButtonHeight);
            LastControls["separatorDefault"] = reset;
            if (Button(reset, "OldWounds.Settings.SeparatorDefault".Translate(), settings.separator != null))
            {
                settings.separator = null;
                GUI.FocusControl(null);
            }
            TooltipHandler.TipRegion(reset, "OldWounds.Settings.SeparatorDefaultTip".Translate());
        }

        /// <summary>A switch in the labels' column, dimmed and not taking clicks when it would change nothing shown.</summary>
        private static void Switch(Rect row, string name, ref bool value, bool enabled)
        {
            Widgets.DrawHighlightIfMouseover(row);
            Rect check = new Rect(row.x + LabelX, row.y, LabelWidth, row.height);
            LastControls[name] = check;
            string key = "OldWounds.Settings." + char.ToUpperInvariant(name[0]) + name.Substring(1);
            Widgets.CheckboxLabeled(check, key.Translate(), ref value, disabled: !enabled);
            TooltipHandler.TipRegion(check, (key + "Tip").Translate());
        }

        /// <summary>"Cause: " and the older example wound's cause, as a tooltip shows it with these settings.</summary>
        private static string SampleCauseLine()
        {
            // Set each time, as they follow the language; the cause's text is cached per language and highlighting.
            SampleCause.attacker = "OldWounds.Settings.SampleAttacker".Translate().RawText;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner");
            string faction = "OldWounds.Settings.SampleFaction".Translate().RawText;
            SampleCause.attackerDetails = kind != null ? kind.label + ", " + faction : faction;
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

        private static string PartLabel(TimeLinePart part) => ("OldWounds.Settings." + part).Translate();

        private static string StyleLabel(TimeStyle style) => ("OldWounds.Settings." + style).Translate();

        private static string PrecisionLabel(SincePrecision precision) =>
            ("OldWounds.Settings." + precision).Translate(TimeLine.Period(SampleTicksAgo, precision).Named("EXAMPLE"));
    }
}
