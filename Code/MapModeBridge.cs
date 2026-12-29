using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Phase 4: Full bidirectional bridge between WorldBox's native MapModes (MetaTypeLibrary / Zones / OptionsLibrary)
    /// and our CK3 Paper Map, 3D Terrain political overlay, Curved Map Names, Hover Territory Highlight,
    /// Native WorldBox Tooltips, Click-to-Inspect selection, and bottom-right CK3 MapMode Quick Bar.
    /// </summary>
    public class MapModeBridge : MonoBehaviour
    {
        public static MapModeBridge Instance { get; private set; }

        // During a single synchronous map pass the political hierarchy of a
        // city is constant. Other map modes can depend on the individual zone.
        internal sealed class ZoneOwners
        {
            struct Entry
            {
                internal IMetaObject Meta;
                internal MetaType Type;
            }
            readonly Dictionary<City,Entry> cache = new Dictionary<City,Entry>();
            MetaType mode;
            MetaTypeAsset asset;
            bool byCity;
            internal bool ByCity { get { return byCity; } }

            internal void Begin(MetaType active, MetaTypeAsset metaAsset)
            {
                cache.Clear();
                mode = active;
                asset = metaAsset;
                byCity = ResidentWorld.Enabled && (mode == MetaType.Alliance ||
                    mode == MetaType.Kingdom && asset != null && asset == MetaTypeLibrary.kingdom &&
                    asset.getZoneOptionState() == 0);
            }

            internal IMetaObject Get(TileZone zone, out MetaType type)
            {
                if (!byCity) return ResolveZoneMetaObject(zone,mode,asset,out type);
                type = mode;
                var city = zone.city;
                if (city == null) return null;
                Entry value;
                if (!cache.TryGetValue(city,out value))
                {
                    value.Meta = ResolveZoneMetaObject(zone,mode,asset,out value.Type);
                    cache.Add(city,value);
                }
                type = value.Type;
                return value.Meta;
            }
        }

        public struct QuickModeItem
        {
            public MetaType Mode;
            public string Label;
            public int CustomKind; // 0 = native MapMode button, 1 = De Jure cycle button, 2 = Government button

            public QuickModeItem(MetaType mode, string label, int customKind = 0)
            {
                Mode = mode;
                Label = label;
                CustomKind = customKind;
            }
        }

        private static readonly QuickModeItem[] QuickModes = new QuickModeItem[]
        {
            new QuickModeItem(MetaType.Kingdom, "王国"),
            new QuickModeItem(MetaType.City, "城市"),
            new QuickModeItem(MetaType.Alliance, "联盟"),
            new QuickModeItem(MetaType.None, "民族", 6),
            new QuickModeItem(MetaType.None, "文化", 7),
            new QuickModeItem(MetaType.Religion, "宗教"),
            new QuickModeItem(MetaType.Clan, "氏族"),
            new QuickModeItem(MetaType.Language, "语言"),
            new QuickModeItem(MetaType.None, "文字", 8),
            new QuickModeItem(MetaType.None, "地形"),
            new QuickModeItem(MetaType.None, "法理", 1),
            new QuickModeItem(MetaType.None, "政体", 2),
            new QuickModeItem(MetaType.None, "行省", 3),
            new QuickModeItem(MetaType.None, "继承", 4)
        };

        private static readonly string[] DeJureLabels = new string[] { "法理", "法理·伯", "法理·侯", "法理·公", "法理·王", "法理·帝", "法理·霸" };
        private static readonly string[] CultureSphereLabels = new string[] { "文化", "文明圈", "地域文" };

        // Live hover / selected state for CK3 territory highlight glow in PaperMapRenderer
        private static long _hoveredMetaId;
        private static MetaType _hoveredMetaType = MetaType.None;
        private static long _selectedMetaId;
        private static MetaType _selectedMetaType = MetaType.None;
        private static float _tooltipDebounceTimer;

        private bool _stylesInitialized;
        private Texture2D _barBgTex;
        private Texture2D _btnNormalTex;
        private Texture2D _btnHoverTex;
        private Texture2D _btnActiveTex;
        private GUIStyle _barStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _activeBtnStyle;

        public static long HoveredMetaId { get { return _hoveredMetaId; } }
        public static MetaType HoveredMetaType { get { return _hoveredMetaType; } }
        public static long SelectedMetaId { get { return _selectedMetaId; } }
        public static MetaType SelectedMetaType { get { return _selectedMetaType; } }

        private void Awake()
        {
            useGUILayout = false; // This overlay draws with explicit Rects only.
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_barBgTex != null) { Destroy(_barBgTex); _barBgTex = null; }
            if (_btnNormalTex != null) { Destroy(_btnNormalTex); _btnNormalTex = null; }
            if (_btnHoverTex != null) { Destroy(_btnHoverTex); _btnHoverTex = null; }
            if (_btnActiveTex != null) { Destroy(_btnActiveTex); _btnActiveTex = null; }
        }

        private void Update()
        {
            if (SmoothLoader.isLoading() || !TabletopConfig.Enabled || World.world == null)
            {
                ClearHover();
                return;
            }

            // Track currently selected NanoObject for persistent CK3 selection border glow
            long prevSelId = _selectedMetaId;
            MetaType prevSelType = _selectedMetaType;
            NanoObject sel = SelectedObjects.getSelectedNanoObject();
            if (sel != null && !sel.isRekt())
            {
                _selectedMetaId = sel.id;
                _selectedMetaType = sel.getMetaType();
            }
            else
            {
                _selectedMetaId = 0;
                _selectedMetaType = MetaType.None;
            }
            bool dirtyPol = (_selectedMetaId != prevSelId || _selectedMetaType != prevSelType);

            // Clear hover cleanly when pointer is over UI, a window is open, dragging, or a god power is armed
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen || MoveCamera.camera_drag_run ||
                World.world.isAnyPowerSelected() || World.world.isOverUI() ||
                TabletopControlUI.IsPointerOverControlUI() ||
                VanillaTabToggleController.IsPointerOverToggleButton() ||
                IsPointerOverQuickBar())
            {
                if (_hoveredMetaId != 0 || _hoveredMetaType != MetaType.None)
                {
                    ClearHover();
                    dirtyPol = true;
                }
            }
            else
            {
                // WorldBox Mode CK3 Hierarchy Controls:
                // - Ctrl+Right-Click steps up / collapses 1 vassal hierarchy tier!
                // - Esc (when no ScrollWindow open) collapses all expanded tiers!
                if (!CK3NativeEngine.IsActive && CK3InstitutionSystem.Ready && TabletopConfig.EnableInstitutions)
                {
                    if (Input.GetKeyDown(KeyCode.Escape) && CK3TributarySystem.TotalExpandedCount > 0)
                    {
                        CK3TributarySystem.CollapseAllExpansions();
                        if (TabletopControlUI.Instance != null)
                            TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("🔼 已收起全部封臣/郡县层级", "Collapsed all expansions"));
                    }
                    else if (Input.GetMouseButtonDown(1) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                    {
                        WorldTile rTile = World.world.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                        string cMsg;
                        if (CK3TributarySystem.CollapseOneTierAtZone(rTile != null ? rTile.zone : null, out cMsg) && TabletopControlUI.Instance != null && !string.IsNullOrEmpty(cMsg))
                        {
                            TabletopControlUI.Instance.ShowToast(cMsg);
                        }
                    }
                }

                // Continuously track hovered territory in BOTH 3D close/mid terrain AND paper map (per #40/#69)
                // so hovering any realm shows a crisp curved CK3 GPU _HighlightTex glow replacing vanilla 8x8 blocks!
                WorldTile tile = World.world.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                long newHoverId = 0;
                MetaType newHoverType = MetaType.None;
                CustomMapMode hoverCustom = CK3InstitutionSystem.ActiveCustomMode;
                if (tile != null && tile.zone != null && hoverCustom != CustomMapMode.None)
                {
                    long ck;
                    string cn;
                    Color32 cc;
                    if (CK3InstitutionSystem.TryResolveZone(tile.zone, hoverCustom, out ck, out cn, out cc))
                    {
                        newHoverId = ck >> 5;
                        newHoverType = (MetaType)(int)(ck & 31L);
                    }
                }
                else if (tile != null && tile.zone != null)
                {
                    MetaTypeAsset activeAsset;
                    MetaType activeMode = GetEffectivePoliticalMode(out activeAsset);
                    if (activeMode != MetaType.None && activeAsset != null)
                    {
                        MetaType resolvedType;
                        IMetaObject meta = ResolveZoneMetaObject(tile.zone, activeMode, activeAsset, out resolvedType);
                        NanoObject nano = meta as NanoObject;
                        if (nano != null && !nano.isRekt())
                        {
                            newHoverId = nano.id;
                            newHoverType = resolvedType;
                        }
                    }
                }
                if (newHoverId != _hoveredMetaId || newHoverType != _hoveredMetaType)
                {
                    _hoveredMetaId = newHoverId;
                    _hoveredMetaType = newHoverType;
                    dirtyPol = true;
                }
            }

            if (dirtyPol && PaperMapRenderer.Instance != null)
            {
                // Phase 6: Update tiny 18KB _HighlightTex in <0.03ms instead of rebuilding _PoliticalTex!
                PaperMapRenderer.Instance.UpdateHighlightTexture();
            }
        }

        public static void ClearHover()
        {
            _hoveredMetaId = 0;
            _hoveredMetaType = MetaType.None;
        }

        /// <summary>
        /// Returns the active MapMode for political rendering & curved map names.
        /// Respects WorldBox's Zones.showMapBorders() and Zones.getCurrentMapBorderMode().
        /// </summary>
        public static MetaType GetEffectivePoliticalMode(out MetaTypeAsset metaAsset)
        {
            metaAsset = null;
            if (World.world == null) return MetaType.None;

            if (!Zones.showMapBorders())
            {
                return MetaType.None;
            }

            MetaType mode = Zones.getCurrentMapBorderMode();
            if (mode == MetaType.None) return MetaType.None;

            metaAsset = Zones.getMapMetaAsset() ?? GetMetaAssetByType(mode);
            return metaAsset != null ? mode : MetaType.None;
        }

        /// <summary>
        /// Returns the MetaTypeAsset for any WorldBox MetaType enum value.
        /// </summary>
        public static MetaTypeAsset GetMetaAssetByType(MetaType mode)
        {
            switch (mode)
            {
                case MetaType.Kingdom: return MetaTypeLibrary.kingdom;
                case MetaType.City: return MetaTypeLibrary.city;
                case MetaType.Alliance: return MetaTypeLibrary.alliance;
                case MetaType.Culture: return MetaTypeLibrary.culture;
                case MetaType.Religion: return MetaTypeLibrary.religion;
                case MetaType.Clan: return MetaTypeLibrary.clan;
                case MetaType.Language: return MetaTypeLibrary.language;
                case MetaType.Subspecies: return MetaTypeLibrary.subspecies;
                case MetaType.Family: return MetaTypeLibrary.family;
                case MetaType.Army: return MetaTypeLibrary.army;
                default: return null;
            }
        }

        /// <summary>
        /// Polymorphically resolves a TileZone to its living IMetaObject under the specified MapMode
        /// (per recon #28: unified tile_get_metaobject + Alliance fallback to Kingdom).
        /// </summary>
        public static IMetaObject ResolveZoneMetaObject(TileZone zone, MetaType mode, MetaTypeAsset asset, out MetaType resolvedType)
        {
            resolvedType = mode;
            if (zone == null || mode == MetaType.None) return null;

            // CK3 Liege-Vassal Map Folding & Recursive Hierarchy Expansion in Kingdom mode!
            if (mode == MetaType.Kingdom && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready)
            {
                IMetaObject hierMeta;
                MetaType hierType;
                Kingdom unusedLiege;
                if (CK3TributarySystem.ResolveDisplayedMetaForKingdomMode(zone, out hierMeta, out hierType, out unusedLiege))
                {
                    resolvedType = hierType;
                    return hierMeta;
                }
            }

            if (mode == MetaType.Alliance)
            {
                City c = zone.city;
                Kingdom k = (c != null && !c.isRekt()) ? c.kingdom : null;
                if (k == null || !k.isAlive() || k.isNeutral() || k.wild) return null;
                if (k.hasAlliance())
                {
                    Alliance al = k.getAlliance();
                    if (al != null && al.isAlive())
                    {
                        resolvedType = MetaType.Alliance;
                        return al;
                    }
                }
                resolvedType = MetaType.Kingdom;
                return k;
            }

            if (asset == null) asset = GetMetaAssetByType(mode);
            if (asset == null) return null;

            IMetaObject meta = null;
            if (asset.tile_get_metaobject != null)
            {
                int opt = asset.getZoneOptionState();
                meta = asset.tile_get_metaobject(zone, opt);
                // Fluid visualizer fallback for non-Army modes when zone visualizer hasn't populated yet
                if (meta == null && mode != MetaType.Army && asset.tile_get_metaobject_0 != null)
                {
                    meta = asset.tile_get_metaobject_0(zone);
                }
            }

            if (meta == null) return null;
            NanoObject nano = meta as NanoObject;
            if (nano == null || nano.isRekt() || !meta.isAlive()) return null;

            // Filter wild/neutral kingdoms out of Kingdom/City political fills
            Kingdom asKingdom = meta as Kingdom;
            if (asKingdom != null && (asKingdom.isNeutral() || asKingdom.wild || !asKingdom.isCiv()))
            {
                return null;
            }

            return meta;
        }

        /// <summary>
        /// Extracts display color for an IMetaObject (adds subtle deterministic hue/value variance
        /// for City mode so neighboring cities inside the same kingdom are clearly distinguishable).
        /// </summary>
        public static Color32 GetMetaDisplayColor(IMetaObject meta, MetaType mode)
        {
            if (meta == null) return new Color32(180, 140, 100, 255);
            ColorAsset ca = meta.getColor();
            Color32 col = ca != null ? ca.getColorMain32() : new Color32(180, 140, 100, 255);

            // Harmonious CK3 Vassal Color Tint when a Suzerain is expanded to show Direct Vassals / Counties!
            if (TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready)
            {
                if (mode == MetaType.Kingdom)
                {
                    Kingdom asK = meta as Kingdom;
                    if (asK != null)
                    {
                        if (CK3UprisingEventSystem.IsUprisingKingdom(asK))
                        {
                            return CK3TributarySystem.GetRebelTintColor(col);
                        }
                        Kingdom top = CK3TributarySystem.GetTopSovereign(asK);
                        if (top != null && top != asK)
                        {
                            bool rebelling = CK3TributarySystem.IsRebellingAgainstLiege(asK);
                            if (rebelling || CK3TributarySystem.ExpandedRealmIds.Contains(top.id))
                            {
                                Color32 vCol = CK3TributarySystem.GetHarmoniousVassalColor(top, asK.id);
                                return rebelling ? CK3TributarySystem.GetRebelTintColor(vCol) : vCol;
                            }
                        }
                    }
                    else if (meta is City asC && asC.kingdom != null && CK3TributarySystem.ExpandedCityKingdomIds.Contains(asC.kingdom.id))
                    {
                        return CK3TributarySystem.GetHarmoniousVassalColor(asC.kingdom, asC.id);
                    }
                }
            }

            if (mode == MetaType.City)
            {
                NanoObject nano = meta as NanoObject;
                long id = nano != null ? nano.id : 0;
                float h, s, v;
                Color.RGBToHSV((Color)col, out h, out s, out v);
                uint hash = (uint)((id * 2654435761L) ^ (id >> 13));
                float hShift = (((hash & 255u) / 255.0f) - 0.5f) * 0.10f;
                float vShift = ((((hash >> 8) & 255u) / 255.0f) - 0.5f) * 0.22f;
                h = (h + hShift + 1.0f) % 1.0f;
                v = Mathf.Clamp(v + vShift, 0.32f, 0.96f);
                Color varied = Color.HSVToRGB(h, Mathf.Clamp(s, 0.25f, 0.95f), v);
                return (Color32)varied;
            }

            return col;
        }

        /// <summary>
        /// Programmatically switches WorldBox's native MapMode (100% bidirectional sync with vanilla Tab!).
        /// </summary>
        public static void SwitchMapMode(MetaType targetMode)
        {
            if (World.world == null) return;
            CK3InstitutionSystem.SetCustomMode(CustomMapMode.None);

            // Clear any force_zone_when_selected NanoObject so user's Quick Bar switch always takes effect immediately
            if (SelectedObjects.isNanoObjectSet())
            {
                SelectedObjects.unselectNanoObject();
            }

            if (targetMode == MetaType.None)
            {
                PowerLibrary.disableAllOtherMapModes(string.Empty);
                PlayerConfig.setOptionBool("map_layers", false);
            }
            else
            {
                MetaTypeAsset asset = GetMetaAssetByType(targetMode);
                if (asset == null) return;

                PowerLibrary.disableAllOtherMapModes(asset.power_option_zone_id);
                PlayerConfig.setOptionBool("map_layers", true);
                PlayerConfig.setOptionBool(asset.option_id, true);
            }

            PlayerConfig.saveData();
            if (World.world.selected_buttons != null)
            {
                World.world.selected_buttons.checkToggleIcons();
            }
            if (World.world.zone_calculator != null)
            {
                World.world.zone_calculator.clearCurrentDrawnZones();
            }
            World.world.resetRedrawTimer();

            if (PaperMapRenderer.Instance != null)
            {
                PaperMapRenderer.Instance.ForcePoliticalRefresh();
            }
            if (CK3MapNameRenderer.Instance != null)
            {
                CK3MapNameRenderer.Instance.MarkDirty();
            }
        }

        public static void SetCustomSelectionHighlight(long metaId, int keyType)
        {
            _selectedMetaId = metaId;
            _selectedMetaType = (MetaType)keyType;
            if (PaperMapRenderer.Instance != null)
            {
                PaperMapRenderer.Instance.UpdateHighlightTexture();
            }
        }

        /// <summary>
        /// CK3-grade click-to-select on Paper Map & zoomed-out political view (called from PlayerControl.checkClickTouchInspectSelect Prefix).
        /// Returns true if handled (suppresses vanilla fallback), false to let vanilla handle close-up unit clicks or powers.
        /// </summary>
        public static bool TryHandleMapClickSelect(PlayerControl pc)
        {
            if (!TabletopConfig.Enabled || World.world == null || pc == null) return false;

            // Unified Click-on-Map Kingdom Picker intercept (highest priority!)
            if (CK3MapPickerSystem.IsPicking)
            {
                if (!Input.GetMouseButtonUp(0)) return true;
                if (MoveCamera.camera_drag_activated || pc.already_used_zoom || pc.already_used_camera_drag) return true;
                if (pc.isOverUI()) return true;
                WorldTile pickTile = pc.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                if (pickTile != null && pickTile.zone != null && pickTile.zone.city != null && pickTile.zone.city.isAlive())
                {
                    Kingdom pickedK = pickTile.zone.city.kingdom;
                    if (pickedK != null && pickedK.isAlive() && pickedK.isCiv() && !pickedK.wild)
                    {
                        CK3MapPickerSystem.CompletePick(pickedK);
                        return true;
                    }
                }
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("请点击带有城邑的文明王国（右键/ESC取消）", "Click a civilized kingdom tile."));
                return true;
            }

            // Dedicated De Jure Title Window intercept: whenever ANY De Jure map mode (伯/公/王/帝/霸) is active,
            // clicking on the map (at ANY zoom!) opens the dedicated CK3 De Jure Title Window instead of CityWindow/KingdomWindow!
            CustomMapMode activeCustom = CK3InstitutionSystem.ActiveCustomMode;
            if (CK3InstitutionSystem.IsDeJureMapMode(activeCustom))
            {
                // Always consume clicks over our IMGUI Title/Governance/QuickBar panels so vanilla never opens CityWindow underneath!
                if (CK3InstitutionPanelUI.IsPointerOverPanel() || IsPointerOverQuickBar()) return true;
                if (World.world.isAnyPowerSelected() && (World.world.selected_power == null || !World.world.selected_power.allow_unit_selection))
                {
                    return false;
                }
                if (!Input.GetMouseButtonUp(0)) return false;
                if (MoveCamera.camera_drag_activated || pc.already_used_zoom || pc.already_used_camera_drag) return false;
                if (pc.isOverUI() || ScrollWindow.isWindowActive()) return false;
                if (pc.inspect_timer_click > 0.25f) return false;
                if (MoveCamera.inSpectatorMode() || ControllableUnit.isControllingUnit()) return false;

                WorldTile djTile = pc.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                if (djTile != null && djTile.zone != null)
                {
                    int djTier, djIdx, djKeyType;
                    if (CK3InstitutionSystem.ResolveDeJureAtZone(djTile.zone, activeCustom, out djTier, out djIdx, out djKeyType))
                    {
                        SetCustomSelectionHighlight(djIdx + 1, djKeyType);
                        CK3InstitutionPanelUI.OpenDeJureTitleWindow(djTier, djIdx);
                        return true;
                    }
                }
                // Suppress vanilla CityWindow/KingdomWindow even when clicking empty sea in De Jure map mode
                return true;
            }

            if (activeCustom == CustomMapMode.Government || activeCustom == CustomMapMode.VassalProvince)
            {
                if (CK3InstitutionPanelUI.IsPointerOverPanel() || IsPointerOverQuickBar()) return true;
                if (World.world.isAnyPowerSelected() && (World.world.selected_power == null || !World.world.selected_power.allow_unit_selection)) return false;
                if (!Input.GetMouseButtonUp(0)) return false;
                if (MoveCamera.camera_drag_activated || pc.already_used_zoom || pc.already_used_camera_drag) return false;
                if (pc.isOverUI() || ScrollWindow.isWindowActive() || pc.inspect_timer_click > 0.25f) return false;
                if (MoveCamera.inSpectatorMode() || ControllableUnit.isControllingUnit()) return false;

                WorldTile govTile = pc.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                if (govTile != null && govTile.zone != null && govTile.zone.city != null && govTile.zone.city.isAlive()
                    && govTile.zone.city.kingdom != null && govTile.zone.city.kingdom.isAlive() && govTile.zone.city.kingdom.isCiv())
                {
                    CK3GovernanceNativeWindow.Open(govTile.zone.city.kingdom, govTile.zone.city);
                    return true;
                }
                return true;
            }

            if (activeCustom == CustomMapMode.Ethnicity || activeCustom == CustomMapMode.CultureSphere || activeCustom == CustomMapMode.Script)
            {
                if (CK3InstitutionPanelUI.IsPointerOverPanel() || IsPointerOverQuickBar()) return true;
                if (World.world.isAnyPowerSelected() && (World.world.selected_power == null || !World.world.selected_power.allow_unit_selection)) return false;
                if (!Input.GetMouseButtonUp(0)) return false;
                if (MoveCamera.camera_drag_activated || pc.already_used_zoom || pc.already_used_camera_drag) return false;
                if (pc.isOverUI() || ScrollWindow.isWindowActive() || pc.inspect_timer_click > 0.25f) return false;
                if (MoveCamera.inSpectatorMode() || ControllableUnit.isControllingUnit()) return false;

                WorldTile ecTile = pc.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
                if (ecTile != null && ecTile.zone != null && ecTile.zone.city != null && ecTile.zone.city.isAlive())
                {
                    City city = ecTile.zone.city;
                    Kingdom k = city.kingdom;
                    NanoObject targetObj = (k != null && k.isAlive() && k.isCiv() && !k.wild) ? (NanoObject)k : (NanoObject)city;
                    MetaTypeAsset ecInspectAsset = (targetObj is Kingdom) ? MetaTypeLibrary.kingdom : MetaTypeLibrary.city;
                    long ck;
                    string cn;
                    Color32 cc;
                    if (CK3InstitutionSystem.TryResolveZone(ecTile.zone, activeCustom, out ck, out cn, out cc))
                    {
                        SetCustomSelectionHighlight(ck >> 5, (int)(ck & 31L));
                    }
                    if (ecInspectAsset != null)
                    {
                        if (VanillaTabToggleController.ShouldCollapseVanillaBottomBar())
                        {
                            if (ecInspectAsset.set_selected != null) ecInspectAsset.set_selected(targetObj);
                            SelectedObjects.setNanoObject(targetObj);
                            if (!string.IsNullOrEmpty(ecInspectAsset.window_name)) ScrollWindow.showWindow(ecInspectAsset.window_name);
                        }
                        else
                        {
                            ecInspectAsset.selectAndInspect(targetObj, pFromNameplate: true, pCheckNameplate: false);
                        }
                    }
                    return true;
                }
                return false;
            }

            // Even outside De Jure mapmodes, consume clicks over an open De Jure Title Window / F6 panel
            if (CK3InstitutionPanelUI.IsPointerOverPanel() || IsPointerOverQuickBar()) return true;

            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            if (paperLerp < 0.42f && !MapBox.isRenderMiniMap())
            {
                return false; // Close-up 3D terrain: preserve vanilla unit/building clicking!
            }

            if (World.world.isAnyPowerSelected() && (World.world.selected_power == null || !World.world.selected_power.allow_unit_selection))
            {
                return false;
            }
            if (!Input.GetMouseButtonUp(0)) return false;
            if (MoveCamera.camera_drag_activated || pc.already_used_zoom || pc.already_used_camera_drag) return false;
            if (pc.isOverUI() || ScrollWindow.isWindowActive()) return false;
            if (pc.inspect_timer_click > 0.22f) return false;
            if (MoveCamera.inSpectatorMode() || ControllableUnit.isControllingUnit()) return false;

            WorldTile tile = pc.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
            if (tile == null || tile.zone == null) return false;

            // CK3 No-Ctrl Hierarchy Expansion:
            //   - Plain Double-Click (NO Ctrl needed!) OR Ctrl/Shift+Left-Click progressively expands:
            //     Overall Sovereign -> Direct Vassals + Royal Domain -> Individual Counties/Cities!
            if (TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready)
            {
                bool modHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                            || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                long zKey = (tile.zone.city != null && tile.zone.city.kingdom != null && tile.zone.city.kingdom.isCiv())
                    ? tile.zone.city.kingdom.id
                    : (tile.zone.city != null ? tile.zone.city.id : 0L);
                float now = Time.unscaledTime;
                bool isDoubleClick = zKey == _lastClickZoneKey && (now - _lastClickTime) <= 0.38f;
                _lastClickTime = isDoubleClick ? -10f : now;
                _lastClickZoneKey = zKey;

                // Double-click empty land / sea -> collapse all expanded vassal & county hierarchies (CK3 UX!)
                if (isDoubleClick && zKey == 0L)
                {
                    if (CK3TributarySystem.TotalExpandedCount > 0)
                    {
                        CK3TributarySystem.CollapseAllExpansions();
                        if (TabletopControlUI.Instance != null)
                            TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("▲ 已收起全部展开层级", "Collapsed all expanded hierarchies"));
                        return true;
                    }
                    return false;
                }

                if (modHeld || isDoubleClick)
                {
                    string expMsg;
                    if (CK3TributarySystem.ToggleExpandRealmAtZone(tile.zone, out expMsg))
                    {
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(expMsg))
                            TabletopControlUI.Instance.ShowToast(expMsg);
                        return true;
                    }
                }
            }

            MetaTypeAsset activeAsset;
            MetaType activeMode = GetEffectivePoliticalMode(out activeAsset);
            if (activeMode == MetaType.None || activeAsset == null)
            {
                // Even in pure Terrain paper mode, clicking a settled realm sensibly inspects its Kingdom!
                activeMode = MetaType.Kingdom;
                activeAsset = MetaTypeLibrary.kingdom;
            }

            MetaType resolvedType;
            IMetaObject meta = ResolveZoneMetaObject(tile.zone, activeMode, activeAsset, out resolvedType);
            if (meta == null) return false;

            NanoObject target = meta as NanoObject;
            if (target == null || target.isRekt()) return false;

            MetaTypeAsset inspectAsset = GetMetaAssetByType(resolvedType) ?? activeAsset;
            if (inspectAsset == null) return false;

            // Update selection highlight immediately via tiny 18KB _HighlightTex (<0.03ms!)
            _selectedMetaId = target.id;
            _selectedMetaType = resolvedType;
            if (PaperMapRenderer.Instance != null)
            {
                PaperMapRenderer.Instance.UpdateHighlightTexture();
            }

            if (VanillaTabToggleController.ShouldCollapseVanillaBottomBar())
            {
                // Wanguo HUD active: clicking a kingdom/city on the map opens the Wanguo left drawer in PURE OBSERVER mode
                // (never auto-assumes Lord Mode, and avoids popping up cramped vanilla green-stone KingdomWindow!)
                if (inspectAsset.set_selected != null)
                {
                    inspectAsset.set_selected(target);
                }
                SelectedObjects.setNanoObject(target);

                if (!string.IsNullOrEmpty(inspectAsset.window_name))
                {
                    ScrollWindow.showWindow(inspectAsset.window_name);
                }
            }
            else
            {
                // Bottom toolbar is expanded: invoke native WorldBox selectAndInspect (shows bottom card; second click or Shift opens full window)
                inspectAsset.selectAndInspect(target, pFromNameplate: true, pCheckNameplate: false);
            }

            return true;
        }

        /// <summary>
        /// CK3-grade hover highlight + native WorldBox tooltip on Paper Map (called from CursorTooltipHelper.updateMapTooltip Prefix).
        /// Returns true if this method took over tooltip evaluation and wrote `tooltipShown`.
        /// </summary>
        public static bool TryUpdatePaperMapHoverAndTooltip(out bool tooltipShown)
        {
            tooltipShown = false;
            if (!TabletopConfig.Enabled || World.world == null) return false;

            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            if (paperLerp < 0.42f && !MapBox.isRenderMiniMap())
            {
                // Close/mid 3D terrain: keep live hover glow (updated in Update()) while letting vanilla handle unit/tile tooltips!
                return false;
            }

            if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.None)
            {
                // Custom modes (De Jure / Government) use the compact HUD badge instead of native tooltips
                return true;
            }

            if (ScrollWindow.isWindowActive() || MoveCamera.camera_drag_run ||
                World.world.isOverUI() || World.world.isAnyPowerSelected())
            {
                ClearHover();
                return false;
            }

            WorldTile tile = World.world.getMouseTilePosCachedFrame();
            if (tile == null || tile.zone == null)
            {
                ClearHover();
                return true;
            }

            MetaTypeAsset activeAsset;
            MetaType activeMode = GetEffectivePoliticalMode(out activeAsset);
            if (activeMode == MetaType.None || activeAsset == null)
            {
                activeMode = MetaType.Kingdom;
                activeAsset = MetaTypeLibrary.kingdom;
            }

            MetaType resolvedType;
            IMetaObject meta = ResolveZoneMetaObject(tile.zone, activeMode, activeAsset, out resolvedType);
            if (meta == null)
            {
                ClearHover();
                return true;
            }

            NanoObject nano = meta as NanoObject;
            long newHoverId = nano != null ? nano.id : 0;
            if (newHoverId != _hoveredMetaId || resolvedType != _hoveredMetaType)
            {
                _hoveredMetaId = newHoverId;
                _hoveredMetaType = resolvedType;
                _tooltipDebounceTimer = 0.08f;
                if (PaperMapRenderer.Instance != null)
                {
                    PaperMapRenderer.Instance.UpdateHighlightTexture();
                }
            }

            if (!PlayerConfig.optionBoolEnabled("tooltip_zones"))
            {
                return true;
            }

            if (_tooltipDebounceTimer > 0.0f)
            {
                _tooltipDebounceTimer -= Time.unscaledDeltaTime;
                tooltipShown = true; // keep previous tooltip stable during micro-debounce
                return true;
            }

            MetaTypeAsset tipAsset = GetMetaAssetByType(resolvedType) ?? activeAsset;
            if (tipAsset != null && tipAsset.check_cursor_tooltip != null)
            {
                tooltipShown = tipAsset.check_cursor_tooltip(tile.zone, tipAsset, tipAsset.getZoneOptionState());
            }
            return true;
        }

        // =====================================================================
        // Bottom-Right CK3-Style Antique MapMode Quick Bar (bidirectionally synced!)
        // =====================================================================
        private static int VisibleQuickModeCount()
        {
            bool inst = TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready;
            int n = 0;
            for (int i = 0; i < QuickModes.Length; i++)
            {
                if (QuickModes[i].CustomKind != 0 && !inst) continue;
                n++;
            }
            return n;
        }

        private static float QuickItemWidth(QuickModeItem item)
        {
            if (item.CustomKind == 1) return 60.0f;
            if (item.CustomKind == 7) return 50.0f;
            if (item.CustomKind == 6 || item.CustomKind == 8) return 44.0f;
            return 42.0f;
        }

        private RectTransform _populationText;
        private readonly Vector3[] _populationCorners = new Vector3[4];
        private int _nextPanelLookup;

        private Rect GetQuickBarRect()
        {
            const float gap = 3.0f;
            const float padX = 6.0f;
            const float barH = 30.0f;
            bool inst = TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready;
            float totalW = padX * 2.0f - gap;
            for (int i = 0; i < QuickModes.Length; i++)
            {
                if (QuickModes[i].CustomKind != 0 && !inst) continue;
                totalW += QuickItemWidth(QuickModes[i]) + gap;
            }
            float x = Screen.width - totalW - 10.0f;

            // Tuck neatly at bottom-right when vanilla toolbar is collapsed; shift cleanly above toolbar when expanded!
            bool collapsed = VanillaTabToggleController.ShouldCollapseVanillaBottomBar();
            const float lift = 12.0f;
            float y = Screen.height - barH - (collapsed ? 8.0f : 126.0f) - lift;
            // The native UI scales separately from IMGUI. Leave a gap above
            // the actual population figure, including at non-default UI scales.
            if (!collapsed && CanvasMain.isBottomBarShowing())
            {
                if (_populationText == null && Time.frameCount >= _nextPanelLookup)
                {
                    var panel = FindObjectOfType<UiPanelInfo>();
                    if (panel != null && panel.population_value != null)
                        _populationText = panel.population_value.rectTransform;
                    _nextPanelLookup = Time.frameCount + 60;
                }
                if (_populationText != null && _populationText.gameObject.activeInHierarchy)
                {
                    _populationText.GetWorldCorners(_populationCorners);
                    Vector2 topRight = RectTransformUtility.WorldToScreenPoint(null, _populationCorners[2]);
                    if (topRight.x > x && topRight.y > 0 && topRight.y < Screen.height * .5f)
                        y = Mathf.Min(y, Screen.height - topRight.y - barH - 5f);
                }
            }
            return new Rect(x, y, totalW, barH);
        }

        public static bool IsPointerOverQuickBar()
        {
            if (Instance == null || !TabletopConfig.Enabled || CK3NativeEngine.IsActive) return false;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return false;
            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (Instance._hierBarRect.width > 1f && Instance._hierBarRect.Contains(guiPos)) return true;
            return Instance.GetQuickBarRect().Contains(guiPos);
        }

        public static bool OverlapsQuickBar(Rect guiRect)
        {
            if (Instance == null || !TabletopConfig.Enabled || CK3NativeEngine.IsActive) return false;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return true;
            if (Instance._hierBarRect.width > 1f && Instance._hierBarRect.Overlaps(guiRect)) return true;
            return Instance.GetQuickBarRect().Overlaps(guiRect);
        }

        private static float _lastClickTime = -10f;
        private static long _lastClickZoneKey;
        private GUIContent[] _quickModeContents;
        private Rect _hierBarRect;

        private void OnGUI()
        {
            if (CK3NativeEngine.IsActive || !TabletopConfig.Enabled || World.world == null) return;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return;

            EnsureStyles();

            Rect barRect = GetQuickBarRect();
            GUI.Box(barRect, GUIContent.none, _barStyle);

            MetaTypeAsset unused;
            MetaType currentMode = GetEffectivePoliticalMode(out unused);
            CustomMapMode customMode = CK3InstitutionSystem.ActiveCustomMode;
            bool inst = TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready;

            const float gap = 3.0f;
            float x = barRect.x + 6.0f;
            float y = barRect.y + 4.0f;
            float h = barRect.height - 8.0f;

            for (int i = 0; i < QuickModes.Length; i++)
            {
                QuickModeItem item = QuickModes[i];
                if (item.CustomKind != 0 && !inst) continue;

                bool isActive;
                GUIContent content = _quickModeContents[i];
                if (item.CustomKind == 1)
                {
                    isActive = CK3InstitutionSystem.IsDeJureMapMode(customMode);
                    int djLabelIdx = 0;
                    if (customMode == CustomMapMode.DeJureCounty) djLabelIdx = 1;
                    else if (customMode == CustomMapMode.DeJureMarquessate) djLabelIdx = 2;
                    else if (customMode == CustomMapMode.DeJureDuchy) djLabelIdx = 3;
                    else if (customMode == CustomMapMode.DeJureKingdom) djLabelIdx = 4;
                    else if (customMode == CustomMapMode.DeJureEmpire) djLabelIdx = 5;
                    else if (customMode == CustomMapMode.DeJureHegemony) djLabelIdx = 6;
                    content = _deJureContents[djLabelIdx];
                }
                else if (item.CustomKind == 2)
                {
                    isActive = customMode == CustomMapMode.Government;
                }
                else if (item.CustomKind == 3)
                {
                    isActive = customMode == CustomMapMode.VassalProvince;
                }
                else if (item.CustomKind == 4)
                {
                    isActive = customMode == CustomMapMode.SuccessionPreview;
                }
                else if (item.CustomKind == 6)
                {
                    isActive = customMode == CustomMapMode.Ethnicity
                            || (customMode == CustomMapMode.Replay && CK3MapReplaySystem.ReplayLayer == CK3MapReplaySystem.LayerEthnicity);
                }
                else if (item.CustomKind == 7)
                {
                    bool replayCult = customMode == CustomMapMode.Replay && CK3MapReplaySystem.ReplayLayer == CK3MapReplaySystem.LayerCulture;
                    isActive = customMode == CustomMapMode.CultureSphere || replayCult;
                    int cIdx = customMode == CustomMapMode.CultureSphere ? (CK3InstitutionSystem.CultureSphereSubMode == 1 ? 2 : 1) : 0;
                    content = _cultureSphereContents[cIdx];
                }
                else if (item.CustomKind == 8)
                {
                    isActive = customMode == CustomMapMode.Script;
                }
                else
                {
                    isActive = (customMode == CustomMapMode.None && currentMode == item.Mode)
                            || (customMode == CustomMapMode.Replay && item.Mode == MetaType.Kingdom && CK3MapReplaySystem.ReplayLayer == CK3MapReplaySystem.LayerPolitical);
                }

                float w = QuickItemWidth(item);
                if (GUI.Button(new Rect(x, y, w, h), content, isActive ? _activeBtnStyle : _btnStyle))
                {
                    if (CK3MapReplaySystem.IsReplaying)
                    {
                        if (item.CustomKind == 0 && item.Mode == MetaType.Kingdom)
                        {
                            CK3MapReplaySystem.SetReplayLayer(CK3MapReplaySystem.LayerPolitical);
                        }
                        else if (item.CustomKind == 7)
                        {
                            CK3MapReplaySystem.SetReplayLayer(CK3MapReplaySystem.LayerCulture);
                        }
                        else if (item.CustomKind == 6)
                        {
                            CK3MapReplaySystem.SetReplayLayer(CK3MapReplaySystem.LayerEthnicity);
                        }
                        else
                        {
                            // Live-only mapmode clicked during replay: pause playback & let user inspect live layer;
                            // clicking "继续回放", dragging timeline, stepping, or pressing Space seamlessly resumes Replay!
                            CK3MapReplaySystem.SetPlaying(false);
                            if (item.CustomKind == 1) CK3InstitutionSystem.CycleDeJureMode();
                            else if (item.CustomKind == 2) CK3InstitutionSystem.ToggleGovernmentMode();
                            else if (item.CustomKind == 3) CK3InstitutionSystem.ToggleVassalProvinceMode();
                            else if (item.CustomKind == 4) CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                            else if (item.CustomKind == 8) CK3InstitutionSystem.ToggleScriptMode();
                            else SwitchMapMode(item.Mode);
                        }
                    }
                    else
                    {
                        if (item.CustomKind == 1) CK3InstitutionSystem.CycleDeJureMode();
                        else if (item.CustomKind == 2) CK3InstitutionSystem.ToggleGovernmentMode();
                        else if (item.CustomKind == 3) CK3InstitutionSystem.ToggleVassalProvinceMode();
                        else if (item.CustomKind == 4) CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                        else if (item.CustomKind == 6) CK3InstitutionSystem.ToggleEthnicityMode();
                        else if (item.CustomKind == 7) CK3InstitutionSystem.CycleCultureSphereMode();
                        else if (item.CustomKind == 8) CK3InstitutionSystem.ToggleScriptMode();
                        else SwitchMapMode(item.Mode);
                    }
                }
                x += w + gap;
            }

            // CK3 No-Ctrl Interactive Hierarchy Breadcrumb Bar (select Overall Realm, Expand Vassals, OR Royal Domain!)
            _hierBarRect = Rect.zero;
            if (inst)
            {
                DrawHierarchyBreadcrumbBar(barRect);
            }
        }

        private void DrawHierarchyBreadcrumbBar(Rect barRect)
        {
            Kingdom selK = null;
            NanoObject sel = SelectedObjects.getSelectedNanoObject();
            if (sel is Kingdom sk && sk.isAlive() && sk.isCiv()) selK = sk;
            else if (sel is City sc && sc.isAlive() && sc.kingdom != null && sc.kingdom.isCiv()) selK = sc.kingdom;
            else if (_hoveredMetaType == MetaType.Kingdom && _hoveredMetaId > 0 && World.world.kingdoms != null)
            {
                Kingdom hk = World.world.kingdoms.get(_hoveredMetaId);
                if (hk != null && hk.isAlive() && hk.isCiv()) selK = hk;
            }
            else if (_hoveredMetaType == MetaType.City && _hoveredMetaId > 0 && World.world.cities != null)
            {
                City hc = World.world.cities.get(_hoveredMetaId);
                if (hc != null && hc.isAlive() && hc.kingdom != null && hc.kingdom.isCiv()) selK = hc.kingdom;
            }

            int expTotal = CK3TributarySystem.TotalExpandedCount;
            if (selK == null && expTotal == 0) return;

            Kingdom topK = selK != null ? CK3TributarySystem.GetTopSovereign(selK) : null;
            int vCount = topK != null ? CK3TributarySystem.CountTributaries(topK) : 0;
            bool topExpanded = topK != null && CK3TributarySystem.ExpandedRealmIds.Contains(topK.id);
            bool cityExpanded = selK != null && CK3TributarySystem.ExpandedCityKingdomIds.Contains(selK.id);
            bool hasDomainDrill = selK != null && selK.countCities() >= 2;

            float bw = selK != null ? 430f : 230f;
            float bh = 28f;
            float bx = Screen.width - bw - 10f;
            float by = barRect.y - bh - 5f;
            _hierBarRect = new Rect(bx, by, bw, bh);
            GUI.Box(_hierBarRect, GUIContent.none, _barStyle);

            float cx = _hierBarRect.x + 6f;
            float cy = _hierBarRect.y + 3f;
            float ch = bh - 6f;

            if (selK != null && topK != null)
            {
                string topShort = topK.name.Length > 6 ? topK.name.Substring(0, 6) : topK.name;
                // 1. Overall Top Sovereign button (from the whole!)
                float w1 = 104f;
                if (GUI.Button(new Rect(cx, cy, w1, ch), "整体: " + topShort, !topExpanded && !cityExpanded ? _activeBtnStyle : _btnStyle))
                {
                    CK3TributarySystem.ExpandedRealmIds.Remove(topK.id);
                    CK3TributarySystem.ExpandedCityKingdomIds.Remove(topK.id);
                    CK3InstitutionSystem.NotifyExternalStateChanged();
                    SelectedMetas.selected_kingdom = topK;
                    SelectedObjects.setNanoObject(topK);
                }
                cx += w1 + 3f;

                // 2. Expand/Collapse Direct Vassals button (NO Ctrl!)
                if (vCount > 0)
                {
                    float w2 = 98f;
                    string vLbl = topExpanded ? string.Format("收起封臣({0})", vCount) : string.Format("展开封臣({0})", vCount);
                    if (GUI.Button(new Rect(cx, cy, w2, ch), vLbl, topExpanded ? _activeBtnStyle : _btnStyle))
                    {
                        if (topExpanded) CK3TributarySystem.ExpandedRealmIds.Remove(topK.id);
                        else CK3TributarySystem.ExpandedRealmIds.Add(topK.id);
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                    }
                    cx += w2 + 3f;
                }

                // 3. Pick Royal Domain directly button (focus capital + drill into domain cities!)
                if (hasDomainDrill)
                {
                    float w3 = 90f;
                    string dLbl = cityExpanded ? "收起直辖" : "直辖领地";
                    if (GUI.Button(new Rect(cx, cy, w3, ch), dLbl, cityExpanded ? _activeBtnStyle : _btnStyle))
                    {
                        if (cityExpanded)
                        {
                            CK3TributarySystem.ExpandedCityKingdomIds.Remove(selK.id);
                        }
                        else
                        {
                            if (topK != selK) CK3TributarySystem.ExpandedRealmIds.Add(topK.id);
                            CK3TributarySystem.ExpandedCityKingdomIds.Add(selK.id);
                            if (selK.capital != null && World.world.move_camera != null)
                                World.world.move_camera.focusOn(selK.capital.city_center);
                        }
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                    }
                    cx += w3 + 3f;
                }

                // 4. Open native Governance window for current realm/vassal directly
                float w4 = 60f;
                if (cx + w4 < _hierBarRect.xMax - 4f && GUI.Button(new Rect(cx, cy, w4, ch), "体制", _btnStyle))
                {
                    CK3GovernanceNativeWindow.Open(selK, selK.capital);
                    cx += w4 + 3f;
                }
            }

            if (expTotal > 0)
            {
                float wc = Mathf.Max(54f, _hierBarRect.xMax - cx - 6f);
                if (GUI.Button(new Rect(cx, cy, wc, ch), selK != null ? "全收" : string.Format("收起全部展开({0})", expTotal), _activeBtnStyle))
                {
                    CK3TributarySystem.CollapseAllExpansions();
                }
            }
        }

        private GUIContent[] _deJureContents;
        private GUIContent[] _cultureSphereContents;

        private void EnsureStyles()
        {
            if (_stylesInitialized) return;
            _stylesInitialized = true;

            _deJureContents = new GUIContent[DeJureLabels.Length];
            for (int i = 0; i < DeJureLabels.Length; i++)
            {
                _deJureContents[i] = new GUIContent(DeJureLabels[i]);
            }

            _cultureSphereContents = new GUIContent[CultureSphereLabels.Length];
            for (int i = 0; i < CultureSphereLabels.Length; i++)
            {
                _cultureSphereContents[i] = new GUIContent(CultureSphereLabels[i]);
            }

            _quickModeContents = new GUIContent[QuickModes.Length];
            for (int i = 0; i < QuickModes.Length; i++)
            {
                _quickModeContents[i] = new GUIContent(QuickModes[i].Label);
            }

            _barBgTex = MakeBorderedTex(new Color(0.11f, 0.08f, 0.055f, 0.90f), new Color(0.68f, 0.52f, 0.26f, 0.85f));
            _btnNormalTex = MakeBorderedTex(new Color(0.19f, 0.13f, 0.09f, 0.90f), new Color(0.48f, 0.36f, 0.18f, 0.72f));
            _btnHoverTex = MakeBorderedTex(new Color(0.30f, 0.21f, 0.13f, 0.96f), new Color(0.86f, 0.70f, 0.38f, 0.95f));
            _btnActiveTex = MakeBorderedTex(new Color(0.50f, 0.34f, 0.15f, 0.98f), new Color(0.98f, 0.82f, 0.44f, 1.0f));

            _barStyle = new GUIStyle(GUI.skin.box);
            _barStyle.normal.background = _barBgTex;
            _barStyle.border = new RectOffset(2, 2, 2, 2);

            _btnStyle = new GUIStyle(GUI.skin.button);
            _btnStyle.normal.background = _btnNormalTex;
            _btnStyle.hover.background = _btnHoverTex;
            _btnStyle.active.background = _btnActiveTex;
            _btnStyle.normal.textColor = new Color(0.92f, 0.86f, 0.74f, 1.0f);
            _btnStyle.hover.textColor = Color.white;
            _btnStyle.active.textColor = Color.white;
            _btnStyle.fontSize = 11;
            _btnStyle.alignment = TextAnchor.MiddleCenter;
            _btnStyle.padding = new RectOffset(1, 1, 1, 1);

            _activeBtnStyle = new GUIStyle(_btnStyle);
            _activeBtnStyle.normal.background = _btnActiveTex;
            _activeBtnStyle.hover.background = _btnActiveTex;
            _activeBtnStyle.normal.textColor = new Color(1.0f, 0.97f, 0.86f, 1.0f);
            _activeBtnStyle.fontStyle = FontStyle.Bold;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int size = 8;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = (x == 0 || y == 0 || x == size - 1 || y == size - 1);
                    tex.SetPixel(x, y, isBorder ? border : fill);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
