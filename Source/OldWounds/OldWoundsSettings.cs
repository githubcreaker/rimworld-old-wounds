using System.Collections.Generic;
using Verse;

namespace OldWounds
{
    /// <summary>A part of the time line under a wound's cause.</summary>
    public enum TimeLinePart
    {
        /// <summary>When it happened: the date, how long ago, or both, as <see cref="TimeStyle"/> says.</summary>
        Time,

        /// <summary>The pawn's age then.</summary>
        Age,

        /// <summary>Where it happened: the map or the caravan.</summary>
        Place,
    }

    /// <summary>What the time part shows.</summary>
    public enum TimeStyle
    {
        /// <summary>"12th of Septober, 5502 (1 year, 2 quadrums ago)".</summary>
        DateAndSince,

        /// <summary>"1 year, 2 quadrums ago (12th of Septober, 5502)".</summary>
        SinceAndDate,

        /// <summary>"12th of Septober, 5502".</summary>
        DateOnly,

        /// <summary>"1 year, 2 quadrums ago".</summary>
        SinceOnly,
    }

    /// <summary>How precisely the time part says how long ago.</summary>
    public enum SincePrecision
    {
        /// <summary>The two largest units, as the game writes periods: "1 year, 2 quadrums".</summary>
        TwoUnits,

        /// <summary>The largest unit only: "1 year".</summary>
        OneUnit,

        /// <summary>
        /// One unit with a decimal, as the game writes periods elsewhere: "1.6 years", "3.2 days", "5 hours". It has no
        /// quadrums: under a year it counts days.
        /// </summary>
        Decimal,
    }

    /// <summary>
    /// How the line under each wound's cause reads, and what a cause highlights (DESIGN.md, section 4.5). Display only: the
    /// causes keep raw ticks and plain names, so a change applies to every wound at once, and nothing about it is saved
    /// with a game. Kept in RimWorld's Config folder.
    /// </summary>
    public class OldWoundsSettings : ModSettings
    {
        internal static readonly TimeLinePart[] DefaultOrder = { TimeLinePart.Time, TimeLinePart.Age, TimeLinePart.Place };

        /// <summary>The parts in the order the line shows them: each part once.</summary>
        internal List<TimeLinePart> order = new List<TimeLinePart>(DefaultOrder);

        internal bool showTime = true;
        internal bool showAge = true;
        internal bool showPlace = true;
        internal TimeStyle timeStyle = TimeStyle.DateAndSince;
        internal SincePrecision precision = SincePrecision.TwoUnits;

        /// <summary>What goes between the parts, or null for the translation's own, which changes with the language.</summary>
        internal string? separator;

        /// <summary>Names in a cause in the game's color for names, as the game's own cause line has them.</summary>
        internal bool highlightNames = true;

        /// <summary>How long ago in the game's color for times, as the game's own text has it.</summary>
        internal bool highlightTime = true;

        /// <summary>What goes between the parts now.</summary>
        internal string Separator => separator ?? "OldWounds.Separator".Translate().ToString();

        /// <summary>Whether the line says how long ago, which also decides whether a wound saved before the mod says how long the game has had it.</summary>
        internal bool ShowsSince => showTime && timeStyle != TimeStyle.DateOnly;

        internal bool Shows(TimeLinePart part)
        {
            switch (part)
            {
                case TimeLinePart.Time:
                    return showTime;
                case TimeLinePart.Age:
                    return showAge;
                default:
                    return showPlace;
            }
        }

        internal void SetShown(TimeLinePart part, bool shown)
        {
            switch (part)
            {
                case TimeLinePart.Time:
                    showTime = shown;
                    break;
                case TimeLinePart.Age:
                    showAge = shown;
                    break;
                default:
                    showPlace = shown;
                    break;
            }
        }

        /// <summary>Moves the part at <paramref name="index"/> one place up (-1) or down (+1), if it can go there.</summary>
        internal void Move(int index, int step)
        {
            int to = index + step;
            if (index < 0 || index >= order.Count || to < 0 || to >= order.Count)
            {
                return;
            }
            (order[index], order[to]) = (order[to], order[index]);
        }

        /// <summary>
        /// Every setting but the separator in one number, so that a wound's tooltip can tell at little cost whether any has
        /// changed since it was built (<see cref="CauseText"/>); -1 for values the settings page can't make, which are never
        /// kept.
        /// </summary>
        internal long Stamp()
        {
            int style = (int)timeStyle, unit = (int)precision;
            if (order == null || order.Count > 8 || style < 0 || style > 255 || unit < 0 || unit > 255)
            {
                return -1;
            }
            long stamp = (showTime ? 1L : 0) | (showAge ? 2L : 0) | (showPlace ? 4L : 0) | (highlightNames ? 8L : 0) | (highlightTime ? 16L : 0)
                | (long)style << 5 | (long)unit << 13 | (long)order.Count << 21;
            for (int i = 0; i < order.Count; i++)
            {
                int part = (int)order[i];
                if (part < 0 || part > 15)
                {
                    return -1;
                }
                stamp |= (long)part << (25 + 4 * i);
            }
            return stamp;
        }

        /// <summary>Puts every setting back as the mod ships it.</summary>
        internal void Reset()
        {
            order = new List<TimeLinePart>(DefaultOrder);
            showTime = showAge = showPlace = true;
            timeStyle = TimeStyle.DateAndSince;
            precision = SincePrecision.TwoUnits;
            separator = null;
            highlightNames = highlightTime = true;
        }

        /// <summary>Whether every setting is as the mod ships it.</summary>
        internal bool IsDefault
        {
            get
            {
                if (order.Count != DefaultOrder.Length)
                {
                    return false;
                }
                for (int i = 0; i < DefaultOrder.Length; i++)
                {
                    if (order[i] != DefaultOrder[i])
                    {
                        return false;
                    }
                }
                return showTime && showAge && showPlace && timeStyle == TimeStyle.DateAndSince && precision == SincePrecision.TwoUnits && separator == null
                    && highlightNames && highlightTime;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref order, "order", LookMode.Value);
            Scribe_Values.Look(ref showTime, "showTime", true);
            Scribe_Values.Look(ref showAge, "showAge", true);
            Scribe_Values.Look(ref showPlace, "showPlace", true);
            Scribe_Values.Look(ref timeStyle, "timeStyle", TimeStyle.DateAndSince);
            Scribe_Values.Look(ref precision, "precision", SincePrecision.TwoUnits);
            Scribe_Values.Look(ref highlightNames, "highlightNames", true);
            Scribe_Values.Look(ref highlightTime, "highlightTime", true);
            // In brackets: the game reads its XML without keeping whitespace, so a separator of spaces alone would come back
            // empty, and one with spaces around it could lose them.
            string? bracketed = separator == null ? null : "[" + separator + "]";
            Scribe_Values.Look(ref bracketed, "separator");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                separator = bracketed != null && bracketed.Length >= 2 && bracketed[0] == '[' && bracketed[bracketed.Length - 1] == ']'
                    ? bracketed.Substring(1, bracketed.Length - 2)
                    : bracketed;
                order = Complete(order);
            }
        }

        /// <summary>
        /// The order as loaded, with each part once: a part the file doesn't have, as one a later version adds, goes at the
        /// end, and one it has twice keeps its first place.
        /// </summary>
        private static List<TimeLinePart> Complete(List<TimeLinePart> loaded)
        {
            List<TimeLinePart> complete = new List<TimeLinePart>(DefaultOrder.Length);
            if (loaded != null)
            {
                foreach (TimeLinePart part in loaded)
                {
                    if (System.Array.IndexOf(DefaultOrder, part) >= 0 && !complete.Contains(part))
                    {
                        complete.Add(part);
                    }
                }
            }
            foreach (TimeLinePart part in DefaultOrder)
            {
                if (!complete.Contains(part))
                {
                    complete.Add(part);
                }
            }
            return complete;
        }
    }
}
