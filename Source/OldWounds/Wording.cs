using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// A pawn, a thing or a period as an argument of a text (<see cref="CauseText.Fill"/>): its name or label, plain, with
    /// its color and what a translation can ask of it. <c>{NAME}</c> is the text alone; <c>{NAME_indefinite}</c> and
    /// <c>{NAME_definite}</c> add the language's article to a label, "a warg", and treat a name as the game treats one.
    /// </summary>
    internal sealed class Noun
    {
        internal readonly string text;

        // A name, or a label with a number that tells one of many apart, "Warg 3", which takes an article no more than one.
        private readonly bool proper;

        /// <summary>The color it shows in, as the game's for names, or null for none of its own.</summary>
        internal readonly Color? color;

        /// <summary>
        /// Whether the one named is male, female or neither, where known; null for a label, whose gender is its word's, as
        /// the language's own lists have it.
        /// </summary>
        internal readonly Gender? gender;

        /// <summary>An animal, for which a language can have another word for male or female.</summary>
        internal readonly bool animal;

        /// <summary>The pawn itself, where it is still there for a translation to ask anything the game knows of one.</summary>
        internal readonly Pawn? pawn;

        private Noun(string text, bool proper, Color? color, Gender? gender, bool animal, Pawn? pawn)
        {
            this.text = text;
            this.proper = proper;
            this.color = color;
            this.gender = gender;
            this.animal = animal;
            this.pawn = pawn;
        }

        /// <summary>What something is, "warg".</summary>
        internal static Noun Label(string label, Pawn? pawn = null) => new Noun(label, false, null, pawn?.gender, pawn?.RaceProps.Animal ?? false, pawn);

        /// <summary>A name or a number, or any text that takes no article, as a period.</summary>
        internal static Noun Name(string name, Color? color = null, Gender? gender = null, bool animal = false, Pawn? pawn = null) =>
            new Noun(name, true, color, gender ?? pawn?.gender, pawn?.RaceProps.Animal ?? animal, pawn);

        internal string WithArticle(bool definite)
        {
            LanguageWorker worker = Find.ActiveLanguageWorker;
            // A label's article goes by its word, whoever it is on: the game's own texts do the same.
            Gender of = proper && gender.HasValue ? gender.Value : LanguageDatabase.activeLanguage.ResolveGender(text);
            string with = definite ? worker.WithDefiniteArticle(text, of, name: proper) : worker.WithIndefiniteArticle(text, of, name: proper);
            return RichText.OnResult(with, ToString(), wordForm: false);
        }

        /// <summary>As it shows, in its color.</summary>
        public override string ToString() => color.HasValue ? text.Colorize(color.Value) : text;
    }

    /// <summary>
    /// Rich-text tags around parts of a text, as a name's color, kept out of the way of a language's grammar: a rule that
    /// looks at the letters next to each other, as French's "de Alix" to "d'Alix", or looks a word up, sees the plain text,
    /// and the tags go back around the same words after. A name to keep as it is, as a place the player named
    /// (<see cref="Keep"/>), is marked like one: the rules see only its ends, which decide what the words beside it need.
    /// </summary>
    internal static class RichText
    {
        private struct Mark
        {
            internal string open;
            internal string inside;
            internal string close;
            internal int start;
        }

        // Around a name to keep, and in the middle of what stands for one: three of the code points Unicode keeps for a
        // program's own use, which no text has.
        private const char KeepStart = '\uFDD2';
        private const char KeepEnd = '\uFDD3';
        private const char Kept = '\uFDD4';

        // Those the game's labels can hold: its other tags, "(*Name)", are in none of the texts built here. And the marks
        // around a name to keep.
        private static readonly Regex Tag = new Regex("<(/?)(color|b|i|size)(?:=[^<>]*)?>|\uFDD2|\uFDD3", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly char[] TagStarts = { '<', KeepStart, KeepEnd };
        private static readonly Regex KeptName = new Regex("\uFDD2([^\uFDD2\uFDD3]*)\uFDD3", RegexOptions.Compiled);

        /// <summary>
        /// A name for a text to show as it is, whatever the language would make of the letters in it: English writes "an"
        /// for the A in "Sector A east", and every language makes one space of two.
        /// </summary>
        internal static string Keep(string name) => KeepStart + name + KeepEnd;

        /// <summary>The text without its tags.</summary>
        [return: NotNullIfNotNull(nameof(text))]
        internal static string? Plain(string? text) => text == null || text.IndexOfAny(TagStarts) < 0 ? text : Tag.Replace(text, "");

        /// <summary>
        /// The text changed with its tags out of the way, then put back around the same words. Where that can't be done, as
        /// where the change reaches into a tagged word, or tags are nested, the text is changed with its tags in it. A name
        /// to keep is out of the way too, with only its ends there; where the change reaches into those, the text stays as
        /// it was.
        /// </summary>
        internal static string? Through(string? text, Func<string?, string> change)
        {
            if (text == null || text.IndexOf(KeepStart) < 0)
            {
                return ThroughTags(text, change);
            }
            List<string> names = new List<string>();
            string held = KeptName.Replace(text, name =>
            {
                names.Add(name.Groups[1].Value);
                return Ends(name.Groups[1].Value);
            });
            return PutNames(ThroughTags(held, change), names) ?? PutNames(held, names);
        }

        /// <summary>
        /// What stands for a name to keep while a language finishes the text: its first letter, for the word before it, as
        /// French's "de" before a vowel, a mark, and its last two, for what follows, as a German "'s" or a Korean particle.
        /// No space, which would join one beside the name.
        /// </summary>
        private static string Ends(string name)
        {
            string plain = Plain(name);
            int last = plain.Length;
            while (last > 0 && plain.Length - last < 2 && !char.IsWhiteSpace(plain[last - 1]))
            {
                last--;
            }
            return (plain.Length > 0 && !char.IsWhiteSpace(plain[0]) ? plain.Substring(0, 1) : "") + Kept + plain.Substring(last);
        }

        /// <summary>The names back in place of what stands for them, in order, or null where one of those was changed.</summary>
        private static string? PutNames(string text, List<string> names)
        {
            int from = 0;
            foreach (string name in names)
            {
                string ends = Ends(name);
                int at = text.IndexOf(ends, from, StringComparison.Ordinal);
                if (at < 0)
                {
                    return null;
                }
                text = text.Substring(0, at) + name + text.Substring(at + ends.Length);
                from = at + name.Length;
            }
            return text.IndexOf(Kept) < 0 ? text : null;
        }

        private static string ThroughTags(string? text, Func<string?, string> change)
        {
            if (text == null || text.IndexOf('<') < 0)
            {
                return change(text);
            }
            return TakeApart(text, out string plain, out List<Mark> marks) && PutBack(change(plain), plain, marks) is string changed
                ? changed
                : change(text);
        }

        /// <summary>
        /// What the game made of a placeholder from an argument's plain text, with the argument's tags back on its words,
        /// where the result has them as they were, as "a" before them leaves them. Where the result is another form of the
        /// text (<paramref name="wordForm"/>), as <c>{lookup: {NAME}; Case; 1}</c> gives, the tags go where they were in it:
        /// on the whole form of a word they were on the whole of, and on the part of a text that stayed as it was, as a
        /// weapon's quality after another form of the weapon. One on a part whose place can't be told is left out.
        /// </summary>
        internal static string OnResult(string result, string? argument, bool wordForm)
        {
            string? plain = Plain(argument);
            if (result.NullOrEmpty() || argument == null || string.IsNullOrEmpty(plain) || plain == argument || Plain(result) != result)
            {
                return result;
            }
            if (!wordForm || !TakeApart(argument, out _, out List<Mark> marks))
            {
                int at = result.LastIndexOf(plain, StringComparison.Ordinal);
                return at < 0 ? result : result.Substring(0, at) + argument + result.Substring(at + plain.Length);
            }
            // What of the text stayed as it was, from its start and from its end: the change is between the two.
            int most = Math.Min(plain.Length, result.Length);
            int before = 0;
            while (before < most && plain[before] == result[before])
            {
                before++;
            }
            int after = 0;
            while (after < most - before && plain[plain.Length - 1 - after] == result[result.Length - 1 - after])
            {
                after++;
            }
            int longer = result.Length - plain.Length;
            for (int i = marks.Count - 1, next = result.Length; i >= 0; i--)
            {
                Mark mark = marks[i];
                int end = mark.start + mark.inside.Length;
                int from = mark.start <= before ? mark.start : mark.start >= plain.Length - after ? mark.start + longer : -1;
                int to = end >= plain.Length - after ? end + longer : end <= before ? end : -1;
                if (from >= 0 && to > from && to <= next)
                {
                    result = result.Substring(0, from) + mark.open + result.Substring(from, to - from) + mark.close + result.Substring(to);
                    next = from;
                }
            }
            return result;
        }

        private static bool TakeApart(string text, out string plain, out List<Mark> marks)
        {
            plain = Plain(text);
            marks = new List<Mark>();
            Match? open = null;
            // How much shorter the plain text is, up to here.
            int removed = 0;
            foreach (Match tag in Tag.Matches(text))
            {
                bool closes = tag.Groups[1].Length > 0 || tag.Value[0] == KeepEnd;
                if (closes != (open != null))
                {
                    return false;
                }
                if (open != null)
                {
                    if (!string.Equals(tag.Groups[2].Value, open.Groups[2].Value, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    int from = open.Index + open.Length;
                    if (tag.Index > from)
                    {
                        marks.Add(new Mark { open = open.Value, inside = text.Substring(from, tag.Index - from), close = tag.Value, start = from - removed });
                    }
                }
                removed += tag.Length;
                open = closes ? null : tag;
            }
            return open == null;
        }

        /// <summary>
        /// The changed text with each mark around the words it was around: the same one of their occurrences, as "Vex" may be
        /// there twice. Null where there are more or fewer of them than before, or two marks would cross.
        /// </summary>
        private static string? PutBack(string changed, string plain, List<Mark> marks)
        {
            int[] starts = new int[marks.Count];
            int end = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                string inside = marks[i].inside;
                List<int> now = Occurrences(changed, inside);
                List<int> before = Occurrences(plain, inside);
                int which = before.IndexOf(marks[i].start);
                if (which < 0 || now.Count != before.Count || now[which] < end)
                {
                    return null;
                }
                starts[i] = now[which];
                end = starts[i] + inside.Length;
            }
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                Mark mark = marks[i];
                changed = changed.Substring(0, starts[i]) + mark.open + mark.inside + mark.close + changed.Substring(starts[i] + mark.inside.Length);
            }
            return changed;
        }

        private static List<int> Occurrences(string text, string part)
        {
            List<int> at = new List<int>();
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal))
            {
                at.Add(i);
            }
            return at;
        }
    }
}
