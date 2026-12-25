using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class HeirCandidateInfo
    {
        public Actor Actor;
        public long ActorId;
        public string Name = string.Empty;
        public int Rank;
        public int Score;
        public string ReasonZh = string.Empty;
        public bool IsDesignated;
        public List<City> InheritedCities = new List<City>(4);
    }

    public sealed class SuccessionPreviewResult
    {
        public int Law;
        public string LawNameZh = string.Empty;
        public string RuleDescZh = string.Empty;
        public string EffectBuffZh = string.Empty;
        public bool WillPartition;
        public int PartitionCityCount;
        public long DesignatedHeirId = -1L;
        public List<HeirCandidateInfo> Candidates = new List<HeirCandidateInfo>(4);
    }

    /// <summary>
    /// Tier 2 M2 + #259 Full 8-Succession-Law Engine:
    /// - 8 distinct laws: Tribal Elective, Partition, Primogeniture, Clan Merit, Republican Elective, Kurultai, Imperial Appointment, Feudal Elective.
    /// - Persistent Designated Heir (k.data["ck3_designated_heir"]) with live preview &amp; 1:1 map partition preview cache.
    /// - Real Partition &amp; Vassalization splits on monarch succession (CrownAuth 0 independent split + mutual claims; CrownAuth 1 hereditary vassal; CrownAuth >= 2 unified).
    /// - Feudal hereditary vassals vs non-hereditary bureaucratic governors.
    /// - Tax &amp; warrior modifiers integrating Succession Laws + CK3WanguoMetaSystem culture/script/religion multipliers.
    /// </summary>
    public static class CK3SuccessionPatches
    {
        private const int PartitionCooldownYears = 20;
        private const string KeyDesignatedHeir = "ck3_designated_heir";
        private const string KeyLastPartitionYear = "ck3_last_partition_year";

        private sealed class CachedPreviewEntry
        {
            public float ExpireTime;
            public int StateVer;
            public int CityCount;
            public long KingId;
            public SuccessionPreviewResult Result;
        }

        private static readonly Dictionary<long, CachedPreviewEntry> PreviewCache = new Dictionary<long, CachedPreviewEntry>(32);

        private static bool IsActive()
        {
            return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions &&
                   CK3InstitutionSystem.Ready && !SmoothLoader.isLoading() && World.world != null;
        }

        public static void ClearPreviewCache()
        {
            PreviewCache.Clear();
        }

        // =====================================================================
        // 0. Public Succession Law Metadata, Designated Heir & Preview Engine
        // =====================================================================

        public static string GetSuccessionLawRuleZh(int law)
        {
            switch (law)
            {
                case CK3InstitutionSystem.SuccTribalElective:
                    return "综合武勇、杀敌与威望推举新酋；低王权(Lv.0)多城时落选强豪可能割据。";
                case CK3InstitutionSystem.SuccPartition:
                    return "长子承主头衔与首都；王权Lv.0次子独立裂土，Lv.1次子分封为世袭封臣，Lv.2+完整承继。";
                case CK3InstitutionSystem.SuccPrimogeniture:
                    return "优先在位君主直系亲生子女中最年长者独承大统，次选王族长者，绝无裂土。";
                case CK3InstitutionSystem.SuccClanMerit:
                    return "从王族成员中择选智力、军事、政务与外交总评最高者继位，绝无裂土。";
                case CK3InstitutionSystem.SuccRepublicanElective:
                    return "不限王族，全境城主与豪杰中按财富、外交与政务综合最高者当选执政官。";
                case CK3InstitutionSystem.SuccKurultai:
                    return "王族与诸部战将中武勇与斩敌第一者登汗位；低王权(Lv.0)落选猛将可分封为汗部封臣。";
                case CK3InstitutionSystem.SuccImperialAppointment:
                    return "严格优先钦定储君，次选全境政绩最著之总督继统，中央集权绝无裂土。";
                case CK3InstitutionSystem.SuccFeudalElective:
                    return "直辖城主与诸侯封臣共同投票（综合外交、政务与威望）推举新君，绝无裂土。";
                default:
                    return "依古礼宗法推举继任君主。";
            }
        }

        public static string GetSuccessionLawBuffZh(int law)
        {
            switch (law)
            {
                case CK3InstitutionSystem.SuccTribalElective: return "实效：部落征兵上限 +15%";
                case CK3InstitutionSystem.SuccPartition: return "实效：低王权易裂土/分封，提升王权至 Lv.2 可杜绝裂土";
                case CK3InstitutionSystem.SuccPrimogeniture: return "实效：零裂土 · 天命稳固 +1/年";
                case CK3InstitutionSystem.SuccClanMerit: return "实效：零裂土 · 择贤而立提升君主均能";
                case CK3InstitutionSystem.SuccRepublicanElective: return "实效：零裂土 · 国家岁入税收 +10%";
                case CK3InstitutionSystem.SuccKurultai: return "实效：草原征兵上限 +20%";
                case CK3InstitutionSystem.SuccImperialAppointment: return "实效：零裂土 · 国家直辖县上限 +1";
                case CK3InstitutionSystem.SuccFeudalElective: return "实效：零裂土 · 国家直辖县上限 +1";
                default: return "实效：常规王位继承";
            }
        }

        public static long GetDesignatedHeirId(Kingdom k)
        {
            if (k == null || k.data == null) return -1L;
            long id;
            k.data.get(KeyDesignatedHeir, out id, -1L);
            return id;
        }

        public static bool TrySetDesignatedHeir(Kingdom k, Actor heir, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = "无效王国，无法钦定储君。";
                return false;
            }
            if (heir == null || !heir.isAlive() || heir.isRekt())
            {
                k.data.set(KeyDesignatedHeir, -1L);
                PreviewCache.Remove(k.id);
                CK3InstitutionSystem.NotifyExternalStateChanged();
                msg = "已取消钦定储君，恢复常规法定顺位。";
                return true;
            }
            if (heir.isKing() && heir.kingdom == k)
            {
                msg = "现任君主本人不可设为储君。";
                return false;
            }
            k.data.set(KeyDesignatedHeir, heir.id);
            PreviewCache.Remove(k.id);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format("已钦定 {0} 为 {1} 法定储君！", heir.getName(), k.name);
            CK3KingdomArchive.RecordMilestone(k.id, "储君", string.Format("钦定 {0} 为法定储君", heir.getName()), heir.id, heir.getName());
            return true;
        }

        public static SuccessionPreviewResult GetCachedSuccessionPreview(Kingdom k)
        {
            if (k == null || !k.isAlive()) return null;
            float now = Time.unscaledTime;
            int sv = CK3InstitutionSystem.StateVersion;
            int cc = k.countCities();
            long kid = (k.hasKing() && k.king != null && k.king.isAlive()) ? k.king.id : -1L;

            CachedPreviewEntry entry;
            if (PreviewCache.TryGetValue(k.id, out entry) && entry != null &&
                now < entry.ExpireTime && entry.StateVer == sv && entry.CityCount == cc && entry.KingId == kid)
            {
                return entry.Result;
            }

            SuccessionPreviewResult res = ComputeSuccessionPreview(k, 4);
            PreviewCache[k.id] = new CachedPreviewEntry
            {
                ExpireTime = now + 1.5f,
                StateVer = sv,
                CityCount = cc,
                KingId = kid,
                Result = res
            };
            return res;
        }

        public static SuccessionPreviewResult ComputeSuccessionPreview(Kingdom k, int maxCandidates = 4)
        {
            return ComputeSuccessionPreviewInternal(k, null, maxCandidates);
        }

        private static SuccessionPreviewResult ComputeSuccessionPreviewInternal(Kingdom k, Actor exclude, int maxCandidates)
        {
            SuccessionPreviewResult res = new SuccessionPreviewResult();
            if (k == null || !k.isAlive()) return res;

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int law = info != null ? info.SuccLaw : CK3InstitutionSystem.SuccPartition;
            int crownAuth = info != null ? info.CrownAuth : 0;

            res.Law = law;
            res.LawNameZh = CK3InstitutionSystem.SuccLabel(law);
            res.RuleDescZh = GetSuccessionLawRuleZh(law);
            res.EffectBuffZh = GetSuccessionLawBuffZh(law);
            res.DesignatedHeirId = GetDesignatedHeirId(k);

            Actor curKing = (k.hasKing() && k.king != null && k.king.isAlive()) ? k.king : null;
            List<HeirCandidateInfo> scored = GatherAndScoreCandidates(k, law, curKing, exclude, res.DesignatedHeirId);

            int lim = Math.Min(Math.Max(1, maxCandidates), scored.Count);
            for (int i = 0; i < lim; i++)
            {
                scored[i].Rank = i + 1;
                res.Candidates.Add(scored[i]);
            }

            // Compute exact city allocation & partition forecast (used 1:1 by both Map Preview and Crowning Execution!)
            AssignProjectedCities(k, law, crownAuth, info, res);
            return res;
        }

        private static List<HeirCandidateInfo> GatherAndScoreCandidates(Kingdom k, int law, Actor curKing, Actor exclude, long designatedId)
        {
            Dictionary<long, Actor> pool = new Dictionary<long, Actor>(24);
            HashSet<long> royalSet = new HashSet<long>();
            Clan royalClan = null;
            if (k.data != null && k.data.royal_clan_id.hasValue() && World.world != null && World.world.clans != null)
            {
                royalClan = World.world.clans.get(k.data.royal_clan_id);
            }
            if (royalClan == null && curKing != null && curKing.hasClan() && curKing.clan != null && curKing.clan.isAlive())
            {
                royalClan = curKing.clan;
            }

            // Always allow live designated heir if in realm
            if (designatedId > 0L && World.world != null && World.world.units != null)
            {
                Actor dh = World.world.units.get(designatedId);
                if (IsEligibleCandidate(dh, k, curKing, exclude))
                {
                    pool[dh.id] = dh;
                }
            }

            // Royal clan members
            if (royalClan != null && royalClan.units != null)
            {
                for (int i = 0; i < royalClan.units.Count; i++)
                {
                    Actor u = royalClan.units[i];
                    if (u != null && u.isAlive()) royalSet.Add(u.id);
                    if (IsEligibleCandidate(u, k, curKing, exclude))
                    {
                        if (law != CK3InstitutionSystem.SuccRepublicanElective || u.isCityLeader() || u.id == designatedId)
                        {
                            pool[u.id] = u;
                        }
                    }
                }
            }

            // City leaders across the realm (core pool for Republic / Imperial / Elective / Kurultai / Tribal; fallback for others)
            bool includeLeaders = (law == CK3InstitutionSystem.SuccRepublicanElective ||
                                   law == CK3InstitutionSystem.SuccImperialAppointment ||
                                   law == CK3InstitutionSystem.SuccFeudalElective ||
                                   law == CK3InstitutionSystem.SuccKurultai ||
                                   law == CK3InstitutionSystem.SuccTribalElective ||
                                   pool.Count < 3);
            if (includeLeaders && k.cities != null)
            {
                for (int i = 0; i < k.cities.Count; i++)
                {
                    City c = k.cities[i];
                    if (c == null || !c.isAlive() || !c.hasLeader()) continue;
                    Actor l = c.leader;
                    if (IsEligibleCandidate(l, k, curKing, exclude))
                    {
                        pool[l.id] = l;
                    }
                }
            }

            // Warriors / elites for Kurultai, Tribal, Republic, or sparse fallback
            bool includeElites = (law == CK3InstitutionSystem.SuccKurultai ||
                                  law == CK3InstitutionSystem.SuccTribalElective ||
                                  law == CK3InstitutionSystem.SuccRepublicanElective ||
                                  pool.Count < 2);
            if (includeElites && k.units != null)
            {
                int scanned = 0;
                for (int i = 0; i < k.units.Count && scanned < 60; i++)
                {
                    Actor u = k.units[i];
                    if (!IsEligibleCandidate(u, k, curKing, exclude)) continue;
                    scanned++;
                    if (u.isWarrior() || u.isCityLeader() || u.money >= 20 || pool.Count < 4)
                    {
                        pool[u.id] = u;
                    }
                }
            }

            int electorCount = (k.cities != null ? k.cities.Count : 0) + CK3TributarySystem.GetVassals(k).Count;
            List<HeirCandidateInfo> list = new List<HeirCandidateInfo>(pool.Count);
            foreach (KeyValuePair<long, Actor> kv in pool)
            {
                Actor a = kv.Value;
                bool inRoyal = royalSet.Contains(a.id);
                bool isDirectChild = curKing != null && a.data != null &&
                                     (a.data.parent_id_1 == curKing.id || a.data.parent_id_2 == curKing.id);
                bool isDesig = designatedId > 0L && a.id == designatedId;

                string reason;
                int score = ScoreCandidateForLaw(k, a, law, inRoyal, isDirectChild, isDesig, electorCount, out reason);
                list.Add(new HeirCandidateInfo
                {
                    Actor = a,
                    ActorId = a.id,
                    Name = a.getName() ?? "宗室",
                    Score = score,
                    ReasonZh = reason,
                    IsDesignated = isDesig
                });
            }

            list.Sort(delegate (HeirCandidateInfo a, HeirCandidateInfo b)
            {
                int cs = b.Score.CompareTo(a.Score);
                if (cs != 0) return cs;
                int ca = (b.Actor != null ? b.Actor.getAge() : 0).CompareTo(a.Actor != null ? a.Actor.getAge() : 0);
                return ca != 0 ? ca : a.ActorId.CompareTo(b.ActorId);
            });
            return list;
        }

        private static bool IsEligibleCandidate(Actor a, Kingdom k, Actor curKing, Actor exclude)
        {
            if (a == null || !a.isAlive() || a.isRekt()) return false;
            if (a == exclude || a == curKing) return false;
            if (a.kingdom != k) return false;
            if (!a.isUnitFitToRule()) return false;
            return true;
        }

        private static int ScoreCandidateForLaw(
            Kingdom k, Actor a, int law, bool inRoyal, bool isDirectChild, bool isDesignated, int electorCount, out string reasonZh)
        {
            int age = a.getAge();
            int kills = a.data != null ? a.data.kills : 0;
            int war = (int)a.warfare;
            int dip = (int)a.diplomacy;
            int stw = (int)a.stewardship;
            int intel = (int)a.intelligence;
            int money = a.money;

            float score = 0f;
            switch (law)
            {
                case CK3InstitutionSystem.SuccPrimogeniture:
                    score = (isDirectChild ? 2000f : (inRoyal ? 600f : 0f)) + age * 10f + dip * 2f;
                    reasonZh = isDirectChild
                        ? string.Format("直系长嗣 · {0}岁", age)
                        : (inRoyal ? string.Format("王族长者 · {0}岁", age) : string.Format("宗邦代嗣 · {0}岁", age));
                    break;

                case CK3InstitutionSystem.SuccPartition:
                    score = (isDirectChild ? 2000f : (inRoyal ? 600f : 0f)) + age * 10f + war;
                    reasonZh = isDirectChild
                        ? string.Format("直系诸子 · {0}岁", age)
                        : (inRoyal ? string.Format("王族支脉 · {0}岁", age) : string.Format("地方豪强 · {0}岁", age));
                    break;

                case CK3InstitutionSystem.SuccTribalElective:
                    score = war * 3.0f + kills * 1.5f + age * 0.6f + dip * 1.5f + (inRoyal ? 18f : 0f);
                    reasonZh = string.Format("武勇{0} · 斩敌{1} · {2}岁", war, kills, age);
                    break;

                case CK3InstitutionSystem.SuccClanMerit:
                    score = (inRoyal ? 800f : 0f) + intel * 2.5f + war * 2.2f + stw * 2.2f + dip * 2.2f;
                    reasonZh = string.Format("贤能总评 {0}（智{1}/军{2}/政{3}/外{4}）", intel + war + stw + dip, intel, war, stw, dip);
                    break;

                case CK3InstitutionSystem.SuccRepublicanElective:
                    score = money * 0.15f + dip * 4.0f + stw * 3.5f + intel * 1.5f + (a.isCityLeader() ? 25f : 0f);
                    reasonZh = string.Format("财力{0} · 外交{1} · 政务{2}", money, dip, stw);
                    break;

                case CK3InstitutionSystem.SuccKurultai:
                    score = war * 3.5f + kills * 1.5f + dip * 1.0f + (inRoyal ? 15f : 0f);
                    reasonZh = string.Format("汗庭武勇{0} · 斩敌{1}", war, kills);
                    break;

                case CK3InstitutionSystem.SuccImperialAppointment:
                    score = (a.isCityLeader() ? 120f : 0f) + stw * 3.2f + intel * 3.0f + dip * 3.0f + kills * 0.5f;
                    reasonZh = string.Format("{0} · 政{1}/智{2}/外{3}", a.isCityLeader() ? "在任总督" : "朝臣", stw, intel, dip);
                    break;

                case CK3InstitutionSystem.SuccFeudalElective:
                {
                    float votePower = dip * 3.2f + stw * 2.2f + war * 1.4f + (a.isCityLeader() ? 22f : 0f) + (inRoyal ? 16f : 0f);
                    if (k.culture != null && a.culture == k.culture) votePower += 12f;
                    int estVotes = Math.Max(1, Mathf.RoundToInt(Mathf.Clamp(votePower / 24f, 1f, Math.Max(1, electorCount))));
                    score = votePower;
                    reasonZh = string.Format("选帝侯约 {0} 票（外{1}/政{2}）", estVotes, dip, stw);
                    break;
                }

                default:
                    score = age * 2f + dip * 2f + war * 2f;
                    reasonZh = string.Format("{0}岁 · 综合评分", age);
                    break;
            }

            if (isDesignated)
            {
                score += (law == CK3InstitutionSystem.SuccImperialAppointment) ? 12000f : 5000f;
                reasonZh = "★钦定储君 · " + reasonZh;
            }
            return Mathf.RoundToInt(score);
        }

        private static void AssignProjectedCities(Kingdom k, int law, int crownAuth, KingdomInstitution info, SuccessionPreviewResult res)
        {
            if (k.cities == null || k.cities.Count == 0 || res.Candidates.Count == 0) return;

            List<City> aliveCities = new List<City>(k.cities.Count);
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c != null && c.isAlive()) aliveCities.Add(c);
            }
            if (aliveCities.Count == 0) return;

            bool canPartition = false;
            int maxSecondarySplitHeirs = 0;
            if (law == CK3InstitutionSystem.SuccPartition && crownAuth <= 1 && aliveCities.Count >= 3 && res.Candidates.Count >= 2)
            {
                canPartition = true;
                maxSecondarySplitHeirs = Math.Min(2, res.Candidates.Count - 1);
            }
            else if ((law == CK3InstitutionSystem.SuccTribalElective || law == CK3InstitutionSystem.SuccKurultai) &&
                     crownAuth == 0 && aliveCities.Count >= 3 && res.Candidates.Count >= 2)
            {
                canPartition = true;
                maxSecondarySplitHeirs = 1;
            }

            if (!canPartition)
            {
                res.WillPartition = false;
                res.PartitionCityCount = 0;
                for (int i = 0; i < aliveCities.Count; i++)
                {
                    res.Candidates[0].InheritedCities.Add(aliveCities[i]);
                }
                return;
            }

            // Sort non-capital cities: outer / non-core-kingdom cities first for secondary heirs
            int coreK = info != null ? info.CoreKingdom : -1;
            City capital = k.capital;
            List<City> outer = new List<City>(aliveCities.Count);
            for (int i = 0; i < aliveCities.Count; i++)
            {
                City c = aliveCities[i];
                if (c == capital)
                {
                    res.Candidates[0].InheritedCities.Add(c);
                }
                else
                {
                    outer.Add(c);
                }
            }
            outer.Sort(delegate (City a, City b)
            {
                int da, ka, ea, db, kb, eb;
                CK3InstitutionSystem.GetCityDeJure(a, out da, out ka, out ea);
                CK3InstitutionSystem.GetCityDeJure(b, out db, out kb, out eb);
                int aOut = (coreK >= 0 && ka >= 0 && ka != coreK) ? 1 : 0;
                int bOut = (coreK >= 0 && kb >= 0 && kb != coreK) ? 1 : 0;
                if (aOut != bOut) return bOut.CompareTo(aOut);
                return a.getPopulationPeople().CompareTo(b.getPopulationPeople());
            });

            // Keep at least half of cities (+ capital) for primary heir; distribute remaining outer cities to 1..2 secondary heirs
            int splitTarget = Math.Min(outer.Count, Math.Max(1, Math.Min(maxSecondarySplitHeirs, aliveCities.Count / 3)));
            int assignedSplit = 0;
            for (int i = 0; i < outer.Count; i++)
            {
                if (i < splitTarget)
                {
                    int heirSlot = 1 + (i % maxSecondarySplitHeirs);
                    res.Candidates[heirSlot].InheritedCities.Add(outer[i]);
                    assignedSplit++;
                }
                else
                {
                    res.Candidates[0].InheritedCities.Add(outer[i]);
                }
            }

            res.WillPartition = assignedSplit > 0;
            res.PartitionCityCount = assignedSplit;
        }

        // =====================================================================
        // 1. Royal Succession Hooks (SuccessionTool.getKingFromRoyalClan / getKingFromLeaders)
        // =====================================================================

        [HarmonyPatch(typeof(SuccessionTool), nameof(SuccessionTool.getKingFromRoyalClan))]
        public static class Patch_SuccessionTool_GetKingFromRoyalClan
        {
            public static bool Prefix(Kingdom pKingdom, Actor pExcludeActor, ref Actor __result)
            {
                if (!IsActive() || pKingdom == null) return true;
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(pKingdom);
                if (info == null || info.Gov < 0) return true;

                SuccessionPreviewResult prev = ComputeSuccessionPreviewInternal(pKingdom, pExcludeActor, 2);
                if (prev != null && prev.Candidates.Count > 0 && prev.Candidates[0].Actor != null)
                {
                    __result = prev.Candidates[0].Actor;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(SuccessionTool), nameof(SuccessionTool.getKingFromLeaders))]
        public static class Patch_SuccessionTool_GetKingFromLeaders
        {
            public static bool Prefix(Kingdom pKingdom, ref Actor __result)
            {
                if (!IsActive() || pKingdom == null) return true;
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(pKingdom);
                if (info == null || info.Gov < 0) return true;

                SuccessionPreviewResult prev = ComputeSuccessionPreviewInternal(pKingdom, null, 2);
                if (prev != null && prev.Candidates.Count > 0 && prev.Candidates[0].Actor != null)
                {
                    __result = prev.Candidates[0].Actor;
                    return false;
                }
                return true;
            }
        }

        // =====================================================================
        // 2. Real Partition / Vassalization Split & Chronicle on New King Crowning
        // =====================================================================

        [HarmonyPatch(typeof(ai.behaviours.KingdomBehCheckKing), nameof(ai.behaviours.KingdomBehCheckKing.execute))]
        public static class Patch_KingdomBehCheckKing_Execute
        {
            public static void Prefix(Kingdom pKingdom, out bool __state)
            {
                __state = IsActive() && pKingdom != null && pKingdom.isCiv() &&
                          !pKingdom.hasKing() && pKingdom.data.timer_new_king <= 0.0f;
            }

            public static void Postfix(Kingdom pKingdom, bool __state)
            {
                if (!__state || !IsActive() || pKingdom == null || !pKingdom.isAlive() || !pKingdom.hasKing()) return;
                try
                {
                    PreviewCache.Remove(pKingdom.id);
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(pKingdom);
                    if (info == null) return;

                    Actor newKing = pKingdom.king;
                    string lawName = CK3InstitutionSystem.SuccLabel(info.SuccLaw);

                    // Clear designated heir slot if the designated heir just ascended the throne
                    long desigId = GetDesignatedHeirId(pKingdom);
                    if (desigId > 0L && newKing != null && newKing.id == desigId)
                    {
                        pKingdom.data.set(KeyDesignatedHeir, -1L);
                    }

                    // Record coronation milestone
                    if (newKing != null)
                    {
                        string crownMsg = string.Format("依「{0}」新君 {1} 即位统御 {2}", lawName, newKing.getName(), pKingdom.name);
                        CK3KingdomArchive.RecordMilestone(pKingdom.id, "继位", crownMsg, newKing.id, newKing.getName());
                        if (TabletopControlUI.Instance != null &&
                            ((CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == pKingdom) ||
                             SelectedMetas.selected_kingdom == pKingdom))
                        {
                            TabletopControlUI.Instance.ShowToast(crownMsg);
                        }
                    }

                    // Check if current law + crown authority triggers real partition or vassal split
                    int law = info.SuccLaw;
                    int auth = info.CrownAuth;
                    bool isPartitionLaw = (law == CK3InstitutionSystem.SuccPartition && auth <= 1);
                    bool isTribalOrKurultaiSplit = ((law == CK3InstitutionSystem.SuccTribalElective || law == CK3InstitutionSystem.SuccKurultai) && auth == 0);
                    if (!isPartitionLaw && !isTribalOrKurultaiSplit) return;
                    if (pKingdom.countCities() < 3) return;

                    int curYear = Date.getCurrentYear();
                    int lastSplitYear;
                    pKingdom.data.get(KeyLastPartitionYear, out lastSplitYear, -999);
                    if (curYear - lastSplitYear < PartitionCooldownYears) return;

                    // Gather secondary heirs (excluding the newly crowned king)
                    SuccessionPreviewResult splitPlan = ComputeSuccessionPreviewInternal(pKingdom, newKing, 3);
                    if (splitPlan == null || splitPlan.Candidates.Count == 0) return;

                    int maxSplitCount = (law == CK3InstitutionSystem.SuccPartition) ? Math.Min(2, splitPlan.Candidates.Count) : 1;
                    bool makeVassalInsteadOfIndependent = (law == CK3InstitutionSystem.SuccPartition && auth == 1)
                                                       || (law == CK3InstitutionSystem.SuccKurultai);

                    // Select outer non-capital cities to partition
                    List<City> outer = new List<City>(pKingdom.cities.Count);
                    for (int i = 0; i < pKingdom.cities.Count; i++)
                    {
                        City c = pKingdom.cities[i];
                        if (c == null || !c.isAlive() || c.isCapitalCity() || c.isGettingCaptured()) continue;
                        outer.Add(c);
                    }
                    if (outer.Count == 0) return;

                    outer.Sort(delegate (City a, City b)
                    {
                        int da, ka, ea, db, kb, eb;
                        CK3InstitutionSystem.GetCityDeJure(a, out da, out ka, out ea);
                        CK3InstitutionSystem.GetCityDeJure(b, out db, out kb, out eb);
                        int aOut = (info.CoreKingdom >= 0 && ka >= 0 && ka != info.CoreKingdom) ? 1 : 0;
                        int bOut = (info.CoreKingdom >= 0 && kb >= 0 && kb != info.CoreKingdom) ? 1 : 0;
                        if (aOut != bOut) return bOut.CompareTo(aOut);
                        return a.getPopulationPeople().CompareTo(b.getPopulationPeople());
                    });

                    int splitsDone = 0;
                    int splitLimit = Math.Min(maxSplitCount, Math.Max(1, pKingdom.countCities() / 3));
                    string parentName = pKingdom.name;

                    for (int si = 0; si < splitLimit && si < outer.Count && si < splitPlan.Candidates.Count; si++)
                    {
                        Actor secHeir = splitPlan.Candidates[si].Actor;
                        City splitCity = outer[si];
                        if (secHeir == null || !secHeir.isAlive() || secHeir == pKingdom.king) continue;
                        if (splitCity == null || !splitCity.isAlive() || splitCity.kingdom != pKingdom) continue;

                        string heirName = secHeir.getName();
                        secHeir.stopBeingWarrior();
                        if (secHeir.city != splitCity) secHeir.joinCity(splitCity);
                        Kingdom child = splitCity.makeOwnKingdom(secHeir, false, false);
                        if (child == null) continue;

                        splitsDone++;
                        if (makeVassalInsteadOfIndependent)
                        {
                            CK3TributarySystem.GodMakeTributary(pKingdom, child);
                            string vassalMsg = string.Format("依「{0}」{1} 分封 {2}（{3}）为世袭封臣", lawName, parentName, child.name, heirName);
                            CK3KingdomArchive.RecordMilestone(pKingdom.id, "分封", vassalMsg, child.id, child.name);
                            CK3KingdomArchive.RecordMilestone(child.id, "分封", vassalMsg, pKingdom.id, parentName);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(vassalMsg);
                        }
                        else
                        {
                            // Independent split -> bury mutual claims & rivalry via CK3PersonalDiplomacySystem!
                            string unusedMsg;
                            CK3PersonalDiplomacySystem.TryFabricateClaimOnTarget(child, pKingdom, out unusedMsg);
                            CK3PersonalDiplomacySystem.TryFabricateClaimOnTarget(pKingdom, child, out unusedMsg);
                            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(pKingdom, child, -25);
                            CK3InstitutionSystem.LogPartitionSplit(parentName, child.name, heirName);
                            string splitMsg = string.Format("依「{0}」次嗣 {1} 携 {2} 独立裂土，互埋宣称！", lawName, heirName, child.name);
                            CK3KingdomArchive.RecordMilestone(pKingdom.id, "裂土", splitMsg, child.id, child.name);
                            CK3KingdomArchive.RecordMilestone(child.id, "裂土", splitMsg, pKingdom.id, parentName);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(splitMsg);
                        }
                    }

                    if (splitsDone > 0)
                    {
                        pKingdom.data.set(KeyLastPartitionYear, curYear);
                        PreviewCache.Remove(pKingdom.id);
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Succession crowning hook warning: " + ex.Message);
                }
            }
        }

        // =====================================================================
        // 3. Feudal Hereditary Vassals vs Bureaucratic Non-Hereditary Governors
        // =====================================================================

        [HarmonyPatch(typeof(ai.behaviours.CityBehCheckLeader), "checkFindLeader")]
        public static class Patch_CityBehCheckLeader_CheckFindLeader
        {
            public static bool Prefix(City pCity)
            {
                if (!IsActive() || pCity == null || pCity.hasLeader() || pCity.isGettingCaptured()) return true;
                Kingdom k = pCity.kingdom;
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return true;

                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                if (info == null || info.Gov < 0) return true;

                int fiefMode = CK3InstitutionSystem.GetCityFiefMode(pCity);

                // A. Feudal / Clan hereditary fief -> inherit inside ck3_vassal_clan_id!
                if (CK3InstitutionSystem.IsFeudalLikeGov(info.Gov) && fiefMode == CK3InstitutionSystem.FiefFeudalVassal)
                {
                    long vassalClanId = CK3InstitutionSystem.GetCityVassalClanId(pCity);
                    if (vassalClanId > 0L && World.world.clans != null)
                    {
                        Clan vClan = World.world.clans.get(vassalClanId);
                        if (vClan != null && vClan.units != null && vClan.units.Count > 0)
                        {
                            Actor heir = null;
                            int bestScore = -1;
                            for (int i = 0; i < vClan.units.Count; i++)
                            {
                                Actor u = vClan.units[i];
                                if (u == null || !u.isAlive() || u.isKing() || u.isCityLeader() || !u.isUnitFitToRule()) continue;
                                if (u.kingdom != k) continue;
                                int s = u.getAge() * 2 + (int)u.stewardship * 3 + (int)u.diplomacy * 2;
                                if (s > bestScore) { bestScore = s; heir = u; }
                            }
                            if (heir != null)
                            {
                                if (heir.city != pCity) heir.stopBeingWarrior();
                                heir.joinCity(pCity);
                                pCity.setLeader(heir, true);
                                return false;
                            }
                        }
                    }
                    return true;
                }

                // B. Administrative / Celestial province -> FORBID same-clan inheritance; appoint meritocratic governor!
                if (CK3InstitutionSystem.IsBureaucraticGov(info.Gov) && fiefMode == CK3InstitutionSystem.FiefAdminProvince)
                {
                    long prevClanId = CK3InstitutionSystem.GetCityLastGovClanId(pCity);
                    Actor governor = CK3InstitutionSystem.FindBestMeritocraticOfficial(k, prevClanId, null);
                    if (governor == null)
                    {
                        governor = CK3InstitutionSystem.FindBestMeritocraticOfficial(k, -1L, null);
                    }
                    if (governor != null)
                    {
                        if (governor.city != pCity) governor.stopBeingWarrior();
                        governor.joinCity(pCity);
                        pCity.setLeader(governor, true);
                        if (governor.hasClan() && governor.clan != null)
                        {
                            CK3InstitutionSystem.SetCityLastGovClanId(pCity, governor.clan.id);
                        }
                        return false;
                    }
                }

                return true;
            }
        }

        // =====================================================================
        // 4. Government, Succession Law & Culture/Script/Religion Tax & Warrior Modifiers
        // =====================================================================

        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.getTaxRateTribute))]
        public static class Patch_Kingdom_GetTaxRateTribute
        {
            public static void Postfix(Kingdom __instance, ref float __result)
            {
                if (!IsActive() || __instance == null || !__instance.isCiv()) return;
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(__instance);
                if (info == null || info.Gov < 0) return;

                float mul = 1.0f;
                if (CK3InstitutionSystem.IsBureaucraticGov(info.Gov))
                {
                    mul += 0.06f * info.CrownAuth;
                }
                else if (info.Gov == CK3InstitutionSystem.GovRepublic)
                {
                    mul += 0.14f;
                }
                else if (info.Gov == CK3InstitutionSystem.GovTribal)
                {
                    mul -= 0.15f;
                }

                if (info.SuccLaw == CK3InstitutionSystem.SuccRepublicanElective)
                {
                    mul += 0.10f; // 共和选举税收 +10%
                }

                if (info.Cities > 0)
                {
                    float civicShare = (float)(info.CivicCount + info.MetroCount) / info.Cities;
                    float milShare = (float)info.MilitaryCount / info.Cities;
                    mul += civicShare * 0.16f - milShare * 0.14f;
                }

                mul *= CK3WanguoMetaSystem.GetCultureScriptTaxMultiplier(__instance);
                __result = Mathf.Clamp(__result * mul, 0.05f, 0.85f);
            }
        }

        [HarmonyPatch(typeof(City), nameof(City.getMaxWarriors))]
        public static class Patch_City_GetMaxWarriors
        {
            public static void Postfix(City __instance, ref int __result)
            {
                if (!IsActive() || __instance == null || __result <= 0) return;
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(__instance.kingdom);
                if (info == null || info.Gov < 0) return;

                float mul = 1.0f;
                int prov = CK3InstitutionSystem.GetCityProvType(__instance);
                if (prov == CK3InstitutionSystem.ProvMilitary) mul += 0.35f;
                else if (prov == CK3InstitutionSystem.ProvMetropolitan) mul += 0.10f;
                else if (prov == CK3InstitutionSystem.ProvCivic) mul -= 0.20f;

                if (info.Gov == CK3InstitutionSystem.GovTribal || info.Gov == CK3InstitutionSystem.GovNomad)
                {
                    mul += 0.25f;
                }

                if (info.SuccLaw == CK3InstitutionSystem.SuccTribalElective) mul += 0.15f;
                else if (info.SuccLaw == CK3InstitutionSystem.SuccKurultai) mul += 0.20f;

                mul *= CK3WanguoMetaSystem.GetCultureReligionWarriorMultiplier(__instance.kingdom);
                __result = Mathf.Max(1, Mathf.RoundToInt(__result * mul));
            }
        }
    }
}
