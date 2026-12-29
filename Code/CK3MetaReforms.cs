using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Meta = CK3TabletopMod.CK3WanguoMetaSystem;

namespace CK3TabletopMod
{
    public static partial class CK3MetaWideWindowPatches
    {
        // Each native window and its content root are reused. A decision belongs
        // only to the exact rendering, world, office and subject that quoted it.
        private static int folioRevision;

        private sealed class Review
        {
            private readonly int revision = folioRevision;
            private readonly int year = Date.getCurrentYear();
            private readonly MapStats map = World.world == null ? null : World.world.map_stats;
            private readonly bool lord = CK3LordPlaySystem.IsActive;
            private readonly Kingdom realm = CK3LordPlaySystem.GetPlayerKingdom();
            private readonly long ruler = CK3LordPlaySystem.PlayerActorId;
            private readonly RectTransform root;
            private readonly ScrollWindow window;
            private readonly string windowId;
            private readonly Func<bool> selected;
            private readonly UnityAction refresh;
            private RectTransform open;

            internal Review(RectTransform parent, ScrollWindow sw, string id, Func<bool> current, UnityAction redraw)
            {
                root = parent;
                window = sw;
                windowId = id;
                selected = current;
                refresh = redraw;
            }

            internal UnityAction Check(Func<bool> matches, UnityAction action)
            {
                return () =>
                {
                    if (revision != folioRevision || root == null || !root.gameObject.activeInHierarchy ||
                        window == null || !ScrollWindow.isCurrentWindow(windowId) || World.world == null ||
                        !ReferenceEquals(World.world.map_stats, map) || SmoothLoader.isLoading() ||
                        !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions ||
                        !CK3InstitutionSystem.Ready || CK3MapReplaySystem.IsReplaying || !selected()) return;

                    if (year != Date.getCurrentYear() || lord != CK3LordPlaySystem.IsActive ||
                        (lord && (realm != CK3LordPlaySystem.GetPlayerKingdom() ||
                            ruler != CK3LordPlaySystem.PlayerActorId)) || !matches())
                    {
                        Folio.Toast("情况已变，请重新核对。");
                        refresh();
                        return;
                    }
                    action();
                };
            }

            private void Reflow()
            {
                // Keep the top of the current reading area still as a short
                // option list opens or closes partway down a long scroll.
                RectTransform content = window.transform_content;
                Vector2 pos = content.anchoredPosition;
                FinalizeMetaLayout(window, root, false, 1f);
                if (window.scrollRect != null)
                {
                    window.scrollRect.StopMovement();
                    content.anchoredPosition = pos;
                    float bounded = Mathf.Clamp01(window.scrollRect.verticalNormalizedPosition);
                    window.scrollRect.verticalNormalizedPosition = bounded;
                }
            }

            internal delegate bool Enact(string choice, out string message);

            // Choices are built on demand. At most one set is visible, so the
            // reader can compare the current rule and its replacement together.
            internal void Slot(Transform parent, int index, string label, string value, string effect, Color accent,
                string[] options, Func<string, string> describe, Func<bool> matches, Enact apply,
                string[] exclude = null)
            {
                if (options == null || apply == null)
                {
                    DrawReformSlotRow(parent, index, label, value, effect, null);
                    return;
                }
                RectTransform menu = null;
                DrawReformSlotRow(parent, index, label, value, effect, Check(matches, () =>
                {
                    if (open != null)
                    {
                        open.gameObject.SetActive(false);
                        Native.ClearChildrenImmediate(open);
                    }
                    if (menu == open) { open = null; Reflow(); return; }
                    open = menu;
                    menu.gameObject.SetActive(true);
                    Native.ClearChildrenImmediate(menu);
                    Choices(menu, value, accent, options, describe, matches, apply, exclude);
                    Reflow();
                }));
                menu = Native.CreateVCol(parent, 2f, false);
                menu.gameObject.SetActive(false);
            }

            private void Choices(RectTransform menu, string current, Color accent, string[] options,
                Func<string, string> describe, Func<bool> matches, Enact apply, string[] exclude)
            {
                string pending = null;
                Text preview = null;
                Button approve = null;
                int count = 0;
                RectTransform row = null;
                foreach (string candidate in options)
                {
                    if (candidate == current || (exclude != null && Array.IndexOf(exclude, candidate) >= 0)) continue;
                    if (count++ % 2 == 0) row = Native.CreateHRow(menu, 2f);
                    string choice = candidate;
                    Folio.Choice(row, choice, accent, Check(matches, () =>
                    {
                        if (open != menu) return;
                        pending = choice;
                        preview.text = current + " → " + choice + "\n" + describe(choice);
                        approve.interactable = true;
                        Reflow();
                    }));
                }
                preview = Folio.Body(menu, "点选主张，查看修订后的效果。", accent, 7);
                row = Native.CreateHRow(menu, 2f);
                Folio.Choice(row, "收起", Native.ColMuted, Check(matches, () =>
                {
                    if (open != menu) return;
                    open = null;
                    menu.gameObject.SetActive(false);
                    Reflow();
                }));
                approve = Folio.Choice(row, "确认修订", accent, Check(matches, () =>
                {
                    if (pending == null || open != menu) return;
                    string choice = pending;
                    pending = null;
                    approve.interactable = false;
                    string message;
                    apply(choice, out message);
                    Folio.Toast(message);
                    refresh();
                }));
                approve.interactable = false;
            }
        }

        private static void FaithSlots(Review review, Transform parent, Religion religion,
            WanguoReligionRecord record, bool rule, bool authorized)
        {
            var box = Native.CreateNativeBox(parent, 4, 2);
            Folio.Body(box, rule ? "戒律与教规" : "核心教义", Native.ColGold).fontStyle = FontStyle.Bold;
            string[] labels = rule ? Meta.RuleSlotLabelsZh : Meta.DoctrineSlotLabelsZh;
            string[] values = record == null ? null : rule ? record.Rules : record.Doctrines;
            Func<string, string> describe = rule ? (Func<string, string>)Meta.GetRuleEffectZh : Meta.GetDoctrineEffectZh;
            int tolerance = record?.ToleranceScore ?? 0;
            int zeal = record?.ZealScore ?? 0;
            for (int i = 0; i < labels.Length; i++)
            {
                int slot = i;
                string current = values != null && i < values.Length ? values[i] : null;
                review.Slot(box, i, labels[i], current ?? "待考", describe(current), Folio.Faith,
                    authorized && current != null ? Meta.FaithOptions(rule, i) : null,
                    choice =>
                    {
                        string effect = Meta.FaithPreview(record, rule, slot, choice);
                        string hearing = CK3FaithSystem.CouncilEffect(choice);
                        return string.IsNullOrEmpty(hearing) ? effect : effect + "\n" + hearing;
                    },
                    () => Meta.CanReformReligion(religion) && record.ToleranceScore == tolerance &&
                        record.ZealScore == zeal && values[slot] == current &&
                        ReferenceEquals(values, rule ? record.Rules : record.Doctrines),
                    (string next, out string msg) => Meta.ChangeFaith(religion, rule, slot, next, out msg));
            }
        }
    }
}
