using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    // AW3 drew these two outfits at 4x. Keep atlas coordinates in pixels,
    // and adjust world-space offsets only once per animation container.
    [HarmonyPatch]
    internal static class XiaPortraits
    {
        const string King = XiaSpecies.Root + "king";
        const string Citizen = XiaSpecies.Root + "male_4";
        const float Scale = 4f;
        static readonly HashSet<Sprite> LargeBodies = new HashSet<Sprite>();

        [HarmonyPrepare]
        static bool Prepare() => XiaSpecies.OwnArt;

        static Sprite Head(AnimationContainerUnit container)
        {
            if (container == null) return null;
            if (container.id == King)
                return SpriteTextureLoader.getSprite(XiaSpecies.Root + "heads_special/head_king/head_0");
            if (container.id == Citizen)
                return SpriteTextureLoader.getSprite(Citizen + "/head_male");
            return null;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ActorAnimationLoader), "createAnimationContainer")]
        static void Register(AnimationContainerUnit __result)
        {
            if (__result == null || (__result.id != King && __result.id != Citizen)) return;
            foreach (var sprite in __result.sprites.Values)
                if (sprite != null) LargeBodies.Add(sprite);
            foreach (var frame in __result.dict_frame_data.Values)
            {
                if (frame == null) continue;
                frame.pos_head /= Scale;
                frame.size_unit /= Scale;
                frame.pos_item = frame.pos_item / Scale + Vector2.left;
            }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Actor), "setHeadSprite")]
        static void MapHead(Actor __instance, ref Sprite __0)
        {
            if (__instance.asset?.id != XiaSpecies.Id || __0 == null) return;
            var head = Head(__instance.animation_container);
            if (head != null) __0 = head;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(DynamicActorSpriteCreatorUI), "getSpriteHeadForUI")]
        static void PortraitHead(ActorAsset pAsset, AnimationContainerUnit pContainer, ref Sprite __result)
        {
            if (pAsset?.id != XiaSpecies.Id || __result == null) return;
            var head = Head(pContainer);
            if (head != null) __result = head;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(DynamicSpriteCreator), "createFinalSprite")]
        static void SpriteScale(Sprite pMain, ref Sprite __result)
        {
            if (LargeBodies.Count == 0 || !LargeBodies.Contains(pMain) || __result == null ||
                __result.pixelsPerUnit != 1f) return;
            var source = __result;
            Rect rect = source.rect;
            if (rect.width <= 0 || rect.height <= 0) return;
            var pivot = new Vector2(source.pivot.x / rect.width, source.pivot.y / rect.height);
            __result = Sprite.Create(source.texture, rect, pivot, Scale);
            __result.name = source.name;
            Object.Destroy(source);
        }

        // The native portrait sets sizeDelta from rect pixels, ignoring PPU.
        // Leave logos, equipment, selection and the rider transform untouched.
        [HarmonyPostfix, HarmonyPatch(typeof(UnitAvatarLoader), "setImageParams")]
        static void PortraitSize(UnitAvatarLoader __instance, Image pImage)
        {
            if (pImage == null || pImage != __instance._actor_image || __instance._died) return;
            string path = __instance._animation_container?.id;
            if (path == King || path == Citizen)
                pImage.rectTransform.sizeDelta /= Scale;
        }
    }
}
