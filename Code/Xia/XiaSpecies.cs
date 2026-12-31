using System;
using NeoModLoader.General;
using UnityEngine;

namespace CK3TabletopMod
{
    // Keep AW3's stable IDs so an imported Xia population needs no conversion
    // to human. Local gameplay uses CK3's economy, buildings and army balance.
    internal static class XiaSpecies
    {
        internal const string Id = "Xia";
        internal const string Root = "actors/species/civs/Xia/";
        const string Icon = "iconXias";
        internal static bool OwnArt { get; private set; }

        internal static void Register()
        {
            var actors = AssetManager.actor_library;
            // With AW3 installed it owns its race, artwork patches and powers.
            // Never clone over shared IDs, including on a second initialization.
            if (actors.has(Id)) return;
            var human = actors.getSimple("human");
            if (human == null || !AssetManager.powers.has("human") ||
                !AssetManager.kingdoms.has("nomads_human") || !AssetManager.kingdoms.has("human"))
                throw new InvalidOperationException("CK3 Xia needs the human civilization and spawn power.");

            XiaNameSets.Init();
            RegisterRealm("nomads_Xia", "nomads_human");
            RegisterRealm(Id, "human");
            var xia = actors.clone(Id, "human");
            xia.name_locale = Id;
            xia.icon = Icon;
            xia.power_id = Id;
            xia.name_template_sets = new[] { XiaNameSets.DefaultSet };
            xia.kingdom_id_civilization = Id;
            xia.kingdom_id_wild = "nomads_Xia";
            xia.banner_id = Id;
            xia.color_hex = "#33724D";
            xia.color = Toolbox.makeColor(xia.color_hex);
            xia.architecture_asset = human.architecture_asset ?? AssetManager.architecture_library.get("human");
            xia.cloneTaxonomyFromForSapiens("human");
            xia.clonePhenotype("human");
            xia.check_flip = human.check_flip ?? ((obj, tile) => true);
            xia.has_advanced_textures = true;
            xia.render_heads_for_babies = false;
            xia.animation_idle = ActorAnimationSequences.walk_0_3;
            xia.animation_walk = ActorAnimationSequences.walk_0_3;
            xia.animation_swim = ActorAnimationSequences.swim_0_3;
            // Subspecies.cacheSkins indexes all three arrays with one saved ID.
            xia.skin_citizen_male = Skins("male_");
            xia.skin_citizen_female = Skins("female_");
            xia.skin_warrior = Skins("warrior_");
            var texture = new ActorTextureSubAsset(Root, true)
            {
                texture_path_main = Root + "male_1",
                texture_path_leader = Root + "leader_1",
                texture_path_king = Root + "king",
                texture_path_warrior = Root + "warrior_1",
                texture_path_baby = Root + "child",
                texture_head_warrior = Root + "heads_special/head_warrior",
                texture_head_king = Root + "heads_special/head_king",
                texture_heads_old_male = Root + "heads_special/head_old_male",
                texture_heads_old_female = Root + "heads_special/head_old_female",
                has_old_heads = true,
                render_heads_for_children = false,
                prevent_unconscious_rotation = xia.prevent_unconscious_rotation,
                shadow = xia.shadow,
                shadow_texture = xia.shadow_texture,
                shadow_texture_egg = xia.shadow_texture_egg,
                shadow_texture_baby = xia.shadow_texture_baby
            };
            if (texture.shadow) texture.loadShadow();
            xia.texture_asset = texture;
            actors._array = null;
            OwnArt = true;

            var powers = AssetManager.powers;
            if (!powers.has(Id))
            {
                var spawn = powers.clone(Id, "human");
                spawn.name = Id;
                spawn.actor_asset_id = Id;
                spawn.actor_asset_ids = null;
                spawn.click_action = powers.get("human").click_action;
                spawn.path_icon = Icon;
                spawn.sprite_icon = null;
                powers._array = null;
            }
        }

        static string[] Skins(string prefix)
        {
            var result = new string[10];
            for (int i = 0; i < result.Length; i++) result[i] = prefix + (i + 1);
            return result;
        }

        static void RegisterRealm(string id, string source)
        {
            var realms = AssetManager.kingdoms;
            if (realms.has(id)) return;
            var realm = realms.clone(id, source);
            realm.setIcon("ui/Icons/" + Icon);
            realm.addTag(Id);
            realm.addFriendlyTag(Id);
            realm.addFriendlyTag("human");
            realms.get(source).addFriendlyTag(Id);
            if (id == Id) realm.default_kingdom_color = realms.get(source).default_kingdom_color;
            else
            {
                realm.default_kingdom_color = ColorAsset.tryMakeNewColorAsset("#C8A24D");
                realm.default_kingdom_color.id = "kingdom_library_color_" + id;
            }
            realms._array = null;
            // MapBox.Awake builds this index once, often before NML loads us.
            // Its clear() retains the entries across maps. If Awake is still
            // pending, it will see the assets in the library itself.
            var wild = World.world?.kingdoms_wild;
            if (wild != null && wild.get(id) == null) wild.newWildKingdom(realm);
        }
    }

    public sealed class CK3XiaPower : MonoBehaviour
    {
        PowerButton button;
        float next;

        void Update()
        {
            if (button != null || Time.unscaledTime < next || SmoothLoader.isLoading() || CanvasMain.instance == null)
                return;
            next = Time.unscaledTime + 2f;
            var tab = PowerButtonCreator.GetTab(PowerTabNames.Creatures);
            if (tab == null || tab._power_buttons == null) return;
            var power = AssetManager.powers.getSimple(XiaSpecies.Id);
            if (power == null || power.actor_asset_id != XiaSpecies.Id) return;
            var old = tab.transform.Find(power.id);
            if (old != null)
            {
                button = old.GetComponent<PowerButton>();
                return;
            }
            // NML loads GameResources after module registration. Fetch icons only
            // once the toolbar exists, so empty sprite results are never cached.
            var icon = power.getIconSprite();
            if (icon == null) return;
            power.sprite_icon = icon;
            button = PowerButtonCreator.CreateGodPowerButton(power.id, icon, tab.transform);
            button.godPower = power;
            if (!tab._power_buttons.Contains(button))
                PowerButtonCreator.AddButtonToTab(button, tab);
            // PowersTab lays out two rows in sibling order. Keep the two
            // human populations together in the first visible column.
            var human = tab.transform.Find(CK3CultureBinding.Human);
            if (human != null)
            {
                button.transform.SetSiblingIndex(human.GetSiblingIndex() + 1);
                var index = tab._power_buttons.IndexOf(human.GetComponent<PowerButton>());
                if (index >= 0)
                {
                    tab._power_buttons.Remove(button);
                    tab._power_buttons.Insert(index + 1, button);
                }
            }
            tab.sortButtons();
        }
    }
}
