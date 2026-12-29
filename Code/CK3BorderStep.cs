using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Remember just the cells and links that a confirmed edit touched. A surviving
    // title keeps its current name, holders and chronicle in either direction.
    internal sealed class CK3BorderStep
    {
        private struct CellChange
        {
            internal int Cell;
            internal ushort Before, After;
        }

        private struct TitleChange
        {
            internal int Tier, Index, Parent, ExpectedParent;
            internal bool Active, ExpectedActive;
            internal DeJureTitle LostTitle;
        }

        private readonly List<CellChange> cells = new List<CellChange>();
        private readonly List<TitleChange> titles = new List<TitleChange>();
        private readonly int width, height;
        internal long EstimatedBytes { get; private set; }
        internal bool ClaimsFreeLand { get; private set; }

        private CK3BorderStep(int width, int height)
        {
            this.width = width;
            this.height = height;
        }

        // Both registers have already passed Rebuild. Title numbers may be added
        // or retired, never shifted. This also holds when capturing the inverse.
        internal static CK3BorderStep Capture(CK3DeJureRegister before, CK3DeJureRegister after)
        {
            if (before == null || after == null || before.Width != after.Width || before.Height != after.Height)
                return null;
            var step = new CK3BorderStep(before.Width, before.Height);
            for (int cell = 0; cell < before.County.Length; cell++)
            {
                ushort prior = before.County[cell], next = after.County[cell];
                if (prior == next) continue;
                if (prior == 0) step.ClaimsFreeLand = true;
                step.cells.Add(new CellChange { Cell = cell, Before = prior, After = next });
            }
            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
            {
                var a = before.Titles[t];
                var b = after.Titles[t];
                if (a.Count > b.Count) return null;
                for (int i = 0; i < b.Count; i++)
                {
                    int parent = i < a.Count ? a[i].Parent : -1;
                    bool active = before.Active(t, i), remains = after.Active(t, i);
                    if (parent == b[i].Parent && active == remains) continue;
                    DeJureTitle lost = active && !remains ? a[i].Copy() : null;
                    if (lost != null)
                    {
                        step.EstimatedBytes += 256L + 8L * lost.History.Count;
                        if (lost.HasReadings)
                        {
                            step.EstimatedBytes += 96L;
                            foreach (string name in lost.Readings)
                                if (!string.IsNullOrEmpty(name)) step.EstimatedBytes += 32L + 2L * name.Length;
                        }
                    }
                    step.titles.Add(new TitleChange
                    {
                        Tier = t, Index = i, Parent = parent, ExpectedParent = b[i].Parent,
                        Active = active, ExpectedActive = remains, LostTitle = lost
                    });
                }
            }
            step.EstimatedBytes += 256L + 8L * step.cells.Capacity + 32L * step.titles.Capacity;
            return step;
        }

        internal CK3DeJureRegister Restore(CK3DeJureRegister live)
        {
            if (live == null || live.Width != width || live.Height != height) return null;
            var result = live.Copy();
            foreach (CellChange change in cells)
            {
                if (result.County[change.Cell] != change.After) return null;
                result.County[change.Cell] = change.Before;
            }
            foreach (TitleChange change in titles)
            {
                var tier = result.Titles[change.Tier];
                int id = change.Index;
                if (id >= tier.Count || tier[id].Parent != change.ExpectedParent ||
                    live.Active(change.Tier, id) != change.ExpectedActive) return null;
                if (change.LostTitle != null) tier[id] = change.LostTitle.Copy();
                else if (!change.Active) CK3BorderPlan.Retire(tier[id]);
                tier[id].Parent = change.Parent;
            }
            if (!result.Rebuild()) return null;
            foreach (TitleChange change in titles)
                if (result.Active(change.Tier, change.Index) != change.Active) return null;
            return result;
        }
    }
}
