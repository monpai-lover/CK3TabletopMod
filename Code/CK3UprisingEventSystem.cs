using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    public sealed class CK3UprisingEventData
    {
        public int Id;
        public long KingdomId;
        public long CityId;
        public string KingdomName;
        public string CityName;
        public string TitleZh;
        public string BodyZh;
        public string KindTag;
        public string LeaderName;
        public int UnrestScore;
        public int SpawnedYear;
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

        public static bool IsWindowOpen
        {
            get { return CK3InternalAffairsNativeWindow.IsOpen; }
        }

        public static void OnWorldCleared()
        {
            PendingEvent = null;
            CityUnrestMap.Clear();
            _unrestLoaded = false;
            _lastEventYear = -10;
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

            if (PendingEvent != null) return; // Keep 1 crisp active event at a time!

            int year = Date.getCurrentYear();
            if (year - _lastEventYear < 4) return;

            // Prioritize player's kingdom if in Lord Mode, otherwise pick highest-unrest kingdom
            Kingdom worstK = null;
            City worstC = null;
            int worstScore = 0;

            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild || k.countCities() < 2) continue;
                int score;
                City c = FindMostRestiveCity(k, out score);
                if (c == null || score < 38) continue;
                if (k == playerK) score += 20;
                if (score > worstScore) { worstScore = score; worstK = k; worstC = c; }
            }

            if (worstK == null || worstC == null) return;
            float triggerChance = Mathf.Clamp01((worstScore - 30f) / 90f) * 0.45f;
            if (UnityEngine.Random.value > triggerChance) return;

            SpawnEventFor(worstK, worstC, worstScore);
        }

        public static bool TriggerCheckNow(Kingdom preferredK, out string msg)
        {
            msg = string.Empty;
            if (preferredK == null || !preferredK.isAlive())
            {
                msg = CK3InstitutionSystem.L("未指定有效的查探国家。", "No valid kingdom specified.");
                return false;
            }
            // Only reuse PendingEvent if it belongs to THIS exact realm (or its vassal)!
            if (PendingEvent != null &&
                (PendingEvent.KingdomId == preferredK.id ||
                 CK3TributarySystem.IsInRealmOf(World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(PendingEvent.KingdomId) : null, preferredK)))
            {
                OpenEventWindow();
                msg = string.Format("🔥 正在查看【{0}】境内待处理的起义事件！", PendingEvent.KingdomName);
                return true;
            }

            // Strictly scan domestic cities inside preferredK (and its subordinate vassals if needed)
            Kingdom targetK = preferredK;
            int score;
            int scanned = 0;
            City c = FindMostRestiveCity(preferredK, out score, out scanned);
            if (c == null)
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

            SpawnEventFor(targetK, c, Math.Max(42, score));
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
                if (c == null || !c.isAlive() || c == k.capital || c.isCapitalCity()) continue;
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
                        "沦陷旧土 {0} 的遗民在首领「{1}」号召下高举【{2}归义军】大旗，遥奉旧主 {2}（动荡度 {3}）！\n若强行镇压，将立即起兵并向旧主称臣回归！请立刻作出裁决：",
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

        // Choice 0: 铁血镇压 (Spawns real hostile uprising rebel army!)
        // Choice 1: 怀柔减税 (Pay 35g or -6 Mandate)
        // Choice 2: 准许自治分封 (Spin off city as loyal vassal!)
        // Choice 3: 暗杀/收买首领 (65% calm / 35% double-city uprising!)
        public static bool ResolveChoice(int choiceIndex, out string resultMsg)
        {
            resultMsg = string.Empty;
            CK3UprisingEventData ev = PendingEvent;
            if (ev == null) return false;
            PendingEvent = null;

            Kingdom k = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(ev.KingdomId) : null;
            City c = World.world != null && World.world.cities != null ? World.world.cities.get(ev.CityId) : null;
            if (k == null || !k.isAlive() || c == null || !c.isAlive() || c.kingdom != k)
            {
                CloseEventWindow();
                resultMsg = CK3InstitutionSystem.L("局势已变，本次起义事件自动平息。", "Situation changed; event resolved.");
                return true;
            }

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            Actor ruler = k.hasKing() ? k.king : null;

            switch (choiceIndex)
            {
                case 0: // 铁血镇压 -> real uprising army Kingdom!
                {
                    SpawnRebelArmy(k, c, extraCity: false);
                    resultMsg = string.Format("⚔ {0} 揭竿而起！已标定为红色【起义军】，平叛胜利可获天命 +12！", c.name);
                    break;
                }
                case 1: // 怀柔减税
                {
                    if (ruler != null && ruler.data.money >= 35)
                    {
                        ruler.data.money -= 35;
                        resultMsg = string.Format("💰 赐银 35 金减税抚恤，{0} 的起义危机和平化解！", c.name);
                    }
                    else
                    {
                        if (info != null)
                        {
                            info.Mandate = Math.Max(0, info.Mandate - 6);
                            if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                        }
                        resultMsg = string.Format("📜 颁诏赦免赋税（天命 -6），平息了 {0} 的骚乱。", c.name);
                    }
                    AdjustCityUnrest(c, -45);
                    CK3LordPlaySystem.ApplyVassalActionDelta(0, -10,
                        "怀柔安抚了 " + c.name + " 的起义动荡。", "Appeased unrest in " + c.name + ".");
                    break;
                }
                case 2: // 准许自治分封
                {
                    Actor founder = (c.leader != null && c.leader.isAlive()) ? c.leader : null;
                    if (founder == null && c.units != null)
                    {
                        foreach (Actor u in c.units) { if (u != null && u.isAlive() && u.isAdult()) { founder = u; break; } }
                    }
                    if (founder != null)
                    {
                        Kingdom vas = c.makeOwnKingdom(founder, pRebellion: false, pFellApart: false);
                        if (vas != null && vas.isAlive())
                        {
                            CK3TributarySystem.BindVassal(k, vas, CK3TributarySystem.KindGranted, CK3TributarySystem.ObligationLenient);
                            resultMsg = string.Format("🏛 准许 {0} 自治，和平析出为宽松契约的效忠封臣！", c.name);
                            break;
                        }
                    }
                    resultMsg = "分封失败，改以怀柔处理";
                    break;
                }
                case 3: // 暗杀/收买首领
                {
                    bool isPlayer = CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k;
                    if (isPlayer) CK3LordPlaySystem.TrySpendPrestige(30);
                    if (UnityEngine.Random.value < 0.65f)
                    {
                        if (info != null)
                        {
                            info.Mandate = Math.Min(100, info.Mandate + 5);
                            if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                        }
                        AdjustCityUnrest(c, -35);
                        resultMsg = string.Format("🗡 首领「{0}」被收买瓦解，{1} 叛乱不战而散（天命 +5）！", ev.LeaderName, c.name);
                    }
                    else
                    {
                        SpawnRebelArmy(k, c, extraCity: true);
                        resultMsg = string.Format("⚠ 密谋败露！{0} 联络周边城邑扩大起义！", c.name);
                    }
                    break;
                }
            }

            CloseEventWindow();
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(resultMsg))
                TabletopControlUI.Instance.ShowToast(resultMsg);
            return true;
        }

        private static void SpawnRebelArmy(Kingdom liege, City primaryCity, bool extraCity)
        {
            Actor founder = (primaryCity.leader != null && primaryCity.leader.isAlive()) ? primaryCity.leader : null;
            if (founder == null && primaryCity.units != null)
            {
                foreach (Actor u in primaryCity.units) { if (u != null && u.isAlive() && u.isAdult()) { founder = u; break; } }
            }
            if (founder == null) return;

            Kingdom formerOwner = GetFormerOwnerKingdom(primaryCity);
            bool isLoyalist = formerOwner != null && formerOwner != liege && GetCityUnrest(primaryCity) >= 75;

            Kingdom rebel = primaryCity.makeOwnKingdom(founder, pRebellion: true, pFellApart: false);
            if (rebel == null || !rebel.isAlive()) return;
            MarkAsUprisingKingdom(rebel);
            AdjustCityUnrest(primaryCity, -60);

            if (isLoyalist)
            {
                rebel.setName(formerOwner.name + "归义军", pTrack: false);
                CK3TributarySystem.BindVassal(formerOwner, rebel, CK3TributarySystem.KindDeJure, CK3TributarySystem.ObligationLenient);
                if (TabletopControlUI.Instance != null)
                {
                    TabletopControlUI.Instance.ShowToast(string.Format(
                        CK3InstitutionSystem.L("🏴 故土归义军：{0} 高举「{1}归义军」大旗起兵，遥奉旧主 {1}！",
                            "Loyalist Rising: {0} rose as {1} Loyalists!"),
                        primaryCity.name, formerOwner.name));
                }
            }
            else
            {
                rebel.setName(primaryCity.name + "起义军", pTrack: false);
            }

            if (extraCity && liege.cities != null && liege.countCities() >= 2)
            {
                City bonus = null;
                float bestD2 = float.MaxValue;
                for (int i = 0; i < liege.cities.Count; i++)
                {
                    City oc = liege.cities[i];
                    if (oc == null || !oc.isAlive() || oc == liege.capital || oc.isCapitalCity()) continue;
                    float d2 = (oc.city_center - primaryCity.city_center).sqrMagnitude;
                    if (d2 < bestD2) { bestD2 = d2; bonus = oc; }
                }
                if (bonus != null) bonus.joinAnotherKingdom(rebel, pCaptured: false, pRebellion: true);
            }

            WarTypeAsset wt = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            if (World.world != null && World.world.wars != null && wt != null)
            {
                War w = World.world.wars.newWar(rebel, liege, wt);
                if (w != null) CK3TributarySystem.RegisterFeudalWar(w.id, CK3TributarySystem.FeudalWarUprising);
            }
        }

        // =====================================================================
        // Native WorldBox Stone-Framed Event ScrollWindow ("ck3_uprising_event")
        // =====================================================================
        public static void OpenEventWindow()
        {
            if (PendingEvent == null) return;
            Kingdom k = (World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(PendingEvent.KingdomId)
                : null;
            if (k != null && k.isAlive()) CK3InternalAffairsNativeWindow.Open(k);
        }

        public static void CloseEventWindow()
        {
            CK3InternalAffairsNativeWindow.Close();
        }
    }

    /// <summary>Zero-GC crimson pennant alert badges for pending uprisings and ultimatums.</summary>
    public class CK3UprisingAlertUI : MonoBehaviour
    {
        private void Awake() { useGUILayout = false; }

        private void OnGUI()
        {
            if (!TabletopConfig.Enabled || CK3NativeEngine.IsActive || SmoothLoader.isLoading()) return;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return;

            float y = 118f;
            CK3UprisingEventData ev = CK3UprisingEventSystem.PendingEvent;
            if (ev != null && !CK3UprisingEventSystem.IsWindowOpen)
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
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("◆ {0} 下达战书（按 F5 决断）", ult.SenderName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3LordPlaySystem.ToggleLordMode();
                }
                y += 34f;
            }

            PendingFactionUltimatum fUlt = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (fUlt != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("⚑ {0} 派系通牒（按 F5 决断）", fUlt.FactionName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3LordPlaySystem.ToggleLordMode();
                }
                y += 34f;
            }

            EmperorHostageChoice hCh = CK3CourtDramaSystem.PendingPlayerHostageChoice;
            if (hCh != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("👑 奉迎天子·{0}（按 F5 决断）", hCh.PuppetEmperorName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3LordPlaySystem.ToggleLordMode();
                }
                y += 34f;
            }

            CourtCrisisEvent cEv = CK3CourtDramaSystem.PendingPlayerCourtCrisis;
            if (cEv != null && !CK3LordPlaySystem.IsActive)
            {
                Rect r = new Rect(14f, y, 248f, 30f);
                CK3WanguoTheme.DrawPennantBadge(r, string.Format("⚠ 权臣「{0}」谋变（按 F5 决断）", cEv.PlotterName), 0);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    CK3LordPlaySystem.ToggleLordMode();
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
