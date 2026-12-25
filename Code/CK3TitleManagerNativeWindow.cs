using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Dedicated Native WorldBox Stone-Framed Title Management Window ("ck3_titles").
    /// Centralizes ALL CK3 Title creation, usurpation, destruction, Primary Title switching,
    /// County fallback binding, and live Kingdom-Name synchronization in ONE clean place!
    /// </summary>
    public static class CK3TitleManagerNativeWindow
    {
        public const string WindowId = "ck3_titles";

        private static ScrollWindow _window = null;
        private static RectTransform _contentRoot = null;
        private static long _kingdomId = -1L;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        public static void Open(Kingdom k)
        {
            if (k == null || !k.isAlive())
            {
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("暂无有效王国可管理头衔。", "No valid kingdom."));
                return;
            }
            _kingdomId = k.id;
            if (_window == null || _contentRoot == null)
            {
                _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconCrown", out _contentRoot);
                if (_window == null || _contentRoot == null) return;
            }
            RebuildContent(true);
            CK3DeJureNativeWindow.ShowWindowReliable(_window, WindowId);
            CK3DeJureNativeWindow.EnsureScrollHierarchyActive(_window, _contentRoot);
        }

        public static void Close()
        {
            if (_window != null && ScrollWindow.isCurrentWindow(WindowId))
                _window.clickHide();
        }

        private static void RebuildContent(bool resetScroll)
        {
            if (_contentRoot == null || World.world == null || World.world.kingdoms == null) return;
            Kingdom k = World.world.kingdoms.get(_kingdomId);
            if (k == null || !k.isAlive()) { Close(); return; }

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (_window != null && _window.titleText != null)
                _window.titleText.text = CK3InstitutionSystem.L("头衔总管 · ", "Titles · ") + k.name;

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);

            // =================================================================
            // 1. Header: Active Realm + Map Picker + Name Sync
            // =================================================================
            RectTransform hdr = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 5, 3);
            string priDisp = CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k);
            bool nameSynced = string.Equals(k.name, priDisp, StringComparison.Ordinal);

            CK3DeJureNativeWindow.CreatePillBanner(hdr,
                string.Format("{0}  [{1}]", priDisp, nameSynced ? "已与国名同步" : "国名待同步"),
                "iconCrown", "iconKingdomList",
                nameSynced ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColAmber);

            CK3DeJureNativeWindow.CreateStatRow(hdr, 0,
                CK3InstitutionSystem.L("当前国名 / 头衔", "Realm / Primary"),
                string.Format("{0} → {1}", k.name, priDisp),
                nameSynced ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColOrange, "iconKings");

            RectTransform hBtns = CK3DeJureNativeWindow.CreateHRow(hdr, 3f);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("🎯 地图选国", "Pick Realm"), 0f, 17f, () =>
            {
                Kingdom prev = k;
                CK3MapPickerSystem.BeginPickKingdom(
                    CK3InstitutionSystem.L("选择要管理头衔的王国", "Pick Realm for Titles"),
                    (picked) => Open(picked),
                    () => Open(prev));
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("🔄 同步国名至主头衔", "Sync Name"), 0f, 17f, () =>
            {
                string sm;
                CK3InstitutionSystem.ForceSyncRealmNameToPrimary(k, out sm);
                Toast(sm);
                RebuildContent(false);
            }, flexibleWidth: true);

            // =================================================================
            // 2. Held Titles (All 6 Tiers: Hegemony -> Empire -> Kingdom -> Duchy -> Marquessate -> County)
            // =================================================================
            int[] tiers = {
                CK3InstitutionSystem.TierHegemony,
                CK3InstitutionSystem.TierEmpire,
                CK3InstitutionSystem.TierKingdom,
                CK3InstitutionSystem.TierDuchy,
                CK3InstitutionSystem.TierMarquessate,
                CK3InstitutionSystem.TierCounty
            };

            List<int[]> held = new List<int[]>(16);
            List<int[]> creatable = new List<int[]>(16);

            for (int ti = 0; ti < tiers.Length; ti++)
            {
                int tr = tiers[ti];
                int cnt = CK3InstitutionSystem.GetDeJureTitleCount(tr);
                for (int idx = 0; idx < cnt; idx++)
                {
                    DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(tr, idx);
                    if (t == null || !t.Named || t.Destroyed) continue;

                    if (t.HolderId == k.id)
                    {
                        held.Add(new[] { tr, idx });
                    }
                    else
                    {
                        int hu, tu;
                        int pct = CK3InstitutionSystem.GetKingdomControlInTitle(k.id, tr, idx, out hu, out tu);
                        if (pct >= 25)
                        {
                            bool cC, cU, cP, cD; int mp, ml, nl, rm, lm; string st;
                            CK3InstitutionSystem.EvaluateTitleAction(k, tr, idx, out cC, out cU, out cP, out cD, out mp, out ml, out nl, out rm, out lm, out st);
                            if (cC || cU || mp >= 35) creatable.Add(new[] { tr, idx, pct, cC ? 1 : 0, cU ? 1 : 0 });
                        }
                    }
                }
            }

            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("已持有头衔 (设为主头衔即同步国名)", "Held Titles"), held.Count),
                "iconCrown");
            RectTransform heldBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            if (held.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(heldBox,
                    CK3InstitutionSystem.L("暂未正式持有公国/侯国头衔，可在下方直接创立或绑定首都伯国。", "No formally held titles yet."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }
            else
            {
                for (int i = 0; i < held.Count && i < 24; i++)
                {
                    int tr = held[i][0];
                    int idx = held[i][1];
                    DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(tr, idx);
                    if (t == null) continue;
                    bool isPri = CK3InstitutionSystem.IsPrimaryTitle(k, tr, idx);

                    RectTransform row = CK3DeJureNativeWindow.CreateHRow(heldBox, 2f);
                    CK3DeJureNativeWindow.CreateText(row,
                        string.Format("{0}[{1}] {2}", isPri ? "★ " : "", CK3InstitutionSystem.TierLabel(tr), t.Display),
                        6, isPri ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                    if (!isPri)
                    {
                        CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("设主头衔", "Primary"), 44f, 15f, () =>
                        {
                            string msg;
                            CK3InstitutionSystem.SetPrimaryTitle(k, tr, idx, out msg);
                            Toast(msg);
                            RebuildContent(false);
                        });
                    }
                    CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("详情", "View"), 28f, 15f, () =>
                    {
                        CK3DeJureNativeWindow.Open(tr, idx, k);
                    });
                    if (!isPri && tr >= CK3InstitutionSystem.TierMarquessate)
                    {
                        CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("毁", "Del"), 22f, 15f, () =>
                        {
                            string msg;
                            CK3InstitutionSystem.DestroyDeJureTitle(k, tr, idx, out msg);
                            Toast(msg);
                            RebuildContent(false);
                        });
                    }
                }
            }

            // =================================================================
            // 3. Creatable / Usurpable Titles (All 5 Tiers!)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("可创立 / 可篡夺头衔", "Creatable / Usurpable"), creatable.Count),
                "iconKingdomList");
            RectTransform crBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            if (creatable.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(crBox,
                    CK3InstitutionSystem.L("暂无可创立或篡夺的新头衔（公国需实控≥40%，王/帝/霸≥50%）。", "No creatable or usurpable titles right now."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }
            else
            {
                for (int i = 0; i < creatable.Count && i < 18; i++)
                {
                    int tr = creatable[i][0];
                    int idx = creatable[i][1];
                    int pct = creatable[i][2];
                    bool canCreate = creatable[i][3] == 1;
                    bool canUsurp = creatable[i][4] == 1;
                    DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(tr, idx);
                    if (t == null) continue;

                    string extraTag = (tr == CK3InstitutionSystem.TierMarquessate && t.TotalChildCount > 0)
                        ? (t.IsEmergentReady
                            ? string.Format(" · 已确立({0}/{1}县)", t.BuiltChildCount, t.TotalChildCount)
                            : string.Format(" · 筹建({0}/{1}县)", t.BuiltChildCount, t.TotalChildCount))
                        : string.Empty;
                    RectTransform row = CK3DeJureNativeWindow.CreateHRow(crBox, 2f);
                    CK3DeJureNativeWindow.CreateText(row,
                        string.Format("[{0}] {1} ({2}%{3})", CK3InstitutionSystem.TierLabel(tr), t.Display, pct, extraTag),
                        6, (canCreate || canUsurp) ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                    if (canCreate)
                    {
                        CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("创立+主", "Create+P"), 46f, 15f, () =>
                        {
                            string m1, m2;
                            if (CK3InstitutionSystem.CreateDeJureTitle(k, tr, idx, out m1))
                            {
                                CK3InstitutionSystem.SetPrimaryTitle(k, tr, idx, out m2);
                                Toast(m1 + "（已自动同步国名！）");
                            }
                            else Toast(m1);
                            RebuildContent(false);
                        });
                    }
                    else if (canUsurp)
                    {
                        CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("篡夺+主", "Usurp+P"), 46f, 15f, () =>
                        {
                            string m1, m2;
                            if (CK3InstitutionSystem.UsurpDeJureTitle(k, tr, idx, out m1))
                            {
                                CK3InstitutionSystem.SetPrimaryTitle(k, tr, idx, out m2);
                                Toast(m1 + "（已自动同步国名！）");
                            }
                            else Toast(m1);
                            RebuildContent(false);
                        });
                    }
                    CK3DeJureNativeWindow.CreateButton(row, CK3InstitutionSystem.L("详情", "View"), 28f, 15f, () =>
                    {
                        CK3DeJureNativeWindow.Open(tr, idx, k);
                    });
                }
            }

            // =================================================================
            // 4. Capital & Direct De Jure Counties (guarantees 1-city realms ALWAYS bind to their true County!)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                CK3InstitutionSystem.L("直辖城邑对应法理伯国", "Direct De Jure Counties"), "iconCity");
            RectTransform ctyBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 2);

            HashSet<int> seenCounty = new HashSet<int>();
            if (k.cities != null)
            {
                for (int ci = 0; ci < k.cities.Count && seenCounty.Count < 12; ci++)
                {
                    City c = k.cities[ci];
                    if (c == null || !c.isAlive() || c.zones == null || c.zones.Count == 0) continue;
                    int cIdx = CK3InstitutionSystem.CountyIndexOfZone(c.zones[0]);
                    if (cIdx < 0 || !seenCounty.Add(cIdx)) continue;
                    DeJureTitle ct = CK3InstitutionSystem.GetDeJureCounty(cIdx);
                    if (ct == null || !ct.Named) continue;
                    bool isPri = CK3InstitutionSystem.IsPrimaryTitle(k, CK3InstitutionSystem.TierCounty, cIdx);
                    bool isCap = c == k.capital;

                    RectTransform crow = CK3DeJureNativeWindow.CreateHRow(ctyBox, 2f);
                    CK3DeJureNativeWindow.CreateText(crow,
                        string.Format("{0}{1} ({2})", isCap ? "★" : "•", ct.Display, c.name),
                        6, isPri ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (!isPri)
                    {
                        CK3DeJureNativeWindow.CreateButton(crow, CK3InstitutionSystem.L("设主+同步", "Set+Sync"), 48f, 15f, () =>
                        {
                            ct.HolderId = k.id;
                            ct.HolderName = ct.Display;
                            string msg;
                            CK3InstitutionSystem.SetPrimaryTitle(k, CK3InstitutionSystem.TierCounty, cIdx, out msg);
                            Toast(msg);
                            RebuildContent(false);
                        });
                    }
                    CK3DeJureNativeWindow.CreateButton(crow, CK3InstitutionSystem.L("改名", "Edit"), 28f, 15f, () =>
                    {
                        CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierCounty, cIdx, k);
                    });
                }
            }

            if (resetScroll && _window != null)
            {
                ScrollRect sr = _window.GetComponentInChildren<ScrollRect>(true);
                if (sr != null) sr.verticalNormalizedPosition = 1f;
            }
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
        }

        private static void Toast(string msg)
        {
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                TabletopControlUI.Instance.ShowToast(msg);
        }
    }
}
