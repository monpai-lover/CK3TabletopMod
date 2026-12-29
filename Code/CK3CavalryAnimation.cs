using System;
using System.IO;
using HarmonyLib;
using UnityEngine;
using Clip = CK3TabletopMod.CK3CavalryRules.Clip;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        private static readonly Sprite[] Frames = new Sprite[Rules.Rows * Rules.Columns];
        private static readonly Sprite[] Portrait = new Sprite[Rules.Columns];
        private static readonly Sprite[] LiveryFrames = new Sprite[Rules.LiveryCount * Rules.PosesPerLivery];
        private static readonly Sprite[] RangedSprites = new Sprite[Rules.RangedFrames];
        private static Texture2D sheet, liverySheet, rangedSheet;
        private static bool loadFailed;
        private static bool AtlasReady { get { return sheet != null; } }

        // Register before ActorManager.loadObject resolves saved asset IDs.
        [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.loadFromSave))]
        private static class LoadHorses
        {
            // Save deserialization needs the type, not a Unity texture. Defer
            // all Texture2D and Sprite work to the world-ready main thread.
            private static void Prefix() { EnsureHorseAsset(false); }
        }

        private static ActorAsset EnsureHorseAsset(bool graphics = true)
        {
            ActorAssetLibrary library = AssetManager.actor_library;
            if (library == null) return null;
            ActorAsset horse = library.getSimple(HorseId);
            if (horse == null)
            {
                // Reuse the engine's standard quadruped shadow and fallback texture
                // metadata. No existing unit, stats, texture or animation is edited.
                ActorAsset model = library.getSimple("cow");
                if (model == null || model.texture_asset == null) return null;
                horse = new ActorAsset
                {
                    id = HorseId, name_locale = HorseId, kingdom_id_wild = "neutral_animals",
                    base_stats = (BaseStats)model.base_stats.Clone(), default_animal = true,
                    actor_size = model.actor_size, texture_asset = model.texture_asset,
                    texture_atlas = model.texture_atlas, animation_walk = model.animation_walk,
                    animation_idle = model.animation_idle, animation_swim = model.animation_swim,
                    job = model.job, check_flip = model.check_flip, color = new Color32(160, 91, 51, 255),
                    has_ai_system = false, skip_fight_logic = true, can_have_subspecies = false,
                    can_be_cloned = false, allow_possession = false, can_be_inspected = true,
                    can_be_hurt_by_powers = true, can_be_killed_by_stuff = true,
                    can_be_killed_by_life_eraser = true, can_be_moved_by_powers = true,
                    can_level_up = false, use_tool_items = false, age_spawn = 4,
                    can_flip = true, death_animation_angle = false, disable_jump_animation = true,
                    update_z = true, has_skin = false, hit_fx_alternative_offset = false,
                    shadow = true, show_task_icon = false, visible_on_minimap = true,
                    inspect_mind = false, inspect_children = false, inspect_genealogy = false,
                    inspect_generation = false, inspect_experience = false, inspect_kills = false,
                    inspect_avatar_scale = 1.4f, needs_to_be_explored = false
                };
                horse.base_stats["health"] = 120;
                horse.base_stats["stamina"] = 100;
                horse.base_stats["speed"] = 12;
                horse.base_stats["scale"] = .1f;
                horse.base_stats["lifespan"] = 28;
                horse.base_stats["mass"] = 1.6f;
                horse.base_stats["size"] = .8f;
                library.add(horse);
                library._array = null;
            }

            if (graphics && LoadAtlas() && !horse.has_override_sprite)
            {
                // The game also asks for these on worker threads. Only return
                // existing references here. Frame selection runs after the join.
                horse.get_override_sprite = actor => Frames[0];
                horse.get_override_avatar_frames = actor => Portrait;
                horse.has_override_sprite = horse.has_override_avatar_frames = true;
                horse._cached_sprite = Frames[0];
            }
            return horse;
        }

        private static bool LoadAtlas()
        {
            if (AtlasReady) return true;
            if (loadFailed || string.IsNullOrEmpty(Main.ModFolderPath)) return false;
            try
            {
                string file = Path.Combine(Main.ModFolderPath, "Data", "CK3Cavalry.png");
                sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Slice(sheet, Frames, file, Rules.Rows, 1, 1);
                Array.Copy(Frames, Portrait, Portrait.Length);
                LoadLiveries();
                LoadRanged();
                return true;
            }
            catch (Exception e)
            {
                loadFailed = true;
                ReleaseAtlas();
                Debug.LogWarning("[CK3TabletopMod] Warhorse atlas unavailable. " + e.Message);
                return false;
            }
        }

        private static void LoadRanged()
        {
            try
            {
                string file = Path.Combine(Main.ModFolderPath, "Data", "CK3RangedCavalry.png");
                rangedSheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Slice(rangedSheet, RangedSprites, file, Rules.RangedClips, Rules.RangedAcross, Rules.RangedDown);
            }
            catch (Exception e)
            {
                // DrawPair keeps native ranged units visible if an older
                // installation lacks this sheet. Lancers stay independent.
                ReleaseSheet(ref rangedSheet, RangedSprites);
                Debug.LogWarning("[CK3TabletopMod] Using native ranged equipment. " + e.Message);
            }
        }

        private static void LoadLiveries()
        {
            try
            {
                string file = Path.Combine(Main.ModFolderPath, "Data", "CK3Liveries.png");
                liverySheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Slice(liverySheet, LiveryFrames, file, Rules.MountedClips, Rules.LiveryColumns, Rules.LiveryRows);
            }
            catch (Exception e)
            {
                // A partial upgrade must leave the original mounted animations usable.
                ReleaseSheet(ref liverySheet, LiveryFrames);
                Debug.LogWarning("[CK3TabletopMod] Using default warhorse colors. " + e.Message);
            }
        }

        // Each block contains whole eight-frame strips. Slice once on the main
        // thread, keeping only the portrait texture readable. All kingdoms share
        // these sprites across worlds, including when an army changes allegiance.
        private static void Slice(Texture2D texture, Sprite[] frames, string file, int rows, int across, int down)
        {
            int blockWidth = Rules.FrameWidth * Rules.Columns;
            int blockHeight = Rules.FrameHeight * rows;
            if (!texture.LoadImage(File.ReadAllBytes(file), frames != Frames) ||
                texture.width != blockWidth * across || texture.height != blockHeight * down)
                throw new InvalidDataException("Invalid " + Path.GetFileName(file));
            texture.name = Path.GetFileNameWithoutExtension(file);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            for (int i = 0; i < frames.Length; i++)
            {
                int block = i / (rows * Rules.Columns);
                int x = block % across * blockWidth + i % Rules.Columns * Rules.FrameWidth;
                int y = texture.height - block / across * blockHeight - (i / Rules.Columns % rows + 1) * Rules.FrameHeight;
                Rect rect = new Rect(x, y, Rules.FrameWidth, Rules.FrameHeight);
                // At native scale 0.1 the horse spans roughly 2.4 tiles, with
                // a small margin below its hooves. All poses use this pivot.
                frames[i] = Sprite.Create(texture, rect, new Vector2(.5f, 3f / Rules.FrameHeight),
                    1.4f, 0u, SpriteMeshType.FullRect);
                frames[i].name = texture.name + "_" + i;
            }
        }

        // Frames belong to the global actor asset and are reused across worlds.
        public static void OnUnload()
        {
            OnWorldCleared();
            ActorAsset asset = AssetManager.actor_library != null ? AssetManager.actor_library.getSimple(HorseId) : null;
            if (asset != null)
            {
                asset.has_override_sprite = asset.has_override_avatar_frames = false;
                asset.get_override_sprite = null;
                asset.get_override_avatar_frames = null;
                asset._cached_sprite = null;
            }
            ReleaseAtlas();
            ReleasePracticeArt();
            loadFailed = false;
        }

        static partial void ReleasePracticeArt();

        private static void ReleaseAtlas()
        {
            Array.Clear(Portrait, 0, Portrait.Length);
            ReleaseSheet(ref sheet, Frames);
            ReleaseSheet(ref liverySheet, LiveryFrames);
            ReleaseSheet(ref rangedSheet, RangedSprites);
        }

        private static void ReleaseSheet(ref Texture2D texture, Sprite[] frames)
        {
            for (int i = 0; i < frames.Length; i++)
            {
                if (frames[i] != null) UnityEngine.Object.Destroy(frames[i]);
                frames[i] = null;
            }
            if (texture != null) UnityEngine.Object.Destroy(texture);
            texture = null;
        }

        private static Sprite SpriteFor(Mount m, bool withRider, double now, Rules.Armament weapon, out int rangedPose)
        {
            bool ranged = withRider && weapon != Rules.Armament.Lance && rangedSheet != null;
            int index;
            if (m.DeathAt >= 0)
                index = Rules.Frame(Clip.Fall, now - m.DeathAt);
            else if (withRider && now - m.ChangedAt < Rules.MountTime)
                index = Rules.Frame(m.Riding ? Clip.Mount : Clip.Dismount, now - m.ChangedAt);
            else if (withRider && !ranged && now - m.ImpactAt < Rules.ImpactTime)
                index = Rules.Frame(Clip.Impact, now - m.ImpactAt);
            else if (withRider && !ranged && now - m.StrikeAt < Rules.StrikeTime)
                index = Rules.Frame(Clip.Strike, now - m.StrikeAt);
            else if (now - m.HitAt < Rules.HurtTime)
                index = Rules.Frame(withRider ? Clip.Recoil : Clip.Hurt, now - m.HitAt);
            else if (!m.Motion.Moving)
                index = Rules.Frame(withRider ? Clip.MountedIdle : Clip.Idle, now + (m.HorseId % 31) * .07);
            else if (withRider && !ranged && m.Pursuing && !m.Charging(now))
                index = Rules.Frame(Clip.LowerLance, m.Run.Preparation);
            else
            {
                Clip gait;
                if (withRider && !ranged && m.Charging(now)) gait = Clip.Charge;
                else if (m.Motion.Fast) gait = withRider ? Clip.Canter : Clip.Gallop;
                else gait = withRider ? Clip.Ride : Clip.Walk;
                index = Rules.Frame(gait, m.Motion.Phase);
            }
            rangedPose = ranged ? Rules.RangedPose(index) : -1;
            if (!withRider || (ranged ? rangedPose < 0 : liverySheet == null)) return Frames[index];
            Kingdom realm = m.Owner.kingdom;
            int dye = LiveryOf(realm != null && realm.isAlive() ? realm.getColor() : null);
            return AtlasBody(index, dye, rangedPose);
        }

        private static int LiveryOf(ColorAsset colors)
        {
            if (colors == null) return 0;
            Color c = colors.getColorMain();
            return Rules.Livery(c.r, c.g, c.b);
        }

        private static Sprite AtlasBody(int index, int dye, int rangedPose)
        {
            if (rangedPose >= 0) return RangedSprites[dye * Rules.RangedPoses + rangedPose];
            if (dye > 0)
            {
                int pose = Rules.LiveryPose(index);
                if (pose >= 0) return LiveryFrames[(dye - 1) * Rules.PosesPerLivery + pose];
            }
            return Frames[index];
        }

        private static Sprite BowSprite(Mount m, int pose, double now)
        {
            return AtlasBow(pose, m.DrawAt < 0 ? -1 : now - m.DrawAt, now - m.LooseAt);
        }

        private static Sprite AtlasBow(int pose, double drawAge, double looseAge)
        {
            int bow = Rules.BowOverlay(pose, drawAge, looseAge);
            return bow >= 0 ? RangedSprites[bow] : null;
        }

        // QuantumSpriteLibrary.drawUnitItems shares the actor's rotation. A
        // bow overlay uses the identical pivot, frame size, position and scale
        // as the horse, so the string can move independently of hoof contacts.
        private static void DrawEquipment(ActorRenderData data, int i, Mount m, Rules.Armament weapon,
            int pose, double now)
        {
            if (pose < 0) { data.has_item[i] = false; return; }
            Vector3 p = data.positions[i], scale = data.scales[i];
            if (weapon == Rules.Armament.Bow)
            {
                data.has_item[i] = true;
                data.item_sprites[i] = BowSprite(m, pose, now);
                data.item_scale[i] = scale;
            }
            else
            {
                if (!data.has_item[i]) return;
                // Keep native firearms and staves. Their art faces left, so
                // mirror it relative to the right-facing saddle.
                Vector3 itemScale = data.item_scale[i];
                itemScale.x = -Math.Abs(itemScale.x);
                data.item_scale[i] = itemScale;
                p.x += (Rules.ShoulderX[pose] + 2.5f - 24) * scale.x / 1.4f * (m.Motion.Right ? 1 : -1);
                p.y += (29 - Rules.ShoulderY[pose] - 2.5f) * scale.y / 1.4f;
            }
            p.z -= .01f;
            data.item_pos[i] = p;
        }

        private static Mount EffectTarget(Actor actor, double now)
        {
            Mount m;
            if (actor == null || actor.data == null) return null;
            if (IsHorse(actor)) return Horses.TryGetValue(actor.id, out m) && m.Horse == actor ? m : null;
            return Owners.TryGetValue(actor.id, out m) && m.Owner == actor && m.DrawPair(now) ? m : null;
        }

        // WorldBox draws these two brief flashes directly from the old actor
        // sprite, outside ActorRenderData. Transfer just the affected records
        // to the displayed frame so a second rider cannot appear during a hit.
        private static void CollectFlashes(StackEffects effects, double now)
        {
            if (effects == null) return;
            var damage = effects.actor_effect_hit;
            for (int i = damage.Count - 1; i >= 0; --i)
            {
                Mount m = EffectTarget(damage[i].actor, now);
                if (m == null) continue;
                m.DamageAt = Math.Max(m.DamageAt, damage[i].timestamp);
                damage.RemoveAt(i);
            }
            var highlights = effects.actor_effect_highlight;
            for (int i = highlights.Count - 1; i >= 0; --i)
            {
                Mount m = EffectTarget(highlights[i].actor, now);
                if (m == null) continue;
                m.HighlightAt = Math.Max(m.HighlightAt, highlights[i].timestamp);
                highlights.RemoveAt(i);
            }
        }

        [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.precalculateRenderDataParallel))]
        private static class RenderMounts
        {
            // After Parallel.For and before vanilla's normal sprite recoloring,
            // replace only this frame's draw data. Vanilla still does culling,
            // z placement, shadow positioning, health bars and damage flashes.
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ActorManager __instance)
            {
                if (Stable.Count == 0 || !AtlasReady || CK3NativeEngine.IsActive) return;
                ActorRenderData data = __instance.render_data;
                Actor[] visible = __instance.visible_units.array;
                if (data == null || visible == null) return;
                double now = Now;
                double real = World.world.getCurSessionTime();
                CollectFlashes(World.world.stack_effects, now);
                int count = __instance.visible_units.count;
                for (int i = 0; i < count; i++)
                {
                    Actor a = visible[i];
                    if (!data.has_normal_render[i] || a == null || a.data == null) continue;
                    Mount m;
                    bool horse = IsHorse(a);
                    if (horse)
                    {
                        if (!Horses.TryGetValue(a.id, out m) || m.Horse != a) continue;
                    }
                    else if (!Owners.TryGetValue(a.id, out m) || m.Owner != a) continue;

                    bool pair = m.DrawPair(now);
                    if (horse && pair)
                    {
                        data.has_normal_render[i] = data.has_item[i] = data.shadows[i] = false;
                        continue;
                    }
                    if (!horse && !pair) continue;
                    Rules.Armament weapon = horse ? Rules.Armament.Lance : ArmamentOf(a);
                    int rangedPose;
                    Sprite frame = SpriteFor(m, !horse, now, weapon, out rangedPose);
                    data.main_sprites[i] = data.main_sprite_colored[i] = frame;
                    double age = real - Math.Max(m.DamageAt, m.HighlightAt);
                    if (age >= 0 && age < .3)
                    {
                        Color pulse = m.DamageAt >= m.HighlightAt
                            ? new Color(1, .45f, .36f, data.colors[i].a) : new Color(1, .89f, .54f, data.colors[i].a);
                        data.colors[i] = Color.Lerp(data.colors[i], pulse, 1 - (float)age / .3f);
                    }
                    Vector3 p = data.positions[i];
                    p.x -= a.move_jump_offset.x;
                    p.y -= a.move_jump_offset.y;
                    if (!horse && !m.Riding)
                    {
                        // The real horse has stepped aside. Move the remaining
                        // composite frames and shadow to its new hoof position
                        // before DrawEquipment anchors the weapon to this pose.
                        float t = Rules.DismountProgress(now - m.ChangedAt);
                        float dx = (m.Horse.current_position.x - a.current_position.x) * t;
                        float dy = (m.Horse.current_position.y - a.current_position.y) * t;
                        float dz = m.Horse.is_visible ? (m.Horse.cur_transform_position.z - p.z) * t : 0;
                        p.x += dx;
                        p.y += dy;
                        p.z += dz;
                        if (data.shadows[i])
                        {
                            data.shadow_position[i].x += dx;
                            data.shadow_position[i].y += dy;
                            data.shadow_position[i].z += dz;
                        }
                    }
                    data.positions[i] = p;
                    // WorldBox's stock sprites face left. This sheet faces right.
                    data.rotations[i] = new Vector3(0, m.Motion.Right ? 0 : 180, 0);
                    DrawEquipment(data, i, m, weapon, rangedPose, now);
                    if (!horse && data.shadows[i])
                    {
                        Vector3 s = data.shadow_scales[i];
                        s.x *= 2.1f;
                        data.shadow_scales[i] = s;
                    }
                }
            }
        }
    }
}
