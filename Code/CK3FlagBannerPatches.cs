using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Global Harmony replacement for WorldBox's vanilla KingdomBanner.setupBanner():
    /// swaps out vanilla flat square + pixel icon banners with our 300x200 HD 3:2 woven civilization
    /// national flags (CK3NationalFlagSystem) everywhere in WorldBox UI, safely inset inside the
    /// vanilla banner frame so 3:2 flags never overflow past the dark frame edges while preserving
    /// full object-pool reuse!
    /// </summary>
    [HarmonyPatch(typeof(KingdomBanner), "setupBanner")]
    public static class CK3FlagBannerPatches
    {
        private static readonly FieldInfo MetaObjectField = AccessTools.Field(typeof(KingdomBanner), "meta_object");
        private static readonly FieldInfo PartBackgroundField = AccessTools.Field(typeof(KingdomBanner), "part_background");
        private static readonly FieldInfo PartIconField = AccessTools.Field(typeof(KingdomBanner), "part_icon");
        private static readonly Dictionary<int, Vector3> OriginalBgScales = new Dictionary<int, Vector3>(64);

        private const float SafeFrameInsetScale = 0.86f;

        public static void Postfix(KingdomBanner __instance)
        {
            if (__instance == null) return;
            try
            {
                Image bg = PartBackgroundField != null ? PartBackgroundField.GetValue(__instance) as Image : null;
                Image icon = PartIconField != null ? PartIconField.GetValue(__instance) as Image : null;

                if (!TabletopConfig.Enabled || !CK3NationalFlagSystem.Enabled)
                {
                    if (icon != null) icon.enabled = true;
                    if (bg != null)
                    {
                        Vector3 orig;
                        if (OriginalBgScales.TryGetValue(bg.GetInstanceID(), out orig))
                        {
                            bg.rectTransform.localScale = orig;
                        }
                    }
                    return;
                }

                Kingdom k = MetaObjectField != null ? MetaObjectField.GetValue(__instance) as Kingdom : null;
                if (k == null || bg == null) return;

                Sprite flagSp = CK3NationalFlagSystem.GetFlagSprite(k);
                if (flagSp == null) return;

                int bgId = bg.GetInstanceID();
                Vector3 baseScale;
                if (!OriginalBgScales.TryGetValue(bgId, out baseScale))
                {
                    if (OriginalBgScales.Count > 1024) OriginalBgScales.Clear();
                    baseScale = bg.rectTransform.localScale;
                    if (baseScale.sqrMagnitude < 0.0001f) baseScale = Vector3.one;
                    OriginalBgScales[bgId] = baseScale;
                }

                if (bg.sprite != flagSp)
                {
                    bg.sprite = flagSp;
                    bg.type = Image.Type.Simple;
                    bg.preserveAspect = true;
                }
                bg.color = Color.white;
                bg.rectTransform.localScale = new Vector3(
                    baseScale.x * SafeFrameInsetScale,
                    baseScale.y * SafeFrameInsetScale,
                    baseScale.z);

                if (icon != null && icon.enabled) icon.enabled = false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] KingdomBanner flag patch failed: " + ex.Message);
            }
        }
    }
}
