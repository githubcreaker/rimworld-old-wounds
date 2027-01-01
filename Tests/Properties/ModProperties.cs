using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OldWounds;

namespace RimWorldTests;

internal static class ModProperties
{
    internal static void Register(PropertySuite suite)
    {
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
