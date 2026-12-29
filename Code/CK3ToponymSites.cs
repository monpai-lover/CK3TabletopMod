using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    // Historical cities have a physical location independent of the numbered
    // county and its holder. Keep the actual founding zone, including a site
    // currently unchartered or sharing one county with another bookmark city.
    internal sealed class CK3ToponymSites
    {
        private struct Site
        {
            internal int Cell, Style;
            internal string Name;
        }

        internal const int MaxSites = 256;
        internal const int MaxBytes = 32 * 1024;
        private const int NameBytes = 96;
        private readonly int width, height;
        private readonly List<Site> sites = new List<Site>();
        private readonly Dictionary<int, int> byCell = new Dictionary<int, int>();
        private readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal int Count => sites.Count;

        internal CK3ToponymSites(int width, int height)
        {
            this.width = width;
            this.height = height;
        }

        internal bool Add(int cell, string name, int style)
        {
            if (width <= 0 || height <= 0 || cell < 0 || cell >= (long)width * height ||
                sites.Count >= MaxSites || style < Unsettled || style >= StyleCount ||
                string.IsNullOrWhiteSpace(name) || name.Length > NameBytes || Encoding.UTF8.GetByteCount(name) > NameBytes ||
                name != CK3DeJureRegister.Sanitize(name) || byCell.ContainsKey(cell) || names.Contains(name)) return false;
            foreach (char c in name) if (char.IsControl(c)) return false;
            byCell.Add(cell, sites.Count);
            sites.Add(new Site { Cell = cell, Name = name, Style = style });
            names.Add(name);
            return true;
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        internal string Encode()
        {
            if (sites.Count == 0) return string.Empty;
            var text = new StringBuilder(Number(width) + "x" + Number(height));
            // At most 256 rows of 111 UTF-8 bytes each plus the dimensions.
            foreach (var site in sites)
                text.Append('\n').Append(Number(site.Cell)).Append('|').Append(Number(site.Style)).Append('|').Append(site.Name);
            return text.ToString();
        }

        internal static CK3ToponymSites Read(int width, int height, string text)
        {
            var result = new CK3ToponymSites(width, height);
            if (string.IsNullOrEmpty(text) || text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes)
                return result;
            var lines = text.Split(new[] { '\n' }, MaxSites + 2);
            if (lines.Length > MaxSites + 1 || lines[0] != Number(width) + "x" + Number(height)) return result;
            for (int i = 1; i < lines.Length; i++)
            {
                string[] fields = lines[i].Split('|');
                int cell, style;
                if (fields.Length != 3 ||
                    !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out cell) ||
                    !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out style) ||
                    !result.Add(cell, fields[2], style))
                    return new CK3ToponymSites(width, height);
            }
            return result;
        }

        // A founder can be registered before WorldBox assigns a culture. Learn
        // that culture once, from the original county while it bears this name.
        internal bool LearnStyles(CK3DeJureRegister map)
        {
            if (!Fits(map)) return false;
            bool changed = false;
            for (int i = 0; i < sites.Count; i++)
            {
                Site site = sites[i];
                if (site.Style != Unsettled) continue;
                int id = map.County[site.Cell] - 1;
                if (!map.Active(0, id)) continue;
                var county = map.Titles[0][id];
                if (county.Name != site.Name || county.ToponymStyle < 0 || county.ToponymStyle >= StyleCount) continue;
                site.Style = county.ToponymStyle;
                sites[i] = site;
                changed = true;
            }
            return changed;
        }

        private bool Fits(CK3DeJureRegister map)
        {
            return map != null && map.Width == width && map.Height == height &&
                map.County != null && map.County.Length == (long)width * height;
        }

        // Mergers can leave several former seats inside the same county. An
        // exact rebuild at a secondary site still uses that site's own root.
        internal string SettlementAt(int cell, int style, DeJureTitle county, out bool learned)
        {
            learned = false;
            string custom = Custom(county, style);
            if (county != null && county.ToponymStyle == Locked) return custom.Length > 0 ? custom : null;
            int index;
            // Let SettlementName anchor the first culture outside a recorded
            // site, including a county with a single preassigned reading.
            if (!byCell.TryGetValue(cell, out index)) return null;
            Site site = sites[index];
            bool sameName = county != null && county.Name == site.Name;
            int original = sameName ? Anchor(site.Style, county.ToponymStyle) : site.Style;
            original = Anchor(original, style);
            if (sameName && county.ToponymStyle == Unsettled) county.ToponymStyle = original;
            if (original != site.Style)
            {
                site.Style = original;
                sites[index] = site;
                learned = true;
            }
            return custom.Length > 0 ? custom : Local(site.Name, original, style, false);
        }

        // Apply after territory matching and before drawing missing names.
        // Never move a grant, its chronicle or its holder along with a place.
        internal void Apply(CK3DeJureRegister map)
        {
            if (sites.Count == 0 || !Fits(map)) return;
            var counties = map.Titles[0];
            var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var county in counties)
                if (county.ZoneCount > 0 && county.ToponymStyle == Locked) locked.Add(county.Name);

            var selected = new Dictionary<int, Site>();
            foreach (var site in sites)
            {
                int id = map.County[site.Cell] - 1;
                if (!map.Active(0, id) || counties[id].ToponymStyle == Locked || locked.Contains(site.Name)) continue;
                // In a merger prefer the surviving name, otherwise the first
                // founded seat. Other locations remain available on a later split.
                if (!selected.ContainsKey(id) || counties[id].Name == site.Name) selected[id] = site;
            }
            for (int i = 0; i < counties.Count; i++)
            {
                DeJureTitle county = counties[i];
                if (county.ZoneCount <= 0 || county.ToponymStyle == Locked) continue;
                Site site;
                if (!selected.TryGetValue(i, out site))
                {
                    // A majority successor might no longer contain its old seat.
                    if (!names.Contains(county.Name)) continue;
                    site = new Site { Name = string.Empty, Style = Unsettled };
                }
                if (county.Named && county.Name == site.Name &&
                    (county.ToponymStyle == site.Style || site.Style == Unsettled)) continue;
                county.Name = site.Name;
                county.Named = site.Name.Length != 0;
                county.ToponymStyle = site.Style;
                county.LocalStyle = Unsettled;
                county.LocalStem = county.Display = string.Empty;
            }
        }
    }
}
