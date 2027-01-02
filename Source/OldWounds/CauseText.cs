using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The lines the mod adds to a wound's tooltip (DESIGN.md, section 4.5), under the game's own text, in the game's
    /// gray for a cause. Where the game shows its own "Cause:" line, from a battle log entry still kept, the mod adds
    /// only when and where. Otherwise it adds the cause: the game's own sentence where the wound still has it, which the
    /// game stops showing once the battle log drops the fight; else the recorded cause. Names are in the game's color for
    /// names if the settings say so, as in the game's own cause line. Translations are taken with their raw text: turned
    /// into a string the usual way, the game strips every tag, colors included.
    /// </summary>
    internal static class CauseText
    {
        /// <summary>
        /// The blocks last built, for the wounds whose tooltips are up: the game asks for a tooltip's text several
        /// times each frame it draws it, and the health tab shows one tooltip for each wound in a row, as "Gunshot x3".
        /// Each block is kept with everything it was built from, and built again once any of that changes: the game's
        /// tick, which moves how long ago; the game's own cause line, which goes once the battle log drops the fight;
        /// the cause and its merges; the language; the quality labels, which a mod can recolor; the patient's name,
        /// which a wound from before the pawn was first seen gives, and gender, which a translation can ask; whether the wound's label names each cause's weapon,
        /// which another mod can change by changing the wound's source; and the settings. So a tooltip is built once while
        /// the game is paused, and once a frame while it runs. The wound is held weakly, so that a kept block never
        /// keeps a game that has ended.
        /// </summary>
        private sealed class Kept
        {
            internal int id;
            internal readonly System.WeakReference hediff = new System.WeakReference(null);
            internal Name? patientName;
            internal Gender patientGender;
            internal int tick;
            internal bool gameShowsCause;
            internal bool gameSaysSince;
            internal string? sentence;
            internal WoundCause? cause;
            internal int merges;
            internal WoundCause? last;
            internal LoadedLanguage? language;
            internal string? quality;
            internal string? lastQuality;
            internal bool labelNames;
            internal bool lastLabelNames;
            internal long settings;
            internal string? separator;
            internal string? block;
        }

        private static readonly Kept[] kept = Enumerable.Range(0, 16).Select(_ => new Kept()).ToArray();
        private static int nextKept;

        /// <summary>
        /// The block for this wound, or null for none: lines joined with "\n". A condition that isn't a wound never has a
        /// cause, so it gets what a wound from before the mod gets.
        /// </summary>
        internal static string? For(Hediff hediff, out bool gameShowsCause)
        {
            string? sentence = hediff.combatLogText;
            // What the game's cause line shows, as Hediff.GetTooltip asks for it: through HealthCardUtility.GetCombatLogInfo,
            // so that a mod that changes it, as "Who shot my leg off?" does to show the sentence once the battle log has
            // dropped the fight, has its line counted and the sentence isn't given twice.
            string? gameCause = GameCause(hediff);
            gameShowsCause = gameCause != null;
            // With that mod, a line with more than the sentence has its time since: Old Wounds leaves out its own.
            bool gameSaysSince = gameShowsCause && WhoShot.Loaded && Strip(gameCause) != Strip(sentence);
            WoundCauses.TryGet(hediff, out WoundCause? cause);
            if (cause?.evidence == Evidence.Hidden)
            {
                return null;
            }
            int tick = Find.TickManager?.TicksGame ?? -1;
            OldWoundsSettings settings = TimeLine.Settings;
            long stamp = settings.Stamp();
            string? quality = QualityLabel(cause);
            string? lastQuality = QualityLabel(cause?.last);
            bool labelNames = cause != null && LabelNames(hediff, cause);
            bool lastLabelNames = cause?.last != null && LabelNames(hediff, cause.last);
            int merges = cause?.merges ?? 0;
            WoundCause? last = cause?.last;
            LoadedLanguage language = LanguageDatabase.activeLanguage;
            Name? patientName = hediff.pawn?.Name;
            Gender patientGender = hediff.pawn?.gender ?? Gender.None;
            int id = RuntimeHelpers.GetHashCode(hediff);
            foreach (Kept k in kept)
            {
                if (k.id == id && k.tick == tick && k.settings == stamp && stamp >= 0 && k.cause == cause && k.merges == merges && k.last == last
                    && k.gameShowsCause == gameShowsCause && k.gameSaysSince == gameSaysSince && ReferenceEquals(k.sentence, sentence) && k.language == language && k.quality == quality
                    && k.lastQuality == lastQuality && k.labelNames == labelNames && k.lastLabelNames == lastLabelNames && k.separator == settings.separator && k.patientName == patientName && k.patientGender == patientGender
                    && k.hediff.Target == hediff)
                {
                    return k.block;
                }
            }
            string? block = Build(hediff, sentence, gameShowsCause, gameSaysSince, cause);
            // The fishing letter can still supply the outcome later in this action.
            if (stamp >= 0 && !FishingInjury.Active)
            {
                Kept slot = kept[nextKept];
                nextKept = (nextKept + 1) % kept.Length;
                slot.id = id;
                slot.hediff.Target = hediff;
                slot.patientName = patientName;
                slot.patientGender = patientGender;
                slot.tick = tick;
                slot.gameShowsCause = gameShowsCause;
                slot.gameSaysSince = gameSaysSince;
                slot.sentence = sentence;
                slot.cause = cause;
                slot.merges = merges;
                slot.last = last;
                slot.language = language;
                slot.quality = quality;
                slot.lastQuality = lastQuality;
                slot.labelNames = labelNames;
                slot.lastLabelNames = lastLabelNames;
                slot.settings = stamp;
                slot.separator = settings.separator;
                slot.block = block;
            }
            return block;
        }

        /// <summary>The game's label for a cause's weapon quality, or null for none.</summary>
        private static string? QualityLabel(WoundCause? cause) => cause != null ? QualityLabel(cause.quality) : null;

        /// <summary>
        /// The game's label for a weapon quality, or null: for none, and for one the game can't label, as one a mod added
        /// and was then removed, or a damaged save, for which the game's own label throws. A mod that labels its own
        /// qualities, by patching the game's label, still has them labeled.
        /// </summary>
        private static string? QualityLabel(int quality)
        {
            // The game's qualities are a byte: a larger number, as from a damaged save, would wrap round to another one.
            if (quality < 0 || quality > byte.MaxValue)
            {
                return null;
            }
            try
            {
                return ((QualityCategory)quality).GetLabel();
            }
            catch (System.ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// The text of the game's cause line on this wound's tooltip, as the game gets it, tags included, or null where the
        /// game shows none.
        /// </summary>
        private static string? GameCause(Hediff hediff)
        {
            if (!HealthCardUtility.GetCombatLogInfo(Gen.YieldSingle(hediff), out TaggedString text, out LogEntry _) || text.NullOrEmpty())
            {
                return null;
            }
            return text.RawText;
        }

        private static string? Strip(string? text) => text?.StripTags().Trim();

        /// <summary>
        /// Only our own line. A language without a translation for it keeps the game's label. The sentence or
        /// description already has its final wording and colors, so insert it without processing it a second time.
        /// </summary>
        internal static string CauseLine(string? text) => "OldWounds.CauseLine".CanTranslate()
            ? PutIn("OldWounds.CauseLine".Translate().RawText, new[] { text.Named("CAUSE") })
            : "Cause".Translate().RawText + ": " + text;

        /// <summary>
        /// The lines. <paramref name="gameSaysSince"/>: the game's cause line says how long ago, as another mod has it, so
        /// the wound's own time line gives no time since, and a wound from before the mod no time on record.
        /// </summary>
        private static string? Build(Hediff hediff, string? sentence, bool gameShowsCause, bool gameSaysSince, WoundCause? cause)
        {
            bool beforeMod = cause == null || cause.evidence == Evidence.BeforeMod;
            // A wound of a kind that can be hidden, with nothing of its own recorded, as one saved without the mod: it may
            // have been hidden when the game wrote its sentence and added it, and the hidden marker that would say so is
            // saved only with the mod (section 4.6). Neither is shown; what the mod saw merge into it since, shown, is.
            bool concealed = beforeMod && hediff.def != null && Capture.CanBeHidden(hediff.def);
            List<string?> lines = new List<string?>(3);
            if (!gameShowsCause)
            {
                string? text = !concealed && !string.IsNullOrWhiteSpace(sentence) ? Sentence(sentence)
                    : cause != null ? Description(cause, hediff) : "OldWounds.Unrecorded".Translate().RawText;
                lines.Add(CauseLine(text));
            }
            // The battle sentence describes the blast, but the explosion's origin
            // isn't part of it. Without that sentence the cause line already names it.
            if (cause != null && (gameShowsCause || !string.IsNullOrWhiteSpace(sentence)) && BlastText(cause, hediff) is string blast)
            {
                lines.Add(Fill("OldWounds.BlastSource", blast.Named("CAUSE")));
            }
            // A part lost as the pawn was downed: what downed them.
            if (cause != null && cause.evidence == Evidence.Contextual && cause.context == WoundContext.Downed && Attacked(cause))
            {
                lines.Add(Fill("OldWounds.DownedBy", AttackText(cause, hediff).Named("CAUSE")));
            }
            if (cause != null && !beforeMod)
            {
                string? when = WhenLine(cause, since: !gameSaysSince);
                if (!string.IsNullOrEmpty(when))
                {
                    lines.Add(when);
                }
            }
            else if (!concealed && !gameSaysSince && hediff.tickAdded > 0 && Find.TickManager != null)
            {
                // Saved before the mod: the game knows only when it added the wound, which for a pawn it made is when it
                // made the pawn, so this says how long it has been on record, not when it happened.
                int ticks = Find.TickManager.TicksGame - hediff.tickAdded;
                string? onRecord = ticks >= 0 ? TimeLine.OnRecord(TimeLine.Settings, ticks) : null;
                if (onRecord != null)
                {
                    lines.Add(onRecord);
                }
            }
            if (cause != null && cause.merges > 0 && cause.last != null)
            {
                // On a wound from before the mod, "made worse since" would have no since: the count is of what the mod
                // has seen, and says so. A porcupine quill isn't made worse by another, which hurts no more: it counts
                // quills.
                string? lastCause = Description(cause.last, hediff);
                bool quill = hediff is Hediff_PorcupineQuill;
                string once = quill ? (beforeMod ? "OldWounds.QuillFurtherOnce" : "OldWounds.QuillMergedOnce")
                    : beforeMod ? "OldWounds.FurtherOnce" : "OldWounds.MergedOnce";
                string many = quill ? (beforeMod ? "OldWounds.QuillFurtherMany" : "OldWounds.QuillMergedMany")
                    : beforeMod ? "OldWounds.FurtherMany" : "OldWounds.MergedMany";
                lines.Add(cause.merges == 1
                    ? Fill(once, lastCause.Named("CAUSE"))
                    : Fill(many, cause.merges.Named("COUNT"), lastCause.Named("CAUSE")));
                string? lastWhen = WhenLine(cause.last);
                if (!string.IsNullOrEmpty(lastWhen))
                {
                    lines.Add(lastWhen);
                }
            }
            if (lines.Count == 0)
            {
                return null;
            }
            StringBuilder block = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0)
                {
                    block.Append('\n');
                }
                block.Append(lines[i].Colorize(ColoredText.SubtleGrayColor));
            }
            return block.ToString();
        }

        /// <summary>
        /// The game's battle log sentence, which the game wrote with its names already in its color for names: as the game's
        /// own cause line shows it, or plain.
        /// </summary>
        private static string Sentence(string sentence) =>
            TimeLine.Settings.highlightNames ? new TaggedString(sentence).Resolve() : sentence.StripTags();

        /// <summary>
        /// A text with its arguments put in as they are. The game's own formatting would start each sentence with a
        /// capital, and takes whatever follows a colon as one: "Further damage: Extreme heat", or "operation by Mara:
        /// Remove part" inside "Made worse since: ...". The cause lines read as the cause line does, "Cause: extreme heat".
        /// The language's own finishing touches still apply, as the game's formatting applies them, and before any color
        /// goes on: French's "de Alix" becomes "d'Alix" whether or not Alix is highlighted (<see cref="RichText"/>).
        /// </summary>
        /// <remarks>
        /// In one pass over the text, as the game's own formatting goes: an argument put in is never read again, so a name
        /// the player chose, as a doctor called "{OPERATION}", shows as it is. A {TOKEN} with no argument stays. What a
        /// translation asks of a <see cref="Noun"/> that depends on whether it is a name, or on whose, is answered here:
        /// "{NAME_indefinite}", "{PAWN_gender ? … : …}". Functions, as {lookup: ...}, go to the language's own, one argument
        /// at a time. Anything more, as "{COUNT_numCase ? раз : раза : раз}" or "{CAUSE_indefinite}", goes to the game's own
        /// resolution of one token, which reads it as the game reads its own texts, but on its own: nothing capitalized,
        /// and nothing it puts in read again. A token inside another's options is put in only once one of them is chosen,
        /// so a colon or a semicolon in an argument, as in "operation by Mara: remove part", never ends an option.
        /// </remarks>
        internal static string? Fill(string key, params NamedArgument[] args)
        {
            return RichText.Through(PutIn(key.Translate().RawText, args), Find.ActiveLanguageWorker.PostProcessed);
        }

        /// <summary>Appends a text, or the part of one inside a token, with each token in it resolved.</summary>
        private static void PutIn(string template, NamedArgument[] args, StringBuilder text)
        {
            int from = 0;
            while (NextToken(template, from, out int open, out int close))
            {
                text.Append(template, from, open - from);
                text.Append(Resolved(template, open, close, args) ?? template.Substring(open, close - open + 1));
                from = close + 1;
            }
            text.Append(template, from, template.Length - from);
        }

        private static string PutIn(string template, NamedArgument[] args)
        {
            StringBuilder text = new StringBuilder();
            PutIn(template, args, text);
            return text.ToString();
        }

        /// <summary>What the token from <paramref name="open"/> to <paramref name="close"/> reads as, or null for one that stays as it is.</summary>
        private static string? Resolved(string template, int open, int close, NamedArgument[] args)
        {
            string token = template.Substring(open + 1, close - open - 1);
            int i = System.Array.FindIndex(args, a => a.label == token);
            if (i >= 0)
            {
                return args[i].arg?.ToString() ?? "";
            }
            if (token.StartsWith('{'))
            {
                // The game's way to write a brace: "{{" for one, up to the first that closes.
                return token;
            }
            if (IsFunction(token))
            {
                return Function(token, args, template);
            }
            // An argument's label is what comes before the first "_" or "?", as the game takes it.
            int end = token.IndexOfAny(SymbolMarks);
            i = end < 0 ? -1 : System.Array.FindIndex(args, a => a.label == token.Substring(0, end));
            if (i < 0)
            {
                return null;
            }
            int question = token.IndexOf('?');
            string? options = question < 0 ? null : token.Substring(question + 1);
            string symbol = token[end] == '?' ? "" : question < 0 ? token.Substring(end + 1) : token.Substring(end + 1, question - end - 1).TrimEnd(' ');
            object arg = args[i].arg;
            if (arg is Noun noun && OfNoun(noun, symbol, options, args, template) is string own)
            {
                return own;
            }
            if (symbol == "replace" && options != null && (arg is string || arg is Noun word && word.pawn == null))
            {
                // Its options hold the text to look for and to put in, so what is inside them goes in first.
                string shown = arg is Noun wordArg ? wordArg.ToString() : (string)arg;
                List<string> all = new List<string> { RichText.Plain(shown) };
                all.AddRange(Parts(options, ':', args).ConvertAll(part => RichText.Plain(part)));
                return RichText.OnResult(Find.ActiveLanguageWorker.ResolveReplace(all) ?? "", shown, wordForm: true);
            }
            return resolveToken != null ? ByTheGame(resolveToken, template, open, close, args, i, symbol, options) : null;
        }

        /// <summary>
        /// What asks a <see cref="Noun"/> for its article, or for what follows from whether the one it names is male or
        /// female, or null for any other: the game would take the noun's text for a word, so that "{NAME_definite}" would
        /// give "the Vex", and "{NAME_gender ? … : …}" always the first.
        /// </summary>
        private static string? OfNoun(Noun noun, string symbol, string? options, NamedArgument[] args, string template)
        {
            if (symbol == "gender")
            {
                if (!noun.gender.HasValue)
                {
                    return null;
                }
                // With no options, the game's word for it, "female".
                List<string> held = new List<string>();
                string choice = options == null ? "" : Hold(options, held);
                return PutHeld(GrammarResolverSimple.ResolveGenderSymbol(noun.gender.Value, noun.animal, choice, template), held, args);
            }
            if (options != null)
            {
                return null;
            }
            switch (symbol)
            {
                case "definite":
                    return noun.WithArticle(definite: true);
                case "indefinite":
                    return noun.WithArticle(definite: false);
                case "pronoun":
                    return noun.gender?.GetPronoun();
                case "possessive":
                    return noun.gender?.GetPossessive();
                case "objective":
                    return noun.gender?.GetObjective();
                default:
                    return null;
            }
        }

        /// <summary>
        /// What the game makes of the token from <paramref name="open"/> to <paramref name="close"/>, which asks
        /// <paramref name="symbol"/> of an argument. The game gets each argument without its tags, as a word in one is no
        /// word its lists have, and they go back on after; and a pawn that is still there as the pawn, so that a
        /// translation can ask all it can in the game's own texts.
        /// </summary>
        private static string? ByTheGame(ResolveToken resolve, string template, int open, int close, NamedArgument[] args, int asked, string symbol, string? options)
        {
            List<string> labels = new List<string>(args.Length);
            List<object> objects = new List<object>(args.Length);
            foreach (NamedArgument arg in args)
            {
                labels.Add(arg.label);
                objects.Add(arg.arg is Noun noun ? noun.pawn ?? (object)noun.text : arg.arg is string plain ? RichText.Plain(plain) : arg.arg);
            }
            List<string> held = new List<string>();
            if (options != null)
            {
                // The whole text goes along, as the game names it in an error.
                template = template.Substring(0, close - options.Length) + Hold(options, held) + template.Substring(close);
            }
            StringBuilder result = new StringBuilder();
            resolve(template, open, result, labels, objects, true);
            string made = result.ToString();
            // A pawn's name comes with the game's own tag for one.
            if (made.Contains("(*", System.StringComparison.Ordinal))
            {
                made = Sentence(made);
            }
            return options != null ? PutHeld(made, held, args) : RichText.OnResult(made, args[asked].arg?.ToString(), wordForm: symbol == "plural");
        }

        /// <summary>
        /// A function, as {lookup: ...} or {replace: ...}, by the language, as the game has it. Its arguments are told apart
        /// before anything is put in them, and go in without their tags, which go back on the result.
        /// </summary>
        private static string Function(string token, NamedArgument[] args, string template)
        {
            int colon = token.IndexOf(':');
            string name = token.Substring(0, colon);
            List<string> shown = Parts(token.Substring(colon + 1), ';', args);
            List<string> plain = shown.ConvertAll(part => RichText.Plain(part));
            // A language can change the list it is given.
            string made = Find.ActiveLanguageWorker.ResolveFunction(name, new List<string>(plain), template) ?? "";
            return RichText.OnResult(name == "lookup" ? NotLowered(made, plain) : made, shown[0], wordForm: true);
        }

        /// <summary>
        /// What a lookup gave, with the part of the word its table has no entry for as it was. Russian's gives that part
        /// back in lower case: the whole word, or what follows the words found, as a name in brackets. What was found stays
        /// as the table has it, capitals or none.
        /// </summary>
        private static string NotLowered(string made, List<string> lookup)
        {
            Dictionary<string, string[]>? table = lookup.Count < 2 ? null : LanguageDatabase.activeLanguage.WordInfo.GetLookupTable(lookup[1]);
            if (table == null)
            {
                return made;
            }
            int index = lookup.Count > 2 && int.TryParse(lookup[2], out int asked) ? asked : 1;
            string word = lookup[0].Trim();
            int found = 0;
            for (int end = word.Length; end > 0; end = word.LastIndexOf(' ', end - 1))
            {
                if (table.TryGetValue(word.Substring(0, end).ToLower(CultureInfo.CurrentCulture), out var forms))
                {
                    found = index >= 0 && index < forms.Length ? end : 0;
                    break;
                }
            }
            string rest = word.Substring(found);
            string lowered = rest.ToLower(CultureInfo.CurrentCulture);
            return made.EndsWith(lowered, System.StringComparison.Ordinal) ? made.Substring(0, made.Length - lowered.Length) + rest : made;
        }

        /// <summary>The parts of a token's arguments, told apart by the template's own marks, then each with its tokens resolved.</summary>
        private static List<string> Parts(string text, char mark, NamedArgument[] args)
        {
            List<string> parts = new List<string>();
            int from = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || text[i] == mark)
                {
                    parts.Add(PutIn(text.Substring(from, i - from).Trim(' '), args));
                    from = i + 1;
                }
                else if (text[i] == '{' && NextToken(text, i, out _, out int close))
                {
                    i = close;
                }
            }
            return parts;
        }

        // Around the number of a token held back: two of the code points Unicode keeps for a program's own use, which no
        // text has.
        private const char HeldStart = '\uFDD0';
        private const char HeldEnd = '\uFDD1';

        private static string HeldMark(int index) =>
            string.Create(CultureInfo.InvariantCulture, $"{HeldStart}{index}{HeldEnd}");

        /// <summary>A token's options with the tokens in them held back, for the game to choose among the options as the translation wrote them.</summary>
        private static string Hold(string options, List<string> held)
        {
            StringBuilder text = new StringBuilder();
            int from = 0;
            while (NextToken(options, from, out int open, out int close))
            {
                text.Append(options, from, open - from).Append(HeldMark(held.Count));
                held.Add(options.Substring(open, close - open + 1));
                from = close + 1;
            }
            return text.Append(options, from, options.Length - from).ToString();
        }

        /// <summary>The option chosen, with the tokens held back from it resolved and put in.</summary>
        private static string PutHeld(string chosen, List<string> held, NamedArgument[] args)
        {
            for (int i = 0; i < held.Count; i++)
            {
                string mark = HeldMark(i);
                if (chosen.Contains(mark))
                {
                    chosen = chosen.Replace(mark, PutIn(held[i], args));
                }
            }
            return chosen;
        }

        /// <summary>The next token from here on: where its braces are. False for none, or for one that never closes.</summary>
        private static bool NextToken(string text, int from, out int open, out int close)
        {
            open = text.IndexOf('{', from);
            close = open < 0 ? -1 : Closing(text, open);
            return close >= 0;
        }

        /// <summary>The brace that closes the token opening at <paramref name="open"/>, tokens inside it included; -1 for none.</summary>
        private static int Closing(string text, int open)
        {
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                // The first closing brace ends an escape even inside a function or a choice.
                if (text[i] == '{' && i + 1 < text.Length && text[i + 1] == '{')
                {
                    i = text.IndexOf('}', i + 2);
                    if (i < 0 || depth == 0)
                    {
                        return i;
                    }
                }
                else if (text[i] == '{')
                {
                    depth++;
                }
                else if (text[i] == '}' && --depth == 0)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Whether a token is a function, as the game tells one: a word, then a colon.</summary>
        private static bool IsFunction(string token)
        {
            bool word = false;
            foreach (char c in token)
            {
                if (c == '{' || c == '}' || c == '?' || c == ' ' && word)
                {
                    break;
                }
                if (c == ':')
                {
                    return true;
                }
                word |= c != ' ';
            }
            return false;
        }

        private static readonly char[] SymbolMarks = { '_', '?' };

        private delegate int ResolveToken(TaggedString text, int offset, StringBuilder result, List<string> labels, List<object> objects, bool one);

        /// <summary>
        /// The game's own reading of one token: <c>GrammarResolverSimple.TryResolveInner</c>, which appends what the token
        /// at an offset resolves to, tokens inside it included, and returns how far the token runs. An error in the token
        /// is the game's to log, as for its own texts.
        /// </summary>
        private static readonly ResolveToken? resolveToken = MakeResolveToken();

        private static ResolveToken? MakeResolveToken()
        {
            try
            {
                System.Reflection.MethodInfo? method = HarmonyLib.AccessTools.Method(typeof(GrammarResolverSimple), "TryResolveInner",
                    new[] { typeof(TaggedString), typeof(int), typeof(StringBuilder), typeof(List<string>), typeof(List<object>), typeof(bool) });
                return method != null ? (ResolveToken)System.Delegate.CreateDelegate(typeof(ResolveToken), method) : null;
            }
            catch (System.Exception e)
            {
                WoundCauses.ReportOnce("grammar", e);
                return null;
            }
        }

        /// <summary>The game's color for names, if the settings say so.</summary>
        private static Color? NameColor => TimeLine.Settings.highlightNames ? ColoredText.NameColor : (Color?)null;

        /// <summary>What caused it, as it reads after "Cause: ".</summary>
        internal static string? Description(WoundCause cause, Hediff? hediff)
        {
            // A wound from before the pawn was first seen, or a part lost as they were downed, names the pawn as it is now:
            // the player can rename it, and a translation can ask anything else about it. So it isn't kept with the cause,
            // only with the tooltip (Kept).
            if (cause.evidence == Evidence.PreExisting)
            {
                if (cause.context == WoundContext.EarlierShelling)
                {
                    return "OldWounds.EarlierShelling".Translate().RawText;
                }
                if (cause.context == WoundContext.FoundWounded)
                {
                    return "OldWounds.FoundWounded".Translate().RawText;
                }
                if (cause.context == WoundContext.Quest)
                {
                    return "OldWounds.QuestWounded".Translate().RawText;
                }
                if (cause.context == WoundContext.Scarification)
                {
                    return "OldWounds.Scarification".Translate().RawText;
                }
                return Fill("OldWounds.PreExisting", Patient(hediff?.pawn).Named("PAWN"));
            }
            if (cause.evidence == Evidence.Contextual && cause.context == WoundContext.Downed)
            {
                return Fill("OldWounds.LostWhenDowned", (hediff?.Part?.Label ?? "?").Named("PART"), Patient(hediff?.pawn).Named("PAWN"));
            }
            bool names = TimeLine.Settings.highlightNames;
            // The game's label for the weapon's quality, which a mod such as Quality Colors colors, and can recolor while
            // the game runs.
            string? quality = QualityLabel(cause.quality);
            // Whether the wound's own label names the weapon, which decides whether the line does: another mod can change
            // the wound's source after it was first shown.
            bool labelNames = LabelNames(hediff, cause);
            if (cause.cachedLanguage == LanguageDatabase.activeLanguage && cause.cachedDescription != null && cause.cachedNames == names
                && cause.cachedQuality == quality && cause.cachedLabelNames == labelNames)
            {
                return cause.cachedDescription;
            }
            string? text;
            switch (cause.evidence)
            {
                case Evidence.Contextual:
                    text = ContextText(cause);
                    break;
                case Evidence.Inferred:
                    string? disease = Label<HediffDef>(cause.contextDef, cause.contextLabel);
                    text = disease.NullOrEmpty() ? "OldWounds.Unrecorded".Translate().RawText
                        : Fill("OldWounds.ProbableDisease", disease.Named("DISEASE"));
                    break;
                case Evidence.BeforeMod:
                    text = "OldWounds.Unrecorded".Translate().RawText;
                    break;
                case Evidence.Observed:
                    text = AttackText(cause, hediff);
                    break;
                default:
                    string? damage = Label<DamageDef>(cause.damageDef, cause.damageLabel);
                    text = damage.NullOrEmpty() ? "OldWounds.Unrecorded".Translate().RawText : Fill("OldWounds.UnrecordedDamage", damage.Named("DAMAGE"));
                    break;
            }
            CacheLanguage(cause);
            cause.cachedDescription = text;
            cause.cachedNames = names;
            cause.cachedQuality = quality;
            cause.cachedLabelNames = labelNames;
            return text;
        }

        /// <summary>The patient as a cause names them: in the color for names if it is a name, not "Colonist 3".</summary>
        private static Noun Patient(Pawn? pawn) =>
            pawn == null ? Noun.Name("?")
            : pawn.Name == null ? Noun.Label(pawn.LabelShort, pawn)
            : Noun.Name(pawn.LabelShort, pawn.Name.Numerical ? null : NameColor, pawn: pawn);

        /// <summary>
        /// An attacker or a doctor as a cause names them: by the name or number saved, only a name in the color for names;
        /// or, with neither, as what they were, "warg", to which the text adds an article. Null for no one.
        /// </summary>
        private static Noun? Who(string? name, bool named, SavedLabel? what)
        {
            if (!string.IsNullOrEmpty(name))
            {
                return Noun.Name(name, named ? NameColor : null, what?.Gender, animal: what?.Animal ?? false);
            }
            string? label = what?.Now;
            return string.IsNullOrEmpty(label) ? null : Noun.Label(label);
        }

        private static string? Performed(WoundCause cause, string action, string by)
        {
            Noun? performer = Who(cause.performer, cause.performerNamed, cause.performerIs);
            return performer == null ? action.Translate().RawText : Fill(by, performer.Named("PERFORMER"));
        }

        private static string? ContextText(WoundCause cause)
        {
            switch (cause.context)
            {
                case WoundContext.Quest:
                    return "OldWounds.Quest".Translate().RawText;
                case WoundContext.Blinding:
                    return Performed(cause, "OldWounds.Blinding", "OldWounds.BlindingBy");
                case WoundContext.Scarification:
                    return Performed(cause, "OldWounds.Scarification", "OldWounds.ScarificationBy");
                case WoundContext.BioferriteExtraction:
                    return Performed(cause, "OldWounds.BioferriteExtraction", "OldWounds.BioferriteExtractionBy");
                case WoundContext.Electroharvester:
                    return "OldWounds.Electroharvester".Translate().RawText;
                case WoundContext.OrganDecay:
                    return "OldWounds.OrganDecay".Translate().RawText;
                case WoundContext.CasketDestroyed:
                    return "OldWounds.CasketDestroyed".Translate().RawText;
                case WoundContext.CorpseEaten:
                    return Performed(cause, "OldWounds.CorpseEaten", "OldWounds.CorpseEatenBy");
                case WoundContext.Luciferium:
                    return "OldWounds.Luciferium".Translate().RawText;
                case WoundContext.SkullExtraction:
                    return Performed(cause, "OldWounds.SkullExtraction", "OldWounds.SkullExtractionBy");
                case WoundContext.Ripscanner:
                    return "OldWounds.Ripscanner".Translate().RawText;
                case WoundContext.PowerCellDepleted:
                    return "OldWounds.PowerCellDepleted".Translate().RawText;
                case WoundContext.DeathAcidifier:
                    return "OldWounds.DeathAcidifier".Translate().RawText;
                case WoundContext.HarbingerTree:
                    return "OldWounds.HarbingerTree".Translate().RawText;
                case WoundContext.VoidAwakening:
                    return "OldWounds.VoidAwakening".Translate().RawText;
                case WoundContext.RoofCollapse:
                    return "OldWounds.RoofCollapse".Translate().RawText;
                case WoundContext.Lightning:
                    return "OldWounds.Lightning".Translate().RawText;
                case WoundContext.ShortCircuit:
                    return "OldWounds.ShortCircuit".Translate().RawText;
                case WoundContext.BatteryExplosion:
                    return "OldWounds.BatteryExplosion".Translate().RawText;
                case WoundContext.SkyfallerImpact:
                    return (BlastSource.ImpactKey(cause.contextDef) ?? "OldWounds.FallingObject").Translate().RawText;
                case WoundContext.Regrowth:
                    return "OldWounds.Regrowth".Translate().RawText;
                case WoundContext.DeathExplosion:
                    return "OldWounds.DeathExplosion".Translate().RawText;
                case WoundContext.UnnaturalDarkness:
                    return "OldWounds.UnnaturalDarkness".Translate().RawText;
                case WoundContext.Prometheum:
                    return "OldWounds.Prometheum".Translate().RawText;
                case WoundContext.Tutorial:
                    return "OldWounds.Tutorial".Translate().RawText;
                case WoundContext.Fishing:
                    string? outcome = cause.contextDef.NullOrEmpty() ? null
                        : DefDatabase<NegativeFishingOutcomeDef>.GetNamedSilentFail(cause.contextDef)?.letterLabel;
                    if (outcome.NullOrEmpty())
                    {
                        outcome = cause.contextLabel;
                    }
                    return outcome.NullOrEmpty() ? "OldWounds.Fishing".Translate().RawText
                        : Fill("OldWounds.FishingNamed", outcome.Named("OUTCOME"));
                case WoundContext.PsychicRitual:
                    string? ritual = Label<PsychicRitualDef>(cause.contextDef, cause.contextLabel);
                    return ritual.NullOrEmpty() ? "OldWounds.PsychicRitual".Translate().RawText
                        : Fill("OldWounds.PsychicRitualNamed", ritual.Named("RITUAL"));
                case WoundContext.Operation:
                    string operation = cause.Operation ?? "?";
                    Noun? doctor = Who(cause.doctor, cause.doctorNamed, cause.doctorIs);
                    if (doctor == null)
                    {
                        return Fill(cause.failed ? "OldWounds.FailedOperation" : "OldWounds.Operation", operation.Named("OPERATION"));
                    }
                    return Fill(cause.failed ? "OldWounds.FailedOperationBy" : "OldWounds.OperationBy", doctor.Named("DOCTOR"), operation.Named("OPERATION"));
                case WoundContext.Cold:
                    return "OldWounds.ExtremeCold".Translate().RawText;
                case WoundContext.Heat:
                    return "OldWounds.ExtremeHeat".Translate().RawText;
                case WoundContext.BurningGround:
                    string? terrain = Label<TerrainDef>(cause.terrainDef, cause.terrainLabel);
                    return terrain.NullOrEmpty() ? "OldWounds.BurningGround".Translate().RawText : Fill("OldWounds.BurningGroundOf", terrain.Named("TERRAIN"));
                case WoundContext.Vacuum:
                    return "OldWounds.Vacuum".Translate().RawText;
                case WoundContext.Emergence:
                    string? during = cause.Operation;
                    return during.NullOrEmpty()
                        ? "OldWounds.Emerged".Translate().RawText
                        : Fill("OldWounds.EmergedDuring", during.Named("OPERATION"));
                case WoundContext.PorcupineDefense:
                    if (cause.unseen)
                    {
                        return "OldWounds.QuillsUnseen".Translate().RawText;
                    }
                    string? animal = Label<ThingDef>(cause.weaponDef, cause.weaponLabel);
                    return string.IsNullOrEmpty(animal)
                        ? "OldWounds.QuillsAny".Translate().RawText
                        : Fill("OldWounds.Quills", Noun.Label(animal).Named("ANIMAL"));
                default:
                    return "OldWounds.Unrecorded".Translate().RawText;
            }
        }

        /// <summary>Whether the cause names anything that attacked: an attacker, seen or not, a weapon or what exploded.</summary>
        private static bool Attacked(WoundCause cause) =>
            cause.unseen || !cause.Attacker.NullOrEmpty() || cause.weaponDef != null || cause.bodyWeapon != null || cause.explodedIs != null;

        /// <summary>
        /// What a blast came from, where the game's sentence leaves it out: what set off one that names no attacker, or what
        /// exploded or the weapon that fired where it names only the attacker. Null for any other cause.
        /// </summary>
        private static string? BlastText(WoundCause cause, Hediff hediff)
        {
            if (BlastSource.IsBlast(cause.context))
            {
                return Description(cause, hediff);
            }
            if (cause.evidence != Evidence.Observed)
            {
                return null;
            }
            string? from = cause.explodedIs != null ? cause.Exploded
                : cause.blastWeapon && !LabelNames(hediff, cause) ? WeaponText(cause) : null;
            return from.NullOrEmpty() ? null : from;
        }

        private static string? AttackText(WoundCause cause, Hediff? hediff)
        {
            string? attacker = cause.unseen ? "OldWounds.UnseenAttacker".Translate().RawText : AttackerText(cause);
            if (cause.Exploded is string exploded && exploded.Length > 0)
            {
                // Without the attacker, lost as the game was saved, what exploded is all there is to blame.
                Noun source = Noun.Label(exploded);
                return attacker != null ? Fill("OldWounds.SetOffBy", source.Named("SOURCE"), attacker.Named("ATTACKER"))
                    : Fill("OldWounds.Attacker", source.Named("NAME"));
            }
            if (cause.unseen)
            {
                return attacker;
            }
            if (attacker == null)
            {
                return WeaponText(cause) ?? "OldWounds.Unrecorded".Translate().RawText;
            }
            // An injury's own label already names its weapon, as "Gunshot (revolver)", so the line names it only where the
            // label doesn't: on a missing part, or for a later injury merged into the wound with another weapon.
            string? weapon = LabelNames(hediff, cause) ? null : WeaponText(cause);
            return weapon.NullOrEmpty() ? attacker : Fill("OldWounds.AttackerWithWeapon", attacker.Named("ATTACKER"), weapon.Named("WEAPON"));
        }

        /// <summary>
        /// Who attacked, with what it was, where it has a name, and its faction: "Vex (pirate gunner, Red Fang Band)", "a
        /// warg". A number says what it was already, "Warg 3 (New Hope)". Null for no attacker.
        /// </summary>
        private static string? AttackerText(WoundCause cause)
        {
            Noun? attacker = Who(cause.attacker, cause.attackerNamed, cause.attackerIs);
            if (attacker == null)
            {
                return null;
            }
            string? kind = cause.attackerNamed ? cause.attackerIs?.Now : null;
            string? faction = cause.attackerFaction;
            string? details = kind.NullOrEmpty() ? faction : faction.NullOrEmpty() ? kind
                : Fill("OldWounds.KindAndFaction", kind.Named("KIND"), faction.Named("FACTION"));
            return details.NullOrEmpty()
                ? Fill("OldWounds.Attacker", attacker.Named("NAME"))
                : Fill("OldWounds.AttackerDetails", attacker.Named("NAME"), details.Named("DETAILS"));
        }

        /// <summary>
        /// Whether the wound's own label names what this cause hit with: the game puts in brackets the weapon, the
        /// attacker's body part it hit with, or the hediff that is its weapon, as an implanted claw, from the damage that
        /// made the wound. A later injury that merged into it may have hit with something else.
        /// </summary>
        private static bool LabelNames(Hediff? hediff, WoundCause cause)
        {
            if (!(hediff is Hediff_Injury injury))
            {
                return false;
            }
            // By def where both have one, so a label from another language still matches; by label for a tool, which the
            // game keeps as text too, and for a cause saved before the mod kept the def.
            if (injury.sourceHediffDef != null)
            {
                return cause.weaponDef == null && (cause.bodyWeaponHediff != null
                    ? cause.bodyWeaponHediff == injury.sourceHediffDef.defName
                    : cause.bodyWeapon == injury.sourceHediffDef.label);
            }
            if (injury.sourceDef == null)
            {
                return false;
            }
            if (cause.weaponDef != null)
            {
                return cause.weaponDef == injury.sourceDef.defName;
            }
            if (cause.bodyWeapon == null || cause.bodyWeaponHediff != null)
            {
                return false;
            }
            if (!injury.sourceToolLabel.NullOrEmpty())
            {
                return cause.bodyWeaponGroup == null && cause.bodyWeapon == injury.sourceToolLabel;
            }
            return cause.bodyWeaponGroup != null
                ? cause.bodyWeaponGroup == injury.sourceBodyPartGroup?.defName
                : cause.bodyWeapon == injury.sourceBodyPartGroup?.LabelShort;
        }

        private static string? WeaponText(WoundCause cause)
        {
            if (cause.weaponDef != null)
            {
                string? label = Label<ThingDef>(cause.weaponDef, cause.weaponLabel);
                // No name, as for a def no longer loaded with no label saved: no weapon, rather than "with (good)".
                if (label.NullOrEmpty())
                {
                    return null;
                }
                string? quality = QualityLabel(cause.quality);
                return quality.NullOrEmpty() ? label : Fill("OldWounds.WeaponQuality", label.Named("WEAPON"), quality.Named("QUALITY"));
            }
            if (cause.bodyWeaponHediff != null)
            {
                return Label<HediffDef>(cause.bodyWeaponHediff, cause.bodyWeapon);
            }
            if (cause.bodyWeaponGroup != null)
            {
                return DefDatabase<BodyPartGroupDef>.GetNamedSilentFail(cause.bodyWeaponGroup)?.LabelShort ?? cause.bodyWeapon;
            }
            return cause.bodyWeapon;
        }

        /// <summary>
        /// When and where, as the settings have it (<see cref="TimeLine"/>), or null for nothing; with no time since where
        /// <paramref name="since"/> is false, as where the game's cause line says it.
        /// </summary>
        internal static string? WhenLine(WoundCause cause, bool since = true)
        {
            if (cause.tick < 0 || Find.TickManager == null)
            {
                return null;
            }
            if (cause.cachedLanguage != LanguageDatabase.activeLanguage || cause.cachedDate == null)
            {
                CacheLanguage(cause);
                // The date is the place's own, from its longitude: with no place on the planet, as for a pawn on no
                // tile, it could be a day out, so there is none. How long ago still shows.
                cause.cachedDate = cause.hasLongitude ? GenDate.DateFullStringAt(cause.absTick, new Vector2(cause.longitude, 0f)) : "";
            }
            int ago = Mathf.Max(0, Find.TickManager.TicksGame - cause.tick);
            return TimeLine.Format(TimeLine.Settings, cause.cachedDate, ago, cause.age, cause.place, since);
        }

        /// <summary>Drops what was cached for another language, as after the player changes it.</summary>
        private static void CacheLanguage(WoundCause cause)
        {
            if (cause.cachedLanguage != LanguageDatabase.activeLanguage)
            {
                cause.cachedLanguage = LanguageDatabase.activeLanguage;
                cause.cachedDescription = null;
                cause.cachedDate = null;
            }
        }

        /// <summary>A def's label in the current language, or the one saved where the def is gone.</summary>
        private static string? Label<T>(string? defName, string? saved) where T : Def
        {
            if (defName.NullOrEmpty())
            {
                return saved;
            }
            T def = DefDatabase<T>.GetNamedSilentFail(defName);
            return def != null ? def.label : saved;
        }
    }
}
