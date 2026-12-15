using System.Collections.Generic;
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
        /// which a wound from before the pawn was first seen gives; and the settings. So a tooltip is built once while
        /// the game is paused, and once a frame while it runs. The wound is held weakly, so that a kept block never
        /// keeps a game that has ended.
        /// </summary>
        private sealed class Kept
        {
            internal int id;
            internal readonly System.WeakReference hediff = new System.WeakReference(null);
            internal Name patientName;
            internal int tick;
            internal bool gameShowsCause;
            internal string sentence;
            internal WoundCause cause;
            internal int merges;
            internal WoundCause last;
            internal LoadedLanguage language;
            internal string quality;
            internal string lastQuality;
            internal long settings;
            internal string separator;
            internal string block;
        }

        private static readonly Kept[] kept = Enumerable.Range(0, 16).Select(_ => new Kept()).ToArray();
        private static int nextKept;

        /// <summary>
        /// The block for this wound, or null for none: lines joined with "\n". A condition that isn't a wound never has a
        /// cause, so it gets what a wound from before the mod gets.
        /// </summary>
        internal static string For(Hediff hediff, out bool gameShowsCause)
        {
            string sentence = hediff.combatLogText;
            // As HealthCardUtility.GetCombatLogInfo and Hediff.GetTooltip decide it, without their allocation.
            gameShowsCause = hediff.combatLogEntry?.Target != null && !sentence.NullOrEmpty();
            bool recorded = WoundCauses.TryGet(hediff, out WoundCause cause);
            if (recorded && cause.evidence == Evidence.Hidden)
            {
                return null;
            }
            int tick = Find.TickManager?.TicksGame ?? -1;
            OldWoundsSettings settings = TimeLine.Settings;
            long stamp = settings.Stamp();
            string quality = QualityLabel(cause);
            string lastQuality = QualityLabel(cause?.last);
            int merges = cause?.merges ?? 0;
            WoundCause last = cause?.last;
            LoadedLanguage language = LanguageDatabase.activeLanguage;
            Name patientName = hediff.pawn?.Name;
            int id = RuntimeHelpers.GetHashCode(hediff);
            foreach (Kept k in kept)
            {
                if (k.id == id && k.tick == tick && k.settings == stamp && stamp >= 0 && k.cause == cause && k.merges == merges && k.last == last
                    && k.gameShowsCause == gameShowsCause && (object)k.sentence == sentence && k.language == language && k.quality == quality
                    && k.lastQuality == lastQuality && k.separator == settings.separator && k.patientName == patientName && k.hediff.Target == hediff)
                {
                    return k.block;
                }
            }
            string block = Build(hediff, sentence, gameShowsCause, recorded ? cause : null);
            if (stamp >= 0)
            {
                Kept slot = kept[nextKept];
                nextKept = (nextKept + 1) % kept.Length;
                slot.id = id;
                slot.hediff.Target = hediff;
                slot.patientName = patientName;
                slot.tick = tick;
                slot.gameShowsCause = gameShowsCause;
                slot.sentence = sentence;
                slot.cause = cause;
                slot.merges = merges;
                slot.last = last;
                slot.language = language;
                slot.quality = quality;
                slot.lastQuality = lastQuality;
                slot.settings = stamp;
                slot.separator = settings.separator;
                slot.block = block;
            }
            return block;
        }

        /// <summary>The game's label for a cause's weapon quality, or null for none.</summary>
        private static string QualityLabel(WoundCause cause) =>
            cause != null && cause.quality >= 0 ? ((QualityCategory)cause.quality).GetLabel() : null;

        private static string Build(Hediff hediff, string sentence, bool gameShowsCause, WoundCause cause)
        {
            bool recorded = cause != null;
            List<string> lines = new List<string>(3);
            if (!gameShowsCause)
            {
                string text = !string.IsNullOrWhiteSpace(sentence) ? Sentence(sentence) : recorded ? Description(cause, hediff) : "OldWounds.Unrecorded".Translate().RawText;
                lines.Add("Cause".Translate().RawText + ": " + text);
            }
            // A part lost as the pawn was downed: what downed them.
            if (recorded && cause.evidence == Evidence.Contextual && cause.context == WoundContext.Downed && Attacked(cause))
            {
                lines.Add(Fill("OldWounds.DownedBy", AttackText(cause, hediff).Named("CAUSE")));
            }
            bool beforeMod = !recorded || cause.evidence == Evidence.BeforeMod;
            if (!beforeMod)
            {
                string when = WhenLine(cause);
                if (!when.NullOrEmpty())
                {
                    lines.Add(when);
                }
            }
            else if (hediff.tickAdded > 0 && Find.TickManager != null)
            {
                // Saved before the mod: the game knows only when it added the wound, which for a pawn it made is when it
                // made the pawn, so this says how long it has been on record, not when it happened.
                int ticks = Find.TickManager.TicksGame - hediff.tickAdded;
                string onRecord = ticks >= 0 ? TimeLine.OnRecord(TimeLine.Settings, ticks) : null;
                if (onRecord != null)
                {
                    lines.Add(onRecord);
                }
            }
            if (recorded && cause.merges > 0 && cause.last != null)
            {
                // On a wound from before the mod, "made worse since" would have no since: the count is of what the mod
                // has seen, and says so. A porcupine quill isn't made worse by another, which hurts no more: it counts
                // quills.
                string lastCause = Description(cause.last, hediff);
                bool quill = hediff is Hediff_PorcupineQuill;
                string once = quill ? (beforeMod ? "OldWounds.QuillFurtherOnce" : "OldWounds.QuillMergedOnce")
                    : beforeMod ? "OldWounds.FurtherOnce" : "OldWounds.MergedOnce";
                string many = quill ? (beforeMod ? "OldWounds.QuillFurtherMany" : "OldWounds.QuillMergedMany")
                    : beforeMod ? "OldWounds.FurtherMany" : "OldWounds.MergedMany";
                lines.Add(cause.merges == 1
                    ? Fill(once, lastCause.Named("CAUSE"))
                    : Fill(many, cause.merges.Named("COUNT"), lastCause.Named("CAUSE")));
                string lastWhen = WhenLine(cause.last);
                if (!lastWhen.NullOrEmpty())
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
        /// The language's own finishing touches still apply, as the game's formatting applies them.
        /// </summary>
        private static string Fill(string key, params NamedArgument[] args)
        {
            StringBuilder text = new StringBuilder(key.Translate().RawText);
            foreach (NamedArgument arg in args)
            {
                text.Replace("{" + arg.label + "}", arg.arg?.ToString() ?? "");
            }
            return Find.ActiveLanguageWorker.PostProcessed(text.ToString());
        }

        /// <summary>A pawn's name in the game's color for names, if the settings say so.</summary>
        private static string Name(string name) =>
            TimeLine.Settings.highlightNames && !name.NullOrEmpty() ? name.Colorize(ColoredText.NameColor) : name;

        /// <summary>What caused it, as it reads after "Cause: ".</summary>
        internal static string Description(WoundCause cause, Hediff hediff)
        {
            bool names = TimeLine.Settings.highlightNames;
            // The game's label for the weapon's quality, which a mod such as Quality Colors colors, and can recolor while
            // the game runs.
            string quality = cause.quality >= 0 ? ((QualityCategory)cause.quality).GetLabel() : null;
            // A wound from before the pawn was first seen, or a part lost as they were downed, names the pawn as it is now
            // called, as the player can rename it.
            Pawn pawn = cause.evidence == Evidence.PreExisting || cause.context == WoundContext.Downed ? hediff?.pawn : null;
            string patient = pawn?.LabelShort;
            if (cause.cachedLanguage == LanguageDatabase.activeLanguage && cause.cachedDescription != null && cause.cachedNames == names
                && cause.cachedQuality == quality && cause.cachedPatient == patient)
            {
                return cause.cachedDescription;
            }
            string text;
            switch (cause.evidence)
            {
                case Evidence.PreExisting:
                    text = Fill("OldWounds.PreExisting", Patient(pawn, patient).Named("PAWN"));
                    break;
                case Evidence.Contextual:
                    text = ContextText(cause, hediff, Patient(pawn, patient));
                    break;
                case Evidence.BeforeMod:
                    text = "OldWounds.Unrecorded".Translate().RawText;
                    break;
                case Evidence.Observed:
                    text = AttackText(cause, hediff);
                    break;
                default:
                    string damage = Label<DamageDef>(cause.damageDef, cause.damageLabel);
                    text = damage.NullOrEmpty() ? "OldWounds.Unrecorded".Translate().RawText : Fill("OldWounds.UnrecordedDamage", damage.Named("DAMAGE"));
                    break;
            }
            CacheLanguage(cause);
            cause.cachedDescription = text;
            cause.cachedNames = names;
            cause.cachedQuality = quality;
            cause.cachedPatient = patient;
            return text;
        }

        /// <summary>The patient's name as a cause names them: in the color for names if it is a name, not "Colonist 3".</summary>
        private static string Patient(Pawn pawn, string label) =>
            pawn == null ? "?" : pawn.Name != null && !pawn.Name.Numerical ? Name(label) : label;

        private static string ContextText(WoundCause cause, Hediff hediff, string patient)
        {
            switch (cause.context)
            {
                case WoundContext.Operation:
                    string operation = cause.operation ?? "?";
                    if (cause.doctor.NullOrEmpty())
                    {
                        return Fill(cause.failed ? "OldWounds.FailedOperation" : "OldWounds.Operation", operation.Named("OPERATION"));
                    }
                    // Only a name, as for an attacker: a doctor without one, as a mech no one has named, reads as what it
                    // was, "a paramedic".
                    string doctor = cause.doctorNamed ? Name(cause.doctor) : cause.doctor;
                    return Fill(cause.failed ? "OldWounds.FailedOperationBy" : "OldWounds.OperationBy", doctor.Named("DOCTOR"), operation.Named("OPERATION"));
                case WoundContext.Cold:
                    return "OldWounds.ExtremeCold".Translate().RawText;
                case WoundContext.Heat:
                    return "OldWounds.ExtremeHeat".Translate().RawText;
                case WoundContext.BurningGround:
                    string terrain = Label<TerrainDef>(cause.terrainDef, cause.terrainLabel);
                    return terrain.NullOrEmpty() ? "OldWounds.BurningGround".Translate().RawText : Fill("OldWounds.BurningGroundOf", terrain.Named("TERRAIN"));
                case WoundContext.Vacuum:
                    return "OldWounds.Vacuum".Translate().RawText;
                case WoundContext.Emergence:
                    return cause.operation.NullOrEmpty()
                        ? "OldWounds.Emerged".Translate().RawText
                        : Fill("OldWounds.EmergedDuring", cause.operation.Named("OPERATION"));
                case WoundContext.PorcupineDefense:
                    if (cause.unseen)
                    {
                        return "OldWounds.QuillsUnseen".Translate().RawText;
                    }
                    string animal = Label<ThingDef>(cause.weaponDef, cause.weaponLabel);
                    return animal.NullOrEmpty()
                        ? "OldWounds.QuillsAny".Translate().RawText
                        : Fill("OldWounds.Quills", Find.ActiveLanguageWorker.WithIndefiniteArticle(animal).Named("ANIMAL"));
                case WoundContext.Downed:
                    string part = hediff?.Part?.Label ?? "?";
                    return Fill("OldWounds.LostWhenDowned", part.Named("PART"), patient.Named("PAWN"));
                default:
                    return "OldWounds.Unrecorded".Translate().RawText;
            }
        }

        /// <summary>Whether the cause names anything that attacked: an attacker, seen or not, or a weapon.</summary>
        private static bool Attacked(WoundCause cause) =>
            cause.unseen || !cause.attacker.NullOrEmpty() || cause.weaponDef != null || cause.bodyWeapon != null;

        private static string AttackText(WoundCause cause, Hediff hediff)
        {
            if (cause.unseen)
            {
                return "OldWounds.UnseenAttacker".Translate().RawText;
            }
            // Only a name: an attacker without one reads as what it was, "a warg".
            string attacker = cause.attackerNamed ? Name(cause.attacker) : cause.attacker;
            if (!attacker.NullOrEmpty() && !cause.attackerDetails.NullOrEmpty())
            {
                attacker = Fill("OldWounds.AttackerDetails", attacker.Named("NAME"), cause.attackerDetails.Named("DETAILS"));
            }
            if (attacker.NullOrEmpty())
            {
                return WeaponText(cause) ?? "OldWounds.Unrecorded".Translate().RawText;
            }
            // An injury's own label already names its weapon, as "Gunshot (revolver)", so the line names it only where the
            // label doesn't: on a missing part, or for a later injury merged into the wound with another weapon.
            string weapon = LabelNames(hediff, cause) ? null : WeaponText(cause);
            return weapon.NullOrEmpty() ? attacker : Fill("OldWounds.AttackerWithWeapon", attacker.Named("ATTACKER"), weapon.Named("WEAPON"));
        }

        /// <summary>
        /// Whether the wound's own label names what this cause hit with: the game puts in brackets the weapon, the
        /// attacker's body part it hit with, or the hediff that is its weapon, as an implanted claw, from the damage that
        /// made the wound. A later injury that merged into it may have hit with something else.
        /// </summary>
        private static bool LabelNames(Hediff hediff, WoundCause cause)
        {
            if (!(hediff is Hediff_Injury injury))
            {
                return false;
            }
            if (injury.sourceHediffDef != null)
            {
                return cause.weaponDef == null && cause.bodyWeapon == injury.sourceHediffDef.label;
            }
            if (injury.sourceDef == null)
            {
                return false;
            }
            if (cause.weaponDef != null)
            {
                return cause.weaponDef == injury.sourceDef.defName;
            }
            return cause.bodyWeapon != null && cause.bodyWeapon == (injury.sourceToolLabel ?? injury.sourceBodyPartGroup?.LabelShort);
        }

        private static string WeaponText(WoundCause cause)
        {
            if (cause.weaponDef != null)
            {
                string label = Label<ThingDef>(cause.weaponDef, cause.weaponLabel);
                if (cause.quality >= 0)
                {
                    label += " (" + ((QualityCategory)cause.quality).GetLabel() + ")";
                }
                return label;
            }
            return cause.bodyWeapon;
        }

        /// <summary>When and where, as the settings have it (<see cref="TimeLine"/>), or null for nothing.</summary>
        internal static string WhenLine(WoundCause cause)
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
            return TimeLine.Format(TimeLine.Settings, cause.cachedDate, ago, cause.age, cause.place);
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
        private static string Label<T>(string defName, string saved) where T : Def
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
