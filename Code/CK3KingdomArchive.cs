using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    public sealed class FallenRealmRecord
    {
        public long Id;
        public string Name = string.Empty;
        public string LastRulerName = string.Empty;
        public string LastClan = string.Empty;
        public string ColorHex = "C8B080";
        public int Tier;
        public int Gov;
        public int FoundedYear;
        public int FallenYear; // 0 = still alive snapshot
        public int PeakCities;
        public int PeakPop;
        public string CauseZh = "亡国灭绝";
    }

    public sealed class ChronicleMilestone
    {
        public int Year;
        public string Kind;           // 立国/称帝/攻陷/和约/挟天子/国灭 等
        public string SummaryZh;
        public long RelatedRealmId;   // <=0 表示无关联国
        public string RelatedRealmName;
    }

    public sealed class GreatHouseRecord
    {
        public long ClanId;
        public string Name;
        public int FoundedYear;
        public int AliveMembers;
        public long PrimaryRealmId;
        public string PrimaryRealmName;
        public string NotableRulerName;
    }

    /// <summary>
    /// Persistent Archive &amp; Historical Encyclopedia of Living/Extinct Kingdoms (.wbox map_stats["ck3_fallen_realms"] &amp; ["ck3_chronicle_v2"]).
    /// Preserves realm records, Wikipedia-style leads, per-realm milestones (capped at 40/realm), global annals, and Great Houses!
    /// </summary>
    public static class CK3KingdomArchive
    {
        public const string WindowId = "ck3_fallen_realm";
        private const string MapStatsKey = "ck3_fallen_realms";
        private const string ChronicleMapStatsKey = "ck3_chronicle_v2";
        private const int MaxMilestonesPerRealm = 40;

        private static readonly Dictionary<long, FallenRealmRecord> Records = new Dictionary<long, FallenRealmRecord>(64);
        private static readonly Dictionary<long, List<ChronicleMilestone>> RealmMilestones = new Dictionary<long, List<ChronicleMilestone>>(64);
        private static bool _loaded;

        public static void OnWorldCleared()
        {
            Records.Clear();
            RealmMilestones.Clear();
            _loaded = false;
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            Records.Clear();
            RealmMilestones.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;

            string raw;
            World.world.map_stats.custom_data.get(MapStatsKey, out raw, string.Empty);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] items = raw.Split(';');
                for (int i = 0; i < items.Length; i++)
                {
                    string[] f = items[i].Split('|');
                    if (f.Length < 11) continue;
                    FallenRealmRecord r = new FallenRealmRecord();
                    if (!long.TryParse(f[0], out r.Id)) continue;
                    r.Name = Unesc(f[1]);
                    r.LastRulerName = Unesc(f[2]);
                    r.LastClan = Unesc(f[3]);
                    r.ColorHex = f[4];
                    int.TryParse(f[5], out r.Tier);
                    int.TryParse(f[6], out r.Gov);
                    int.TryParse(f[7], out r.FoundedYear);
                    int.TryParse(f[8], out r.FallenYear);
                    int.TryParse(f[9], out r.PeakCities);
                    int.TryParse(f[10], out r.PeakPop);
                    if (f.Length >= 12) r.CauseZh = Unesc(f[11]);
                    Records[r.Id] = r;
                }
            }

            string cRaw;
            World.world.map_stats.custom_data.get(ChronicleMapStatsKey, out cRaw, string.Empty);
            if (!string.IsNullOrEmpty(cRaw))
            {
                string[] cItems = cRaw.Split(';');
                for (int i = 0; i < cItems.Length; i++)
                {
                    if (string.IsNullOrEmpty(cItems[i])) continue;
                    string[] f = cItems[i].Split('|');
                    if (f.Length < 6) continue;
                    long rid, relId;
                    int yr;
                    if (!long.TryParse(f[0], out rid) || !int.TryParse(f[1], out yr)) continue;
                    long.TryParse(f[4], out relId);
                    ChronicleMilestone m = new ChronicleMilestone
                    {
                        Year = yr,
                        Kind = Unesc(f[2]),
                        SummaryZh = Unesc(f[3]),
                        RelatedRealmId = relId,
                        RelatedRealmName = Unesc(f[5])
                    };
                    List<ChronicleMilestone> list;
                    if (!RealmMilestones.TryGetValue(rid, out list))
                    {
                        list = new List<ChronicleMilestone>(8);
                        RealmMilestones[rid] = list;
                    }
                    if (list.Count < MaxMilestonesPerRealm) list.Add(m);
                }
            }
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();

            if (Records.Count == 0)
            {
                World.world.map_stats.custom_data.set(MapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder sb = new StringBuilder(512);
                int saved = 0;
                foreach (KeyValuePair<long, FallenRealmRecord> kv in Records)
                {
                    FallenRealmRecord r = kv.Value;
                    if (r == null || r.Id <= 0L) continue;
                    if (saved >= 240) break;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(r.Id).Append('|')
                      .Append(Esc(r.Name)).Append('|')
                      .Append(Esc(r.LastRulerName)).Append('|')
                      .Append(Esc(r.LastClan)).Append('|')
                      .Append(r.ColorHex ?? "C8B080").Append('|')
                      .Append(r.Tier).Append('|')
                      .Append(r.Gov).Append('|')
                      .Append(r.FoundedYear).Append('|')
                      .Append(r.FallenYear).Append('|')
                      .Append(r.PeakCities).Append('|')
                      .Append(r.PeakPop).Append('|')
                      .Append(Esc(r.CauseZh));
                    saved++;
                }
                World.world.map_stats.custom_data.set(MapStatsKey, sb.ToString());
            }

            if (RealmMilestones.Count == 0)
            {
                World.world.map_stats.custom_data.set(ChronicleMapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder cb = new StringBuilder(512);
                int totalSaved = 0;
                foreach (KeyValuePair<long, List<ChronicleMilestone>> kv in RealmMilestones)
                {
                    List<ChronicleMilestone> list = kv.Value;
                    if (list == null || list.Count == 0) continue;
                    int start = Math.Max(0, list.Count - MaxMilestonesPerRealm);
                    for (int i = start; i < list.Count; i++)
                    {
                        if (totalSaved >= 1200) break;
                        ChronicleMilestone m = list[i];
                        if (m == null) continue;
                        if (cb.Length > 0) cb.Append(';');
                        cb.Append(kv.Key).Append('|')
                          .Append(m.Year).Append('|')
                          .Append(Esc(m.Kind)).Append('|')
                          .Append(Esc(m.SummaryZh)).Append('|')
                          .Append(m.RelatedRealmId).Append('|')
                          .Append(Esc(m.RelatedRealmName));
                        totalSaved++;
                    }
                    if (totalSaved >= 1200) break;
                }
                World.world.map_stats.custom_data.set(ChronicleMapStatsKey, cb.ToString());
            }
        }

        /// <summary>Updates live realm snapshots and seals fallen realms with exact year when destroyed.</summary>
        public static void SnapshotAllRealms()
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            HashSet<long> aliveIds = new HashSet<long>();
            List<Kingdom> list = World.world.kingdoms.list;

            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                aliveIds.Add(k.id);

                FallenRealmRecord rec;
                if (!Records.TryGetValue(k.id, out rec))
                {
                    int founded = Math.Max(1, curYear - Math.Max(0, k.getAge()));
                    rec = new FallenRealmRecord
                    {
                        Id = k.id,
                        FoundedYear = founded
                    };
                    Records[k.id] = rec;
                    RecordMilestone(k.id, "立国", string.Format("{0} 正式立国建制。", k.name ?? "新国"));
                }
                rec.Name = k.name ?? rec.Name;
                rec.FallenYear = 0;
                if (k.hasKing() && k.king != null && k.king.isAlive())
                {
                    rec.LastRulerName = k.king.getName() ?? rec.LastRulerName;
                    if (k.king.hasClan() && k.king.clan != null) rec.LastClan = k.king.clan.name ?? rec.LastClan;
                }
                else if (string.IsNullOrEmpty(rec.LastRulerName))
                {
                    rec.LastRulerName = "摄政议会";
                }
                ColorAsset ca = k.getColor();
                if (ca != null) rec.ColorHex = ColorUtility.ToHtmlStringRGB(ca.getColorMain32());

                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                if (info != null)
                {
                    rec.Tier = info.Tier;
                    rec.Gov = info.Gov;
                }
                int cc = k.countCities();
                int pop = k.getPopulationPeople();
                if (cc > rec.PeakCities) rec.PeakCities = cc;
                if (pop > rec.PeakPop) rec.PeakPop = pop;
            }

            // Seal any previously alive kingdom that is now destroyed in WorldBox!
            foreach (KeyValuePair<long, FallenRealmRecord> kv in Records)
            {
                FallenRealmRecord r = kv.Value;
                if (r != null && r.FallenYear == 0 && !aliveIds.Contains(r.Id))
                {
                    r.FallenYear = curYear;
                    if (string.IsNullOrEmpty(r.CauseZh)) r.CauseZh = "战败灭国";
                    RecordMilestone(r.Id, "国灭", string.Format("{0} 享国 {1} 载，于是年{2}。",
                        r.Name, Math.Max(0, r.FallenYear - r.FoundedYear), r.CauseZh));
                }
            }
        }

        // =====================================================================
        // T3 Encyclopedia & Chronicle Shared APIs
        // =====================================================================

        public static void RecordMilestone(long realmId, string kind, string summaryZh, long relatedId = -1L, string relatedName = "")
        {
            if (realmId <= 0L || string.IsNullOrEmpty(summaryZh)) return;
            EnsureLoaded();
            List<ChronicleMilestone> list;
            if (!RealmMilestones.TryGetValue(realmId, out list))
            {
                list = new List<ChronicleMilestone>(8);
                RealmMilestones[realmId] = list;
            }
            int yr = Date.getCurrentYear();
            // Deduplicate identical consecutive summary in same year
            if (list.Count > 0)
            {
                ChronicleMilestone last = list[list.Count - 1];
                if (last.Year == yr && last.Kind == kind && last.SummaryZh == summaryZh) return;
            }
            list.Add(new ChronicleMilestone
            {
                Year = yr,
                Kind = string.IsNullOrEmpty(kind) ? "大事" : kind,
                SummaryZh = summaryZh,
                RelatedRealmId = relatedId,
                RelatedRealmName = relatedName ?? string.Empty
            });
            while (list.Count > MaxMilestonesPerRealm)
            {
                list.RemoveAt(0);
            }
        }

        public static List<FallenRealmRecord> GetAllNotableRealms()
        {
            EnsureLoaded();
            SnapshotAllRealms();
            List<FallenRealmRecord> list = new List<FallenRealmRecord>(Records.Count);
            foreach (KeyValuePair<long, FallenRealmRecord> kv in Records)
            {
                if (kv.Value != null && !string.IsNullOrEmpty(kv.Value.Name))
                    list.Add(kv.Value);
            }
            list.Sort(delegate (FallenRealmRecord a, FallenRealmRecord b)
            {
                bool aAlive = a.FallenYear == 0;
                bool bAlive = b.FallenYear == 0;
                if (aAlive != bAlive) return bAlive.CompareTo(aAlive);
                if (a.Tier != b.Tier) return b.Tier.CompareTo(a.Tier);
                if (a.PeakPop != b.PeakPop) return b.PeakPop.CompareTo(a.PeakPop);
                return b.PeakCities.CompareTo(a.PeakCities);
            });
            return list;
        }

        public static List<ChronicleMilestone> GetMilestonesForRealm(long realmId)
        {
            EnsureLoaded();
            List<ChronicleMilestone> res = new List<ChronicleMilestone>(16);
            List<ChronicleMilestone> src;
            if (RealmMilestones.TryGetValue(realmId, out src) && src != null)
            {
                for (int i = src.Count - 1; i >= 0; i--) res.Add(src[i]);
            }
            return res;
        }

        public static List<ChronicleMilestone> GetGlobalAnnals(int maxCount = 40)
        {
            EnsureLoaded();
            List<ChronicleMilestone> all = new List<ChronicleMilestone>(64);
            foreach (KeyValuePair<long, List<ChronicleMilestone>> kv in RealmMilestones)
            {
                List<ChronicleMilestone> src = kv.Value;
                if (src == null) continue;
                FallenRealmRecord rec;
                Records.TryGetValue(kv.Key, out rec);
                string hostName = (rec != null && !string.IsNullOrEmpty(rec.Name)) ? rec.Name : string.Empty;
                for (int i = 0; i < src.Count; i++)
                {
                    ChronicleMilestone m = src[i];
                    if (m == null) continue;
                    all.Add(new ChronicleMilestone
                    {
                        Year = m.Year,
                        Kind = m.Kind,
                        SummaryZh = m.SummaryZh,
                        RelatedRealmId = m.RelatedRealmId > 0L ? m.RelatedRealmId : kv.Key,
                        RelatedRealmName = !string.IsNullOrEmpty(m.RelatedRealmName) ? m.RelatedRealmName : hostName
                    });
                }
            }
            all.Sort(delegate (ChronicleMilestone a, ChronicleMilestone b) { return b.Year.CompareTo(a.Year); });
            int lim = Math.Max(1, maxCount);
            if (all.Count > lim) all.RemoveRange(lim, all.Count - lim);
            return all;
        }

        public static string BuildEncyclopediaLead(FallenRealmRecord rec)
        {
            if (rec == null) return string.Empty;
            string tierLbl = CK3InstitutionSystem.TierLabel(rec.Tier);
            string govLbl = CK3InstitutionSystem.GovLabel(rec.Gov);
            string ruler = string.IsNullOrEmpty(rec.LastRulerName) ? "摄政议会" : rec.LastRulerName;
            string clanPart = string.IsNullOrEmpty(rec.LastClan) ? string.Empty : ("（" + rec.LastClan + "氏）");

            if (rec.FallenYear > 0)
            {
                int span = Math.Max(1, rec.FallenYear - rec.FoundedYear);
                return string.Format(
                    "【{0}】是历史上一度雄踞一方的{1}级{2}政权，立国于第 {3} 年，覆灭于第 {4} 年（国祚 {5} 载）。其鼎盛时期辖有 {6} 座城邑、人口达 {7}，末代由 {8}{9} 执掌，终因「{10}」退出历史舞台。",
                    rec.Name, tierLbl, govLbl, rec.FoundedYear, rec.FallenYear, span, rec.PeakCities, rec.PeakPop, ruler, clanPart,
                    string.IsNullOrEmpty(rec.CauseZh) ? "战败灭国" : rec.CauseZh);
            }
            else
            {
                int curYear = Date.getCurrentYear();
                int span = Math.Max(1, curYear - rec.FoundedYear);
                return string.Format(
                    "【{0}】系当今世间存续的{1}级{2}政权，肇始于第 {3} 年（迄今国祚 {4} 载），现由 {5}{6} 临朝执政。该国巅峰疆域达 {7} 座城邑、人口规模 {8}，乃当今沙盘格局中的重要力量。",
                    rec.Name, tierLbl, govLbl, rec.FoundedYear, span, ruler, clanPart, rec.PeakCities, rec.PeakPop);
            }
        }

        public static List<GreatHouseRecord> GetGreatHouses()
        {
            List<GreatHouseRecord> result = new List<GreatHouseRecord>(24);
            if (World.world == null || World.world.clans == null || World.world.clans.list == null) return result;
            int curYear = Date.getCurrentYear();
            List<Clan> clans = World.world.clans.list;

            for (int i = 0; i < clans.Count; i++)
            {
                Clan cl = clans[i];
                if (cl == null || !cl.isAlive() || cl.isRekt()) continue;
                int members = cl.countUnits();
                if (members <= 0) continue;

                Actor chief = cl.getChief();
                Kingdom primaryK = (chief != null && chief.isAlive() && chief.kingdom != null && chief.kingdom.isAlive() && chief.kingdom.isCiv())
                    ? chief.kingdom : null;
                string rulerName = (chief != null && chief.isAlive()) ? (chief.getName() ?? string.Empty) : string.Empty;

                if (primaryK == null && cl.units != null)
                {
                    for (int u = 0; u < cl.units.Count; u++)
                    {
                        Actor a = cl.units[u];
                        if (a == null || !a.isAlive() || a.kingdom == null || !a.kingdom.isAlive() || !a.kingdom.isCiv()) continue;
                        if (a.isKing())
                        {
                            primaryK = a.kingdom;
                            rulerName = a.getName() ?? rulerName;
                            break;
                        }
                        if (primaryK == null) primaryK = a.kingdom;
                    }
                }

                result.Add(new GreatHouseRecord
                {
                    ClanId = cl.id,
                    Name = cl.name ?? ("House #" + cl.id),
                    FoundedYear = Math.Max(1, curYear - Math.Max(0, cl.getAge())),
                    AliveMembers = members,
                    PrimaryRealmId = primaryK != null ? primaryK.id : -1L,
                    PrimaryRealmName = primaryK != null ? (primaryK.name ?? string.Empty) : CK3InstitutionSystem.L("在野望族", "Unlanded House"),
                    NotableRulerName = string.IsNullOrEmpty(rulerName) ? CK3InstitutionSystem.L("家主暂缺", "Unknown") : rulerName
                });
            }

            result.Sort(delegate (GreatHouseRecord a, GreatHouseRecord b)
            {
                bool aLanded = a.PrimaryRealmId > 0L;
                bool bLanded = b.PrimaryRealmId > 0L;
                if (aLanded != bLanded) return bLanded.CompareTo(aLanded);
                return b.AliveMembers.CompareTo(a.AliveMembers);
            });
            return result;
        }

        public static bool TryGetRecord(long realmId, out FallenRealmRecord rec)
        {
            EnsureLoaded();
            return Records.TryGetValue(realmId, out rec);
        }

        public static bool IsExtinct(long realmId)
        {
            if (realmId <= 0L) return false;
            if (World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive()) return false;
            }
            FallenRealmRecord rec;
            return TryGetRecord(realmId, out rec);
        }

        public static void OpenArchiveWindow(long realmId)
        {
            FallenRealmRecord rec;
            if (!TryGetRecord(realmId, out rec) || rec == null)
            {
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("暂无该古国的灭亡档案记录。", "No archive record found."));
                return;
            }
            CK3WanguoModalShell.OpenNationWiki(rec.Id);
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Trim();
        }

        private static string Unesc(string s)
        {
            return s ?? string.Empty;
        }
    }
}
