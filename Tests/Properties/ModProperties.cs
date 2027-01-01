using System;
using System.Collections.Generic;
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
        });
    }
}
