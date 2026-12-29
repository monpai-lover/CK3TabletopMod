using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal enum BorderTool { Inspect, Extend, Trim, Found, Merge, Erase }

    /// <summary>
    /// An edit is prepared on a detached register. Browsing, a failed edit, or
    /// cancelling the preview cannot alter a title or a saved map.
    /// </summary>
    internal sealed class CK3BorderPlan
    {
        private readonly ushort[] sourceMap;
        internal readonly CK3DeJureRegister After;
        internal readonly List<int> Cells = new List<int>();
        internal readonly BorderTool Tool;
        internal readonly int Tier, Previous, Clicked, Center, Radius;
        internal int Selected, Created, Retired, AreaBefore, AreaAfter;
        internal int Recipient = -1;
        internal int SingleSource = -1, Sources, FreeLand;

        private CK3BorderPlan(CK3DeJureRegister source, BorderTool tool, int tier, int selected, int center, int radius)
        {
            sourceMap = source.County;
            After = source.Copy();
            Tool = tool;
            Tier = tier;
            Previous = Selected = selected;
            Center = center;
            Radius = radius;
            Clicked = source.At(tier, center);
        }

        // Two worlds may have identical dimensions, IDs and borders. A map
        // rebuild also creates a distinct county array, even with the same seed.
        internal bool SameChange(CK3BorderPlan current)
        {
            if (current == null || !ReferenceEquals(sourceMap, current.sourceMap) ||
                Tool != current.Tool || Tier != current.Tier || Previous != current.Previous ||
                Center != current.Center || Radius != current.Radius || Selected != current.Selected ||
                Recipient != current.Recipient || Clicked != current.Clicked ||
                AreaBefore != current.AreaBefore || AreaAfter != current.AreaAfter ||
                Created != current.Created || Retired != current.Retired ||
                Cells.Count != current.Cells.Count) return false;
            for (int i = 0; i < Cells.Count; i++)
                if (Cells[i] != current.Cells[i]) return false;
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var a = After.Titles[tier];
                var b = current.After.Titles[tier];
                if (a.Count != b.Count) return false;
                for (int i = 0; i < a.Count; i++)
                    if (a[i].Parent != b[i].Parent || a[i].ZoneCount != b[i].ZoneCount) return false;
            }
            return true;
        }

        private static void Retire(DeJureTitle t)
        {
            t.Parent = -1;
            t.HolderId = t.TopControllerId = 0L;
            t.HoldYears = t.HolderSinceYear = t.ControlPercent = 0;
            t.HolderName = t.HolderRulerName = t.TopControllerName = string.Empty;
            t.ExplicitHolder = t.IsEmergentReady = false;
            t.Destroyed = true;
        }

        // Restore only land and title links. Preserve subsequent changes of name,
        // succession, and history on surviving titles. A granted title created
        // by the edit cannot be reassigned to unrelated land after undo.
        internal static CK3DeJureRegister Undo(CK3DeJureRegister before, CK3DeJureRegister live)
        {
            if (before == null || live == null || before.Width != live.Width || before.Height != live.Height)
                return null;
            var restore = new CK3DeJureRegister(before.Width, before.Height, before.County);
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var original = before.Titles[tier];
                var current = live.Titles[tier];
                if (original.Count > current.Count) return null;
                for (int i = 0; i < current.Count; i++)
                {
                    DeJureTitle title;
                    if (i >= original.Count)
                    {
                        title = current[i].Copy();
                        Retire(title);
                    }
                    else
                    {
                        title = (current[i].ZoneCount > 0 ? current[i] : original[i]).Copy();
                        title.Parent = original[i].Parent;
                    }
                    restore.Titles[tier].Add(title);
                }
            }
            return restore.Rebuild() ? restore : null;
        }

        private static IEnumerable<int> Neighbors(CK3DeJureRegister map, int z, Func<int, int, bool> passable)
        {
            if (z % map.Width > 0 && (passable == null || passable(z, z - 1))) yield return z - 1;
            if (z % map.Width < map.Width - 1 && (passable == null || passable(z, z + 1))) yield return z + 1;
            if (z >= map.Width && (passable == null || passable(z, z - map.Width))) yield return z - map.Width;
            if (z < map.County.Length - map.Width && (passable == null || passable(z, z + map.Width))) yield return z + map.Width;
        }

        // Only cells reachable on land inside the circular brush. Never bridge
        // across a stretch of open water or touch an unrelated island in range.
        private List<int> Brush(CK3DeJureRegister map, Func<int, bool> land, Func<int, int, bool> passable)
        {
            var area = new List<int>(32);
            var seen = new HashSet<int>();
            area.Add(Center);
            seen.Add(Center);
            if (Radius == 0) return area;
            for (int i = 0; i < area.Count; i++)
            {
                foreach (int z in Neighbors(map, area[i], passable))
                {
                    if (!seen.Add(z)) continue;
                    int dx = z % map.Width - Center % map.Width, dy = z / map.Width - Center / map.Width;
                    if (dx * dx + dy * dy > Radius * Radius) continue;
                    if (Tool != BorderTool.Extend && map.At(0, z) != Clicked) continue;
                    if (Tool != BorderTool.Trim && !land(z)) continue;
                    area.Add(z);
                }
            }
            return area;
        }

        // Count connected pieces only for the directly edited titles. Historic maps
        // can already have separate islands. Do not increase their number.
        private static Dictionary<int, int> Components(CK3DeJureRegister map, int tier, HashSet<int> affected, Func<int, int, bool> passable)
        {
            var counts = new Dictionary<int, int>();
            var queue = new Queue<int>();
            var seen = new bool[map.County.Length];
            for (int start = 0; start < seen.Length; start++)
            {
                if (seen[start]) continue;
                int id = map.At(tier, start);
                if (id < 0 || !affected.Contains(id)) continue;
                int count;
                counts.TryGetValue(id, out count);
                counts[id] = count + 1;
                seen[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    foreach (int nb in Neighbors(map, queue.Dequeue(), passable))
                    {
                        if (seen[nb] || map.At(tier, nb) != id) continue;
                        seen[nb] = true;
                        queue.Enqueue(nb);
                    }
                }
            }
            return counts;
        }

        private static int BestNeighbor(CK3DeJureRegister map, int tier, IEnumerable<int> cells, int exclude, Func<int, int, bool> passable = null)
        {
            var votes = new Dictionary<int, int>();
            int best = -1, top = 0;
            foreach (int cell in cells)
            {
                foreach (int nb in Neighbors(map, cell, passable))
                {
                    int next = map.At(tier, nb);
                    if (next < 0 || next == exclude) continue;
                    int score;
                    votes.TryGetValue(next, out score);
                    votes[next] = ++score;
                    if (score > top || (score == top && next < best)) { best = next; top = score; }
                }
            }
            return best;
        }

        private int Append(int tier, int parent)
        {
            var list = After.Titles[tier];
            if (list.Count == CK3DeJureRegister.MaxTitles) return -1;
            int result = list.Count;
            list.Add(new DeJureTitle { Parent = parent });
            Created++;
            return result;
        }

        private bool Found(CK3DeJureRegister source, List<int> area, Func<int, int, bool> passable)
        {
            int parent = -1;
            if (Tier < CK3DeJureRegister.Tiers - 1)
            {
                parent = source.At(Tier + 1, Center);
                if (parent < 0) parent = BestNeighbor(source, Tier + 1, area, -1, passable);
                if (parent < 0)
                {
                    // Chartering previously unassigned land on a new island creates
                    // its missing hierarchy instead of attaching it across the ocean.
                    for (int t = CK3DeJureRegister.Tiers - 1; t > Tier; t--)
                    {
                        parent = Append(t, parent);
                        if (parent < 0) return false;
                    }
                }
            }
            Selected = Append(Tier, parent);
            return Selected >= 0;
        }

        internal static CK3BorderPlan Prepare(CK3DeJureRegister source, BorderTool tool, int tier, int selected,
            int center, int radius, Func<int, bool> land, out string error, Func<int, int, bool> passable = null)
        {
            error = "法理图或地块已失效，请重新选取。";
            if (source == null || source.County == null || tier < 0 || tier >= CK3DeJureRegister.Tiers ||
                center < 0 || center >= source.County.Length || tool < BorderTool.Extend || tool > BorderTool.Erase ||
                radius < 0 || radius > 5 || land == null) return null;
            if (tool != BorderTool.Found && !source.Active(tier, selected))
            {
                error = "请先选取要调整的法理。";
                return null;
            }
            if ((tool == BorderTool.Extend || tool == BorderTool.Found) && !land(center))
            {
                error = "扩界和新建需要可用的陆地。";
                return null;
            }
            int clicked = source.At(tier, center);
            if ((tool == BorderTool.Trim || tool == BorderTool.Erase) && clicked != selected)
            {
                error = "请点击所选法理内部。";
                return null;
            }
            if (tool == BorderTool.Merge && (clicked < 0 || selected == clicked))
            {
                error = "请点击要并入所选领地的相邻法理。";
                return null;
            }
            if (tier > 0 && (tool == BorderTool.Found || tool == BorderTool.Extend) && source.At(tier - 1, center) < 0)
            {
                error = "此处还没有下属领地，请先在伯国层级新建。";
                return null;
            }

            var edit = new CK3BorderPlan(source, tool, tier, selected, center, tier == 0 ? radius : 0);
            var next = edit.After;
            if (tool == BorderTool.Erase || tool == BorderTool.Merge)
            {
                for (int z = 0; z < source.County.Length; z++)
                    if (source.At(tier, z) == clicked) edit.Cells.Add(z);
                if (tool == BorderTool.Erase)
                {
                    foreach (int z in edit.Cells) next.County[z] = 0;
                    edit.Selected = -1;
                }
                else if (tier == 0)
                {
                    foreach (int z in edit.Cells) next.County[z] = (ushort)(selected + 1);
                }
                else
                {
                    foreach (var child in next.Titles[tier - 1])
                        if (child.ZoneCount > 0 && child.Parent == clicked) child.Parent = selected;
                }
            }
            else
            {
                List<int> area;
                int child = tier == 0 ? -1 : source.At(tier - 1, center);
                if (tier == 0) area = edit.Brush(source, land, passable);
                else
                {
                    area = new List<int>();
                    for (int z = 0; z < source.County.Length; z++)
                        if (source.At(tier - 1, z) == child) area.Add(z);
                }
                if (tool == BorderTool.Found && !edit.Found(source, area, passable))
                {
                    error = "法理编号已满，无法继续新建。";
                    return null;
                }
                int recipient = edit.Selected;
                if (tool == BorderTool.Trim)
                {
                    recipient = tier == 0 ? -1 : BestNeighbor(source, tier, area, selected);
                    if (tier > 0 && recipient < 0)
                    {
                        error = "这块领地没有可移交的邻界，可用新建将其独立划出。";
                        return null;
                    }
                    edit.Recipient = recipient;
                }
                foreach (int z in area)
                {
                    if (source.At(tier, z) == recipient) continue;
                    edit.Cells.Add(z);
                    if (tier == 0) next.County[z] = (ushort)(recipient + 1);
                }
                if (tier > 0) next.Titles[tier - 1][child].Parent = recipient;
            }
            if (edit.Cells.Count == 0)
            {
                error = "范围没有变化，请点选边界另一侧。";
                return null;
            }
            if (!next.Rebuild()) return null;

            var affected = new HashSet<int>();
            foreach (int z in edit.Cells)
            {
                int from = source.At(tier, z);
                if (from < 0) edit.FreeLand++;
                else if (affected.Add(from))
                {
                    edit.SingleSource = from;
                    edit.Sources++;
                }
            }
            if (edit.Sources != 1) edit.SingleSource = -1;
            if (edit.Recipient >= 0) affected.Add(edit.Recipient);
            if (edit.Selected >= 0) affected.Add(edit.Selected);
            if (tool != BorderTool.Erase)
            {
                var before = Components(source, tier, affected, passable);
                var after = Components(next, tier, affected, passable);
                foreach (var pair in after)
                {
                    int previous;
                    before.TryGetValue(pair.Key, out previous);
                    if (pair.Value > Math.Max(1, previous))
                    {
                        error = "这会形成飞地或切断原领地，请从相邻边界调整。";
                        return null;
                    }
                }
            }

            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
            {
                for (int id = 0; id < source.Titles[t].Count; id++)
                {
                    if (!source.Active(t, id) || next.Active(t, id)) continue;
                    if (t == tier && tool != BorderTool.Erase && tool != BorderTool.Merge)
                    {
                        error = "原领地必须保留一块地。整块移除请用合并或抹除。";
                        return null;
                    }
                    // A tombstone keeps references and histories stable, and never
                    // reuses the old ID for a different piece of land.
                    Retire(next.Titles[t][id]);
                    edit.Retired++;
                }
            }
            edit.AreaBefore = tool != BorderTool.Found ? source.Titles[tier][selected].ZoneCount : 0;
            edit.AreaAfter = edit.Selected < 0 ? 0 : next.Titles[tier][edit.Selected].ZoneCount;
            error = string.Empty;
            return edit;
        }
    }
}
