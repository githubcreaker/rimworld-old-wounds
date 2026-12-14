using System.Collections.Generic;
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
        /// <summary>The block for this wound, or null for none: lines joined with "\n".</summary>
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
            List<string> lines = new List<string>(3);
            if (!gameShowsCause)
            {
                string text = !sentence.NullOrEmpty() ? Sentence(sentence) : recorded ? Description(cause, hediff) : "OldWounds.Unrecorded".Translate().RawText;
                lines.Add("Cause".Translate().RawText + ": " + text);
            }
            if (recorded)
            {
                string when = WhenLine(cause);
                if (!when.NullOrEmpty())
                {
                    lines.Add(when);
                }
                if (cause.merges > 0 && cause.last != null)
                {
                    string lastCause = Description(cause.last, hediff);
                    lines.Add(cause.merges == 1
                        ? "OldWounds.MergedOnce".Translate(lastCause.Named("CAUSE")).RawText
                        : "OldWounds.MergedMany".Translate(cause.merges.Named("COUNT"), lastCause.Named("CAUSE")).RawText);
                    string lastWhen = WhenLine(cause.last);
                    if (!lastWhen.NullOrEmpty())
                    {
                        lines.Add(lastWhen);
                    }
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
            if (cause.cachedLanguage == LanguageDatabase.activeLanguage && cause.cachedDescription != null && cause.cachedNames == names
                && cause.cachedQuality == quality)
            {
                return cause.cachedDescription;
            }
            string text;
            switch (cause.evidence)
            {
                case Evidence.PreExisting:
                    Pawn pawn = hediff?.pawn;
                    string patient = pawn == null ? "?" : pawn.Name != null && !pawn.Name.Numerical ? Name(pawn.LabelShort) : pawn.LabelShort;
                    text = "OldWounds.PreExisting".Translate(patient.Named("PAWN")).RawText;
                    break;
                case Evidence.Contextual:
                    text = ContextText(cause);
                    break;
                case Evidence.Observed:
                    text = AttackText(cause, hediff);
                    break;
                default:
                    string damage = Label<DamageDef>(cause.damageDef, cause.damageLabel);
                    text = damage.NullOrEmpty() ? "OldWounds.Unrecorded".Translate().RawText : "OldWounds.UnrecordedDamage".Translate(damage.Named("DAMAGE")).RawText;
                    break;
            }
            CacheLanguage(cause);
            cause.cachedDescription = text;
            cause.cachedNames = names;
            cause.cachedQuality = quality;
            return text;
        }

        private static string ContextText(WoundCause cause)
        {
            switch (cause.context)
            {
                case WoundContext.Operation:
                    string operation = cause.operation ?? "?";
                    if (cause.doctor.NullOrEmpty())
                    {
                        return (cause.failed ? "OldWounds.FailedOperation" : "OldWounds.Operation").Translate(operation.Named("OPERATION")).RawText;
                    }
                    // A doctor is a colonist, guest or prisoner, who has a name.
                    return (cause.failed ? "OldWounds.FailedOperationBy" : "OldWounds.OperationBy")
                        .Translate(Name(cause.doctor).Named("DOCTOR"), operation.Named("OPERATION")).RawText;
                case WoundContext.Cold:
                    return "OldWounds.ExtremeCold".Translate().RawText;
                case WoundContext.Heat:
                    return "OldWounds.ExtremeHeat".Translate().RawText;
                case WoundContext.BurningGround:
                    string terrain = Label<TerrainDef>(cause.terrainDef, cause.terrainLabel);
                    return terrain.NullOrEmpty() ? "OldWounds.BurningGround".Translate().RawText : "OldWounds.BurningGroundOf".Translate(terrain.Named("TERRAIN")).RawText;
                case WoundContext.Vacuum:
                    return "OldWounds.Vacuum".Translate().RawText;
                default:
                    return "OldWounds.Unrecorded".Translate().RawText;
            }
        }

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
                attacker = "OldWounds.AttackerDetails".Translate(attacker.Named("NAME"), cause.attackerDetails.Named("DETAILS")).RawText;
            }
            // An injury's own label already names its weapon, as "Gunshot (revolver)", so the line names it only for a
            // missing part, or an injury whose label doesn't.
            string weapon = null;
            if (!(hediff is Hediff_Injury injury && (injury.sourceDef != null || injury.sourceHediffDef != null)))
            {
                weapon = WeaponText(cause);
            }
            if (attacker.NullOrEmpty())
            {
                return weapon ?? "OldWounds.Unrecorded".Translate().RawText;
            }
            return weapon.NullOrEmpty() ? attacker : "OldWounds.AttackerWithWeapon".Translate(attacker.Named("ATTACKER"), weapon.Named("WEAPON")).RawText;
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
                Vector2 location = new Vector2(cause.hasLongitude ? cause.longitude : 0f, 0f);
                cause.cachedDate = GenDate.DateFullStringAt(cause.absTick, location);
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
