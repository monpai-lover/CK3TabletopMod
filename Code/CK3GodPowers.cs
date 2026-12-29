using System;
using System.IO;
using NeoModLoader.General;
using UnityEngine;
using Inst = CK3TabletopMod.CK3InstitutionSystem;

namespace CK3TabletopMod
{
    // Uses the game's own active-power selection and tile hit-testing. No competing
    // click interception, and no direct changes to city or kingdom ownership.
    public sealed partial class CK3GodPowers : MonoBehaviour
    {
        private const string BorderId = "ck3_edit_borders";
        private const string HorseId = "ck3_spawn_horse";
        private static CK3GodPowers instance;
        private Texture2D icons;
        private Sprite borderIcon, horseIcon;
        private PowerButton borderButton, horseButton;
        private GodPower borderPower, horsePower;
        private float nextAttempt;
        private bool loggedError;
        private bool editing;
        private MapStats world;
        private CustomMapMode previousMode;
        private int tier, radius;
        private int selected = -1;
        private BorderTool tool;
        private CK3BorderPlan plan;
        private string feedback = string.Empty;
        private int suppressThrough = -1;

        internal static Sprite HorseIcon { get { return instance != null ? instance.horseIcon : null; } }

        private void Awake() { instance = this; }

        private void OnDestroy()
        {
            if (instance != this) return;
            Finish(false);
            instance = null;
            ReleaseIcon(BorderId, borderIcon);
            ReleaseIcon(HorseId, horseIcon);
            if (borderIcon != null) Destroy(borderIcon);
            if (horseIcon != null) Destroy(horseIcon);
            if (icons != null) Destroy(icons);
            if (previewInk != null) Destroy(previewInk);
        }

        private static void ReleaseIcon(string id, Sprite icon)
        {
            var sprites = SpriteTextureLoader._cached_sprites;
            string path = "ui/Icons/" + id;
            Sprite cached;
            if (sprites != null && sprites.TryGetValue(path, out cached) && ReferenceEquals(cached, icon))
                sprites.Remove(path);
        }

        private void LoadIcons()
        {
            if (icons != null) return;
            var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            string file = Path.Combine(Main.ModFolderPath, "Data", "CK3Powers.png");
            if (!File.Exists(file) || !atlas.LoadImage(File.ReadAllBytes(file)) ||
                atlas.width != 64 || atlas.height != 32)
            {
                Destroy(atlas);
                throw new InvalidDataException("Missing 64x32 Data/CK3Powers.png");
            }
            atlas.filterMode = FilterMode.Point;
            atlas.wrapMode = TextureWrapMode.Clamp;
            icons = atlas;
            borderIcon = Sprite.Create(atlas, new Rect(0, 0, 32, 32), new Vector2(.5f, .5f), 1f);
            horseIcon = Sprite.Create(atlas, new Rect(32, 0, 32, 32), new Vector2(.5f, .5f), 1f);
            borderIcon.name = BorderId;
            horseIcon.name = HorseId;
        }

        private static GodPower Register(string id, Sprite sprite, PowerAction action)
        {
            GodPower power = AssetManager.powers.get(id);
            bool add = power == null;
            if (add) power = new GodPower { id = id, name = id };
            power.type = PowerActionType.PowerSpecial;
            power.sprite_icon = sprite;
            power.path_icon = id;
            // GodPower.getIconSprite reads this path even if sprite_icon is set.
            SpriteTextureLoader._cached_sprites["ui/Icons/" + id] = sprite;
            power.click_power_action = action;
            // These are discrete clicks. PlayerControl subtracts simulation time
            // from a positive interval only on clicks, so it can stall on pause.
            power.click_interval = 0f;
            power.allow_unit_selection = false;
            power.unselect_when_window = true;
            power.show_tool_sizes = false;
            power.hold_action = false;
            power.draw_lines = false;
            power.can_drag_map = true;
            power.surprises_units = false;
            if (add) AssetManager.powers.add(power);
            return power;
        }

        private static PowerButton Attach(PowersTab tab, GodPower power)
        {
            Transform old = tab.transform.Find(power.id);
            PowerButton button = old == null ? null : old.GetComponent<PowerButton>();
            if (button == null)
            {
                button = PowerButtonCreator.CreateGodPowerButton(power.id, power.sprite_icon, tab.transform);
                if (!tab._power_buttons.Contains(button)) PowerButtonCreator.AddButtonToTab(button, tab);
            }
            button.godPower = power;
            if (button.icon != null)
            {
                button.icon.sprite = power.sprite_icon;
                button.icon.overrideSprite = power.sprite_icon;
            }
            return button;
        }

        private void EnsureButtons()
        {
            if (borderButton != null && horseButton != null) return;
            if (AssetManager.powers == null || CanvasMain.instance == null || CanvasMain.instance.canvas_ui == null) return;
            try
            {
                var tab = PowerButtonCreator.GetTab(PowerTabNames.Kingdoms);
                if (tab == null || tab._power_buttons == null) return;
                LoadIcons();
                borderPower = Register(BorderId, borderIcon, EditTile);
                horsePower = Register(HorseId, horseIcon, SpawnHorse);
                borderButton = Attach(tab, borderPower);
                horseButton = Attach(tab, horsePower);
                tab.sortButtons();
            }
            catch (Exception ex)
            {
                if (!loggedError) Debug.LogWarning("[CK3TabletopMod] Could not register map powers. " + ex.Message);
                loggedError = true;
            }
        }

        private static bool Blocked(WorldTile tile)
        {
            return tile == null || tile.zone == null || World.world == null ||
                SmoothLoader.isLoading() || World.world.isOverUI() || ScrollWindow.isWindowActive() ||
                CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying || CK3MapPickerSystem.IsPicking ||
                CK3WanguoModalShell.IsOpen || TabletopControlUI.IsPointerOverControlUI() ||
                MapModeBridge.IsPointerOverQuickBar() || CK3InstitutionPanelUI.IsPointerOverPanel() ||
                CK3LordPlayUI.IsPointerOverUI() || MoveCamera.camera_drag_activated;
        }

        private static bool SpawnHorse(WorldTile tile, GodPower power)
        {
            if (Blocked(tile)) return false;
            string message;
            if (!TabletopConfig.EnableInstitutions)
            {
                CK3FolioUI.Toast(Inst.L("请先启用制度系统。", "Enable institutions first."));
                return false;
            }
            bool ok = CK3Cavalry.TrySpawn(tile, out message);
            CK3FolioUI.Toast(message);
            return ok;
        }

        private static bool EditTile(WorldTile tile, GodPower power)
        {
            if (instance == null || Blocked(tile) || Time.frameCount <= instance.suppressThrough) return false;
            if (!CanEdit())
            {
                CK3FolioUI.Toast(Inst.L("请开启桌面与制度系统，再修订法理。", "Enable tabletop and institutions first."));
                return false;
            }
            if (!instance.editing) instance.Begin(0, -1);
            return instance.Target(tile.zone);
        }

        private static bool CanEdit()
        {
            return World.world != null && World.world.map_stats != null && !SmoothLoader.isLoading() &&
                TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && Inst.Ready &&
                !CK3NativeEngine.IsActive && !CK3MapReplaySystem.IsReplaying && !CK3MapPickerSystem.IsPicking;
        }

        internal static void Open(int initialTier, int index)
        {
            if (!CanEdit() || instance == null || World.world.selected_buttons == null)
            {
                CK3FolioUI.Toast(Inst.L("请在正常地图中启用制度，退出回放和选点后再修界。",
                    "Enable institutions and leave replay or map selection before editing."));
                return;
            }
            instance.EnsureButtons();
            if (instance.borderButton == null || instance.borderPower == null)
            {
                CK3FolioUI.Toast("修界神力尚未就绪，请稍后再试。");
                return;
            }
            CK3DeJureNativeWindow.Close();
            // Use the toolbar's selection path. setSelectedPower edits the
            // power attached to the current button and does nothing with none.
            var selector = World.world.selected_buttons;
            if (selector.selectedButton != instance.borderButton)
                selector.clickPowerButton(instance.borderButton);
            if (World.world.selected_power != instance.borderPower)
            {
                CK3FolioUI.Toast(Inst.L("未能选中修界神力，请从王国工具栏重试。",
                    "Select the border tool from the kingdoms toolbar."));
                return;
            }
            instance.suppressThrough = Time.frameCount + 1;
            instance.Begin(initialTier, index);
        }

        private void Begin(int initialTier, int index)
        {
            if (!editing) previousMode = Inst.ActiveCustomMode;
            editing = true;
            world = World.world.map_stats;
            tier = Mathf.Clamp(initialTier, 0, Inst.TierHegemony);
            selected = index;
            radius = 0;
            tool = selected >= 0 ? BorderTool.Extend : BorderTool.Inspect;
            plan = null;
            feedback = string.Empty;
            Inst.SetCustomMode(Inst.MapModeForTier(tier));
        }

        private void Finish(bool restoreMode)
        {
            if (!editing) return;
            editing = false;
            drawnPlan = plan = null;
            previewShape = null;
            selected = -1;
            feedback = string.Empty;
            if (restoreMode && World.world != null && ReferenceEquals(world, World.world.map_stats) &&
                Inst.ActiveCustomMode == Inst.MapModeForTier(tier)) Inst.SetCustomMode(previousMode);
            world = null;
        }

        private void Deselect()
        {
            Finish(true);
            if (World.world != null && World.world.selected_buttons != null &&
                World.world.selected_power == borderPower) World.world.selected_buttons.unselectAll();
        }

        internal static bool Selection(out int index, out int key)
        {
            index = -1;
            key = 0;
            if (instance == null || !instance.editing || instance.selected < 0) return false;
            index = instance.selected;
            key = Inst.KeyTypeForTier(instance.tier);
            return true;
        }

        private void Update()
        {
            if (World.world == null || SmoothLoader.isLoading())
            {
                Finish(false);
                return;
            }
            if (Time.unscaledTime >= nextAttempt)
            {
                nextAttempt = Time.unscaledTime + 2f;
                EnsureButtons();
            }
            bool armed = borderPower != null && World.world.selected_power == borderPower;
            if (editing && (!armed || !ReferenceEquals(world, World.world.map_stats) || !CanEdit()))
            {
                Finish(!armed && CanEdit());
                if (armed) Deselect();
                return;
            }
            if (!armed || !CanEdit()) return;
            if (!editing) Begin(0, -1);
            if (Inst.ActiveCustomMode != Inst.MapModeForTier(tier))
            {
                Deselect();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) Deselect();
            else if (OverEditor() && Input.GetMouseButton(0)) suppressThrough = Time.frameCount + 1;
            else if (plan == null && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                !ScrollWindow.isWindowActive() && !CK3WanguoModalShell.IsOpen && !Input.GetMouseButton(0))
            {
                var events = UnityEngine.EventSystems.EventSystem.current;
                if (GUIUtility.keyboardControl != 0 || (events != null && events.currentSelectedGameObject != null &&
                    events.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null)) return;
                if (Input.GetKeyDown(KeyCode.Z)) Restore(false);
                else if (Input.GetKeyDown(KeyCode.Y)) Restore(true);
            }
        }

        private bool Target(TileZone zone)
        {
            plan = null;
            feedback = string.Empty;
            if (tool == BorderTool.Inspect)
            {
                int t, id, key;
                if (!Inst.ResolveDeJureAtZone(zone, Inst.MapModeForTier(tier), out t, out id, out key))
                {
                    selected = -1;
                    feedback = "此地暂无该层级的法理。可先从伯国层级新建。";
                    return false;
                }
                selected = id;
                return true;
            }
            int cell = zone.y * World.world.zone_calculator.zones_total_x + zone.x;
            plan = Inst.PreviewBorders(tool, tier, selected, cell, radius, out feedback);
            return plan != null;
        }

        private void Apply()
        {
            if (plan == null) return;
            if (Inst.ApplyBorders(plan, out feedback))
            {
                selected = plan.Selected;
                if (selected < 0 || tool == BorderTool.Merge) tool = BorderTool.Inspect;
                else if (tool == BorderTool.Found) tool = BorderTool.Extend;
            }
            plan = null;
        }

        private void Restore(bool redo)
        {
            if (!Inst.RestoreBorders(redo, out feedback)) return;
            suppressThrough = Time.frameCount + 1;
            selected = -1;
            tool = BorderTool.Inspect;
            plan = null;
        }
    }
}
