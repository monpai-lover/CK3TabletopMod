using System;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class CK3LanguageSchool
    {
        // Actor.joinLanguage and the resettlement policy both use this setter.
        // It also runs during spawn/load and may briefly clear the language.
        // Only follow changes to enrolled people in an already loaded world.
        [HarmonyPatch(typeof(Actor), nameof(Actor.setLanguage), new Type[] { typeof(Language) })]
        internal static class Patch_Actor_SetLanguage
        {
            public static void Postfix(Actor __instance)
            {
                try
                {
                    if (loaded == null || !Ready() || !ReferenceEquals(loaded, World.world.map_stats) ||
                        __instance == null || __instance.data == null || __instance.asset == null ||
                        __instance.language == null || __instance.language.data == null ||
                        !school.NeedsPrimarySync(__instance.id, __instance.language.id) ||
                        FindSpeaker(__instance.id) != __instance) return;
                    SyncPrimary(__instance);
                }
                catch (Exception ex)
                {
                    // Annual reconciliation can retry after a transient native update.
                    Debug.LogWarning("[CK3TabletopMod] Actor.setLanguage school update failed: " + ex.Message);
                }
            }
        }
    }
}
