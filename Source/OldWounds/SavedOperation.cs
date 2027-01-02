using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// A medical bill as the player saw it. Keep its original wording even when we know how to read it in another
    /// language. The patient's health can change during the operation, so never ask a recipe to inspect them again.
    /// </summary>
    internal sealed record SavedOperation(string Original, string? Recipe = null, string? Body = null, int Index = -1,
        string? Part = null, string? Side = null, string? Wording = null, string? Implant = null)
    {
        internal static SavedOperation Of(Bill_Medical bill)
        {
            string label = bill.Label;
            RecipeDef recipe = bill.recipe;
            BodyPartRecord? part = bill.Part;
            if (label.NullOrEmpty() || !bill.uniqueRequiredIngredients.NullOrEmpty() || part != null && part.body == null)
            {
                return new SavedOperation(label);
            }

            SavedOperation saved = new SavedOperation(label, recipe.defName, part?.body?.defName, part?.Index ?? -1,
                part?.def.defName, part?.untranslatedCustomLabel);
            if (part != null && recipe.Worker is Recipe_RemoveBodyPart && recipe.Worker is not Recipe_RemoveBodyPart_CutMany)
            {
                saved = saved.Removal(bill, part);
            }
            return saved.Label() == label ? saved : new SavedOperation(label);
        }

        // Keep the meaning of the procedure even if two actions have the same name in the original language.
        // The full bill must still match before we use any of this information.
        private SavedOperation Removal(Bill_Medical bill, BodyPartRecord part)
        {
            if (bill.recipe.Worker is Recipe_RemoveBodyPart_Cut)
            {
                return this with { Wording = "Cut" };
            }
            if (!part.def.removeRecipeLabelOverride.NullOrEmpty())
            {
                return this with { Wording = "PartOverride" };
            }
            Pawn patient = bill.GiverPawn;
            if (patient.health.hediffSet.TryGetDirectlyAddedPartFor(part, out Hediff implant))
            {
                return this with { Implant = implant.def.defName };
            }
            if (patient.RaceProps.IsMechanoid || patient.health.hediffSet.PartOrAnyAncestorHasDirectlyAddedParts(part))
            {
                return this;
            }
            bool harvest = HealthUtility.PartRemovalIntent(patient, part) == BodyPartRemovalIntent.Harvest;
            bool organ = part.depth == BodyPartDepth.Inside || part.def.socketed;
            return this with { Wording = harvest ? "HarvestOrgan" : organ ? "RemoveOrgan" : "Amputate" };
        }

        internal string Now => Label() ?? Original;

        private string? Label()
        {
            RecipeDef? recipe = Recipe == null ? null : DefDatabase<RecipeDef>.GetNamedSilentFail(Recipe);
            if (recipe == null)
            {
                return null;
            }
            BodyPartRecord? part = null;
            if (Body != null || Index != -1 || Part != null || Side != null)
            {
                // An index alone could point to the other arm after a race mod changes the body.
                part = Body == null ? null : DefDatabase<BodyDef>.GetNamedSilentFail(Body)?.GetPartAtIndex(Index);
                if (part?.def == null || part.def.defName != Part || part.untranslatedCustomLabel != Side)
                {
                    return null;
                }
            }
            string? text;
            if (Implant != null)
            {
                string? implant = DefDatabase<HediffDef>.GetNamedSilentFail(Implant)?.label;
                if (implant.NullOrEmpty())
                {
                    return null;
                }
                text = "RemovePart".Translate(implant).RawText;
            }
            else
            {
                text = Wording switch
                {
                    null => recipe.label,
                    "PartOverride" => part?.def.removeRecipeLabelOverride,
                    "Cut" when ModsConfig.IdeologyActive => "Cut".Translate().RawText,
                    "Amputate" or "RemoveOrgan" or "HarvestOrgan" => Wording.Translate().RawText,
                    _ => null
                };
            }
            if (text.NullOrEmpty() || part != null && !recipe.hideBodyPartNames && part.Label.NullOrEmpty())
            {
                return null;
            }
            return part == null || recipe.hideBodyPartNames ? text : $"{text} ({part.Label})";
        }

        internal static void Look(ref SavedOperation? saved)
        {
            // The original field is sufficient for older readers and for bills with custom wording.
            string? original = saved?.Original;
            Scribe_Values.Look(ref original, "operation");
            if (original == null)
            {
                return;
            }
            string? recipe = saved?.Recipe, body = saved?.Body, part = saved?.Part, side = saved?.Side;
            string? wording = saved?.Wording, implant = saved?.Implant;
            int index = saved?.Index ?? -1;
            Scribe_Values.Look(ref recipe, "operationRecipe");
            Scribe_Values.Look(ref body, "operationBody");
            Scribe_Values.Look(ref index, "operationIndex", -1);
            Scribe_Values.Look(ref part, "operationPart");
            Scribe_Values.Look(ref side, "operationSide");
            Scribe_Values.Look(ref wording, "operationWording");
            Scribe_Values.Look(ref implant, "operationImplant");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                saved = new SavedOperation(original, recipe, body, index, part, side, wording, implant);
            }
        }
    }
}
