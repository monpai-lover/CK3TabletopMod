using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 1 M1 (#78): Harmony hooks for institution persistence (.wbox) and native window info rows.
    /// All window additions use the base StatsWindow.showStatRow(...) API (no prefab edits) wrapped in try/catch so a UI hiccup can never break a window.
    /// </summary>
    public static class CK3InstitutionPatches
    {
        public const int MaxZonesPerCounty = 24;

        private static readonly Dictionary<Type, PropertyInfo> MetaObjectProps = new Dictionary<Type, PropertyInfo>(4);

        private static T GetMetaObject<T>(object window) where T : class
        {
            if (window == null) return null;
            Type type = window.GetType();
            PropertyInfo prop;
            if (!MetaObjectProps.TryGetValue(type, out prop))
            {
                prop = AccessTools.Property(type, "meta_object");
                MetaObjectProps[type] = prop;
            }
            return prop != null ? prop.GetValue(window, null) as T : null;
        }

        private static void AddRow(StatsWindow window, string label, string value, string icon)
        {
            if (window == null || string.IsNullOrEmpty(value)) return;
            window.showStatRow(label, value, null, MetaType.None, -1L, false, icon, null, null, false);
        }

        // =====================================================================
        // Single Source of Truth: enrich WorldBox's native Kingdom.getMaxCities()
        // with CK3 Crown Authority / Gov / Title Tier bonuses!
        // =====================================================================
        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.getMaxCities))]
        public static class Patch_Kingdom_GetMaxCities
        {
            public static void Postfix(Kingdom __instance, ref int __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                int bonus = CK3InstitutionSystem.GetCK3CityCapBonus(__instance);
                if (bonus != 0)
                {
                    __result = Math.Max(1, __result + bonus);
                }
            }
        }

        // =====================================================================
        // Multi-Tier Feudal Diplomacy & War Hooks (NO Alliance Hijacking!)
        // - Blocks AI vassals from random foreign wars; enforces CrownAuth >= 2 peace between fellow vassals.
        // - Auto-joins Top Sovereign to defend vassals attacked by foreign powers.
        // - Settles Independence / Liberty / Claim / Revocation wars cleanly on endWar.
        // =====================================================================
        [HarmonyPatch(typeof(DiplomacyManager), "startWar")]
        public static class Patch_DiplomacyManager_StartWar
        {
            public static bool Prefix(Kingdom pAttacker, Kingdom pDefender, WarTypeAsset pAsset, ref War __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                if (pAttacker == null || pDefender == null || pAttacker == pDefender) return true;
                if (pAsset != null && (pAsset.total_war || pAsset.rebellion)) return true;

                // If player is explicitly controlling attacker in Lord Mode, never silently block player action
                bool isPlayerAtk = CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == pAttacker;
                if (!isPlayerAtk)
                {
                    string truceReason;
                    if (CK3WarSystem.HasActiveTruceOrDisarm(pAttacker, pDefender, out truceReason))
                    {
                        __result = null;
                        return false;
                    }
                }
                Kingdom atkLiege = CK3TributarySystem.GetHegemon(pAttacker);
                Kingdom defLiege = CK3TributarySystem.GetHegemon(pDefender);

                if (atkLiege != null && !isPlayerAtk)
                {
                    // Fellow vassal infighting: forbidden when liege has CrownAuth >= 2 (CK3 internal peace!)
                    if (defLiege == atkLiege)
                    {
                        KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(atkLiege);
                        if (lInfo != null && lInfo.CrownAuth >= 2)
                        {
                            __result = null;
                            return false;
                        }
                        return true; // Low CrownAuth (0..1): authentic feudal vassal-vs-vassal wars allowed!
                    }
                    // Prevent AI vassal from dragging liege into unauthorized foreign wars
                    if (!CK3TributarySystem.IsInRealmOf(pAttacker, pDefender))
                    {
                        __result = null;
                        return false;
                    }
                }
                return true;
            }

            public static void Postfix(Kingdom pAttacker, Kingdom pDefender, WarTypeAsset pAsset, War __result)
            {
                if (__result == null || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (pAttacker == null || pDefender == null) return;
                if (pAsset != null && pAsset.rebellion) return;

                // External kingdom attacking a vassal -> Top Sovereign automatically defends!
                Kingdom defTop = CK3TributarySystem.GetTopSovereign(pDefender);
                if (defTop != null && defTop != pDefender && defTop != pAttacker && !CK3TributarySystem.IsInRealmOf(pAttacker, defTop))
                {
                    if (!__result.isDefender(defTop) && !__result.isAttacker(defTop))
                    {
                        __result.joinDefenders(defTop);
                    }
                }
                CK3TributarySystem.BumpHierarchyVersion();
            }
        }

        // =====================================================================
        // Automatic Vassal <-> Sovereign Alliance Synchronization Hooks
        // - Non-rebelling vassals automatically follow their Top Sovereign into & out of Alliances.
        // - AI vassals cannot independently create or join foreign Alliances behind their Sovereign's back.
        // =====================================================================
        [HarmonyPatch(typeof(AllianceManager), nameof(AllianceManager.newAlliance))]
        public static class Patch_AllianceManager_NewAlliance
        {
            public static bool Prefix(ref Kingdom pKingdom, ref Kingdom pKingdom2, ref Alliance __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                if (CK3TributarySystem.IsSyncingAlliances) return true;
                if (pKingdom == null || pKingdom2 == null) return true;

                // Redirect non-rebelling vassal alliance founders to their Top Sovereign (or block if same realm)
                Kingdom k1 = pKingdom;
                Kingdom k2 = pKingdom2;
                if (CK3TributarySystem.GetHegemon(k1) != null && !CK3TributarySystem.IsRebellingAgainstLiege(k1))
                    k1 = CK3TributarySystem.GetTopSovereign(k1) ?? k1;
                if (CK3TributarySystem.GetHegemon(k2) != null && !CK3TributarySystem.IsRebellingAgainstLiege(k2))
                    k2 = CK3TributarySystem.GetTopSovereign(k2) ?? k2;

                if (k1 == k2 || k1.isEnemy(k2))
                {
                    __result = null;
                    return false;
                }
                if (k1.hasAlliance() || k2.hasAlliance())
                {
                    if (k1.hasAlliance() && k2.hasAlliance() && k1.getAlliance() == k2.getAlliance())
                    {
                        __result = k1.getAlliance();
                        return false;
                    }
                    if (k1 != pKingdom || k2 != pKingdom2)
                    {
                        __result = null;
                        return false;
                    }
                }
                pKingdom = k1;
                pKingdom2 = k2;
                return true;
            }

            public static void Postfix(Kingdom pKingdom, Kingdom pKingdom2, Alliance __result)
            {
                if (__result == null || CK3TributarySystem.IsSyncingAlliances) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (pKingdom != null) CK3TributarySystem.SyncRealmAllianceWithVassals(pKingdom);
                if (pKingdom2 != null) CK3TributarySystem.SyncRealmAllianceWithVassals(pKingdom2);
            }
        }

        [HarmonyPatch(typeof(Alliance), nameof(Alliance.join))]
        public static class Patch_Alliance_Join
        {
            public static bool Prefix(Alliance __instance, Kingdom pKingdom, bool pForce, ref bool __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                if (CK3TributarySystem.IsSyncingAlliances || __instance == null || pKingdom == null) return true;

                // Block non-rebelling vassals from independently joining a foreign alliance their Sovereign is NOT in!
                if (!pForce && CK3TributarySystem.GetHegemon(pKingdom) != null && !CK3TributarySystem.IsRebellingAgainstLiege(pKingdom))
                {
                    Kingdom top = CK3TributarySystem.GetTopSovereign(pKingdom);
                    if (top != null && top.getAlliance() != __instance)
                    {
                        __result = false;
                        return false;
                    }
                }
                return true;
            }

            public static void Postfix(Alliance __instance, Kingdom pKingdom, bool __result)
            {
                if (!__result || CK3TributarySystem.IsSyncingAlliances || pKingdom == null) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (CK3TributarySystem.CountTributaries(pKingdom) > 0)
                {
                    CK3TributarySystem.SyncRealmAllianceWithVassals(pKingdom);
                }
            }
        }

        [HarmonyPatch(typeof(Alliance), nameof(Alliance.leave))]
        public static class Patch_Alliance_Leave
        {
            public static void Postfix(Alliance __instance, Kingdom pKingdom)
            {
                if (CK3TributarySystem.IsSyncingAlliances || pKingdom == null) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (CK3TributarySystem.CountTributaries(pKingdom) > 0)
                {
                    CK3TributarySystem.SyncRealmAllianceWithVassals(pKingdom);
                }
                if (__instance != null && __instance.isAlive())
                {
                    CK3TributarySystem.CheckDissolveSingleRealmAlliance(__instance);
                }
            }
        }

        [HarmonyPatch(typeof(WarManager), nameof(WarManager.newWar))]
        public static class Patch_WarManager_NewWar
        {
            public static void Postfix(Kingdom pAttacker, Kingdom pDefender, WarTypeAsset pType, War __result)
            {
                if (pType != null && pType.rebellion && pDefender != null && pAttacker != null &&
                    CK3TributarySystem.GetHegemon(pDefender) == null && CK3TributarySystem.GetHegemon(pAttacker) == null)
                {
                    CK3UprisingEventSystem.MarkAsUprisingKingdom(pDefender);
                    if (__result != null) CK3TributarySystem.RegisterFeudalWar(__result.id, CK3TributarySystem.FeudalWarUprising);
                }
                CK3TributarySystem.BumpHierarchyVersion();
                CK3InstitutionSystem.NotifyExternalStateChanged();
            }
        }

        [HarmonyPatch(typeof(WarManager), nameof(WarManager.endWar))]
        public static class Patch_WarManager_EndWar
        {
            public static void Prefix(War pWar, WarWinner pWinner)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
                CK3NationWikiSystem.RecordCompletedWar(pWar, pWinner, string.Empty);
                CK3TributarySystem.OnWarEnded(pWar, pWinner);
            }

            public static void Postfix(War pWar)
            {
                CK3WarSystem.CleanupWarOccupations(pWar);
            }
        }

        // =====================================================================
        // CK3 Siege, Occupation & Liege Survival Hooks
        // =====================================================================
        [HarmonyPatch(typeof(City), "finishCapture")]
        public static class Patch_City_FinishCapture
        {
            public static bool Prefix(City __instance, Kingdom pNewKingdom)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                return CK3WarSystem.HandleFinishCapturePrefix(__instance, pNewKingdom);
            }
        }

        [HarmonyPatch(typeof(City), "updateCapture")]
        public static class Patch_City_UpdateCapture
        {
            private static readonly FieldInfo CapturingUnitsField = AccessTools.Field(typeof(City), "_capturing_units");

            public static bool Prefix(City __instance, float pElapsed)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                if (!CK3WarSystem.IsCityOccupied(__instance)) return true;
                Dictionary<Kingdom, int> units = CapturingUnitsField != null
                    ? CapturingUnitsField.GetValue(__instance) as Dictionary<Kingdom, int>
                    : null;
                return CK3WarSystem.HandleUpdateCapturePrefix(__instance, pElapsed, units);
            }
        }

        /// <summary>
        /// Redirects AI armies away from cities already occupied by their side onto the next UNOCCUPIED enemy city
        /// (or onto enemy-occupied homeland cities to liberate!), completely eliminating post-occupation army stalls!
        /// </summary>
        [HarmonyPatch(typeof(ai.behaviours.CityBehCheckAttackZone), "execute")]
        public static class Patch_CityBehCheckAttackZone_Execute
        {
            public static void Prefix(City pCity)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                CK3WarSystem.ClearStaleOccupiedTargetPrefix(pCity);
            }

            public static void Postfix(City pCity)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                CK3WarSystem.RedirectAttackTargetBeforeOrAfter(pCity);
            }
        }

        /// <summary>
        /// Allows armies marching to LIBERATE an own/allied city currently occupied by an enemy to pass zone verification!
        /// </summary>
        [HarmonyPatch(typeof(ai.behaviours.BehVerifierAttackZone), "execute")]
        public static class Patch_BehVerifierAttackZone_Execute
        {
            public static void Postfix(Actor pActor, ref ai.behaviours.BehResult __result)
            {
                if (__result != ai.behaviours.BehResult.Stop) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (pActor == null || pActor.city == null || pActor.kingdom == null) return;
                if (!pActor.city.hasAttackZoneOrder() || pActor.city.target_attack_zone == null) return;
                City targetCity = pActor.city.target_attack_zone.city;
                if (targetCity != null && CK3WarSystem.IsCityOccupiedByEnemy(targetCity, pActor.kingdom))
                {
                    __result = ai.behaviours.BehResult.Continue;
                }
            }
        }

        // =====================================================================
        // County-Scale City Cap (MaxZonesPerCounty = 24) & Tight County Packing
        // Aligned with AncientWarfare3.0: each WorldBox City acts as 1 County;
        // adjacent Counties pack closely (wave=1) so Marquessates assemble cleanly!
        // =====================================================================
        [HarmonyPatch(typeof(City), "canGrowZones")]
        public static class Patch_City_CanGrowZones
        {
            public static void Postfix(City __instance, ref bool __result)
            {
                if (!__result) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (__instance != null && __instance.zones != null && __instance.zones.Count >= MaxZonesPerCounty)
                {
                    __result = false;
                }
            }
        }

        [HarmonyPatch(typeof(CityZoneGrowth), "getZoneToClaim")]
        public static class Patch_CityZoneGrowth_GetZoneToClaim
        {
            public static void Postfix(City pCity, ref TileZone __result)
            {
                if (__result == null) return;
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                if (pCity != null && pCity.zones != null && pCity.zones.Count >= MaxZonesPerCounty)
                {
                    __result = null;
                }
            }
        }

        [HarmonyPatch(typeof(CityPlaceFinder), "startWave")]
        public static class Patch_CityPlaceFinder_StartWave
        {
            private static readonly FieldInfo WaveField = AccessTools.Field(typeof(CityZoneWorkerBase), "_wave");
            private static readonly FieldInfo NextWaveField = AccessTools.Field(typeof(CityZoneWorkerBase), "_next_wave");
            private static readonly FieldInfo CheckedField = AccessTools.Field(typeof(CityZoneWorkerBase), "_zones_checked");

            public static bool Prefix(CityPlaceFinder __instance)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                try
                {
                    Queue<ZoneConnection> queue = WaveField != null ? WaveField.GetValue(__instance) as Queue<ZoneConnection> : null;
                    Queue<ZoneConnection> queue2 = NextWaveField != null ? NextWaveField.GetValue(__instance) as Queue<ZoneConnection> : null;
                    HashSet<ZoneConnection> checkedSet = CheckedField != null ? CheckedField.GetValue(__instance) as HashSet<ZoneConnection> : null;
                    if (queue == null || queue2 == null || checkedSet == null) return true;

                    // Tighten vanilla wave gap from 3 -> 1 so neighboring Counties pack closely inside a Marquessate!
                    const int maxWave = 1;
                    int curWave = 0;
                    using (ListPool<MapRegion> listPool = new ListPool<MapRegion>())
                    {
                        while (queue2.Count > 0 || queue.Count > 0)
                        {
                            if (queue.Count == 0)
                            {
                                Queue<ZoneConnection> tmp = queue;
                                queue = queue2;
                                queue2 = tmp;
                                curWave++;
                            }
                            if (curWave > maxWave) break;

                            ZoneConnection zc = queue.Dequeue();
                            TileZone zone = zc.zone;
                            MapRegion region = zc.region;
                            if (zone == null || zone.neighbours == null) continue;
                            TileZone[] neighbours = zone.neighbours;
                            for (int i = 0; i < neighbours.Length; i++)
                            {
                                TileZone nb = neighbours[i];
                                if (nb == null || nb.hasCity()) continue;
                                listPool.Clear();
                                if (!TileZone.hasZonesConnectedViaRegions(zone, nb, region, listPool)) continue;
                                for (int j = 0; j < listPool.Count; j++)
                                {
                                    ZoneConnection zc2 = new ZoneConnection(nb, listPool[j]);
                                    if (checkedSet.Add(zc2))
                                    {
                                        nb.setGoodForNewCity(false);
                                        queue2.Enqueue(zc2);
                                    }
                                }
                            }
                        }
                    }
                    return false;
                }
                catch
                {
                    return true;
                }
            }
        }

        // =====================================================================
        // .wbox persistence: flush right before the world is serialized
        // =====================================================================
        [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.currentWorldToSavedMap))]
        public static class Patch_SaveManager_CurrentWorldToSavedMap
        {
            public static void Prefix()
            {
                CK3InstitutionSystem.FlushToMapStats();
            }
        }

        // =====================================================================
        // Native window info rows
        // =====================================================================
        [HarmonyPatch(typeof(KingdomWindow), "showStatsRows")]
        public static class Patch_KingdomWindow_ShowStatsRows
        {
            public static void Postfix(KingdomWindow __instance)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                try
                {
                    Kingdom k = GetMetaObject<Kingdom>(__instance);
                    if (k == null) return;
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    if (info == null || info.Tier < 0) return;

                    if (!CK3NativeEngine.IsActive)
                    {
                        var stable = __instance.showStatRow(CK3InstitutionSystem.L("骑乘人数", "Mounted riders"),
                            CK3Cavalry.CountMounted(k) + CK3InstitutionSystem.L("  ·  骑营  →", "  ·  Stable  →"),
                            null, MetaType.None, -1L, false, "iconKings", null, null, false);
                        if (stable != null)
                        {
                            if (stable.icon != null && CK3GodPowers.HorseIcon != null)
                                stable.icon.sprite = CK3GodPowers.HorseIcon;
                            long id = k.id;
                            stable.on_click_value = () =>
                            {
                                if (GetMetaObject<Kingdom>(__instance) == k && CK3CourtAuthority.Live(k) && k.id == id)
                                    CK3CourtWindow.OpenStable(k);
                            };
                        }
                    }
                    int shownTier = (info.PrimaryTitleTier >= CK3InstitutionSystem.TierCounty) ? info.PrimaryTitleTier : info.Tier;
                    string tierTag = CK3InstitutionSystem.TierLabel(shownTier);
                    if (info.Tier > shownTier) tierTag += " · 实控" + CK3InstitutionSystem.TierLabel(info.Tier);
                    AddRow(__instance, CK3InstitutionSystem.L("主头衔等级", "Primary Title"),
                        CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k) + "  (" + tierTag + ")", "iconKings");
                    AddRow(__instance, CK3InstitutionSystem.L("政体", "Government"), CK3InstitutionSystem.GovLabel(info.Gov), "iconKingdomList");
                    AddRow(__instance, CK3InstitutionSystem.L("王权 / 继承", "Authority / Law"),
                        "Lv." + info.CrownAuth + " · " + CK3InstitutionSystem.SuccLabel(info.SuccLaw), "iconKings");
                    AddRow(__instance, CK3InstitutionSystem.L("天命 / 合法性", "Mandate / Legitimacy"),
                        info.Mandate + " / 100", "iconAge");

                    DeJureTitle core = CK3InstitutionSystem.GetDeJureKingdom(info.CoreKingdom);
                    if (core != null && core.Named)
                    {
                        string txt = core.Display;
                        DeJureTitle emp = CK3InstitutionSystem.GetDeJureEmpire(core.Parent);
                        if (emp != null && emp.Named) txt += " / " + emp.Display;
                        DeJureTitle heg = emp != null ? CK3InstitutionSystem.GetDeJureHegemony(emp.Parent) : null;
                        if (heg != null && heg.Named) txt += " / " + heg.Display;
                        AddRow(__instance, CK3InstitutionSystem.L("法理归属", "De jure realm"), txt, "iconKingdomList");
                    }
                    if (info.HeldMarquessates > 0 || info.HeldDuchies > 0 || info.HeldKingdoms > 0 || info.HeldEmpires > 0 || info.HeldHegemonies > 0)
                    {
                        List<string> parts = new List<string>(5);
                        if (info.HeldMarquessates > 0) parts.Add(info.HeldMarquessates + CK3InstitutionSystem.L(" 侯", " marq."));
                        if (info.HeldDuchies > 0) parts.Add(info.HeldDuchies + CK3InstitutionSystem.L(" 公", " duchies"));
                        if (info.HeldKingdoms > 0) parts.Add(info.HeldKingdoms + CK3InstitutionSystem.L(" 王", " kingdoms"));
                        if (info.HeldEmpires > 0) parts.Add(info.HeldEmpires + CK3InstitutionSystem.L(" 帝", " empires"));
                        if (info.HeldHegemonies > 0) parts.Add(info.HeldHegemonies + CK3InstitutionSystem.L(" 霸", " hegemonies"));
                        AddRow(__instance, CK3InstitutionSystem.L("法理持有", "De jure holdings"), string.Join(", ", parts.ToArray()), "iconKingdomList");
                    }
                    Kingdom suz = CK3TributarySystem.GetHegemon(k);
                    if (suz != null)
                    {
                        AddRow(__instance, CK3InstitutionSystem.L("效忠宗主", "Sworn Liege"), suz.name, "iconKings");
                    }
                    else
                    {
                        int vCnt = CK3TributarySystem.CountTributaries(k);
                        if (vCnt > 0) AddRow(__instance, CK3InstitutionSystem.L("旗下封臣", "Sworn Vassals"), vCnt.ToString(), "iconKings");
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[CK3TabletopMod] KingdomWindow info rows failed: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(CityWindow), "showStatsRows")]
        public static class Patch_CityWindow_ShowStatsRows
        {
            public static void Postfix(CityWindow __instance)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                try
                {
                    City c = GetMetaObject<City>(__instance);
                    if (c == null) return;

                    AddRow(__instance, CK3InstitutionSystem.L("城邑头衔", "County title"),
                        string.Format("{0} ({1}/{2}区)", CK3InstitutionSystem.L("伯国 (县)", "County"),
                            c.zones != null ? c.zones.Count : 0, MaxZonesPerCounty),
                        "iconCity");
                    if (c.hasLeader() && c.leader != null && c.leader.isAlive() && c.leader.hasClan() && c.leader.clan != null && !string.IsNullOrEmpty(c.leader.clan.name))
                    {
                        AddRow(__instance, CK3InstitutionSystem.L("领主世家", "Lord's House"), c.leader.clan.name, "iconClan");
                    }
                    DeJureTitle marq;
                    bool marqReady = CK3InstitutionSystem.IsCityInEmergentMarquessate(c, out marq);
                    if (marq != null)
                    {
                        string mName = marq.Named ? marq.Display : CK3InstitutionSystem.L("未命名侯国", "Marquessate");
                        string mState = marqReady
                            ? CK3InstitutionSystem.L("已确立", "Ready")
                            : string.Format(CK3InstitutionSystem.L("筹建 {0}/{1}", "Building {0}/{1}"), marq.BuiltChildCount, marq.TotalChildCount);
                        AddRow(__instance, CK3InstitutionSystem.L("所属侯国", "De jure marquessate"),
                            mName + " · " + mState, "iconKingdomList");
                    }
                    AddRow(__instance, CK3InstitutionSystem.L("采邑 / 行省", "Fief / Province"),
                        CK3InstitutionSystem.FiefLabel(CK3InstitutionSystem.GetCityFiefMode(c)) + " · " + CK3InstitutionSystem.ProvLabel(CK3InstitutionSystem.GetCityProvType(c)),
                        "iconKingdomList");

                    int di, ki, ei;
                    CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei);
                    DeJureTitle duchy = CK3InstitutionSystem.GetDuchy(di);
                    if (duchy != null && duchy.Named) AddRow(__instance, CK3InstitutionSystem.L("法理公国", "De jure duchy"), duchy.Display, "iconKingdomList");
                    DeJureTitle kingdom = CK3InstitutionSystem.GetDeJureKingdom(ki);
                    if (kingdom != null && kingdom.Named) AddRow(__instance, CK3InstitutionSystem.L("法理王国", "De jure kingdom"), kingdom.Display, "iconKingdomList");

                    Kingdom owner = c.kingdom;
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(owner);
                    if (info != null && ki >= 0 && info.CoreKingdom >= 0)
                    {
                        string status;
                        if (ki == info.CoreKingdom) status = CK3InstitutionSystem.L("法理正统", "Rightful (de jure)");
                        else
                        {
                            int yrs = duchy != null && duchy.HolderId == owner.id ? duchy.HoldYears : 0;
                            status = CK3InstitutionSystem.L("非法理征服", "Foreign conquest") + " (" + yrs + "/60" + CK3InstitutionSystem.L("年", "y") + ")";
                        }
                        AddRow(__instance, CK3InstitutionSystem.L("法理状态", "De jure status"), status, "iconClock");
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[CK3TabletopMod] CityWindow info rows failed: " + ex.Message);
                }
            }
        }

        private static string MountAction(Actor actor)
        {
            if (CK3Cavalry.IsMounted(actor)) return CK3InstitutionSystem.L("下马  →", "Dismount  →");
            if (CK3Cavalry.GetHorse(actor) != null) return CK3InstitutionSystem.L("上马  →", "Mount  →");
            return CK3InstitutionSystem.L("领马并骑乘  →", "Claim and mount  →");
        }

        private static void ShowMountRows(UnitWindow window, Actor actor)
        {
            if (CK3NativeEngine.IsActive || !actor.isAlive()) return;
            if (CK3Cavalry.IsHorse(actor))
            {
                AddRow(window, CK3InstitutionSystem.L("战马", "Warhorse"), CK3Cavalry.Describe(actor), "iconKings");
                return;
            }
            if (!CK3Cavalry.Eligible(actor)) return;
            KeyValueField status = window.showStatRow(CK3InstitutionSystem.L("坐骑", "Steed"),
                CK3Cavalry.Describe(actor), null, MetaType.None, -1L, false, "iconKings", null, null, false);
            if (status != null)
            {
                if (status.icon != null && CK3GodPowers.HorseIcon != null)
                    status.icon.sprite = CK3GodPowers.HorseIcon;
                Kingdom home = actor.kingdom;
                long person = actor.id;
                if (CK3CourtAuthority.Live(home))
                    status.on_click_value = () =>
                    {
                        if (SelectedUnit.unit == actor && CK3Cavalry.Eligible(actor) &&
                            actor.kingdom == home && actor.id == person)
                            CK3CourtWindow.OpenStable(home, person);
                    };
            }
            if (CK3LordPlaySystem.IsActive && (actor.kingdom == null ||
                actor.kingdom != CK3LordPlaySystem.GetPlayerKingdom())) return;
            KeyValueField action = window.showStatRow(CK3InstitutionSystem.L("骑乘指令", "Riding"),
                MountAction(actor), null, MetaType.None, -1L, false, "iconKings", null, null, false);
            if (action == null) return;
            long id = actor.id;
            action.on_click_value = () =>
            {
                if (SelectedUnit.unit != actor || !CK3Cavalry.Eligible(actor) || actor.id != id ||
                    action == null || action.value == null || action.value.text != MountAction(actor) ||
                    (CK3LordPlaySystem.IsActive && (actor.kingdom == null ||
                    actor.kingdom != CK3LordPlaySystem.GetPlayerKingdom()))) return;
                string message;
                CK3Cavalry.TryToggle(actor, out message);
                if (status != null && status.value != null) status.value.text = CK3Cavalry.Describe(actor);
                action.value.text = MountAction(actor);
                CK3FolioUI.Toast(message);
            };
        }

        [HarmonyPatch(typeof(UnitWindow), "showStatsRows")]
        public static class Patch_UnitWindow_ShowStatsRows
        {
            public static void Postfix(UnitWindow __instance)
            {
                if (World.world == null || SmoothLoader.isLoading()) return;
                try
                {
                    Actor a = SelectedUnit.unit;
                    if (a == null || a.isRekt()) return;

                    // The F7 view switch does not dismount anyone. Keep their controls
                    // available in vanilla 2D and allow existing riders to dismount.
                    if (TabletopConfig.EnableInstitutions || CK3Cavalry.IsMounted(a))
                        ShowMountRows(__instance, a);
                    if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                    if (a.isAlive() && a.isAdult() && a.language != null && a.language.isAlive())
                    {
                        KeyValueField study = __instance.showStatRow(CK3InstitutionSystem.L("译馆 · 择师", "Language school"),
                            CK3LanguageSchool.LearnerSummary(a) + " →", null, MetaType.None, -1L, false, "iconLanguage", null, null, false);
                        if (study != null)
                        {
                            study.on_click_value = () =>
                            {
                                if (SelectedUnit.unit == a && CK3LanguageSchool.SelectLearner(a))
                                    CK3MetaWideWindowPatches.OpenLanguage(a.language, false);
                            };
                        }
                    }

                    if (a.isKing() && a.kingdom != null)
                    {
                        KingdomInstitution info = CK3InstitutionSystem.GetInfo(a.kingdom);
                        if (info != null && info.Tier >= 0)
                        {
                            AddRow(__instance, CK3InstitutionSystem.L("君主主头衔", "Primary Title"),
                                CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(a.kingdom), "iconKings");
                            AddRow(__instance, CK3InstitutionSystem.L("政体", "Government"), CK3InstitutionSystem.GovLabel(info.Gov), "iconKingdomList");
                        }
                    }
                    else if (a.isCityLeader() && a.city != null)
                    {
                        AddRow(__instance, CK3InstitutionSystem.L("封邑头衔", "Landed title"),
                            CK3InstitutionSystem.L("伯爵", "Count") + " · " + a.city.name,
                            "iconCity");
                        int di, ki, ei;
                        CK3InstitutionSystem.GetCityDeJure(a.city, out di, out ki, out ei);
                        DeJureTitle duchy = CK3InstitutionSystem.GetDuchy(di);
                        if (duchy != null && duchy.Named)
                        {
                            AddRow(__instance, CK3InstitutionSystem.L("法理公国", "De jure duchy"), duchy.Display, "iconKingdomList");
                        }
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[CK3TabletopMod] UnitWindow info rows failed: " + ex.Message);
                }
            }
        }
    }
}
