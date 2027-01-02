using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The line under a wound's cause that says when and where it happened, as the settings have it: "12th of Septober,
    /// 5502 (1 year, 2 quadrums ago) · age 34 · at New Hope" as the mod ships, with how long ago in the game's color for
    /// times. Built from plain values, so that the settings page can show it without a game. Translations are taken with
    /// their raw text: turned into a string the usual way, the game strips every tag, colors included. Those with a
    /// placeholder are filled as a cause's are (<see cref="CauseText.Fill"/>), so that a time's color is put on last. A
    /// place reads as it was recorded, whatever the game's formatting or the language would make of it: "Fort: alpha",
    /// "Sector A east" (<see cref="RichText.Keep"/>).
    /// </summary>
    internal static class TimeLine
    {
        /// <summary>Under this, a wound happened "just now": the game's own periods can't say less than an hour well.</summary>
        private const int JustNowTicks = GenDate.TicksPerHour;

        private static readonly OldWoundsSettings Defaults = new OldWoundsSettings();

        /// <summary>The settings in effect: the player's, or the mod's own before the game has made the mod.</summary>
        internal static OldWoundsSettings Settings => OldWoundsMod.Settings ?? Defaults;

        /// <summary>
        /// The line, or null when the settings show none of its parts, or none is known. <paramref name="date"/> is as
        /// the game writes a date; <paramref name="ticksAgo"/> how long ago; <paramref name="age"/> -1 and
        /// <paramref name="place"/> null when unknown. Without <paramref name="since"/>, the time is the date alone, and
        /// none where the settings show only the time since: something else on the tooltip says how long ago.
        /// </summary>
        internal static string? Format(OldWoundsSettings settings, string? date, int ticksAgo, int age, string? place, bool since = true)
        {
            List<string> parts = new List<string>(3);
            bool placeStarts = false;
            foreach (TimeLinePart part in settings.order)
            {
                if (!settings.Shows(part))
                {
                    continue;
                }
                string? text;
                switch (part)
                {
                    case TimeLinePart.Time:
                        text = since ? Time(settings, date, ticksAgo) : settings.timeStyle == TimeStyle.SinceOnly ? null : date;
                        break;
                    case TimeLinePart.Age:
                        text = age >= 0 ? CauseText.Fill("OldWounds.Age", age.Named("AGE")) : null;
                        break;
                    default:
                        text = string.IsNullOrEmpty(place) ? null : CauseText.Fill("OldWounds.Place", RichText.Keep(place).Named("PLACE"));
                        break;
                }
                if (!string.IsNullOrEmpty(text))
                {
                    placeStarts |= parts.Count == 0 && part == TimeLinePart.Place
                        && "OldWounds.Place".Translate().RawText.StartsWith("{PLACE}", StringComparison.Ordinal);
                    parts.Add(text);
                }
            }
            if (parts.Count == 0)
            {
                return null;
            }
            // The first part starts the line, whichever it is: "Age 34 · at New Hope". A translation can start it with the
            // place itself, which stays as it is.
            string line = string.Join(settings.Separator, parts);
            return placeStarts ? line : line.CapitalizeFirst();
        }

        /// <summary>
        /// For a wound saved before the mod: how long the game has had it, "On record for 1 year, 2 quadrums", or null when
        /// the settings don't show how long ago.
        /// </summary>
        internal static string? OnRecord(OldWoundsSettings settings, int ticks)
        {
            if (!settings.ShowsSince)
            {
                return null;
            }
            string period = ticks < JustNowTicks ? "OldWounds.LessThanAnHour".Translate().RawText : Period(ticks, settings.precision);
            return CauseText.Fill("OldWounds.OnRecord", Noun.Name(period, Color(settings)).Named("PERIOD"));
        }

        private static string? Time(OldWoundsSettings settings, string? date, int ticksAgo)
        {
            if (settings.timeStyle == TimeStyle.DateOnly)
            {
                return date;
            }
            string? since = Since(settings, ticksAgo);
            switch (settings.timeStyle)
            {
                case TimeStyle.SinceAndDate:
                    return date.NullOrEmpty() ? since : CauseText.Fill("OldWounds.SinceAndDate", since.Named("SINCE"), date.Named("DATE"));
                case TimeStyle.SinceOnly:
                    return since;
                default:
                    return date.NullOrEmpty() ? since : CauseText.Fill("OldWounds.DateAndSince", date.Named("DATE"), since.Named("SINCE"));
            }
        }

        /// <summary>"1 year, 2 quadrums ago", or "just now" under an hour: the period, or "just now", highlighted if set.</summary>
        private static string? Since(OldWoundsSettings settings, int ticksAgo)
        {
            if (ticksAgo < JustNowTicks)
            {
                return Noun.Name("OldWounds.JustNow".Translate().RawText, Color(settings)).ToString();
            }
            return CauseText.Fill("OldWounds.Ago", Noun.Name(Period(ticksAgo, settings.precision), Color(settings)).Named("PERIOD"));
        }

        /// <summary>The game's color for times, as it colors "1.6 years" in its own text, if the settings say so.</summary>
        private static Color? Color(OldWoundsSettings settings) => settings.highlightTime ? ColoredText.DateTimeColor : (Color?)null;

        /// <summary>A period of at least an hour, in the game's own words and formats.</summary>
        internal static string Period(int ticks, SincePrecision precision)
        {
            if (precision == SincePrecision.TwoUnits)
            {
                return ticks.ToStringTicksToPeriodVerbose();
            }
            if (precision == SincePrecision.Decimal)
            {
                return ticks.ToStringTicksToPeriod();
            }
            ticks.TicksToPeriod(out int years, out int quadrums, out int days, out float hoursFloat);
            if (years > 0)
            {
                return years == 1 ? "Period1Year".Translate() : "PeriodYears".Translate(years);
            }
            if (quadrums > 0)
            {
                return quadrums == 1 ? "Period1Quadrum".Translate() : "PeriodQuadrums".Translate(quadrums);
            }
            if (days > 0)
            {
                return days == 1 ? "Period1Day".Translate() : "PeriodDays".Translate(days);
            }
            int hours = Mathf.Max(1, Mathf.RoundToInt(hoursFloat));
            return hours == 1 ? "Period1Hour".Translate() : "PeriodHours".Translate(hours);
        }
    }
}
