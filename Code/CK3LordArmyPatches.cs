using ai.behaviours;
using HarmonyLib;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 4 (#110/#111): Clean single-prefix Harmony hook for Player-Commanded 3D Armies.
    /// Locks City.target_attack_zone & City.target_attack_city to the player's right-click order
    /// so vanilla CityBehCheckAttackZone never cancels the march or pulls the army back home.
    /// </summary>
    public static class CK3LordArmyPatches
    {
        [HarmonyPatch(typeof(CityBehCheckAttackZone), nameof(CityBehCheckAttackZone.execute))]
        public static class Patch_CityBehCheckAttackZone_Execute
        {
            public static bool Prefix(City pCity, ref BehResult __result)
            {
                if (pCity == null || !CK3LordPlaySystem.IsActive) return true;
                if (CK3LordPlaySystem.TryMaintainManualOrder(pCity))
                {
                    __result = BehResult.Continue;
                    return false;
                }
                return true;
            }
        }
    }
}
