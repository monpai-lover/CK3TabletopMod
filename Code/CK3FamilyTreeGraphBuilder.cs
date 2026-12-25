using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// 1:1 《萬國沙盤》 genTree 2D Visual Family Tree Graph Component.
    /// - Post-order leaf-slot tree layout (leaves occupy slot++, parents centered over children, 0.4 gap between root branches).
    /// - Crisp orthogonal gold/bronze Image connector lines (parent bottom -> mid bar -> sibling horizontal bar -> child top).
    /// - Authentic WorldBox pixel Actor portrait cards (live color + click-to-jump-to-Actor / dead grayscale + 「殁」 badge).
    /// - True 2D drag-pan (on canvas OR directly on any node card, >6px suppresses click) + cursor-centered wheel zoom (35%..220%)
    ///   that fully consumes wheel events so outer ScrollWindow never scrolls accidentally.
    /// - Top-pinned layout (offY = -8f) so Screen 1 immediately reveals Generation 1 cards with zero wasted top gap.
    /// </summary>
    public static class CK3FamilyTreeGraphBuilder
    {
        private const int MaxGraphNodes = 140;
        private const float MinZoom = 0.35f;
        private const float MaxZoom = 2.20f;
        private const float TopPinOffset = -8f;
        private const float DragThresholdPx = 6f;

        private static readonly Color ColViewportBg = new Color(0.055f, 0.088f, 0.095f, 0.98f);
        private static readonly Color ColViewportBorder = new Color(0.54f, 0.44f, 0.25f, 0.90f);
        private static readonly Color ColLineGold = new Color(0.83f, 0.70f, 0.42f, 0.92f);
        private static readonly Color ColLineBronze = new Color(0.55f, 0.48f, 0.35f, 0.78f);

        private static readonly Color ColCardRoyalBorder = new Color(0.95f, 0.81f, 0.42f, 1.0f);
        private static readonly Color ColCardRoyalBg = new Color(0.115f, 0.175f, 0.155f, 0.98f);
        private static readonly Color ColCardMonarchDeadBorder = new Color(0.77f, 0.55f, 0.27f, 0.96f);
        private static readonly Color ColCardMonarchDeadBg = new Color(0.115f, 0.115f, 0.105f, 0.98f);
        private static readonly Color ColCardAliveBorder = new Color(0.45f, 0.67f, 0.58f, 0.96f);
        private static readonly Color ColCardAliveBg = new Color(0.082f, 0.135f, 0.145f, 0.98f);
        private static readonly Color ColCardDeadBorder = new Color(0.35f, 0.38f, 0.40f, 0.92f);
        private static readonly Color ColCardDeadBg = new Color(0.088f, 0.098f, 0.105f, 0.98f);

        private static readonly Color ColPortraitInnerAlive = new Color(0.07f, 0.115f, 0.125f, 1.0f);
        private static readonly Color ColPortraitInnerDead = new Color(0.075f, 0.082f, 0.088f, 1.0f);
        private static readonly Color ColDeadBadgeBg = new Color(0.56f, 0.21f, 0.17f, 0.96f);

        private static readonly Color ColNameFemale = new Color(0.90f, 0.64f, 0.77f, 1.0f);
        private static readonly Color ColNameKing = new Color(0.95f, 0.83f, 0.49f, 1.0f);
        private static readonly Color ColNameAlive = new Color(0.94f, 0.90f, 0.82f, 1.0f);
        private static readonly Color ColNameDead = new Color(0.67f, 0.70f, 0.72f, 1.0f);
        private static readonly Color ColSubGold = new Color(0.84f, 0.71f, 0.42f, 1.0f);
        private static readonly Color ColSubMuted = new Color(0.66f, 0.69f, 0.65f, 1.0f);
        private static readonly Color ColSpouseTag = new Color(0.84f, 0.62f, 0.72f, 1.0f);

        // 古籍宣纸谱系色板（仅 paperBookStyle == true 时启用，完全不影响暗底石框树图）
        private static readonly Color ColPaperCanvasBg = new Color(0xEB / 255f, 0xDF / 255f, 0xC3 / 255f, 1.0f);         // #EBDFC3
        private static readonly Color ColPaperLineUmber = new Color(0x6D / 255f, 0x51 / 255f, 0x32 / 255f, 0.92f);        // #6D5132
        private static readonly Color ColPaperLineRoyal = new Color(0x98 / 255f, 0x2A / 255f, 0x1E / 255f, 0.96f);        // #982A1E
        private static readonly Color ColPaperCardBg = new Color(0xF5 / 255f, 0xEC / 255f, 0xD7 / 255f, 1.0f);            // #F5ECD7
        private static readonly Color ColPaperCardDeadBg = new Color(0xDD / 255f, 0xD0 / 255f, 0xB6 / 255f, 1.0f);        // #DDD0B6
        private static readonly Color ColPaperCardMonarchDeadBg = new Color(0xE6 / 255f, 0xDA / 255f, 0xBE / 255f, 1.0f); // #E6DABE
        private static readonly Color ColPaperPortraitAlive = new Color(0xEE / 255f, 0xE2 / 255f, 0xC8 / 255f, 1.0f);
        private static readonly Color ColPaperPortraitDead = new Color(0xD2 / 255f, 0xC4 / 255f, 0xA8 / 255f, 1.0f);
        private static readonly Color ColPaperNameKing = new Color(0x8A / 255f, 0x28 / 255f, 0x1D / 255f, 1.0f);          // #8A281D
        private static readonly Color ColPaperNameFemale = new Color(0x8A / 255f, 0x35 / 255f, 0x55 / 255f, 1.0f);        // #8A3555
        private static readonly Color ColPaperNameDead = new Color(0x52 / 255f, 0x44 / 255f, 0x36 / 255f, 1.0f);

        private sealed class TreeNode
        {
            public DynastyMemberRecord Rec;
            public Actor LiveActor;
            public bool IsAlive;
            public bool IsCurrentRoyalOrHead;
            public bool IsHistoricalMonarch;
            public int Depth;
            public float Slot;
            public float CardX;
            public float CardY; // negative downward from top-left origin
            public readonly List<TreeNode> Children = new List<TreeNode>(4);
        }

        private sealed class FamilyTreeViewportController : MonoBehaviour
        {
            public DynastyHouseRecord House;
            public List<DynastyMemberRecord> AllMembers;
            public bool NativeStoneStyle;
            public bool PaperBookStyle;
            public bool TrunkOnly;
            public float ViewportW;
            public float ViewportH;
            public float Zoom = 1.0f;
            public float UnscaledGraphW = 300f;
            public float UnscaledGraphH = 200f;
            public Vector2 PanPos = new Vector2(0f, TopPinOffset); // ScaleLayer anchoredPosition in ViewportRt (pivot 0,1)
            public Vector2 FocusTargetPos = Vector2.zero;          // positive-down (x, y) in unscaled graph coords
            public bool HasFocusTarget;

            // Drag-click discrimination
            public bool IsDragging;
            public int SuppressClickUntilFrame = -1;

            public RectTransform ViewportRt;
            public RectTransform ScaleLayer;
            public RectTransform LinesLayer;
            public RectTransform NodesLayer;
            public Text ZoomLabel;
            public Text ModeToggleLabel;
            public Action<Actor> OnJumpLiveActor;
            public Action OnRequestRebuild;

            public bool ShouldSuppressClick()
            {
                return IsDragging || Time.frameCount <= SuppressClickUntilFrame;
            }

            public float EffectiveViewportW()
            {
                if (ViewportRt != null && ViewportRt.rect.width > 40f) return ViewportRt.rect.width;
                return Mathf.Max(80f, ViewportW - 3f);
            }

            public float EffectiveViewportH()
            {
                if (ViewportRt != null && ViewportRt.rect.height > 40f) return ViewportRt.rect.height;
                return Mathf.Max(80f, ViewportH - 3f);
            }

            public void PanByLocalDelta(Vector2 localDelta)
            {
                PanPos.x += localDelta.x;
                PanPos.y += localDelta.y;
                ApplyPanAndZoom();
            }

            public void ZoomAtCursor(float wheelY, Vector2 screenPos, Camera eventCam)
            {
                if (Mathf.Abs(wheelY) < 0.01f) return;
                float factor = wheelY > 0f ? 1.14f : (1f / 1.14f);
                float nextZoom = Mathf.Clamp(Zoom * factor, MinZoom, MaxZoom);
                if (Mathf.Abs(nextZoom - Zoom) < 0.0005f) return;

                Vector2 cursorLocal;
                float vpW = EffectiveViewportW();
                float vpH = EffectiveViewportH();
                if (ViewportRt != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(ViewportRt, screenPos, eventCam, out cursorLocal))
                {
                    // ViewportRt pivot is (0, 1): local.x in [0..vpW], local.y in [-vpH..0]
                    float oldZoom = Mathf.Max(0.05f, Zoom);
                    float ux = (cursorLocal.x - PanPos.x) / oldZoom;
                    float uy = (cursorLocal.y - PanPos.y) / oldZoom; // negative downward
                    Zoom = nextZoom;
                    PanPos.x = cursorLocal.x - ux * Zoom;
                    PanPos.y = cursorLocal.y - uy * Zoom;
                }
                else
                {
                    ZoomAroundCenter(nextZoom, vpW, vpH);
                }
                ApplyPanAndZoom();
            }

            public void ToggleTrunkMode()
            {
                TrunkOnly = !TrunkOnly;
                RebuildGraphInPlace(autoFitOrFocus: true);
                if (OnRequestRebuild != null) OnRequestRebuild();
            }

            public void StepZoom(float delta)
            {
                float nextZoom = Mathf.Clamp(Zoom + delta, MinZoom, MaxZoom);
                ZoomAroundCenter(nextZoom, EffectiveViewportW(), EffectiveViewportH());
                ApplyPanAndZoom();
            }

            public void ResetZoom100()
            {
                ZoomAroundCenter(1.0f, EffectiveViewportW(), EffectiveViewportH());
                ApplyPanAndZoom();
            }

            public void FitAll()
            {
                float availW = Mathf.Max(80f, EffectiveViewportW() - 12f);
                float availH = Mathf.Max(80f, EffectiveViewportH() - 16f);
                float zx = availW / Mathf.Max(1f, UnscaledGraphW);
                float zy = availH / Mathf.Max(1f, UnscaledGraphH);
                Zoom = Mathf.Clamp(Mathf.Min(zx, zy), MinZoom, 1.15f);
                float vpW = EffectiveViewportW();
                PanPos.x = (vpW - UnscaledGraphW * Zoom) * 0.5f;
                PanPos.y = TopPinOffset;
                ApplyPanAndZoom();
            }

            public void FocusMonarchOrHead()
            {
                if (!HasFocusTarget) return;
                if (Zoom < 0.78f) Zoom = 0.95f;
                CenterOnUnscaledPoint(FocusTargetPos.x, FocusTargetPos.y);
            }

            private void ZoomAroundCenter(float nextZoom, float vpW, float vpH)
            {
                float oldZoom = Mathf.Max(0.05f, Zoom);
                float cx = vpW * 0.5f;
                float cy = -vpH * 0.5f;
                float ux = (cx - PanPos.x) / oldZoom;
                float uy = (cy - PanPos.y) / oldZoom;
                Zoom = nextZoom;
                PanPos.x = cx - ux * Zoom;
                PanPos.y = cy - uy * Zoom;
            }

            public void CenterOnUnscaledPoint(float ux, float uy)
            {
                float vpW = EffectiveViewportW();
                float vpH = EffectiveViewportH();
                PanPos.x = vpW * 0.5f - ux * Zoom;
                // uy is positive-down; in pivot (0,1) coords point is at -uy * Zoom
                PanPos.y = uy * Zoom - vpH * 0.5f;
                ApplyPanAndZoom();
            }

            public void ApplyPanAndZoom()
            {
                float vpW = EffectiveViewportW();
                float vpH = EffectiveViewportH();
                float scaledW = UnscaledGraphW * Zoom;
                float scaledH = UnscaledGraphH * Zoom;

                // Horizontal clamping: centered when narrower than viewport; generous 24px cushion when wider
                if (scaledW <= vpW - 8f)
                {
                    PanPos.x = (vpW - scaledW) * 0.5f;
                }
                else
                {
                    float minX = vpW - scaledW - 16f;
                    float maxX = 16f;
                    PanPos.x = Mathf.Clamp(PanPos.x, minX, maxX);
                }

                // Vertical clamping: ALWAYS top-pinned at -8f when shorter than viewport (zero wasted top gap!)
                if (scaledH <= vpH - 12f)
                {
                    PanPos.y = TopPinOffset;
                }
                else
                {
                    float minY = TopPinOffset;
                    float maxY = (scaledH - vpH) + 16f;
                    PanPos.y = Mathf.Clamp(PanPos.y, minY, maxY);
                }

                if (ScaleLayer != null)
                {
                    ScaleLayer.localScale = new Vector3(Zoom, Zoom, 1f);
                    ScaleLayer.anchoredPosition = PanPos;
                }
                if (ZoomLabel != null)
                {
                    ZoomLabel.text = string.Format("{0}%", Mathf.RoundToInt(Zoom * 100f));
                }
            }

            public void RebuildGraphInPlace(bool autoFitOrFocus)
            {
                ClearImmediate(LinesLayer);
                ClearImmediate(NodesLayer);

                if (ModeToggleLabel != null)
                {
                    ModeToggleLabel.text = TrunkOnly
                        ? string.Format("主干 ⇄ 全族({0})", AllMembers.Count)
                        : string.Format("全族({0}) ⇄ 主干", AllMembers.Count);
                }

                List<DynastyMemberRecord> filtered = FilterMembers(House, AllMembers, TrunkOnly);

                if (filtered.Count == 0)
                {
                    UnscaledGraphW = EffectiveViewportW() - 8f;
                    UnscaledGraphH = 120f;
                    HasFocusTarget = false;
                    ApplyPanAndZoom();
                    return;
                }

                float cardW = NativeStoneStyle ? 76f : 90f;
                float cardH = NativeStoneStyle ? 92f : 106f;
                float gapX = NativeStoneStyle ? 10f : 12f;
                float gapY = NativeStoneStyle ? 24f : 26f;
                float padX = NativeStoneStyle ? 16f : 22f;
                float padY = NativeStoneStyle ? 6f : 10f;
                float lineThick = NativeStoneStyle ? 1.5f : 1.8f;

                List<TreeNode> roots;
                List<TreeNode> flatNodes;
                float totalSlots;
                int maxDepth;
                BuildAndPlaceTree(House, filtered, out roots, out flatNodes, out totalSlots, out maxDepth);

                float rawW = padX * 2f + Mathf.Max(1f, totalSlots) * (cardW + gapX) - gapX;
                float rawH = padY * 2f + (maxDepth + 1) * (cardH + gapY) - gapY;
                UnscaledGraphW = Mathf.Max(100f, rawW);
                UnscaledGraphH = Mathf.Max(cardH + padY * 2f, rawH);

                TreeNode focusNode = null;
                int focusPriority = -1;

                for (int i = 0; i < flatNodes.Count; i++)
                {
                    TreeNode n = flatNodes[i];
                    n.CardX = padX + n.Slot * (cardW + gapX);
                    n.CardY = -(padY + n.Depth * (cardH + gapY));

                    int prio = 0;
                    if (n.IsAlive && n.LiveActor != null && n.LiveActor.isKing()) prio = 5;
                    else if (n.IsAlive && House != null && n.Rec.ActorId == House.HeadActorId) prio = 4;
                    else if (n.IsAlive) prio = 3;
                    else if (n.IsHistoricalMonarch) prio = 2;
                    else if (House != null && n.Rec.ActorId == House.FounderActorId) prio = 1;
                    if (prio > focusPriority)
                    {
                        focusPriority = prio;
                        focusNode = n;
                    }
                }

                // 1. Draw orthogonal connectors on LinesLayer
                Sprite whiteSp = GetWhiteSprite(NativeStoneStyle);
                for (int i = 0; i < flatNodes.Count; i++)
                {
                    TreeNode p = flatNodes[i];
                    if (p.Children.Count == 0) continue;

                    float px = p.CardX + cardW * 0.5f;
                    float py = p.CardY - cardH; // bottom center of parent (negative)
                    float my = py - gapY * 0.5f;

                    float minCx = px;
                    float maxCx = px;
                    bool highlightBranch = p.IsCurrentRoyalOrHead || p.IsHistoricalMonarch || p.IsAlive;
                    for (int c = 0; c < p.Children.Count; c++)
                    {
                        TreeNode ch = p.Children[c];
                        float cx = ch.CardX + cardW * 0.5f;
                        if (cx < minCx) minCx = cx;
                        if (cx > maxCx) maxCx = cx;
                        if (ch.IsCurrentRoyalOrHead || ch.IsHistoricalMonarch || ch.IsAlive) highlightBranch = true;
                    }
                    Color lineCol = PaperBookStyle
                        ? (highlightBranch ? ColPaperLineRoyal : ColPaperLineUmber)
                        : (highlightBranch ? ColLineGold : ColLineBronze);

                    // Vertical stem from parent bottom to mid-bar
                    DrawLineSegment(LinesLayer, whiteSp, px - lineThick * 0.5f, py, lineThick, gapY * 0.5f + lineThick * 0.5f, lineCol);
                    // Horizontal sibling bar
                    if (maxCx - minCx > 0.5f)
                    {
                        DrawLineSegment(LinesLayer, whiteSp, minCx - lineThick * 0.5f, my + lineThick * 0.5f, (maxCx - minCx) + lineThick, lineThick, lineCol);
                    }
                    // Vertical drops down to each child top
                    for (int c = 0; c < p.Children.Count; c++)
                    {
                        TreeNode ch = p.Children[c];
                        float cx = ch.CardX + cardW * 0.5f;
                        bool chHi = ch.IsCurrentRoyalOrHead || ch.IsHistoricalMonarch || ch.IsAlive;
                        Color cCol = chHi ? (PaperBookStyle ? ColPaperLineRoyal : ColLineGold) : lineCol;
                        DrawLineSegment(LinesLayer, whiteSp, cx - lineThick * 0.5f, my + lineThick * 0.5f, lineThick, gapY * 0.5f + lineThick * 0.5f, cCol);
                    }
                }

                // 2. Draw Actor Portrait Node Cards on NodesLayer (with drag-zoom forwarder on every card!)
                for (int i = 0; i < flatNodes.Count; i++)
                {
                    BuildTreeNodeCard(NodesLayer, this, flatNodes[i], cardW, cardH, NativeStoneStyle, PaperBookStyle, OnJumpLiveActor);
                }

                ScaleLayer.sizeDelta = new Vector2(UnscaledGraphW, UnscaledGraphH);

                if (focusNode != null)
                {
                    HasFocusTarget = true;
                    FocusTargetPos = new Vector2(focusNode.CardX + cardW * 0.5f, (-focusNode.CardY) + cardH * 0.5f);
                }
                else
                {
                    HasFocusTarget = false;
                }

                if (autoFitOrFocus)
                {
                    float vpW = EffectiveViewportW();
                    float vpH = EffectiveViewportH();
                    if (UnscaledGraphW <= vpW * 1.18f && UnscaledGraphH <= vpH * 1.18f)
                    {
                        FitAll();
                    }
                    else
                    {
                        Zoom = NativeStoneStyle ? 0.86f : 0.94f;
                        if (HasFocusTarget) CenterOnUnscaledPoint(FocusTargetPos.x, FocusTargetPos.y);
                        else
                        {
                            PanPos = new Vector2((vpW - UnscaledGraphW * Zoom) * 0.5f, TopPinOffset);
                            ApplyPanAndZoom();
                        }
                    }
                }
                else
                {
                    ApplyPanAndZoom();
                }
            }
        }

        /// <summary>
        /// Attached to BOTH the dark tree viewport background AND every character node card:
        /// - Dragging anywhere (>6px) smoothly pans the 2D family tree without triggering card clicks.
        /// - Scrolling mouse wheel zooms around the cursor (35%..220%) and fully consumes the event
        ///   so the parent ScrollWindow never scrolls away while inspecting the tree!
        /// </summary>
        private sealed class TreeDragZoomForwarder : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
        {
            public FamilyTreeViewportController Target;
            private Vector2 _lastLocal;
            private bool _hasLastLocal;
            private float _dragAccum;

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (Target == null || Target.ViewportRt == null || eventData == null) return;
                _dragAccum = 0f;
                _hasLastLocal = RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    Target.ViewportRt, eventData.position, eventData.pressEventCamera, out _lastLocal);
                Target.IsDragging = false;
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (Target == null || Target.ViewportRt == null || eventData == null) return;
                _dragAccum += eventData.delta.magnitude;
                if (_dragAccum > DragThresholdPx)
                {
                    Target.IsDragging = true;
                    Target.SuppressClickUntilFrame = Time.frameCount + 2;
                }

                Vector2 curLocal;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    Target.ViewportRt, eventData.position, eventData.pressEventCamera, out curLocal))
                {
                    if (_hasLastLocal)
                    {
                        Target.PanByLocalDelta(curLocal - _lastLocal);
                    }
                    _lastLocal = curLocal;
                    _hasLastLocal = true;
                }
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (Target == null) return;
                if (_dragAccum > DragThresholdPx)
                {
                    Target.SuppressClickUntilFrame = Time.frameCount + 2;
                }
                Target.IsDragging = false;
                _hasLastLocal = false;
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (Target == null || eventData == null) return;
                Target.ZoomAtCursor(eventData.scrollDelta.y, eventData.position, eventData.enterEventCamera ?? eventData.pressEventCamera);
                eventData.Use();
            }
        }

        // =====================================================================
        // Public Entry Point
        // =====================================================================

        public static void BuildFamilyTreeSection(
            Transform parent,
            DynastyHouseRecord house,
            float width,
            float height,
            bool nativeStoneStyle,
            Action<Actor> onJumpLiveActor,
            bool paperBookStyle = false,
            Action onRequestRebuild = null)
        {
            if (parent == null) return;
            if (nativeStoneStyle) CK3DeJureNativeWindow.EnsureSharedNativeAssets(null);
            if (paperBookStyle) CK3WanguoTheme.EnsureTextures();

            List<DynastyMemberRecord> allMembers = CollectHouseMembers(house);

            // Outer container
            GameObject sectionGo = new GameObject("CK3FamilyTreeSection", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            sectionGo.transform.SetParent(parent, false);
            VerticalLayoutGroup svlg = sectionGo.GetComponent<VerticalLayoutGroup>();
            svlg.spacing = nativeStoneStyle ? 3f : 5f;
            svlg.padding = new RectOffset(0, 0, 0, 0);
            svlg.childAlignment = TextAnchor.UpperLeft;
            svlg.childControlWidth = true;
            svlg.childControlHeight = true;
            svlg.childForceExpandWidth = true;
            svlg.childForceExpandHeight = false;
            LayoutElement sLe = sectionGo.GetComponent<LayoutElement>();
            sLe.flexibleHeight = 0f;

            if (allMembers.Count == 0)
            {
                BuildSimpleLabel(sectionGo.transform, "暂未录得族谱脉络。", nativeStoneStyle ? 7 : 12,
                    paperBookStyle ? CK3WanguoTheme.ColBookInkMuted : ColSubMuted, TextAnchor.MiddleCenter, nativeStoneStyle, false);
                return;
            }

            FamilyTreeViewportController ctrl = sectionGo.AddComponent<FamilyTreeViewportController>();
            ctrl.House = house;
            ctrl.AllMembers = allMembers;
            ctrl.NativeStoneStyle = nativeStoneStyle;
            ctrl.PaperBookStyle = paperBookStyle;
            ctrl.TrunkOnly = allMembers.Count > 24;
            ctrl.ViewportW = width;
            ctrl.ViewportH = height;
            ctrl.OnJumpLiveActor = onJumpLiveActor;
            ctrl.OnRequestRebuild = onRequestRebuild;

            // 1. Streamlined Single-Row Control Bar (zero separate legend bloat!)
            float barH = nativeStoneStyle ? 17f : 24f;
            GameObject gbar = new GameObject("TreeControlBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            gbar.transform.SetParent(sectionGo.transform, false);
            Image gbarImg = gbar.GetComponent<Image>();
            gbarImg.sprite = GetWhiteSprite(nativeStoneStyle);
            gbarImg.color = paperBookStyle ? CK3WanguoTheme.ColBookPaperDeep : new Color(0.085f, 0.132f, 0.142f, 0.96f);
            LayoutElement gbarLe = gbar.GetComponent<LayoutElement>();
            gbarLe.minHeight = barH;
            gbarLe.preferredHeight = barH;
            gbarLe.flexibleHeight = 0f;

            HorizontalLayoutGroup ghlg = gbar.GetComponent<HorizontalLayoutGroup>();
            ghlg.padding = nativeStoneStyle ? new RectOffset(4, 3, 2, 2) : new RectOffset(6, 6, 2, 2);
            ghlg.spacing = nativeStoneStyle ? 2f : 4f;
            ghlg.childAlignment = TextAnchor.MiddleLeft;
            ghlg.childControlWidth = true;
            ghlg.childControlHeight = true;
            ghlg.childForceExpandWidth = false;
            ghlg.childForceExpandHeight = false;

            float btnH = nativeStoneStyle ? 13f : 19f;
            if (allMembers.Count > 12)
            {
                Button modeBtn = BuildControlBtn(gbar.transform, "主干/全族", nativeStoneStyle ? 54f : 86f, btnH, nativeStoneStyle, paperBookStyle, true, () => ctrl.ToggleTrunkMode());
                ctrl.ModeToggleLabel = modeBtn.GetComponentInChildren<Text>(true);
            }

            string miniHint = paperBookStyle
                ? "<color=#982A1E>■君主</color> · <color=#1E6040>■在世(点定位)</color> · <color=#614E37>殁=已故</color>"
                : "<color=#F2CF6B>■君主</color> · <color=#74AB94>■在世(点定位)</color> · <color=#9FA5A8>殁=已故</color>";
            Text hintLbl = BuildSimpleLabel(gbar.transform, miniHint, nativeStoneStyle ? 6 : 10,
                paperBookStyle ? CK3WanguoTheme.ColBookInkMuted : ColSubMuted, TextAnchor.MiddleLeft, nativeStoneStyle, false);
            hintLbl.resizeTextForBestFit = true;
            hintLbl.resizeTextMinSize = nativeStoneStyle ? 5 : 8;
            hintLbl.resizeTextMaxSize = nativeStoneStyle ? 6 : 10;
            LayoutElement hintLe = hintLbl.gameObject.AddComponent<LayoutElement>();
            hintLe.flexibleWidth = 1f;

            BuildControlBtn(gbar.transform, "－", nativeStoneStyle ? 16f : 24f, btnH, nativeStoneStyle, paperBookStyle, false, () => ctrl.StepZoom(-0.15f));
            Button zBtn = BuildControlBtn(gbar.transform, "100%", nativeStoneStyle ? 28f : 42f, btnH, nativeStoneStyle, paperBookStyle, false, () => ctrl.ResetZoom100());
            ctrl.ZoomLabel = zBtn.GetComponentInChildren<Text>(true);
            BuildControlBtn(gbar.transform, "＋", nativeStoneStyle ? 16f : 24f, btnH, nativeStoneStyle, paperBookStyle, false, () => ctrl.StepZoom(0.15f));
            BuildControlBtn(gbar.transform, "全览", nativeStoneStyle ? 26f : 40f, btnH, nativeStoneStyle, paperBookStyle, false, () => ctrl.FitAll());
            if (allMembers.Count > 6)
            {
                BuildControlBtn(gbar.transform, "家主", nativeStoneStyle ? 28f : 44f, btnH, nativeStoneStyle, paperBookStyle, true, () => ctrl.FocusMonarchOrHead());
            }

            // 2. 2D Pannable / Cursor-Zoomable Viewport (RectMask2D + TreeDragZoomForwarder)
            GameObject vpOuter = new GameObject("TreeViewportFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            vpOuter.transform.SetParent(sectionGo.transform, false);
            Image vpBorderImg = vpOuter.GetComponent<Image>();
            if (paperBookStyle)
            {
                vpBorderImg.sprite = CK3WanguoTheme.SpriteBookDoubleFrame;
                vpBorderImg.type = Image.Type.Sliced;
                vpBorderImg.color = Color.white;
            }
            else
            {
                vpBorderImg.sprite = GetWhiteSprite(nativeStoneStyle);
                vpBorderImg.color = ColViewportBorder;
            }
            LayoutElement vpLe = vpOuter.GetComponent<LayoutElement>();
            vpLe.minHeight = height;
            vpLe.preferredHeight = height;
            vpLe.flexibleHeight = 0f;

            GameObject vpGo = new GameObject("TreeViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(TreeDragZoomForwarder));
            vpGo.transform.SetParent(vpOuter.transform, false);
            RectTransform vpRt = vpGo.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.pivot = new Vector2(0f, 1f);
            float padInset = paperBookStyle ? 5f : 1.5f;
            vpRt.offsetMin = new Vector2(padInset, padInset);
            vpRt.offsetMax = new Vector2(-padInset, -padInset);
            Image vpBg = vpGo.GetComponent<Image>();
            vpBg.sprite = GetWhiteSprite(nativeStoneStyle);
            vpBg.color = paperBookStyle ? ColPaperCanvasBg : ColViewportBg;
            vpBg.raycastTarget = true;

            TreeDragZoomForwarder bgFwd = vpGo.GetComponent<TreeDragZoomForwarder>();
            bgFwd.Target = ctrl;

            // ScaleLayer directly inside Viewport (top-left pivot (0,1), panned via anchoredPosition & scaled via localScale)
            GameObject scaleGo = new GameObject("TreeScaleLayer", typeof(RectTransform));
            scaleGo.transform.SetParent(vpGo.transform, false);
            RectTransform scaleRt = scaleGo.GetComponent<RectTransform>();
            scaleRt.anchorMin = new Vector2(0f, 1f);
            scaleRt.anchorMax = new Vector2(0f, 1f);
            scaleRt.pivot = new Vector2(0f, 1f);
            scaleRt.anchoredPosition = new Vector2(0f, TopPinOffset);

            GameObject linesGo = new GameObject("LinesLayer", typeof(RectTransform));
            linesGo.transform.SetParent(scaleGo.transform, false);
            RectTransform linesRt = linesGo.GetComponent<RectTransform>();
            linesRt.anchorMin = new Vector2(0f, 1f);
            linesRt.anchorMax = new Vector2(0f, 1f);
            linesRt.pivot = new Vector2(0f, 1f);
            linesRt.anchoredPosition = Vector2.zero;

            GameObject nodesGo = new GameObject("NodesLayer", typeof(RectTransform));
            nodesGo.transform.SetParent(scaleGo.transform, false);
            RectTransform nodesRt = nodesGo.GetComponent<RectTransform>();
            nodesRt.anchorMin = new Vector2(0f, 1f);
            nodesRt.anchorMax = new Vector2(0f, 1f);
            nodesRt.pivot = new Vector2(0f, 1f);
            nodesRt.anchoredPosition = Vector2.zero;

            ctrl.ViewportRt = vpRt;
            ctrl.ScaleLayer = scaleRt;
            ctrl.LinesLayer = linesRt;
            ctrl.NodesLayer = nodesRt;

            // Initial build & top-pinned auto-fit/focus
            ctrl.RebuildGraphInPlace(autoFitOrFocus: true);
        }

        // =====================================================================
        // Tree Filtering & Post-Order Leaf-Slot Layout (genTree 1:1)
        // =====================================================================

        private static List<DynastyMemberRecord> CollectHouseMembers(DynastyHouseRecord house)
        {
            Dictionary<long, DynastyMemberRecord> map = new Dictionary<long, DynastyMemberRecord>(32);
            if (house != null && house.Members != null)
            {
                for (int i = 0; i < house.Members.Count; i++)
                {
                    DynastyMemberRecord m = house.Members[i];
                    if (m != null && m.ActorId > 0L) map[m.ActorId] = m;
                }
            }
            if (house != null && house.HouseId > 0L && World.world != null && World.world.clans != null)
            {
                Clan liveClan = World.world.clans.get(house.HouseId);
                if (liveClan != null && liveClan.isAlive() && liveClan.units != null)
                {
                    for (int i = 0; i < liveClan.units.Count; i++)
                    {
                        Actor u = liveClan.units[i];
                        if (u == null || !u.isAlive() || u.isRekt()) continue;
                        if (!map.ContainsKey(u.id))
                        {
                            DynastyMemberRecord snap = CK3DynastySystem.BuildTransientSnapshotFromLiveActor(u);
                            if (snap != null) map[u.id] = snap;
                        }
                    }
                }
            }
            return new List<DynastyMemberRecord>(map.Values);
        }

        private static List<DynastyMemberRecord> FilterMembers(DynastyHouseRecord house, List<DynastyMemberRecord> all, bool trunkOnly)
        {
            if (all == null || all.Count == 0) return new List<DynastyMemberRecord>(0);

            Dictionary<long, DynastyMemberRecord> byId = new Dictionary<long, DynastyMemberRecord>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].ActorId > 0L) byId[all[i].ActorId] = all[i];
            }

            List<DynastyMemberRecord> chosen;
            if (!trunkOnly)
            {
                chosen = new List<DynastyMemberRecord>(all);
            }
            else
            {
                HashSet<long> keep = new HashSet<long>();
                for (int i = 0; i < all.Count; i++)
                {
                    DynastyMemberRecord m = all[i];
                    if (m == null) continue;
                    Actor live = CK3DynastySystem.TryFindLiveActor(m.ActorId);
                    bool isKey = live != null
                        || (m.RoleFlags & CK3DynastySystem.RoleKing) != 0
                        || (m.RoleFlags & CK3DynastySystem.RoleFounder) != 0
                        || (m.RoleFlags & CK3DynastySystem.RoleChief) != 0
                        || m.ReignFromYear > 0
                        || (house != null && (m.ActorId == house.HeadActorId || m.ActorId == house.FounderActorId));
                    if (!isKey) continue;

                    long cur = m.ActorId;
                    int hops = 0;
                    while (cur > 0L && hops < 32 && !keep.Contains(cur))
                    {
                        keep.Add(cur);
                        DynastyMemberRecord rec;
                        if (!byId.TryGetValue(cur, out rec) || rec == null) break;
                        cur = rec.ParentActorId;
                        hops++;
                    }
                }
                chosen = new List<DynastyMemberRecord>(keep.Count);
                foreach (long id in keep)
                {
                    DynastyMemberRecord rec;
                    if (byId.TryGetValue(id, out rec) && rec != null) chosen.Add(rec);
                }
                if (chosen.Count == 0) chosen.AddRange(all);
            }

            if (chosen.Count > MaxGraphNodes)
            {
                chosen.Sort(delegate (DynastyMemberRecord a, DynastyMemberRecord b)
                {
                    int sa = ScoreImportance(house, a);
                    int sb = ScoreImportance(house, b);
                    return sa != sb ? sb.CompareTo(sa) : a.BirthYear.CompareTo(b.BirthYear);
                });
                chosen.RemoveRange(MaxGraphNodes, chosen.Count - MaxGraphNodes);
            }
            return chosen;
        }

        private static int ScoreImportance(DynastyHouseRecord house, DynastyMemberRecord m)
        {
            if (m == null) return 0;
            int s = 0;
            if (CK3DynastySystem.TryFindLiveActor(m.ActorId) != null) s += 500;
            if ((m.RoleFlags & CK3DynastySystem.RoleKing) != 0 || m.ReignFromYear > 0) s += 400;
            if (house != null && (m.ActorId == house.HeadActorId || m.ActorId == house.FounderActorId)) s += 350;
            if ((m.RoleFlags & CK3DynastySystem.RoleFounder) != 0) s += 300;
            if ((m.RoleFlags & CK3DynastySystem.RoleChief) != 0) s += 200;
            if ((m.RoleFlags & CK3DynastySystem.RoleLeader) != 0) s += 100;
            return s + Math.Min(80, m.Kills);
        }

        private static void BuildAndPlaceTree(
            DynastyHouseRecord house,
            List<DynastyMemberRecord> members,
            out List<TreeNode> roots,
            out List<TreeNode> flatNodes,
            out float totalSlots,
            out int maxDepth)
        {
            Dictionary<long, TreeNode> nodeMap = new Dictionary<long, TreeNode>(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                DynastyMemberRecord m = members[i];
                if (m == null || m.ActorId <= 0L) continue;
                Actor live = CK3DynastySystem.TryFindLiveActor(m.ActorId);
                bool alive = live != null && live.isAlive() && !live.isRekt();
                bool isKingLive = alive && live.isKing();
                bool isHeadLive = alive && ((house != null && m.ActorId == house.HeadActorId) || (live.hasClan() && live.clan != null && live.clan.getChief() == live));
                bool isHistMonarch = (m.RoleFlags & CK3DynastySystem.RoleKing) != 0 || m.ReignFromYear > 0;

                nodeMap[m.ActorId] = new TreeNode
                {
                    Rec = m,
                    LiveActor = live,
                    IsAlive = alive,
                    IsCurrentRoyalOrHead = isKingLive || isHeadLive,
                    IsHistoricalMonarch = isHistMonarch
                };
            }

            roots = new List<TreeNode>(8);
            foreach (KeyValuePair<long, TreeNode> kv in nodeMap)
            {
                TreeNode n = kv.Value;
                long pid = n.Rec.ParentActorId;
                TreeNode parent;
                if (pid > 0L && pid != n.Rec.ActorId && nodeMap.TryGetValue(pid, out parent) && !WouldCreateCycle(parent, n.Rec.ActorId, nodeMap))
                {
                    parent.Children.Add(n);
                }
                else
                {
                    roots.Add(n);
                }
            }

            Comparison<TreeNode> cmp = delegate (TreeNode a, TreeNode b)
            {
                int af = (a.Rec.RoleFlags & CK3DynastySystem.RoleFounder) != 0 ? 1 : 0;
                int bf = (b.Rec.RoleFlags & CK3DynastySystem.RoleFounder) != 0 ? 1 : 0;
                if (af != bf) return bf.CompareTo(af);
                int ar = (a.IsCurrentRoyalOrHead || a.IsHistoricalMonarch) ? 1 : 0;
                int br = (b.IsCurrentRoyalOrHead || b.IsHistoricalMonarch) ? 1 : 0;
                if (ar != br) return br.CompareTo(ar);
                int cg = a.Rec.Generation.CompareTo(b.Rec.Generation);
                if (cg != 0) return cg;
                int cb = a.Rec.BirthYear.CompareTo(b.Rec.BirthYear);
                return cb != 0 ? cb : a.Rec.ActorId.CompareTo(b.Rec.ActorId);
            };
            roots.Sort(cmp);
            foreach (KeyValuePair<long, TreeNode> kv in nodeMap)
            {
                if (kv.Value.Children.Count > 1) kv.Value.Children.Sort(cmp);
            }

            flatNodes = new List<TreeNode>(nodeMap.Count);
            HashSet<long> placed = new HashSet<long>();
            float nextSlot = 0f;
            int bestDepth = 0;

            for (int i = 0; i < roots.Count; i++)
            {
                if (i > 0) nextSlot += 0.4f;
                PlacePostOrder(roots[i], 0, ref nextSlot, ref bestDepth, placed, flatNodes);
            }

            foreach (KeyValuePair<long, TreeNode> kv in nodeMap)
            {
                if (!placed.Contains(kv.Key))
                {
                    if (nextSlot > 0f) nextSlot += 0.4f;
                    PlacePostOrder(kv.Value, 0, ref nextSlot, ref bestDepth, placed, flatNodes);
                }
            }

            totalSlots = Mathf.Max(1f, nextSlot);
            maxDepth = bestDepth;
        }

        private static bool WouldCreateCycle(TreeNode candidateParent, long childId, Dictionary<long, TreeNode> map)
        {
            long cur = candidateParent.Rec.ActorId;
            int guard = 0;
            while (cur > 0L && guard < 64)
            {
                if (cur == childId) return true;
                TreeNode t;
                if (!map.TryGetValue(cur, out t)) break;
                cur = t.Rec.ParentActorId;
                guard++;
            }
            return false;
        }

        private static void PlacePostOrder(
            TreeNode node,
            int depth,
            ref float nextSlot,
            ref int maxDepth,
            HashSet<long> placed,
            List<TreeNode> flatNodes)
        {
            if (node == null || placed.Contains(node.Rec.ActorId)) return;
            placed.Add(node.Rec.ActorId);
            node.Depth = depth;
            if (depth > maxDepth) maxDepth = depth;
            flatNodes.Add(node);

            if (node.Children.Count == 0)
            {
                node.Slot = nextSlot;
                nextSlot += 1.0f;
                return;
            }

            float firstSlot = float.MaxValue;
            float lastSlot = float.MinValue;
            int placedKids = 0;
            for (int i = 0; i < node.Children.Count; i++)
            {
                TreeNode ch = node.Children[i];
                if (placed.Contains(ch.Rec.ActorId)) continue;
                PlacePostOrder(ch, depth + 1, ref nextSlot, ref maxDepth, placed, flatNodes);
                if (ch.Slot < firstSlot) firstSlot = ch.Slot;
                if (ch.Slot > lastSlot) lastSlot = ch.Slot;
                placedKids++;
            }

            if (placedKids == 0)
            {
                node.Slot = nextSlot;
                nextSlot += 1.0f;
            }
            else
            {
                node.Slot = (firstSlot + lastSlot) * 0.5f;
            }
        }

        // =====================================================================
        // Node Card & Connector Rendering
        // =====================================================================

        private static void DrawLineSegment(RectTransform parent, Sprite whiteSp, float x, float topY, float w, float h, Color col)
        {
            GameObject seg = new GameObject("TreeLine", typeof(RectTransform), typeof(Image));
            seg.transform.SetParent(parent, false);
            RectTransform rt = seg.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, topY);
            rt.sizeDelta = new Vector2(Mathf.Max(1f, w), Mathf.Max(1f, h));
            Image img = seg.GetComponent<Image>();
            img.sprite = whiteSp;
            img.color = col;
            img.raycastTarget = false;
        }

        private static void BuildTreeNodeCard(
            RectTransform parent,
            FamilyTreeViewportController ctrl,
            TreeNode node,
            float cardW,
            float cardH,
            bool nativeStoneStyle,
            bool paperBookStyle,
            Action<Actor> onJumpLiveActor)
        {
            DynastyMemberRecord rec = node.Rec;
            Sprite whiteSp = GetWhiteSprite(nativeStoneStyle);

            Color borderCol;
            Color bgCol;
            if (paperBookStyle)
            {
                if (node.IsCurrentRoyalOrHead)
                {
                    borderCol = CK3WanguoTheme.ColBookRubric;
                    bgCol = ColPaperCardBg;
                }
                else if (!node.IsAlive && node.IsHistoricalMonarch)
                {
                    borderCol = CK3WanguoTheme.ColBookLineStrong;
                    bgCol = ColPaperCardMonarchDeadBg;
                }
                else if (node.IsAlive)
                {
                    borderCol = CK3WanguoTheme.ColBookJadeInk;
                    bgCol = ColPaperCardBg;
                }
                else
                {
                    borderCol = CK3WanguoTheme.ColBookLineStrong;
                    bgCol = ColPaperCardDeadBg;
                }
            }
            else if (node.IsCurrentRoyalOrHead)
            {
                borderCol = ColCardRoyalBorder;
                bgCol = ColCardRoyalBg;
            }
            else if (!node.IsAlive && node.IsHistoricalMonarch)
            {
                borderCol = ColCardMonarchDeadBorder;
                bgCol = ColCardMonarchDeadBg;
            }
            else if (node.IsAlive)
            {
                borderCol = ColCardAliveBorder;
                bgCol = ColCardAliveBg;
            }
            else
            {
                borderCol = ColCardDeadBorder;
                bgCol = ColCardDeadBg;
            }

            GameObject cardGo = new GameObject("NodeCard", typeof(RectTransform), typeof(Image), typeof(TreeDragZoomForwarder));
            cardGo.transform.SetParent(parent, false);
            RectTransform crt = cardGo.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(0f, 1f);
            crt.pivot = new Vector2(0f, 1f);
            crt.anchoredPosition = new Vector2(node.CardX, node.CardY);
            crt.sizeDelta = new Vector2(cardW, cardH);

            Image borderImg = cardGo.GetComponent<Image>();
            borderImg.sprite = whiteSp;
            borderImg.color = borderCol;
            borderImg.raycastTarget = true;

            // Every card forwards drag-pan & cursor-centered wheel zoom (so dragging/scrolling on cards works!)
            TreeDragZoomForwarder cardFwd = cardGo.GetComponent<TreeDragZoomForwarder>();
            cardFwd.Target = ctrl;

            if (node.IsAlive && node.LiveActor != null && onJumpLiveActor != null)
            {
                Button btn = cardGo.AddComponent<Button>();
                btn.targetGraphic = borderImg;
                ColorBlock cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = paperBookStyle ? new Color(1.12f, 1.06f, 0.96f, 1f) : new Color(1.25f, 1.22f, 1.05f, 1f);
                cb.pressedColor = new Color(0.84f, 0.84f, 0.78f, 1f);
                btn.colors = cb;
                Actor capLive = node.LiveActor;
                FamilyTreeViewportController capCtrl = ctrl;
                btn.onClick.AddListener(() =>
                {
                    if (capCtrl != null && capCtrl.ShouldSuppressClick()) return;
                    onJumpLiveActor(capLive);
                });
            }

            // Inner fill (for paper royal cards, draw subtle gold double-rim inside rubric border!)
            float bw = node.IsCurrentRoyalOrHead ? (paperBookStyle ? 2.0f : 1.8f) : 1.2f;
            GameObject innerGo = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            innerGo.transform.SetParent(cardGo.transform, false);
            RectTransform irt = innerGo.GetComponent<RectTransform>();
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(bw, bw);
            irt.offsetMax = new Vector2(-bw, -bw);
            Image innerImg = innerGo.GetComponent<Image>();
            innerImg.sprite = whiteSp;
            innerImg.color = bgCol;
            innerImg.raycastTarget = false;

            // Portrait Box at top center
            float pSize = nativeStoneStyle ? 34f : 42f;
            float topPad = 4f;
            bool isDead;
            Sprite pSp = CK3PixelPortraitHelper.GetActorPortraitSprite(node.LiveActor, rec, out isDead);
            if (node.IsAlive) isDead = false;
            else if (pSp == null) isDead = true;

            GameObject pBox = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            pBox.transform.SetParent(innerGo.transform, false);
            RectTransform prt = pBox.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 1f);
            prt.anchorMax = new Vector2(0.5f, 1f);
            prt.pivot = new Vector2(0.5f, 1f);
            prt.anchoredPosition = new Vector2(0f, -topPad);
            prt.sizeDelta = new Vector2(pSize, pSize);
            Image pBorder = pBox.GetComponent<Image>();
            pBorder.sprite = whiteSp;
            pBorder.color = paperBookStyle
                ? (isDead ? CK3WanguoTheme.ColBookLineStrong : (node.IsCurrentRoyalOrHead ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookJadeInk))
                : (isDead ? ColCardDeadBorder : (node.IsCurrentRoyalOrHead ? ColCardRoyalBorder : ColCardAliveBorder));
            pBorder.raycastTarget = false;

            GameObject pBgGo = new GameObject("PBg", typeof(RectTransform), typeof(Image));
            pBgGo.transform.SetParent(pBox.transform, false);
            RectTransform pBgRt = pBgGo.GetComponent<RectTransform>();
            pBgRt.anchorMin = Vector2.zero;
            pBgRt.anchorMax = Vector2.one;
            pBgRt.offsetMin = new Vector2(1.2f, 1.2f);
            pBgRt.offsetMax = new Vector2(-1.2f, -1.2f);
            Image pBgImg = pBgGo.GetComponent<Image>();
            pBgImg.sprite = whiteSp;
            pBgImg.color = paperBookStyle
                ? (isDead ? ColPaperPortraitDead : ColPaperPortraitAlive)
                : (isDead ? ColPortraitInnerDead : ColPortraitInnerAlive);
            pBgImg.raycastTarget = false;

            GameObject picGo = new GameObject("Pic", typeof(RectTransform), typeof(Image));
            picGo.transform.SetParent(pBgGo.transform, false);
            RectTransform picRt = picGo.GetComponent<RectTransform>();
            picRt.anchorMin = Vector2.zero;
            picRt.anchorMax = Vector2.one;
            picRt.offsetMin = new Vector2(1.5f, 1.5f);
            picRt.offsetMax = new Vector2(-1.5f, -1.5f);
            Image picImg = picGo.GetComponent<Image>();
            picImg.preserveAspect = true;
            picImg.raycastTarget = false;
            if (pSp != null)
            {
                picImg.sprite = pSp;
                picImg.color = Color.white;
            }
            else
            {
                picImg.sprite = CK3DeJureNativeWindow.LoadIcon("iconKings") ?? CK3DeJureNativeWindow.LoadIcon("iconClan");
                picImg.color = isDead ? new Color(0.55f, 0.56f, 0.58f, 0.85f) : Color.white;
            }

            if (isDead)
            {
                float badgeSz = nativeStoneStyle ? 10f : 13f;
                GameObject bd = new GameObject("DeadTag", typeof(RectTransform), typeof(Image));
                bd.transform.SetParent(pBox.transform, false);
                RectTransform bdrt = bd.GetComponent<RectTransform>();
                bdrt.anchorMin = new Vector2(1f, 0f);
                bdrt.anchorMax = new Vector2(1f, 0f);
                bdrt.pivot = new Vector2(1f, 0f);
                bdrt.anchoredPosition = new Vector2(-1f, 1f);
                bdrt.sizeDelta = new Vector2(badgeSz, badgeSz);
                Image bdImg = bd.GetComponent<Image>();
                bdImg.sprite = paperBookStyle ? CK3WanguoTheme.SpriteBookSeal : whiteSp;
                bdImg.type = paperBookStyle ? Image.Type.Sliced : Image.Type.Simple;
                bdImg.color = paperBookStyle ? Color.white : ColDeadBadgeBg;
                bdImg.raycastTarget = false;

                Text bdTxt = BuildSimpleLabel(bd.transform, "殁", nativeStoneStyle ? 6 : 8,
                    paperBookStyle ? CK3WanguoTheme.ColBookSealInk : ColNameAlive, TextAnchor.MiddleCenter, nativeStoneStyle, true);
                RectTransform btrt = bdTxt.GetComponent<RectTransform>();
                btrt.anchorMin = Vector2.zero;
                btrt.anchorMax = Vector2.one;
                btrt.offsetMin = Vector2.zero;
                btrt.offsetMax = Vector2.zero;
            }

            float textTop = -(topPad + pSize + 2f);
            float innerW = cardW - bw * 2f - 4f;
            float lineH1 = nativeStoneStyle ? 12f : 14f;
            float lineH2 = nativeStoneStyle ? 11f : 12f;
            float lineH3 = nativeStoneStyle ? 11f : 12f;

            string nameStr = node.IsAlive ? node.LiveActor.getName() : (string.IsNullOrEmpty(rec.Name) ? "先祖" : rec.Name);
            Color nameCol;
            if (paperBookStyle)
            {
                nameCol = rec.IsFemale ? ColPaperNameFemale
                    : ((node.IsCurrentRoyalOrHead || node.IsHistoricalMonarch) ? ColPaperNameKing
                    : (node.IsAlive ? CK3WanguoTheme.ColBookInk : ColPaperNameDead));
            }
            else
            {
                nameCol = rec.IsFemale ? ColNameFemale
                    : ((node.IsCurrentRoyalOrHead || node.IsHistoricalMonarch) ? ColNameKing
                    : (node.IsAlive ? ColNameAlive : ColNameDead));
            }
            Text nameTxt = CreateFixedCardLine(innerGo.transform, nameStr, textTop, innerW, lineH1,
                nativeStoneStyle ? 7 : 11, nativeStoneStyle ? 5 : 8, nameCol, nativeStoneStyle, bold: true);
            nameTxt.raycastTarget = false;

            string roleLine = FormatNodeRoleLine(node);
            Color roleCol = paperBookStyle
                ? ((node.IsCurrentRoyalOrHead || node.IsHistoricalMonarch) ? CK3WanguoTheme.ColBookGoldInk : CK3WanguoTheme.ColBookInkMuted)
                : ((node.IsCurrentRoyalOrHead || node.IsHistoricalMonarch) ? ColSubGold : ColSubMuted);
            Text roleTxt = CreateFixedCardLine(innerGo.transform, roleLine, textTop - lineH1, innerW, lineH2,
                nativeStoneStyle ? 6 : 9, nativeStoneStyle ? 5 : 7, roleCol, nativeStoneStyle, bold: false);
            roleTxt.raycastTarget = false;

            string lifeLine = FormatNodeLifeLine(node);
            Text lifeTxt = CreateFixedCardLine(innerGo.transform, lifeLine, textTop - lineH1 - lineH2, innerW, lineH3,
                nativeStoneStyle ? 6 : 9, nativeStoneStyle ? 5 : 7, paperBookStyle ? CK3WanguoTheme.ColBookInkMuted : ColSubMuted, nativeStoneStyle, bold: false);
            lifeTxt.raycastTarget = false;

            if (!string.IsNullOrEmpty(rec.SpouseName))
            {
                string spShort = rec.SpouseName.Length > 5 ? rec.SpouseName.Substring(0, 5) : rec.SpouseName;
                Text spTxt = CreateFixedCardLine(innerGo.transform, "偶:" + spShort, textTop - lineH1 - lineH2 - lineH3, innerW, nativeStoneStyle ? 10f : 11f,
                    nativeStoneStyle ? 5 : 8, nativeStoneStyle ? 5 : 7, paperBookStyle ? ColPaperNameFemale : ColSpouseTag, nativeStoneStyle, bold: false);
                spTxt.raycastTarget = false;
            }
        }

        private static string FormatNodeRoleLine(TreeNode node)
        {
            DynastyMemberRecord rec = node.Rec;
            int gen = Math.Max(1, rec.Generation > 0 ? rec.Generation : node.Depth + 1);
            if (node.IsAlive && node.LiveActor != null)
            {
                if (node.LiveActor.isKing())
                {
                    return rec.ReignFromYear > 0
                        ? string.Format("君主 {0}–今", rec.ReignFromYear)
                        : "现任君主";
                }
                if (node.IsCurrentRoyalOrHead) return string.Format("家主·第{0}代", gen);
                if (node.LiveActor.isCityLeader()) return string.Format("城主·第{0}代", gen);
                if (node.LiveActor.isWarrior()) return string.Format("武将·第{0}代", gen);
                return string.Format("在世·第{0}代", gen);
            }

            if (node.IsHistoricalMonarch)
            {
                if (rec.ReignFromYear > 0)
                {
                    int endY = rec.ReignToYear > 0 ? rec.ReignToYear : rec.DeathYear;
                    return endY > 0
                        ? string.Format("先王 {0}–{1}", rec.ReignFromYear, endY)
                        : string.Format("先王 {0}年", rec.ReignFromYear);
                }
                return "历代君主";
            }
            if ((rec.RoleFlags & CK3DynastySystem.RoleFounder) != 0) return "开族始祖";
            if ((rec.RoleFlags & CK3DynastySystem.RoleChief) != 0) return string.Format("先族长·{0}代", gen);
            if ((rec.RoleFlags & CK3DynastySystem.RoleLeader) != 0) return string.Format("城主·第{0}代", gen);
            return string.Format("第{0}代", gen);
        }

        private static string FormatNodeLifeLine(TreeNode node)
        {
            DynastyMemberRecord rec = node.Rec;
            if (node.IsAlive && node.LiveActor != null)
            {
                int age = node.LiveActor.getAge();
                int kills = node.LiveActor.data != null ? node.LiveActor.data.kills : rec.Kills;
                return kills > 0 ? string.Format("{0}岁 · 斩{1}", age, kills) : string.Format("{0}岁 · 点查本人", age);
            }

            string cause = string.IsNullOrEmpty(rec.DeathCauseZh) ? "寿终" : rec.DeathCauseZh;
            if (cause.Length > 4) cause = cause.Substring(0, 4);
            if (rec.BirthYear > 0 && rec.DeathYear > 0)
                return string.Format("{0}–{1}·{2}", rec.BirthYear, rec.DeathYear, cause);
            if (rec.FinalAge > 0)
                return string.Format("{0}岁·{1}", rec.FinalAge, cause);
            return cause;
        }

        private static Text CreateFixedCardLine(
            Transform parent, string text, float yTop, float width, float height,
            int maxFontSize, int minFontSize, Color col, bool nativeStoneStyle, bool bold)
        {
            GameObject go = new GameObject("Line", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, yTop);
            rt.sizeDelta = new Vector2(width, height);

            Text t = go.GetComponent<Text>();
            t.font = GetFont(nativeStoneStyle);
            t.fontSize = maxFontSize;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.text = text ?? string.Empty;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = minFontSize;
            t.resizeTextMaxSize = maxFontSize;
            return t;
        }

        // =====================================================================
        // Style-Aware UI Primitives
        // =====================================================================

        private static Button BuildControlBtn(Transform parent, string label, float width, float height, bool nativeStoneStyle, bool paperBookStyle, bool accent, UnityAction onClick)
        {
            if (nativeStoneStyle)
            {
                return CK3DeJureNativeWindow.CreateIconTextButton(parent, null, label, width, height, onClick, flexibleWidth: false, activeHighlight: accent);
            }

            GameObject go = new GameObject("TreeBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            if (paperBookStyle)
            {
                img.color = accent ? CK3WanguoTheme.ColBookBtnActiveBg : CK3WanguoTheme.ColBookBtnBg;
            }
            else
            {
                img.color = accent ? new Color(0.32f, 0.24f, 0.12f, 0.96f) : new Color(0.14f, 0.21f, 0.22f, 0.96f);
            }

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width; le.preferredWidth = width;
            le.minHeight = height; le.preferredHeight = height;
            le.flexibleHeight = 0f;

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = paperBookStyle ? new Color(1.08f, 1.04f, 0.96f, 1f) : new Color(1.24f, 1.20f, 1.06f, 1f);
            cb.pressedColor = new Color(0.84f, 0.84f, 0.80f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            Color labelCol = paperBookStyle
                ? (accent ? CK3WanguoTheme.ColBookBtnActiveFg : CK3WanguoTheme.ColBookInk)
                : (accent ? ColNameKing : ColNameAlive);
            Text txt = BuildSimpleLabel(go.transform, label, 10, labelCol, TextAnchor.MiddleCenter, false, true);
            RectTransform trt = txt.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(2f, 0f);
            trt.offsetMax = new Vector2(-2f, 0f);
            return btn;
        }

        private static Text BuildSimpleLabel(Transform parent, string text, int fontSize, Color col, TextAnchor align, bool nativeStoneStyle, bool bold)
        {
            GameObject go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = GetFont(nativeStoneStyle);
            t.fontSize = fontSize;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = col;
            t.alignment = align;
            t.text = text ?? string.Empty;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static Sprite GetWhiteSprite(bool nativeStoneStyle)
        {
            return nativeStoneStyle ? CK3DeJureNativeWindow.WhiteSprite : CK3WanguoTheme.SpriteWhite;
        }

        private static Font GetFont(bool nativeStoneStyle)
        {
            if (nativeStoneStyle)
            {
                Font f = CK3DeJureNativeWindow.NativeFont;
                if (f != null) return f;
            }
            return CK3WanguoTheme.ResolveUiFont() ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        private static void ClearImmediate(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform ch = parent.GetChild(i);
                if (ch == null) continue;
                ch.gameObject.SetActive(false);
                ch.SetParent(null, false);
                UnityEngine.Object.Destroy(ch.gameObject);
            }
        }
    }
}
