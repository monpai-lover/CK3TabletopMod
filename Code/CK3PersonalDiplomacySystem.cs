using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public struct OpinionModifier
    {
        public string Label;
        public int Value;

        public OpinionModifier(string label, int value)
        {
            Label = label;
            Value = value;
        }
    }

    public sealed class PersonalRelationRecord
    {
        public long ActorA;
        public long ActorB;
        public int SwayBonus;        // Decays slowly over years (-100..+60)
        public int GiftBonus;        // Decays slowly over years (0..+50)
        public bool Married;         // Royal marriage pact between these rulers' houses
        public bool PersonalAlly;    // True CK3 personal alliance (expires on either ruler's death!)
        public bool Friend;          // Befriended (+40)
        public bool Rival;           // Rivalry (-45)
        public int LastSwayYear;
        public int LastGiftYear;
        public int SchemeFailPenalty;// Decays slowly

        public long OtherOf(long id)
        {
            return id == ActorA ? ActorB : ActorA;
        }
    }

    public sealed class FabricatedClaimRecord
    {
        public long ClaimantKingdomId;
        public int TitleTier;       // CK3InstitutionSystem.TierDuchy (2) or TierKingdom (3)
        public int TitleIndex;
        public string TitleName;
        public int StartYear;
        public int EndYear;

        public int YearsLeft(int curYear)
        {
            return Math.Max(0, EndYear - curYear);
        }
    }

    /// <summary>
    /// Complete CK3-Style Personal Ruler-to-Ruler Diplomacy Engine.
    /// Opinions, royal marriages, friendships, rivalries, alliances, 6-state AI diplomatic posture,
    /// and 30-year Fabricated Claims — persisted cleanly in .wbox map_stats!
    /// </summary>
    public static class CK3PersonalDiplomacySystem
    {
        private const string MapStatsKey = "ck3_personal_diplo";
        private const string ClaimsMapStatsKey = "ck3_claims_fab";
        private const string ClaimWaitKey = "ck3_claim_wait";

        public const int CbConquest = 0;
        public const int CbDeJureClaim = 1;
        public const int CbSubjugation = 2;
        public const int CbIndependence = 3;
        public const int CbLiberty = 4;
        public const int CbClaimLiege = 5;

        // 6-State Diplomatic Posture (国家 6 态看法)
        public const int PostureHostile = 0;    // 敌视
        public const int PostureWary = 1;       // 戒备
        public const int PosturePrey = 2;       // 可欺
        public const int PostureFriendly = 3;   // 友好
        public const int PostureDependent = 4;  // 依附
        public const int PostureNeutral = 5;    // 中立

        public const int FabricateClaimYears = 30;
        public const int FabricateClaimCostGold = 35;
        public const int FabricateClaimCooldownYears = 2;

        private static readonly Dictionary<string, PersonalRelationRecord> Relations = new Dictionary<string, PersonalRelationRecord>(64);
        private static readonly List<FabricatedClaimRecord> FabricatedClaims = new List<FabricatedClaimRecord>(32);
        private static readonly Dictionary<long, int> LastFabricateYearByKingdom = new Dictionary<long, int>(16);
        private static MapStats _loadedMap;
        private static SaveCustomData _loadedData;

        private static string PairKey(long a, long b)
        {
            return a < b ? (a + ":" + b) : (b + ":" + a);
        }

        public static void OnWorldCleared()
        {
            Relations.Clear();
            FabricatedClaims.Clear();
            LastFabricateYearByKingdom.Clear();
            _loadedMap = null;
            _loadedData = null;
        }

        public static void EnsureLoaded()
        {
            MapStats map = World.world?.map_stats;
            if (map != null && ReferenceEquals(map, _loadedMap) && ReferenceEquals(map.custom_data, _loadedData)) return;
            OnWorldCleared();
            if (map == null) return;
            _loadedMap = map;
            _loadedData = map.custom_data;
            if (_loadedData == null) return;
            string raw;
            World.world.map_stats.custom_data.get(MapStatsKey, out raw, string.Empty);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] items = raw.Split(';');
                for (int i = 0; i < items.Length; i++)
                {
                    string[] f = items[i].Split(',');
                    if (f.Length < 10) continue;
                    PersonalRelationRecord r = new PersonalRelationRecord();
                    if (!long.TryParse(f[0], out r.ActorA) || !long.TryParse(f[1], out r.ActorB)) continue;
                    int.TryParse(f[2], out r.SwayBonus);
                    int.TryParse(f[3], out r.GiftBonus);
                    int m, pa, fr, rv;
                    int.TryParse(f[4], out m); r.Married = m != 0;
                    int.TryParse(f[5], out pa); r.PersonalAlly = pa != 0;
                    int.TryParse(f[6], out fr); r.Friend = fr != 0;
                    int.TryParse(f[7], out rv); r.Rival = rv != 0;
                    int.TryParse(f[8], out r.LastSwayYear);
                    int.TryParse(f[9], out r.LastGiftYear);
                    if (f.Length >= 11) int.TryParse(f[10], out r.SchemeFailPenalty);
                    Relations[PairKey(r.ActorA, r.ActorB)] = r;
                }
            }

            // A survey can retire the only claim while the chancery is still
            // busy. Keep that short wait independent of the legal document.
            _loadedData.get(ClaimWaitKey, out string waiting, string.Empty);
            if (!string.IsNullOrEmpty(waiting))
            {
                foreach (string row in waiting.Split(';'))
                {
                    string[] fields = row.Split(',');
                    if (fields.Length == 2 && long.TryParse(fields[0], out long id) && id > 0 &&
                        int.TryParse(fields[1], out int issued)) LastFabricateYearByKingdom[id] = issued;
                }
            }
            string cRaw;
            World.world.map_stats.custom_data.get(ClaimsMapStatsKey, out cRaw, string.Empty);
            if (!string.IsNullOrEmpty(cRaw))
            {
                string[] cItems = cRaw.Split(';');
                for (int i = 0; i < cItems.Length; i++)
                {
                    if (string.IsNullOrEmpty(cItems[i])) continue;
                    string[] f = cItems[i].Split(',');
                    if (f.Length < 5) continue;
                    long cid;
                    int tier, idx, sy, ey;
                    if (long.TryParse(f[0], out cid) &&
                        int.TryParse(f[1], out tier) &&
                        int.TryParse(f[2], out idx) &&
                        int.TryParse(f[3], out sy) &&
                        int.TryParse(f[4], out ey))
                    {
                        if (cid <= 0 || idx < 0 || ey <= sy ||
                            (tier != CK3InstitutionSystem.TierDuchy && tier != CK3InstitutionSystem.TierKingdom)) continue;
                        // The document records the name at issue, even if a later
                        // culture, ruler or survey changes the local spelling.
                        string nm = f.Length >= 6 ? f[5] : string.Empty;
                        if (string.IsNullOrEmpty(nm))
                        {
                            DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(tier, idx);
                            nm = dt != null && dt.Named ? dt.Display : "#" + idx;
                        }
                        if (!LastFabricateYearByKingdom.TryGetValue(cid, out int latest) || sy > latest)
                            LastFabricateYearByKingdom[cid] = sy;
                        FabricatedClaims.Add(new FabricatedClaimRecord
                        {
                            ClaimantKingdomId = cid,
                            TitleTier = tier,
                            TitleIndex = idx,
                            TitleName = nm,
                            StartYear = sy,
                            EndYear = ey
                        });
                    }
                }
            }
        }

        internal static void ForecastClaims(CK3DeJureContinuity matches, int year, out int kept, out int lost)
        {
            EnsureLoaded();
            kept = lost = 0;
            foreach (FabricatedClaimRecord claim in FabricatedClaims)
            {
                if (year < claim.StartYear || year >= claim.EndYear) continue;
                if (matches.NewIndex(claim.TitleTier, claim.TitleIndex) < 0) lost++;
                else kept++;
            }
        }

        // Called only on confirmed surveys, while the previous register is
        // still addressable. Title indices and name continuity are independent.
        internal static void RebindClaims(CK3DeJureContinuity matches)
        {
            if (matches == null) return;
            EnsureLoaded();
            if (FabricatedClaims.Count == 0) return;
            for (int i = FabricatedClaims.Count - 1; i >= 0; i--)
            {
                FabricatedClaimRecord claim = FabricatedClaims[i];
                int replacement = matches.NewIndex(claim.TitleTier, claim.TitleIndex);
                if (replacement < 0) FabricatedClaims.RemoveAt(i);
                else claim.TitleIndex = replacement;
            }
            FlushToMapStats();
        }

        public static void FlushToMapStats()
        {
            // A save can precede the first diplomacy lookup after loading.
            // Leave the untouched ledger intact, including a replacement save on the same map.
            if (_loadedMap == null || !ReferenceEquals(World.world?.map_stats, _loadedMap) ||
                !ReferenceEquals(_loadedMap.custom_data, _loadedData)) return;
            if (_loadedData == null) _loadedData = _loadedMap.custom_data = new SaveCustomData();
            if (Relations.Count == 0)
            {
                World.world.map_stats.custom_data.set(MapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder sb = new StringBuilder(256);
                foreach (KeyValuePair<string, PersonalRelationRecord> kv in Relations)
                {
                    PersonalRelationRecord r = kv.Value;
                    if (r == null) continue;
                    if (r.SwayBonus == 0 && r.GiftBonus == 0 && !r.Married && !r.PersonalAlly && !r.Friend && !r.Rival && r.SchemeFailPenalty == 0) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(r.ActorA).Append(',')
                      .Append(r.ActorB).Append(',')
                      .Append(r.SwayBonus).Append(',')
                      .Append(r.GiftBonus).Append(',')
                      .Append(r.Married ? 1 : 0).Append(',')
                      .Append(r.PersonalAlly ? 1 : 0).Append(',')
                      .Append(r.Friend ? 1 : 0).Append(',')
                      .Append(r.Rival ? 1 : 0).Append(',')
                      .Append(r.LastSwayYear).Append(',')
                      .Append(r.LastGiftYear).Append(',')
                      .Append(r.SchemeFailPenalty);
                }
                World.world.map_stats.custom_data.set(MapStatsKey, sb.ToString());
            }

            int year = Date.getCurrentYear();
            var wait = new StringBuilder();
            foreach (var issued in LastFabricateYearByKingdom)
            {
                if (issued.Value > year || (long)year - issued.Value >= FabricateClaimCooldownYears) continue;
                if (wait.Length > 0) wait.Append(';');
                wait.Append(issued.Key).Append(',').Append(issued.Value);
            }
            _loadedData.set(ClaimWaitKey, wait.ToString());
            if (FabricatedClaims.Count == 0)
            {
                World.world.map_stats.custom_data.set(ClaimsMapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder cb = new StringBuilder(128);
                for (int i = 0; i < FabricatedClaims.Count; i++)
                {
                    FabricatedClaimRecord c = FabricatedClaims[i];
                    if (c == null) continue;
                    if (cb.Length > 0) cb.Append(';');
                    string safeName = string.IsNullOrEmpty(c.TitleName) ? string.Empty : c.TitleName.Replace(';', ' ').Replace(',', ' ');
                    cb.Append(c.ClaimantKingdomId).Append(',')
                      .Append(c.TitleTier).Append(',')
                      .Append(c.TitleIndex).Append(',')
                      .Append(c.StartYear).Append(',')
                      .Append(c.EndYear).Append(',')
                      .Append(safeName);
                }
                World.world.map_stats.custom_data.set(ClaimsMapStatsKey, cb.ToString());
            }
        }

        public static PersonalRelationRecord GetRecord(Actor a, Actor b, bool create)
        {
            if (a == null || b == null || a.id == b.id) return null;
            EnsureLoaded();
            string key = PairKey(a.id, b.id);
            PersonalRelationRecord rec;
            if (!Relations.TryGetValue(key, out rec) && create)
            {
                rec = new PersonalRelationRecord
                {
                    ActorA = Math.Min(a.id, b.id),
                    ActorB = Math.Max(a.id, b.id),
                    LastSwayYear = -99,
                    LastGiftYear = -99
                };
                Relations[key] = rec;
            }
            return rec;
        }

        public static Actor GetRulerOf(Kingdom k)
        {
            if (k == null || !k.isAlive()) return null;
            return (k.hasKing() && k.king != null && k.king.isAlive()) ? k.king : null;
        }

        public static bool ArePersonallyAllied(Kingdom ka, Kingdom kb)
        {
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) return false;
            PersonalRelationRecord rec = GetRecord(a, b, false);
            return rec != null && rec.PersonalAlly;
        }

        public static bool AreRoyallyMarried(Kingdom ka, Kingdom kb)
        {
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) return false;
            PersonalRelationRecord rec = GetRecord(a, b, false);
            return rec != null && rec.Married;
        }

        /// <summary>
        /// Evaluates ruler B's personal opinion of ruler A (-100..+100) with itemized CK3 modifiers.
        /// </summary>
        public static int EvaluateOpinion(Kingdom ka, Kingdom kb, out List<OpinionModifier> mods)
        {
            mods = new List<OpinionModifier>(10);
            if (ka == null || kb == null || ka == kb) return 0;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);

            int total = 0;

            // Realm & heritage traits
            if (a != null && b != null && a.hasClan() && b.hasClan() && a.clan == b.clan)
            {
                mods.Add(new OpinionModifier(CK3InstitutionSystem.L("同家族宗室", "Same Dynasty"), 20));
                total += 20;
            }
            if (ka.getCulture() != null && kb.getCulture() != null && ka.getCulture() == kb.getCulture())
            {
                mods.Add(new OpinionModifier(CK3InstitutionSystem.L("同文化认同", "Same Culture"), 15));
                total += 15;
            }
            if (ka.getReligion() != null && kb.getReligion() != null)
            {
                if (ka.getReligion() == kb.getReligion())
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("共同信仰", "Same Faith"), 12));
                    total += 12;
                }
                else
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("异教猜忌", "Different Faith"), -16));
                    total -= 16;
                }
            }

            // Real Culture Circle, Script Mutual Intelligibility (书同文), Ethnic Policy & Religion Tolerance Diplomacy!
            total += CK3WanguoMetaSystem.GetCulturalDiplomacyOpinionBonus(ka, kb, mods);

            // Feudal Elective & Clan Merit vassal opinion bonus
            if (CK3TributarySystem.GetHegemon(kb) == ka)
            {
                KingdomInstitution aInfo = CK3InstitutionSystem.GetInfo(ka);
                if (aInfo != null)
                {
                    if (aInfo.SuccLaw == CK3InstitutionSystem.SuccFeudalElective)
                    {
                        mods.Add(new OpinionModifier(CK3InstitutionSystem.L("选帝侯共治礼遇", "Feudal Elective Voice"), 12));
                        total += 12;
                    }
                    else if (aInfo.SuccLaw == CK3InstitutionSystem.SuccClanMerit)
                    {
                        mods.Add(new OpinionModifier(CK3InstitutionSystem.L("氏族择贤服众", "Clan Merit Prestige"), 8));
                        total += 8;
                    }
                }
            }

            // Personal Monarch Trait Compatibility
            if (a != null && b != null)
            {
                if (a.hasTrait("ambitious") && b.hasTrait("ambitious"))
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("野心勃勃相忌", "Ambitious Clash"), -15));
                    total -= 15;
                }
                if ((a.hasTrait("honest") && b.hasTrait("honest")) || (a.hasTrait("peaceful") && b.hasTrait("peaceful")))
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("性情相投", "Kindred Virtue"), 14));
                    total += 14;
                }
                if (a.hasTrait("deceitful") || a.hasTrait("evil"))
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("品行不端/阴鸷", "Deceitful/Cruel"), -12));
                    total -= 12;
                }
                if (b.hasTrait("paranoid"))
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("生性多疑", "Paranoid"), -8));
                    total -= 8;
                }
            }

            // Feudal & War State
            if (ka.isEnemy(kb))
            {
                mods.Add(new OpinionModifier(CK3InstitutionSystem.L("正在交战", "At War"), -45));
                total -= 45;
            }
            else if (CK3TributarySystem.GetHegemon(ka) == kb)
            {
                if (CK3TributarySystem.IsWithholdingTribute(ka))
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("抗税拒贡", "Withholding Tribute"), -25));
                    total -= 25;
                }
                else
                {
                    int fv = CK3TributarySystem.HasCouncilSeat(ka) ? 20 : 12;
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("效忠封臣", "Loyal Vassal"), fv));
                    total += fv;
                }
            }
            else if (CK3TributarySystem.GetHegemon(kb) == ka)
            {
                int ob = CK3TributarySystem.GetObligation(kb);
                if (ob >= CK3TributarySystem.ObligationHarsh)
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("重税苛政", "Harsh Contract"), -22));
                    total -= 22;
                }
                else if (ob <= CK3TributarySystem.ObligationLenient)
                {
                    mods.Add(new OpinionModifier(CK3InstitutionSystem.L("宽仁待下", "Lenient Contract"), 15));
                    total += 15;
                }
            }

            // Personal Ruler-to-Ruler Record
            PersonalRelationRecord rec = (a != null && b != null) ? GetRecord(a, b, false) : null;
            if (rec != null)
            {
                if (rec.Married) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("王室联姻", "Royal Marriage"), 35)); total += 35; }
                if (rec.PersonalAlly) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("私人同盟", "Personal Alliance"), 25)); total += 25; }
                if (rec.Friend) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("结为挚友", "Close Friend"), 40)); total += 40; }
                if (rec.Rival) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("宫廷宿敌", "Sworn Rival"), -45)); total -= 45; }
                if (rec.SwayBonus != 0) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("外交拉拢", "Swayed"), rec.SwayBonus)); total += rec.SwayBonus; }
                if (rec.GiftBonus != 0) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("厚礼馈赠", "Sent Gift"), rec.GiftBonus)); total += rec.GiftBonus; }
                if (rec.SchemeFailPenalty != 0) { mods.Add(new OpinionModifier(CK3InstitutionSystem.L("阴谋败露", "Failed Scheme"), rec.SchemeFailPenalty)); total += rec.SchemeFailPenalty; }
            }

            return Mathf.Clamp(total, -100, 100);
        }

        // =====================================================================
        // Personal Ruler Diplomatic Actions
        // =====================================================================
        public static bool TrySway(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("一方当前处于摄政状态，无法进行君主私人外交", "One realm has no living ruler."); return false; }
            PersonalRelationRecord rec = GetRecord(a, b, true);
            int y = Date.getCurrentYear();
            if (y - rec.LastSwayYear < 1)
            {
                msg = CK3InstitutionSystem.L("今年已对 " + b.getName() + " 开展过拉拢，请来年再试", "Already swayed this ruler this year.");
                return false;
            }
            int gain = 16 + (a.hasTrait("charming") || a.hasTrait("wise") ? 8 : 0) - (b.hasTrait("paranoid") ? 6 : 0);
            gain = Mathf.Clamp(gain, 8, 28);
            rec.SwayBonus = Mathf.Clamp(rec.SwayBonus + gain, -100, 50);
            rec.LastSwayYear = y;

            List<OpinionModifier> mods;
            int op = EvaluateOpinion(ka, kb, out mods);
            string extra = string.Empty;
            if (!rec.Friend && !rec.Rival && op >= 55 && UnityEngine.Random.value < 0.35f)
            {
                rec.Friend = true;
                extra = CK3InstitutionSystem.L("，且二人相见恨晚，结为【挚友】！", " — became CLOSE FRIENDS!");
            }
            CK3LordPlaySystem.ApplyVassalActionDelta(10, -5,
                "遣使拉拢 " + kb.name + " 君主 " + b.getName() + "（好感 +" + gain + "）",
                "Swayed " + b.getName() + " of " + kb.name + " (+" + gain + ").");
            msg = string.Format(CK3InstitutionSystem.L("💌 拉拢 {0}：好感 +{1}（当前 {2:+#;-#;0}）{3}", "Swayed {0}: +{1} ({2}){3}"),
                b.getName(), gain, op, extra);
            return true;
        }

        public static bool TrySendGift(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("需要双方均有在位君主方可赠礼", "Both realms need living rulers."); return false; }
            const int cost = 30;
            if (a.data.money < cost)
            {
                msg = CK3InstitutionSystem.L("己方君主私库不足（需 30 金，当前 " + a.data.money + " 金）", "Need 30 ruler gold.");
                return false;
            }
            a.data.money -= cost;
            b.data.money += cost;
            PersonalRelationRecord rec = GetRecord(a, b, true);
            int bonus = 28 + (b.hasTrait("greedy") ? 12 : 0);
            rec.GiftBonus = Mathf.Clamp(rec.GiftBonus + bonus, 0, 50);
            rec.LastGiftYear = Date.getCurrentYear();
            msg = string.Format(CK3InstitutionSystem.L("🎁 向 {0} 馈赠 30 金：私人好感 +{1}", "Sent 30g gift to {0}: +{1} Opinion"), b.getName(), bonus);
            return true;
        }

        public static bool TryArrangeMarriage(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("一方无在位君主，无法缔结王室联姻", "Both realms need living rulers."); return false; }
            if (ka.isEnemy(kb)) { msg = CK3InstitutionSystem.L("交战期间无法联姻", "Cannot marry while at war."); return false; }
            PersonalRelationRecord rec = GetRecord(a, b, true);
            if (rec.Married) { msg = CK3InstitutionSystem.L("双方王室已缔结联姻！", "Already united by royal marriage."); return false; }

            List<OpinionModifier> mods;
            int op = EvaluateOpinion(ka, kb, out mods);
            if (op < -5)
            {
                msg = string.Format(CK3InstitutionSystem.L("对方君主 {0} 拒绝联姻（需好感 ≥ -5，当前 {1:+#;-#;0}）", "Refused marriage (need >= -5, current {1})."),
                    b.getName(), op);
                return false;
            }
            rec.Married = true;
            rec.Rival = false;
            // Also reflect as genuine WorldBox lovers when both monarchs are free & opposite sex
            if (!a.hasLover() && !b.hasLover() && a.data.sex != b.data.sex)
            {
                a.becomeLoversWith(b);
            }
            CK3LordPlaySystem.ApplyVassalActionDelta(25, -10,
                "与 " + kb.name + " 君主 " + b.getName() + " 缔结王室联姻（好感+35）！",
                "Arranged a Royal Marriage with " + b.getName() + "!");
            msg = string.Format(CK3InstitutionSystem.L("💍 王室联姻成约！{0} 与 {1} 结为姻亲（好感 +35，已解锁私人结盟！）", "Royal Marriage formed between {0} and {1}!"),
                a.getName(), b.getName());
            return true;
        }

        public static bool TryFormPersonalAlliance(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("双方均需在位君主方可缔结私人盟约", "Both realms need living rulers."); return false; }
            if (ka.isEnemy(kb)) { msg = CK3InstitutionSystem.L("交战中无法结盟", "Cannot ally while at war."); return false; }
            PersonalRelationRecord rec = GetRecord(a, b, true);
            if (rec.PersonalAlly) { msg = CK3InstitutionSystem.L("双方君主已结成私人同盟！", "Already personally allied."); return false; }

            List<OpinionModifier> mods;
            int op = EvaluateOpinion(ka, kb, out mods);
            if (op < 35 && !rec.Married && !rec.Friend)
            {
                msg = string.Format(CK3InstitutionSystem.L("结盟被拒：需私人好感 ≥ +35，或先缔结【王室联姻】/成为【挚友】（当前 {0:+#;-#;0}）", "Need +35 Opinion or Marriage/Friendship (cur {0})."), op);
                return false;
            }

            rec.PersonalAlly = true;
            // Sync into WorldBox's freed native Alliance so armies actually assist each other!
            if (World.world != null && World.world.alliances != null)
            {
                Alliance al = ka.hasAlliance() ? ka.getAlliance() : (kb.hasAlliance() ? kb.getAlliance() : null);
                if (al == null) World.world.alliances.newAlliance(ka, kb);
                else
                {
                    if (ka.getAlliance() != al) al.join(ka, true, true);
                    if (kb.getAlliance() != al) al.join(kb, true, true);
                }
            }
            CK3LordPlaySystem.ApplyVassalActionDelta(30, -8,
                "与 " + kb.name + " 君主 " + b.getName() + " 缔结私人同盟（任一君主驾崩即失效）！",
                "Formed a Personal Alliance with " + b.getName() + "!");
            msg = string.Format(CK3InstitutionSystem.L("🤝 私人同盟达成！{0} 与 {1} 互为援军（任一君主去世后需重新续盟）", "Personal Alliance signed between {0} and {1}!"),
                a.getName(), b.getName());
            return true;
        }

        public static bool TryBreakPersonalAlliance(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a != null && b != null)
            {
                PersonalRelationRecord rec = GetRecord(a, b, true);
                rec.PersonalAlly = false;
                rec.SwayBonus = Mathf.Clamp(rec.SwayBonus - 25, -100, 50);
            }
            if (ka != null && kb != null && ka.hasAlliance() && ka.getAlliance() == kb.getAlliance())
            {
                ka.getAlliance().leave(kb, true);
            }
            msg = CK3InstitutionSystem.L("已撕毁与 " + (kb != null ? kb.name : "") + " 的私人同盟（好感 -25）", "Broke personal alliance (-25 Opinion).");
            return true;
        }

        public static bool TryDenounce(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("需要双方均有在位君主", "Need living rulers."); return false; }
            PersonalRelationRecord rec = GetRecord(a, b, true);
            rec.Friend = false;
            rec.Rival = true;
            rec.SwayBonus = Mathf.Clamp(rec.SwayBonus - 30, -100, 50);
            CK3LordPlaySystem.ApplyVassalActionDelta(20, 6,
                "公开斥责 " + kb.name + " 君主 " + b.getName() + "，二人结为宿敌（威望+20）！",
                "Denounced " + b.getName() + " as a rival (+20 Prestige).");
            msg = string.Format(CK3InstitutionSystem.L("😠 已公开斥责 {0}！威望 +20，二人结为【宿敌】", "Denounced {0}: now Rivals!"), b.getName());
            return true;
        }

        public static bool TryMurderScheme(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            Actor a = GetRulerOf(ka);
            Actor b = GetRulerOf(kb);
            if (a == null || b == null) { msg = CK3InstitutionSystem.L("对方暂无在位君主可刺杀", "No living target ruler."); return false; }
            const int cost = 55;
            if (a.data.money < cost) { msg = CK3InstitutionSystem.L("私库不足（需 55 金筹措刺杀密谋）", "Need 55 gold for scheme."); return false; }
            a.data.money -= cost;

            float chance = 0.42f + (a.hasTrait("deceitful") ? 0.18f : 0f) + (a.hasTrait("genius") ? 0.12f : 0f) - (b.hasTrait("paranoid") ? 0.18f : 0f);
            chance = Mathf.Clamp(chance, 0.15f, 0.80f);
            if (UnityEngine.Random.value < chance)
            {
                string victim = b.getName();
                b.dieSimpleNone();
                CK3LordPlaySystem.ApplyVassalActionDelta(25, 12,
                    "密谋得逞！暗杀了 " + kb.name + " 君主 " + victim + "！",
                    "Murder scheme succeeded against " + victim + "!");
                msg = string.Format(CK3InstitutionSystem.L("🗡 密谋得逞！{0} 的君主 {1} 暴毙身亡（对方同盟随君主去世瓦解）", "Assassinated {1} of {0}!"), kb.name, victim);
                CK3TributarySystem.BumpHierarchyVersion();
                return true;
            }
            else
            {
                PersonalRelationRecord rec = GetRecord(a, b, true);
                rec.SchemeFailPenalty = Math.Max(-80, rec.SchemeFailPenalty - 50);
                rec.Rival = true;
                msg = string.Format(CK3InstitutionSystem.L("⚠ 刺杀败露！{0} 对你恨之入骨（好感 -50，结为宿敌）", "Scheme exposed! {0} is now your sworn rival."), b.getName());
                return false;
            }
        }

        public static bool TryDeclareWarWithCB(Kingdom ka, Kingdom kb, int cbKind, out string msg)
        {
            msg = string.Empty;
            if (ka == null || kb == null || ka == kb || !ka.isAlive() || !kb.isAlive()) { msg = "目标无效"; return false; }
            if (ka.isEnemy(kb)) { msg = CK3InstitutionSystem.L("已在交战中！", "Already at war."); return false; }

            // Break personal alliance cleanly if declaring war
            if (ArePersonallyAllied(ka, kb))
            {
                string bm;
                TryBreakPersonalAlliance(ka, kb, out bm);
            }

            // Route Liege-directed CBs straight into CK3TributarySystem
            if (cbKind == CbIndependence || cbKind == CbLiberty || cbKind == CbClaimLiege)
            {
                int fk = cbKind == CbIndependence ? CK3TributarySystem.FeudalWarIndependence
                       : (cbKind == CbLiberty ? CK3TributarySystem.FeudalWarLiberty : CK3TributarySystem.FeudalWarClaimLiege);
                return CK3TributarySystem.TryStartVassalWar(ka, fk, true, out msg);
            }

            WarTypeAsset wt = WarTypeLibrary.normal ?? WarTypeLibrary.spite;
            War w = World.world.diplomacy != null ? World.world.diplomacy.startWar(ka, kb, wt) : World.world.wars.newWar(ka, kb, wt);
            if (w == null) { msg = CK3InstitutionSystem.L("宣战失败", "War declaration failed."); return false; }

            string cbName;
            if (cbKind == CbSubjugation)
            {
                CK3TributarySystem.RegisterFeudalWar(w.id, CK3TributarySystem.FeudalWarSubjugation);
                cbName = CK3InstitutionSystem.L("迫使称臣战", "Subjugation War");
            }
            else if (cbKind == CbDeJureClaim)
            {
                cbName = CK3InstitutionSystem.L("法理宣称战", "De Jure Claim");
            }
            else
            {
                cbName = CK3InstitutionSystem.L("征服战争", "Conquest War");
            }

            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            CK3LordPlaySystem.ApplyVassalActionDelta(15, 4,
                "以【" + cbName + "】为由向 " + kb.name + " 正式宣战！",
                "Declared " + cbName + " on " + kb.name + "!");
            msg = string.Format(CK3InstitutionSystem.L("⚔ 已以「{0}」向 {1} 宣战！", "Declared {0} on {1}!"), cbName, kb.name);
            return true;
        }

        public static bool TrySueForPeace(Kingdom ka, Kingdom kb, out string msg)
        {
            msg = string.Empty;
            if (ka == null || kb == null || World.world == null || World.world.wars == null) { msg = "无效"; return false; }
            foreach (War w in ka.getWars())
            {
                if (w != null && w.isAlive() && !w.hasEnded() &&
                    ((w.main_attacker == ka && w.main_defender == kb) || (w.main_attacker == kb && w.main_defender == ka)))
                {
                    World.world.wars.endWar(w, WarWinner.Peace);
                    msg = CK3InstitutionSystem.L("🕊 已与 " + kb.name + " 停战议和", "Signed peace with " + kb.name);
                    return true;
                }
            }
            msg = CK3InstitutionSystem.L("当前无双方主战", "No direct war found.");
            return false;
        }

        // =====================================================================
        // T2 6-State Diplomatic Posture (4-Factor AI Attitude) & Direct Opinion Helper
        // =====================================================================

        /// <summary>Directly modifies personal sway opinion between rulers of a and b (used by vassal subsidies &amp; faction appeasement).</summary>
        public static void AddDirectOpinionBonus(Kingdom a, Kingdom b, int swayDelta)
        {
            if (a == null || b == null || a == b || swayDelta == 0) return;
            Actor ra = GetRulerOf(a);
            Actor rb = GetRulerOf(b);
            if (ra == null || rb == null) return;
            PersonalRelationRecord rec = GetRecord(ra, rb, true);
            if (rec == null) return;
            rec.SwayBonus = Mathf.Clamp(rec.SwayBonus + swayDelta, -100, 60);
        }

        /// <summary>
        /// Evaluates viewer's 6-state diplomatic posture toward target based on 4 factors:
        /// threat (relative military power), worth (territorial/claim interest), trust (personal opinion), kinship (culture/dynasty/vassalage).
        /// </summary>
        public static int EvaluatePosture(Kingdom viewer, Kingdom target, out string labelZh, out string reasonZh)
        {
            labelZh = CK3InstitutionSystem.L("中立", "Neutral");
            reasonZh = CK3InstitutionSystem.L("局势平稳，尚无明显倾向", "Balanced standing");
            if (viewer == null || target == null || viewer == target || !viewer.isAlive() || !target.isAlive())
                return PostureNeutral;

            List<OpinionModifier> mods;
            int trust = EvaluateOpinion(target, viewer, out mods);

            float vPow = viewer.countTotalWarriors() + viewer.countCities() * 8f + 10f;
            float tPow = target.countTotalWarriors() + target.countCities() * 8f + 10f;
            float threat = tPow / Math.Max(1f, vPow); // >1 means target is stronger

            bool isVassalOfTarget = CK3TributarySystem.GetHegemon(viewer) == target;
            bool isLiegeOfTarget = CK3TributarySystem.GetHegemon(target) == viewer;
            bool allied = ArePersonallyAllied(viewer, target) || (viewer.hasAlliance() && viewer.getAlliance() == target.getAlliance());
            bool married = AreRoyallyMarried(viewer, target);
            bool sameCult = viewer.getCulture() != null && target.getCulture() != null && viewer.getCulture() == target.getCulture();
            Actor vr = GetRulerOf(viewer);
            Actor tr = GetRulerOf(target);
            bool sameClan = vr != null && tr != null && vr.hasClan() && tr.hasClan() && vr.clan == tr.clan;
            int kinship = (sameCult ? 15 : 0) + (sameClan ? 20 : 0) + (married ? 20 : 0) + (isVassalOfTarget || isLiegeOfTarget ? 15 : 0);

            // Worth: does viewer have claims or de jure interest on target's cities?
            int worth = 0;
            if (target.cities != null)
            {
                int lim = Math.Min(target.cities.Count, 10);
                for (int i = 0; i < lim; i++)
                {
                    City tc = target.cities[i];
                    if (tc == null || !tc.isAlive()) continue;
                    if (HasValidClaimOnCity(viewer, tc)) { worth += 30; break; }
                }
            }
            if (CK3TributarySystem.HasTributeDefaultCB(viewer, target)) worth += 25;

            // 1. Hostile (敌视)
            if (viewer.isEnemy(target) || trust <= -35 || (worth >= 25 && trust < 0))
            {
                labelZh = CK3InstitutionSystem.L("敌视", "Hostile");
                reasonZh = viewer.isEnemy(target)
                    ? CK3InstitutionSystem.L("兵戎相见，势同水火", "Currently at war")
                    : (worth >= 25
                        ? CK3InstitutionSystem.L("怀有宣称且心存敌意", "Holds claims with low trust")
                        : string.Format(CK3InstitutionSystem.L("好感过低（{0}），敌意深重", "Deep distrust ({0})"), trust));
                return PostureHostile;
            }

            // 2. Dependent (依附)
            if ((isVassalOfTarget && trust >= -10) || (threat >= 2.0f && (trust + kinship) >= 15))
            {
                labelZh = CK3InstitutionSystem.L("依附", "Dependent");
                reasonZh = isVassalOfTarget
                    ? CK3InstitutionSystem.L("称臣效忠，仰仗宗主庇护", "Loyal vassal under protection")
                    : CK3InstitutionSystem.L("实力悬殊且关系融洽，倾向依附强国", "Seeks protection from stronger power");
                return PostureDependent;
            }

            // 3. Friendly (友好)
            if (allied || married || (trust >= 25) || (trust >= 10 && kinship >= 25))
            {
                labelZh = CK3InstitutionSystem.L("友好", "Friendly");
                reasonZh = allied
                    ? CK3InstitutionSystem.L("同盟互信，守望相助", "Allied realms")
                    : (married
                        ? CK3InstitutionSystem.L("王室联姻，亲善和睦", "Bound by royal marriage")
                        : string.Format(CK3InstitutionSystem.L("好感甚佳（{0:+#;-#;0}），亲善往来", "Warm relations ({0:+#;-#;0})"), trust));
                return PostureFriendly;
            }

            // 4. Prey (可欺)
            if (threat <= 0.55f && trust < 15 && !isLiegeOfTarget)
            {
                labelZh = CK3InstitutionSystem.L("可欺", "Prey");
                reasonZh = CK3InstitutionSystem.L("军力远胜对方，视其为可趁之机", "Views target as weak and ripe for expansion");
                return PosturePrey;
            }

            // 5. Wary (戒备)
            if (threat >= 1.45f || trust <= -10 || worth >= 20)
            {
                labelZh = CK3InstitutionSystem.L("戒备", "Wary");
                reasonZh = threat >= 1.45f
                    ? string.Format(CK3InstitutionSystem.L("对方兵锋甚盛（威胁 {0:F1}×），严加防范", "Threatened by military power ({0:F1}x)"), threat)
                    : CK3InstitutionSystem.L("利害相冲，保持高度戒备", "Conflicting interests; guarded");
                return PostureWary;
            }

            // 6. Neutral (中立)
            labelZh = CK3InstitutionSystem.L("中立", "Neutral");
            reasonZh = string.Format(CK3InstitutionSystem.L("势均力敌，好感 {0:+#;-#;0}，观望局势", "Balanced ({0:+#;-#;0}); watching developments"), trust);
            return PostureNeutral;
        }

        public static Color PostureColor(int posture)
        {
            switch (posture)
            {
                case PostureHostile: return CK3WanguoTheme.ColWarRed;
                case PostureWary: return CK3WanguoTheme.ColWarn;
                case PosturePrey: return CK3WanguoTheme.ColCinnabarBright;
                case PostureFriendly: return CK3WanguoTheme.ColGood;
                case PostureDependent: return CK3WanguoTheme.ColAzure;
                case PostureNeutral:
                default: return CK3WanguoTheme.ColMuted;
            }
        }

        // =====================================================================
        // T2 30-Year Fabricated Claims (制造宣称 · map_stats["ck3_claims_fab"])
        // =====================================================================

        public static List<FabricatedClaimRecord> GetActiveClaims(Kingdom claimant)
        {
            List<FabricatedClaimRecord> list = new List<FabricatedClaimRecord>(4);
            if (claimant == null || !claimant.isAlive()) return list;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < FabricatedClaims.Count; i++)
            {
                FabricatedClaimRecord r = FabricatedClaims[i];
                if (r != null && r.ClaimantKingdomId == claimant.id && r.StartYear <= curYear && r.EndYear > curYear)
                    list.Add(r);
            }
            return list;
        }

        public static bool HasValidClaimOnCity(Kingdom claimant, City c)
        {
            if (claimant == null || c == null || !claimant.isAlive() || !c.isAlive()) return false;
            EnsureLoaded();
            if (FabricatedClaims.Count == 0) return false;

            int di, ki, ei;
            CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei);
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < FabricatedClaims.Count; i++)
            {
                FabricatedClaimRecord r = FabricatedClaims[i];
                if (r == null || r.ClaimantKingdomId != claimant.id || r.StartYear > curYear || r.EndYear <= curYear) continue;
                if (r.TitleTier == CK3InstitutionSystem.TierDuchy && r.TitleIndex == di && di >= 0) return true;
                if (r.TitleTier == CK3InstitutionSystem.TierKingdom && r.TitleIndex == ki && ki >= 0) return true;
            }
            return false;
        }

        public static bool TryFabricateClaimOnTarget(Kingdom claimant, Kingdom target, out string msg)
        {
            return TryFabricateClaimOnTarget(claimant, target, CK3CourtAuthority.Ruler(claimant), out msg);
        }

        internal static bool TryFabricateClaimOnTarget(Kingdom claimant, Kingdom target, Actor signer, out string msg)
        {
            return FileClaim(claimant, target, signer, false, out msg);
        }

        // An independent partition creates rival succession rights. It is not
        // an instruction from the player to commission two paid documents.
        internal static void GrantPartitionClaim(Kingdom claimant, Kingdom target)
        {
            FileClaim(claimant, target, null, true, out _);
        }

        private static bool FileClaim(Kingdom claimant, Kingdom target, Actor ruler, bool inherited, out string msg)
        {
            msg = string.Empty;
            if (claimant == null || target == null || claimant == target || !claimant.isAlive() || !target.isAlive())
            {
                msg = CK3InstitutionSystem.L("制造宣称目标无效。", "Invalid claim target.");
                return false;
            }
            if (target.cities == null || target.cities.Count == 0)
            {
                msg = CK3InstitutionSystem.L("目标国家无城邑可宣称。", "Target has no cities.");
                return false;
            }

            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            int lastY;
            if (LastFabricateYearByKingdom.TryGetValue(claimant.id, out lastY) && lastY <= curYear &&
                (long)curYear - lastY < FabricateClaimCooldownYears)
            {
                int left = FabricateClaimCooldownYears - (curYear - lastY);
                msg = string.Format(CK3InstitutionSystem.L("外交官正在整理案卷（冷却剩余 {0} 年）。", "Diplomats on cooldown ({0}y left)."), left);
                return false;
            }

            bool Signed()
            {
                return !SmoothLoader.isLoading() && !CK3MapReplaySystem.IsReplaying &&
                    CK3CourtAuthority.Live(target) && ruler != null && CK3CourtAuthority.Ruler(claimant) == ruler &&
                    CK3CourtAuthority.CanSign(claimant, ruler);
            }
            if (!inherited && !Signed())
            {
                msg = CK3InstitutionSystem.L("请由本国在位君主签发宣称。", "The current ruler must sign the claim.");
                return false;
            }
            if (!inherited && ruler.money < FabricateClaimCostGold)
            {
                msg = string.Format(CK3InstitutionSystem.L("君主私库不足（制造宣称需 {0} 金，现有 {1} 金）。", "Need {0}g to fabricate claim (have {1}g)."), FabricateClaimCostGold, ruler.money);
                return false;
            }

            // Pick closest/border city of target whose Duchy (or Kingdom) we don't already claim or hold
            int bestTier = -1;
            int bestIdx = -1;
            string bestTitleName = string.Empty;
            City seat = null;
            float bestDistSq = float.MaxValue;
            Vector2 myRef = (claimant.capital != null && claimant.capital.isAlive()) ? claimant.capital.city_center : Vector2.zero;
            bool hasMyRef = claimant.capital != null && claimant.capital.isAlive();

            for (int i = 0; i < target.cities.Count; i++)
            {
                City tc = target.cities[i];
                if (tc == null || !tc.isAlive()) continue;
                int di, ki, ei;
                CK3InstitutionSystem.GetCityDeJure(tc, out di, out ki, out ei);

                int candTier = -1;
                int candIdx = -1;
                if (di >= 0 && !AlreadyClaimsTitle(claimant.id, CK3InstitutionSystem.TierDuchy, di, curYear))
                {
                    DeJureTitle d = CK3InstitutionSystem.GetDuchy(di);
                    if (d != null && d.HolderId != claimant.id)
                    {
                        candTier = CK3InstitutionSystem.TierDuchy;
                        candIdx = di;
                    }
                }
                if (candTier < 0 && ki >= 0 && !AlreadyClaimsTitle(claimant.id, CK3InstitutionSystem.TierKingdom, ki, curYear))
                {
                    DeJureTitle kTitle = CK3InstitutionSystem.GetDeJureKingdom(ki);
                    if (kTitle != null && kTitle.HolderId != claimant.id)
                    {
                        candTier = CK3InstitutionSystem.TierKingdom;
                        candIdx = ki;
                    }
                }
                if (candTier < 0) continue;

                float distSq = hasMyRef ? (tc.city_center - myRef).sqrMagnitude : 0f;
                // Strong bonus if directly adjacent to claimant's cities
                if (tc.neighbours_cities != null)
                {
                    foreach (City nb in tc.neighbours_cities)
                    {
                        if (nb != null && nb.isAlive() && nb.kingdom == claimant) { distSq *= 0.1f; break; }
                    }
                }
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestTier = candTier;
                    bestIdx = candIdx;
                    seat = tc;
                    DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(candTier, candIdx);
                    bestTitleName = (dt != null && dt.Named) ? dt.Display : (tc.name + CK3InstitutionSystem.L("法理领", " Territory"));
                }
            }

            if (bestTier < 0 || bestIdx < 0)
            {
                msg = CK3InstitutionSystem.L("已持有目标全部邻近法理头衔的宣称。", "You already hold claims on target's territories.");
                return false;
            }

            var document = new FabricatedClaimRecord
            {
                ClaimantKingdomId = claimant.id,
                TitleTier = bestTier,
                TitleIndex = bestIdx,
                TitleName = bestTitleName,
                StartYear = curYear,
                EndYear = curYear + FabricateClaimYears
            };
            if (!inherited)
            {
                MapStats map = _loadedMap;
                SaveCustomData data = _loadedData;
                bool lord = CK3LordPlaySystem.IsActive;
                long targetId = target.id;
                DeJureTitle title = CK3InstitutionSystem.GetDeJureTitle(bestTier, bestIdx);
                if (!CK3CourtFunds.Settle(ruler, -FabricateClaimCostGold, () =>
                {
                    if (!Signed() || lord != CK3LordPlaySystem.IsActive || map == null ||
                        !ReferenceEquals(map, World.world.map_stats) || !ReferenceEquals(data, map.custom_data) ||
                        !ReferenceEquals(_loadedMap, map) || !ReferenceEquals(_loadedData, data) ||
                        Date.getCurrentYear() != curYear || claimant.id != document.ClaimantKingdomId ||
                        target.id != targetId || seat == null || !seat.isAlive() || seat.kingdom != target ||
                        title == null || title.HolderId == claimant.id ||
                        title != CK3InstitutionSystem.GetDeJureTitle(bestTier, bestIdx)) return false;
                    CK3InstitutionSystem.GetCityDeJure(seat, out int duchy, out int kingdom, out _);
                    return (bestTier == CK3InstitutionSystem.TierDuchy ? duchy : kingdom) == bestIdx &&
                        !AlreadyClaimsTitle(claimant.id, bestTier, bestIdx, curYear);
                }))
                {
                    msg = CK3InstitutionSystem.L("未能结算，请重新核对宣称与私库。", "Recheck the claim and treasury. No charge.");
                    return false;
                }
            }
            LastFabricateYearByKingdom[claimant.id] = curYear;
            FabricatedClaims.Add(document);

            // Target slightly dislikes claim fabrication
            AddDirectOpinionBonus(claimant, target, -12);
            FlushToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            if (inherited) return true;
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == claimant)
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(15, 3,
                    "遣使伪造古谱，获得了对「" + bestTitleName + "」的 30 年法理宣称（割地价码减半）！",
                    "Fabricated 30y claim on " + bestTitleName + " (0.5x peace cost)!");
            }

            msg = string.Format(
                CK3InstitutionSystem.L("📜 宣称落成：获得对「{0}」的 {1} 年法理宣称（耗 {2} 金，和约割地价码 0.5×）！",
                    "Fabricated {1}y claim on {0} ({2}g, 0.5x peace cost)!"),
                bestTitleName, FabricateClaimYears, FabricateClaimCostGold);
            return true;
        }

        private static bool AlreadyClaimsTitle(long claimantId, int tier, int idx, int curYear)
        {
            for (int i = 0; i < FabricatedClaims.Count; i++)
            {
                FabricatedClaimRecord r = FabricatedClaims[i];
                if (r != null && r.ClaimantKingdomId == claimantId && r.TitleTier == tier && r.TitleIndex == idx &&
                    r.StartYear <= curYear && r.EndYear > curYear)
                    return true;
            }
            return false;
        }

        private static readonly List<string> _toRemoveScratch = new List<string>(16);

        /// <summary>Yearly decay, personal alliance expiry, and fabricated claim expiration.</summary>
        public static void YearlyTick()
        {
            if (World.world == null || World.world.units == null) return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            for (int i = FabricatedClaims.Count - 1; i >= 0; i--)
            {
                FabricatedClaimRecord c = FabricatedClaims[i];
                Kingdom ck = (c != null && World.world.kingdoms != null) ? World.world.kingdoms.get(c.ClaimantKingdomId) : null;
                if (c == null || curYear >= c.EndYear || ck == null || !ck.isAlive())
                {
                    FabricatedClaims.RemoveAt(i);
                }
            }
            // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)

            if (Relations.Count == 0) return;

            _toRemoveScratch.Clear();
            foreach (KeyValuePair<string, PersonalRelationRecord> kv in Relations)
            {
                PersonalRelationRecord r = kv.Value;
                if (r == null) continue;
                Actor a = World.world.units.get(r.ActorA);
                Actor b = World.world.units.get(r.ActorB);
                bool aAlive = a != null && a.isAlive();
                bool bAlive = b != null && b.isAlive();

                if (!aAlive || !bAlive)
                {
                    // True CK3 rule: Personal alliance dies with the monarch!
                    if (r.PersonalAlly && aAlive && bAlive == false && a.kingdom != null && a.kingdom.hasAlliance())
                    {
                        // Leave alliance cleanly only if it contains no other living personal allies
                        r.PersonalAlly = false;
                    }
                    _toRemoveScratch.Add(kv.Key);
                    continue;
                }

                // Gentle annual decay on temporary modifiers
                if (r.SwayBonus > 0) r.SwayBonus = Math.Max(0, r.SwayBonus - 2);
                else if (r.SwayBonus < 0) r.SwayBonus = Math.Min(0, r.SwayBonus + 2);
                if (r.GiftBonus > 0) r.GiftBonus = Math.Max(0, r.GiftBonus - 3);
                if (r.SchemeFailPenalty < 0) r.SchemeFailPenalty = Math.Min(0, r.SchemeFailPenalty + 3);
            }

            for (int i = 0; i < _toRemoveScratch.Count; i++) Relations.Remove(_toRemoveScratch[i]);
        }
    }
}
