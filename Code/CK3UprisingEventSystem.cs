using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    public sealed partial class CK3UprisingEventData
    {
        internal readonly MapStats SourceMap = World.world?.map_stats;
    }

    // The court, lord HUD and legacy controls all dispatch these decisions.
    // Apply the same ownership and treasury checks regardless of which UI is open.
    internal static class CK3UrgentDecision
    {
        internal static bool Ready
        {
            get
            {
                return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                    !SmoothLoader.isLoading() && !CK3MapReplaySystem.IsReplaying && World.world != null &&
                    World.world.map_stats != null && World.world.kingdoms != null && World.world.units != null;
            }
        }

        internal static int Mandate(Kingdom realm)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(realm);
            realm.data.get("ck3_mandate", out int value, info != null ? info.Mandate : 65);
            return Mathf.Clamp(value, 0, 100);
        }

        internal static int AdjustMandate(Kingdom realm, int delta)
        {
            int before = Mandate(realm);
            int after = Mathf.Clamp(before + delta, 0, 100);
            realm.data.set("ck3_mandate", after);
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(realm);
            if (info != null) info.Mandate = after;
            return after - before;
        }

        // In WorldBox, loot and the ruler's displayed private purse are separate
        // balances. Check both ends before any all-or-nothing transfer.
        internal static bool TryPay(Kingdom from, Kingdom to, int amount, out string message)
        {
            Actor payer = CK3CourtAuthority.Ruler(from), recipient = CK3CourtAuthority.Ruler(to);
            if (payer == null || recipient == null || payer == recipient || amount <= 0)
            {
                message = CK3InstitutionSystem.L("双方须各有在位君主，未扣金。", "Both realms need a reigning ruler. No gold spent.");
                return false;
            }
            if (payer.money < amount)
            {
                message = string.Format(CK3InstitutionSystem.L("需 {0} 金，私库现有 {1} 金。此次未付款。",
                    "Need {0} gold, treasury holds {1}. No gold spent."), amount, payer.money);
                return false;
            }
            if (recipient.money > 99999 - amount)
            {
                message = CK3InstitutionSystem.L("对方私库已无余地，未扣金。", "The receiving treasury lacks room. No gold spent.");
                return false;
            }
            if (!CK3CourtFunds.Transfer(payer, recipient, amount, true))
            {
                message = CK3InstitutionSystem.L("交割未完成，双方私库余额不变。", "Payment failed. Neither balance changed.");
                return false;
            }
            message = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// CK3-Style Uprising &amp; Peasant/Cultural Revolt Event Gameplay.
    /// Converts rebellions into rich interactive events with 4 strategic choices:
    ///   1. 铁血镇压 (Spawns real hostile CK3 起义军 Kingdom with WarTypeLibrary.rebellion!)
    ///   2. 怀柔减税 (Pay 35g or lose Mandate to appease peacefully)
    ///   3. 准许自治分封 (Grant autonomy as loyal Vassal Duchy/County!)
    ///   4. 暗杀/分化首领 (Intrigue/Prestige gamble: dissolve cleanly or spark larger revolt!)
    /// Works in BOTH God Mode (floating alert pill + native stone ScrollWindow) AND [F5] Lord Mode!
    /// </summary>
    public static class CK3UprisingEventSystem
    {
        public const string WindowId = "ck3_uprising_event";
        private const string KeyIsUprising = "ck3_is_uprising";
        private const string KeyCityUnrestMapStats = "ck3_city_unrest";
        private const string KeyPolicingLaw = "ck3_policing_law";
        public const string KeyFormerKingdomId = "ck3_former_kingdom_id";

        // 3 Policing Laws (3 档治安律法)
        public const int PolicingAutonomous = 0;   // 乡里自治：-4/年、+1 天命
        public const int PolicingRoyalPatrol = 1;  // 王室巡警：-10/年
        public const int PolicingBaojia = 2;       // 保甲连坐：-16/年、-2 天命/年

        public static CK3UprisingEventData PendingEvent { get; private set; }
        private static readonly Dictionary<long, int> CityUnrestMap = new Dictionary<long, int>(128);
        private static bool _unrestLoaded;
        private static int _nextId = 1;
        private static int _lastEventYear = -10;
        private static bool _resolving;

        public static bool IsWindowOpen
        {
            get { return CK3CourtWindow.Visible || CK3InternalAffairsNativeWindow.IsOpen; }
        }

        public static void OnWorldCleared()
        {
            PendingEvent = null;
            CityUnrestMap.Clear();
            _unrestLoaded = false;
            _lastEventYear = -10;
            _nextId = 1;
        }

        private const string RevoltKey = "ck3_urgent_revolt_v1";
        private const string RevoltYearKey = "ck3_urgent_revolt_year_v1";

        internal static void RestoreDispatch(SaveCustomData saved, int year)
        {
            PendingEvent = null;
            saved.get(RevoltYearKey, out int last, -10);
            _lastEventYear = last >= 0 && last <= year ? last : -10;
            saved.get(RevoltKey, out string raw, string.Empty);
            var item = CK3CourtDispatches.Uprising(raw, year);
            if (item == null || World.world.cities == null || !Locate(item, out Kingdom k, out City c)) return;
            item.KingdomName = k.name;
            item.CityName = c.name;
            PendingEvent = item;
            _lastEventYear = Math.Max(_lastEventYear, item.SpawnedYear);
            _nextId = item.Id + 1;
        }

        internal static void SaveDispatch(SaveCustomData saved)
        {
            saved.set(RevoltKey, CK3CourtDispatches.Write(PendingEvent));
            saved.set(RevoltYearKey, _lastEventYear);
        }

        private static void EnsureUnrestLoaded()
        {
            if (_unrestLoaded) return;
            _unrestLoaded = true;
            CityUnrestMap.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            string raw;
            World.world.map_stats.custom_data.get(KeyCityUnrestMapStats, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                int colon = parts[i].IndexOf(':');
                if (colon <= 0 || colon >= parts[i].Length - 1) continue;
                long cid;
                int val;
                if (long.TryParse(parts[i].Substring(0, colon), out cid) && int.TryParse(parts[i].Substring(colon + 1), out val))
                {
                    CityUnrestMap[cid] = Mathf.Clamp(val, 0, 100);
                }
            }
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            EnsureUnrestLoaded();
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            if (CityUnrestMap.Count == 0)
            {
                World.world.map_stats.custom_data.set(KeyCityUnrestMapStats, string.Empty);
                return;
            }
            StringBuilder sb = new StringBuilder(256);
            foreach (KeyValuePair<long, int> kv in CityUnrestMap)
            {
                if (kv.Value <= 0) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append(':').Append(kv.Value);
            }
            World.world.map_stats.custom_data.set(KeyCityUnrestMapStats, sb.ToString());
        }

        public static int GetCityUnrest(City c)
        {
            if (c == null || !c.isAlive()) return 0;
            EnsureUnrestLoaded();
            int val;
            if (CityUnrestMap.TryGetValue(c.id, out val))
                return Mathf.Clamp(val, 0, 100);
            return 0;
        }

        public static void AdjustCityUnrest(City c, int delta)
        {
            if (c == null || !c.isAlive() || delta == 0) return;
            EnsureUnrestLoaded();
            int cur;
            CityUnrestMap.TryGetValue(c.id, out cur);
            int next = Mathf.Clamp(cur + delta, 0, 100);
            if (next <= 0) CityUnrestMap.Remove(c.id);
            else CityUnrestMap[c.id] = next;
        }

        // =====================================================================
        // T2: 3 Policing Laws (乡里自治 / 王室巡警 / 保甲连坐)
        // =====================================================================

        public static int GetPolicingLaw(Kingdom k)
        {
            if (k == null || k.data == null) return PolicingAutonomous;
            int law;
            k.data.get(KeyPolicingLaw, out law, PolicingAutonomous);
            return Mathf.Clamp(law, PolicingAutonomous, PolicingBaojia);
        }

        public static bool SetPolicingLaw(Kingdom k, int law, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = CK3InstitutionSystem.L("国家无效，无法更改治安律法。", "Invalid kingdom.");
                return false;
            }
            int clamped = Mathf.Clamp(law, PolicingAutonomous, PolicingBaojia);
            int cur = GetPolicingLaw(k);
            if (cur == clamped)
            {
                msg = string.Format(CK3InstitutionSystem.L("当前已施行「{0}」。", "Already using {0}."), PolicingLawLabel(clamped));
                return false;
            }
            k.data.set(KeyPolicingLaw, clamped);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format(CK3InstitutionSystem.L("⚖ 治安律法已切换为「{0}」（{1}）", "Policing Law set to {0} ({1})"), PolicingLawLabel(clamped), PolicingLawDesc(clamped));
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(5, 0, msg, msg);
            }
            return true;
        }

        public static string PolicingLawLabel(int law)
        {
            switch (law)
            {
                case PolicingAutonomous: return CK3InstitutionSystem.L("乡里自治", "Local Autonomy");
                case PolicingRoyalPatrol: return CK3InstitutionSystem.L("王室巡警", "Royal Patrols");
                case PolicingBaojia: return CK3InstitutionSystem.L("保甲连坐", "Baojia Mutual Watch");
                default: return CK3InstitutionSystem.L("乡里自治", "Local Autonomy");
            }
        }

        public static string PolicingLawDesc(int law)
        {
            switch (law)
            {
                case PolicingAutonomous: return CK3InstitutionSystem.L("动荡 -4/年 · 天命 +1/年（温和养民）", "Unrest -4/y · Mandate +1/y");
                case PolicingRoyalPatrol: return CK3InstitutionSystem.L("动荡 -10/年 · 天命无损（均衡治安）", "Unrest -10/y · Neutral Mandate");
                case PolicingBaojia: return CK3InstitutionSystem.L("动荡 -16/年 · 天命 -2/年（高压维稳）", "Unrest -16/y · Mandate -2/y");
                default: return string.Empty;
            }
        }

        /// <summary>Returns true if realm has >= 4 cities and over half are boiling (unrest >= 65).</summary>
        public static bool IsRealmInGrandChaos(Kingdom k, out int boilingCount, out int totalCount)
        {
            boilingCount = 0;
            totalCount = 0;
            if (k == null || !k.isAlive() || k.cities == null) return false;
            EnsureUnrestLoaded();
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c == null || !c.isAlive()) continue;
                totalCount++;
                if (GetCityUnrest(c) >= 65) boilingCount++;
            }
            return totalCount >= 4 && boilingCount * 2 > totalCount;
        }

        public static Kingdom GetFormerOwnerKingdom(City c)
        {
            if (c == null || c.data == null || World.world == null || World.world.kingdoms == null) return null;
            string raw;
            c.data.get(KeyFormerKingdomId, out raw, string.Empty);
            long fid = -1L;
            if (!string.IsNullOrEmpty(raw)) long.TryParse(raw, out fid);
            if (fid <= 0L)
            {
                int oldInt;
                c.data.get(KeyFormerKingdomId, out oldInt, -1);
                if (oldInt > 0) fid = oldInt;
            }
            if (fid <= 0L || (c.kingdom != null && fid == c.kingdom.id)) return null;
            Kingdom fk = World.world.kingdoms.get(fid);
            return (fk != null && fk.isAlive() && !fk.isRekt() && fk.isCiv()) ? fk : null;
        }

        public static void MarkAsUprisingKingdom(Kingdom k)
        {
            if (k != null && k.data != null) k.data.set(KeyIsUprising, true);
        }

        public static bool IsUprisingKingdom(Kingdom k)
        {
            if (k == null || k.data == null) return false;
            bool flag;
            k.data.get(KeyIsUprising, out flag, false);
            return flag;
        }

        private static readonly List<long> _deadCitiesScratch = new List<long>(16);

        public static void YearlyTick()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            EnsureUnrestLoaded();

            // 1. Prune dead cities from CityUnrestMap
            if (CityUnrestMap.Count > 0 && World.world.cities != null)
            {
                _deadCitiesScratch.Clear();
                foreach (KeyValuePair<long, int> kv in CityUnrestMap)
                {
                    City cc = World.world.cities.get(kv.Key);
                    if (cc == null || !cc.isAlive())
                    {
                        _deadCitiesScratch.Add(kv.Key);
                    }
                }
                for (int i = 0; i < _deadCitiesScratch.Count; i++) CityUnrestMap.Remove(_deadCitiesScratch[i]);
            }

            // 2. Smoothly evolve per-city 0..100 unrest & evaluate Grand Chaos (天下大乱)
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild || k.cities == null) continue;

                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                int mandate = info != null ? info.Mandate : 65;
                int excess = Math.Max(0, k.countCities() - k.getMaxCities());
                bool harsh = CK3TributarySystem.GetHegemon(k) != null && CK3TributarySystem.GetObligation(k) >= CK3TributarySystem.ObligationHarsh;
                int law = GetPolicingLaw(k);
                int lawSuppress = law == PolicingBaojia ? 16 : (law == PolicingRoyalPatrol ? 10 : 4);
                int decreeSuppress = CK3DecreeSystem.GetUnrestReductionBonus(k) / 2;
                bool atWar = k.hasEnemies();

                // Policing law Mandate effect
                int lawMandateDelta = law == PolicingAutonomous ? 1 : (law == PolicingBaojia ? -2 : 0);
                if (lawMandateDelta != 0 && info != null && k.data != null)
                {
                    int nextM = Mathf.Clamp(info.Mandate + lawMandateDelta, 0, 100);
                    if (nextM != info.Mandate)
                    {
                        info.Mandate = nextM;
                        k.data.set("ck3_mandate", info.Mandate);
                    }
                }

                for (int ci = 0; ci < k.cities.Count; ci++)
                {
                    City c = k.cities[ci];
                    if (c == null || !c.isAlive()) continue;
                    int delta = 0;
                    if (mandate < 55) delta += Math.Min(12, (55 - mandate) / 4);
                    delta += Math.Min(16, excess * 3);
                    if (harsh) delta += 6;
                    // Real Ethnicity, Cultural Sphere, Ethnic Policy, Script, Culture Traditions & Religion Tolerance unrest!
                    delta += CK3WanguoMetaSystem.GetCulturalUnrestDelta(k, c);
                    if (CK3WarSystem.IsCityOccupied(c)) delta += 12;
                    if (GetFormerOwnerKingdom(c) != null) delta += 5;
                    if (!atWar) delta -= 3;
                    if (c.isCapitalCity()) delta -= 6;
                    delta -= lawSuppress;
                    delta -= decreeSuppress;
                    AdjustCityUnrest(c, delta);
                }

                // Grand Chaos check (天下大乱)
                int boiling, total;
                if (IsRealmInGrandChaos(k, out boiling, out total))
                {
                    if (info != null && k.data != null)
                    {
                        int nextM = Mathf.Clamp(info.Mandate - 4, 0, 100);
                        if (nextM != info.Mandate)
                        {
                            info.Mandate = nextM;
                            k.data.set("ck3_mandate", info.Mandate);
                        }
                    }
                    if (k == playerK && TabletopControlUI.Instance != null)
                    {
                        TabletopControlUI.Instance.ShowToast(string.Format(
                            CK3InstitutionSystem.L("🔥 【天下大乱】{0} 境内 {1}/{2} 城动荡沸腾（天命 -4）！请速颁赈灾或加强治安！",
                                "[Grand Chaos] {0}: {1}/{2} cities boiling (-4 Mandate)!"),
                            k.name, boiling, total));
                    }
                }
            }

            if (_resolving || World.world.cities == null) return;
            if (PendingEvent != null && !Locate(PendingEvent, out _, out _)) PendingEvent = null;
            if (PendingEvent != null) return;

            int year = Date.getCurrentYear();
            if (year - _lastEventYear < 4) return;

            // A lord cannot adjudicate another kingdom’s unrest in the single pending slot.
            Kingdom worstK = null;
            City worstC = null;
            int worstScore = 0;

            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (!CK3CourtAuthority.Live(k) || k.countCities() < 2 || (CK3LordPlaySystem.IsActive && k != playerK)) continue;
                int score;
                City c = FindMostRestiveCity(k, out score);
                if (c == null || score < 38) continue;
                if (score > worstScore) { worstScore = score; worstK = k; worstC = c; }
            }

            if (worstK == null || worstC == null) return;
            // Only the chance of discovery gets the player's bonus. Report the actual score.
            float triggerChance = Mathf.Clamp01((worstScore + (worstK == playerK ? 20 : 0) - 30f) / 90f) * 0.45f;
            if (UnityEngine.Random.value > triggerChance) return;

            SpawnEventFor(worstK, worstC, worstScore);
        }

        public static bool TriggerCheckNow(Kingdom preferredK, out string msg)
        {
            if (_resolving || !CK3UrgentDecision.Ready || World.world.cities == null ||
                !CK3CourtAuthority.Live(preferredK) || !CK3CourtAuthority.MayRule(preferredK))
            {
                msg = CK3InstitutionSystem.L("请在可治理的国家查探起义。", "Choose a kingdom you govern.");
                return false;
            }
            if (PendingEvent != null && !Locate(PendingEvent, out _, out _)) PendingEvent = null;
            if (PendingEvent != null)
            {
                Kingdom current = World.world.kingdoms.get(PendingEvent.KingdomId);
                if (current != preferredK && (CK3LordPlaySystem.IsActive || !CK3TributarySystem.IsInRealmOf(current, preferredK)))
                {
                    msg = "【" + current.name + "】尚有起义待决，不能以新案覆盖。";
                    return false;
                }
                OpenEventWindow();
                msg = "正在查看【" + current.name + "】境内的起义事件。";
                return true;
            }

            // Strictly scan domestic cities inside preferredK (and its subordinate vassals if needed)
            Kingdom targetK = preferredK;
            int score;
            int scanned = 0;
            City c = FindMostRestiveCity(preferredK, out score, out scanned);
            if (c == null && !CK3LordPlaySystem.IsActive)
            {
                List<Kingdom> vassals = CK3TributarySystem.GetVassals(preferredK);
                for (int vi = 0; vi < vassals.Count; vi++)
                {
                    Kingdom vk = vassals[vi];
                    if (vk == null || !vk.isAlive() || vk.countCities() < 2) continue;
                    int vSc, vScan;
                    City vc = FindMostRestiveCity(vk, out vSc, out vScan);
                    scanned += vScan;
                    if (vc != null && vSc > score)
                    {
                        score = vSc;
                        c = vc;
                        targetK = vk;
                    }
                }
            }

            if (c == null)
            {
                msg = string.Format("已查探【{0}】境内（{1} 城）：暂无非首都地方城邑酝酿起义。", preferredK.name, Math.Max(preferredK.countCities(), scanned));
                return false;
            }
            if (score < 28)
            {
                msg = string.Format("已查探【{0}】境内 {1} 城：最高动荡「{2}」({3}分)，暂未达起义临界(28分)。", preferredK.name, scanned, c.name, score);
                return false;
            }

            SpawnEventFor(targetK, c, score);
            OpenEventWindow();
            msg = string.Format("🔥 在【{0}】境内「{1}」查获起义密谋（动荡 {2} 分）！", targetK.name, c.name, score);
            return true;
        }

        private static City FindMostRestiveCity(Kingdom k, out int bestScore)
        {
            int unused;
            return FindMostRestiveCity(k, out bestScore, out unused);
        }

        private static City FindMostRestiveCity(Kingdom k, out int bestScore, out int scannedCount)
        {
            bestScore = 0;
            scannedCount = 0;
            City best = null;
            if (k == null || k.cities == null) return null;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int mandate = info != null ? info.Mandate : 65;
            int excess = Math.Max(0, k.countCities() - k.getMaxCities());
            bool harsh = CK3TributarySystem.GetHegemon(k) != null && CK3TributarySystem.GetObligation(k) >= CK3TributarySystem.ObligationHarsh;

            int decreeReduce = CK3DecreeSystem.GetUnrestReductionBonus(k);
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (!Province(k, c) || CK3WarSystem.IsCityOccupied(c)) continue;
                scannedCount++;
                int persisted = GetCityUnrest(c);
                int sc = 12;
                if (mandate < 55) sc += (55 - mandate);
                sc += Math.Min(35, excess * 6);
                if (harsh) sc += 20;
                if (c.getCulture() != null && k.getCulture() != null && c.getCulture() != k.getCulture()) sc += 18;
                if (c.getReligion() != null && k.getReligion() != null && c.getReligion() != k.getReligion()) sc += 14;
                if (c.getPopulationPeople() > 25) sc += 8;
                sc = Math.Max(0, sc - decreeReduce);
                sc = Math.Max(persisted, sc);
                if (sc > bestScore) { bestScore = sc; best = c; }
            }
            return best;
        }

        private static void SpawnEventFor(Kingdom k, City c, int score)
        {
            _lastEventYear = Date.getCurrentYear();
            Kingdom formerOwner = GetFormerOwnerKingdom(c);
            bool isLoyalist = formerOwner != null && score >= 75;
            bool diffCult = c.getCulture() != null && k.getCulture() != null && c.getCulture() != k.getCulture();
            bool overCap = k.countCities() > k.getMaxCities();
            string kind = isLoyalist
                ? (formerOwner.name + "归义军起义")
                : (diffCult ? "文化宗教暴动" : (overCap ? "超额直辖民变" : "农民抗税起义"));
            string leader = (c.leader != null && c.leader.isAlive()) ? c.leader.getName() : (c.name + "民军首领");

            PendingEvent = new CK3UprisingEventData
            {
                Id = _nextId++,
                KingdomId = k.id,
                CityId = c.id,
                KingdomName = k.name,
                CityName = c.name,
                KindTag = kind,
                LeaderName = leader,
                UnrestScore = score,
                SpawnedYear = _lastEventYear,
                TitleZh = string.Format("🔥 {0} · {1}", c.name, kind),
                BodyZh = isLoyalist
                    ? string.Format(
                        "{0} 的遗民追随「{1}」，高举【{2}归义军】大旗（动荡度 {3}）。\n若出兵镇压，叛军将起兵并寻求旧主 {2} 的庇护。",
                        c.name, leader, formerOwner.name, score)
                    : string.Format(
                        "{0} 的百姓与地方豪强在首领「{1}」煽动下聚众抗命，不满动荡度高达 {2}。\n若处理不慎，这股力量将揭竿而起成为敌对起义军！请立刻作出裁决：",
                        c.name, leader, score)
            };

            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
            {
                CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format("起义危机：{0} 爆发「{1}」", c.name, kind));
            }
            else if (TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(string.Format("🔥 起义事件：{0} 的 {1} 酝酿「{2}」，点击左下警示处理！", k.name, c.name, kind));
            }
        }

        private static bool Province(Kingdom realm, City city)
        {
            return city != null && city.data != null && city.isAlive() && !city.isRekt() && city.kingdom == realm &&
                city != realm.capital && !city.isCapitalCity() && World.world.cities.get(city.id) == city;
        }

        private static bool Locate(CK3UprisingEventData ev, out Kingdom realm, out City city)
        {
            realm = World.world.kingdoms.get(ev.KingdomId);
            city = World.world.cities.get(ev.CityId);
            return ReferenceEquals(ev.SourceMap, World.world.map_stats) && CK3CourtAuthority.Live(realm) &&
                realm.countCities() > 1 && Province(realm, city);
        }

        private static bool CanLead(Actor actor, City city)
        {
            return actor != null && actor.data != null && actor.city == city && actor.kingdom == city.kingdom &&
                actor != city.kingdom.king && actor.isAdult() && CK3DynastySystem.TryFindLiveActor(actor.id) == actor;
        }

        private static Actor Founder(City city)
        {
            if (CanLead(city.leader, city)) return city.leader;
            if (city.units != null)
                foreach (Actor person in city.units)
                    if (CanLead(person, city)) return person;
            return null;
        }

        public static bool ResolveChoice(int choiceIndex, out string resultMsg)
        {
            CK3UprisingEventData ev = PendingEvent;
            if (ev == null || _resolving || (uint)choiceIndex > 3 || !CK3UrgentDecision.Ready || World.world.cities == null)
            {
                resultMsg = CK3InstitutionSystem.L("当前没有可执行的起义裁决。", "No uprising decision available.");
                return false;
            }
            if (!Locate(ev, out Kingdom k, out City c))
            {
                PendingEvent = null;
                resultMsg = CK3InstitutionSystem.L("城邑或归属已变，撤销原案，未扣费。", "Province changed. Dismissed without cost.");
                return false;
            }
            if (!CK3CourtAuthority.MayRule(k) || CK3WarSystem.IsCityOccupied(c))
            {
                resultMsg = CK3InstitutionSystem.L("仅可裁决本国未失守城邑的起义。", "Only unoccupied provinces you govern can be judged.");
                return false;
            }

            _resolving = true;
            try
            {
                bool done = Judge(ev, k, c, choiceIndex, out resultMsg);
                // A native split is irreversible even if a later binding or war
                // fails. Never offer a second decision on somebody else's city.
                if (done || c.kingdom != k)
                {
                    PendingEvent = null;
                    CloseEventWindow();
                    CK3TributarySystem.BumpHierarchyVersion();
                    CK3InstitutionSystem.NotifyExternalStateChanged();
                }
                return done;
            }
            finally { _resolving = false; }
        }

        private static bool Judge(CK3UprisingEventData ev, Kingdom k, City c, int choice, out string msg)
        {
            if (choice == 1)
            {
                Actor ruler = CK3CourtAuthority.Ruler(k);
                if (ruler != null && ruler.money >= 35)
                {
                    if (!CK3CourtFunds.Settle(ruler, -35, () => CK3CourtAuthority.MayRule(k) &&
                        PendingEvent == ev && Locate(ev, out _, out _)))
                    {
                        msg = "抚恤金尚未交付，已保留原奏。未支取私库或天命。";
                        return false;
                    }
                    msg = "私库支出 35 金，减税抚恤，平息了" + c.name + "的骚乱。";
                }
                else
                {
                    if (CK3UrgentDecision.Mandate(k) < 6)
                    {
                        msg = "怀柔需私库 35 金或天命 6 点。两者皆不足，未扣费。";
                        return false;
                    }
                    CK3UrgentDecision.AdjustMandate(k, -6);
                    msg = "颁诏赦免赋税，天命 −6，平息了" + c.name + "的骚乱。";
                }
                AdjustCityUnrest(c, -45);
                CK3LordPlaySystem.ApplyVassalActionDelta(0, -10, msg, "Appeased unrest in " + c.name + ".");
                return true;
            }

            Actor founder = Founder(c);
            if (founder == null)
            {
                msg = "城中暂无可领军或受封的成年居民，请另择裁决。";
                return false;
            }
            if (choice == 2)
            {
                if (CK3TributarySystem.GetEffectiveTitleTier(k) <= CK3InstitutionSystem.TierCounty)
                {
                    msg = "本国爵位不足以分封伯爵领。城邑仍属本国，请另择裁决。";
                    return false;
                }
                Kingdom vassal = c.makeOwnKingdom(founder, pRebellion: false, pFellApart: false);
                if (!CK3CourtAuthority.Live(vassal) || vassal == k || c.kingdom != vassal)
                {
                    msg = "未能成立自治领，未改用其他裁决。";
                    return false;
                }
                if (!CK3TributarySystem.BindVassal(k, vassal, CK3TributarySystem.KindGranted, CK3TributarySystem.ObligationLenient))
                {
                    msg = c.name + "已析出独立，但未能缔结封臣契约。";
                    return false;
                }
                msg = c.name + "已获自治，按宽松契约向本国称臣。";
                return true;
            }

            WarTypeAsset warType = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            if (World.world.wars == null || warType == null)
            {
                msg = "战争系统尚未就绪，未动用兵力或威望。";
                return false;
            }
            if (choice == 0) return SpawnRebelArmy(k, c, founder, warType, false, out msg);

            bool paid = CK3LordPlaySystem.IsActive;
            if (paid && !CK3LordPlaySystem.TrySpendPrestige(30))
            {
                msg = "离间首领需要 30 威望。威望不足，起义仍待裁决。";
                return false;
            }
            bool success = true;
            if (!ev.IntrigueFailed && UnityEngine.Random.value < 0.65f)
            {
                int gain = CK3UrgentDecision.AdjustMandate(k, 5);
                AdjustCityUnrest(c, -35);
                msg = "首领「" + ev.LeaderName + "」被收买，" + c.name + "的叛乱不战而散（天命 +" + gain + "）。";
            }
            else
            {
                // A failed native split can be retried, but it cannot reroll the scheme.
                ev.IntrigueFailed = true;
                success = SpawnRebelArmy(k, c, founder, warType, true, out msg);
                if (success) msg = "离间败露！" + msg;
                else if (c.kingdom == k) msg += " 再试离间仍会触发起兵。";
            }
            if (paid)
            {
                if (success) msg += " 威望 −30。";
                else msg += " 已返还 30 威望。";
                CK3LordPlaySystem.ApplyVassalActionDelta(success ? 0 : 30, 0, success ? msg : null, null);
            }
            return success;
        }

        private static bool SpawnRebelArmy(Kingdom liege, City city, Actor founder, WarTypeAsset type, bool extraCity, out string msg)
        {
            Kingdom former = GetFormerOwnerKingdom(city);
            bool loyalist = former != null && former != liege && GetCityUnrest(city) >= 75;
            Kingdom rebel = city.makeOwnKingdom(founder, pRebellion: true, pFellApart: false);
            if (!CK3CourtAuthority.Live(rebel) || rebel == liege || city.kingdom != rebel)
            {
                msg = "起义军未能建国，未能开战。";
                return false;
            }

            // The vanilla rebellion hook labels the defender. In this event the
            // newly founded rebels attack the incumbent, so keep its old flag.
            bool prior = IsUprisingKingdom(liege);
            War war = World.world.wars.newWar(rebel, liege, type);
            if (!prior && IsUprisingKingdom(liege)) liege.data.set(KeyIsUprising, false);
            if (war == null || !war.isAlive() || war.hasEnded() || war.main_attacker != rebel || war.main_defender != liege)
            {
                msg = city.name + "已脱离本国，但未能建立平叛战争。";
                return false;
            }
            CK3TributarySystem.RegisterFeudalWar(war.id, CK3TributarySystem.FeudalWarUprising);
            MarkAsUprisingKingdom(rebel);
            AdjustCityUnrest(city, -60);
            bool returned = loyalist && CK3TributarySystem.BindVassal(former, rebel,
                CK3TributarySystem.KindDeJure, CK3TributarySystem.ObligationLenient);
            rebel.setName(returned ? former.name + "归义军" : city.name + "起义军", pTrack: false);
            msg = city.name + "已举兵" + (returned ? "归附" + former.name : "反叛") + "，平叛战争已开始。";
            if (extraCity && liege.cities != null && liege.countCities() >= 2)
            {
                City bonus = null;
                float bestD2 = float.MaxValue;
                for (int i = 0; i < liege.cities.Count; i++)
                {
                    City other = liege.cities[i];
                    if (!Province(liege, other) || CK3WarSystem.IsCityOccupied(other)) continue;
                    float d2 = (other.city_center - city.city_center).sqrMagnitude;
                    if (d2 < bestD2) { bestD2 = d2; bonus = other; }
                }
                if (bonus != null)
                {
                    bonus.joinAnotherKingdom(rebel, pCaptured: false, pRebellion: true);
                    if (bonus.kingdom == rebel) msg += bonus.name + "响应起义。";
                }
            }
            return true;
        }

        // =====================================================================
        // Route old uprising shortcuts to the urgent court decisions.
        // =====================================================================
        public static void OpenEventWindow()
        {
            if (PendingEvent == null) return;
            Kingdom k = (World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(PendingEvent.KingdomId)
                : null;
            if (k != null && k.isAlive()) CK3CourtWindow.Open(k);
        }

        public static void CloseEventWindow()
        {
            CK3InternalAffairsNativeWindow.Close();
        }
    }

    /// <summary>Zero-GC crimson pennant alert badges for pending uprisings and ultimatums.</summary>
    public class CK3UprisingAlertUI : MonoBehaviour
    {
        private void OnGUI()
        {
            if (!TabletopConfig.Enabled || CK3NativeEngine.IsActive || SmoothLoader.isLoading()) return;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen || CK3GodPowers.Editing ||
                CK3MapReplaySystem.IsReplaying) return;

            float y = 118f;
            CK3UprisingEventData ev = CK3UprisingEventSystem.PendingEvent;
            bool shownAtCourt = ev != null && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                CK3LordPlaySystem.GetPlayerKingdom()?.id == ev.KingdomId;
            if (ev != null && !shownAtCourt && !CK3UprisingEventSystem.IsWindowOpen)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("◆ {0}：{1}（点击处理）", ev.KingdomName, ev.KindTag), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3UprisingEventSystem.OpenEventWindow();
                }
                y += 34f;
            }

            WarUltimatum ult = CK3WarSystem.PendingPlayerUltimatum;
            if (ult != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("◆ {0} 下达战书（入宫裁决）", ult.SenderName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3CourtWindow.OpenById(ult.TargetId);
                }
                y += 34f;
            }

            PendingFactionUltimatum fUlt = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (fUlt != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("⚑ {0} 派系通牒（入宫裁决）", fUlt.FactionName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3CourtWindow.OpenById(fUlt.LiegeId);
                }
                y += 34f;
            }

            EmperorHostageChoice hCh = CK3CourtDramaSystem.PendingPlayerHostageChoice;
            if (hCh != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("👑 奉迎天子·{0}（入宫裁决）", hCh.PuppetEmperorName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3CourtWindow.OpenById(hCh.HolderKingdomId);
                }
                y += 34f;
            }

            CourtCrisisEvent cEv = CK3CourtDramaSystem.PendingPlayerCourtCrisis;
            if (cEv != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("⚠ 权臣「{0}」谋变（入宫裁决）", cEv.PlotterName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3CourtWindow.OpenById(cEv.KingdomId);
                }
                y += 34f;
            }

            DiplomaticCrisisEvent crisis = CK3GrandStrategyExtras.ActiveCrisis;
            if (crisis != null && !CK3GrandStrategyNativeWindow.IsOpen)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("🌍 外交危机：{0} vs {1}", crisis.AggressorName, crisis.DefenderName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3GrandStrategyNativeWindow.Open(null, CK3GrandStrategyNativeWindow.TabCrisis);
                }
            }
        }
    }
}
