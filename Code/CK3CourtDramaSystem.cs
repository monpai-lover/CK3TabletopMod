using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Authority = CK3TabletopMod.CK3CourtAuthority;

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
        public string RoleTag; // "君主" / "宗室" / "名将" / "守将" / "叛首"
        public int RansomGold;
        public int CapturedYear;
    }

    // A native operation can reject the handover or the rebellion. A retry
    // carries out the same decision, including after reloading a save.
    internal enum DismissalOutcome { Unknown, Rebellion, Peaceful }

    public sealed class CourtCrisisEvent
    {
        public long KingdomId;
        public string KingdomName;
        public long PlotterActorId;
        public string PlotterName;
        public string CityName;
        internal long CityId;
        internal DismissalOutcome Dismissal;
        public int Year;
        public string SummaryZh;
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
        private const string KeyHostageContract = "ck3_hostage_contract";
        private const string KeyImperialExams = "ck3_imperial_exams";
        private const string KeyPostings = "ck3_court_postings_v1";

        private const int MaxCaptivesPerKingdom = 12;
        private const int MaxScholarsPerKingdom = CK3CourtCalendar.PoolLimit;

        private sealed class PuppetEmperorHold
        {
            public long HolderKingdomId;
            public long PuppetKingdomId;
            public string PuppetName;
            public long EmperorId;
            public bool SignedContract;
            public int LastPrestigeYear;
        }

        private static readonly List<CaptiveRecord> Captives = new List<CaptiveRecord>(32);
        private static readonly Dictionary<long, PuppetEmperorHold> PuppetHolds = new Dictionary<long, PuppetEmperorHold>(8);
        private static readonly Dictionary<long, List<ExamScholar>> ExamPools = new Dictionary<long, List<ExamScholar>>(16);
        private static readonly Dictionary<long, CourtPosting> Postings = new Dictionary<long, CourtPosting>();
        private static readonly Dictionary<long, int> LastExamYearByKingdom = new Dictionary<long, int>(16);
        private static readonly Dictionary<long, int> LastSpringCourtYearByKingdom = new Dictionary<long, int>(16);
        private static readonly Dictionary<long, int> CrisisCooldownUntilYear = new Dictionary<long, int>(16);

        private static long _nextCaptiveId = 1L;
        private static MapStats _loaded;
        private static bool _deciding;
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
            Postings.Clear();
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
            cd.get(KeyPostings, out string posts, string.Empty);
            CK3CourtCalendar.ReadPostings(posts, Postings);

            // 1. Captives
            string rawCap;
            cd.get(KeyCaptives, out rawCap, string.Empty);
            if (!string.IsNullOrEmpty(rawCap))
            {
                string[] parts = rawCap.Split(';');
                var ids = new HashSet<long>();
                var actors = new HashSet<long>();
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string[] f = parts[i].Split('|');
                    if (f.Length < 9) continue;
                    long id, capK, oriK, aid;
                    int ran, yr;
                    if (!long.TryParse(f[0], out id) || !long.TryParse(f[1], out capK) || !long.TryParse(f[2], out oriK)) continue;
                    if (id <= 0 || id == long.MaxValue || capK <= 0 || oriK <= 0 || oriK == capK ||
                        !long.TryParse(f[4], out aid) || aid <= 0 || !int.TryParse(f[7], out ran) || ran <= 0 ||
                        !int.TryParse(f[8], out yr) || yr < 0 || !ids.Add(id) || !actors.Add(aid)) continue;
                    Captives.Add(new CaptiveRecord
                    {
                        Id = id,
                        CaptorKingdomId = capK,
                        OriginKingdomId = oriK,
                        OriginKingdomName = f[3],
                        ActorId = aid,
                        ActorName = f[5],
                        RoleTag = f[6],
                        RansomGold = ran,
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
                            CityId = f.Length > 7 && long.TryParse(f[7], out long cityId) ? cityId : 0,
                            Dismissal = f.Length <= 8 ? DismissalOutcome.Unknown :
                                f[8] == "1" ? DismissalOutcome.Rebellion :
                                f[8] == "2" ? DismissalOutcome.Peaceful : DismissalOutcome.Unknown,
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
                    if (long.TryParse(f[0], out hid) && long.TryParse(f[1], out pid) && hid > 0 && pid > 0 && hid != pid)
                    {
                        PuppetHolds[hid] = new PuppetEmperorHold
                        {
                            HolderKingdomId = hid,
                            PuppetKingdomId = pid,
                            PuppetName = f[2],
                            EmperorId = f.Length > 3 && long.TryParse(f[3], out long emperor) ? emperor : 0,
                            SignedContract = f.Length > 4 && f[4] == "1",
                            LastPrestigeYear = f.Length > 5 && int.TryParse(f[5], out int last) ? last : Date.getCurrentYear()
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
                    if (!long.TryParse(f[0], out kid) || kid <= 0 || !int.TryParse(f[4], out yr) || yr < 0 ||
                        string.IsNullOrEmpty(f[1]) || Array.IndexOf(RankTitles, f[2]) < 0 || Array.IndexOf(Specialties, f[3]) < 0) continue;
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
            UpgradeOldRecords();
        }

        // Old saves omitted some identities. Once a name and an incumbent
        // match, retain that ID even if a later successor has the same name.
        private static void UpgradeOldRecords()
        {
            if (World.world.kingdoms == null || World.world.cities == null || World.world.units == null) return;
            foreach (var hold in PuppetHolds.Values)
            {
                if (hold.EmperorId > 0) continue;
                Actor emperor = Authority.Ruler(World.world.kingdoms.get(hold.PuppetKingdomId));
                if (emperor != null && San(emperor.getName()) == hold.PuppetName) hold.EmperorId = emperor.id;
            }
            var crisis = PendingPlayerCourtCrisis;
            if (crisis != null && crisis.CityId == 0 && CurrentPlot(crisis, World.world.kingdoms.get(crisis.KingdomId),
                out City town, out _)) crisis.CityId = town.id;
            var choice = PendingPlayerHostageChoice;
            if (choice == null || choice.CityId > 0) return;
            Kingdom realm = World.world.kingdoms.get(choice.PuppetKingdomId);
            if (Authority.Ruler(realm)?.id == choice.EmperorId && LiveCity(realm, realm.capital))
                choice.CityId = realm.capital.id;
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            EnsureLoaded();
            // A change of allegiance between annual ticks must survive a save.
            // Never advance a posting's yearly benefit just by saving.
            if (!_deciding && CK3UrgentDecision.Ready && World.world.cities != null && World.world.wars != null)
            {
                MaintainPostings(Date.getCurrentYear(), false);
                PruneCaptives();
            }
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            SaveCustomData cd = World.world.map_stats.custom_data;
            cd.set(KeyCalendar, CK3CourtCalendar.Write(PendingPlayerHostageChoice, LastExamYearByKingdom,
                LastSpringCourtYearByKingdom, CrisisCooldownUntilYear));
            cd.set(KeyPostings, CK3CourtCalendar.WritePostings(Postings));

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
                cd.set(KeyCourtCrises, string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}",
                    ev.KingdomId, San(ev.KingdomName), ev.PlotterActorId, San(ev.PlotterName),
                    San(ev.CityName), ev.Year, San(ev.SummaryZh), ev.CityId, (int)ev.Dismissal));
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
                      .Append(San(h.PuppetName)).Append('|').Append(h.EmperorId).Append('|')
                      .Append(h.SignedContract ? 1 : 0).Append('|').Append(h.LastPrestigeYear);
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
            if (!Authority.Live(captor)) return res;
            EnsureLoaded();
            for (int i = 0; i < Captives.Count; i++)
            {
                CaptiveRecord c = Captives[i];
                if (c != null && c.CaptorKingdomId == captor.id && CurrentCaptive(c)) res.Add(c);
            }
            return res;
        }

        // The engine disbands the garrison on capture. Select a defender
        // beforehand and check their identity and whereabouts again afterwards.
        internal static Actor FindDefendingWarrior(City city)
        {
            if (_deciding || !CK3UrgentDecision.Ready || city == null || !LiveCity(city.kingdom, city)) return null;
            Army army = city.army;
            if (army == null || !army.isAlive() || army.getCity() != city || army.units == null) return null;
            EnsureLoaded();
            if (LocalAdult(city.leader, city) && Present(city.leader, city) && !city.leader.isKing() &&
                !IsActorAlreadyCaptive(city.leader.id)) return null;
            for (int i = 0; i < army.units.Count; i++)
            {
                Actor veteran = army.units[i];
                if (LocalAdult(veteran, city) && Present(veteran, city) && veteran.army == army &&
                    veteran.isWarrior() && !veteran.isKing() && !IsActorAlreadyCaptive(veteran.id)) return veteran;
            }
            return null;
        }

        private static bool Present(Actor actor, City city)
        {
            // actor.city is the actor's registered home even on campaign.
            return actor != null && actor.city == city && !actor.is_inside_boat &&
                actor.current_tile != null && actor.current_tile.zone != null && actor.inOwnCityBorders();
        }

        /// <summary>
        /// Called from CK3WarSystem.HandleFinishCapturePrefix when a city falls during war:
        /// - Logs siege milestone to CK3KingdomArchive
        /// - Probabilistically captures enemy king / city leader / general into captor's royal dungeon
        /// - Checks "Holding the Emperor Hostage" (挟天子以令诸侯) when an Empire/Hegemony/Celestial capital falls!
        /// </summary>
        public static void OnCityCaptured(City city, Kingdom capturer, War war)
        {
            OnCityCaptured(city, capturer, war, FindDefendingWarrior(city));
        }

        internal static void OnCityCaptured(City city, Kingdom capturer, War war, Actor veteran)
        {
            if (_deciding || !CK3UrgentDecision.Ready || city == null || !Authority.Live(capturer) ||
                war == null || World.world.wars == null || World.world.wars.get(war.id) != war || !war.isAlive() ||
                war.hasEnded() || war.isTotalWar() || !CK3WarSystem.IsOccupiedBy(city, capturer, war)) return;
            Kingdom defender = city.kingdom;
            if (defender == capturer || !LiveCity(defender, city) || !war.isInWarWith(capturer, defender)) return;
            EnsureLoaded();
            if (PuppetHolds.TryGetValue(capturer.id, out var oldHold) && oldHold.PuppetKingdomId == defender.id)
                PuppetHolds.Remove(capturer.id);
            if (PuppetHolds.TryGetValue(defender.id, out oldHold) && oldHold.PuppetKingdomId == capturer.id)
                PuppetHolds.Remove(defender.id);
            PruneInvitation();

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

            // Only the two principals may make peace. A siege by an allied
            // participant can produce prisoners but never end the whole war.
            Actor king = Authority.Ruler(defender);
            bool reserve = false;
            if (isCap && Present(king, city) && DirectWar(war, capturer, defender) &&
                !IsActorAlreadyCaptive(king.id) && CanHoldEmperor(capturer, defender))
            {
                bool player = CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == capturer;
                bool waiting = PendingPlayerHostageChoice != null &&
                    (PendingPlayerHostageChoice.HolderKingdomId == capturer.id || PendingPlayerHostageChoice.EmperorId == king.id);
                if (Imperial(defender) && !waiting && (player ? PendingPlayerHostageChoice == null && Authority.MayRule(capturer) :
                    UnityEngine.Random.value < 0.35f))
                {
                    string name = king.getName() ?? defender.name + "天子";
                    if (player)
                    {
                        PendingPlayerHostageChoice = new EmperorHostageChoice
                        {
                            HolderKingdomId = capturer.id, HolderKingdomName = capturer.name,
                            PuppetKingdomId = defender.id, PuppetKingdomName = defender.name,
                            PuppetEmperorName = name, EmperorId = king.id, WarId = war.id, CityId = city.id,
                            Year = Date.getCurrentYear(),
                            SummaryZh = string.Format("我军攻陷{0}都城「{1}」，天子「{2}」仍在城内。奉迎将结束本场战争，天命最多增加 18，领主每年威望 +3。",
                                defender.name, city.name, name)
                        };
                        reserve = true;
                        FlushToMapStats();
                        CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format("攻破{0}都城，可奉迎天子「{1}」。", defender.name, name));
                    }
                    else
                    {
                        _deciding = true;
                        try { reserve = BindPuppetEmperorInternal(capturer, defender, king, war, out _); }
                        finally { _deciding = false; }
                    }
                }
            }
            // One ruler cannot simultaneously be a prisoner and a puppet.
            if (!war.isAlive() || war.hasEnded()) return;
            if (CountCaptivesFor(capturer.id) < MaxCaptivesPerKingdom && UnityEngine.Random.value < (isCap ? 0.65f : 0.30f))
                TryCaptureNotableFromCity(city, defender, capturer, isCap && !reserve, veteran);
        }

        private static void TryCaptureNotableFromCity(City city, Kingdom defender, Kingdom capturer, bool isCap, Actor veteran)
        {
            Actor victim = null;
            string role = "名将";
            int ransom = 35;

            if (isCap && LocalAdult(Authority.Ruler(defender), city) && Present(defender.king, city) &&
                !IsHostedEmperor(defender.king) && !IsActorAlreadyCaptive(defender.king.id))
            {
                victim = defender.king;
                role = CK3UprisingEventSystem.IsUprisingKingdom(defender) ? "叛首" : "君主";
                ransom = 80;
            }
            else if (LocalAdult(city.leader, city) && Present(city.leader, city) && !city.leader.isKing() && !IsActorAlreadyCaptive(city.leader.id))
            {
                victim = city.leader;
                role = (defender.hasKing() && defender.king != null && city.leader.hasClan() && defender.king.hasClan() && city.leader.clan == defender.king.clan)
                    ? "宗室" : "名将";
                ransom = role == "宗室" ? 55 : 40;
            }
            else if (LocalAdult(veteran, city) && Present(veteran, city) && !veteran.isKing() && !IsActorAlreadyCaptive(veteran.id))
            {
                victim = veteran;
                role = "守将";
                ransom = 30;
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

        private enum Disposition { Ransom, Recruit, Execute, Release }

        public static bool TryRansomCaptive(Kingdom captor, long captiveId, out string msg)
        {
            return ResolveCaptive(captor, captiveId, Disposition.Ransom, out msg);
        }

        public static bool TryRecruitCaptive(Kingdom captor, long captiveId, out string msg)
        {
            return ResolveCaptive(captor, captiveId, Disposition.Recruit, out msg);
        }

        public static bool TryExecuteCaptive(Kingdom captor, long captiveId, out string msg)
        {
            return ResolveCaptive(captor, captiveId, Disposition.Execute, out msg);
        }

        public static bool TryReleaseCaptive(Kingdom captor, long captiveId, out string msg)
        {
            return ResolveCaptive(captor, captiveId, Disposition.Release, out msg);
        }

        private static bool ResolveCaptive(Kingdom captor, long captiveId, Disposition action, out string msg)
        {
            CaptiveRecord rec = FindCaptive(captor, captiveId);
            if (rec == null)
            {
                msg = CK3InstitutionSystem.L("找不到可由本国处置的俘虏。", "No captive under your authority.");
                return false;
            }
            Actor actor = World.world.units.get(rec.ActorId);
            Kingdom origin = actor.kingdom;
            _deciding = true;
            try
            {
                int prestige, stress;
                if (action == Disposition.Ransom)
                {
                    Actor payer = Authority.Ruler(origin), recipient = Authority.Ruler(captor);
                    if (payer == null || recipient == null) { msg = "双方须各有在位君主，未收取赎金。"; return false; }
                    int paid = CK3CourtCalendar.Ransom(rec.RansomGold, payer.money, recipient.money);
                    if (paid <= 0) { msg = "对方无力付款或本国私库已满，俘虏仍在天牢。"; return false; }
                    if (!CK3UrgentDecision.TryPay(origin, captor, paid, out msg)) return false;
                    msg = string.Format(CK3InstitutionSystem.L("放还「{0}」，实收赎金 {1} 金。", "Ransomed {0} for {1} gold."), rec.ActorName, paid);
                    prestige = 8;
                    stress = -2;
                }
                else if (action == Disposition.Recruit)
                {
                    if (actor.isKing() || actor == origin.king)
                    {
                        msg = CK3InstitutionSystem.L("在位君主不接受招降。", "A reigning monarch refuses recruitment.");
                        return false;
                    }
                    if (!TransferRecruit(actor, captor, out msg)) return false;
                    msg = string.Format(CK3InstitutionSystem.L("招降「{0}」，已编入{1}军。", "Recruited {0} into the army of {1}."),
                        rec.ActorName, captor.capital.name);
                    prestige = 12;
                    stress = -3;
                }
                else
                {
                    bool execute = action == Disposition.Execute;
                    if (execute)
                    {
                        actor.dieSimpleNone();
                        if (actor.isAlive())
                        {
                            msg = CK3InstitutionSystem.L("未能处决，俘虏仍在天牢。", "Execution failed. The captive remains in custody.");
                            return false;
                        }
                    }
                    int change = AdjustOpinion(captor, origin, execute ? -35 : 20);
                    int gain = CK3UrgentDecision.AdjustMandate(captor, execute && rec.RoleTag == "叛首" ? 6 : 3);
                    msg = string.Format(execute ?
                        CK3InstitutionSystem.L("处决「{0}」，天命 +{1}。", "Executed {0} (+{1} Mandate).") :
                        CK3InstitutionSystem.L("释还「{0}」，天命 +{1}。", "Released {0} (+{1} Mandate)."), rec.ActorName, gain);
                    if (change != 0) msg += string.Format(CK3InstitutionSystem.L(" 与{0}君主好感 {1:+#;-#;0}。", " Opinion with {0}: {1:+#;-#;0}."),
                        origin.name, change);
                    prestige = execute ? 18 : 15;
                    stress = execute ? 6 : -6;
                }
                Captives.Remove(rec);
                return Commit(captor, prestige, stress, msg);
            }
            finally { _deciding = false; }
        }

        private static int AdjustOpinion(Kingdom a, Kingdom b, int amount)
        {
            Actor first = Authority.Ruler(a), second = Authority.Ruler(b);
            if (first == null || second == null) return 0;
            int before = CK3PersonalDiplomacySystem.GetRecord(first, second, false)?.SwayBonus ?? 0;
            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(a, b, amount);
            return (CK3PersonalDiplomacySystem.GetRecord(first, second, false)?.SwayBonus ?? before) - before;
        }

        private static bool TransferRecruit(Actor actor, Kingdom captor, out string msg)
        {
            City capital = captor.capital;
            City former = actor.city;
            if (!LiveCity(captor, capital) || CK3WarSystem.IsCityOccupied(capital) ||
                !LiveCity(actor.kingdom, former) || !CanEnlist(capital, actor) ||
                capital.countWarriors() >= capital.getMaxWarriors())
            {
                msg = "都城须未失守、有兵额，且俘虏符合当地征兵条件。";
                return false;
            }
            bool wasLeader = former.leader == actor, wasWarrior = actor.isWarrior();
            Army oldArmy = actor.army;
            // joinCity handles both allegiance and the previous city's leader slot.
            if (wasWarrior || actor.hasArmy()) actor.stopBeingWarrior();
            actor.joinCity(capital);
            if (actor.city == capital && actor.kingdom == captor && Enlist(capital, actor))
            {
                msg = string.Empty;
                return true;
            }
            if (actor.city != former) actor.joinCity(former);
            if (actor.city == former && actor.kingdom == former.kingdom)
            {
                if (wasLeader && former.leader == null) former.setLeader(actor, false);
                if (wasWarrior && !actor.isWarrior()) former.tryToMakeWarrior(actor);
                if (oldArmy != null && oldArmy.isAlive() && oldArmy.getCity() == former) actor.setArmy(oldArmy);
                msg = "未能编入军队，俘虏仍在天牢。";
            }
            else msg = "转籍未能完成，原俘虏已不在原籍。";
            return false;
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
            return !_deciding && CK3UrgentDecision.Ready && World.world.cities != null && Authority.MayRule(k);
        }

        private static bool LiveCity(Kingdom realm, City city)
        {
            return Authority.Live(realm) && city != null && city.data != null && city.isAlive() && !city.isRekt() &&
                city.kingdom == realm && World.world.cities != null && World.world.cities.get(city.id) == city;
        }

        private static bool LocalAdult(Actor actor, City city)
        {
            return actor != null && actor.data != null && actor.asset != null && !actor.asset.is_boat &&
                actor.city == city && actor.kingdom == city.kingdom && actor.isAlive() && !actor.isRekt() &&
                World.world.units.get(actor.id) == actor && actor.isAdult();
        }

        private static bool Commit(Kingdom k, int prestige, int stress, string message)
        {
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (CK3LordPlaySystem.IsActive && Authority.MayRule(k))
                CK3LordPlaySystem.ApplyVassalActionDelta(prestige, stress, message, message);
            return true;
        }

        private static bool CurrentCaptive(CaptiveRecord rec)
        {
            if (rec == null || rec.ActorId <= 0 || World.world == null || World.world.units == null) return false;
            Actor a = World.world.units.get(rec.ActorId);
            return a != null && a.data != null && !a.isRekt() && a.isAlive() && Authority.Live(a.kingdom) &&
                a.kingdom.id == rec.OriginKingdomId && (a.city == null || LiveCity(a.kingdom, a.city)) &&
                PendingPlayerHostageChoice?.EmperorId != a.id && !IsHostedEmperor(a);
        }

        private static int CountCaptivesFor(long captorId)
        {
            int c = 0;
            for (int i = 0; i < Captives.Count; i++)
                if (Captives[i] != null && Captives[i].CaptorKingdomId == captorId && CurrentCaptive(Captives[i])) c++;
            return c;
        }

        private static bool IsActorAlreadyCaptive(long actorId)
        {
            if (PendingPlayerHostageChoice?.EmperorId == actorId) return true;
            for (int i = 0; i < Captives.Count; i++)
                if (Captives[i] != null && Captives[i].ActorId == actorId && CurrentCaptive(Captives[i])) return true;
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
            CourtCrisisEvent ev = PendingPlayerCourtCrisis;
            if (ev == null || _deciding || (uint)choice > 2 || !CK3UrgentDecision.Ready || World.world.cities == null ||
                !ReferenceEquals(_loaded, World.world.map_stats))
            {
                msg = CK3InstitutionSystem.L("当前无可执行的朝局裁决。", "No court crisis to resolve.");
                return false;
            }
            Kingdom k = World.world.kingdoms.get(ev.KingdomId);
            if (Authority.Live(k) && !CanRule(k)) { msg = "当前无法替该国裁决。"; return false; }
            if (!CurrentPlot(ev, k, out City city, out Actor plotter))
            {
                PendingPlayerCourtCrisis = null;
                FlushToMapStats();
                msg = "城邑或权臣归属已改变，原案作废，未扣费。";
                return false;
            }
            if (CK3WarSystem.IsCityOccupied(city) || IsActorAlreadyCaptive(plotter.id))
            {
                msg = "城邑失守或权臣被俘，暂不可处置。";
                return false;
            }
            _deciding = true;
            try
            {
                int prestige, stress;
                if (choice == 0)
                {
                    Actor ruler = Authority.Ruler(k);
                    if (ruler == null || ruler.money < 40 || plotter.money > 99959)
                    {
                        msg = "须有在位君主，私库至少 40 金且权臣能全额收取。未扣费。";
                        return false;
                    }
                    if (!CK3CourtFunds.Transfer(ruler, plotter, 40, false))
                    {
                        msg = "赏银未能送达，私库未动。权臣仍在观望。";
                        return false;
                    }
                    msg = string.Format(CK3InstitutionSystem.L("赐银 40 金，权臣「{0}」暂息反心。", "Paid {0} 40 gold. Coup averted."), ev.PlotterName);
                    prestige = -10;
                    stress = -4;
                }
                else if (choice == 1)
                {
                    if (ev.Dismissal == DismissalOutcome.Unknown)
                        ev.Dismissal = UnityEngine.Random.value < 0.60f ? DismissalOutcome.Peaceful : DismissalOutcome.Rebellion;
                    if (ev.Dismissal == DismissalOutcome.Peaceful)
                    {
                        city.removeLeader();
                        if (city.leader == plotter)
                        {
                            msg = "权臣同意罢官，尚未收回官印，可再次派人前往。";
                            FlushToMapStats();
                            return false;
                        }
                        if (plotter.hasArmy() || plotter.isWarrior()) plotter.stopBeingWarrior();
                        plotter.setProfession(UnitProfession.Unit, true);
                        int gain = CK3UrgentDecision.AdjustMandate(k, 10);
                        msg = string.Format(CK3InstitutionSystem.L("收回「{0}」的官印，解除其城主之职，天命 +{1}。",
                            "Removed {0} as governor (+{1} Mandate)."), ev.PlotterName, gain);
                        prestige = 30;
                        stress = -8;
                    }
                    else
                    {
                        if (!SpawnPlotterRebellion(k, city, plotter, ev.PlotterName, out msg))
                        {
                            if (city.kingdom != k) PendingPlayerCourtCrisis = null;
                            else msg += " 再试削权仍会引发内战。";
                            FlushToMapStats();
                            return false;
                        }
                        prestige = 10;
                        stress = 12;
                    }
                }
                else
                {
                    plotter.dieSimpleNone();
                    if (plotter.isAlive()) { msg = "处决未能生效，危机仍待裁决。"; return false; }
                    int gain = CK3UrgentDecision.AdjustMandate(k, 6);
                    if (k.cities != null)
                        foreach (City c in k.cities)
                            if (LiveCity(k, c)) CK3UprisingEventSystem.AdjustCityUnrest(c, 10);
                    msg = string.Format(CK3InstitutionSystem.L("处决「{0}」，天命 +{1}，全境每城动荡最多增加 10。",
                        "Executed {0} (+{1} Mandate, up to +10 unrest per city)."), ev.PlotterName, gain);
                    prestige = 15;
                    stress = 8;
                }
                PendingPlayerCourtCrisis = null;
                CrisisCooldownUntilYear[k.id] = Date.getCurrentYear() + 7;
                return Commit(k, prestige, stress, msg);
            }
            finally { _deciding = false; }
        }

        private static bool CurrentPlot(CourtCrisisEvent ev, Kingdom realm, out City city, out Actor plotter)
        {
            plotter = ev.PlotterActorId > 0 ? World.world.units.get(ev.PlotterActorId) : null;
            city = plotter?.city;
            return LiveCity(realm, city) && realm.countCities() > 1 && city != realm.capital && city.leader == plotter &&
                LocalAdult(plotter, city) && !plotter.isKing() &&
                (ev.CityId > 0 ? ev.CityId == city.id : San(city.name) == ev.CityName);
        }

        private static bool SpawnPlotterRebellion(Kingdom liege, City city, Actor plotter, string plotterName, out string msg)
        {
            WarTypeAsset type = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            if (World.world.wars == null || type == null || type.total_war)
            {
                msg = "战争系统尚未就绪，权臣未能起兵。";
                return false;
            }
            Kingdom rebel = city.makeOwnKingdom(plotter, pRebellion: true, pFellApart: false);
            if (!Authority.Live(rebel) || rebel == liege || city.kingdom != rebel || plotter.kingdom != rebel)
            {
                msg = city.kingdom == liege ? "权臣未能割据建国。" : "城邑已经脱离本国，权臣未能成军。";
                return false;
            }

            // Patch_WarManager_NewWar assumes the vanilla rebel is defending.
            // This event instead creates an attacking rebel kingdom.
            bool wasRebel = CK3UprisingEventSystem.IsUprisingKingdom(liege);
            War war = World.world.wars.newWar(rebel, liege, type);
            if (!wasRebel && CK3UprisingEventSystem.IsUprisingKingdom(liege)) liege.data.set("ck3_is_uprising", false);
            if (!DirectWar(war, rebel, liege) || war.main_attacker != rebel)
            {
                msg = city.name + "已脱离本国，但未能发起内战。";
                return false;
            }
            CK3UprisingEventSystem.MarkAsUprisingKingdom(rebel);
            rebel.setName(plotterName + "叛军", pTrack: false);
            CK3TributarySystem.RegisterFeudalWar(war.id, CK3TributarySystem.FeudalWarUprising);
            msg = string.Format(CK3InstitutionSystem.L("权臣「{0}」据{1}起兵，内战已开始。", "{0} started a civil war in {1}."), plotterName, city.name);
            CK3KingdomArchive.RecordMilestone(liege.id, "政变", msg, rebel.id, rebel.name);
            return true;
        }

        // =====================================================================
        // 3. Holding the Emperor Hostage (挟天子以令诸侯)
        // =====================================================================

        private static bool DirectWar(War war, Kingdom holder, Kingdom puppet)
        {
            return war != null && World.world.wars != null && World.world.wars.get(war.id) == war && war.isAlive() &&
                !war.hasEnded() && !war.isTotalWar() && ((war.main_attacker == holder && war.main_defender == puppet) ||
                (war.main_attacker == puppet && war.main_defender == holder));
        }

        private static bool Imperial(Kingdom realm)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(realm);
            return info != null && (info.Gov == CK3InstitutionSystem.GovCelestial || info.Tier >= CK3InstitutionSystem.TierEmpire);
        }

        private static bool CurrentHostage(EmperorHostageChoice choice, Kingdom holder, Kingdom puppet, War war)
        {
            if (choice == null || !Authority.Live(holder) || !Authority.Live(puppet) || holder == puppet ||
                !DirectWar(war, holder, puppet) || choice.WarId != war.id || choice.HolderKingdomId != holder.id ||
                choice.PuppetKingdomId != puppet.id || !LiveCity(puppet, puppet.capital) ||
                (choice.CityId > 0 && choice.CityId != puppet.capital.id) ||
                !CK3WarSystem.IsOccupiedBy(puppet.capital, holder, war)) return false;
            Actor emperor = Authority.Ruler(puppet);
            return emperor != null && emperor.id == choice.EmperorId && Imperial(puppet) && Present(emperor, puppet.capital) &&
                CanHoldEmperor(holder, puppet);
        }

        private static void PruneInvitation()
        {
            var choice = PendingPlayerHostageChoice;
            if (choice != null && !CurrentHostage(choice, World.world.kingdoms.get(choice.HolderKingdomId),
                World.world.kingdoms.get(choice.PuppetKingdomId), World.world.wars.get(choice.WarId)))
                PendingPlayerHostageChoice = null;
        }

        // Read-only, including during war processing. A stale choice must never
        // put the automatic settlement of an unrelated war on hold.
        internal static bool AwaitsHostageDecision(War war)
        {
            var choice = PendingPlayerHostageChoice;
            if (choice == null || war == null || choice.WarId != war.id || !CK3LordPlaySystem.IsActive ||
                World.world == null || !ReferenceEquals(_loaded, World.world.map_stats) || World.world.kingdoms == null) return false;
            Kingdom holder = World.world.kingdoms.get(choice.HolderKingdomId);
            return Authority.MayRule(holder) && CurrentHostage(choice, holder, World.world.kingdoms.get(choice.PuppetKingdomId), war);
        }

        private static bool CurrentHold(PuppetEmperorHold hold, out Kingdom holder, out Kingdom puppet)
        {
            holder = World.world.kingdoms.get(hold.HolderKingdomId);
            puppet = World.world.kingdoms.get(hold.PuppetKingdomId);
            if (!Authority.Live(holder) || !Authority.Live(puppet) || holder == puppet) return false;
            Actor emperor = Authority.Ruler(puppet);
            if (emperor == null || (hold.EmperorId > 0 ? emperor.id != hold.EmperorId :
                San(emperor.getName()) != hold.PuppetName)) return false;
            return CK3WarSystem.FindActiveWar(holder, puppet) == null;
        }

        private static bool CanHoldEmperor(Kingdom holder, Kingdom puppet)
        {
            foreach (var hold in PuppetHolds.Values)
                if ((hold.HolderKingdomId == holder.id || hold.PuppetKingdomId == puppet.id) &&
                    CurrentHold(hold, out _, out _)) return false;
            return true;
        }

        private static bool IsHostedEmperor(Actor actor)
        {
            if (actor.kingdom.king != actor) return false;
            foreach (var hold in PuppetHolds.Values)
                if (hold.PuppetKingdomId == actor.kingdom.id && CurrentHold(hold, out _, out _)) return true;
            return false;
        }

        internal static object EmperorHoldToken(Kingdom k)
        {
            if (!Authority.Live(k)) return null;
            EnsureLoaded();
            return PuppetHolds.TryGetValue(k.id, out var hold) && CurrentHold(hold, out _, out _) ? hold : null;
        }

        public static bool IsHoldingPuppetEmperor(Kingdom k, out string puppetName)
        {
            PuppetEmperorHold hold = EmperorHoldToken(k) as PuppetEmperorHold;
            puppetName = hold?.PuppetName ?? string.Empty;
            return hold != null;
        }

        public static bool AcceptHostageEmperor(out string msg)
        {
            return DecideEmperor(true, out msg);
        }

        public static bool DeclineHostageEmperor(out string msg)
        {
            return DecideEmperor(false, out msg);
        }

        private static bool DecideEmperor(bool accept, out string msg)
        {
            EmperorHostageChoice choice = PendingPlayerHostageChoice;
            if (choice == null || _deciding || !CK3UrgentDecision.Ready || !ReferenceEquals(_loaded, World.world.map_stats) ||
                World.world.wars == null || World.world.cities == null)
            {
                msg = CK3InstitutionSystem.L("当前无可裁决的奉迎事宜。", "No hostage decision available.");
                return false;
            }
            Kingdom holder = World.world.kingdoms.get(choice.HolderKingdomId);
            Kingdom puppet = World.world.kingdoms.get(choice.PuppetKingdomId);
            if (Authority.Live(holder) && !CanRule(holder)) { msg = "当前无法替该国裁决。"; return false; }
            CK3WarSystem.EnsureLoaded();
            War war = World.world.wars.get(choice.WarId);
            if (!CurrentHostage(choice, holder, puppet, war))
            {
                PendingPlayerHostageChoice = null;
                FlushToMapStats();
                msg = "帝位、战局或都城占领已有变化，旧诏作废。";
                return false;
            }

            _deciding = true;
            try
            {
                if (!accept)
                {
                    PendingPlayerHostageChoice = null;
                    FlushToMapStats();
                    CK3WarSystem.ResumeAfterHostageDecision(choice);
                    msg = string.Format(CK3InstitutionSystem.L("放弃奉迎「{0}」，战事按原战分结算。",
                        "Declined {0}. Normal warscore rules apply."), choice.PuppetEmperorName);
                    return true;
                }
                if (!BindPuppetEmperorInternal(holder, puppet, Authority.Ruler(puppet), war, out msg))
                {
                    // Failed peace can be retried. A succession during a
                    // completed peace leaves no war to resume or retry.
                    if (!war.isAlive() || war.hasEnded())
                    {
                        PendingPlayerHostageChoice = null;
                        FlushToMapStats();
                    }
                    return false;
                }
                PendingPlayerHostageChoice = null;
                return Commit(holder, 50, -10, msg);
            }
            finally { _deciding = false; }
        }

        public static bool ReleasePuppetEmperor(Kingdom k, out string msg)
        {
            if (!CanRule(k)) { msg = "当前不能代该国归政。"; return false; }
            PuppetEmperorHold hold = EmperorHoldToken(k) as PuppetEmperorHold;
            if (hold == null)
            {
                msg = CK3InstitutionSystem.L("当前并未奉迎在位天子。", "No reigning puppet emperor.");
                return false;
            }
            Kingdom puppet = World.world.kingdoms.get(hold.PuppetKingdomId);
            _deciding = true;
            try
            {
                // A later pact may have exactly the same terms. Any replacement
                // through SetLiegeFields invalidates the original signature.
                puppet.data.get(KeyHostageContract, out bool original, false);
                bool release = hold.SignedContract && original && CK3TributarySystem.GetHegemon(puppet) == k &&
                    CK3TributarySystem.GetVassalKind(puppet) == CK3TributarySystem.KindTributary &&
                    CK3TributarySystem.GetObligation(puppet) == CK3TributarySystem.ObligationLenient;
                if (release && (!CK3TributarySystem.GodReleaseTributary(puppet) || CK3TributarySystem.GetHegemon(puppet) == k))
                {
                    msg = "附庸契约未能解除，归政尚未完成。";
                    return false;
                }
                // Early saves could also have the same emperor in a dungeon.
                long emperorId = hold.EmperorId > 0 ? hold.EmperorId : puppet.king.id;
                Captives.RemoveAll(rec => rec.ActorId == emperorId);
                PuppetHolds.Remove(k.id);
                FlushToMapStats();
                CK3InstitutionSystem.NotifyExternalStateChanged();
                msg = string.Format(CK3InstitutionSystem.L("已归政于天子「{0}」。", "Restored emperor {0}."), hold.PuppetName);
                if (release) msg += CK3InstitutionSystem.L("奉迎时签订的契约已经解除。", " The associated pact ended.");
                return true;
            }
            finally { _deciding = false; }
        }

        private static bool BindPuppetEmperorInternal(Kingdom holder, Kingdom puppet, Actor emperor, War war, out string msg)
        {
            City palace = puppet.capital;
            bool player = CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == holder;
            Actor issuer = player ? Authority.Ruler(holder) : null;
            World.world.wars.endWar(war, WarWinner.Peace);
            if (war.isAlive() && !war.hasEnded())
            {
                msg = CK3InstitutionSystem.L("停战未能生效，尚未奉迎天子。", "Peace failed. No emperor was taken.");
                return false;
            }
            CK3WarSystem.CleanupWarOccupations(war);
            if (!Authority.Live(holder) || Authority.Ruler(puppet) != emperor || !CanHoldEmperor(holder, puppet) ||
                (player && (!CK3LordPlaySystem.IsActive || !Authority.MayRule(holder) || Authority.Ruler(holder) != issuer)) ||
                !LiveCity(puppet, palace) || palace != puppet.capital || !Present(emperor, palace) ||
                CK3WarSystem.FindActiveWar(holder, puppet) != null)
            {
                msg = "本场战事已结束，但帝位或战局已变，未能奉迎。";
                return false;
            }
            // A hostage arrangement is separate from vassalage. Preserve any
            // earlier pact, including one under a third sovereign.
            bool signed = CanSignPact(holder, puppet) &&
                CK3TributarySystem.BindVassal(holder, puppet, CK3TributarySystem.KindTributary, CK3TributarySystem.ObligationLenient);
            if (signed) puppet.data.set(KeyHostageContract, true);
            string name = emperor.getName() ?? puppet.name + "天子";
            Captives.RemoveAll(rec => rec.ActorId == emperor.id);
            PuppetHolds[holder.id] = new PuppetEmperorHold
            {
                HolderKingdomId = holder.id, PuppetKingdomId = puppet.id, PuppetName = name,
                EmperorId = emperor.id, SignedContract = signed, LastPrestigeYear = Date.getCurrentYear()
            };
            int gain = CK3UrgentDecision.AdjustMandate(holder, 18);
            CK3KingdomArchive.RecordMilestone(holder.id, "挟天子",
                string.Format("奉迎 {0} 天子「{1}」，挟天子以令诸侯！", puppet.name, name), puppet.id, puppet.name);
            CK3KingdomArchive.RecordMilestone(puppet.id, "挟天子",
                string.Format("天子「{0}」为 {1} 奉迎挟持，大权旁落。", name, holder.name), holder.id, holder.name);
            msg = string.Format(CK3InstitutionSystem.L("停战奉迎天子「{0}」，天命 +{1}，领主每年威望 +3。",
                "Made peace and received emperor {0} (+{1} Mandate, +3 Prestige per year)."), name, gain);
            if (signed) msg += CK3InstitutionSystem.L("另签宽松附庸契约。", " A lenient vassal pact was signed.");
            if (!CK3LordPlaySystem.IsActive || CK3LordPlaySystem.GetPlayerKingdom() != holder)
            {
                FlushToMapStats();
                CK3InstitutionSystem.NotifyExternalStateChanged();
            }
            return true;
        }

        private static bool CanSignPact(Kingdom holder, Kingdom puppet)
        {
            if (CK3TributarySystem.GetHegemon(puppet) != null || CK3TributarySystem.IsInRealmOf(holder, puppet)) return false;
            // BindVassal brings the entire subordinate realm into its new
            // sovereign's alliance, including by leaving unrelated alliances.
            if (puppet.hasAlliance() || World.world.kingdoms.list == null) return false;
            if (CK3TributarySystem.CountTributaries(puppet) == 0) return true;
            foreach (Kingdom member in World.world.kingdoms.list)
                if (Authority.Live(member) && member.hasAlliance() && CK3TributarySystem.IsInRealmOf(member, puppet))
                    return false;
            return true;
        }

        // =====================================================================
        // 4. Imperial Examinations Talent Pool & Spring Court (科举与春季朝会)
        // =====================================================================

        internal static bool TryGetResidentScholar(Kingdom k, City city, out ExamScholar scholar, out int throughYear)
        {
            scholar = null;
            throughYear = 0;
            if (!LiveCity(k, city)) return false;
            EnsureLoaded();
            if (!Postings.TryGetValue(city.id, out CourtPosting post) || post.KingdomId != k.id ||
                Date.getCurrentYear() > post.ThroughYear) return false;
            scholar = post.Scholar;
            throughYear = post.ThroughYear;
            return true;
        }

        internal static bool CanReceiveScholar(Kingdom k, City city)
        {
            return LiveCity(k, city) && !CK3WarSystem.IsCityOccupied(city) && !TryGetResidentScholar(k, city, out _, out _);
        }

        public static List<ExamScholar> GetExamScholars(Kingdom k)
        {
            List<ExamScholar> res = new List<ExamScholar>(MaxScholarsPerKingdom);
            if (!Authority.Live(k)) return res;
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
            if (!Authority.Live(k)) return false;
            EnsureLoaded();
            return !LastExamYearByKingdom.TryGetValue(k.id, out int last) || Date.getCurrentYear() > last;
        }

        public static bool CanHoldSpringCourtThisYear(Kingdom k)
        {
            if (!Authority.Live(k)) return false;
            EnsureLoaded();
            return !LastSpringCourtYearByKingdom.TryGetValue(k.id, out int last) || Date.getCurrentYear() > last;
        }

        public static bool TryHoldExamNow(Kingdom k, out string msg)
        {
            if (!CanRule(k)) { msg = "请以本国在位领主身份开科。"; return false; }
            if (!CanHoldExamThisYear(k)) { msg = "本年已经开科。"; return false; }
            if (ExamPools.TryGetValue(k.id, out var pool) && CK3CourtCalendar.ExamSeats(pool.Count) == 0)
            {
                msg = "候任名额已满，请先外放进士。";
                return false;
            }
            Actor ruler = Authority.Ruler(k);
            if (ruler == null) { msg = "君位空悬，无法动用私库。"; return false; }
            if (ruler.money < 30)
            {
                msg = string.Format(CK3InstitutionSystem.L("开科需 30 金，君主私库现有 {0} 金。", "Need 30 gold for an examination. Treasury holds {0}."), ruler.money);
                return false;
            }
            _deciding = true;
            try
            {
                int added = 0, year = Date.getCurrentYear();
                if (!CK3CourtFunds.Settle(ruler, -30, () => Authority.MayRule(k) && Date.getCurrentYear() == year &&
                    CanHoldExamThisYear(k) && (added = GenerateExamScholarsFor(k, year)) > 0))
                {
                    msg = "本次未能录取进士，未扣金。";
                    return false;
                }
                msg = string.Format(CK3InstitutionSystem.L("殿试放榜，录取 {0} 名进士，私库支出 30 金。",
                    "Recruited {0} scholars for 30 gold."), added);
                return Commit(k, 12, -4, msg);
            }
            finally { _deciding = false; }
        }

        public static bool TryAppointScholarToCity(Kingdom k, int idx, City targetCity, out string msg)
        {
            if (!CanRule(k)) { msg = "请以本国领主身份委任进士。"; return false; }
            EnsureLoaded();
            if (!ExamPools.TryGetValue(k.id, out var pool) || idx < 0 || idx >= pool.Count)
            {
                msg = CK3InstitutionSystem.L("该进士名额无效或已被委派。", "Scholar slot unavailable.");
                return false;
            }
            City city = targetCity ?? FindHighestUnrestCity(k);
            if (!CanReceiveScholar(k, city))
            {
                msg = "任所须为本国未失守且尚无驻学进士的城邑。";
                return false;
            }

            _deciding = true;
            try
            {
                int year = Date.getCurrentYear();
                ExamScholar scholar = pool[idx];
                var post = new CourtPosting { KingdomId = k.id, Scholar = scholar, Start = year, LastYear = year };
                Postings[city.id] = post;
                pool.RemoveAt(idx);
                int eased = EaseUnrest(city, 18);
                int paid = CreditOfficial(k, city, 20, out Actor recipient);
                int mandate = CK3UrgentDecision.AdjustMandate(k, 4);
                msg = string.Format(CK3InstitutionSystem.L("派{0}「{1}」驻{2}官学至 {3} 年，动荡 −{4}，天命 +{5}。",
                    "Posted {0} {1} to the academy in {2} through year {3}. Unrest −{4}, Mandate +{5}."),
                    scholar.RankTitle, scholar.Name, city.name, post.ThroughYear, eased, mandate);
                if (paid > 0) msg += string.Format(CK3InstitutionSystem.L(" {0}得 {1} 金。", " {0} received {1} gold."), recipient.getName(), paid);
                return Commit(k, 10, -3, msg);
            }
            finally { _deciding = false; }
        }

        private static int CreditOfficial(Kingdom k, City city, int amount, out Actor recipient)
        {
            recipient = LocalAdult(city.leader, city) ? city.leader : Authority.Ruler(k);
            if (recipient == null) return 0;
            int before = recipient.money;
            int grant = Math.Min(amount, 99999 - before);
            if (grant <= 0) return 0;
            return CK3CourtFunds.Award(recipient, grant) ? grant : 0;
        }

        private static int EaseUnrest(City city, int limit)
        {
            int before = CK3UprisingEventSystem.GetCityUnrest(city);
            if (before == 0) return 0;
            CK3UprisingEventSystem.AdjustCityUnrest(city, -limit);
            return before - CK3UprisingEventSystem.GetCityUnrest(city);
        }

        private static void MaintainPostings(int year, bool annual)
        {
            if (Postings.Count == 0) return;
            _rmHoldsScratch.Clear();
            foreach (var pair in Postings)
            {
                CourtPosting post = pair.Value;
                Kingdom k = World.world.kingdoms.get(post.KingdomId);
                City city = World.world.cities.get(pair.Key);
                if (!LiveCity(k, city) || year > post.ThroughYear)
                {
                    _rmHoldsScratch.Add(pair.Key);
                    continue;
                }
                if (!annual || !post.Advance(year) || CK3WarSystem.IsCityOccupied(city)) continue;
                switch (post.Scholar.Specialty)
                {
                    case "治世": EaseUnrest(city, 3); break;
                    case "理政": CreditOfficial(k, city, 4, out _); break;
                    case "统兵": RecruitLocal(k, city, 1); break;
                }
            }
            foreach (long id in _rmHoldsScratch) Postings.Remove(id);
        }

        internal static int ReliefWheat(Kingdom k)
        {
            return k != null && CK3ScriptWorkshop.HasEdition(k.getLanguage(), 3) ? 12 : 8;
        }

        public static bool TryHoldSpringCourt(Kingdom k, int ministryChoice, out string msg)
        {
            if (!CanRule(k) || (uint)ministryChoice > 2) { msg = "当前不能代该国议政。"; return false; }
            int curYear = Date.getCurrentYear();
            if (!CanHoldSpringCourtThisYear(k))
            {
                msg = CK3InstitutionSystem.L("今年春季朝会已举行，请待来年再开朝议。", "Spring Court already held this year.");
                return false;
            }
            _deciding = true;
            try
            {
                if (ministryChoice == 0)
                {
                    int served = 0, eased = 0, grain = 0;
                    int wheat = ReliefWheat(k);
                    if (k.cities != null)
                    {
                        foreach (City city in k.cities)
                        {
                            if (!LiveCity(k, city) || CK3WarSystem.IsCityOccupied(city)) continue;
                            int unrest = EaseUnrest(city, 10);
                            // The native call returns the stockpile balance, not the amount added.
                            int before = city.getResourcesAmount("wheat");
                            city.addResourcesToRandomStockpile("wheat", wheat);
                            int received = Math.Max(0, city.getResourcesAmount("wheat") - before);
                            if (unrest == 0 && received == 0) continue;
                            served++;
                            grain += received;
                            eased += unrest;
                        }
                    }
                    if (served == 0) { msg = "本次未能减轻动荡或补粮，仍可改议其他政令。"; return false; }
                    msg = string.Format(CK3InstitutionSystem.L("户部赈济 {0} 城，合计动荡 −{1}，小麦入仓 {2}。",
                        "Relief reached {0} cities. Total unrest −{1}, wheat +{2}."), served, eased, grain);
                }
                else if (ministryChoice == 1)
                {
                    int raised = RecruitLocal(k, k.capital, 4);
                    if (raised == 0) { msg = "都城须未失守，有兵额且有合资格的成年居民。仍可改议其他政令。"; return false; }
                    msg = string.Format(CK3InstitutionSystem.L("兵部在都城征募 {0} 人，已编入军队。", "Enlisted {0} capital residents."), raised);
                }
                else
                {
                    int grant = CK3UrgentDecision.AdjustMandate(k, 6);
                    CK3KingdomArchive.RecordMilestone(k.id, "修史",
                        string.Format("第 {0} 年春季大朝会，礼部纂修国史宣德，四海归心。", curYear));
                    msg = string.Format(CK3InstitutionSystem.L("礼部纂修国史，天命 +{0}。", "Compiled the annals (+{0} Mandate)."), grant);
                }
                LastSpringCourtYearByKingdom[k.id] = curYear;
                return Commit(k, 10, -4, msg);
            }
            finally { _deciding = false; }
        }

        private static int GenerateExamScholarsFor(Kingdom k, int year)
        {
            if (!ExamPools.TryGetValue(k.id, out var pool))
            {
                pool = new List<ExamScholar>(MaxScholarsPerKingdom);
                ExamPools[k.id] = pool;
            }
            int seats = CK3CourtCalendar.ExamSeats(pool.Count);
            for (int r = 0; r < seats; r++)
            {
                pool.Add(new ExamScholar
                {
                    Name = ScholarSurnames[UnityEngine.Random.Range(0, ScholarSurnames.Length)] +
                        ScholarGivenNames[UnityEngine.Random.Range(0, ScholarGivenNames.Length)],
                    RankTitle = RankTitles[r],
                    Specialty = Specialties[(r + year % Specialties.Length) % Specialties.Length],
                    Year = year
                });
            }
            if (seats > 0) LastExamYearByKingdom[k.id] = year;
            return seats;
        }

        // =====================================================================
        // Yearly Tick (O(Kingdoms) lightweight court drama pulse)
        // =====================================================================

        private static readonly List<long> _rmHoldsScratch = new List<long>(8);

        private static void PruneCaptives()
        {
            for (int i = Captives.Count - 1; i >= 0; i--)
            {
                CaptiveRecord c = Captives[i];
                Kingdom captor = c != null ? World.world.kingdoms.get(c.CaptorKingdomId) : null;
                if (!Authority.Live(captor) || !CurrentCaptive(c)) Captives.RemoveAt(i);
            }
        }

        public static void YearlyTick()
        {
            if (_deciding || !CK3UrgentDecision.Ready || World.world.kingdoms.list == null ||
                World.world.cities == null || World.world.wars == null) return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            if (playerK != null && !Authority.MayRule(playerK)) playerK = null;

            CK3WarSystem.EnsureLoaded();
            MaintainPostings(curYear, true);
            PruneCaptives();

            // 2. Maintain Puppet Emperor Holds (+3 yearly prestige for player holder; prune dead holders/puppets)
            if (PuppetHolds.Count > 0)
            {
                _rmHoldsScratch.Clear();
                foreach (KeyValuePair<long, PuppetEmperorHold> kv in PuppetHolds)
                {
                    PuppetEmperorHold h = kv.Value;
                    if (!CurrentHold(h, out Kingdom hk, out Kingdom pk))
                    {
                        _rmHoldsScratch.Add(kv.Key);
                        continue;
                    }
                    if (h.EmperorId <= 0) h.EmperorId = pk.king.id;
                    if (curYear > h.LastPrestigeYear)
                    {
                        h.LastPrestigeYear = curYear;
                        if (hk == playerK) CK3LordPlaySystem.ApplyVassalActionDelta(3, 0, string.Empty, string.Empty);
                    }
                }
                for (int i = 0; i < _rmHoldsScratch.Count; i++) PuppetHolds.Remove(_rmHoldsScratch[i]);
            }

            // 3. Prune stale pending player modals
            if (PendingPlayerCourtCrisis != null)
            {
                Kingdom ck = World.world.kingdoms.get(PendingPlayerCourtCrisis.KingdomId);
                if (!CurrentPlot(PendingPlayerCourtCrisis, ck, out _, out _)) PendingPlayerCourtCrisis = null;
            }
            PruneInvitation();

            // 4. Per-kingdom: Auto 3-year Imperial Exams for Celestial/Administrative + Low-Mandate Court Crisis check
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (!Authority.Live(k)) continue;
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
                        // A repeated annual stage must not reroll this year's
                        // chance. A real crisis extends the cooldown below.
                        CrisisCooldownUntilYear[k.id] = curYear + 1;
                        float chance = Mathf.Clamp01((55f - info.Mandate) / 80f) * 0.25f;
                        if (UnityEngine.Random.value < chance)
                        {
                            City plotCity = FindNonCapitalCity(k);
                            if (plotCity != null)
                            {
                                Actor plotter = plotCity.leader;
                                string pName = plotter.getName() ?? plotCity.name + "镇守";
                                PendingPlayerCourtCrisis = new CourtCrisisEvent
                                {
                                    KingdomId = k.id,
                                    KingdomName = k.name,
                                    PlotterActorId = plotter.id,
                                    CityId = plotCity.id,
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
                if (LiveCity(k, c) && c != k.capital && !CK3WarSystem.IsCityOccupied(c) &&
                    LocalAdult(c.leader, c) && !c.leader.isKing() && !IsActorAlreadyCaptive(c.leader.id)) return c;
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
                if (!CanReceiveScholar(k, c)) continue;
                int u = CK3UprisingEventSystem.GetCityUnrest(c);
                if (u > bestU) { bestU = u; best = c; }
            }
            return best;
        }

        private static bool CanEnlist(City city, Actor actor)
        {
            return World.world.armies != null && city.status != null && actor.asset != null && !actor.asset.is_boat &&
                actor.equipment != null && actor.isAdult() && !actor.isKing() &&
                (city.army == null || !city.army.isAlive() || city.army.getCity() == city) &&
                city.checkCanMakeWarrior(actor);
        }

        private static bool Enlist(City city, Actor actor)
        {
            if (!city.tryToMakeWarrior(actor) || !actor.isWarrior()) return false;
            Army army = city.army;
            if (army == null || !army.isAlive()) army = World.world.armies.newArmy(actor, city);
            else actor.setArmy(army);
            if (army != null && army.isAlive() && actor.army == army && army.getCity() == city) return true;
            actor.stopBeingWarrior();
            return false;
        }

        internal static int RecruitLocal(Kingdom k, City city, int limit)
        {
            if (!LiveCity(k, city) || city.status == null || city.units == null || CK3WarSystem.IsCityOccupied(city)) return 0;
            int raised = 0;
            int seats = Math.Min(limit, city.getMaxWarriors() - city.countWarriors());
            for (int i = 0; i < city.units.Count && raised < seats && !city.isArmyFull(); i++)
            {
                Actor actor = city.units[i];
                if (!LocalAdult(actor, city) || !Present(actor, city) || actor == city.leader || actor == k.king || actor.hasArmy() ||
                    !actor.isProfession(UnitProfession.Unit) || IsActorAlreadyCaptive(actor.id) || !CanEnlist(city, actor)) continue;
                if (Enlist(city, actor)) raised++;
            }
            return raised;
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        }
    }
}
