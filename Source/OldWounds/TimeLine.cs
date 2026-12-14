using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The line under a wound's cause that says when and where it happened, as the settings have it: "12th of Septober,
    /// 5502 (1 year, 2 quadrums ago) · age 34 · at New Hope" as the mod ships. Built from plain values, so that the
    /// settings page can show it without a game.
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
        /// <paramref name="place"/> null when unknown.
        /// </summary>
        internal static string Format(OldWoundsSettings settings, string date, int ticksAgo, int age, string place)
        {
            List<string> parts = new List<string>(3);
            foreach (TimeLinePart part in settings.order)
            {
                if (!settings.Shows(part))
                {
                    continue;
                }
                string text;
                switch (part)
                {
                    case TimeLinePart.Time:
                        text = Time(settings, date, ticksAgo);
                        break;
                    case TimeLinePart.Age:
                        text = age >= 0 ? "OldWounds.Age".Translate(age.Named("AGE")).ToString() : null;
                        break;
                    default:
                        text = place.NullOrEmpty() ? null : "OldWounds.Place".Translate(place.Named("PLACE")).ToString();
                        break;
                }
                if (!text.NullOrEmpty())
                {
                    parts.Add(text);
                }
            }
            // The first part starts the line, whichever it is: "Age 34 · at New Hope".
            return parts.Count == 0 ? null : string.Join(settings.Separator, parts).CapitalizeFirst();
        }

        /// <summary>
        /// For a wound saved before the mod: how long the game has had it, "On record for 1 year, 2 quadrums", or null when
        /// the settings don't show how long ago.
        /// </summary>
        internal static string OnRecord(OldWoundsSettings settings, int ticks)
        {
            if (!settings.ShowsSince)
            {
                return null;
            }
            string period = ticks < JustNowTicks ? "OldWounds.LessThanAnHour".Translate().ToString() : Period(ticks, settings.precision);
            return "OldWounds.OnRecord".Translate(period.Named("PERIOD"));
        }

        private static string Time(OldWoundsSettings settings, string date, int ticksAgo)
        {
            string since = Since(ticksAgo, settings.precision);
            switch (settings.timeStyle)
            {
                case TimeStyle.SinceAndDate:
                    return date.NullOrEmpty() ? since : "OldWounds.SinceAndDate".Translate(since.Named("SINCE"), date.Named("DATE"));
                case TimeStyle.DateOnly:
                    return date;
                case TimeStyle.SinceOnly:
                    return since;
                default:
                    return date.NullOrEmpty() ? since : "OldWounds.DateAndSince".Translate(date.Named("DATE"), since.Named("SINCE"));
            }
        }

        /// <summary>"1 year, 2 quadrums ago", or "just now" under an hour.</summary>
        internal static string Since(int ticksAgo, SincePrecision precision)
        {
            if (ticksAgo < JustNowTicks)
            {
                return "OldWounds.JustNow".Translate();
            }
            return "OldWounds.Ago".Translate(Period(ticksAgo, precision).Named("PERIOD"));
        }

        /// <summary>A period of at least an hour, in the game's own words.</summary>
        internal static string Period(int ticks, SincePrecision precision)
        {
            if (precision == SincePrecision.TwoUnits)
            {
                return ticks.ToStringTicksToPeriodVerbose();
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
