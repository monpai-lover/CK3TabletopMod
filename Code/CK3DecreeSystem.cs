using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Represents a single active 5-year royal decree issued by a kingdom.
    /// </summary>
    public sealed class ActiveDecreeRecord
    {
        public long KingdomId;
        public int Type;
        public int StartYear;
        public int EndYear;

        public int YearsLeft(int currentYear)
        {
            return Math.Max(0, EndYear - currentYear);
        }
    }

    /// <summary>
    /// T1 Court Decrees System (朝廷诏令 · 最多同时颁行 3 道长期国策).
    /// - Compact persistence in MapStats.custom_data["ck3_decrees"].
    /// - O(active decrees) yearly execution with zero per-frame allocations.
    /// - Works seamlessly for both WorldBox God Mode and [F5] Lord Play Mode.
    /// </summary>
    public static class CK3DecreeSystem
    {
        private const string MapStatsKey = "ck3_decrees";

        public const int MaxDecrees = 3;
        public const int DecreeDurationYears = 5;

        public const int DecreeFrontier = 0;    // 徙民实边：城邑人口成长 + 降动荡
        public const int DecreeAcademy = 1;     // 兴学教化：天命+3/年、降低文化摩擦
        public const int DecreeTaxRelief = 2;   // 减税赈灾：大幅降低国内动荡 + 天命+2、小额花费金币
        public const int DecreeMilitary = 3;    // 整饬军备：增强军队与首都征兵
        public const int DecreeIntegration = 4; // 奖励通婚：推进异文化城邑向本国文化同化并降动荡
        public const int DecreeTypeCount = 5;

        private static readonly int[] IssueCostGold = { 15, 20, 25, 25, 15 };

        private static readonly List<ActiveDecreeRecord> AllDecrees = new List<ActiveDecreeRecord>(32);
        private static MapStats _loadedMap;
        private static SaveCustomData _loadedData;

        public static void OnWorldCleared()
        {
            AllDecrees.Clear();
            _loadedMap = null;
            _loadedData = null;
        }

        public static void EnsureLoaded()
        {
            BindMap();
        }

        // A loader can replace the save data while reusing the MapStats object.
        private static bool BoundTo(MapStats map)
        {
            return map != null && ReferenceEquals(_loadedMap, map) && ReferenceEquals(_loadedData, map.custom_data);
        }

        private static bool BindMap(bool issuing = false)
        {
            MapStats map = World.world == null ? null : World.world.map_stats;
            if (map == null || SmoothLoader.isLoading()) return false;
            if (BoundTo(map)) return true;
            OnWorldCleared();
            // A query from a window can precede the map's year or save data.
            // Only issuing the first decree needs a ledger on a blank map.
            if (Date.getCurrentYear() < 0 || (map.custom_data == null && !issuing)) return false;
            _loadedMap = map;
            _loadedData = map.custom_data;
            if (_loadedData != null) ReadDecrees(_loadedData);
            return true;
        }

        private static bool Ready(Kingdom realm, bool issuing = false)
        {
            return CK3CourtAuthority.Live(realm) && BindMap(issuing);
        }

        private static void ReadDecrees(SaveCustomData data)
        {
            string raw;
            data.get(MapStatsKey, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;

            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                string[] f = parts[i].Split(',');
                if (f.Length < 4) continue;
                long kid;
                int dtype, sy, ey;
                if (long.TryParse(f[0], out kid) &&
                    int.TryParse(f[1], out dtype) &&
                    int.TryParse(f[2], out sy) &&
                    int.TryParse(f[3], out ey))
                {
                    if (dtype >= 0 && dtype < DecreeTypeCount && ey > sy)
                    {
                        AllDecrees.Add(new ActiveDecreeRecord
                        {
                            KingdomId = kid,
                            Type = dtype,
                            StartYear = sy,
                            EndYear = ey
                        });
                    }
                }
            }
        }

        public static void FlushToMapStats()
        {
            // Saving immediately after loading can precede the first decree
            // query. The existing record is still authoritative in that case.
            if (World.world == null || !BoundTo(World.world.map_stats) || SmoothLoader.isLoading()) return;
            if (_loadedData == null) _loadedData = _loadedMap.custom_data = new SaveCustomData();

            if (AllDecrees.Count == 0)
            {
                _loadedData.set(MapStatsKey, string.Empty);
                return;
            }

            StringBuilder sb = new StringBuilder(128);
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(r.KingdomId).Append(',')
                  .Append(r.Type).Append(',')
                  .Append(r.StartYear).Append(',')
                  .Append(r.EndYear);
            }
            _loadedData.set(MapStatsKey, sb.ToString());
        }

        public static string DecreeLabel(int type)
        {
            switch (type)
            {
                case DecreeFrontier: return CK3InstitutionSystem.L("徙民实边", "Frontier Settlement");
                case DecreeAcademy: return CK3InstitutionSystem.L("兴学教化", "Imperial Academy");
                case DecreeTaxRelief: return CK3InstitutionSystem.L("减税赈灾", "Tax Relief & Grain");
                case DecreeMilitary: return CK3InstitutionSystem.L("整饬军备", "Martial Reform");
                case DecreeIntegration: return CK3InstitutionSystem.L("奖励通婚", "Cultural Integration");
                default: return CK3InstitutionSystem.L("未知诏令", "Unknown Decree");
            }
        }

        public static string DecreeDesc(int type)
        {
            switch (type)
            {
                case DecreeFrontier:
                    return CK3InstitutionSystem.L(
                        "持续 5 年：每年向边疆小城迁入百姓并补充粮草，动荡 -10。",
                        "5y: Boosts border city population & food yearly; reduces unrest -10.");
                case DecreeAcademy:
                    return CK3InstitutionSystem.L(
                        "持续 5 年：每年天命 +3，君主才智精进，文化摩擦显著降低。",
                        "5y: Mandate +3/year, enriches ruler learning, lowers cultural friction.");
                case DecreeTaxRelief:
                    return CK3InstitutionSystem.L(
                        "持续 5 年：每年花费至多 8 金赈济，大幅压低动荡 -18 且天命 +2/年。",
                        "5y: Up to 8g/year upkeep; major unrest relief (-18) & Mandate +2/year.");
                case DecreeMilitary:
                    return CK3InstitutionSystem.L(
                        "持续 5 年：每年于首都征募精锐卫士并整训回血，增强战备。",
                        "5y: Recruits bonus capital warriors yearly and restores army health.");
                case DecreeIntegration:
                    return CK3InstitutionSystem.L(
                        "持续 5 年，异文化城邑每年融汇 +" + CK3IntegrationRules.MarriageBonus + "，自治或失守时暂停。动荡 -8。",
                        "For 5 years, foreign-culture towns gain +" + CK3IntegrationRules.MarriageBonus +
                        " integration per year unless autonomous or occupied. Unrest -8.");
                default:
                    return string.Empty;
            }
        }

        public static int GetIssueCostGold(int type)
        {
            if (type < 0 || type >= IssueCostGold.Length) return 20;
            return IssueCostGold[type];
        }

        public static List<ActiveDecreeRecord> GetActiveDecrees(Kingdom k)
        {
            List<ActiveDecreeRecord> list = new List<ActiveDecreeRecord>(MaxDecrees);
            if (!Ready(k)) return list;
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r != null && r.KingdomId == k.id && r.EndYear > curYear)
                {
                    list.Add(r);
                }
            }
            return list;
        }

        public static bool HasDecree(Kingdom k, int decreeType)
        {
            if (!Ready(k)) return false;
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r != null && r.KingdomId == k.id && r.Type == decreeType && r.EndYear > curYear)
                {
                    return true;
                }
            }
            return false;
        }

        internal static int IntegrationYearsLeft(Kingdom realm, int? applyingYear = null)
        {
            if (!Ready(realm)) return 0;
            int year = applyingYear ?? Date.getCurrentYear();
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null || r.KingdomId != realm.id || r.Type != DecreeIntegration) continue;
                int years = CK3IntegrationRules.MarriageYears(r.StartYear, r.EndYear, year, applyingYear.HasValue);
                if (years > 0) return Math.Min(DecreeDurationYears, years);
            }
            return 0;
        }

        public static int GetYearlyMandateBonus(Kingdom k)
        {
            if (!Ready(k)) return 0;
            int curYear = Date.getCurrentYear();
            int bonus = 0;
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null || r.KingdomId != k.id || r.EndYear <= curYear) continue;
                if (r.Type == DecreeAcademy) bonus += 3;
                else if (r.Type == DecreeTaxRelief) bonus += 2;
            }
            return bonus;
        }

        public static int GetUnrestReductionBonus(Kingdom k)
        {
            if (!Ready(k)) return 0;
            int curYear = Date.getCurrentYear();
            int red = 0;
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null || r.KingdomId != k.id || r.EndYear <= curYear) continue;
                if (r.Type == DecreeTaxRelief) red += 18;
                else if (r.Type == DecreeFrontier) red += 10;
                else if (r.Type == DecreeIntegration) red += 8;
                else if (r.Type == DecreeAcademy) red += 5;
            }
            return red;
        }

        // Resolve the ruler again at the point of payment. A kingdom can keep
        // the same ID across succession, and a realm window can outlive a map.
        private static bool CanSign(Kingdom k, Actor signer)
        {
            return signer != null && !CK3MapReplaySystem.IsReplaying &&
                CK3CourtAuthority.Ruler(k) == signer && CK3CourtAuthority.CanSign(k, signer);
        }

        public static bool TryIssueDecree(Kingdom k, int decreeType, out string msg)
        {
            return TryIssueDecree(k, decreeType, CK3CourtAuthority.Ruler(k), out msg);
        }

        internal static bool TryIssueDecree(Kingdom k, int decreeType, Actor ruler, out string msg)
        {
            if (!Ready(k, issuing: true) || !CanSign(k, ruler))
            {
                msg = CK3InstitutionSystem.L("请由本国在位君主颁令，君主更替后请重开内政。", "Only the current ruler may issue a decree. Reopen after succession.");
                return false;
            }
            if (decreeType < 0 || decreeType >= DecreeTypeCount)
            {
                msg = CK3InstitutionSystem.L("未知的诏令类型。", "Unknown decree type.");
                return false;
            }

            int curYear = Date.getCurrentYear();
            int activeCount = 0;
            for (int i = 0; i < AllDecrees.Count; i++)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null || r.KingdomId != k.id || r.EndYear <= curYear) continue;
                activeCount++;
                if (r.Type == decreeType)
                {
                    msg = string.Format(
                        CK3InstitutionSystem.L("「{0}」已在施行中（剩余 {1} 年）。", "{0} is already active ({1}y left)."),
                        DecreeLabel(decreeType), r.YearsLeft(curYear));
                    return false;
                }
            }

            if (activeCount >= MaxDecrees)
            {
                msg = string.Format(
                    CK3InstitutionSystem.L("朝廷最多同时颁行 {0} 道诏令，请先撤回一道。", "Max {0} active decrees at once."),
                    MaxDecrees);
                return false;
            }

            int cost = GetIssueCostGold(decreeType);
            if (ruler.money < cost)
            {
                msg = string.Format(
                    CK3InstitutionSystem.L("君主私库不足（颁行需 {0} 金，现有 {1} 金）。", "Insufficient treasury (need {0}g, have {1}g)."),
                    cost, ruler.money);
                return false;
            }

            MapStats map = _loadedMap;
            SaveCustomData data = _loadedData;
            long kingdomId = k.id;
            bool lord = CK3LordPlaySystem.IsActive;
            if (!CK3CourtFunds.Settle(ruler, -cost, () =>
            {
                // Native spending effects may change the current map or ruler.
                if (!Ready(k, issuing: true) || !ReferenceEquals(map, _loadedMap) ||
                    !ReferenceEquals(data, _loadedData) || Date.getCurrentYear() != curYear ||
                    lord != CK3LordPlaySystem.IsActive || k.id != kingdomId || !CanSign(k, ruler) ||
                    HasDecree(k, decreeType) || GetActiveDecrees(k).Count >= MaxDecrees) return false;
                AllDecrees.Add(new ActiveDecreeRecord
                {
                    KingdomId = kingdomId,
                    Type = decreeType,
                    StartYear = curYear,
                    EndYear = curYear + DecreeDurationYears
                });
                return true;
            }))
            {
                msg = CK3InstitutionSystem.L("未能结算，诏令未颁行。请重新核对国库与君主。", "No decree issued. Recheck the ruler and treasury.");
                return false;
            }

            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(10, -2,
                    "颁行朝廷诏令「" + DecreeLabel(decreeType) + "」（持续 5 年）。",
                    "Issued Royal Decree: " + DecreeLabel(decreeType) + " (5y).");
            }

            msg = string.Format(
                CK3InstitutionSystem.L("📜 已颁行「{0}」（耗费 {1} 金，持续 {2} 年）！", "Issued {0} ({1}g, {2}y)!"),
                DecreeLabel(decreeType), cost, DecreeDurationYears);
            return true;
        }

        // Retain the immediate slot API for other callers. UI callbacks bind
        // the exact record, so an expired row cannot revoke its successor.
        public static bool TryCancelDecree(Kingdom k, int slotIdx, out string msg)
        {
            List<ActiveDecreeRecord> active = GetActiveDecrees(k);
            return TryCancelDecree(k, slotIdx >= 0 && slotIdx < active.Count ? active[slotIdx] : null, out msg);
        }

        internal static bool TryCancelDecree(Kingdom k, ActiveDecreeRecord expected, out string msg)
        {
            return TryCancelDecree(k, expected, CK3CourtAuthority.Ruler(k), out msg);
        }

        internal static bool TryCancelDecree(Kingdom k, ActiveDecreeRecord expected, Actor signer, out string msg)
        {
            if (!Ready(k) || !CanSign(k, signer))
            {
                msg = CK3InstitutionSystem.L("请由本国在位君主撤回诏令。", "Only the current ruler may revoke a decree.");
                return false;
            }
            int foundIdx = expected == null ? -1 : AllDecrees.IndexOf(expected);
            if (foundIdx < 0 || expected.KingdomId != k.id || expected.EndYear <= Date.getCurrentYear())
            {
                msg = CK3InstitutionSystem.L("原诏令已变更或到期，请重新核对。", "This decree changed or expired. Recheck the list.");
                return false;
            }

            int removedType = AllDecrees[foundIdx].Type;
            AllDecrees.RemoveAt(foundIdx);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(
                CK3InstitutionSystem.L("已撤回诏令「{0}」。", "Revoked decree: {0}."),
                DecreeLabel(removedType));
            return true;
        }

        public static void YearlyTick()
        {
            if (World.world != null) YearlyTick(Date.getCurrentYear());
        }

        // New time may already be queued while this year's stages are running.
        internal static void YearlyTick(int curYear)
        {
            if (World.world == null || World.world.kingdoms == null || !BindMap() || AllDecrees.Count == 0) return;

            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            bool changed = false;

            for (int i = AllDecrees.Count - 1; i >= 0; i--)
            {
                ActiveDecreeRecord r = AllDecrees[i];
                if (r == null)
                {
                    AllDecrees.RemoveAt(i);
                    changed = true;
                    continue;
                }

                Kingdom k = World.world.kingdoms.get(r.KingdomId);
                if (k == null || !k.isAlive() || k.isRekt() || !k.isCiv())
                {
                    AllDecrees.RemoveAt(i);
                    changed = true;
                    continue;
                }

                // Decrees begin now, but settle the first full year at start + 1.
                // An order placed partway through the queue gets no retroactive tick.
                if (curYear <= r.StartYear) continue;
                if (curYear > r.EndYear)
                {
                    AllDecrees.RemoveAt(i);
                    continue;
                }

                // The culture stage follows this one and can be separated by
                // a save. Keep the final interval until the next annual sweep.
                // Expired entries already take no slot and grant no live perks.
                if (r.Type == DecreeIntegration)
                {
                    if (curYear != r.EndYear) continue;
                }
                else ApplyYearlyDecreeEffect(k, r.Type);

                if (curYear >= r.EndYear)
                {
                    // Completion bonus on final year
                    if (r.Type == DecreeAcademy || r.Type == DecreeTaxRelief)
                    {
                        AdjustMandate(k, 2);
                    }
                    if (k == playerK && TabletopControlUI.Instance != null)
                    {
                        TabletopControlUI.Instance.ShowToast(string.Format(
                            CK3InstitutionSystem.L("📜 诏令「{0}」五年期满功成，可再颁新策！", "Decree {0} completed its 5-year term!"),
                            DecreeLabel(r.Type)));
                    }
                    if (r.Type != DecreeIntegration) AllDecrees.RemoveAt(i);
                    changed = true;
                }
            }

            if (changed)
            {
                // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)
                CK3InstitutionSystem.NotifyExternalStateChanged();
            }
        }

        private static void ApplyYearlyDecreeEffect(Kingdom k, int decreeType)
        {
            Actor ruler = CK3CourtAuthority.Ruler(k);

            switch (decreeType)
            {
                case DecreeFrontier:
                {
                    // Boost up to 2 smallest / border cities with food & settlers
                    if (k.cities == null || k.cities.Count == 0) break;
                    int boosted = 0;
                    for (int i = 0; i < k.cities.Count && boosted < 2; i++)
                    {
                        City c = k.cities[i];
                        if (c == null || !c.isAlive()) continue;
                        if (c.isCapitalCity() && k.cities.Count > 1) continue;
                        c.addResourcesToRandomStockpile("wheat", 10);
                        int pop = c.getPopulationPeople();
                        int popMax = c.getPopulationMaximum();
                        if (pop < popMax - 1 && pop < 120)
                        {
                            SpawnDecreeCitizen(k, c, ruler, false);
                            SpawnDecreeCitizen(k, c, ruler, false);
                        }
                        boosted++;
                    }
                    break;
                }
                case DecreeAcademy:
                {
                    AdjustMandate(k, 3);
                    if (ruler != null)
                    {
                        ruler.addExperience(15);
                    }
                    break;
                }
                case DecreeTaxRelief:
                {
                    if (ruler != null && ruler.money > 0)
                    {
                        int upkeep = Math.Min(8, ruler.money);
                        // Native loot and spendable money are separate balances.
                        if (!CK3CourtFunds.Settle(ruler, -upkeep, () => CK3CourtAuthority.Ruler(k) == ruler))
                            break;
                    }
                    AdjustMandate(k, 2);
                    if (k.cities != null)
                    {
                        int lim = Math.Min(k.cities.Count, 6);
                        for (int i = 0; i < lim; i++)
                        {
                            City c = k.cities[i];
                            if (c != null && c.isAlive())
                                c.addResourcesToRandomStockpile("bread", 8);
                        }
                    }
                    break;
                }
                case DecreeMilitary:
                {
                    City cap = k.capital;
                    if (cap != null && cap.isAlive())
                    {
                        int warriors = k.countTotalWarriors();
                        if (warriors < 80 && cap.getPopulationPeople() < cap.getPopulationMaximum() + 4)
                        {
                            for (int s = 0; s < 3; s++)
                            {
                                SpawnDecreeCitizen(k, cap, ruler, true);
                            }
                        }
                        // Restore health of capital army slightly
                        if (cap.army != null && cap.army.isAlive() && cap.army.units != null)
                        {
                            int cnt = Math.Min(cap.army.units.Count, 24);
                            for (int u = 0; u < cnt; u++)
                            {
                                Actor unit = cap.army.units[u];
                                if (unit != null && unit.isAlive() && unit.getHealth() < unit.getMaxHealth())
                                {
                                    unit.setHealth(Mathf.Min(unit.getMaxHealth(), unit.getHealth() + 20));
                                }
                            }
                        }
                    }
                    break;
                }
            }
        }

        private static void SpawnDecreeCitizen(Kingdom k, City c, Actor ruler, bool asWarrior)
        {
            if (World.world == null || World.world.units == null || c == null) return;
            WorldTile t = c.getTile();
            if (t == null) return;
            string raceId = (ruler != null && ruler.asset != null) ? ruler.asset.id : "human";
            Subspecies sub = ruler != null ? ruler.subspecies : null;
            Actor u = World.world.units.spawnNewUnit(raceId, t, false, false, 6f, sub, false, true);
            if (u == null) return;
            u.setKingdom(k);
            u.joinCity(c);
            if (asWarrior)
            {
                u.setProfession(UnitProfession.Warrior, true);
                if (c.army != null && c.army.isAlive()) u.setArmy(c.army);
            }
        }

        private static void AdjustMandate(Kingdom k, int delta)
        {
            if (k == null || k.data == null || delta == 0) return;
            int m;
            k.data.get("ck3_mandate", out m, 65);
            m = Mathf.Clamp(m + delta, 0, 100);
            k.data.set("ck3_mandate", m);
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null) info.Mandate = m;
        }
    }
}
