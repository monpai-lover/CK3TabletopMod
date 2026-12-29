using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class DiplomaticCrisisEvent
    {
        public long Id;
        public long AggressorId;
        public string AggressorName;
        public long DefenderId;
        public string DefenderName;
        public long FlashpointCityId;
        public string FlashpointCityName;
        public int StartYear;
        public int DeadlineYear;
        public int Escalation; // 0..100
        public List<long> AggressorBackers = new List<long>();
        public List<long> DefenderBackers = new List<long>();
        public string SummaryZh;
    }

    public sealed class AllianceBlocRecord
    {
        public long Id;
        public string Name;
        public long LeaderKingdomId;
        public string LeaderName;
        public List<long> MemberIds = new List<long>();
        public int FoundedYear;
        public int Cohesion; // 0..100
    }

    public sealed class WonderControlInfo
    {
        public int ProtoIndex;
        public string NameZh;
        public string EffectZh;
        public float WorldX;
        public float WorldY;
        public long ControllerKingdomId; // <=0 表示荒野无主
        public string ControllerName;
        public string CityName;
    }

    public sealed class SilkRoadNode
    {
        public int Index;
        public string NameZh;
        public long CityId;
        public string CityName;
        public long ControllerKingdomId;
        public string ControllerName;
        public int Prosperity; // 0..100
        public int GoldPerYear;
        public float WorldX;
        public float WorldY;
        public bool Disrupted;
    }

    public sealed class HostageExchangeRecord
    {
        public long Id;
        public long HostKingdomId;
        public string HostKingdomName;
        public long SenderKingdomId;
        public string SenderKingdomName;
        public string HostageName;
        public int StartYear;
    }

    /// <summary>
    /// T4 Grand Strategy Endgame Systems:
    /// 1. International Diplomatic Crises (外交危机 · ck3_diplo_crisis)
    /// 2. Named Alliance Blocs, Peaceful Confederation &amp; Great Power Partition (联盟集团/联统/瓜分 · ck3_alliance_blocs)
    /// 3. 8 World Wonders Real Gameplay Bonuses (8 大奇观实效绑定)
    /// 4. Eurasia Silk Road Trade Nodes (欧亚丝路商道 · ck3_silk_road)
    /// 5. Royal Hostage Exchange &amp; Study Abroad (王室质子交换 · ck3_hostages)
    /// 6. O(1) Succession Partition Preview &amp; Silk Road/Wonder Custom MapMode Zone Resolvers!
    /// </summary>
    public static class CK3GrandStrategyExtras
    {
        private const string KeyDiploCrisis = "ck3_diplo_crisis";
        private const string KeyAllianceBlocs = "ck3_alliance_blocs";
        private const string KeySilkRoad = "ck3_silk_road";
        private const string KeyHostages = "ck3_hostages";

        public static DiplomaticCrisisEvent ActiveCrisis { get; private set; }

        private static readonly List<AllianceBlocRecord> Blocs = new List<AllianceBlocRecord>(12);
        private static readonly List<SilkRoadNode> SilkNodes = new List<SilkRoadNode>(8);
        private static readonly List<HostageExchangeRecord> Hostages = new List<HostageExchangeRecord>(16);

        // O(1) Caches for hot zone resolvers & Kingdom.getMaxCities()
        private static readonly Dictionary<long, int> WonderCityCapBonusByKingdom = new Dictionary<long, int>(16);
        private static readonly Dictionary<long, string> WonderNameByCityId = new Dictionary<long, string>(16);
        private static readonly Dictionary<long, SilkRoadNode> SilkNodeByCityId = new Dictionary<long, SilkRoadNode>(16);
        private static readonly List<WonderControlInfo> CachedWonders = new List<WonderControlInfo>(8);

        private static long _nextCrisisId = 1L;
        private static long _nextBlocId = 1L;
        private static long _nextHostageId = 1L;
        private static int _lastCrisisEndYear = -20;
        private static int _lastCacheBuildYear = -999;
        private static bool _loaded;

        private static readonly string[] WonderNamesZh =
        {
            "万里长城", "大明宫", "吴哥窟", "圣索菲亚大教堂",
            "罗马斗兽场", "吉萨金字塔", "巴黎圣母院", "巨石阵"
        };

        private static readonly string[] WonderEffectsZh =
        {
            "全境动荡 -6/年 · 直辖上限 +1",
            "直辖上限 +2 · 天命 +2/年",
            "天命 +3/年 · 城邑丰产供粮",
            "直辖上限 +1 · 天命 +1/年 · 邻邦好感",
            "威望 +10/年 · 军队士气鼓舞",
            "天命 +3/年 · 岁入 +20 金/年",
            "直辖上限 +1 · 天命 +2/年",
            "岁入 +18 金/年 · 威望 +8/年"
        };

        private static readonly string[] SilkHubLabels =
        {
            "长安驿都", "凉州玉门", "敦煌绿洲", "疏勒商镇",
            "撒马尔罕", "巴格达商港", "君士坦丁堡", "威尼斯大商都"
        };

        private static readonly string[] DefaultBlocNames =
        {
            "华夏盟约", "神圣同盟", "北方同盟", "大公国协约", "诸侯盟会", "丝路共荣盟"
        };

        private static readonly Color32[] PartitionHeirColors =
        {
            new Color32(216, 178, 72, 255),  // Primary Heir: Royal Gold
            new Color32(196, 78, 62, 255),   // Heir 2: Vermilion
            new Color32(218, 146, 56, 255),  // Heir 3: Amber
            new Color32(72, 168, 126, 255),  // Heir 4: Jade
            new Color32(146, 98, 188, 255)   // Heir 5: Violet
        };

        public static void OnWorldCleared()
        {
            ActiveCrisis = null;
            Blocs.Clear();
            SilkNodes.Clear();
            silkMap = null;
            silkStore = null;
            Hostages.Clear();
            WonderCityCapBonusByKingdom.Clear();
            WonderNameByCityId.Clear();
            SilkNodeByCityId.Clear();
            CachedWonders.Clear();
            _nextCrisisId = 1L;
            _nextBlocId = 1L;
            _nextHostageId = 1L;
            _lastCrisisEndYear = -20;
            _lastCacheBuildYear = -999;
            _loaded = false;
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            ActiveCrisis = null;
            Blocs.Clear();
            SilkNodes.Clear();
            Hostages.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            SaveCustomData cd = World.world.map_stats.custom_data;

            // 1. Diplomatic Crisis
            string rawCr;
            cd.get(KeyDiploCrisis, out rawCr, string.Empty);
            if (!string.IsNullOrEmpty(rawCr))
            {
                string[] f = rawCr.Split('|');
                if (f.Length >= 13)
                {
                    long cid, aid, did, fcid;
                    int sy, dy, esc;
                    if (long.TryParse(f[0], out cid) && long.TryParse(f[1], out aid) && long.TryParse(f[3], out did))
                    {
                        long.TryParse(f[5], out fcid);
                        int.TryParse(f[7], out sy);
                        int.TryParse(f[8], out dy);
                        int.TryParse(f[9], out esc);
                        DiplomaticCrisisEvent ev = new DiplomaticCrisisEvent
                        {
                            Id = cid,
                            AggressorId = aid,
                            AggressorName = f[2],
                            DefenderId = did,
                            DefenderName = f[4],
                            FlashpointCityId = fcid,
                            FlashpointCityName = f[6],
                            StartYear = sy,
                            DeadlineYear = dy,
                            Escalation = Mathf.Clamp(esc, 0, 100),
                            SummaryZh = f[12]
                        };
                        ParseLongList(f[10], ev.AggressorBackers);
                        ParseLongList(f[11], ev.DefenderBackers);
                        ActiveCrisis = ev;
                        if (cid >= _nextCrisisId) _nextCrisisId = cid + 1L;
                    }
                }
            }

            // 2. Alliance Blocs
            string rawBl;
            cd.get(KeyAllianceBlocs, out rawBl, string.Empty);
            if (!string.IsNullOrEmpty(rawBl))
            {
                string[] parts = rawBl.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 7) continue;
                    long bid, lid;
                    int fy, coh;
                    if (!long.TryParse(f[0], out bid) || !long.TryParse(f[2], out lid)) continue;
                    int.TryParse(f[5], out fy);
                    int.TryParse(f[6], out coh);
                    AllianceBlocRecord b = new AllianceBlocRecord
                    {
                        Id = bid,
                        Name = f[1],
                        LeaderKingdomId = lid,
                        LeaderName = f[3],
                        FoundedYear = fy,
                        Cohesion = Mathf.Clamp(coh, 0, 100)
                    };
                    ParseLongList(f[4], b.MemberIds);
                    Blocs.Add(b);
                    if (bid >= _nextBlocId) _nextBlocId = bid + 1L;
                }
            }

            // 3. Silk Road Nodes
            BindSilkRoad(World.world.map_stats);

            // 4. Hostages
            string rawHo;
            cd.get(KeyHostages, out rawHo, string.Empty);
            if (!string.IsNullOrEmpty(rawHo))
            {
                string[] parts = rawHo.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 7) continue;
                    long hid, hostK, sendK;
                    int sy;
                    if (!long.TryParse(f[0], out hid) || !long.TryParse(f[1], out hostK) || !long.TryParse(f[3], out sendK)) continue;
                    int.TryParse(f[6], out sy);
                    Hostages.Add(new HostageExchangeRecord
                    {
                        Id = hid,
                        HostKingdomId = hostK,
                        HostKingdomName = f[2],
                        SenderKingdomId = sendK,
                        SenderKingdomName = f[4],
                        HostageName = f[5],
                        StartYear = sy
                    });
                    if (hid >= _nextHostageId) _nextHostageId = hid + 1L;
                }
            }

            RefreshWonderAndSilkCaches();
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            SaveCustomData cd = World.world.map_stats.custom_data;

            // 1. Diplomatic Crisis
            if (ActiveCrisis == null) cd.set(KeyDiploCrisis, string.Empty);
            else
            {
                DiplomaticCrisisEvent e = ActiveCrisis;
                cd.set(KeyDiploCrisis, string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}",
                    e.Id, e.AggressorId, San(e.AggressorName), e.DefenderId, San(e.DefenderName),
                    e.FlashpointCityId, San(e.FlashpointCityName), e.StartYear, e.DeadlineYear, e.Escalation,
                    JoinLongList(e.AggressorBackers), JoinLongList(e.DefenderBackers), San(e.SummaryZh)));
            }

            // 2. Alliance Blocs
            if (Blocs.Count == 0) cd.set(KeyAllianceBlocs, string.Empty);
            else
            {
                StringBuilder bb = new StringBuilder(256);
                for (int i = 0; i < Blocs.Count; i++)
                {
                    AllianceBlocRecord b = Blocs[i];
                    if (b == null) continue;
                    if (bb.Length > 0) bb.Append(';');
                    bb.Append(b.Id).Append('|')
                      .Append(San(b.Name)).Append('|')
                      .Append(b.LeaderKingdomId).Append('|')
                      .Append(San(b.LeaderName)).Append('|')
                      .Append(JoinLongList(b.MemberIds)).Append('|')
                      .Append(b.FoundedYear).Append('|')
                      .Append(b.Cohesion);
                }
                cd.set(KeyAllianceBlocs, bb.ToString());
            }

            // 3. Silk Road
            SaveSilkRoad(World.world.map_stats);

            // 4. Hostages
            if (Hostages.Count == 0) cd.set(KeyHostages, string.Empty);
            else
            {
                StringBuilder hb = new StringBuilder(192);
                for (int i = 0; i < Hostages.Count; i++)
                {
                    HostageExchangeRecord h = Hostages[i];
                    if (h == null) continue;
                    if (hb.Length > 0) hb.Append(';');
                    hb.Append(h.Id).Append('|')
                      .Append(h.HostKingdomId).Append('|')
                      .Append(San(h.HostKingdomName)).Append('|')
                      .Append(h.SenderKingdomId).Append('|')
                      .Append(San(h.SenderKingdomName)).Append('|')
                      .Append(San(h.HostageName)).Append('|')
                      .Append(h.StartYear);
                }
                cd.set(KeyHostages, hb.ToString());
            }
        }

        // =====================================================================
        // 1. International Diplomatic Crises (外交危机)
        // =====================================================================

        public static bool TryTriggerDiplomaticCrisis(Kingdom initiator, Kingdom target, out string msg)
        {
            msg = string.Empty;
            if (initiator == null || target == null || initiator == target || !initiator.isAlive() || !target.isAlive())
            {
                msg = CK3InstitutionSystem.L("外交危机对象无效。", "Invalid crisis target.");
                return false;
            }
            if (initiator.isEnemy(target))
            {
                msg = CK3InstitutionSystem.L("双方已在交战中，无需挑起外交危机。", "Already at war.");
                return false;
            }
            EnsureLoaded();
            if (ActiveCrisis != null)
            {
                msg = CK3InstitutionSystem.L("当前天下已有未决的外交危机，请先处置或表态。", "A diplomatic crisis is already active.");
                return false;
            }

            City flash = PickFlashpointCity(initiator, target);
            int curYear = Date.getCurrentYear();
            DiplomaticCrisisEvent ev = new DiplomaticCrisisEvent
            {
                Id = _nextCrisisId++,
                AggressorId = initiator.id,
                AggressorName = initiator.name ?? "攻方",
                DefenderId = target.id,
                DefenderName = target.name ?? "守方",
                FlashpointCityId = flash != null ? flash.id : -1L,
                FlashpointCityName = flash != null ? flash.name : (target.name + "边疆"),
                StartYear = curYear,
                DeadlineYear = curYear + 2,
                Escalation = 40
            };
            ev.AggressorBackers.Add(initiator.id);
            ev.DefenderBackers.Add(target.id);
            ev.SummaryZh = string.Format(
                "围绕「{0}」归属，{1} 与 {2} 爆发重大外交危机！列强正陆续站队，将于第 {3} 年见分晓。",
                ev.FlashpointCityName, ev.AggressorName, ev.DefenderName, ev.DeadlineYear);

            ActiveCrisis = ev;
            AutoAlignGreatPowersInCrisis(ev);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            if (playerK != null && (playerK == initiator || playerK == target || playerK.countCities() >= 3))
            {
                CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format("【外交危机】{0} vs {1} 争夺「{2}」！", ev.AggressorName, ev.DefenderName, ev.FlashpointCityName));
            }
            msg = string.Format(CK3InstitutionSystem.L("🔥 外交危机爆发：{0} 与 {1} 围绕「{2}」剑拔弩张！", "Diplomatic Crisis sparked: {0} vs {1} over {2}!"),
                ev.AggressorName, ev.DefenderName, ev.FlashpointCityName);
            return true;
        }

        /// <summary>side: 1 = Support Aggressor, -1 = Support Defender, 0 = Neutral.</summary>
        public static bool TryTakeSideInCrisis(Kingdom k, int side, out string msg)
        {
            msg = string.Empty;
            EnsureLoaded();
            if (ActiveCrisis == null) { msg = CK3InstitutionSystem.L("当前无生效中的外交危机。", "No active diplomatic crisis."); return false; }
            if (k == null || !k.isAlive()) { msg = CK3InstitutionSystem.L("国家无效。", "Invalid kingdom."); return false; }
            if (k.id == ActiveCrisis.AggressorId || k.id == ActiveCrisis.DefenderId)
            {
                msg = CK3InstitutionSystem.L("当事双方不可变更阵营，可选择强硬开战或和平折中。", "Primary parties cannot switch sides.");
                return false;
            }

            ActiveCrisis.AggressorBackers.Remove(k.id);
            ActiveCrisis.DefenderBackers.Remove(k.id);
            if (side > 0)
            {
                ActiveCrisis.AggressorBackers.Add(k.id);
                ActiveCrisis.Escalation = Math.Min(100, ActiveCrisis.Escalation + 12);
                msg = string.Format(CK3InstitutionSystem.L("⚔ {0} 公开站队支持【{1}】阵营！", "{0} backed {1}!"), k.name, ActiveCrisis.AggressorName);
            }
            else if (side < 0)
            {
                ActiveCrisis.DefenderBackers.Add(k.id);
                ActiveCrisis.Escalation = Math.Min(100, ActiveCrisis.Escalation + 12);
                msg = string.Format(CK3InstitutionSystem.L("🛡 {0} 公开站队支持【{1}】阵营！", "{0} backed {1}!"), k.name, ActiveCrisis.DefenderName);
            }
            else
            {
                msg = string.Format(CK3InstitutionSystem.L("🕊 {0} 宣布在本次危机中保持中立。", "{0} declared neutrality in the crisis."), k.name);
            }
            FlushToMapStats();
            return true;
        }

        public static bool TryResolveCrisisNow(Kingdom actor, bool forceWar, out string msg)
        {
            msg = string.Empty;
            EnsureLoaded();
            DiplomaticCrisisEvent ev = ActiveCrisis;
            if (ev == null) { msg = CK3InstitutionSystem.L("当前无生效中的外交危机。", "No active crisis."); return false; }
            if (World.world == null || World.world.kingdoms == null) { ActiveCrisis = null; return false; }

            Kingdom agg = World.world.kingdoms.get(ev.AggressorId);
            Kingdom def = World.world.kingdoms.get(ev.DefenderId);
            ActiveCrisis = null;
            _lastCrisisEndYear = Date.getCurrentYear();

            if (agg == null || !agg.isAlive() || def == null || !def.isAlive())
            {
                FlushToMapStats();
                msg = CK3InstitutionSystem.L("当事国已变，危机自行平息。", "Crisis dissolved.");
                return true;
            }

            if (forceWar)
            {
                // Check hostage breach penalty (-15 Mandate if breaking royal hostage bond!)
                if (HasHostageBetween(agg, def))
                {
                    AdjustMandate(agg, -15);
                }

                WarTypeAsset wt = WarTypeLibrary.normal ?? WarTypeLibrary.spite;
                War w = World.world.diplomacy != null ? World.world.diplomacy.startWar(agg, def, wt) : World.world.wars.newWar(agg, def, wt);
                if (w != null)
                {
                    for (int i = 0; i < ev.AggressorBackers.Count; i++)
                    {
                        Kingdom bk = World.world.kingdoms.get(ev.AggressorBackers[i]);
                        if (bk != null && bk.isAlive() && !w.isAttacker(bk) && !w.isDefender(bk)) w.joinAttackers(bk);
                    }
                    for (int i = 0; i < ev.DefenderBackers.Count; i++)
                    {
                        Kingdom bk = World.world.kingdoms.get(ev.DefenderBackers[i]);
                        if (bk != null && bk.isAlive() && !w.isAttacker(bk) && !w.isDefender(bk)) w.joinDefenders(bk);
                    }
                }
                string hist = string.Format("外交危机彻底破裂！{0}（{1}国联军）与 {2}（{3}国联军）围绕「{4}」爆发全面大战！",
                    agg.name, ev.AggressorBackers.Count, def.name, ev.DefenderBackers.Count, ev.FlashpointCityName);
                CK3KingdomArchive.RecordMilestone(agg.id, "危机大战", hist, def.id, def.name);
                CK3KingdomArchive.RecordMilestone(def.id, "危机大战", hist, agg.id, agg.name);
                msg = "⚔ " + hist;
            }
            else
            {
                // Diplomatic compromise: stronger bloc wins concessions (city if overwhelming, else 30g + peace)
                int aggPow = CalcBlocSidePower(ev.AggressorBackers);
                int defPow = CalcBlocSidePower(ev.DefenderBackers);
                string outcome;
                if (aggPow >= defPow * 1.45f && ev.FlashpointCityId > 0L && World.world.cities != null)
                {
                    City c = World.world.cities.get(ev.FlashpointCityId);
                    if (c != null && c.isAlive() && c.kingdom == def && def.countCities() > 1)
                    {
                        if (c.data != null) c.data.set(CK3UprisingEventSystem.KeyFormerKingdomId, def.id.ToString());
                        c.joinAnotherKingdom(agg, pCaptured: false, pRebellion: false);
                        outcome = string.Format("和平折中：{0} 迫于列强压力割让「{1}」予 {2}，避免大战。", def.name, c.name, agg.name);
                    }
                    else
                    {
                        TransferGold(def, agg, 30);
                        outcome = string.Format("和平折中：{0} 赔付 30 金予 {1}，危机化干戈为玉帛。", def.name, agg.name);
                    }
                }
                else
                {
                    CK3PersonalDiplomacySystem.AddDirectOpinionBonus(agg, def, 12);
                    AdjustMandate(def, 4);
                    outcome = string.Format("和平折中：{0} 与 {1} 经列强调停达成谅解，维持「{2}」现状。", agg.name, def.name, ev.FlashpointCityName);
                }
                CK3KingdomArchive.RecordMilestone(agg.id, "危机和解", outcome, def.id, def.name);
                CK3KingdomArchive.RecordMilestone(def.id, "危机和解", outcome, agg.id, agg.name);
                msg = "🕊 " + outcome;
            }

            FlushToMapStats();
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
            return true;
        }

        private static void AutoAlignGreatPowersInCrisis(DiplomaticCrisisEvent ev)
        {
            if (ev == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            Kingdom agg = World.world.kingdoms.get(ev.AggressorId);
            Kingdom def = World.world.kingdoms.get(ev.DefenderId);
            if (agg == null || def == null) return;
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            // Bloc members auto-rally first!
            AllianceBlocRecord aggBloc = GetBlocOf(agg);
            AllianceBlocRecord defBloc = GetBlocOf(def);

            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                if (k.id == ev.AggressorId || k.id == ev.DefenderId || k == playerK) continue;

                if (aggBloc != null && aggBloc.MemberIds.Contains(k.id))
                {
                    if (!ev.AggressorBackers.Contains(k.id)) ev.AggressorBackers.Add(k.id);
                    continue;
                }
                if (defBloc != null && defBloc.MemberIds.Contains(k.id))
                {
                    if (!ev.DefenderBackers.Contains(k.id)) ev.DefenderBackers.Add(k.id);
                    continue;
                }

                if (k.countCities() < 2) continue;
                string l1, r1, l2, r2;
                int pAgg = CK3PersonalDiplomacySystem.EvaluatePosture(k, agg, out l1, out r1);
                int pDef = CK3PersonalDiplomacySystem.EvaluatePosture(k, def, out l2, out r2);

                if ((pAgg == CK3PersonalDiplomacySystem.PostureFriendly || pAgg == CK3PersonalDiplomacySystem.PostureDependent) &&
                    pDef != CK3PersonalDiplomacySystem.PostureFriendly)
                {
                    if (!ev.AggressorBackers.Contains(k.id)) ev.AggressorBackers.Add(k.id);
                }
                else if ((pDef == CK3PersonalDiplomacySystem.PostureFriendly || pDef == CK3PersonalDiplomacySystem.PostureDependent ||
                          pAgg == CK3PersonalDiplomacySystem.PostureHostile || pAgg == CK3PersonalDiplomacySystem.PostureWary) &&
                         pDef != CK3PersonalDiplomacySystem.PostureHostile)
                {
                    if (!ev.DefenderBackers.Contains(k.id)) ev.DefenderBackers.Add(k.id);
                }
            }
        }

        private static City PickFlashpointCity(Kingdom agg, Kingdom def)
        {
            if (def == null || def.cities == null || def.cities.Count == 0) return null;
            City best = null;
            int bestCost = int.MaxValue;
            for (int i = 0; i < def.cities.Count; i++)
            {
                City c = def.cities[i];
                if (c == null || !c.isAlive()) continue;
                string rsn;
                int cost = CK3WarSystem.EvaluateCityPeaceCost(agg, c, null, out rsn);
                if (c.isCapitalCity() && def.cities.Count > 1) cost += 25;
                if (cost < bestCost) { bestCost = cost; best = c; }
            }
            return best ?? def.capital;
        }

        private static int CalcBlocSidePower(List<long> ids)
        {
            int total = 0;
            if (ids == null || World.world == null || World.world.kingdoms == null) return 0;
            for (int i = 0; i < ids.Count; i++)
            {
                Kingdom k = World.world.kingdoms.get(ids[i]);
                if (k != null && k.isAlive()) total += k.countTotalWarriors() + k.countCities() * 10;
            }
            return Math.Max(1, total);
        }

        // =====================================================================
        // 2. Named Alliance Blocs, Confederation & Great Power Partition
        // =====================================================================

        public static List<AllianceBlocRecord> GetAllBlocs()
        {
            EnsureLoaded();
            PruneDeadBlocs();
            return new List<AllianceBlocRecord>(Blocs);
        }

        public static AllianceBlocRecord GetBlocOf(Kingdom k)
        {
            if (k == null || !k.isAlive()) return null;
            EnsureLoaded();
            for (int i = 0; i < Blocs.Count; i++)
            {
                AllianceBlocRecord b = Blocs[i];
                if (b != null && b.MemberIds.Contains(k.id)) return b;
            }
            return null;
        }

        public static bool TryFoundBloc(Kingdom leader, string customName, out string msg)
        {
            msg = string.Empty;
            if (leader == null || !leader.isAlive() || !leader.isCiv())
            {
                msg = CK3InstitutionSystem.L("国家无效，无法组建联盟集团。", "Invalid kingdom.");
                return false;
            }
            EnsureLoaded();
            if (GetBlocOf(leader) != null)
            {
                msg = CK3InstitutionSystem.L("本国已身处某个联盟集团中，请先退出后再另建新盟。", "Already in an alliance bloc.");
                return false;
            }

            string bName = string.IsNullOrEmpty(customName) ? GenerateBlocName(leader) : customName.Trim();
            AllianceBlocRecord b = new AllianceBlocRecord
            {
                Id = _nextBlocId++,
                Name = bName,
                LeaderKingdomId = leader.id,
                LeaderName = leader.name ?? "盟主",
                FoundedYear = Date.getCurrentYear(),
                Cohesion = 75
            };
            b.MemberIds.Add(leader.id);
            Blocs.Add(b);
            FlushToMapStats();

            CK3KingdomArchive.RecordMilestone(leader.id, "建盟",
                string.Format("{0} 倡导会盟诸侯，创立【{1}】联盟集团！", leader.name, b.Name));
            msg = string.Format(CK3InstitutionSystem.L("🤝 已创立联盟集团【{0}】（凝聚力 75）！", "Founded Alliance Bloc [{0}] (Cohesion 75)!"), b.Name);
            return true;
        }

        public static bool TryInviteToBloc(Kingdom leader, Kingdom target, out string msg)
        {
            msg = string.Empty;
            if (leader == null || target == null || leader == target || !leader.isAlive() || !target.isAlive())
            {
                msg = CK3InstitutionSystem.L("邀请目标无效。", "Invalid invite target.");
                return false;
            }
            if (leader.isEnemy(target))
            {
                msg = CK3InstitutionSystem.L("交战敌国不可受邀入盟。", "Cannot invite an enemy at war.");
                return false;
            }
            EnsureLoaded();
            AllianceBlocRecord b = GetBlocOf(leader);
            if (b == null)
            {
                string fMsg;
                if (!TryFoundBloc(leader, string.Empty, out fMsg)) { msg = fMsg; return false; }
                b = GetBlocOf(leader);
            }
            if (GetBlocOf(target) != null)
            {
                msg = CK3InstitutionSystem.L("目标国已加入其他联盟集团。", "Target already belongs to a bloc.");
                return false;
            }

            List<OpinionModifier> mods;
            int op = CK3PersonalDiplomacySystem.EvaluateOpinion(leader, target, out mods);
            bool sameCult = leader.getCulture() != null && target.getCulture() != null && leader.getCulture() == target.getCulture();
            bool marriedOrAlly = CK3PersonalDiplomacySystem.ArePersonallyAllied(leader, target) || CK3PersonalDiplomacySystem.AreRoyallyMarried(leader, target);
            int score = op + (sameCult ? 15 : 0) + (marriedOrAlly ? 25 : 0) + (CK3TributarySystem.GetHegemon(target) == leader ? 35 : 0);

            if (score < 5)
            {
                msg = string.Format(CK3InstitutionSystem.L("🕊 {0} 婉拒加入【{1}】（好感/意愿评分 {2} < 5）。", "{0} declined joining [{1}] (score {2} < 5)."), target.name, b.Name, score);
                return false;
            }

            b.MemberIds.Add(target.id);
            b.Cohesion = Math.Min(100, b.Cohesion + 6);
            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(leader, target, 12);
            FlushToMapStats();

            msg = string.Format(CK3InstitutionSystem.L("🤝 {0} 正式加盟【{1}】（成员 {2} 国，凝聚力 {3}）！", "{0} joined [{1}] ({2} members, Cohesion {3})!"),
                target.name, b.Name, b.MemberIds.Count, b.Cohesion);
            return true;
        }

        public static bool TryLeaveBloc(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null) { msg = CK3InstitutionSystem.L("国家无效。", "Invalid realm."); return false; }
            EnsureLoaded();
            AllianceBlocRecord b = GetBlocOf(k);
            if (b == null) { msg = CK3InstitutionSystem.L("本国当前未加入任何联盟集团。", "Not in any alliance bloc."); return false; }

            string bName = b.Name;
            b.MemberIds.Remove(k.id);
            if (b.MemberIds.Count == 0)
            {
                Blocs.Remove(b);
            }
            else if (b.LeaderKingdomId == k.id)
            {
                b.LeaderKingdomId = b.MemberIds[0];
                Kingdom nl = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(b.LeaderKingdomId) : null;
                b.LeaderName = (nl != null && nl.isAlive()) ? nl.name : "新盟主";
                b.Cohesion = Math.Max(10, b.Cohesion - 15);
            }
            FlushToMapStats();
            msg = string.Format(CK3InstitutionSystem.L("已退出联盟集团【{0}】。", "Left alliance bloc [{0}]."), bName);
            return true;
        }

        /// <summary>Peaceful Confederation / Personal Union Congress between friendly same-culture realms.</summary>
        public static bool TryConfederateWithPartner(Kingdom a, Kingdom b, out string msg)
        {
            msg = string.Empty;
            if (a == null || b == null || a == b || !a.isAlive() || !b.isAlive())
            {
                msg = CK3InstitutionSystem.L("联统合并对象无效。", "Invalid confederation partner.");
                return false;
            }
            if (a.isEnemy(b))
            {
                msg = CK3InstitutionSystem.L("交战敌国无法和平联统合并。", "Cannot confederate with an enemy.");
                return false;
            }
            bool sameCult = a.getCulture() != null && b.getCulture() != null && a.getCulture() == b.getCulture();
            bool sameBloc = GetBlocOf(a) != null && GetBlocOf(a) == GetBlocOf(b);
            List<OpinionModifier> mods;
            int op = CK3PersonalDiplomacySystem.EvaluateOpinion(a, b, out mods);

            if (!sameCult && !sameBloc)
            {
                msg = CK3InstitutionSystem.L("和平联统需要双方同文化或同属一个联盟集团。", "Confederation requires same culture or same alliance bloc.");
                return false;
            }
            if (op < 20 && !CK3PersonalDiplomacySystem.AreRoyallyMarried(a, b) && CK3TributarySystem.GetHegemon(b) != a)
            {
                msg = string.Format(CK3InstitutionSystem.L("{0} 对本国好感不足（需 ≥20、联姻或附庸关系，当前 {1}）。", "{0} opinion too low ({1}, need >=20 or marriage/vassal)."), b.name, op);
                return false;
            }

            string bName = b.name;
            long bId = b.id;
            int absorbed = 0;
            if (b.cities != null)
            {
                List<City> copy = new List<City>(b.cities);
                for (int i = 0; i < copy.Count; i++)
                {
                    City c = copy[i];
                    if (c != null && c.isAlive() && c.kingdom != a)
                    {
                        c.joinAnotherKingdom(a, pCaptured: false, pRebellion: false);
                        absorbed++;
                    }
                }
            }
            AdjustMandate(a, 10);
            CK3KingdomArchive.RecordMilestone(a.id, "联统",
                string.Format("召开公国联统会议，与 {0} 和平合并（纳城 {1} 座）！", bName, absorbed), bId, bName);
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format(CK3InstitutionSystem.L("👑 和平联统成功！{0} 并入 {1}（共纳 {2} 城，天命 +10）！", "Confederation succeeded! {0} merged into {1} ({2} cities, +10 Mandate)!"), bName, a.name, absorbed);
            return true;
        }

        /// <summary>Great Power Partition of a weak realm (up to 3 strong neighbors split non-capital cities).</summary>
        public static bool TryPartitionWeakRealm(Kingdom lead, Kingdom victim, out string msg)
        {
            msg = string.Empty;
            if (lead == null || victim == null || lead == victim || !lead.isAlive() || !victim.isAlive())
            {
                msg = CK3InstitutionSystem.L("瓜分目标无效。", "Invalid partition target.");
                return false;
            }
            if (victim.countCities() < 2)
            {
                msg = CK3InstitutionSystem.L("目标仅剩独城首都，无法再行瓜分。", "Victim only holds its capital city.");
                return false;
            }
            float leadPow = lead.countTotalWarriors() + lead.countCities() * 10f;
            float vicPow = victim.countTotalWarriors() + victim.countCities() * 10f;
            if (leadPow < vicPow * 1.4f)
            {
                msg = CK3InstitutionSystem.L("本国实力尚未远胜目标（需军力达对方 1.4× 以上）才能主导列强瓜分。", "Need >= 1.4x target's strength to lead a partition.");
                return false;
            }

            // Gather up to 2 co-partitioning great powers
            List<Kingdom> partitioners = new List<Kingdom>(3);
            partitioners.Add(lead);
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count && partitioners.Count < 3; i++)
                {
                    Kingdom cand = ks[i];
                    if (cand == null || !cand.isAlive() || !cand.isCiv() || cand.wild || cand == lead || cand == victim) continue;
                    if (cand.isEnemy(lead)) continue;
                    float cp = cand.countTotalWarriors() + cand.countCities() * 10f;
                    if (cp >= vicPow * 1.1f) partitioners.Add(cand);
                }
            }

            // Split up to 3 non-capital cities cleanly across the participating powers
            List<City> nonCaps = new List<City>(8);
            for (int i = 0; i < victim.cities.Count; i++)
            {
                City c = victim.cities[i];
                if (c != null && c.isAlive() && !c.isCapitalCity()) nonCaps.Add(c);
            }
            if (nonCaps.Count == 0)
            {
                msg = CK3InstitutionSystem.L("目标无非首都外城可瓜分。", "No non-capital cities to partition.");
                return false;
            }

            int takeCount = Math.Min(3, nonCaps.Count);
            StringBuilder detail = new StringBuilder(64);
            for (int i = 0; i < takeCount; i++)
            {
                City c = nonCaps[i];
                Kingdom taker = partitioners[i % partitioners.Count];
                if (c.data != null) c.data.set(CK3UprisingEventSystem.KeyFormerKingdomId, victim.id.ToString());
                c.joinAnotherKingdom(taker, pCaptured: true, pRebellion: false);
                if (detail.Length > 0) detail.Append("、");
                detail.Append(taker.name).Append("得「").Append(c.name).Append("」");
            }

            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(lead, victim, -45);
            CK3KingdomArchive.RecordMilestone(lead.id, "瓜分",
                string.Format("主导列强瓜分弱国 {0}：{1}。", victim.name, detail.ToString()), victim.id, victim.name);
            CK3KingdomArchive.RecordMilestone(victim.id, "瓜分",
                string.Format("惨遭 {0} 等列强瓜分领土：{1}。", lead.name, detail.ToString()), lead.id, lead.name);
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("🗺 列强瓜分落定（共 {0} 城）：{1}！", "Great Power Partition ({0} cities): {1}!"), takeCount, detail.ToString());
            return true;
        }

        private static string GenerateBlocName(Kingdom leader)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(leader);
            if (info != null && info.Gov == CK3InstitutionSystem.GovCelestial) return "华夏盟约";
            if (info != null && info.ArchStyle == CK3InstitutionSystem.ArchWestern) return "神圣同盟";
            int idx = (int)(Math.Abs(leader.id) % DefaultBlocNames.Length);
            return DefaultBlocNames[idx];
        }

        private static void PruneDeadBlocs()
        {
            if (World.world == null || World.world.kingdoms == null) return;
            for (int i = Blocs.Count - 1; i >= 0; i--)
            {
                AllianceBlocRecord b = Blocs[i];
                if (b == null) { Blocs.RemoveAt(i); continue; }
                for (int m = b.MemberIds.Count - 1; m >= 0; m--)
                {
                    Kingdom mk = World.world.kingdoms.get(b.MemberIds[m]);
                    if (mk == null || !mk.isAlive()) b.MemberIds.RemoveAt(m);
                }
                if (b.MemberIds.Count == 0) { Blocs.RemoveAt(i); continue; }
                Kingdom lk = World.world.kingdoms.get(b.LeaderKingdomId);
                if (lk == null || !lk.isAlive() || !b.MemberIds.Contains(lk.id))
                {
                    b.LeaderKingdomId = b.MemberIds[0];
                    lk = World.world.kingdoms.get(b.LeaderKingdomId);
                    b.LeaderName = lk != null ? lk.name : "盟主";
                }
                else b.LeaderName = lk.name;
            }
        }

        // =====================================================================
        // 3. 8 World Wonders Real Gameplay Bonuses
        // =====================================================================

        public static List<WonderControlInfo> GetAllWondersWithControllers()
        {
            EnsureLoaded();
            RefreshWonderAndSilkCaches();
            return new List<WonderControlInfo>(CachedWonders);
        }

        public static int GetWonderCityCapBonus(Kingdom k)
        {
            if (k == null || !k.isAlive()) return 0;
            int bonus;
            return WonderCityCapBonusByKingdom.TryGetValue(k.id, out bonus) ? bonus : 0;
        }

        private static int WonderCapBonusForProto(int protoIdx)
        {
            switch (protoIdx)
            {
                case CK3Props3DRenderer.WonderGreatWall: return 1;
                case CK3Props3DRenderer.WonderChangan: return 2;
                case CK3Props3DRenderer.WonderHagiaSophia: return 1;
                case CK3Props3DRenderer.WonderNotreDame: return 1;
                default: return 0;
            }
        }

        private static void ApplyYearlyWonderBonuses()
        {
            if (World.world == null || World.world.kingdoms == null) return;
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            for (int i = 0; i < CachedWonders.Count; i++)
            {
                WonderControlInfo w = CachedWonders[i];
                if (w == null || w.ControllerKingdomId <= 0L) continue;
                Kingdom k = World.world.kingdoms.get(w.ControllerKingdomId);
                if (k == null || !k.isAlive()) continue;
                Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;

                switch (w.ProtoIndex)
                {
                    case CK3Props3DRenderer.WonderGreatWall:
                        if (k.cities != null)
                        {
                            for (int ci = 0; ci < k.cities.Count; ci++)
                                if (k.cities[ci] != null && k.cities[ci].isAlive()) CK3UprisingEventSystem.AdjustCityUnrest(k.cities[ci], -6);
                        }
                        break;
                    case CK3Props3DRenderer.WonderChangan:
                        AdjustMandate(k, 2);
                        break;
                    case CK3Props3DRenderer.WonderAngkorWat:
                        AdjustMandate(k, 3);
                        if (k.capital != null && k.capital.isAlive()) k.capital.addResourcesToRandomStockpile("wheat", 15);
                        break;
                    case CK3Props3DRenderer.WonderHagiaSophia:
                        AdjustMandate(k, 1);
                        break;
                    case CK3Props3DRenderer.WonderColosseum:
                        if (k == playerK) CK3LordPlaySystem.ApplyVassalActionDelta(10, -2, string.Empty, string.Empty);
                        break;
                    case CK3Props3DRenderer.WonderPyramids:
                        AdjustMandate(k, 3);
                        if (ruler != null) ruler.addLoot(20);
                        break;
                    case CK3Props3DRenderer.WonderNotreDame:
                        AdjustMandate(k, 2);
                        break;
                    case CK3Props3DRenderer.WonderStonehenge:
                        if (ruler != null) ruler.addLoot(18);
                        if (k == playerK) CK3LordPlaySystem.ApplyVassalActionDelta(8, 0, string.Empty, string.Empty);
                        break;
                }
            }
        }

        // =====================================================================
        // 4. Eurasia Silk Road Trade Nodes (欧亚丝路商道)
        // =====================================================================

        private static MapStats silkMap;
        private static SaveCustomData silkStore;

        // Loading can replace custom_data on the same MapStats object. Keep
        // newly generated hubs when a blank world's first store is allocated.
        private static void BindSilkRoad(MapStats map)
        {
            SaveCustomData cd = map.custom_data;
            if (ReferenceEquals(silkMap, map) && ReferenceEquals(silkStore, cd)) return;
            string rawSr = string.Empty;
            if (cd != null) cd.get(KeySilkRoad, out rawSr, string.Empty);
            bool firstStore = ReferenceEquals(silkMap, map) && silkStore == null && string.IsNullOrEmpty(rawSr);
            silkMap = map;
            silkStore = cd;
            if (firstStore) return;
            SilkNodes.Clear();
            SilkNodeByCityId.Clear();
            if (!string.IsNullOrEmpty(rawSr))
            {
                string[] parts = rawSr.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 5) continue;
                    int idx, pros, dis;
                    long cityId;
                    if (!int.TryParse(f[0], out idx) || !long.TryParse(f[2], out cityId) || cityId <= 0 ||
                        SilkNodes.Exists(n => n.CityId == cityId)) continue;
                    int.TryParse(f[3], out pros);
                    int.TryParse(f[4], out dis);
                    SilkNodes.Add(new SilkRoadNode
                    {
                        Index = idx,
                        NameZh = f[1],
                        CityId = cityId,
                        Prosperity = Mathf.Clamp(pros, 0, 100),
                        Disrupted = dis != 0
                    });
                }
            }
        }

        private static void SaveSilkRoad(MapStats map)
        {
            if (!ReferenceEquals(silkMap, map) || (silkStore != null && !ReferenceEquals(silkStore, map.custom_data))) return;
            if (map.custom_data == null) map.custom_data = new SaveCustomData();
            BindSilkRoad(map);
            SaveCustomData cd = silkStore;
            if (SilkNodes.Count == 0) cd.set(KeySilkRoad, string.Empty);
            else
            {
                StringBuilder sb = new StringBuilder(192);
                for (int i = 0; i < SilkNodes.Count; i++)
                {
                    SilkRoadNode n = SilkNodes[i];
                    if (n == null) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(n.Index).Append('|')
                      .Append(San(n.NameZh)).Append('|')
                      .Append(n.CityId).Append('|')
                      .Append(n.Prosperity).Append('|')
                      .Append(n.Disrupted ? 1 : 0);
                }
                cd.set(KeySilkRoad, sb.ToString());
            }
        }

        public static List<SilkRoadNode> GetSilkRoadNodes()
        {
            if (SmoothLoader.isLoading() || World.world == null || World.world.map_stats == null)
                return new List<SilkRoadNode>();
            EnsureLoaded();
            // Refresh controller, war status and hub positions without rebuilding
            // the unrelated wonder cache on every culture or court preview.
            EnsureSilkRoadNodesPopulated();
            return new List<SilkRoadNode>(SilkNodes);
        }

        private static bool SilkReady()
        {
            return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                !SmoothLoader.isLoading() && !CK3MapReplaySystem.IsReplaying && World.world != null &&
                World.world.map_stats != null && World.world.cities != null && World.world.cities.list != null;
        }

        // Both windows quote the same purse, station and pre-investment prosperity.
        // A UI callback cannot transfer its order to a successor or another map.
        internal sealed class SilkInvestment
        {
            private const int Cost = 25;
            private readonly Kingdom realm;
            private readonly Actor ruler;
            private readonly City city;
            private readonly SilkRoadNode node;
            private readonly MapStats map;
            private readonly SaveCustomData store;
            private readonly ActorData purse;
            private readonly int year, before, after;
            private readonly long signerId, realmId, cityId;
            private readonly bool lord;
            private bool used;
            internal readonly bool CanInvest;
            internal readonly string Label, Preview;

            internal SilkInvestment(Kingdom focus, SilkRoadNode station)
            {
                realm = focus;
                node = station;
                lord = CK3LordPlaySystem.IsActive;
                if (SilkReady() && node != null && CK3CourtAuthority.Live(realm))
                {
                    map = World.world.map_stats;
                    store = map.custom_data;
                    year = Date.getCurrentYear();
                    realmId = realm.id;
                    ruler = CK3CourtAuthority.Ruler(realm);
                    signerId = ruler != null ? ruler.id : 0;
                    purse = ruler?.data;
                    cityId = node.CityId;
                    city = World.world.cities.get(cityId);
                    before = node.Prosperity;
                    after = Math.Min(100, before + 22);
                }
                string reason = Blocked(false);
                CanInvest = reason == null;
                Label = reason ?? string.Format(CK3InstitutionSystem.L("护商 −{0}金", "Invest −{0}g"), Cost);
                Preview = reason ?? string.Format(CK3InstitutionSystem.L(
                    "繁荣 {0}% → {1}%    和平次年收入 {2} → {3} 金", "Prosperity {0}% → {1}%   Next peaceful year {2} → {3}g"),
                    before, after, CalcSilkGold(NextSilkProsperity(before, false), false),
                    CalcSilkGold(NextSilkProsperity(after, false), false));
            }

            private string Blocked(bool paid)
            {
                if (map == null || !SilkReady() || !ReferenceEquals(map, World.world.map_stats) ||
                    !ReferenceEquals(store, map.custom_data) || !ReferenceEquals(map, silkMap) ||
                    !ReferenceEquals(store, silkStore) || year != Date.getCurrentYear() ||
                    lord != CK3LordPlaySystem.IsActive || !CK3CourtAuthority.Live(realm) || realm.id != realmId ||
                    !SilkNodeByCityId.TryGetValue(cityId, out SilkRoadNode active) || active != node ||
                    node.CityId != cityId || node.Prosperity != before || !LiveSilkCity(city) || city.id != cityId)
                    return CK3InstitutionSystem.L("请重查驿站", "Refresh hub");
                if (city.kingdom != realm || node.ControllerKingdomId != realmId)
                    return CK3InstitutionSystem.L("非本国驿站", "Foreign hub");
                if (ruler == null || CK3CourtAuthority.Ruler(realm) != ruler || ruler.id != signerId || ruler.data != purse ||
                    !CK3CourtAuthority.CanSign(realm, ruler))
                    return CK3InstitutionSystem.L("须本国君主", "Ruler only");
                if (node.Disrupted || realm.hasEnemies() || CK3WarSystem.IsCityOccupied(city))
                    return CK3InstitutionSystem.L("战乱停运", "War closure");
                if (before >= 100) return CK3InstitutionSystem.L("繁荣已满", "At maximum");
                if (!paid && ruler.money < Cost) return string.Format(CK3InstitutionSystem.L("需 {0} 金", "Need {0}g"), Cost);
                if (ruler.current_tile?.zone == null) return CK3InstitutionSystem.L("君主暂离", "Ruler away");
                return null;
            }

            internal bool TryCommit(out string msg)
            {
                msg = CK3InstitutionSystem.L("驿站或君主已变，未扣款。", "Order changed. No charge.");
                if (used) return false;
                used = true;
                string reason = CanInvest ? Blocked(false) : Label;
                if (reason != null) { msg = reason; return false; }
                if (!CK3CourtFunds.Settle(ruler, -Cost, () =>
                {
                    // Native spending runs money effects. Recheck the live route
                    // before accepting the debit, including a newly declared war.
                    if (Blocked(true) != null) return false;
                    node.Prosperity = after;
                    node.GoldPerYear = CalcSilkGold(after, false);
                    return true;
                })) return false;
                SaveSilkRoad(map);
                CK3InstitutionSystem.NotifyExternalStateChanged();
                msg = string.Format(CK3InstitutionSystem.L("「{0}」修驿耗资 {1} 金。{2}", "Invested {1}g at {0}. {2}"),
                    node.CityName, Cost, Preview);
                return true;
            }
        }

        public static bool TryInvestSilkRoadNode(Kingdom k, long cityId, out string msg)
        {
            msg = CK3InstitutionSystem.L("未找到可用的丝路驿站。", "No available Silk Road hub.");
            if (!SilkReady() || !CK3CourtAuthority.Live(k)) return false;
            EnsureLoaded();
            EnsureSilkRoadNodesPopulated();
            return SilkNodeByCityId.TryGetValue(cityId, out SilkRoadNode node) &&
                new SilkInvestment(k, node).TryCommit(out msg);
        }

        private static bool LiveSilkCity(City city)
        {
            return city != null && city.data != null && city.id > 0 && city.isAlive() && !city.isRekt() &&
                World.world.cities.get(city.id) == city;
        }

        private static int NextSilkProsperity(int prosperity, bool disrupted)
        {
            return Mathf.Clamp(prosperity + (disrupted ? -18 : 8), 0, 100);
        }

        private static void ApplySilkRoadIncome()
        {
            if (!SilkReady()) return;
            foreach (SilkRoadNode node in SilkNodes)
            {
                if (node == null) continue;
                City city = World.world.cities.get(node.CityId);
                if (!LiveSilkCity(city)) continue;
                Kingdom owner = city.kingdom;
                node.Disrupted = !CK3CourtAuthority.Live(owner) || owner.hasEnemies() || CK3WarSystem.IsCityOccupied(city);
                node.Prosperity = NextSilkProsperity(node.Prosperity, node.Disrupted);
                node.GoldPerYear = CalcSilkGold(node.Prosperity, node.Disrupted);
                if (node.Disrupted) continue;
                // Regular trade is credited to every registered monarch, including
                // AI realms, without triggering native money effects across the map.
                Actor ruler = CK3CourtAuthority.Ruler(owner);
                if (ruler != null && ruler.money >= 0 && ruler.money < 99999)
                    ruler.data.money = Math.Min(99999, ruler.money + node.GoldPerYear);
            }
        }

        private static int CalcSilkGold(int prosperity, bool disrupted)
        {
            if (disrupted) return 0;
            return Mathf.Clamp(10 + Mathf.RoundToInt(prosperity * 0.25f), 10, 35);
        }

        private static void EnsureSilkRoadNodesPopulated()
        {
            if (SmoothLoader.isLoading() || World.world == null || World.world.map_stats == null ||
                World.world.cities == null || World.world.cities.list == null) return;
            BindSilkRoad(World.world.map_stats);
            // Prune dead cities from existing SilkNodes
            for (int i = SilkNodes.Count - 1; i >= 0; i--)
            {
                SilkRoadNode n = SilkNodes[i];
                City c = n != null ? World.world.cities.get(n.CityId) : null;
                if (!LiveSilkCity(c) || c.id != n.CityId) SilkNodes.RemoveAt(i);
            }

            // Auto-select 6..8 geographically distributed hub cities across East-West axis if empty or depleted
            if (SilkNodes.Count < 4)
            {
                List<City> civCities = new List<City>(32);
                List<City> all = World.world.cities.list;
                for (int i = 0; i < all.Count; i++)
                {
                    City c = all[i];
                    if (!LiveSilkCity(c) || !CK3CourtAuthority.Live(c.kingdom)) continue;
                    civCities.Add(c);
                }
                if (civCities.Count > 0)
                {
                    // Sort West -> East by X so we sample an authentic Silk Road corridor!
                    civCities.Sort(delegate (City a, City b) { return a.city_center.x.CompareTo(b.city_center.x); });
                    int targetCount = Math.Min(8, Math.Max(1, Math.Min(civCities.Count, 6)));
                    HashSet<long> usedIds = new HashSet<long>();
                    for (int i = 0; i < SilkNodes.Count; i++) usedIds.Add(SilkNodes[i].CityId);

                    for (int s = 0; s < targetCount && SilkNodes.Count < 8; s++)
                    {
                        int pickIdx = targetCount <= 1 ? 0 : Mathf.RoundToInt((float)s / (targetCount - 1) * (civCities.Count - 1));
                        pickIdx = Mathf.Clamp(pickIdx, 0, civCities.Count - 1);
                        City chosen = civCities[pickIdx];
                        if (usedIds.Contains(chosen.id)) continue;
                        usedIds.Add(chosen.id);
                        int idx = SilkNodes.Count;
                        SilkNodes.Add(new SilkRoadNode
                        {
                            Index = idx,
                            NameZh = SilkHubLabels[idx % SilkHubLabels.Length],
                            CityId = chosen.id,
                            Prosperity = 55,
                            Disrupted = false
                        });
                    }
                }
            }

            // Refresh live city metadata & O(1) lookup table
            SilkNodeByCityId.Clear();
            for (int i = 0; i < SilkNodes.Count; i++)
            {
                SilkRoadNode n = SilkNodes[i];
                City c = World.world.cities.get(n.CityId);
                if (!LiveSilkCity(c)) continue;
                n.Index = i;
                n.CityName = c.name ?? n.NameZh;
                n.WorldX = c.city_center.x;
                n.WorldY = c.city_center.y;
                if (CK3CourtAuthority.Live(c.kingdom))
                {
                    n.ControllerKingdomId = c.kingdom.id;
                    n.ControllerName = c.kingdom.name ?? string.Empty;
                    n.Disrupted = c.kingdom.hasEnemies() || CK3WarSystem.IsCityOccupied(c);
                }
                else
                {
                    n.ControllerKingdomId = -1L;
                    n.ControllerName = CK3InstitutionSystem.L("无主", "Unclaimed");
                    n.Disrupted = true;
                }
                n.GoldPerYear = CalcSilkGold(n.Prosperity, n.Disrupted);
                SilkNodeByCityId[n.CityId] = n;
            }
        }

        private static void RefreshWonderAndSilkCaches()
        {
            if (World.world == null) return;
            CachedWonders.Clear();
            WonderCityCapBonusByKingdom.Clear();
            WonderNameByCityId.Clear();

            List<CK3Props3DRenderer.WorldWonderPlacement> placements =
                CK3Props3DRenderer.Instance != null ? CK3Props3DRenderer.Instance.GetActiveWondersCopy() : null;

            if (placements != null && placements.Count > 0)
            {
                for (int i = 0; i < placements.Count; i++)
                {
                    CK3Props3DRenderer.WorldWonderPlacement wp = placements[i];
                    int pIdx = Mathf.Clamp(wp.ProtoIndex, 0, WonderNamesZh.Length - 1);
                    City ctrlCity = FindNearestCityAt(wp.WorldX, wp.WorldY, 36f);
                    Kingdom ctrlK = (ctrlCity != null && ctrlCity.kingdom != null && ctrlCity.kingdom.isAlive() && ctrlCity.kingdom.isCiv())
                        ? ctrlCity.kingdom : null;

                    WonderControlInfo wi = new WonderControlInfo
                    {
                        ProtoIndex = pIdx,
                        NameZh = !string.IsNullOrEmpty(wp.NameZh) ? wp.NameZh : WonderNamesZh[pIdx],
                        EffectZh = WonderEffectsZh[pIdx],
                        WorldX = wp.WorldX,
                        WorldY = wp.WorldY,
                        ControllerKingdomId = ctrlK != null ? ctrlK.id : -1L,
                        ControllerName = ctrlK != null ? ctrlK.name : CK3InstitutionSystem.L("荒野无主", "Wilderness"),
                        CityName = ctrlCity != null ? ctrlCity.name : CK3InstitutionSystem.L("荒原遗迹", "Ruins")
                    };
                    CachedWonders.Add(wi);
                    RegisterWonderCache(wi, ctrlCity);
                }
            }
            else if (World.world.cities != null && World.world.cities.list != null && World.world.cities.list.Count > 0)
            {
                // Fallback for non-CK3 procedural maps: map top populous historic cities deterministically to the 8 Wonders!
                List<City> topCities = new List<City>(World.world.cities.list.Count);
                List<City> allC = World.world.cities.list;
                for (int i = 0; i < allC.Count; i++)
                {
                    City c = allC[i];
                    if (c != null && c.isAlive() && c.kingdom != null && c.kingdom.isCiv() && !c.kingdom.wild)
                        topCities.Add(c);
                }
                topCities.Sort(delegate (City a, City b) { return b.getPopulationPeople().CompareTo(a.getPopulationPeople()); });
                int count = Math.Min(8, topCities.Count);
                for (int i = 0; i < count; i++)
                {
                    City c = topCities[i];
                    Kingdom k = c.kingdom;
                    WonderControlInfo wi = new WonderControlInfo
                    {
                        ProtoIndex = i,
                        NameZh = WonderNamesZh[i],
                        EffectZh = WonderEffectsZh[i],
                        WorldX = c.city_center.x,
                        WorldY = c.city_center.y,
                        ControllerKingdomId = k != null ? k.id : -1L,
                        ControllerName = k != null ? k.name : CK3InstitutionSystem.L("荒野无主", "Wilderness"),
                        CityName = c.name
                    };
                    CachedWonders.Add(wi);
                    RegisterWonderCache(wi, c);
                }
            }

            EnsureSilkRoadNodesPopulated();
            _lastCacheBuildYear = Date.getCurrentYear();
        }

        private static void RegisterWonderCache(WonderControlInfo wi, City ctrlCity)
        {
            if (wi == null) return;
            if (ctrlCity != null && ctrlCity.isAlive())
            {
                WonderNameByCityId[ctrlCity.id] = wi.NameZh;
            }
            if (wi.ControllerKingdomId > 0L)
            {
                int bonus = WonderCapBonusForProto(wi.ProtoIndex);
                if (bonus > 0)
                {
                    int prev;
                    WonderCityCapBonusByKingdom.TryGetValue(wi.ControllerKingdomId, out prev);
                    WonderCityCapBonusByKingdom[wi.ControllerKingdomId] = prev + bonus;
                }
            }
        }

        private static City FindNearestCityAt(float wx, float wy, float maxDist)
        {
            if (World.world == null || World.world.cities == null || World.world.cities.list == null) return null;
            // First check exact tile zone city
            int tx = Mathf.Clamp(Mathf.RoundToInt(wx), 0, Math.Max(0, MapBox.width - 1));
            int ty = Mathf.Clamp(Mathf.RoundToInt(wy), 0, Math.Max(0, MapBox.height - 1));
            WorldTile tile = World.world.GetTile(tx, ty);
            if (tile != null && tile.zone != null && tile.zone.city != null && tile.zone.city.isAlive())
                return tile.zone.city;

            float bestSq = maxDist * maxDist;
            City best = null;
            List<City> list = World.world.cities.list;
            for (int i = 0; i < list.Count; i++)
            {
                City c = list[i];
                if (c == null || !c.isAlive()) continue;
                float dx = c.city_center.x - wx;
                float dy = c.city_center.y - wy;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestSq) { bestSq = d2; best = c; }
            }
            return best;
        }

        // =====================================================================
        // 5. Royal Hostage Exchange & Study Abroad (王室质子交换)
        // =====================================================================

        public static List<HostageExchangeRecord> GetHostagesInvolving(Kingdom k)
        {
            List<HostageExchangeRecord> res = new List<HostageExchangeRecord>(4);
            if (k == null) return res;
            EnsureLoaded();
            for (int i = 0; i < Hostages.Count; i++)
            {
                HostageExchangeRecord h = Hostages[i];
                if (h != null && (h.HostKingdomId == k.id || h.SenderKingdomId == k.id))
                    res.Add(h);
            }
            return res;
        }

        public static bool HasHostageBetween(Kingdom a, Kingdom b)
        {
            if (a == null || b == null || a == b) return false;
            EnsureLoaded();
            for (int i = 0; i < Hostages.Count; i++)
            {
                HostageExchangeRecord h = Hostages[i];
                if (h != null &&
                    ((h.HostKingdomId == a.id && h.SenderKingdomId == b.id) ||
                     (h.HostKingdomId == b.id && h.SenderKingdomId == a.id)))
                    return true;
            }
            return false;
        }

        public static bool TryExchangeHostage(Kingdom a, Kingdom b, out string msg)
        {
            msg = string.Empty;
            if (a == null || b == null || a == b || !a.isAlive() || !b.isAlive())
            {
                msg = CK3InstitutionSystem.L("交换质子对象无效。", "Invalid hostage exchange target.");
                return false;
            }
            if (a.isEnemy(b))
            {
                msg = CK3InstitutionSystem.L("交战期间不可互派王室质子留学。", "Cannot exchange hostages while at war.");
                return false;
            }
            EnsureLoaded();
            if (HasHostageBetween(a, b))
            {
                msg = CK3InstitutionSystem.L("双方已有互派王室质子在朝，无需重复派遣。", "Hostage exchange already active.");
                return false;
            }

            string hName = (a.hasKing() && a.king != null && a.king.isAlive())
                ? (a.king.getName() + CK3InstitutionSystem.L("之世子", "'s Heir"))
                : (a.name + CK3InstitutionSystem.L("宗室子弟", " Prince"));

            Hostages.Add(new HostageExchangeRecord
            {
                Id = _nextHostageId++,
                HostKingdomId = b.id,
                HostKingdomName = b.name ?? string.Empty,
                SenderKingdomId = a.id,
                SenderKingdomName = a.name ?? string.Empty,
                HostageName = hName,
                StartYear = Date.getCurrentYear()
            });

            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(a, b, 20);
            AdjustMandate(a, 3);
            AdjustMandate(b, 3);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("🎓 已遣质子「{0}」赴 {1} 留学交好（双方好感 +20、天命 +3，违约开战扣 15 天命）！",
                "Sent royal hostage {0} to {1} (+20 Opinion, +3 Mandate; war breach costs -15 Mandate)!"), hName, b.name);
            return true;
        }

        public static bool TryRecallHostage(Kingdom k, long hostageId, out string msg)
        {
            msg = string.Empty;
            if (k == null) { msg = CK3InstitutionSystem.L("国家无效。", "Invalid kingdom."); return false; }
            EnsureLoaded();
            for (int i = 0; i < Hostages.Count; i++)
            {
                HostageExchangeRecord h = Hostages[i];
                if (h != null && h.Id == hostageId && (h.HostKingdomId == k.id || h.SenderKingdomId == k.id))
                {
                    Hostages.RemoveAt(i);
                    FlushToMapStats();
                    msg = string.Format(CK3InstitutionSystem.L("🕊 已召回/送还王室质子「{0}」。", "Recalled/returned hostage {0}."), h.HostageName);
                    return true;
                }
            }
            msg = CK3InstitutionSystem.L("未找到对应质子记录。", "Hostage record not found.");
            return false;
        }

        // =====================================================================
        // 6. O(1) Custom MapMode Resolvers (Succession Preview & Silk Road/Wonders)
        // =====================================================================

        public static bool TryResolveSuccessionPreviewZone(TileZone z, out long ownerKey, out string name, out Color32 color)
        {
            ownerKey = 0L;
            name = string.Empty;
            color = new Color32(42, 54, 58, 255);
            if (z == null || z.city == null || !z.city.isAlive()) return false;
            City c = z.city;
            Kingdom k = c.kingdom;
            if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return false;

            // Focus on player kingdom or currently selected kingdom if any; otherwise color all realms!
            Kingdom focus = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            if (focus == null && SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive() && SelectedMetas.selected_kingdom.isCiv())
                focus = SelectedMetas.selected_kingdom;

            if (focus != null && k != focus && !CK3TributarySystem.IsInRealmOf(k, focus))
            {
                ownerKey = (k.id << 5) | (long)CK3InstitutionSystem.KeyTypeSuccession;
                name = k.name;
                color = new Color32(34, 46, 50, 255); // Muted slate background for non-focused realms
                return true;
            }

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            SuccessionPreviewResult prev = CK3SuccessionPatches.GetCachedSuccessionPreview(k);

            if (prev == null || !prev.WillPartition || prev.Candidates.Count <= 1 || k.countCities() <= 1)
            {
                string lawLbl = prev != null && !string.IsNullOrEmpty(prev.LawNameZh)
                    ? prev.LawNameZh
                    : CK3InstitutionSystem.L("完整继承", "Unified Heir");
                string primaryNm = (prev != null && prev.Candidates.Count > 0 && !string.IsNullOrEmpty(prev.Candidates[0].Name))
                    ? (" · " + prev.Candidates[0].Name)
                    : string.Empty;
                ownerKey = (k.id << 5) | (long)CK3InstitutionSystem.KeyTypeSuccession;
                name = k.name + " · " + lawLbl + primaryNm;
                color = new Color32(78, 178, 166, 255); // Imperial jade-cyan unified inheritance
                return true;
            }

            // 1:1 aligned with CK3SuccessionPatches.ComputeSuccessionPreview(k) city partition allocation!
            int heirSlot = 0;
            for (int hi = 0; hi < prev.Candidates.Count; hi++)
            {
                List<City> hc = prev.Candidates[hi].InheritedCities;
                if (hc != null && hc.Contains(c))
                {
                    heirSlot = hi;
                    break;
                }
            }

            string heirName = (heirSlot < prev.Candidates.Count && !string.IsNullOrEmpty(prev.Candidates[heirSlot].Name))
                ? prev.Candidates[heirSlot].Name
                : ("#" + heirSlot);
            bool isVassalSplit = (info != null && info.CrownAuth == 1 && prev.Law == CK3InstitutionSystem.SuccPartition)
                              || prev.Law == CK3InstitutionSystem.SuccKurultai;

            ownerKey = (((k.id & 0xFFFFFFL) << 8) | (long)(heirSlot + 1)) << 5 | (long)CK3InstitutionSystem.KeyTypeSuccession;
            name = heirSlot == 0
                ? string.Format("{0} · 主嗣 {1}", k.name, heirName)
                : string.Format("{0} · {1} {2}", k.name, isVassalSplit ? "分封封臣" : "裂土独立", heirName);
            color = PartitionHeirColors[heirSlot % PartitionHeirColors.Length];
            return true;
        }

        public static bool TryResolveSilkRoadWonderZone(TileZone z, out long ownerKey, out string name, out Color32 color)
        {
            ownerKey = 0L;
            name = string.Empty;
            color = new Color32(28, 44, 48, 255);
            if (z == null || z.city == null || !z.city.isAlive()) return false;
            City c = z.city;
            Kingdom k = c.kingdom;
            if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return false;

            if (_lastCacheBuildYear < 0) RefreshWonderAndSilkCaches();

            string wName;
            if (WonderNameByCityId.TryGetValue(c.id, out wName))
            {
                ownerKey = ((c.id + 100000L) << 5) | (long)CK3InstitutionSystem.KeyTypeSilkRoad;
                name = "★ " + wName + " (" + c.name + ")";
                color = new Color32(182, 114, 224, 255); // Radiant Amethyst-Gold Wonder city
                return true;
            }

            SilkRoadNode node;
            if (SilkNodeByCityId.TryGetValue(c.id, out node) && node != null)
            {
                ownerKey = ((c.id + 200000L) << 5) | (long)CK3InstitutionSystem.KeyTypeSilkRoad;
                name = string.Format("🐫 {0} · 繁荣 {1}%", node.CityName, node.Prosperity);
                if (node.Disrupted)
                    color = new Color32(194, 90, 69, 255); // Cinnabar disrupted warning
                else
                {
                    float t = Mathf.Clamp01(node.Prosperity / 100f);
                    color = (Color32)Color.Lerp(new Color(0.76f, 0.64f, 0.28f, 1f), new Color(0.50f, 0.84f, 0.56f, 1f), t);
                }
                return true;
            }

            // Standard civilized territory: deep stone-teal backdrop so Silk Road & Wonders pop!
            ownerKey = (k.id << 5) | (long)CK3InstitutionSystem.KeyTypeSilkRoad;
            name = k.name;
            color = new Color32(28, 44, 48, 255);
            return true;
        }

        // =====================================================================
        // Yearly Tick (O(Kingdoms) lightweight grand-strategy pulse)
        // =====================================================================

        public static void YearlyTick()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
            if (World.world == null || World.world.kingdoms == null) return;
            EnsureLoaded();
            RefreshWonderAndSilkCaches();

            int curYear = Date.getCurrentYear();

            // 1. Wonder real yearly bonuses
            ApplyYearlyWonderBonuses();

            // 2. Silk Road yearly prosperity & gold income
            ApplySilkRoadIncome();

            // 3. Diplomatic Crisis escalation / deadline resolution / natural low-chance spark
            if (ActiveCrisis != null)
            {
                ActiveCrisis.Escalation = Math.Min(100, ActiveCrisis.Escalation + 30);
                if (curYear >= ActiveCrisis.DeadlineYear || ActiveCrisis.Escalation >= 100)
                {
                    string resMsg;
                    TryResolveCrisisNow(null, ActiveCrisis.Escalation >= 70, out resMsg);
                }
            }
            else if (curYear - _lastCrisisEndYear >= 12 && UnityEngine.Random.value < 0.08f)
            {
                TrySparkNaturalCrisis();
            }

            // 4. Prune dead alliance blocs & check cohesion
            PruneDeadBlocs();

            // 5. Prune hostages where war broke out (apply -15 Mandate breach penalty!) or kingdom died
            for (int i = Hostages.Count - 1; i >= 0; i--)
            {
                HostageExchangeRecord h = Hostages[i];
                Kingdom hk = h != null ? World.world.kingdoms.get(h.HostKingdomId) : null;
                Kingdom sk = h != null ? World.world.kingdoms.get(h.SenderKingdomId) : null;
                if (h == null || hk == null || !hk.isAlive() || sk == null || !sk.isAlive())
                {
                    Hostages.RemoveAt(i);
                    continue;
                }
                if (hk.isEnemy(sk))
                {
                    AdjustMandate(hk, -15);
                    AdjustMandate(sk, -15);
                    Hostages.RemoveAt(i);
                }
            }
            // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)
        }

        private static void TrySparkNaturalCrisis()
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            List<Kingdom> majors = new List<Kingdom>(12);
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k != null && k.isAlive() && k.isCiv() && !k.wild && k.countCities() >= 3) majors.Add(k);
            }
            if (majors.Count < 2) return;

            for (int i = 0; i < majors.Count; i++)
            {
                for (int j = i + 1; j < majors.Count; j++)
                {
                    Kingdom a = majors[i];
                    Kingdom b = majors[j];
                    if (a.isEnemy(b) || CK3TributarySystem.IsInRealmOf(a, b) || CK3TributarySystem.IsInRealmOf(b, a)) continue;
                    string l, r;
                    int pos = CK3PersonalDiplomacySystem.EvaluatePosture(a, b, out l, out r);
                    if (pos == CK3PersonalDiplomacySystem.PostureHostile || pos == CK3PersonalDiplomacySystem.PosturePrey)
                    {
                        string msg;
                        TryTriggerDiplomaticCrisis(a, b, out msg);
                        return;
                    }
                }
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

        private static void TransferGold(Kingdom payer, Kingdom receiver, int amount)
        {
            if (amount <= 0) return;
            Actor pr = payer != null && payer.hasKing() && payer.king != null && payer.king.isAlive() ? payer.king : null;
            Actor rr = receiver != null && receiver.hasKing() && receiver.king != null && receiver.king.isAlive() ? receiver.king : null;
            int actual = pr != null ? Math.Min(amount, Math.Max(0, pr.money)) : amount;
            if (pr != null && actual > 0) pr.addLoot(-actual);
            if (rr != null && actual > 0) rr.addLoot(actual);
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        }

        private static string JoinLongList(List<long> ids)
        {
            if (ids == null || ids.Count == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(32);
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(ids[i]);
            }
            return sb.ToString();
        }

        private static void ParseLongList(string raw, List<long> dst)
        {
            if (string.IsNullOrEmpty(raw) || dst == null) return;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                long v;
                if (long.TryParse(parts[i], out v) && v > 0L && !dst.Contains(v)) dst.Add(v);
            }
        }
    }
}
