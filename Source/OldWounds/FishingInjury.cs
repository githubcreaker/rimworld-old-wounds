using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The fishing job chooses one outcome, deals its damage, then sends its letter. Several
    /// outcomes can deal the same damage. Keep the records only until this action finishes
    /// so the letter can identify the outcome without making another roll.
    /// </summary>
    internal sealed class FishingInjury
    {
        [ThreadStatic] private static FishingInjury? current;
        private readonly Pawn angler;
        private List<NegativeFishingOutcomeDef>? candidates;
        private HashSet<Letter>? previousLetters;
        private List<WoundCause>? wounds;

        private FishingInjury(Pawn angler) => this.angler = angler;

        internal static bool Active => current != null;

        internal static void Run(Pawn pawn, Action finish)
        {
            FishingInjury? outer = current;
            FishingInjury action = new FishingInjury(pawn);
            current = action;
            try
            {
                finish();
                try { action.Identify(); }
                catch (Exception e) { WoundCauses.ReportOnce("fishing letter", e); }
            }
            finally { current = outer; }
        }

        internal static void Candidates(Pawn pawn, List<NegativeFishingOutcomeDef>? outcomes)
        {
            // The game reuses the list, including for other anglers.
            if (current != null && current.angler == pawn && current.previousLetters == null)
            {
                current.candidates = outcomes?.Count > 0 ? new List<NegativeFishingOutcomeDef>(outcomes) : null;
            }
        }

        // Called at TakeDamage before armor or the damage worker changes the amount or part.
        internal static bool Matches(Pawn pawn, DamageInfo hit)
        {
            FishingInjury? action = current;
            if (action?.candidates == null || action.angler != pawn || action.previousLetters != null
                || hit.HitPart != null || hit.Depth != BodyPartDepth.Outside || hit.Height != BodyPartHeight.Undefined
                || pawn.Map?.waterBodyTracker?.lastNegativeCatchTick != Find.TickManager.TicksGame)
            {
                return false;
            }
            var matches = action.candidates.FindAll(o => o != null && o.damageDef == hit.Def
                && hit.Amount >= o.damageAmountRange.min && hit.Amount <= o.damageAmountRange.max);
            if (matches.Count == 0)
            {
                return false;
            }
            action.candidates = matches;
            action.previousLetters = new HashSet<Letter>(Find.LetterStack.LettersListForReading);
            action.wounds = new List<WoundCause>();
            return true;
        }

        // Include every copy of a later hit that merged into more than one wound.
        internal static void Note(WoundCause cause)
        {
            if (cause.context == WoundContext.Fishing)
            {
                current?.wounds?.Add(cause);
            }
        }

        private void Identify()
        {
            if (wounds == null || wounds.Count == 0 || previousLetters == null || candidates == null)
            {
                return;
            }
            NegativeFishingOutcomeDef? found = null;
            foreach (Letter letter in Find.LetterStack.LettersListForReading)
            {
                if (previousLetters.Contains(letter) || letter.lookTargets?.PrimaryTarget.Thing != angler)
                {
                    continue;
                }
                foreach (NegativeFishingOutcomeDef outcome in candidates)
                {
                    if (letter.def == outcome.letterDef && !outcome.letterLabel.NullOrEmpty()
                        && letter.Label.RawText == outcome.letterLabel.CapitalizeFirst())
                    {
                        if (found != null && found != outcome)
                        {
                            return;
                        }
                        found = outcome;
                    }
                }
            }
            if (found != null)
            {
                foreach (WoundCause cause in wounds)
                {
                    cause.contextDef = found.defName;
                    cause.contextLabel = found.letterLabel;
                    cause.cachedDescription = null;
                }
            }
        }
    }
}
