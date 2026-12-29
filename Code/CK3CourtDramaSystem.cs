using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class CaptiveRecord
    {
        public long Id;
        public long CaptorKingdomId;
        public long OriginKingdomId;
        public string OriginKingdomName;
        public long ActorId;
        public string ActorName;
        public string RoleTag; // "君主" / "宗室" / "名将" / "叛首"
        public int RansomGold;
        public int CapturedYear;
    }

    public sealed class CourtCrisisEvent
    {
        public long KingdomId;
        public string KingdomName;
        public long PlotterActorId;
        public string PlotterName;
        public string CityName;
        public int Year;
        public string SummaryZh;
    }

    public sealed class ExamScholar
    {
        public string Name;
        public string RankTitle; // "状元" / "榜眼" / "探花"
        public string Specialty; // "治世" / "理政" / "统兵"
        public int Year;
    }

    /// <summary>
    /// T3 Court Drama Engine:
    /// 1. Royal Dungeon &amp; Captives (天牢俘虏 · ck3_captives)
    /// 2. Regent / Minister Coup Crisis (权臣朝局危机 · ck3_court_crises)
    /// 3. Holding the Emperor Hostage (挟天子以令诸侯 · ck3_emperor_hostage)
    /// 4. Imperial Examinations Talent Pool &amp; Spring Court (科举人才池与春季朝会 · ck3_imperial_exams)
    /// </summary>
    public static class CK3CourtDramaSystem
    {
        private const string KeyCaptives = "ck3_captives";
        private const string KeyCourtCrises = "ck3_court_crises";
        private const string KeyEmperorHostage = "ck3_emperor_hostage";
        private const string KeyImperialExams = "ck3_imperial_exams";

        private const int MaxCaptivesPerKingdom = 12;
        private const int MaxScholarsPerKingdom = 6;

        private sealed class PuppetEmperorHold
        {
            public long HolderKingdomId;
            public long PuppetKingdomId;
            public string PuppetName;
        }

        private static readonly List<CaptiveRecord> Captives = new List<CaptiveRecord>(32);
        private static readonly Dictionary<long, PuppetEmperorHold> PuppetHolds = new Dictionary<long, PuppetEmperorHold>(8);
        private static readonly Dictionary<long, List<ExamScholar>> ExamPools = new Dictionary<long, List<ExamScholar>>(16);
        private static readonly Dictionary<long, int> LastExamYearByKingdom = new Dictionary<long, int>(16);
        private static readonly Dictionary<long, int> LastSpringCourtYearByKingdom = new Dictionary<long, int>(16);
        private static readonly Dictionary<long, int> CrisisCooldownUntilYear = new Dictionary<long, int>(16);

        private static long _nextCaptiveId = 1L;
        private static MapStats _loaded;
        private const string KeyCalendar = "ck3_court_calendar_v1";

        public static CourtCrisisEvent PendingPlayerCourtCrisis { get; private set; }
        public static EmperorHostageChoice PendingPlayerHostageChoice { get; private set; }

        private static readonly string[] ScholarSurnames =
        {
            "苏", "欧阳", "范", "司马", "王", "韩", "张", "李", "陆", "陈", "谢", "周", "文", "岳", "林", "徐"
        };
        private static readonly string[] ScholarGivenNames =
        {
            "轼", "修", "仲淹", "光", "安石", "琦", "居正", "泌", "贽", "亮", "安", "瑜", "天祥", "谦", "则徐", "阶", "敬", "衡"
        };
        private static readonly string[] RankTitles = { "状元", "榜眼", "探花" };
        private static readonly string[] Specialties = { "治世", "理政", "统兵" };

        public static void OnWorldCleared()
        {
            Captives.Clear();
            PuppetHolds.Clear();
            ExamPools.Clear();
            LastExamYearByKingdom.Clear();
            LastSpringCourtYearByKingdom.Clear();
            CrisisCooldownUntilYear.Clear();
            PendingPlayerCourtCrisis = null;
            PendingPlayerHostageChoice = null;
            _nextCaptiveId = 1L;
            _loaded = null;
        }

        public static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || ReferenceEquals(_loaded, World.world.map_stats)) return;
            OnWorldCleared();
            _loaded = World.world.map_stats;
            SaveCustomData cd = _loaded.custom_data;
            if (cd == null) return;
            string calendar;
            cd.get(KeyCalendar, out calendar, string.Empty);
            PendingPlayerHostageChoice = CK3CourtCalendar.Read(calendar, LastExamYearByKingdom,
                LastSpringCourtYearByKingdom, CrisisCooldownUntilYear);

            // 1. Captives
            string rawCap;
            cd.get(KeyCaptives, out rawCap, string.Empty);
            if (!string.IsNullOrEmpty(rawCap))
            {
                string[] parts = rawCap.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 9) continue;
                    long id, capK, oriK, aid;
                    int ran, yr;
                    if (!long.TryParse(f[0], out id) || !long.TryParse(f[1], out capK) || !long.TryParse(f[2], out oriK)) continue;
                    long.TryParse(f[4], out aid);
                    int.TryParse(f[7], out ran);
                    int.TryParse(f[8], out yr);
                    Captives.Add(new CaptiveRecord
                    {
                        Id = id,
                        CaptorKingdomId = capK,
                        OriginKingdomId = oriK,
                        OriginKingdomName = f[3],
                        ActorId = aid,
                        ActorName = f[5],
                        RoleTag = f[6],
                        RansomGold = Math.Max(15, ran),
                        CapturedYear = yr
                    });
                    if (id >= _nextCaptiveId) _nextCaptiveId = id + 1L;
                }
            }

            // 2. Pending Court Crisis
            string rawCris;
            cd.get(KeyCourtCrises, out rawCris, string.Empty);
            if (!string.IsNullOrEmpty(rawCris))
            {
                string[] f = rawCris.Split('|');
                if (f.Length >= 7)
                {
                    long kid, pid;
                    int yr;
                    if (long.TryParse(f[0], out kid) && long.TryParse(f[2], out pid) && int.TryParse(f[5], out yr))
                    {
                        PendingPlayerCourtCrisis = new CourtCrisisEvent
                        {
                            KingdomId = kid,
                            KingdomName = f[1],
                            PlotterActorId = pid,
                            PlotterName = f[3],
                            CityName = f[4],
                            Year = yr,
                            SummaryZh = f[6]
                        };
                    }
                }
            }

            // 3. Emperor Hostage Holds
            string rawHost;
            cd.get(KeyEmperorHostage, out rawHost, string.Empty);
            if (!string.IsNullOrEmpty(rawHost))
            {
                string[] parts = rawHost.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 3) continue;
                    long hid, pid;
                    if (long.TryParse(f[0], out hid) && long.TryParse(f[1], out pid))
                    {
                        PuppetHolds[hid] = new PuppetEmperorHold
                        {
                            HolderKingdomId = hid,
                            PuppetKingdomId = pid,
                            PuppetName = f[2]
                        };
                    }
                }
            }

            // 4. Imperial Exams Scholar Pools
            string rawExam;
            cd.get(KeyImperialExams, out rawExam, string.Empty);
            if (!string.IsNullOrEmpty(rawExam))
            {
                string[] parts = rawExam.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 5) continue;
                    long kid;
                    int yr;
                    if (!long.TryParse(f[0], out kid) || !int.TryParse(f[4], out yr)) continue;
                    int last;
                    if (!LastExamYearByKingdom.TryGetValue(kid, out last) || last < yr)
                        LastExamYearByKingdom[kid] = yr;
                    List<ExamScholar> pool;
                    if (!ExamPools.TryGetValue(kid, out pool))
                    {
                        pool = new List<ExamScholar>(MaxScholarsPerKingdom);
                        ExamPools[kid] = pool;
                    }
                    if (pool.Count < MaxScholarsPerKingdom)
                    {
                        pool.Add(new ExamScholar
                        {
                            Name = f[1],
                            RankTitle = f[2],
                            Specialty = f[3],
                            Year = yr
                        });
                    }
                }
            }
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            EnsureLoaded();
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            SaveCustomData cd = World.world.map_stats.custom_data;
            cd.set(KeyCalendar, CK3CourtCalendar.Write(PendingPlayerHostageChoice, LastExamYearByKingdom,
                LastSpringCourtYearByKingdom, CrisisCooldownUntilYear));

            // 1. Captives
            if (Captives.Count == 0) cd.set(KeyCaptives, string.Empty);
            else
            {
                StringBuilder sb = new StringBuilder(256);
                for (int i = 0; i < Captives.Count; i++)
                {
                    CaptiveRecord c = Captives[i];
                    if (c == null) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(c.Id).Append('|')
                      .Append(c.CaptorKingdomId).Append('|')
                      .Append(c.OriginKingdomId).Append('|')
                      .Append(San(c.OriginKingdomName)).Append('|')
                      .Append(c.ActorId).Append('|')
                      .Append(San(c.ActorName)).Append('|')
                      .Append(San(c.RoleTag)).Append('|')
                      .Append(c.RansomGold).Append('|')
                      .Append(c.CapturedYear);
                }
                cd.set(KeyCaptives, sb.ToString());
            }

            // 2. Court Crisis
            if (PendingPlayerCourtCrisis == null) cd.set(KeyCourtCrises, string.Empty);
            else
            {
                CourtCrisisEvent ev = PendingPlayerCourtCrisis;
                cd.set(KeyCourtCrises, string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    ev.KingdomId, San(ev.KingdomName), ev.PlotterActorId, San(ev.PlotterName),
                    San(ev.CityName), ev.Year, San(ev.SummaryZh)));
            }

            // 3. Emperor Hostage
            if (PuppetHolds.Count == 0) cd.set(KeyEmperorHostage, string.Empty);
            else
            {
                StringBuilder hb = new StringBuilder(128);
                foreach (KeyValuePair<long, PuppetEmperorHold> kv in PuppetHolds)
                {
                    PuppetEmperorHold h = kv.Value;
                    if (h == null) continue;
                    if (hb.Length > 0) hb.Append(';');
                    hb.Append(h.HolderKingdomId).Append('|')
                      .Append(h.PuppetKingdomId).Append('|')
                      .Append(San(h.PuppetName));
                }
                cd.set(KeyEmperorHostage, hb.ToString());
            }

            // 4. Imperial Exams
            if (ExamPools.Count == 0) cd.set(KeyImperialExams, string.Empty);
            else
            {
                StringBuilder eb = new StringBuilder(256);
                foreach (KeyValuePair<long, List<ExamScholar>> kv in ExamPools)
                {
                    List<ExamScholar> pool = kv.Value;
                    if (pool == null) continue;
                    for (int i = 0; i < pool.Count; i++)
                    {
                        ExamScholar sc = pool[i];
                        if (sc == null) continue;
                        if (eb.Length > 0) eb.Append(';');
                        eb.Append(kv.Key).Append('|')
                          .Append(San(sc.Name)).Append('|')
                          .Append(San(sc.RankTitle)).Append('|')
                          .Append(San(sc.Specialty)).Append('|')
                          .Append(sc.Year);
                    }
                }
                cd.set(KeyImperialExams, eb.ToString());
            }
        }

        // =====================================================================
        // 1. Royal Dungeon & Captives (天牢俘虏) + Capture Hook
        // =====================================================================

        public static List<CaptiveRecord> GetCaptivesOf(Kingdom captor)
        {
            List<CaptiveRecord> res = new List<CaptiveRecord>(8);
            if (captor == null || !captor.isAlive()) return res;
            EnsureLoaded();
            for (int i = 0; i < Captives.Count; i++)
            {
                CaptiveRecord c = Captives[i];
                if (c != null && c.CaptorKingdomId == captor.id && CurrentCaptive(c)) res.Add(c);
            }
            return res;
        }

        /// <summary>
        /// Called from CK3WarSystem.HandleFinishCapturePrefix when a city falls during war:
        /// - Logs siege milestone to CK3KingdomArchive
        /// - Probabilistically captures enemy king / city leader / general into captor's royal dungeon
        /// - Checks "Holding the Emperor Hostage" (挟天子以令诸侯) when an Empire/Hegemony/Celestial capital falls!
        /// </summary>
        public static void OnCityCaptured(City city, Kingdom capturer, War war)
        {
            if (city == null || capturer == null || !capturer.isAlive()) return;
            Kingdom defender = city.kingdom;
            if (defender == null || defender == capturer) return;
            EnsureLoaded();

            bool isCap = city.isCapitalCity();
            if (isCap)
            {
                CK3KingdomArchive.RecordMilestone(capturer.id, "攻陷",
                    string.Format("兵锋所指，一举攻破 {0} 都城「{1}」！", defender.name, city.name),
                    defender.id, defender.name);
                CK3KingdomArchive.RecordMilestone(defender.id, "攻陷",
                    string.Format("都城「{0}」为 {1} 大军攻陷，社稷震动。", city.name, capturer.name),
                    capturer.id, capturer.name);
            }

            // A. Dungeon capture roll (higher on capital fall)
            int curCount = CountCaptivesFor(capturer.id);
            float capChance = isCap ? 0.65f : 0.30f;
            if (curCount < MaxCaptivesPerKingdom && UnityEngine.Random.value < capChance)
            {
                TryCaptureNotableFromCity(city, defender, capturer, isCap);
            }

            // B. Check "挟天子以令诸侯" when capital of Celestial / Empire / Hegemony falls!
            if (isCap)
            {
                KingdomInstitution defInfo = CK3InstitutionSystem.GetInfo(defender);
                bool isImperialTarget = defInfo != null &&
                    (defInfo.Gov == CK3InstitutionSystem.GovCelestial ||
                     defInfo.Tier >= CK3InstitutionSystem.TierEmpire);

                if (isImperialTarget && defender.hasKing() && defender.king != null && defender.king.isAlive() &&
                    !PuppetHolds.ContainsKey(capturer.id))
                {
                    string empName = (defender.hasKing() && defender.king != null && defender.king.isAlive())
                        ? (defender.king.getName() ?? (defender.name + "天子"))
                        : (defender.name + "天子");

                    bool isPlayerCapturer = CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == capturer;
                    if (isPlayerCapturer && PendingPlayerHostageChoice == null)
                    {
                        PendingPlayerHostageChoice = new EmperorHostageChoice
                        {
                            HolderKingdomId = capturer.id,
                            HolderKingdomName = capturer.name,
                            PuppetKingdomId = defender.id,
                            PuppetKingdomName = defender.name,
                            PuppetEmperorName = empName,
                            EmperorId = defender.hasKing() && defender.king != null ? defender.king.id : 0,
                            WarId = war != null ? war.id : -1L,
                            Year = Date.getCurrentYear(),
                            SummaryZh = string.Format(
                                "我军已破 {0} 都城「{1}」，天子「{2}」近在咫尺！\n是否立刻停战奉迎、以「挟天子以令诸侯」之势号令天下（天命 +18，每年威望 +3）？",
                                defender.name, city.name, empName)
                        };
                        FlushToMapStats();
                        CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format("【挟天子】攻破 {0} 都城，可奉迎天子「{1}」！", defender.name, empName));
                    }
                    else if (!isPlayerCapturer && UnityEngine.Random.value < 0.35f)
                    {
                        // AI warlord occasionally seizes the puppet emperor!
                        BindPuppetEmperorInternal(capturer, defender, empName, war);
                    }
                }
            }
        }

        private static void TryCaptureNotableFromCity(City city, Kingdom defender, Kingdom capturer, bool isCap)
        {
            Actor victim = null;
            string role = "名将";
            int ransom = 35;

            if (isCap && defender.hasKing() && defender.king != null && defender.king.isAlive() && !IsActorAlreadyCaptive(defender.king.id))
            {
                victim = defender.king;
                role = CK3UprisingEventSystem.IsUprisingKingdom(defender) ? "叛首" : "君主";
                ransom = 80;
            }
            else if (city.leader != null && city.leader.isAlive() && !IsActorAlreadyCaptive(city.leader.id))
            {
                victim = city.leader;
                role = (defender.hasKing() && defender.king != null && city.leader.hasClan() && defender.king.hasClan() && city.leader.clan == defender.king.clan)
                    ? "宗室" : "名将";
                ransom = role == "宗室" ? 55 : 40;
            }
            else if (city.units != null)
            {
                for (int i = 0; i < city.units.Count; i++)
                {
                    Actor u = city.units[i];
                    if (u != null && u.isAlive() && u.isAdult() && u.isWarrior() && !IsActorAlreadyCaptive(u.id))
                    {
                        victim = u;
                        role = CK3UprisingEventSystem.IsUprisingKingdom(defender) ? "叛首" : "名将";
                        ransom = 30;
                        break;
                    }
                }
            }

            if (victim == null) return;
            CaptiveRecord rec = new CaptiveRecord
            {
                Id = _nextCaptiveId++,
                CaptorKingdomId = capturer.id,
                OriginKingdomId = defender.id,
                OriginKingdomName = defender.name ?? "敌国",
                ActorId = victim.id,
                ActorName = victim.getName() ?? "敌将",
                RoleTag = role,
                RansomGold = ransom,
                CapturedYear = Date.getCurrentYear()
            };
            Captives.Add(rec);
            FlushToMapStats();

            if (TabletopControlUI.Instance != null &&
                CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == capturer)
            {
                TabletopControlUI.Instance.ShowToast(string.Format(
                    CK3InstitutionSystem.L("⛓ 破城擒获！{0}【{1}】「{2}」已押入天牢（赎金 {3} 金）！",
                        "Captured {0} [{1}] {2} (Ransom {3}g)!"),
                    rec.OriginKingdomName, rec.RoleTag, rec.ActorName, rec.RansomGold));
            }
        }

        public static bool TryRansomCaptive(Kingdom captor, long captiveId, out string msg)
        {
            msg = string.Empty;
            CaptiveRecord rec = FindCaptive(captor, captiveId);
            if (rec == null) { msg = CK3InstitutionSystem.L("未找到该天牢俘虏。", "Captive not found."); return false; }

            Kingdom origin = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(rec.OriginKingdomId) : null;
            if (origin == null || origin == captor || !origin.isAlive() || !origin.hasKing() ||
                origin.king == null || !origin.king.isAlive() || !captor.hasKing() ||
                captor.king == null || !captor.king.isAlive() || origin.king == captor.king)
            {
                msg = "双方在位君主均须有可用私库。";
                return false;
            }
            int paid = CK3CourtCalendar.Ransom(rec.RansomGold, origin.king.money, captor.king.money);
            if (paid <= 0)
            {
                msg = "对方无力付款或本国私库已满，俘虏仍在天牢。";
                return false;
            }
            origin.king.spendMoney(paid);
            captor.king.addMoney(paid);

            Captives.Remove(rec);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("💰 放还俘虏「{0}」，获赎金 {1} 金！", "Ransomed {0} for {1}g!"), rec.ActorName, paid);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == captor)
                CK3LordPlaySystem.ApplyVassalActionDelta(8, -2, msg, msg);
            return true;
        }

        public static bool TryRecruitCaptive(Kingdom captor, long captiveId, out string msg)
        {
            msg = string.Empty;
            CaptiveRecord rec = FindCaptive(captor, captiveId);
            if (rec == null) { msg = CK3InstitutionSystem.L("未找到该天牢俘虏。", "Captive not found."); return false; }

            Actor a = (rec.ActorId > 0L && World.world != null && World.world.units != null) ? World.world.units.get(rec.ActorId) : null;
            if (rec.RoleTag == "君主" || (a != null && a.isAlive() && a.isKing()))
            {
                msg = CK3InstitutionSystem.L("敌国在位君主宁死不降，仅可勒索赎金、处决或释放。", "A reigning monarch refuses recruitment.");
                return false;
            }
            if (a == null || !a.isAlive() || a.isRekt() || captor.capital == null || !captor.capital.isAlive() ||
                captor.capital.kingdom != captor)
            {
                msg = "当前没有可接收此人的都城。";
                return false;
            }
            a.setKingdom(captor);
            a.joinCity(captor.capital);
            a.setProfession(UnitProfession.Warrior, true);
            if (captor.capital.army != null && captor.capital.army.isAlive()) a.setArmy(captor.capital.army);
            Captives.Remove(rec);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("⚔ 成功招降【{0}】「{1}」归顺效力！", "Recruited [{0}] {1} into your court!"), rec.RoleTag, rec.ActorName);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == captor)
                CK3LordPlaySystem.ApplyVassalActionDelta(12, -3, msg, msg);
            return true;
        }

        public static bool TryExecuteCaptive(Kingdom captor, long captiveId, out string msg)
        {
            msg = string.Empty;
            CaptiveRecord rec = FindCaptive(captor, captiveId);
            if (rec == null) { msg = CK3InstitutionSystem.L("未找到该天牢俘虏。", "Captive not found."); return false; }

            Actor a = (rec.ActorId > 0L && World.world != null && World.world.units != null) ? World.world.units.get(rec.ActorId) : null;
            if (a != null && a.isAlive() && !a.isRekt())
            {
                a.dieSimpleNone();
            }
            Kingdom origin = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(rec.OriginKingdomId) : null;
            if (origin != null && origin.isAlive())
            {
                CK3PersonalDiplomacySystem.AddDirectOpinionBonus(captor, origin, -35);
            }
            AdjustMandate(captor, rec.RoleTag == "叛首" ? 6 : 3);
            Captives.Remove(rec);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("🗡 已将【{0}】「{1}」明正典刑！威慑群雄（敌国好感 -35）。", "Executed [{0}] {1} (-35 Opinion with origin realm)."), rec.RoleTag, rec.ActorName);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == captor)
                CK3LordPlaySystem.ApplyVassalActionDelta(18, 6, msg, msg);
            return true;
        }

        public static bool TryReleaseCaptive(Kingdom captor, long captiveId, out string msg)
        {
            msg = string.Empty;
            CaptiveRecord rec = FindCaptive(captor, captiveId);
            if (rec == null) { msg = CK3InstitutionSystem.L("未找到该天牢俘虏。", "Captive not found."); return false; }

            Kingdom origin = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(rec.OriginKingdomId) : null;
            if (origin != null && origin.isAlive())
            {
                CK3PersonalDiplomacySystem.AddDirectOpinionBonus(captor, origin, 20);
            }
            AdjustMandate(captor, 3);
            Captives.Remove(rec);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(CK3InstitutionSystem.L("🕊 仁德释还「{0}」，天命 +3，与 {1} 好感 +20！", "Mercifully released {0} (+3 Mandate, +20 Opinion)!"), rec.ActorName, rec.OriginKingdomName);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == captor)
                CK3LordPlaySystem.ApplyVassalActionDelta(15, -6, msg, msg);
            return true;
        }

        private static CaptiveRecord FindCaptive(Kingdom captor, long captiveId)
        {
            if (!CanRule(captor)) return null;
            EnsureLoaded();
            for (int i = 0; i < Captives.Count; i++)
            {
                if (Captives[i] != null && Captives[i].Id == captiveId && Captives[i].CaptorKingdomId == captor.id &&
                    CurrentCaptive(Captives[i])) return Captives[i];
            }
            return null;
        }

        private static bool CanRule(Kingdom k)
        {
            return k != null && k.isAlive() && !k.isRekt() && World.world != null && World.world.kingdoms != null &&
                World.world.kingdoms.get(k.id) == k && (!CK3LordPlaySystem.IsActive || CK3LordPlaySystem.GetPlayerKingdom() == k);
        }

        private static bool CurrentCaptive(CaptiveRecord rec)
        {
            if (rec == null || rec.ActorId <= 0 || World.world == null || World.world.units == null) return false;
            Actor a = World.world.units.get(rec.ActorId);
            return a != null && a.data != null && !a.isRekt() && a.isAlive() &&
                (a.kingdom == null || a.kingdom.id == rec.OriginKingdomId);
        }

        private static int CountCaptivesFor(long captorId)
        {
            int c = 0;
            for (int i = 0; i < Captives.Count; i++)
                if (Captives[i] != null && Captives[i].CaptorKingdomId == captorId) c++;
            return c;
        }

        private static bool IsActorAlreadyCaptive(long actorId)
        {
            for (int i = 0; i < Captives.Count; i++)
                if (Captives[i] != null && Captives[i].ActorId == actorId) return true;
            return false;
        }

        // =====================================================================
        // 2. Regent / Minister Coup Crisis (权臣朝局危机)
        // =====================================================================

        /// <summary>
        /// Resolves PendingPlayerCourtCrisis:
        /// 0 = 封赏拉拢 (-40g), 1 = 削夺兵权 (60% +10 Mandate / 40% civil war), 2 = 先下手处决 (+6 Mandate, +10 unrest).
        /// </summary>
        public static bool ResolvePlayerCourtCrisis(int choice, out string msg)
        {
            msg = string.Empty;
            CourtCrisisEvent ev = PendingPlayerCourtCrisis;
            if (ev == null) { msg = CK3InstitutionSystem.L("当前无待决的朝局危机。", "No active court crisis."); return false; }

            Kingdom k = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(ev.KingdomId) : null;
            if (k == null || !k.isAlive())
            {
                PendingPlayerCourtCrisis = null;
                FlushToMapStats();
                msg = CK3InstitutionSystem.L("局势已变，朝局危机消散。", "Court crisis resolved.");
                return true;
            }

            Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            Actor plotter = (ev.PlotterActorId > 0L && World.world.units != null) ? World.world.units.get(ev.PlotterActorId) : null;
            City plotCity = (plotter != null && plotter.isAlive() && plotter.city != null && plotter.city.kingdom == k) ? plotter.city : FindNonCapitalCity(k);

            if (choice < 0 || choice > 2 || !CanRule(k)) { msg = "当前无法替该国裁决。"; return false; }
            if (ev.PlotterActorId > 0 && (plotter == null || plotter.isRekt() || !plotter.isAlive() ||
                plotter.kingdom != k || plotter.isKing()))
            {
                PendingPlayerCourtCrisis = null;
                FlushToMapStats();
                msg = "权臣已离任，本次危机消散。";
                return false;
            }

            switch (choice)
            {
                case 0: // 封赏拉拢 -40g
                {
                    const int cost = 40;
                    if (ruler == null) { msg = "君位空悬，无法动用私库。"; return false; }
                    if (ruler.money < cost)
                    {
                        msg = string.Format(CK3InstitutionSystem.L("君主私库不足（封赏拉拢需 {0} 金，现有 {1} 金）。", "Need {0}g to appease minister (have {1}g)."), cost, ruler.money);
                        return false;
                    }
                    PendingPlayerCourtCrisis = null;
                    ruler.spendMoney(cost);
                    if (plotter != null && plotter.isAlive()) plotter.addMoney(cost);
                    msg = string.Format(CK3InstitutionSystem.L("💰 加官进爵赐银 40 金，权臣「{0}」暂息反心，朝局转危为安。", "Appeased minister {0} with 40g; coup averted."), ev.PlotterName);
                    CK3LordPlaySystem.ApplyVassalActionDelta(-10, -4, msg, msg);
                    break;
                }
                case 1: // 削夺兵权 60% +10天命 / 40% 内战
                {
                    PendingPlayerCourtCrisis = null;
                    if (UnityEngine.Random.value < 0.60f)
                    {
                        AdjustMandate(k, 10);
                        msg = string.Format(CK3InstitutionSystem.L("⚖ 杯酒释兵权奏效！权臣「{0}」交出军印，皇权大振（天命 +10）！", "Stripped {0}'s military command peacefully (+10 Mandate)!"), ev.PlotterName);
                        CK3LordPlaySystem.ApplyVassalActionDelta(30, -8, msg, msg);
                    }
                    else
                    {
                        SpawnPlotterRebellion(k, plotCity, plotter, ev.PlotterName);
                        msg = string.Format(CK3InstitutionSystem.L("⚔ 削权激变！权臣「{0}」拒诏发难，据「{1}」起兵政变！", "{0} defied dismissal and launched a coup from {1}!"), ev.PlotterName, plotCity != null ? plotCity.name : ev.CityName);
                        CK3LordPlaySystem.ApplyVassalActionDelta(10, 12, msg, msg);
                    }
                    break;
                }
                case 2: // 先下手处决 +6天命 +10动荡
                default:
                {
                    PendingPlayerCourtCrisis = null;
                    if (plotter != null && plotter.isAlive() && !plotter.isKing())
                    {
                        plotter.dieSimpleNone();
                    }
                    AdjustMandate(k, 6);
                    if (k.cities != null)
                    {
                        for (int i = 0; i < k.cities.Count; i++)
                        {
                            City c = k.cities[i];
                            if (c != null && c.isAlive()) CK3UprisingEventSystem.AdjustCityUnrest(c, 10);
                        }
                    }
                    msg = string.Format(CK3InstitutionSystem.L("🗡 先发制人斩杀权臣「{0}」！皇权稳固（天命 +6），然朝野震惧（全境动荡 +10）。", "Preemptively executed {0} (+6 Mandate, +10 Unrest)."), ev.PlotterName);
                    CK3LordPlaySystem.ApplyVassalActionDelta(15, 8, msg, msg);
                    break;
                }
            }

            CrisisCooldownUntilYear[k.id] = Date.getCurrentYear() + 7;
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                TabletopControlUI.Instance.ShowToast(msg);
            return true;
        }

        private static void SpawnPlotterRebellion(Kingdom liege, City city, Actor plotter, string plotterName)
        {
            if (liege == null || city == null || !city.isAlive() || city.kingdom != liege) return;
            Actor founder = (plotter != null && plotter.isAlive() && !plotter.isKing()) ? plotter : city.leader;
            if (founder == null && city.units != null)
            {
                for (int i = 0; i < city.units.Count; i++)
                {
                    Actor u = city.units[i];
                    if (u != null && u.isAlive() && u.isAdult() && !u.isKing()) { founder = u; break; }
                }
            }
            if (founder == null) return;
            Kingdom rebel = city.makeOwnKingdom(founder, pRebellion: true, pFellApart: false);
            if (rebel == null || !rebel.isAlive()) return;
            CK3UprisingEventSystem.MarkAsUprisingKingdom(rebel);
            rebel.setName((string.IsNullOrEmpty(plotterName) ? city.name : plotterName) + "叛军", pTrack: false);
            WarTypeAsset wt = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            if (World.world != null && World.world.wars != null && wt != null)
            {
                War w = World.world.wars.newWar(rebel, liege, wt);
                if (w != null) CK3TributarySystem.RegisterFeudalWar(w.id, CK3TributarySystem.FeudalWarUprising);
            }
            CK3KingdomArchive.RecordMilestone(liege.id, "政变",
                string.Format("权臣「{0}」据 {1} 发动政变内战！", plotterName, city.name),
                rebel.id, rebel.name);
        }

        // =====================================================================
        // 3. Holding the Emperor Hostage (挟天子以令诸侯)
        // =====================================================================

        public static bool IsHoldingPuppetEmperor(Kingdom k, out string puppetName)
        {
            puppetName = string.Empty;
            if (k == null || !k.isAlive()) return false;
            EnsureLoaded();
            PuppetEmperorHold h;
            if (PuppetHolds.TryGetValue(k.id, out h) && h != null)
            {
                puppetName = h.PuppetName;
                return true;
            }
            return false;
        }

        public static bool AcceptHostageEmperor(out string msg)
        {
            msg = string.Empty;
            EmperorHostageChoice ch = PendingPlayerHostageChoice;
            if (ch == null || World.world == null || World.world.kingdoms == null)
            {
                msg = CK3InstitutionSystem.L("当前无待决的奉迎天子抉择。", "No pending hostage emperor choice.");
                return false;
            }
            Kingdom holder = World.world.kingdoms.get(ch.HolderKingdomId);
            Kingdom puppet = World.world.kingdoms.get(ch.PuppetKingdomId);
            if (holder != null && holder.isAlive() && !CanRule(holder))
            {
                msg = "当前无法替该国裁决。";
                return false;
            }
            PendingPlayerHostageChoice = null;
            if (holder == null || !holder.isAlive() || puppet == null || !puppet.isAlive() ||
                !puppet.hasKing() || puppet.king == null || !puppet.king.isAlive() ||
                (ch.EmperorId > 0 && puppet.king.id != ch.EmperorId) || PuppetHolds.ContainsKey(holder.id))
            {
                FlushToMapStats();
                msg = CK3InstitutionSystem.L("局势已变，未能奉迎天子。", "Target vanished.");
                return false;
            }
            War war = CK3WarSystem.FindActiveWar(holder, puppet);
            if (ch.WarId > 0 && (war == null || war.id != ch.WarId))
            {
                FlushToMapStats();
                msg = "旧战已结，奉迎诏令失效。";
                return false;
            }
            BindPuppetEmperorInternal(holder, puppet, ch.PuppetEmperorName, war);
            msg = string.Format(
                CK3InstitutionSystem.L("👑 奉迎天子「{0}」成功！停战称霸、天命 +18，此后每年威望 +3！",
                    "Seized Puppet Emperor {0}! Peace signed, +18 Mandate & +3 Prestige/yr!"),
                ch.PuppetEmperorName);
            CK3LordPlaySystem.ApplyVassalActionDelta(50, -10, msg, msg);
            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
            return true;
        }

        public static bool DeclineHostageEmperor(out string msg)
        {
            msg = string.Empty;
            EmperorHostageChoice ch = PendingPlayerHostageChoice;
            if (ch != null && CK3LordPlaySystem.IsActive && ch.HolderKingdomId != CK3LordPlaySystem.PlayerKingdomId)
            {
                msg = "当前无法替该国裁决。";
                return false;
            }
            PendingPlayerHostageChoice = null;
            FlushToMapStats();
            if (ch == null)
            {
                msg = CK3InstitutionSystem.L("当前无待决抉择。", "No pending choice.");
                return false;
            }
            msg = string.Format(CK3InstitutionSystem.L("⚔ 放弃奉迎天子「{0}」，大军继续照常灭国征伐！", "Declined puppet emperor {0}; continuing conquest!"), ch.PuppetEmperorName);
            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
            return true;
        }

        public static bool ReleasePuppetEmperor(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive()) { msg = CK3InstitutionSystem.L("国家无效。", "Invalid realm."); return false; }
            EnsureLoaded();
            PuppetEmperorHold h;
            if (!PuppetHolds.TryGetValue(k.id, out h) || h == null)
            {
                msg = CK3InstitutionSystem.L("当前并未挟持傀儡天子。", "Not holding a puppet emperor.");
                return false;
            }
            PuppetHolds.Remove(k.id);
            Kingdom puppet = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(h.PuppetKingdomId) : null;
            if (puppet != null && puppet.isAlive() && CK3TributarySystem.GetHegemon(puppet) == k)
            {
                CK3TributarySystem.GodReleaseTributary(puppet);
            }
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format(CK3InstitutionSystem.L("🕊 已归政释放傀儡天子「{0}」。", "Released puppet emperor {0}."), h.PuppetName);
            return true;
        }

        private static void BindPuppetEmperorInternal(Kingdom holder, Kingdom puppet, string empName, War war)
        {
            if (war != null && war.isAlive() && !war.hasEnded() && World.world != null && World.world.wars != null)
            {
                World.world.wars.endWar(war, WarWinner.Peace);
                CK3WarSystem.CleanupWarOccupations(war);
            }
            if (CK3TributarySystem.GetHegemon(puppet) != holder && !CK3TributarySystem.IsInRealmOf(holder, puppet))
            {
                CK3TributarySystem.BindVassal(holder, puppet, CK3TributarySystem.KindTributary, CK3TributarySystem.ObligationLenient);
            }
            if (puppet.hasKing() && puppet.king != null)
                Captives.RemoveAll(rec => rec.ActorId == puppet.king.id && rec.CaptorKingdomId == holder.id);
            PuppetHolds[holder.id] = new PuppetEmperorHold
            {
                HolderKingdomId = holder.id,
                PuppetKingdomId = puppet.id,
                PuppetName = empName
            };
            AdjustMandate(holder, 18);
            CK3KingdomArchive.RecordMilestone(holder.id, "挟天子",
                string.Format("奉迎 {0} 天子「{1}」，挟天子以令诸侯！", puppet.name, empName),
                puppet.id, puppet.name);
            CK3KingdomArchive.RecordMilestone(puppet.id, "挟天子",
                string.Format("天子「{0}」为 {1} 奉迎挟持，大权旁落。", empName, holder.name),
                holder.id, holder.name);
            FlushToMapStats();
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
        }

        // =====================================================================
        // 4. Imperial Examinations Talent Pool & Spring Court (科举与春季朝会)
        // =====================================================================

        public static List<ExamScholar> GetExamScholars(Kingdom k)
        {
            List<ExamScholar> res = new List<ExamScholar>(MaxScholarsPerKingdom);
            if (k == null || !k.isAlive()) return res;
            EnsureLoaded();
            List<ExamScholar> pool;
            if (ExamPools.TryGetValue(k.id, out pool) && pool != null)
            {
                res.AddRange(pool);
            }
            return res;
        }

        internal static bool CanHoldExamThisYear(Kingdom k)
        {
            EnsureLoaded();
            int last;
            return k != null && k.isAlive() && (!LastExamYearByKingdom.TryGetValue(k.id, out last) ||
                Date.getCurrentYear() > last);
        }

        public static bool CanHoldSpringCourtThisYear(Kingdom k)
        {
            EnsureLoaded();
            if (k == null || !k.isAlive()) return false;
            int lastY;
            if (LastSpringCourtYearByKingdom.TryGetValue(k.id, out lastY))
                return Date.getCurrentYear() > lastY;
            return true;
        }

        public static bool TryHoldExamNow(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || !k.isCiv())
            {
                msg = CK3InstitutionSystem.L("国家无效，无法开科取士。", "Invalid realm.");
                return false;
            }
            EnsureLoaded();
            if (!CanHoldExamThisYear(k)) { msg = "本年已经开科。"; return false; }
            if (GetExamScholars(k).Count >= MaxScholarsPerKingdom) { msg = "请先委派候任进士。"; return false; }
            const int cost = 30;
            Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            if (ruler == null) { msg = "君位空悬，无法动用私库。"; return false; }
            if (ruler.money < cost)
            {
                msg = string.Format(CK3InstitutionSystem.L("君主私库不足（开科需 {0} 金，现有 {1} 金）。", "Need {0}g to hold imperial exam (have {1}g)."), cost, ruler.money);
                return false;
            }
            ruler.spendMoney(cost);

            int added = GenerateExamScholarsFor(k, Date.getCurrentYear());
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format(CK3InstitutionSystem.L("📜 殿试放榜！录取状元/榜眼/探花共 {0} 名进士入人才池（耗 30 金）！", "Imperial Exam held! {0} scholars recruited (30g)!"), added);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
                CK3LordPlaySystem.ApplyVassalActionDelta(12, -4, msg, msg);
            return true;
        }

        public static bool TryAppointScholarToCity(Kingdom k, int idx, City targetCity, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive()) { msg = CK3InstitutionSystem.L("国家无效。", "Invalid realm."); return false; }
            EnsureLoaded();
            List<ExamScholar> pool;
            if (!ExamPools.TryGetValue(k.id, out pool) || pool == null || idx < 0 || idx >= pool.Count)
            {
                msg = CK3InstitutionSystem.L("该进士名额无效或已被委派。", "Scholar slot unavailable.");
                return false;
            }
            City city = targetCity;
            if (city != null && (!city.isAlive() || city.kingdom != k))
            {
                msg = "城邑已失守，请重新选择任所。";
                return false;
            }
            if (city == null)
            {
                // Auto-pick most restive city in realm (or capital)
                city = FindHighestUnrestCity(k) ?? k.capital;
            }
            if (city == null || !city.isAlive())
            {
                msg = CK3InstitutionSystem.L("本国暂无可委派城邑。", "No city available.");
                return false;
            }

            ExamScholar sc = pool[idx];
            pool.RemoveAt(idx);

            CK3UprisingEventSystem.AdjustCityUnrest(city, -18);
            if (city.leader != null && city.leader.isAlive()) city.leader.addMoney(20);
            else if (k.hasKing() && k.king != null && k.king.isAlive()) k.king.addMoney(20);
            AdjustMandate(k, 4);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(
                CK3InstitutionSystem.L("🎓 委派{0}「{1}」（{2}）出任「{3}」主官：动荡 -18、府库 +20 金、天命 +4！",
                    "Appointed {0} {1} ({2}) to {3}: Unrest -18, +20g, +4 Mandate!"),
                sc.RankTitle, sc.Name, sc.Specialty, city.name);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
                CK3LordPlaySystem.ApplyVassalActionDelta(10, -3, msg, msg);
            return true;
        }

        /// <summary>
        /// Spring Court annual audience (1/year):
        /// 0 = 户部减税降全境动荡 (-10 unrest all cities), 1 = 兵部征召精兵 (+4 capital warriors), 2 = 礼部修史 (+6 Mandate + milestone).
        /// </summary>
        public static bool TryHoldSpringCourt(Kingdom k, int ministryChoice, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || !k.isCiv())
            {
                msg = CK3InstitutionSystem.L("国家无效。", "Invalid realm.");
                return false;
            }
            int curYear = Date.getCurrentYear();
            if (!CanHoldSpringCourtThisYear(k))
            {
                msg = CK3InstitutionSystem.L("今年春季朝会已举行，请待来年再开朝议。", "Spring Court already held this year.");
                return false;
            }
            if (ministryChoice < 0 || ministryChoice > 2) { msg = "朝会议题已失效。"; return false; }

            switch (ministryChoice)
            {
                case 0: // 户部减税降全境动荡
                {
                    if (k.cities != null)
                    {
                        for (int i = 0; i < k.cities.Count; i++)
                        {
                            City c = k.cities[i];
                            if (c != null && c.isAlive())
                            {
                                CK3UprisingEventSystem.AdjustCityUnrest(c, -10);
                                c.addResourcesToRandomStockpile("wheat", 8);
                            }
                        }
                    }
                    msg = CK3InstitutionSystem.L("🏛 春季朝会 · 户部奏准减税赈民：全境城邑动荡 -10，粮仓充盈！", "Spring Court (Revenue): All cities unrest -10 & grain stocked!");
                    break;
                }
                case 1: // 兵部征召精兵
                {
                    int spawned = SpawnCapitalWarriors(k, 4);
                    if (spawned <= 0) { msg = "都城暂无可征召的精兵，仍可改议其他政令。"; return false; }
                    msg = string.Format(CK3InstitutionSystem.L("⚔ 春季朝会 · 兵部阅兵募卒：都城新增精兵 {0} 人！", "Spring Court (War): Recruited {0} elite capital warriors!"), spawned);
                    break;
                }
                case 2: // 礼部修史 +6 天命
                default:
                {
                    AdjustMandate(k, 6);
                    CK3KingdomArchive.RecordMilestone(k.id, "修史",
                        string.Format("第 {0} 年春季大朝会，礼部纂修国史宣德，四海归心。", curYear));
                    msg = CK3InstitutionSystem.L("📜 春季朝会 · 礼部修史宣德：天命 +6，载入帝国史册！", "Spring Court (Rites): Compiled annals, Mandate +6!");
                    break;
                }
            }

            LastSpringCourtYearByKingdom[k.id] = curYear;
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
                CK3LordPlaySystem.ApplyVassalActionDelta(10, -4, msg, msg);
            return true;
        }

        private static int GenerateExamScholarsFor(Kingdom k, int year)
        {
            List<ExamScholar> pool;
            if (!ExamPools.TryGetValue(k.id, out pool))
            {
                pool = new List<ExamScholar>(MaxScholarsPerKingdom);
                ExamPools[k.id] = pool;
            }
            LastExamYearByKingdom[k.id] = year;
            int added = 0;
            for (int r = 0; r < 3; r++)
            {
                string nm = ScholarSurnames[UnityEngine.Random.Range(0, ScholarSurnames.Length)] +
                            ScholarGivenNames[UnityEngine.Random.Range(0, ScholarGivenNames.Length)];
                ExamScholar sc = new ExamScholar
                {
                    Name = nm,
                    RankTitle = RankTitles[r],
                    Specialty = Specialties[(r + year) % Specialties.Length],
                    Year = year
                };
                if (pool.Count >= MaxScholarsPerKingdom) break;
                pool.Add(sc);
                added++;
            }
            return added;
        }

        // =====================================================================
        // Yearly Tick (O(Kingdoms) lightweight court drama pulse)
        // =====================================================================

        private static readonly List<long> _rmHoldsScratch = new List<long>(8);

        public static void YearlyTick()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            // 1. Prune captives belonging to dead captor kingdoms
            for (int i = Captives.Count - 1; i >= 0; i--)
            {
                CaptiveRecord c = Captives[i];
                Kingdom capK = c != null ? World.world.kingdoms.get(c.CaptorKingdomId) : null;
                if (c == null || capK == null || !capK.isAlive() || !CurrentCaptive(c))
                {
                    Captives.RemoveAt(i);
                }
            }

            // 2. Maintain Puppet Emperor Holds (+3 yearly prestige for player holder; prune dead holders/puppets)
            if (PuppetHolds.Count > 0)
            {
                _rmHoldsScratch.Clear();
                foreach (KeyValuePair<long, PuppetEmperorHold> kv in PuppetHolds)
                {
                    PuppetEmperorHold h = kv.Value;
                    Kingdom hk = h != null ? World.world.kingdoms.get(h.HolderKingdomId) : null;
                    Kingdom pk = h != null ? World.world.kingdoms.get(h.PuppetKingdomId) : null;
                    if (h == null || hk == null || !hk.isAlive() || pk == null || !pk.isAlive() || hk.isEnemy(pk))
                    {
                        _rmHoldsScratch.Add(kv.Key);
                        continue;
                    }
                    if (hk == playerK)
                    {
                        CK3LordPlaySystem.ApplyVassalActionDelta(3, 0, string.Empty, string.Empty);
                    }
                }
                for (int i = 0; i < _rmHoldsScratch.Count; i++) PuppetHolds.Remove(_rmHoldsScratch[i]);
            }

            // 3. Prune stale pending player modals
            if (PendingPlayerCourtCrisis != null)
            {
                Kingdom ck = World.world.kingdoms.get(PendingPlayerCourtCrisis.KingdomId);
                if (ck == null || !ck.isAlive() || (playerK != null && ck != playerK))
                {
                    PendingPlayerCourtCrisis = null;
                }
            }
            if (PendingPlayerHostageChoice != null)
            {
                Kingdom hk = World.world.kingdoms.get(PendingPlayerHostageChoice.HolderKingdomId);
                Kingdom pk = World.world.kingdoms.get(PendingPlayerHostageChoice.PuppetKingdomId);
                if (hk == null || !hk.isAlive() || pk == null || !pk.isAlive() ||
                    (playerK != null && hk != playerK) || !pk.hasKing() || pk.king == null ||
                    (PendingPlayerHostageChoice.EmperorId > 0 && PendingPlayerHostageChoice.EmperorId != pk.king.id))
                {
                    PendingPlayerHostageChoice = null;
                }
            }

            // 4. Per-kingdom: Auto 3-year Imperial Exams for Celestial/Administrative + Low-Mandate Court Crisis check
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                if (info == null) continue;

                // 3-year automatic Imperial Exams for bureaucratic realms
                if (info.Gov == CK3InstitutionSystem.GovCelestial || info.Gov == CK3InstitutionSystem.GovAdministrative)
                {
                    int lastEx;
                    List<ExamScholar> scholars;
                    if ((!ExamPools.TryGetValue(k.id, out scholars) || scholars.Count < MaxScholarsPerKingdom) &&
                        (!LastExamYearByKingdom.TryGetValue(k.id, out lastEx) || (curYear - lastEx) >= 3))
                    {
                        GenerateExamScholarsFor(k, curYear);
                    }
                }

                // Regent/Minister Coup Crisis warning for low-Mandate (<52) multi-city realms
                if (k == playerK && PendingPlayerCourtCrisis == null && info.Mandate < 52 && k.countCities() >= 2)
                {
                    int cdUntil;
                    if (!CrisisCooldownUntilYear.TryGetValue(k.id, out cdUntil) || curYear >= cdUntil)
                    {
                        float chance = Mathf.Clamp01((55f - info.Mandate) / 80f) * 0.25f;
                        if (UnityEngine.Random.value < chance)
                        {
                            City plotCity = FindNonCapitalCity(k);
                            if (plotCity != null)
                            {
                                Actor plotter = (plotCity.leader != null && plotCity.leader.isAlive() && !plotCity.leader.isKing())
                                    ? plotCity.leader : null;
                                string pName = plotter != null ? (plotter.getName() ?? (plotCity.name + "镇守")) : (plotCity.name + "权臣");
                                PendingPlayerCourtCrisis = new CourtCrisisEvent
                                {
                                    KingdomId = k.id,
                                    KingdomName = k.name,
                                    PlotterActorId = plotter != null ? plotter.id : -1L,
                                    PlotterName = pName,
                                    CityName = plotCity.name,
                                    Year = curYear,
                                    SummaryZh = string.Format(
                                        "密探急报：镇守「{0}」的权臣「{1}」趁国运低迷（天命 {2}）暗结党羽、图谋不轨！\n请立刻于朝局危机中决断：",
                                        plotCity.name, pName, info.Mandate)
                                };
                                CrisisCooldownUntilYear[k.id] = curYear + 7;
                                CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format("【朝局危机】权臣「{0}」于 {1} 暗谋政变！", pName, plotCity.name));
                            }
                        }
                    }
                }
            }
            // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)
        }

        private static City FindNonCapitalCity(Kingdom k)
        {
            if (k == null || k.cities == null) return null;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c != null && c.isAlive() && !c.isCapitalCity()) return c;
            }
            return null;
        }

        private static City FindHighestUnrestCity(Kingdom k)
        {
            if (k == null || k.cities == null) return null;
            City best = null;
            int bestU = -1;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c == null || !c.isAlive()) continue;
                int u = CK3UprisingEventSystem.GetCityUnrest(c);
                if (u > bestU) { bestU = u; best = c; }
            }
            return best;
        }

        private static int SpawnCapitalWarriors(Kingdom k, int count)
        {
            if (k == null || k.capital == null || !k.capital.isAlive() || World.world == null || World.world.units == null) return 0;
            WorldTile t = k.capital.getTile();
            if (t == null) return 0;
            Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            string raceId = (ruler != null && ruler.asset != null) ? ruler.asset.id : "human";
            Subspecies sub = ruler != null ? ruler.subspecies : null;
            int created = 0;
            for (int i = 0; i < count; i++)
            {
                Actor u = World.world.units.spawnNewUnit(raceId, t, false, false, 6f, sub, false, true);
                if (u == null) continue;
                u.setKingdom(k);
                u.joinCity(k.capital);
                u.setProfession(UnitProfession.Warrior, true);
                if (k.capital.army != null && k.capital.army.isAlive()) u.setArmy(k.capital.army);
                created++;
            }
            return created;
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

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        }
    }
}
