using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using OldWounds;
using RimWorld;
using Verse;

namespace RimWorldTests;

internal static class ModProperties
{
    private sealed class CustomQuality : CompQuality { }

    private sealed class Round : Projectile_Explosive
    {
        internal Round(ThingDef gun)
        {
            equipmentDef = gun;
            damageDefOverride = new DamageDef();
        }
    }

    internal static void Register(PropertySuite suite)
    {
        // With no shooter or equipment in hand, only the hit or round supplies the grade.
        var attribute = typeof(OldWounds.Capture).GetMethod("Attribute", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Func<WoundCause, Pawn, DamageInfo, bool>>();
        var named = typeof(BlastSource.Creation).GetField("named", BindingFlags.Instance | BindingFlags.NonPublic);
        var patient = new Pawn();
        suite.Add("weapon-quality", sample =>
        {
            var grade = sample.Pick("grade", QualityCategory.Awful, QualityCategory.Poor, QualityCategory.Good,
                QualityCategory.Excellent, QualityCategory.Masterwork, QualityCategory.Legendary);
            foreach (Type component in new[] { typeof(CompQuality), typeof(CustomQuality), null })
            {
                var gun = new ThingDef { defName = "TestGun", label = "test gun" };
                if (component != null) gun.comps.Add(new CompProperties(component));
                int expected = component == null ? -1 : (int)grade;
                var hit = new DamageInfo(null, 1f, angle: 0f, weapon: gun, weaponQuality: grade);
                var cause = new WoundCause();
                if (!attribute(cause, patient, hit) || cause.weaponDef != gun.defName || cause.quality != expected)
                    throw new Exception($"Direct hit with {component?.Name ?? "no quality"} expected {expected}, got {cause.quality}");

                var creation = BlastSource.Creation.Exploding(new Round(gun), grade);
                try
                {
                    var source = (BlastSource)named.GetValue(creation);
                    if (source.Weapon != gun.defName || source.Quality != expected)
                        throw new Exception($"Explosive round with {component?.Name ?? "no quality"} expected {expected}, got {source.Quality}");
                }
                finally { creation.End(); }
            }
        });

        suite.Add("wound-copies", sample =>
        {
            var source = new Hediff_Injury();
            var copy = new Hediff_Injury();
            if (WoundCauses.TryGet(null, out var missing) || missing != null || WoundCauses.TryGet(source, out _))
                throw new Exception("A missing or unrecorded wound supplied a cause");

            WoundCauses.NoteCopy(copy, source);
            if (!WoundCauses.TakeCopy(copy, out var empty, out var under) || empty != null || under != null
                || WoundCauses.TakeCopy(copy, out _, out _))
                throw new Exception("A copy without a cause should be recognized exactly once");

            var cause = WoundCause.BeforeModMarker();
            int count = sample.Int("merges", 1, 6);
            for (int i = 1; i <= count; i++)
                cause.AddMerge(new WoundCause { eventId = i });
            WoundCauses.Set(source, cause);
            WoundCauses.NoteCopy(copy, source);
            if (cause.Last == null)
                throw new Exception("The latest merge was lost");
            cause.Last.eventId = -1;
            if (!WoundCauses.TakeCopy(copy, out var saved, out under) || under != null
                || saved?.evidence != Evidence.BeforeMod || saved.RecordedEvents != count
                || saved.Last?.eventId != count || saved.Last.Last != null || saved.Last.Attacker != null)
                throw new Exception("A copied wound should keep its own last event, even without an attacker");
        });

        suite.Add("operation-context", sample =>
        {
            var other = new Pawn();
            var procedure = new SavedOperation("outer");
            int depth = sample.Int("depth", 9, 23);
            int token = ActionContexts.Push(WoundContext.Operation, patient, operation: procedure);
            try
            {
                int inner = ActionContexts.Push(WoundContext.Operation, patient);
                for (int i = 0; i < depth; i++)
                    ActionContexts.Push(WoundContext.Operation, other, operation: new SavedOperation("other"));
                DamageInfo? damage = null;
                if (!ActionContexts.TryFind(patient, new Hediff_Injury(), ref damage, out var frame)
                    || frame.operation != null || frame.doctor != null || frame.patient != patient
                    || ActionContexts.Operation(patient) != null)
                    throw new Exception("An unnamed operation inherited a different procedure");
                ActionContexts.PopTo(inner);
                if (ActionContexts.Operation(patient) != procedure || ActionContexts.Operation(other) != null)
                    throw new Exception("Popping the inner operation did not restore the outer one");
            }
            finally { ActionContexts.PopTo(token); }
            if (ActionContexts.Operation(patient) != null)
                throw new Exception("An operation escaped its scope");
        });

        suite.Add("anonymous-blasts", sample =>
        {
            var gun = new ThingDef { defName = "TestGun", label = "test gun" };
            var a = new Explosion { weapon = gun };
            var b = new Explosion { weapon = sample.Pick("same", true, false) ? gun : null };
            var common = BlastSource.Common(a, b);
            if (!common.Combined || common.SharedAttacker(null) != null || common.ExplodedBesides(null) != null
                || common.PublicWeapon(null) != b.weapon?.defName)
                throw new Exception("Merged anonymous blasts should keep only a shared weapon");
        });

        var complete = typeof(OldWoundsSettings).GetMethod("Complete", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<List<TimeLinePart>, List<TimeLinePart>>>();
        suite.Add("timeline-order", sample =>
        {
            var loaded = new List<TimeLinePart>();
            int count = sample.Int("length", -1, 18);
            for (int i = 0; i < count; i++)
                loaded.Add((TimeLinePart)sample.Int("part", -1, 4));
            var defaults = new[] { TimeLinePart.Time, TimeLinePart.Age, TimeLinePart.Place };
            var expected = loaded.Where(defaults.Contains).Concat(defaults).Distinct().ToArray();
            var order = complete(count < 0 ? null : loaded);
            if (!order.SequenceEqual(expected) || !complete(order).SequenceEqual(order))
                throw new Exception($"Expected {string.Join(", ", expected)}, got {string.Join(", ", order)}");
        });

        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var hold = typeof(CauseText).GetMethod("Hold", hidden)
            .CreateDelegate<Func<string, List<string>, string>>();
        var putHeld = typeof(CauseText).GetMethod("PutHeld", hidden)
            .CreateDelegate<Func<string, List<string>, NamedArgument[], string>>();
        suite.Add("translation-markers", sample =>
        {
            int last = sample.Int("last", 10, 32);
            var held = new List<string>();
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(sample.Pick("culture", "ar-SA", "de-DE", "fa-IR", "fr-FR"));
                string options = string.Join("|", Enumerable.Repeat("{WHO}", last)) + "|{WHERE}";
                string[] marks = hold(options, held).Split('|');
                if (marks.Length != last + 1 || marks[0] != "\uFDD00\uFDD1" || marks[10] != "\uFDD010\uFDD1")
                    throw new Exception("Held tokens need stable decimal indices");

                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                string chosen = $"{marks[last]} / {marks[0]} / {marks[last]}";
                var args = new[] { new NamedArgument("Rae", "WHO"), new NamedArgument("Bay", "WHERE") };
                if (putHeld(chosen, held, args) != "Bay / Rae / Bay")
                    throw new Exception("The selected tokens were not restored in the order the translation chose");
            }
            finally { CultureInfo.CurrentCulture = previous; }
        });

        suite.Add("wound-labels", sample =>
        {
            string name = sample.Pick("name", "Sector A east", "Rae  D.", "L'Étoile", "小雨", "e\u0301", "A", "Vega-2");
            string text = name;
            int depth = sample.Int("depth", 1, 5);
            for (int i = 0; i < depth; i++)
            {
                string tag = sample.Pick("tag", "b", "i", "color=#87CEEB", "size=14");
                text = $"<{tag}>{text}</{tag.Split('=')[0]}>";
            }
            string phrase = "by " + RichText.Keep(text) + " near " + RichText.Keep(name);
            string restored = RichText.Through(phrase, value => value.Replace("by ", "from "));
            if (RichText.Plain(text) != name || restored != $"from {text} near {name}")
                throw new Exception($"The wound label changed: {restored}");

            string broken = sample.Pick("markup", $"<b>{name}", $"{name}</b>", $"<i>{name}</b>");
            if (RichText.Through(broken, value => "[" + value + "]") != "[" + broken + "]"
                || RichText.OnResult(name, null, wordForm: true) != name)
                throw new Exception("Incomplete markup or a missing argument changed the label");
        });
    }
}
