using UnityEngine;
using NeoModLoader.General;
namespace CK3TabletopMod
{
    public sealed class CK3StudPowers:MonoBehaviour
    {
        Sprite horseIcon,stableIcon;
        Texture2D icons;
        PowerButton horse,stable;
        float next;
        static void Note(string message){TabletopControlUI.Instance?.ShowToast(message);}
        private void OnDestroy()
        {
            foreach(var name in new[]{"ck3_build_stable","ck3_spawn_horse"})
            {
                var cache=SpriteTextureLoader._cached_sprites;
                if(cache!=null && cache.TryGetValue("ui/Icons/"+name,out var found) &&
                    (found==stableIcon || found==horseIcon)) cache.Remove("ui/Icons/"+name);
            }
            if(stableIcon!=null){Destroy(stableIcon.texture);Destroy(stableIcon);}
            if(horseIcon!=null)Destroy(horseIcon);
            if(icons!=null)Destroy(icons);
        }
        private void Update()
        {
            if((horse!=null && stable!=null) || Time.unscaledTime<next || SmoothLoader.isLoading() || CanvasMain.instance==null)return;
            next=Time.unscaledTime+2;
            var tab=PowerButtonCreator.GetTab(PowerTabNames.Kingdoms);
            if(tab==null || tab._power_buttons==null)return;
            if(stableIcon==null)stableIcon=CK3StudArt.Power();
            if(horseIcon==null)
            {
                icons=new Texture2D(2,2,TextureFormat.RGBA32,false);
                icons.LoadImage(System.IO.File.ReadAllBytes(System.IO.Path.Combine(Main.ModFolderPath,"Data","CK3Powers.png")));
                icons.filterMode=FilterMode.Point;
                horseIcon=Sprite.Create(icons,new Rect(32,0,32,32),new Vector2(.5f,.5f),1);
            }
            stable=Attach(tab,Register("ck3_build_stable",stableIcon,Build));
            horse=Attach(tab,Register("ck3_spawn_horse",horseIcon,SpawnHorse));
            tab.sortButtons();
        }
        static bool Blocked(WorldTile t)
        {
            return t==null || World.world==null || !TabletopConfig.Enabled || CK3MapReplaySystem.IsReplaying ||
                CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world.isOverUI() ||
                ScrollWindow.isWindowActive() || CK3MapPickerSystem.IsPicking || MoveCamera.camera_drag_activated;
        }
        static bool Build(WorldTile t,GodPower p)
        {
            if(Blocked(t))return false;
            bool ok=CK3Cavalry.TryBuildStud(t,out var message);Note(message);return ok;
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

        private static bool SpawnHorse(WorldTile tile, GodPower power)
        {
            if (Blocked(tile)) return false;
            string message;
            if (!TabletopConfig.EnableInstitutions)
            {
                Note(CK3InstitutionSystem.L("请先启用制度系统。", "Enable institutions first."));
                return false;
            }
            bool ok = CK3Cavalry.TrySpawn(tile, out message);
            Note(message);
            return ok;
        }

    }
}
