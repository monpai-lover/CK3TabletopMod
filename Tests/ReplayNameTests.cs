#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Text;

namespace CK3TabletopMod
{
    internal static class ReplayNameTests
    {
        internal static void Run()
        {
            string label = "洛阳";
            var history = new CK3ReplayNames();
            history.Rename(18, label, "Luoyang");
            label = "Luoyang";
            Check.Equal("洛阳", history.At(17, label), "Earlier kingdom keeps its spelling");
            Check.Equal(label, history.At(18, label), "Year of integration uses the new name");
            history.Rename(18, label, "洛阳");
            Check.Equal(0, history.Count, "Undoing a rename within a frame leaves no false change");

            // Use a separate record of the sampled names as an oracle. Retire
            // middle frames and reload frequently while keeping both endpoints.
            var samples = new List<KeyValuePair<int, string>>();
            var random = new Random(847);
            string[] forms = { "洛阳", "羅陽", "Loyang", "لويانغ", "洛|阳,#;:", "🍂 洛水", " Luòyáng " };
            label = forms[0];
            for (int year = 1; year <= 2400; ++year)
            {
                if (year % 7 == 0) continue;
                int replacements = 1 + random.Next(4);
                for (int j = 0; j < replacements; ++j)
                {
                    string next = year == 1 || random.Next(5) < 2 ? label : forms[random.Next(forms.Length)];
                    history.Rename(year, label, next);
                    label = next;
                }
                samples.Add(new KeyValuePair<int, string>(year, label));
                if (samples.Count > 180)
                {
                    int removed = random.Next(1, 180);
                    history.Forget(samples[removed].Key, samples[removed + 1].Key);
                    samples.RemoveAt(removed);
                }
                if (year % 17 != 0) continue;
                var field = new StringBuilder();
                CK3ReplayNames.Append(field, label, history);
                string data = field.ToString().Substring(1);
                Check.True(data.IndexOfAny(new[] { '|', ';', '#' }) < 0, "Palette extension is delimiter safe");
                string current = "fallback";
                history = CK3ReplayNames.Read(data, 180, ref current) ?? new CK3ReplayNames();
                Check.True(history.Count < samples.Count && current == label, "Name data bounded by retained snapshots");
                foreach (var pair in samples)
                    if (pair.Value != history.At(pair.Key, current)) throw new InvalidOperationException(
                        "Lost historical spelling at " + pair.Key + " after thinning to year " + year);
                Check.Equal(samples[0].Value, history.At(samples[0].Key, current), "Seeking backwards keeps the initial label");
            }
            foreach (string invalid in new[] { null, "N0:abc", "N1:!", "N1:QQ==,5:QQ==,2:Qw==",
                "N1:QQ==,5:QQ==,5:Qw==", "N1:QQ==,-1:Qw==", "N1:QQ==,0:!,1:QQ==" })
            {
                string current = "长安";
                Check.True(CK3ReplayNames.Read(invalid, 180, ref current) == null && current == "长安",
                    "A damaged or unfamiliar history column never discards the legacy label");
            }
        }
    }
}
#endif
