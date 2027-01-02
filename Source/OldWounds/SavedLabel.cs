using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// What a pawn or a thing was when a wound happened, "pirate gunner" or "warg": its label then, with no article, as a
    /// translation may want none or another, and the defs the game makes that label from, so that it reads in the game's
    /// language now. The defs are kept only where they give the very label it had, as they don't for one another mod
    /// words, or a damaged turret's, which holds its state: such a label stays as the text it was. Never changed once made.
    /// </summary>
    internal sealed class SavedLabel
    {
        private string? label;

        // A pawn's kind, with what else its label depends on: the gender, which a translation can also ask of its name, and
        // for an animal or a mech its life stage. `gender`: null where it isn't known, as for a thing, which isn't the same
        // as a mech's, none. `animal`: saved only for a label with no kind, which says it otherwise.
        private string? kind;
        private Gender? gender;
        private int stage = -1;
        private bool animal;

        // Any other thing, as a turret, a trap or a fire, and what it was made of.
        private string? thing;
        private string? stuff;

        private SavedLabel()
        {
        }

        /// <summary>
        /// What this pawn or thing is, or null where the game has no label for it. A pawn with no label for its kind is
        /// its own label, unless it has a name, which says who it is, not what.
        /// </summary>
        internal static SavedLabel? Of(Thing source)
        {
            if (!(source is Pawn pawn))
            {
                string own = source.LabelNoCount;
                if (own.NullOrEmpty())
                {
                    return null;
                }
                return GenLabel.ThingLabel(source.def, source.Stuff) == own
                    ? new SavedLabel { label = own, thing = source.def.defName, stuff = source.Stuff?.defName }
                    : new SavedLabel { label = own };
            }
            string? text = pawn.KindLabel;
            if (text.NullOrEmpty())
            {
                text = pawn.Name == null ? pawn.LabelNoCount : null;
                return string.IsNullOrEmpty(text) ? null : Worded(text, pawn);
            }
            int at = pawn.RaceProps.Humanlike ? -1 : pawn.ageTracker?.CurLifeStageIndex ?? -1;
            return Label(pawn.kindDef, pawn.gender, at) == text
                ? new SavedLabel { label = text, kind = pawn.kindDef.defName, gender = pawn.gender, stage = at }
                : Worded(text, pawn);
        }

        /// <summary>A pawn's label the game's defs don't give, as one another mod words: the text, and what else can be asked of the pawn.</summary>
        private static SavedLabel Worded(string text, Pawn pawn) => new SavedLabel { label = text, gender = pawn.gender, animal = pawn.RaceProps.Animal };

        /// <summary>What a thing is by its def and what it is made of, with nothing of its state; null for no label.</summary>
        internal static SavedLabel? Of(ThingDef def, ThingDef? stuff)
        {
            string text = GenLabel.ThingLabel(def, stuff);
            return text.NullOrEmpty() ? null : new SavedLabel { label = text, thing = def.defName, stuff = stuff?.defName };
        }

        /// <summary>The preview needs its attacker's gender even if another mod removes the kind.</summary>
        internal static SavedLabel Of(PawnKindDef? kind, Gender? gender = null) =>
            new SavedLabel { label = kind?.label, kind = kind?.defName, gender = gender };

        /// <summary>Whether the pawn was male, female or neither, or null where that isn't known, as for a thing.</summary>
        internal Gender? Gender => gender ?? (kind != null ? Verse.Gender.None : (Gender?)null);

        /// <summary>Whether it was an animal; false where the kind saved is gone.</summary>
        internal bool Animal => animal || kind != null && DefDatabase<PawnKindDef>.GetNamedSilentFail(kind)?.race?.race?.Animal == true;

        /// <summary>The label in the game's language now, or the one saved where a def it needs is gone.</summary>
        internal string? Now
        {
            get
            {
                string? now = null;
                if (kind != null)
                {
                    PawnKindDef? def = DefDatabase<PawnKindDef>.GetNamedSilentFail(kind);
                    now = def != null ? Label(def, gender ?? Verse.Gender.None, stage) : null;
                }
                else if (thing != null)
                {
                    ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(thing);
                    ThingDef? madeOf = stuff != null ? DefDatabase<ThingDef>.GetNamedSilentFail(stuff) : null;
                    now = def != null && (stuff == null || madeOf != null) ? GenLabel.ThingLabel(def, madeOf) : null;
                }
                return now.NullOrEmpty() ? label : now;
            }
        }

        /// <summary>
        /// The game's label for a pawn of this kind, gender and life stage, as <see cref="GenLabel.BestKindLabel(Pawn, bool, bool, bool, int)"/>
        /// gives it for the pawn: an animal's or a mech's life stage can have its own, "muffalo calf".
        /// </summary>
        private static string Label(PawnKindDef def, Gender gender, int stage)
        {
            if (def.race?.race != null && !def.RaceProps.Humanlike && def.lifeStages != null && stage >= 0 && stage < def.lifeStages.Count)
            {
                PawnKindLifeStage of = def.lifeStages[stage];
                string? own = (gender == Verse.Gender.Male ? of.labelMale : gender == Verse.Gender.Female ? of.labelFemale : null) ?? of.label;
                if (own != null)
                {
                    return own;
                }
            }
            return GenLabel.BestKindLabel(def, gender);
        }

        internal bool IsThing(ThingDef? def) => thing != null && thing == def?.defName;

        /// <summary>Whether two say the same, or neither says anything.</summary>
        internal static bool Same(SavedLabel? a, SavedLabel? b) =>
            a == null || b == null ? a == b
            : a.label == b.label && a.kind == b.kind && a.Gender == b.Gender && a.stage == b.stage && a.animal == b.animal && a.thing == b.thing && a.stuff == b.stuff;

        /// <summary>Reads or writes one in the current save node, each of its fields under this prefix; nothing for none.</summary>
        internal static void Look(ref SavedLabel? saved, string prefix)
        {
            if (Scribe.mode == LoadSaveMode.Saving && saved == null)
            {
                return;
            }
            SavedLabel s = Scribe.mode == LoadSaveMode.LoadingVars || saved == null ? new SavedLabel() : saved;
            Scribe_Values.Look(ref s.label, prefix + "Label");
            if (Scribe.mode == LoadSaveMode.LoadingVars && s.label.NullOrEmpty())
            {
                // Most causes lack at least one label. Without its text there is none, so don't look for the rest.
                saved = null;
                return;
            }
            Scribe_Values.Look(ref s.kind, prefix + "Kind");
            Scribe_Values.Look(ref s.gender, prefix + "Gender");
            Scribe_Values.Look(ref s.stage, prefix + "Stage", -1);
            Scribe_Values.Look(ref s.animal, prefix + "Animal");
            Scribe_Values.Look(ref s.thing, prefix + "Thing");
            Scribe_Values.Look(ref s.stuff, prefix + "Stuff");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                saved = s;
            }
        }

        /// <summary>For the tests: every field.</summary>
        public override string ToString() => string.Join("/", label, kind, gender, stage, animal, thing, stuff);
    }
}
