using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Interactive Native WorldBox Relationship Topology Graph (Liege / Vassals / Allies / Enemies / Claimants).
    /// Can be embedded inline inside KingdomWindow OR opened full-size as ScrollWindow ("ck3_topology").
    /// Uses authentic PrefabBannerKingdom nodes and crisp rotated uGUI edges — zero external libraries!
    /// </summary>
    public static class CK3TopologyNativeWindow
    {
        public const string WindowId = "ck3_topology";

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;
        private static long _centerKingdomId = -1L;

        private static KingdomBanner _bannerPrefab;
        private static Sprite _whiteSprite;

        // Edge semantic colors
        private static readonly Color ColEdgeDeJure = new Color(0.98f, 0.80f, 0.28f, 0.96f);   // Gold: Rightful De Jure Liege/Vassal
        private static readonly Color ColEdgeTributary = new Color(0.56f, 0.84f, 0.78f, 0.92f);// Jade: Tributary Vassal
        private static readonly Color ColEdgeAlly = new Color(0.32f, 0.84f, 0.46f, 0.92f);     // Emerald: Alliance
        private static readonly Color ColEdgeWar = new Color(0.94f, 0.28f, 0.24f, 0.96f);      // Crimson: Active War
        private static readonly Color ColEdgeClaim = new Color(0.95f, 0.58f, 0.20f, 0.88f);    // Amber: De Jure Claimant / Rival
        private static readonly Color ColEdgeNeighbor = new Color(0.52f, 0.56f, 0.62f, 0.72f); // Slate: Bordering Neighbor Realm
        private static readonly Color ColCanvasBg = new Color(0.11f, 0.12f, 0.105f, 0.96f);
        private static readonly Color ColLabelBg = new Color(0.08f, 0.085f, 0.075f, 0.90f);

        private sealed class TopoNode
        {
            public Kingdom Realm;
            public Vector2 Pos;
            public string RoleTag;
            public Color EdgeColor;
            public float EdgeThick;
            public float Scale;
            public bool IsCenter;
        }

        public static void Open(Kingdom centerK)
        {
            if (centerK == null || !centerK.isAlive()) return;
            _centerKingdomId = centerK.id;
            if (!EnsureWindow()) return;
            EnsureAssets();
            RebuildFullWindow();
            CK3DeJureNativeWindow.ShowWindowReliable(_window, WindowId);
            CK3DeJureNativeWindow.EnsureScrollHierarchyActive(_window, _contentRoot);
            if (_contentRoot != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            }
        }

        private static bool EnsureWindow()
        {
            if (_window != null && _contentRoot != null) return true;
            _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconAlliance", out _contentRoot);
            return _window != null && _contentRoot != null;
        }

        private static void EnsureAssets()
        {
            if (_bannerPrefab == null)
                _bannerPrefab = Resources.Load<KingdomBanner>("ui/PrefabBannerKingdom");
            if (_whiteSprite == null)
            {
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                Color32 w = new Color32(255, 255, 255, 255);
                tex.SetPixels32(new Color32[] { w, w, w, w });
                tex.Apply(false, false);
                _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), 1f);
            }
        }

        private static void RebuildFullWindow()
        {
            if (_window == null || _contentRoot == null || World.world == null || World.world.kingdoms == null) return;
            Kingdom k = World.world.kingdoms.get(_centerKingdomId);
            if (k == null || !k.isAlive()) return;

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);

            if (_window.titleText != null)
                _window.titleText.text = CK3InstitutionSystem.L("关系拓扑 · ", "Topology · ") + k.name;

            CK3DeJureNativeWindow.CreatePillBanner(_contentRoot,
                CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k) + " · " + CK3InstitutionSystem.GovLabel(CK3InstitutionSystem.GetInfo(k) != null ? CK3InstitutionSystem.GetInfo(k).Gov : 2),
                "iconAlliance", "iconCrown", CK3DeJureNativeWindow.ColOrange);

            BuildTopologyCanvas(_contentRoot, k, width: 196f, height: 222f, maxPerBucket: 8, onNodeClick: (clicked) =>
            {
                _centerKingdomId = clicked.id;
                SelectedMetas.selected_kingdom = clicked;
                SelectedObjects.setNanoObject(clicked);
                RebuildFullWindow();
            });

            BuildLegend(_contentRoot);

            RectTransform btnRow = CK3DeJureNativeWindow.CreateHRow(_contentRoot, 4f);
            CK3DeJureNativeWindow.CreateIconTextButton(btnRow, "iconKingdom", CK3InstitutionSystem.L("打开该国窗口", "Kingdom"), 0f, 17f, () =>
            {
                SelectedMetas.selected_kingdom = k;
                SelectedObjects.setNanoObject(k);
                ScrollWindow.showWindow("kingdom");
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateIconTextButton(btnRow, "iconKings", CK3InstitutionSystem.L("体制面板 [F6]", "Gov [F6]"), 0f, 17f, () =>
            {
                CK3GovernanceNativeWindow.Open(k, k.capital);
            }, flexibleWidth: true);

            // Structured relation list underneath for huge realms (>8 vassals/wars)
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);
            Kingdom liege = CK3TributarySystem.GetHegemon(k);
            if (liege != null)
            {
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("上级宗主", "Sovereign Liege"), "iconCrown");
                RectTransform lb = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 2);
                string dj; bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(liege, k, out dj);
                CK3DeJureNativeWindow.CreateClickableRow(lb, 0, "iconCrown", liege.name, isDj ? "法理宗主" : "朝贡宗主",
                    CK3DeJureNativeWindow.ColGold, isDj ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColMuted,
                    () => Open(liege));
            }
            if (vassals.Count > 0)
            {
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                    string.Format("{0} ({1})", CK3InstitutionSystem.L("旗下封臣", "Vassals"), vassals.Count), "iconKings");
                RectTransform vb = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 2);
                for (int i = 0; i < vassals.Count; i++)
                {
                    Kingdom vk = vassals[i];
                    string dj; bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(k, vk, out dj);
                    CK3DeJureNativeWindow.CreateClickableRow(vb, i, isDj ? "iconCrown" : "iconKingdom",
                        vk.name, string.Format("{0} ({1}城)", isDj ? "法理封臣" : "朝贡藩属", vk.countCities()),
                        CK3DeJureNativeWindow.ColCream, isDj ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColMuted,
                        () => Open(vk));
                }
            }
        }

        public static void BuildTopologyCanvas(Transform parent, Kingdom centerK, float width, float height, int maxPerBucket, Action<Kingdom> onNodeClick)
        {
            if (parent == null || centerK == null || !centerK.isAlive()) return;
            EnsureAssets();

            // Collect relational neighbors FIRST so canvas height & node center adapt tightly!
            Kingdom liege = CK3TributarySystem.GetHegemon(centerK);
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(centerK);
            List<Kingdom> allies = new List<Kingdom>(6);
            List<Kingdom> enemies = new List<Kingdom>(6);
            List<Kingdom> claimants = new List<Kingdom>(4);
            HashSet<long> used = new HashSet<long> { centerK.id };
            if (liege != null) used.Add(liege.id);

            for (int i = 0; i < vassals.Count && i < maxPerBucket; i++) used.Add(vassals[i].id);

            // Allies (same alliance, excluding liege & vassals)
            if (centerK.hasAlliance() && centerK.getAlliance() != null && centerK.getAlliance().kingdoms_list != null)
            {
                List<Kingdom> aList = centerK.getAlliance().kingdoms_list;
                for (int i = 0; i < aList.Count && allies.Count < Math.Min(4, maxPerBucket); i++)
                {
                    Kingdom ak = aList[i];
                    if (ak == null || !ak.isAlive() || used.Contains(ak.id)) continue;
                    allies.Add(ak);
                    used.Add(ak.id);
                }
            }

            // Active War Enemies
            foreach (War w in centerK.getWars())
            {
                if (w == null || !w.isAlive() || w.hasEnded() || enemies.Count >= Math.Min(4, maxPerBucket)) continue;
                Kingdom en = w.main_attacker == centerK ? w.main_defender : w.main_attacker;
                if (en != null && en.isAlive() && !used.Contains(en.id))
                {
                    enemies.Add(en);
                    used.Add(en.id);
                }
            }

            // De Jure Claimants on center's Core Kingdom / Primary Title
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(centerK);
            if (info != null && info.PrimaryTitleTier >= CK3InstitutionSystem.TierDuchy && info.PrimaryTitleIdx >= 0)
            {
                List<TitleClaimantInfo> cls = CK3InstitutionSystem.GetTitleClaimants(info.PrimaryTitleTier, info.PrimaryTitleIdx);
                for (int i = 0; i < cls.Count && claimants.Count < 2; i++)
                {
                    Kingdom ck = World.world.kingdoms != null ? World.world.kingdoms.get(cls[i].RealmId) : null;
                    if (ck != null && ck.isAlive() && !used.Contains(ck.id))
                    {
                        claimants.Add(ck);
                        used.Add(ck.id);
                    }
                }
            }

            // Bordering / Closest Neighbor Realms (so topology is ALWAYS informative even in peacetime with 0 vassals!)
            List<Kingdom> neighbors = new List<Kingdom>(4);
            if (liege == null && vassals.Count == 0 && allies.Count == 0 && enemies.Count == 0 && claimants.Count == 0)
            {
                neighbors = FindClosestNeighborRealms(centerK, used, 4);
            }
            else if (allies.Count == 0 && enemies.Count == 0 && claimants.Count == 0)
            {
                neighbors = FindClosestNeighborRealms(centerK, used, 2);
            }

            int vShow = Math.Min(vassals.Count, maxPerBucket);
            bool hasTopRow = (liege != null || claimants.Count > 0 || neighbors.Count > 0);
            bool hasBottomRow = (vassals.Count > 0 || neighbors.Count >= 3);
            float effHeight = height;
            if (!hasTopRow && height > 128f) effHeight = Math.Max(118f, height * 0.72f);

            GameObject frame = new GameObject("CK3TopologyCanvas", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            frame.transform.SetParent(parent, false);
            Image bg = frame.GetComponent<Image>();
            bg.sprite = _whiteSprite;
            bg.color = ColCanvasBg;
            Outline ol = frame.GetComponent<Outline>();
            ol.effectColor = new Color(0.45f, 0.38f, 0.22f, 0.85f);
            ol.effectDistance = new Vector2(1f, -1f);
            LayoutElement le = frame.GetComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.minHeight = effHeight;
            le.preferredHeight = effHeight;
            le.flexibleWidth = 1f;

            // Subtle inner grid crosshair rings
            AddLine(frame.transform, new Vector2(-width * 0.44f, 0f), new Vector2(width * 0.44f, 0f), new Color(1f, 1f, 1f, 0.045f), 1f);
            AddLine(frame.transform, new Vector2(0f, -effHeight * 0.42f), new Vector2(0f, effHeight * 0.42f), new Color(1f, 1f, 1f, 0.045f), 1f);

            // Layout nodes around Center (0, centerY) — lift center up when only bottom vassals exist so graph feels balanced!
            float hw = width * 0.41f;
            float hh = effHeight * 0.38f;
            float centerY = (!hasTopRow && hasBottomRow) ? (hh * 0.62f) : (vShow > 5 ? (hh * 0.16f) : 0f);
            Vector2 centerPos = new Vector2(0f, centerY);
            List<TopoNode> nodes = new List<TopoNode>(16);

            // Top: Liege
            if (liege != null)
            {
                string dj; bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(liege, centerK, out dj);
                nodes.Add(new TopoNode
                {
                    Realm = liege,
                    Pos = new Vector2(0f, hh * 0.96f),
                    RoleTag = isDj ? "法理宗主" : "宗主",
                    EdgeColor = isDj ? ColEdgeDeJure : ColEdgeTributary,
                    EdgeThick = 2.6f,
                    Scale = 0.62f
                });
            }

            // Upper corners: Claimants
            for (int i = 0; i < claimants.Count; i++)
            {
                float sx = (i == 0 ? -1f : 1f) * hw * 0.80f;
                nodes.Add(new TopoNode
                {
                    Realm = claimants[i],
                    Pos = new Vector2(sx, hh * 0.84f),
                    RoleTag = "声索",
                    EdgeColor = ColEdgeClaim,
                    EdgeThick = 1.4f,
                    Scale = 0.48f
                });
            }

            // Left: Allies
            for (int i = 0; i < allies.Count; i++)
            {
                float t = allies.Count == 1 ? 0f : Mathf.Lerp(-0.42f, 0.42f, (float)i / (allies.Count - 1));
                nodes.Add(new TopoNode
                {
                    Realm = allies[i],
                    Pos = new Vector2(-hw * 0.92f, t * hh),
                    RoleTag = "同盟",
                    EdgeColor = ColEdgeAlly,
                    EdgeThick = 1.8f,
                    Scale = 0.50f
                });
            }

            // Right: Active War Enemies
            for (int i = 0; i < enemies.Count; i++)
            {
                float t = enemies.Count == 1 ? 0f : Mathf.Lerp(-0.42f, 0.42f, (float)i / (enemies.Count - 1));
                nodes.Add(new TopoNode
                {
                    Realm = enemies[i],
                    Pos = new Vector2(hw * 0.92f, t * hh),
                    RoleTag = "交战",
                    EdgeColor = ColEdgeWar,
                    EdgeThick = 2.2f,
                    Scale = 0.52f
                });
            }

            // Bottom: Direct Vassals (clean 1 or 2-row arc so zero overlap!)
            int row1Cnt = vShow > 5 ? (vShow + 1) / 2 : vShow;
            for (int i = 0; i < vShow; i++)
            {
                bool isRow2 = (i >= row1Cnt);
                int colIdx = isRow2 ? (i - row1Cnt) : i;
                int rowTot = isRow2 ? (vShow - row1Cnt) : row1Cnt;
                float rx = rowTot == 1 ? 0f : Mathf.Lerp(-hw * 0.88f, hw * 0.88f, (float)colIdx / (rowTot - 1));
                float ry = vShow > 5 ? (isRow2 ? -hh * 0.90f : -hh * 0.44f) : -hh * 0.64f;

                Kingdom vk = vassals[i];
                string dj; bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(centerK, vk, out dj);
                nodes.Add(new TopoNode
                {
                    Realm = vk,
                    Pos = new Vector2(rx, ry),
                    RoleTag = isDj ? "法理" : "封臣",
                    EdgeColor = isDj ? ColEdgeDeJure : ColEdgeTributary,
                    EdgeThick = isDj ? 2.0f : 1.5f,
                    Scale = vShow > 5 ? 0.42f : 0.48f
                });
            }

            // Nearest/Bordering neighbors placed cleanly around outer flanks when slots are open
            for (int i = 0; i < neighbors.Count; i++)
            {
                float ang = (neighbors.Count == 1) ? 0f : (Mathf.PI * (0.18f + 0.64f * i / (neighbors.Count - 1)));
                if (neighbors.Count == 4)
                {
                    float[] xs = { -0.82f, 0.82f, -0.78f, 0.78f };
                    float[] ys = { 0.56f, 0.56f, -0.58f, -0.58f };
                    nodes.Add(new TopoNode
                    {
                        Realm = neighbors[i],
                        Pos = new Vector2(hw * xs[i], hh * ys[i]),
                        RoleTag = "邻国",
                        EdgeColor = ColEdgeNeighbor,
                        EdgeThick = 1.2f,
                        Scale = 0.50f
                    });
                }
                else
                {
                    float sx = (i % 2 == 0 ? -1f : 1f) * hw * 0.84f;
                    nodes.Add(new TopoNode
                    {
                        Realm = neighbors[i],
                        Pos = new Vector2(sx, hh * (0.58f - 0.16f * (i / 2))),
                        RoleTag = "邻国",
                        EdgeColor = ColEdgeNeighbor,
                        EdgeThick = 1.2f,
                        Scale = 0.48f
                    });
                }
            }

            // 1. Draw edges BEHIND all nodes (anchored cleanly at centerPos!)
            for (int i = 0; i < nodes.Count; i++)
            {
                AddLine(frame.transform, centerPos, nodes[i].Pos, nodes[i].EdgeColor, nodes[i].EdgeThick);
            }

            // 2. Draw outer satellite nodes
            for (int i = 0; i < nodes.Count; i++)
            {
                CreateTopologyNode(frame.transform, nodes[i], onNodeClick);
            }

            // 3. Draw Center Hub Node LAST (always crisp on top!)
            CreateTopologyNode(frame.transform, new TopoNode
            {
                Realm = centerK,
                Pos = centerPos,
                RoleTag = CK3InstitutionSystem.TierLabel(info != null ? info.Tier : 1),
                EdgeColor = ColEdgeDeJure,
                Scale = 0.72f,
                IsCenter = true
            }, onNodeClick);

            // Empty hint if completely isolated
            if (nodes.Count == 0)
            {
                Text emptyTxt = CK3DeJureNativeWindow.CreateText(frame.transform,
                    CK3InstitutionSystem.L("暂无宗主/封臣/同盟/交战关系", "No active diplomatic links"),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.LowerCenter);
                RectTransform ert = emptyTxt.GetComponent<RectTransform>();
                ert.anchorMin = new Vector2(0.5f, 0f);
                ert.anchorMax = new Vector2(0.5f, 0f);
                ert.pivot = new Vector2(0.5f, 0f);
                ert.anchoredPosition = new Vector2(0f, 6f);
                ert.sizeDelta = new Vector2(width - 12f, 16f);
            }
        }

        public static void BuildLegend(Transform parent)
        {
            RectTransform row = CK3DeJureNativeWindow.CreateHRow(parent, 2f);
            row.gameObject.AddComponent<LayoutElement>().minHeight = 12f;
            AddLegendDot(row, ColEdgeDeJure, "法理");
            AddLegendDot(row, ColEdgeTributary, "朝贡");
            AddLegendDot(row, ColEdgeAlly, "同盟");
            AddLegendDot(row, ColEdgeWar, "交战");
            AddLegendDot(row, ColEdgeClaim, "声索");
            AddLegendDot(row, ColEdgeNeighbor, "邻国");
        }

        private static void AddLegendDot(Transform parent, Color c, string txt)
        {
            GameObject dot = new GameObject("Dot", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            dot.transform.SetParent(parent, false);
            Image img = dot.GetComponent<Image>(); img.sprite = _whiteSprite; img.color = c;
            LayoutElement le = dot.GetComponent<LayoutElement>(); le.minWidth = 5f; le.preferredWidth = 5f; le.minHeight = 5f; le.preferredHeight = 5f;
            Text t = CK3DeJureNativeWindow.CreateText(parent, txt, 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        private static List<Kingdom> FindClosestNeighborRealms(Kingdom centerK, HashSet<long> used, int maxCount)
        {
            List<Kingdom> res = new List<Kingdom>(maxCount);
            if (centerK == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return res;
            Vector2 myPos = centerK.capital != null ? centerK.capital.city_center : Vector2.zero;
            List<KeyValuePair<float, Kingdom>> cands = new List<KeyValuePair<float, Kingdom>>(16);
            List<Kingdom> all = World.world.kingdoms.list;
            for (int i = 0; i < all.Count; i++)
            {
                Kingdom ok = all[i];
                if (ok == null || !ok.isAlive() || !ok.isCiv() || ok.wild || used.Contains(ok.id)) continue;
                Vector2 op = ok.capital != null ? ok.capital.city_center : Vector2.zero;
                cands.Add(new KeyValuePair<float, Kingdom>((op - myPos).sqrMagnitude, ok));
            }
            cands.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < cands.Count && res.Count < maxCount; i++)
            {
                res.Add(cands[i].Value);
                used.Add(cands[i].Value.id);
            }
            return res;
        }

        private static void AddLine(Transform parent, Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 1f) return;

            GameObject go = new GameObject("Edge", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = color;
            img.raycastTarget = false;

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = (a + b) * 0.5f;
            rt.sizeDelta = new Vector2(len, thickness);
            float ang = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            rt.localRotation = Quaternion.Euler(0f, 0f, ang);
        }

        private static void CreateTopologyNode(Transform parent, TopoNode node, Action<Kingdom> onClick)
        {
            if (node.Realm == null || !node.Realm.isAlive()) return;
            float boxSz = 38f * node.Scale + (node.IsCenter ? 8f : 0f);

            GameObject holder = new GameObject("Node_" + node.Realm.id, typeof(RectTransform), typeof(Image), typeof(Button));
            holder.transform.SetParent(parent, false);
            RectTransform hrt = holder.GetComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0.5f);
            hrt.anchorMax = new Vector2(0.5f, 0.5f);
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = node.Pos;
            hrt.sizeDelta = new Vector2(boxSz, boxSz);

            Image ring = holder.GetComponent<Image>();
            ring.sprite = _whiteSprite;
            ring.color = node.IsCenter ? ColEdgeDeJure : node.EdgeColor;

            Button btn = holder.GetComponent<Button>();
            btn.targetGraphic = ring;
            Kingdom targetK = node.Realm;
            btn.onClick.AddListener(() =>
            {
                if (onClick != null) onClick(targetK);
            });

            // Inner dark fill
            GameObject inner = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            inner.transform.SetParent(holder.transform, false);
            RectTransform irt = inner.GetComponent<RectTransform>();
            irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(1.5f, 1.5f); irt.offsetMax = new Vector2(-1.5f, -1.5f);
            Image iImg = inner.GetComponent<Image>();
            iImg.sprite = _whiteSprite; iImg.color = ColCanvasBg; iImg.raycastTarget = false;

            // Real WorldBox KingdomBanner inside node!
            if (_bannerPrefab != null)
            {
                try
                {
                    KingdomBanner b = UnityEngine.Object.Instantiate(_bannerPrefab, holder.transform, false);
                    RectTransform brt = b.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.5f, 0.5f);
                    brt.anchorMax = new Vector2(0.5f, 0.5f);
                    brt.pivot = new Vector2(0.5f, 0.5f);
                    brt.anchoredPosition = Vector2.zero;
                    brt.localScale = Vector3.one * (node.Scale * 0.85f);
                    b.load(targetK);
                    // Disable child raycast so parent Button cleanly handles node click!
                    Graphic[] gs = b.GetComponentsInChildren<Graphic>(true);
                    for (int g = 0; g < gs.Length; g++) gs[g].raycastTarget = false;
                }
                catch { }
            }

            // Compact name label pill underneath node (full crisp name, never clipping "德意志帝"!)
            string shortNm = targetK.name.Length > 6 ? targetK.name.Substring(0, 6) : targetK.name;
            string capTxt = node.IsCenter ? shortNm : (shortNm + "·" + node.RoleTag);
            GameObject pill = new GameObject("Lbl", typeof(RectTransform), typeof(Image));
            pill.transform.SetParent(holder.transform, false);
            Image pImg = pill.GetComponent<Image>();
            pImg.sprite = _whiteSprite; pImg.color = ColLabelBg; pImg.raycastTarget = false;
            RectTransform prt = pill.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 0f);
            prt.anchorMax = new Vector2(0.5f, 0f);
            prt.pivot = new Vector2(0.5f, 1f);
            prt.anchoredPosition = new Vector2(0f, -1f);
            prt.sizeDelta = new Vector2(node.IsCenter ? 56f : 52f, 11f);

            Text txt = CK3DeJureNativeWindow.CreateText(pill.transform, capTxt, 5, node.IsCenter ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleCenter);
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 4;
            txt.resizeTextMaxSize = 6;
            RectTransform trt = txt.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
        }
    }
}
