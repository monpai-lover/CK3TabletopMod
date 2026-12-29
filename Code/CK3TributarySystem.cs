using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class FeudalFactionInfo
    {
        public int Type;            // 0=Independence, 1=Autonomy, 2=Claimant, 3=Decentralize
        public string NameZh;
        public long LeaderId;
        public string LeaderName;
        public List<long> MemberIds = new List<long>(8);
        public int TotalWarriors;
        public int LiegeWarriors;
        public float PowerRatio;
    }

    public sealed partial class PendingFactionUltimatum
    {
        internal readonly MapStats SourceMap = World.world?.map_stats;
    }

    public sealed class AnnualTributePact
    {
        public long PayerId;
        public long ReceiverId;
        public int GoldPerYear;
        public int StartYear;
        public int EndYear;
        internal int LastPaidYear = int.MinValue;

        public int YearsLeft(int curYear)
        {
            return Math.Max(0, EndYear - curYear);
        }
    }

    /// <summary>
    /// Independent Multi-Tier Feudal Vassal &amp; Tributary System (Decoupled from WorldBox Alliance).
    /// - Direct domain = City (driven by native Kingdom.getMaxCities()).
    /// - Vassal = real Kingdom entity linked via persistent custom_data (ck3_liege_id, ck3_vassal_kind, ck3_obligation, ck3_council_seat).
    /// - Native WorldBox Alliance is freed back for genuine allies &amp; Rebel Faction Coalitions!
    /// - Supports multi-tier chains (Hegemony -> Empire -> Kingdom -> Duchy -> County/City),
    ///   Feudal Wars (Independence / Liberty / Claim Liege / Revocation) via WarTypeLibrary.rebellion,
    ///   4 Feudal Factions + Ultimatums, Annual Tribute Pacts (澶渊岁币), Vassal Subsidies,
    ///   automatic war-time map reveal, and full playable vassal intrigue/contracts!
    /// </summary>
    public static class CK3TributarySystem
    {
        // Legacy Alliance key (auto-migrated cleanly on first load/tick)
        private const string LegacyKeyHegemonId = "ck3_hegemon_id";
        private const string LegacyKeyTributeRate = "ck3_tributary_rate";

        // Independent per-Kingdom persistent keys (.wbox custom_data)
        private const string KeyLiegeId = "ck3_liege_id";
        private const string KeyVassalKind = "ck3_vassal_kind";          // 0=Tributary, 1=DeJure, 2=Granted
        private const string KeyObligation = "ck3_obligation";          // 0=Lenient(10%), 1=Standard(20%), 2=Harsh(30%)
        private const string KeyCouncilSeat = "ck3_council_seat";       // bool
        private const string KeyWithholdTribute = "ck3_withhold_trib";  // bool
        private const string KeyFromGrant = "ck3_vassal_from_grant";    // bool
        private const string KeyWarMapStats = "ck3_feudal_wars";        // compact "warId:kind;..."
        private const string KeyAnnualTributesMapStats = "ck3_annual_tributes";

        // Vassal kind constants
        public const int KindTributary = 0;
        public const int KindDeJure = 1;
        public const int KindGranted = 2;

        // Obligation tiers (tax rate)
        public const int ObligationLenient = 0;   // 10%
        public const int ObligationStandard = 1;  // 20%
        public const int ObligationHarsh = 2;     // 30%

        // Feudal war kinds
        public const int FeudalWarNone = 0;
        public const int FeudalWarIndependence = 1;
        public const int FeudalWarLiberty = 2;
        public const int FeudalWarClaimLiege = 3;
        public const int FeudalWarRevocation = 4;
        public const int FeudalWarSubjugation = 5;
        public const int FeudalWarUprising = 6;

        // T2: 4 Feudal Factions (4 大封建派系)
        public const int FactionIndependence = 0;   // 割据独立派
        public const int FactionAutonomy = 1;       // 诸侯自治派
        public const int FactionClaimant = 2;       // 宗室换君派
        public const int FactionDecentralize = 3;   // 分权派
        public const float FactionUltimatumThreshold = 0.80f;
        public const int AnnualTributeDurationYears = 15;

        public static PendingFactionUltimatum ActivePlayerFactionUltimatum { get; private set; }
        private static bool _answeringFaction;
        private static readonly Dictionary<string, int> FactionCooldownUntilYear = new Dictionary<string, int>(16);
        private static readonly Dictionary<long, int> VassalSubsidyCalmUntilYear = new Dictionary<long, int>(16);
        private static readonly List<AnnualTributePact> AnnualTributes = new List<AnnualTributePact>(16);
        private static readonly Dictionary<string, int> TributeDefaultCbUntilYear = new Dictionary<string, int>(16);
        private static bool _tributesLoaded;

        public static void RegisterFeudalWar(long warId, int kind)
        {
            if (warId <= 0L || kind <= 0) return;
            if (!_warKindsLoaded) LoadWarKindsFromMapStats();
            _warKinds[warId] = kind;
        }

        // WorldBox Mode CK3 Vassal Hierarchy Expansion State (Plain double-click / breadcrumb bar)
        public static readonly HashSet<long> ExpandedRealmIds = new HashSet<long>();
        public static readonly HashSet<long> ExpandedCityKingdomIds = new HashSet<long>();
        public static int HierarchyVersion { get; private set; }
        public static bool AutoReleaseExcessVassals = true;

        // Active feudal war registry (war.id -> FeudalWarKind), persisted in map_stats.custom_data
        private static readonly Dictionary<long, int> _warKinds = new Dictionary<long, int>(16);
        private static bool _warKindsLoaded;
        private static bool _migratedLegacyAlliances;
        private static bool _syncingVassalAlliances;
        private static bool _logRegistered;
        private static string _locLang = string.Empty;

        public static bool IsSyncingAlliances { get { return _syncingVassalAlliances; } }

        // O(1) Feudal Hierarchy Cache (eliminates O(K^2) full-world string dictionary scans!)
        private static readonly Dictionary<long, long> _cachedLiegeId = new Dictionary<long, long>(128);
        private static readonly Dictionary<long, List<Kingdom>> _cachedVassals = new Dictionary<long, List<Kingdom>>(64);
        private static readonly Dictionary<long, bool> _cachedCouncilSeat = new Dictionary<long, bool>(128);
        private static int _cacheVersion = -1;
        private static float _cacheLastRefreshTime = -999f;
        private static bool _cacheDirty = true;

        // Reusable yearly scratch maps (zero per-year GC)
        private static readonly Dictionary<long, int> _payersByLiegeScratch = new Dictionary<long, int>(32);
        private static readonly Dictionary<long, int> _goldByLiegeScratch = new Dictionary<long, int>(32);

        public static int TotalExpandedCount
        {
            get { return ExpandedRealmIds.Count + ExpandedCityKingdomIds.Count; }
        }

        public static void InvalidateHierarchyCache()
        {
            _cacheDirty = true;
        }

        public static void BumpHierarchyVersion()
        {
            HierarchyVersion++;
            _cacheDirty = true;
        }

        public static void OnWorldCleared()
        {
            ExpandedRealmIds.Clear();
            ExpandedCityKingdomIds.Clear();
            _warKinds.Clear();
            _warKindsLoaded = false;
            _migratedLegacyAlliances = false;
            _syncingVassalAlliances = false;
            ActivePlayerFactionUltimatum = null;
            FactionCooldownUntilYear.Clear();
            VassalSubsidyCalmUntilYear.Clear();
            AnnualTributes.Clear();
            TributeDefaultCbUntilYear.Clear();
            _tributesLoaded = false;
            _cachedLiegeId.Clear();
            _cachedVassals.Clear();
            _cachedCouncilSeat.Clear();
            _cacheVersion = -1;
            _cacheLastRefreshTime = -999f;
            _cacheDirty = true;
            _payersByLiegeScratch.Clear();
            _goldByLiegeScratch.Clear();
            HierarchyVersion++;
        }

        private static void EnsureHierarchyCache()
        {
            float now = Time.unscaledTime;
            if (!_cacheDirty && _cacheVersion == HierarchyVersion && (now - _cacheLastRefreshTime) < 2.0f)
                return;

            _cacheDirty = false;
            _cacheVersion = HierarchyVersion;
            _cacheLastRefreshTime = now;

            _cachedLiegeId.Clear();
            _cachedCouncilSeat.Clear();
            foreach (KeyValuePair<long, List<Kingdom>> kv in _cachedVassals)
            {
                kv.Value.Clear();
            }

            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return;

            List<Kingdom> all = World.world.kingdoms.list;
            for (int i = 0; i < all.Count; i++)
            {
                Kingdom k = all[i];
                if (k == null || !k.isAlive() || k.data == null) continue;
                long lid;
                k.data.get(KeyLiegeId, out lid, -1L);
                if (lid > 0L && lid != k.id)
                {
                    Kingdom liege = World.world.kingdoms.get(lid);
                    if (liege != null && liege.isAlive() && liege.isCiv())
                    {
                        _cachedLiegeId[k.id] = lid;
                        List<Kingdom> vlist;
                        if (!_cachedVassals.TryGetValue(lid, out vlist))
                        {
                            vlist = new List<Kingdom>(4);
                            _cachedVassals[lid] = vlist;
                        }
                        vlist.Add(k);

                        bool seat;
                        k.data.get(KeyCouncilSeat, out seat, false);
                        if (seat) _cachedCouncilSeat[k.id] = true;
                    }
                    else
                    {
                        // Clean stale pointer if liege died
                        k.data.set(KeyLiegeId, -1L);
                        k.data.set(KeyVassalKind, KindTributary);
                        k.data.set(KeyCouncilSeat, false);
                        k.data.set(KeyWithholdTribute, false);
                    }
                }
            }
        }

        public static void LoadWarKindsFromMapStats()
        {
            _warKindsLoaded = true;
            _warKinds.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            string raw;
            World.world.map_stats.custom_data.get(KeyWarMapStats, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (string.IsNullOrEmpty(p)) continue;
                int colon = p.IndexOf(':');
                if (colon <= 0 || colon >= p.Length - 1) continue;
                long wid;
                int kind;
                if (long.TryParse(p.Substring(0, colon), out wid) && int.TryParse(p.Substring(colon + 1), out kind) && kind > 0)
                {
                    _warKinds[wid] = kind;
                }
            }
        }

        public static void FlushWarKindsToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (!_warKindsLoaded) LoadWarKindsFromMapStats();
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            if (_warKinds.Count == 0)
            {
                World.world.map_stats.custom_data.set(KeyWarMapStats, string.Empty);
                return;
            }
            StringBuilder sb = new StringBuilder(128);
            foreach (KeyValuePair<long, int> kv in _warKinds)
            {
                if (kv.Value <= 0) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append(':').Append(kv.Value);
            }
            World.world.map_stats.custom_data.set(KeyWarMapStats, sb.ToString());
        }

        private static void EnsureLoadedAndMigrated()
        {
            if (!_warKindsLoaded) LoadWarKindsFromMapStats();
            if (_migratedLegacyAlliances) return;
            if (World.world == null || World.world.kingdoms == null || World.world.alliances == null || World.world.alliances.list == null) return;
            _migratedLegacyAlliances = true;

            try
            {
                List<Alliance> list = new List<Alliance>(World.world.alliances.list);
                int migrated = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    Alliance al = list[i];
                    if (al == null || !al.isAlive() || al.data == null || al.kingdoms_list == null) continue;
                    long hid = GetAllianceHegemonId(al);
                    if (hid <= 0L) continue;

                    Kingdom heg = World.world.kingdoms.get(hid);
                    List<Kingdom> members = new List<Kingdom>(al.kingdoms_list);
                    if (heg != null && heg.isAlive())
                    {
                        for (int m = 0; m < members.Count; m++)
                        {
                            Kingdom vk = members[m];
                            if (vk == null || !vk.isAlive() || vk.id == heg.id) continue;
                            if (GetRawLiegeId(vk) <= 0L && !WouldCreateCycle(heg, vk))
                            {
                                string djNm;
                                bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(heg, vk, out djNm);
                                bool fromGrant = false;
                                if (vk.data != null) vk.data.get(KeyFromGrant, out fromGrant, false);
                                SetLiegeFields(vk, heg.id, fromGrant ? KindGranted : (isDj ? KindDeJure : KindTributary), ObligationStandard);
                                migrated++;
                            }
                            al.leave(vk, true);
                        }
                    }
                    al.data.set(LegacyKeyHegemonId, -1L);
                }
                if (migrated > 0)
                {
                    HierarchyVersion++;
                    Debug.Log("[CK3TabletopMod] Migrated " + migrated + " legacy Alliance vassals to independent ck3_liege_id chain.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Legacy alliance migration warning: " + ex.Message);
            }

            // Immediately sync all existing vassals into their Top Sovereign's Alliance (heals loaded saves on frame 1!)
            SyncAllVassalAlliances();
        }

        // =====================================================================
        // Automatic Vassal <-> Sovereign Alliance Synchronization
        // - Non-rebelling vassals (at all depth tiers) automatically join their Top Sovereign's Alliance!
        // - Leaving/dissolving Sovereign's Alliance brings vassals out cleanly (zero stranded vassals!).
        // - Rebelling vassals leave the Sovereign's Alliance before starting Feudal Wars so rebel coalitions work cleanly.
        // =====================================================================

        private static void CollectAllDescendantVassals(Kingdom root, List<Kingdom> outList, HashSet<long> visited)
        {
            if (root == null || !root.isAlive() || outList == null || visited == null) return;
            List<Kingdom> direct = GetVassals(root);
            for (int i = 0; i < direct.Count; i++)
            {
                Kingdom v = direct[i];
                if (v == null || !v.isAlive() || !visited.Add(v.id)) continue;
                outList.Add(v);
                CollectAllDescendantVassals(v, outList, visited);
            }
        }

        private static bool IsRebellingAgainstAnySuperior(Kingdom vassal)
        {
            if (vassal == null || !vassal.isAlive()) return false;
            Kingdom cur = GetHegemon(vassal);
            int guard = 0;
            while (cur != null && cur.isAlive() && guard++ < 8)
            {
                if (vassal.isEnemy(cur)) return true;
                cur = GetHegemon(cur);
            }
            return false;
        }

        private static void LeaveAllianceCleanly(Kingdom k, Alliance al)
        {
            if (k == null || al == null || !al.isAlive()) return;
            if (!al.hasKingdom(k)) return;
            al.leave(k, true);
        }

        public static void CheckDissolveSingleRealmAlliance(Alliance al)
        {
            if (_syncingVassalAlliances || al == null || !al.isAlive()) return;
            _syncingVassalAlliances = true;
            try
            {
                DissolveIfSingleRealmNormalAlliance(al);
            }
            finally
            {
                _syncingVassalAlliances = false;
            }
        }

        private static void DissolveIfSingleRealmNormalAlliance(Alliance al)
        {
            if (al == null || !al.isAlive() || al.isForcedType() || World.world == null || World.world.alliances == null)
                return;
            if (al.kingdoms_list == null || al.kingdoms_list.Count == 0) return;

            long firstTopId = -1L;
            bool hasMultipleSovereigns = false;
            for (int i = 0; i < al.kingdoms_list.Count; i++)
            {
                Kingdom m = al.kingdoms_list[i];
                if (m == null || !m.isAlive()) continue;
                Kingdom top = GetTopSovereign(m) ?? m;
                if (firstTopId < 0L) firstTopId = top.id;
                else if (top.id != firstTopId) { hasMultipleSovereigns = true; break; }
            }
            if (!hasMultipleSovereigns)
            {
                World.world.alliances.dissolveAlliance(al);
            }
        }

        /// <summary>
        /// Synchronizes every non-rebelling descendant vassal under the Top Sovereign of <paramref name="anyRealm"/>
        /// so all vassals automatically join (or leave with) their Sovereign's Alliance!
        /// </summary>
        public static void SyncRealmAllianceWithVassals(Kingdom anyRealm)
        {
            if (_syncingVassalAlliances || anyRealm == null || !anyRealm.isAlive() || World.world == null || World.world.alliances == null)
                return;
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;

            _syncingVassalAlliances = true;
            try
            {
                Kingdom top = GetTopSovereign(anyRealm) ?? anyRealm;
                if (top == null || !top.isAlive()) return;

                List<Kingdom> descendants = new List<Kingdom>(12);
                HashSet<long> visited = new HashSet<long> { top.id };
                CollectAllDescendantVassals(top, descendants, visited);
                if (descendants.Count == 0) return;

                Alliance topAl = top.hasAlliance() ? top.getAlliance() : null;
                if (topAl != null && !topAl.isAlive()) topAl = null;

                List<Alliance> touchedOldAlliances = null;

                for (int i = 0; i < descendants.Count; i++)
                {
                    Kingdom v = descendants[i];
                    if (v == null || !v.isAlive()) continue;
                    if (IsRebellingAgainstAnySuperior(v)) continue;

                    Alliance vAl = v.hasAlliance() ? v.getAlliance() : null;
                    if (vAl != null && !vAl.isAlive()) vAl = null;

                    if (topAl != null)
                    {
                        if (vAl == topAl) continue;
                        if (vAl != null)
                        {
                            LeaveAllianceCleanly(v, vAl);
                            if (touchedOldAlliances == null) touchedOldAlliances = new List<Alliance>(2);
                            if (!touchedOldAlliances.Contains(vAl)) touchedOldAlliances.Add(vAl);
                        }
                        topAl.join(v, pRecalc: true, pForce: true);
                    }
                    else
                    {
                        // Sovereign is not in any alliance -> loyal vassal must not stay stranded in a foreign alliance!
                        if (vAl != null)
                        {
                            LeaveAllianceCleanly(v, vAl);
                            if (touchedOldAlliances == null) touchedOldAlliances = new List<Alliance>(2);
                            if (!touchedOldAlliances.Contains(vAl)) touchedOldAlliances.Add(vAl);
                        }
                    }
                }

                if (topAl != null && topAl.isAlive())
                {
                    DissolveIfSingleRealmNormalAlliance(topAl);
                }
                if (touchedOldAlliances != null)
                {
                    for (int i = 0; i < touchedOldAlliances.Count; i++)
                    {
                        DissolveIfSingleRealmNormalAlliance(touchedOldAlliances[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] SyncRealmAllianceWithVassals warning: " + ex.Message);
            }
            finally
            {
                _syncingVassalAlliances = false;
            }
        }

        public static void SyncAllVassalAlliances()
        {
            if (_syncingVassalAlliances || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return;
            List<Kingdom> ks = World.world.kingdoms.list;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                if (GetHegemon(k) != null) continue; // Only drive from each independent Top Sovereign
                if (CountTributaries(k) <= 0) continue;
                SyncRealmAllianceWithVassals(k);
            }
        }

        private static void LeaveLiegeAllianceForRebellion(Kingdom rebel, Kingdom liege)
        {
            if (rebel == null || !rebel.isAlive() || !rebel.hasAlliance()) return;
            Alliance rAl = rebel.getAlliance();
            if (rAl == null || !rAl.isAlive()) return;
            Kingdom top = liege != null ? (GetTopSovereign(liege) ?? liege) : null;
            if ((liege != null && rAl.hasKingdom(liege)) || (top != null && rAl.hasKingdom(top)))
            {
                _syncingVassalAlliances = true;
                try
                {
                    LeaveAllianceCleanly(rebel, rAl);
                }
                finally
                {
                    _syncingVassalAlliances = false;
                }
            }
        }

        private static long GetRawLiegeId(Kingdom k)
        {
            if (k == null || k.data == null) return -1L;
            EnsureHierarchyCache();
            long lid;
            return _cachedLiegeId.TryGetValue(k.id, out lid) ? lid : -1L;
        }

        private static void SetLiegeFields(Kingdom vassal, long liegeId, int kind, int obligation)
        {
            if (vassal == null || vassal.data == null) return;
            // A new treaty can repeat the old parties and terms. Returning the
            // emperor must release only the agreement created by his reception.
            vassal.data.set("ck3_hostage_contract", false);
            vassal.data.set(KeyLiegeId, liegeId);
            if (liegeId > 0L)
            {
                vassal.data.set(KeyVassalKind, kind);
                vassal.data.set(KeyObligation, Mathf.Clamp(obligation, ObligationLenient, ObligationHarsh));
                vassal.data.set(KeyWithholdTribute, false);
            }
            else
            {
                vassal.data.set(KeyVassalKind, KindTributary);
                vassal.data.set(KeyCouncilSeat, false);
                vassal.data.set(KeyWithholdTribute, false);
            }
            _cacheDirty = true;
            if (liegeId <= 0L) CK3InstitutionSystem.RefreshCityCapBonus(vassal);
        }

        private static bool WouldCreateCycle(Kingdom proposedLiege, Kingdom vassal)
        {
            if (proposedLiege == null || vassal == null) return true;
            if (proposedLiege.id == vassal.id) return true;
            Kingdom cur = proposedLiege;
            for (int depth = 0; depth < 10 && cur != null; depth++)
            {
                long nextId = GetRawLiegeId(cur);
                if (nextId <= 0L) return false;
                if (nextId == vassal.id) return true;
                cur = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(nextId) : null;
            }
            return false;
        }

        // =====================================================================
        // Contract / Status Accessors
        // =====================================================================
        public static int GetVassalKind(Kingdom vassal)
        {
            if (vassal == null || vassal.data == null) return KindTributary;
            int kind;
            vassal.data.get(KeyVassalKind, out kind, KindTributary);
            return kind;
        }

        public static string GetVassalKindLabel(Kingdom vassal)
        {
            int k = GetVassalKind(vassal);
            if (k == KindGranted) return CK3InstitutionSystem.L("分封", "Grant");
            if (k == KindDeJure) return CK3InstitutionSystem.L("法理", "De Jure");
            return CK3InstitutionSystem.L("朝贡", "Trib");
        }

        public static int GetObligation(Kingdom vassal)
        {
            if (vassal == null || vassal.data == null) return ObligationStandard;
            int ob;
            vassal.data.get(KeyObligation, out ob, ObligationStandard);
            return Mathf.Clamp(ob, ObligationLenient, ObligationHarsh);
        }

        public static float GetObligationRate(Kingdom vassal)
        {
            int ob = GetObligation(vassal);
            if (ob <= ObligationLenient) return 0.10f;
            if (ob >= ObligationHarsh) return 0.30f;
            return 0.20f;
        }

        // The preview and annual collection use the same rounding and de jure premium.
        internal static int AnnualDues(Kingdom liege, Kingdom vassal, int purse, out bool rightful)
        {
            rightful = CK3InstitutionSystem.IsRightfulDeJureLiege(liege, vassal, out _);
            if (purse < 5) return 0;
            float rate = GetObligationRate(vassal);
            if (rightful) rate = Mathf.Min(0.35f, rate + 0.05f);
            return Math.Max(1, Mathf.RoundToInt(purse * rate));
        }

        public static string GetObligationLabel(int ob)
        {
            if (ob <= ObligationLenient) return CK3InstitutionSystem.L("宽松(10%)", "Low(10%)");
            if (ob >= ObligationHarsh) return CK3InstitutionSystem.L("严苛(30%)", "High(30%)");
            return CK3InstitutionSystem.L("标准(20%)", "Norm(20%)");
        }

        public static bool HasCouncilSeat(Kingdom vassal)
        {
            if (vassal == null || vassal.isRekt()) return false;
            EnsureLoadedAndMigrated();
            EnsureHierarchyCache();
            bool seat;
            return _cachedCouncilSeat.TryGetValue(vassal.id, out seat) && seat && GetHegemon(vassal) != null;
        }

        public static bool TryToggleCouncilSeatByLiege(Kingdom liege, Kingdom vassal, out string msg)
        {
            msg = "仅可裁决本国直属且未交战的封臣。";
            if (!CanConfer(liege, vassal) || !CK3CourtAuthority.MayRule(liege)) return false;
            bool next = !HasCouncilSeat(vassal);
            vassal.data.set(KeyCouncilSeat, next);
            _cacheDirty = true;
            CK3InstitutionSystem.RefreshCityCapBonus(vassal);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = next
                ? string.Format("🏛 已赐予 {0} 御前议席（直辖上限+1，有助于安抚封臣）", vassal.name)
                : string.Format("已收回 {0} 的御前议席（可能导致其心生不满）", vassal.name);
            return true;
        }

        public static bool TrySetObligationByLiege(Kingdom liege, Kingdom vassal, int obligation, out string msg)
        {
            msg = "仅可裁决本国直属且未交战的封臣。";
            if (!CanConfer(liege, vassal) || !CK3CourtAuthority.MayRule(liege)) return false;
            if (obligation < ObligationLenient || obligation > ObligationHarsh)
            {
                msg = "契约档位无效。";
                return false;
            }
            vassal.data.set(KeyObligation, obligation);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format("📜 已将 {0} 的封建契约调整为 {1}", vassal.name, GetObligationLabel(obligation));
            return true;
        }

        public static bool IsWithholdingTribute(Kingdom vassal)
        {
            if (vassal == null || vassal.data == null) return false;
            bool w;
            vassal.data.get(KeyWithholdTribute, out w, false);
            return w && GetHegemon(vassal) != null;
        }

        public static int GetFeudalWarKind(War w)
        {
            if (w == null) return FeudalWarNone;
            if (!_warKindsLoaded) LoadWarKindsFromMapStats();
            int kind;
            return _warKinds.TryGetValue(w.id, out kind) ? kind : FeudalWarNone;
        }

        public static string GetFeudalWarLabel(int kind)
        {
            switch (kind)
            {
                case FeudalWarIndependence: return CK3InstitutionSystem.L("独立战争", "Independence");
                case FeudalWarLiberty: return CK3InstitutionSystem.L("自由降权战", "Liberty War");
                case FeudalWarClaimLiege: return CK3InstitutionSystem.L("夺位宣称战", "Claim Liege");
                case FeudalWarRevocation: return CK3InstitutionSystem.L("抗命回收战", "Revocation");
                case FeudalWarSubjugation: return CK3InstitutionSystem.L("迫使称臣战", "Subjugation");
                case FeudalWarUprising: return CK3InstitutionSystem.L("平叛镇压战", "Uprising");
                default: return string.Empty;
            }
        }

        /// <summary>True when a vassal is actively fighting its direct liege (or top sovereign).</summary>
        public static bool IsRebellingAgainstLiege(Kingdom k)
        {
            if (k == null || !k.isAlive()) return false;
            Kingdom liege = GetHegemon(k);
            if (liege != null && k.isEnemy(liege)) return true;
            Kingdom top = GetTopSovereign(k);
            if (top != null && top != k && top != liege && k.isEnemy(top)) return true;
            return false;
        }

        /// <summary>True if two kingdoms share the exact same direct liege.</summary>
        public static bool AreFellowVassals(Kingdom a, Kingdom b)
        {
            if (a == null || b == null || a == b) return false;
            Kingdom la = GetHegemon(a);
            if (la == null) return false;
            return la == GetHegemon(b);
        }

        /// <summary>True if possibleLiege is anywhere above k in the feudal chain.</summary>
        public static bool IsInRealmOf(Kingdom k, Kingdom possibleLiege)
        {
            if (k == null || possibleLiege == null) return false;
            Kingdom cur = k;
            for (int depth = 0; depth < 8 && cur != null; depth++)
            {
                Kingdom liege = GetHegemon(cur);
                if (liege == null || liege == cur) break;
                if (liege == possibleLiege) return true;
                cur = liege;
            }
            return false;
        }

        // =====================================================================
        // Hierarchy Resolution & Map Display (with War-Time Auto-Reveal!)
        // =====================================================================
        public static Kingdom GetTopSovereign(Kingdom k)
        {
            Kingdom cur = k;
            for (int depth = 0; depth < 8 && cur != null; depth++)
            {
                Kingdom liege = GetHegemon(cur);
                if (liege == null || liege == cur) break;
                cur = liege;
            }
            return cur;
        }

        public static bool ResolveDisplayedMetaForKingdomMode(TileZone zone, out IMetaObject meta, out MetaType resolvedType, out Kingdom liegeForColor)
        {
            meta = null;
            resolvedType = MetaType.Kingdom;
            liegeForColor = null;
            if (zone == null || zone.city == null || !zone.city.isAlive()) return false;
            City c = zone.city;
            Kingdom directK = c.kingdom;
            if (directK == null || !directK.isAlive() || directK.isNeutral() || directK.wild || !directK.isCiv()) return false;

            Kingdom top = GetTopSovereign(directK);
            if (top == null || !top.isAlive()) top = directK;

            // Independent realm (no liege)
            if (top == directK)
            {
                if (ExpandedCityKingdomIds.Contains(directK.id))
                {
                    meta = c;
                    resolvedType = MetaType.City;
                    liegeForColor = directK;
                    return true;
                }
                meta = directK;
                resolvedType = MetaType.Kingdom;
                return true;
            }

            // War-Time Auto-Reveal: if this vassal is actively fighting its liege/top sovereign,
            // ALWAYS break it out visually even when the realm is folded!
            bool inRebellion = IsRebellingAgainstLiege(directK);
            if (!inRebellion && !ExpandedRealmIds.Contains(top.id))
            {
                meta = top;
                resolvedType = MetaType.Kingdom;
                return true;
            }

            // Show direct vassal (or drill into its Cities if expanded)
            if (ExpandedCityKingdomIds.Contains(directK.id))
            {
                meta = c;
                resolvedType = MetaType.City;
                liegeForColor = directK;
                return true;
            }
            meta = directK;
            resolvedType = MetaType.Kingdom;
            liegeForColor = top;
            return true;
        }

        public static Color32 GetHarmoniousVassalColor(Kingdom liege, long childId)
        {
            ColorAsset ca = liege != null ? liege.getColor() : null;
            Color baseCol = ca != null ? (Color)ca.getColorMain32() : new Color(0.65f, 0.55f, 0.42f, 1f);
            float h, s, v;
            Color.RGBToHSV(baseCol, out h, out s, out v);
            unchecked
            {
                uint hash = (uint)((childId * 2654435761L) ^ (childId >> 13));
                float hShift = (((hash & 255u) / 255.0f) - 0.5f) * 0.095f;
                float sShift = ((((hash >> 8) & 255u) / 255.0f) - 0.5f) * 0.16f;
                float vShift = ((((hash >> 16) & 255u) / 255.0f) - 0.5f) * 0.24f;
                h = (h + hShift + 1.0f) % 1.0f;
                s = Mathf.Clamp(s + sShift, 0.24f, 0.90f);
                v = Mathf.Clamp(v + vShift, 0.34f, 0.92f);
            }
            return (Color32)Color.HSVToRGB(h, s, v);
        }

        public static Color32 GetRebelTintColor(Color32 baseCol)
        {
            Color c = (Color)baseCol;
            Color rebelCrimson = new Color(0.86f, 0.18f, 0.16f, 1f);
            return (Color32)Color.Lerp(c, rebelCrimson, 0.52f);
        }

        public static bool ToggleExpandRealmAtZone(TileZone zone, out string toastMsg)
        {
            toastMsg = string.Empty;
            if (zone == null || zone.city == null || !zone.city.isAlive()) return false;
            Kingdom directK = zone.city.kingdom;
            if (directK == null || !directK.isAlive() || !directK.isCiv() || directK.wild) return false;

            Kingdom top = GetTopSovereign(directK);
            if (top == null) top = directK;

            bool topHasVassals = CountTributaries(top) > 0;
            if (topHasVassals && !ExpandedRealmIds.Contains(top.id))
            {
                ExpandedRealmIds.Add(top.id);
                HierarchyVersion++;
                CK3InstitutionSystem.NotifyExternalStateChanged();
                toastMsg = CK3InstitutionSystem.L(
                    string.Format("📂 已展开 {0} 的附庸层级（共 {1} 封臣）— 双击封臣可下钻城邑，双击空地收起", top.name, CountTributaries(top)),
                    string.Format("Expanded {0} ({1} vassals)", top.name, CountTributaries(top)));
                return true;
            }

            // Second level: drill Kingdom or Vassal into its individual Cities/Counties!
            if (directK.countCities() >= 2)
            {
                if (ExpandedCityKingdomIds.Contains(directK.id))
                {
                    ExpandedCityKingdomIds.Remove(directK.id);
                    toastMsg = CK3InstitutionSystem.L("🔼 已收起 " + directK.name + " 的郡县视图", "Collapsed counties of " + directK.name);
                }
                else
                {
                    ExpandedCityKingdomIds.Add(directK.id);
                    toastMsg = CK3InstitutionSystem.L("📂 已下钻展开 " + directK.name + " 的城邑/伯爵领", "Expanded counties of " + directK.name);
                }
                HierarchyVersion++;
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return true;
            }

            if (topHasVassals && ExpandedRealmIds.Contains(top.id))
            {
                ExpandedRealmIds.Remove(top.id);
                HierarchyVersion++;
                CK3InstitutionSystem.NotifyExternalStateChanged();
                toastMsg = CK3InstitutionSystem.L("🔼 已收起 " + top.name + " 的附庸层级", "Collapsed vassals of " + top.name);
                return true;
            }
            return false;
        }

        public static bool CollapseOneTierAtZone(TileZone zone, out string toastMsg)
        {
            toastMsg = string.Empty;
            if (zone != null && zone.city != null && zone.city.isAlive() && zone.city.kingdom != null)
            {
                Kingdom dk = zone.city.kingdom;
                if (ExpandedCityKingdomIds.Remove(dk.id))
                {
                    HierarchyVersion++;
                    CK3InstitutionSystem.NotifyExternalStateChanged();
                    toastMsg = CK3InstitutionSystem.L("🔼 已收起 " + dk.name + " 城邑视图", "Collapsed " + dk.name);
                    return true;
                }
                Kingdom top = GetTopSovereign(dk);
                if (top != null && ExpandedRealmIds.Remove(top.id))
                {
                    HierarchyVersion++;
                    CK3InstitutionSystem.NotifyExternalStateChanged();
                    toastMsg = CK3InstitutionSystem.L("🔼 已收起 " + top.name + " 附庸层级", "Collapsed " + top.name);
                    return true;
                }
            }
            if (TotalExpandedCount > 0)
            {
                CollapseAllExpansions();
                toastMsg = CK3InstitutionSystem.L("🔼 已收起全部展开层级", "Collapsed all expanded hierarchies");
                return true;
            }
            return false;
        }

        public static void CollapseAllExpansions()
        {
            if (ExpandedRealmIds.Count == 0 && ExpandedCityKingdomIds.Count == 0) return;
            ExpandedRealmIds.Clear();
            ExpandedCityKingdomIds.Clear();
            HierarchyVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
        }

        // =====================================================================
        // Over-Domain Vassal Spin-Off (Peaceful Grant -> ck3_liege_id)
        // =====================================================================
        public static int ReleaseExcessDomainAsVassals(Kingdom liege, int maxToRelease, out string summaryMsg)
        {
            summaryMsg = string.Empty;
            if (liege == null || !liege.isAlive() || !liege.isCiv() || liege.wild || World.world == null || World.world.kingdoms == null)
                return 0;

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(liege);
            if (info == null) return 0;

            int domainLimit = liege.getMaxCities();
            int curCities = liege.countCities();
            if (curCities <= domainLimit)
            {
                summaryMsg = CK3InstitutionSystem.L(
                    string.Format("当前直辖 {0}/{1}，未超出直辖上限。", curCities, domainLimit),
                    string.Format("Within domain limit ({0}/{1}).", curCities, domainLimit));
                return 0;
            }

            // CRITICAL CK3 Rule: Enfeoffing excess domain to vassals MUST NEVER strip the Liege's Kingdom/Empire/Hegemony titles!
            CK3InstitutionSystem.LockHeldHigherTitlesBeforeEnfeoff(liege);

            City cap = liege.capital;
            int capDuchy = -1;
            if (cap != null && cap.isAlive())
            {
                int cd, ck, ce, ch;
                CK3InstitutionSystem.GetCityDeJure(cap, out cd, out ck, out ce, out ch);
                capDuchy = cd;
            }

            Dictionary<int, List<City>> byDuchy = new Dictionary<int, List<City>>(16);
            List<City> capDuchyExtras = new List<City>(8);
            List<City> snapshot = new List<City>(liege.cities);
            for (int i = 0; i < snapshot.Count; i++)
            {
                City c = snapshot[i];
                if (c == null || !c.isAlive() || c == cap || c.isCapitalCity()) continue;
                int di, ki, ei, hi;
                CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei, out hi);
                if (di >= 0 && di == capDuchy)
                {
                    capDuchyExtras.Add(c);
                    continue;
                }
                int bucket = di >= 0 ? di : -(int)(c.id % 100000 + 1);
                List<City> list;
                if (!byDuchy.TryGetValue(bucket, out list)) { list = new List<City>(4); byDuchy[bucket] = list; }
                list.Add(c);
            }

            Vector2 capPos = cap != null ? cap.city_center : Vector2.zero;
            List<KeyValuePair<int, List<City>>> groups = new List<KeyValuePair<int, List<City>>>(byDuchy);
            groups.Sort((a, b) =>
            {
                float da = (a.Value[0].city_center - capPos).sqrMagnitude;
                float db = (b.Value[0].city_center - capPos).sqrMagnitude;
                return db.CompareTo(da);
            });

            // Fallback: if outer duchies alone aren't enough to hit domainLimit, also include non-capital
            // cities from inside the capital duchy (farthest from capital first) so realms finish releasing completely!
            if (capDuchyExtras.Count > 0)
            {
                capDuchyExtras.Sort((a, b) =>
                {
                    float da = (a.city_center - capPos).sqrMagnitude;
                    float db = (b.city_center - capPos).sqrMagnitude;
                    return db.CompareTo(da);
                });
                for (int ci = 0; ci < capDuchyExtras.Count; ci++)
                {
                    City ec = capDuchyExtras[ci];
                    groups.Add(new KeyValuePair<int, List<City>>(-(int)(ec.id % 100000 + 1), new List<City> { ec }));
                }
            }

            if (groups.Count == 0)
            {
                summaryMsg = CK3InstitutionSystem.L("暂无位于首都之外的可分封城邑。", "No surplus non-capital cities to release.");
                return 0;
            }

            int released = 0;
            string lastVassalName = string.Empty;
            for (int gi = 0; gi < groups.Count && released < maxToRelease; gi++)
            {
                if (liege.countCities() <= domainLimit) break;
                int duchyKey = groups[gi].Key;
                List<City> cList = groups[gi].Value;
                if (cList.Count == 0) continue;

                int allowed = liege.countCities() - Math.Max(1, domainLimit);
                if (allowed <= 0) break;

                City primaryCity = cList[0];
                Actor founder = (primaryCity.leader != null && primaryCity.leader.isAlive()) ? primaryCity.leader : null;
                if (founder == null && primaryCity.units != null)
                {
                    foreach (Actor u in primaryCity.units)
                    {
                        if (u != null && u.isAlive() && u.isAdult()) { founder = u; break; }
                    }
                }
                if (founder == null) continue;

                try
                {
                    Kingdom newVassal = primaryCity.makeOwnKingdom(founder, pRebellion: false, pFellApart: false);
                    if (newVassal == null || !newVassal.isAlive()) continue;

                    int moved = 1;
                    for (int ci = 1; ci < cList.Count && moved < allowed; ci++)
                    {
                        City extra = cList[ci];
                        if (extra == null || !extra.isAlive() || extra.kingdom != liege || extra == liege.capital) continue;
                        extra.joinAnotherKingdom(newVassal, pCaptured: false, pRebellion: false);
                        moved++;
                    }

                    int liegeTierNow = GetEffectiveTitleTier(liege);
                    if (newVassal.data != null)
                    {
                        newVassal.data.set("ck3_feudal_vassal", true);
                        newVassal.data.set(KeyFromGrant, true);
                        if (duchyKey >= 0 && liegeTierNow > CK3InstitutionSystem.TierDuchy)
                        {
                            DeJureTitle dt = CK3InstitutionSystem.GetDuchy(duchyKey);
                            if (dt != null && dt.Named && !dt.Destroyed)
                            {
                                dt.HolderId = newVassal.id;
                                dt.ExplicitHolder = true;
                                dt.HoldYears = 0;
                                dt.HolderName = dt.Display;
                                newVassal.setName(dt.Display, pTrack: false);
                                newVassal.data.set("ck3_primary_tier", CK3InstitutionSystem.TierDuchy);
                                newVassal.data.set("ck3_primary_idx", duchyKey);
                                lastVassalName = dt.Display;
                            }
                        }
                        else if (primaryCity.zones != null && primaryCity.zones.Count > 0)
                        {
                            int cIdx = CK3InstitutionSystem.CountyIndexOfZone(primaryCity.zones[0]);
                            DeJureTitle ct = CK3InstitutionSystem.GetDeJureCounty(cIdx);
                            if (ct != null && ct.Named && !ct.Destroyed)
                            {
                                ct.HolderId = newVassal.id;
                                ct.HolderName = ct.Display;
                                newVassal.setName(ct.Display, pTrack: false);
                                newVassal.data.set("ck3_primary_tier", CK3InstitutionSystem.TierCounty);
                                newVassal.data.set("ck3_primary_idx", cIdx);
                                lastVassalName = ct.Display;
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(lastVassalName)) lastVassalName = newVassal.name;

                    if (liegeTierNow > CK3InstitutionSystem.TierCounty)
                    {
                        BindVassal(liege, newVassal, KindGranted, ObligationStandard);
                    }
                    released++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] ReleaseExcessDomainAsVassals failed: " + ex.Message);
                }
            }

            if (released > 0)
            {
                HierarchyVersion++;
                CK3InstitutionSystem.NotifyExternalStateChanged();
                summaryMsg = CK3InstitutionSystem.L(
                    string.Format("👑 已将超额直辖分封为 {0} 个封臣（含 {1}），双击领地可展开查看！", released, lastVassalName),
                    string.Format("Released {0} vassal duchies (incl. {1})!", released, lastVassalName));
            }
            return released;
        }

        // =====================================================================
        // Core Multi-Tier Feudal Chain Lookups (NO Alliance Hijacking!)
        // =====================================================================
        public static long GetAllianceHegemonId(Alliance alliance)
        {
            if (alliance == null || alliance.data == null) return -1L;
            long hid;
            alliance.data.get(LegacyKeyHegemonId, out hid, -1L);
            return hid;
        }

        public static Kingdom GetHegemon(Kingdom k)
        {
            if (k == null || k.isRekt() || World.world == null || World.world.kingdoms == null) return null;
            EnsureLoadedAndMigrated();
            EnsureHierarchyCache();
            long lid;
            if (!_cachedLiegeId.TryGetValue(k.id, out lid) || lid <= 0L || lid == k.id) return null;
            Kingdom liege = World.world.kingdoms.get(lid);
            if (liege == null || !liege.isAlive() || !liege.isCiv())
            {
                // Clean stale pointer if liege died
                SetLiegeFields(k, -1L, KindTributary, ObligationStandard);
                return null;
            }
            return liege;
        }

        public static bool IsTributary(Kingdom k)
        {
            return GetHegemon(k) != null;
        }

        public static bool IsHegemon(Kingdom k)
        {
            return CountTributaries(k) > 0;
        }

        public static int CountTributaries(Kingdom hegemon)
        {
            if (hegemon == null || hegemon.isRekt() || World.world == null || World.world.kingdoms == null)
                return 0;
            EnsureLoadedAndMigrated();
            EnsureHierarchyCache();
            List<Kingdom> vlist;
            if (!_cachedVassals.TryGetValue(hegemon.id, out vlist) || vlist.Count == 0) return 0;
            int cnt = 0;
            for (int i = 0; i < vlist.Count; i++)
            {
                Kingdom m = vlist[i];
                if (m != null && m.isAlive()) cnt++;
            }
            return cnt;
        }

        public static List<Kingdom> GetVassals(Kingdom hegemon)
        {
            if (hegemon == null || hegemon.isRekt() || World.world == null || World.world.kingdoms == null)
                return new List<Kingdom>(0);
            EnsureLoadedAndMigrated();
            EnsureHierarchyCache();
            List<Kingdom> vlist;
            if (!_cachedVassals.TryGetValue(hegemon.id, out vlist) || vlist.Count == 0)
                return new List<Kingdom>(0);
            List<Kingdom> res = new List<Kingdom>(vlist.Count);
            for (int i = 0; i < vlist.Count; i++)
            {
                Kingdom m = vlist[i];
                if (m != null && m.isAlive()) res.Add(m);
            }
            return res;
        }

        public static List<Kingdom> GetFellowVassals(Kingdom vassal)
        {
            List<Kingdom> res = new List<Kingdom>(8);
            Kingdom liege = GetHegemon(vassal);
            if (liege == null) return res;
            List<Kingdom> all = GetVassals(liege);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != vassal) res.Add(all[i]);
            }
            return res;
        }

        public static int GetEffectiveTitleTier(Kingdom k)
        {
            if (k == null) return CK3InstitutionSystem.TierCounty;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info == null) return CK3InstitutionSystem.TierCounty;
            if (info.PrimaryTitleTier >= CK3InstitutionSystem.TierCounty) return info.PrimaryTitleTier;
            return info.Tier >= 0 ? info.Tier : CK3InstitutionSystem.TierCounty;
        }

        public static bool BindVassal(Kingdom liege, Kingdom vassal, int kind, int obligation)
        {
            if (liege == null || vassal == null || liege == vassal) return false;
            if (!liege.isAlive() || !vassal.isAlive() || !liege.isCiv() || !vassal.isCiv()) return false;
            if (WouldCreateCycle(liege, vassal)) return false;

            // Strict CK3 Rank Gate: A realm can ONLY vassalize strictly LOWER-tier realms!
            int lTier = GetEffectiveTitleTier(liege);
            int vTier = GetEffectiveTitleTier(vassal);
            if (lTier <= vTier) return false;

            SetLiegeFields(vassal, liege.id, kind, obligation);
            HierarchyVersion++;
            LogTributaryEvent("ck3_tributary_joined", vassal.name, liege.name, string.Empty);
            // Automatically enroll the new vassal (and any of its sub-vassals) into its Sovereign's Alliance!
            SyncRealmAllianceWithVassals(liege);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool GodMakeTributary(Kingdom hegemon, Kingdom vassal)
        {
            string djNm;
            bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(hegemon, vassal, out djNm);
            return BindVassal(hegemon, vassal, isDj ? KindDeJure : KindTributary, ObligationStandard);
        }

        public static bool GodReleaseTributary(Kingdom vassal)
        {
            if (vassal == null || vassal.isRekt()) return false;
            Kingdom heg = GetHegemon(vassal);
            if (heg == null) return false;

            Kingdom oldTop = GetTopSovereign(heg) ?? heg;
            Alliance oldTopAl = (oldTop != null && oldTop.isAlive() && oldTop.hasAlliance()) ? oldTop.getAlliance() : null;

            string hegName = heg.name;
            SetLiegeFields(vassal, -1L, KindTributary, ObligationStandard);
            HierarchyVersion++;

            // Newly independent ex-vassal cleanly leaves its former Sovereign's Alliance (along with its own sub-vassals)
            if (oldTopAl != null && oldTopAl.isAlive() && vassal.hasAlliance() && vassal.getAlliance() == oldTopAl)
            {
                _syncingVassalAlliances = true;
                try
                {
                    LeaveAllianceCleanly(vassal, oldTopAl);
                    DissolveIfSingleRealmNormalAlliance(oldTopAl);
                }
                finally
                {
                    _syncingVassalAlliances = false;
                }
                SyncRealmAllianceWithVassals(vassal);
            }

            LogTributaryEvent("ck3_tributary_released", vassal.name, hegName, string.Empty);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        // =====================================================================
        // Diplomatic Vassalization / Swear Fealty / Subjugation
        // =====================================================================
        public static int EvaluateVassalizationOffer(Kingdom suzerain, Kingdom target, out string reasonZh)
        {
            reasonZh = string.Empty;
            if (suzerain == null || target == null || suzerain == target || !suzerain.isAlive() || !target.isAlive())
            {
                reasonZh = "目标无效";
                return -999;
            }
            if (GetHegemon(target) == suzerain)
            {
                reasonZh = "已是己方封臣";
                return -999;
            }
            if (IsInRealmOf(suzerain, target))
            {
                reasonZh = "目标为己方宗主";
                return -999;
            }

            KingdomInstitution sInfo = CK3InstitutionSystem.GetInfo(suzerain);
            KingdomInstitution tInfo = CK3InstitutionSystem.GetInfo(target);
            int sTier = sInfo != null ? sInfo.Tier : CK3InstitutionSystem.TierCounty;
            int tTier = tInfo != null ? tInfo.Tier : CK3InstitutionSystem.TierCounty;

            if (sTier <= tTier)
            {
                reasonZh = string.Format("头衔等级不足（需高于对方 {0}，当前 {1}）",
                    CK3InstitutionSystem.TierLabel(tTier), CK3InstitutionSystem.TierLabel(sTier));
                return -100;
            }

            int score = -25;
            int tierDiff = sTier - tTier;
            score += tierDiff * 18;

            string djTitle;
            bool isRightful = CK3InstitutionSystem.IsRightfulDeJureLiege(suzerain, target, out djTitle);
            if (isRightful) score += 45;
            else score -= 18;

            int sPop = Math.Max(10, sInfo != null ? sInfo.Pop : suzerain.getPopulationPeople());
            int tPop = Math.Max(10, tInfo != null ? tInfo.Pop : target.getPopulationPeople());
            float ratio = (float)sPop / tPop;
            int powPts = Mathf.Clamp(Mathf.RoundToInt((ratio - 1.2f) * 16f), -35, 50);
            score += powPts;

            bool sameCult = suzerain.getCulture() != null && target.getCulture() != null && suzerain.getCulture() == target.getCulture();
            if (sameCult) score += 20;

            bool sameRel = suzerain.getReligion() != null && target.getReligion() != null && suzerain.getReligion() == target.getReligion();
            if (sameRel) score += 10;

            if (suzerain.hasAlliance() && suzerain.getAlliance() == target.getAlliance()) score += 15;
            if (suzerain.isEnemy(target)) score -= 45;

            int mandate = sInfo != null ? sInfo.Mandate : 65;
            if (mandate >= 75) score += 12;
            else if (mandate < 40) score -= 20;

            reasonZh = string.Format("{0} · 头衔+{1} · 军力{2:+#;-#;0}{3}",
                isRightful ? ("法理宗主[" + djTitle + "]+45") : "非法理-18",
                tierDiff * 18, powPts, sameCult ? " · 同文化+20" : "");
            return score;
        }

        public static bool TryDiplomaticVassalize(Kingdom suzerain, Kingdom target, out string msg)
        {
            string reason;
            int score = EvaluateVassalizationOffer(suzerain, target, out reason);
            if (score < 0)
            {
                msg = string.Format("劝降被拒（接受度 {0}）：{1}", score, reason);
                return false;
            }
            if (GodMakeTributary(suzerain, target))
            {
                KingdomInstitution sInfo = CK3InstitutionSystem.GetInfo(suzerain);
                if (sInfo != null) sInfo.Mandate = Math.Min(100, sInfo.Mandate + 4);
                msg = string.Format("👑 {0} 认可我方宗主权（接受度 +{1}），正式称臣成为封臣！", target.name, score);
                return true;
            }
            msg = "无法建立封臣关系";
            return false;
        }

        /// <summary>Player or AI voluntarily swears fealty to a higher-tier Kingdom/Empire to play the vassal game!</summary>
        public static bool TrySwearFealtyTo(Kingdom vassal, Kingdom targetLiege, out string msg)
        {
            msg = string.Empty;
            if (vassal == null || targetLiege == null || vassal == targetLiege || !vassal.isAlive() || !targetLiege.isAlive())
            {
                msg = "目标无效";
                return false;
            }
            if (GetHegemon(vassal) != null)
            {
                msg = "当前已是封臣，无法重复投效";
                return false;
            }
            KingdomInstitution vInfo = CK3InstitutionSystem.GetInfo(vassal);
            KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(targetLiege);
            int vTier = vInfo != null ? vInfo.Tier : 1;
            int lTier = lInfo != null ? lInfo.Tier : 1;
            if (lTier <= vTier)
            {
                msg = string.Format("对方头衔等级（{0}）需高于我方（{1}）方可投效称臣",
                    CK3InstitutionSystem.TierLabel(lTier), CK3InstitutionSystem.TierLabel(vTier));
                return false;
            }
            if (vassal.isEnemy(targetLiege))
            {
                msg = "交战中无法主动投效";
                return false;
            }
            if (GodMakeTributary(targetLiege, vassal))
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(20, -10,
                    "主动投效 " + targetLiege.name + "，成为其封臣并获帝国庇护！",
                    "Swore fealty to " + targetLiege.name + " for imperial protection.");
                msg = string.Format("👑 已向 {0} 宣誓效忠！可在右栏体验「封臣权谋」玩法", targetLiege.name);
                return true;
            }
            msg = "投效失败";
            return false;
        }

        public static bool ForceSubjugateInWar(Kingdom victor, Kingdom defeated, out string msg)
        {
            msg = string.Empty;
            if (victor == null || defeated == null || !victor.isAlive() || !defeated.isAlive()) return false;
            KingdomInstitution vInfo = CK3InstitutionSystem.GetInfo(victor);
            KingdomInstitution dInfo = CK3InstitutionSystem.GetInfo(defeated);
            int vTier = vInfo != null ? vInfo.Tier : 1;
            int dTier = dInfo != null ? dInfo.Tier : 1;
            if (vTier <= dTier)
            {
                msg = string.Format("头衔等级必须严格高于对方（当前 {0} vs {1}），无法附庸同级或上级国家！",
                    CK3InstitutionSystem.TierLabel(vTier), CK3InstitutionSystem.TierLabel(dTier));
                return false;
            }
            if (World.world != null && World.world.wars != null)
            {
                foreach (War w in victor.getWars())
                {
                    if (w != null && w.isAlive() && !w.hasEnded() &&
                        ((w.main_attacker == victor && w.main_defender == defeated) ||
                         (w.main_attacker == defeated && w.main_defender == victor)))
                    {
                        World.world.wars.endWar(w, w.main_attacker == victor ? WarWinner.Attackers : WarWinner.Defenders);
                        break;
                    }
                }
            }
            if (GodMakeTributary(victor, defeated))
            {
                msg = string.Format("⚔ 武力臣服：{0} 战败求和，被迫称臣成为 {1} 的封臣！", defeated.name, victor.name);
                return true;
            }
            msg = "迫降失败";
            return false;
        }

        // =====================================================================
        // Rich Playable Vassal Actions (Contracts, Council, Petitions, Factions!)
        // =====================================================================
        private static bool _grantingCity;

        // A document belongs to this direct pair. Do not act through an old
        // hierarchy cache or through a former ruler during succession.
        internal static bool CanConfer(Kingdom liege, Kingdom vassal)
        {
            return !_grantingCity && CK3UrgentDecision.Ready && CK3CourtAuthority.Live(liege) &&
                CurrentFactionMember(liege, vassal);
        }

        private static bool SubjectAudience(Kingdom vassal, out Kingdom liege, out string msg)
        {
            liege = null;
            msg = "请以本国领主身份，向当前宗主请命。";
            if (!CK3UrgentDecision.Ready || !CK3CourtAuthority.MayRule(vassal)) return false;
            liege = GetHegemon(vassal);
            if (!CanConfer(liege, vassal)) return false;
            if (CK3CourtAuthority.Ruler(liege) == null || CK3CourtAuthority.Ruler(vassal) == null)
            {
                msg = "两国君主均在位时，方可觐见。";
                return false;
            }
            msg = string.Empty;
            return true;
        }

        internal static int CalmYears(Kingdom realm)
        {
            return realm != null && VassalSubsidyCalmUntilYear.TryGetValue(realm.id, out int until)
                ? Math.Max(0, until - Date.getCurrentYear()) : 0;
        }

        public static bool TryPayHomageToLiege(Kingdom vassal, out string msg)
        {
            if (!SubjectAudience(vassal, out Kingdom liege, out msg)) return false;
            if (!CK3UrgentDecision.TryPay(vassal, liege, 25, out msg)) return false;
            vassal.data.set(KeyWithholdTribute, false);
            int mandate = CK3UrgentDecision.AdjustMandate(liege, 3);
            msg = "向" + liege.name + "奉上 25 金，重申效忠。宗主天命 +" + mandate + "。";
            if (CK3LordPlaySystem.IsActive)
            {
                int gain = Math.Min(45, 99999 - CK3LordPlaySystem.Prestige);
                int relief = Math.Min(18, CK3LordPlaySystem.Stress);
                msg += "威望 +" + gain + "，压力 −" + relief + "。";
                CK3LordPlaySystem.ApplyVassalActionDelta(gain, -relief, msg, "Paid 25 gold in homage to " + liege.name + ".");
            }
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool TryRequestCouncilSeat(Kingdom vassal, out string msg)
        {
            if (!SubjectAudience(vassal, out Kingdom liege, out msg)) return false;
            if (HasCouncilSeat(vassal)) { msg = "已位列御前议席。"; return false; }
            if (CK3LordPlaySystem.IsActive && !CK3LordPlaySystem.TrySpendPrestige(50))
            {
                msg = "需 50 威望方可求取议席。";
                return false;
            }
            vassal.data.set(KeyCouncilSeat, true);
            BumpHierarchyVersion();
            CK3InstitutionSystem.RefreshCityCapBonus(vassal);
            msg = "已获" + liege.name + "御前议席，直辖城市上限 +1。";
            if (CK3LordPlaySystem.IsActive)
                CK3LordPlaySystem.ApplyVassalActionDelta(15, -10, msg, "Secured a council seat in " + liege.name + ".");
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        internal static int ReductionCost(Kingdom vassal, Kingdom liege)
        {
            return CK3LordPlaySystem.IsActive && vassal.power < liege.power * 0.45f ? 60 : 0;
        }

        public static bool TryNegotiateObligation(Kingdom vassal, bool lowerTax, out string msg)
        {
            if (!SubjectAudience(vassal, out Kingdom liege, out msg)) return false;
            int cur = GetObligation(vassal);
            int next = lowerTax ? Math.Max(ObligationLenient, cur - 1) : Math.Min(ObligationHarsh, cur + 1);
            if (next == cur)
            {
                msg = lowerTax ? "契约已是最宽松档（10%）。" : "契约已是最严苛档（30%）。";
                return false;
            }
            int cost = lowerTax ? ReductionCost(vassal, liege) : 0;
            if (cost > 0 && !CK3LordPlaySystem.TrySpendPrestige(cost))
            {
                msg = "军力不足宗主的 45%，需 60 威望方可商议减税。";
                return false;
            }
            vassal.data.set(KeyObligation, next);
            msg = "与" + liege.name + "的封建契约已改为" + GetObligationLabel(next) + "。";
            if (CK3LordPlaySystem.IsActive)
                CK3LordPlaySystem.ApplyVassalActionDelta(lowerTax ? 10 : -10, lowerTax ? -8 : 8,
                    msg, "Adjusted the feudal contract with " + liege.name + " to " + GetObligationLabel(next));
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool TryToggleWithholdTribute(Kingdom vassal, out string msg)
        {
            if (!SubjectAudience(vassal, out Kingdom liege, out msg)) return false;
            bool next = !IsWithholdingTribute(vassal);
            vassal.data.set(KeyWithholdTribute, next);
            // Let a player change course, without farming prestige or exhausting
            // the liege's mandate by repeatedly toggling a button while paused.
            string key = next ? "ck3_refuse_year" : "ck3_resume_year";
            int year = Date.getCurrentYear();
            vassal.data.get(key, out int last, -1);
            msg = next ? "拒纳" + liege.name + "岁贡，宗主可能起兵收回封地。" : "恢复向" + liege.name + "纳贡。";
            if (last != year)
            {
                vassal.data.set(key, year);
                if (next) msg += "宗主天命 −" + -CK3UrgentDecision.AdjustMandate(liege, -4) + "。";
                if (CK3LordPlaySystem.IsActive)
                    CK3LordPlaySystem.ApplyVassalActionDelta(next ? 15 : -5, next ? 6 : -5, msg,
                        next ? "Withheld tribute from " + liege.name + "." : "Resumed tribute to " + liege.name + ".");
            }
            else msg += "本年已有同一表态，数值不重复变动。";
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        // Used by both the preview and command. Selection is by distance from
        // the subject's capital, with an ID tiebreaker for stable quotations.
        internal static City PetitionTarget(Kingdom vassal, Kingdom liege, out int cost, out string reason)
        {
            cost = 0;
            reason = "目前不能请封。";
            if (!CanConfer(liege, vassal) || World.world.cities == null || liege.cities == null) return null;
            if (vassal.countCities() >= vassal.getMaxCities())
            {
                reason = "本领直辖 " + vassal.countCities() + "/" + vassal.getMaxCities() + " 已满。";
                return null;
            }
            if (liege.countCities() <= 2)
            {
                reason = "宗主直辖不足三城，暂无可赐之地。";
                return null;
            }
            City capital = vassal.capital;
            if (capital == null || capital.kingdom != vassal || !capital.isAlive() ||
                World.world.cities.get(capital.id) != capital)
            {
                reason = "本领尚未定都。";
                return null;
            }
            City best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < liege.cities.Count; i++)
            {
                City city = liege.cities[i];
                if (city == null || city.data == null || !city.isAlive() || city.isRekt() || city.kingdom != liege ||
                    city == liege.capital || city.isCapitalCity() || World.world.cities.get(city.id) != city ||
                    CK3WarSystem.IsCityOccupied(city)) continue;
                float distance = (city.city_center - capital.city_center).sqrMagnitude;
                if (best == null || distance < bestDistance || (distance == bestDistance && city.id < best.id))
                {
                    bestDistance = distance;
                    best = city;
                }
            }
            if (best == null) { reason = "宗主暂无未失守的非首都城邑可赐。"; return null; }
            cost = CK3LordPlaySystem.IsActive && liege.countCities() <= liege.getMaxCities() ? 70 : 0;
            reason = string.Empty;
            return best;
        }

        public static bool TryPetitionLiegeForCity(Kingdom vassal, out string msg)
        {
            if (!SubjectAudience(vassal, out Kingdom liege, out msg)) return false;
            City city = PetitionTarget(vassal, liege, out int cost, out msg);
            if (city == null) return false;
            if (cost > 0 && cost > CK3LordPlaySystem.Prestige)
            {
                msg = "宗主未超额直辖，需 70 威望方可请封旁城。";
                return false;
            }

            string name = city.name;
            Actor ruler = vassal.king;
            bool lord = CK3LordPlaySystem.IsActive;
            _grantingCity = true;
            try
            {
                try { city.joinAnotherKingdom(vassal, pCaptured: false, pRebellion: false); }
                catch (Exception ex) { Debug.LogWarning("[CK3TabletopMod] Petition transfer: " + ex.Message); }
                if (city.kingdom != vassal || !city.isAlive() || city.isRekt() ||
                    World.world?.cities?.get(city.id) != city)
                {
                    msg = "「" + name + "」未能交接，本次未扣威望。";
                    return false;
                }
                // Only a confirmed change of owner can consume prestige.
                BumpHierarchyVersion();
                msg = "获宗主" + liege.name + "赐城「" + name + "」。";
                if (lord && CK3LordPlaySystem.GetPlayerRuler() == ruler)
                {
                    int bonus = Math.Min(25, 99999 - CK3LordPlaySystem.Prestige + cost);
                    msg += (cost == 0 ? "免请封费，" : "请封花费 70 威望，") + "受封获 " + bonus + " 威望。";
                    CK3LordPlaySystem.ApplyVassalActionDelta(25 - cost, -12, msg, "Received " + name + " from " + liege.name + ".");
                }
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return true;
            }
            finally { _grantingCity = false; }
        }

        /// <summary>
        /// CK3 Crown Survival ("直辖尽失但仍有封臣 → 看关系从封臣处借地存续"):
        /// When a Liege loses its last direct city, asks non-rebelling vassals ranked by
        /// Personal Ruler Opinion + Granted/DeJure/Council loyalty to lend 1 city to keep the crown alive!
        /// </summary>
        public static bool TryBorrowCityFromVassal(Kingdom liege, out string msg)
        {
            msg = string.Empty;
            if (liege == null || !liege.isAlive()) return false;
            List<Kingdom> vassals = GetVassals(liege);
            if (vassals.Count == 0) return false;

            Kingdom bestV = null;
            int bestOp = -999;
            float bestRank = -9999f;
            List<OpinionModifier> mods;

            for (int i = 0; i < vassals.Count; i++)
            {
                Kingdom v = vassals[i];
                if (v == null || !v.isAlive() || v.cities == null || v.cities.Count == 0) continue;
                if (v.isEnemy(liege) || IsWithholdingTribute(v)) continue;

                int op = CK3PersonalDiplomacySystem.EvaluateOpinion(liege, v, out mods);
                bool loyalBond = GetVassalKind(v) == KindGranted || GetVassalKind(v) == KindDeJure || HasCouncilSeat(v);
                // Vassal must be loyal enough: opinion >= 0, or >= -15 if bound by grant/de-jure/council!
                if (op < 0 && !(loyalBond && op >= -15)) continue;

                float rank = op + (v.countCities() >= 2 ? 30f : 0f) + (GetVassalKind(v) == KindGranted ? 20f : 0f) + (HasCouncilSeat(v) ? 18f : 0f);
                if (rank > bestRank) { bestRank = rank; bestV = v; bestOp = op; }
            }

            if (bestV == null)
            {
                msg = string.Format("💔 {0} 直辖尽失，且无封臣愿献城相助（关系过差），王朝覆灭！", liege.name);
                return false;
            }

            // Prefer borrowing a non-capital city if vassal owns >= 2
            City pick = bestV.cities[0];
            for (int i = 0; i < bestV.cities.Count; i++)
            {
                City c = bestV.cities[i];
                if (c != null && c.isAlive() && !c.isCapitalCity()) { pick = c; break; }
            }
            if (pick == null || !pick.isAlive()) return false;

            string cn = pick.name;
            string vn = bestV.name;
            bool fullAbsorb = bestV.countCities() <= 1;
            if (fullAbsorb) GodReleaseTributary(bestV);
            pick.joinAnotherKingdom(liege, pCaptured: false, pRebellion: false);
            liege.capital = pick;

            KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(liege);
            if (lInfo != null)
            {
                lInfo.Mandate = Math.Max(0, lInfo.Mandate - 8);
                if (liege.data != null) liege.data.set("ck3_mandate", lInfo.Mandate);
            }
            HierarchyVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format("👑 危难存续：{0} 直辖尽失，忠臣 {1}（好感 {2:+#;-#;0}）献城「{3}」以存续王统！", liege.name, vn, bestOp, cn);
            return true;
        }

        public static void ReleaseAllVassalsOnCollapse(Kingdom fallenLiege)
        {
            if (fallenLiege == null) return;
            List<Kingdom> vas = GetVassals(fallenLiege);
            for (int i = 0; i < vas.Count; i++)
            {
                if (vas[i] != null && vas[i].isAlive()) GodReleaseTributary(vas[i]);
            }
        }

        /// <summary>Estimates rebel faction strength using REAL Personal Ruler Opinion toward BOTH liege and leader!</summary>
        public static void EstimateFactionPower(Kingdom vassal, out int factionWarriors, out int liegeWarriors, out List<Kingdom> willingAllies)
        {
            List<string> unused;
            EstimateFactionPower(vassal, out factionWarriors, out liegeWarriors, out willingAllies, out unused);
        }

        public static void EstimateFactionPower(Kingdom vassal, out int factionWarriors, out int liegeWarriors, out List<Kingdom> willingAllies, out List<string> details)
        {
            willingAllies = new List<Kingdom>(6);
            details = new List<string>(8);
            factionWarriors = vassal != null ? vassal.countTotalWarriors() : 0;
            Kingdom liege = GetHegemon(vassal);
            liegeWarriors = liege != null ? liege.countTotalWarriors() : 0;
            if (liege == null) return;

            KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(liege);
            int mandate = lInfo != null ? lInfo.Mandate : 60;
            List<Kingdom> fellows = GetFellowVassals(vassal);
            List<OpinionModifier> mods;

            for (int i = 0; i < fellows.Count; i++)
            {
                Kingdom f = fellows[i];
                if (f == null || !f.isAlive() || f.isEnemy(liege)) continue;

                int opLiege = CK3PersonalDiplomacySystem.EvaluateOpinion(liege, f, out mods);
                int opLeader = CK3PersonalDiplomacySystem.EvaluateOpinion(vassal, f, out mods);
                bool alliedLiege = CK3PersonalDiplomacySystem.ArePersonallyAllied(f, liege) || CK3PersonalDiplomacySystem.AreRoyallyMarried(f, liege);

                if (HasCouncilSeat(f))
                {
                    details.Add(string.Format("• {0}：拒入（御前议席）", f.name));
                    continue;
                }
                if (alliedLiege)
                {
                    details.Add(string.Format("• {0}：拒入（与宗主姻亲/同盟）", f.name));
                    continue;
                }
                if (opLiege >= 25)
                {
                    details.Add(string.Format("• {0}：拒入（对宗主好感 {1:+#;-#;0}）", f.name, opLiege));
                    continue;
                }

                bool join = IsWithholdingTribute(f) || opLiege <= -15 ||
                    (opLiege < 15 && (opLeader >= 15 || GetObligation(f) >= ObligationHarsh || mandate < 45));
                if (join)
                {
                    willingAllies.Add(f);
                    factionWarriors += f.countTotalWarriors();
                    details.Add(string.Format("✓ {0}：响应起兵（对宗主{1:+#;-#;0} / 对你{2:+#;-#;0}）", f.name, opLiege, opLeader));
                }
                else
                {
                    details.Add(string.Format("• {0}：观望中（对宗主{1:+#;-#;0} / 对你{2:+#;-#;0}）", f.name, opLiege, opLeader));
                }
            }
        }

        /// <summary>
        /// Launches a genuine CK3-style Vassal War (Independence / Liberty / Claim Liege)
        /// using WorldBox's WarTypeLibrary.rebellion (alliance_join = false), keeping ck3_liege_id
        /// intact until peace settlement! Unhappy fellow vassals form a real native Alliance Rebel Coalition!
        /// </summary>
        public static bool TryStartVassalWar(Kingdom leaderVassal, int warKind, bool rallyFaction, out string msg)
        {
            msg = string.Empty;
            Kingdom liege = GetHegemon(leaderVassal);
            if (liege == null) { msg = "当前非封臣，无法对宗主起兵"; return false; }
            if (leaderVassal.isEnemy(liege)) { msg = "已在与宗主交战中！"; return false; }
            if (World.world == null || World.world.wars == null) { msg = "战争系统未就绪"; return false; }

            // Detach leader vassal from liege's alliance BEFORE starting war & forming rebel coalition!
            LeaveLiegeAllianceForRebellion(leaderVassal, liege);

            WarTypeAsset wt = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            War war = World.world.wars.newWar(leaderVassal, liege, wt);
            if (war == null) { msg = "宣战失败"; return false; }
            _warKinds[war.id] = warKind;

            int joined = 0;
            if (rallyFaction)
            {
                int fw, lw;
                List<Kingdom> allies;
                EstimateFactionPower(leaderVassal, out fw, out lw, out allies);
                if (allies.Count > 0 && World.world.alliances != null)
                {
                    // Reuse native Alliance purely for its rightful role: a Rebel Faction Coalition!
                    Alliance facAl = leaderVassal.hasAlliance() ? leaderVassal.getAlliance() : null;
                    for (int i = 0; i < allies.Count; i++)
                    {
                        Kingdom a = allies[i];
                        if (a == null || !a.isAlive() || a.isEnemy(liege)) continue;
                        LeaveLiegeAllianceForRebellion(a, liege);
                        war.joinAttackers(a);
                        joined++;
                        if (!a.hasAlliance())
                        {
                            _syncingVassalAlliances = true;
                            try
                            {
                                if (facAl == null) facAl = World.world.alliances.newAlliance(leaderVassal, a);
                                else facAl.join(a, true, true);
                            }
                            finally
                            {
                                _syncingVassalAlliances = false;
                            }
                        }
                    }
                }
            }

            // Immediately reveal the realm hierarchy so the player sees the civil war!
            Kingdom top = GetTopSovereign(leaderVassal);
            if (top != null) ExpandedRealmIds.Add(top.id);
            HierarchyVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();

            string wLabel = GetFeudalWarLabel(warKind);
            string extra = joined > 0 ? string.Format("（联合 {0} 名不满封臣结成派系！）", joined) : string.Empty;
            if (CK3LordPlaySystem.IsActive && CK3CourtAuthority.MayRule(leaderVassal))
                CK3LordPlaySystem.ApplyVassalActionDelta(30, 8,
                    string.Format("对宗主 {0} 发动{1}{2}", liege.name, wLabel, extra),
                    string.Format("Declared {0} against {1}!", wLabel, liege.name));
            msg = string.Format("⚔ 已对 {0} 发动{1}{2}", liege.name, wLabel, extra);
            return true;
        }

        // =====================================================================
        // Feudal War Peace Settlement (called from Harmony Prefix on WarManager.endWar!)
        // =====================================================================
        public static void OnWarEnded(War war, WarWinner winner)
        {
            if (war == null) return;
            if (!_warKindsLoaded) LoadWarKindsFromMapStats();
            int kind;
            if (!_warKinds.TryGetValue(war.id, out kind) || kind <= 0) return;
            _warKinds.Remove(war.id);

            Kingdom atk = war.main_attacker;
            Kingdom def = war.main_defender;
            if (atk == null || def == null) return;

            bool atkWon = winner == WarWinner.Attackers;
            bool defWon = winner == WarWinner.Defenders;

            if (kind == FeudalWarIndependence)
            {
                if (atkWon)
                {
                    foreach (Kingdom k in war.getAttackers())
                    {
                        if (k != null && k.isAlive() && GetHegemon(k) == def) GodReleaseTributary(k);
                    }
                    if (GetHegemon(atk) == def) GodReleaseTributary(atk);
                    LogTributaryEvent("ck3_tributary_released", atk.name, def.name, string.Empty);
                }
                else if (defWon)
                {
                    if (atk.data != null) atk.data.set(KeyObligation, Math.Min(ObligationHarsh, GetObligation(atk) + 1));
                    if (def.data != null) CK3UrgentDecision.AdjustMandate(def, 6);
                }
            }
            else if (kind == FeudalWarLiberty)
            {
                KingdomInstitution dInfo = CK3InstitutionSystem.GetInfo(def);
                if (atkWon)
                {
                    if (dInfo != null && dInfo.CrownAuth > 0)
                    {
                        dInfo.CrownAuth--;
                        if (def.data != null) def.data.set("ck3_crown_auth", dInfo.CrownAuth);
                        CK3InstitutionSystem.RefreshCityCapBonus(def, dInfo);
                    }
                    foreach (Kingdom k in war.getAttackers())
                    {
                        if (k != null && k.isAlive() && k.data != null && GetHegemon(k) == def)
                            k.data.set(KeyObligation, ObligationLenient);
                    }
                }
                else if (defWon && def.data != null)
                {
                    CK3UrgentDecision.AdjustMandate(def, 8);
                }
            }
            else if (kind == FeudalWarClaimLiege)
            {
                if (atkWon && GetHegemon(atk) == def)
                {
                    GodReleaseTributary(atk);
                    List<Kingdom> others = GetVassals(def);
                    for (int i = 0; i < others.Count; i++)
                    {
                        if (others[i] != atk && !WouldCreateCycle(atk, others[i]))
                            SetLiegeFields(others[i], atk.id, GetVassalKind(others[i]), GetObligation(others[i]));
                    }
                    BindVassal(atk, def, KindTributary, ObligationStandard);
                }
            }
            else if (kind == FeudalWarRevocation)
            {
                // atk = Liege, def = Vassal
                if (atkWon && GetHegemon(def) == atk && def.cities != null && def.cities.Count > 0)
                {
                    City pick = def.cities[0];
                    for (int i = 0; i < def.cities.Count; i++)
                    {
                        if (def.cities[i] != null && def.cities[i].isAlive() && !def.cities[i].isCapitalCity())
                        { pick = def.cities[i]; break; }
                    }
                    if (def.countCities() <= 1) GodReleaseTributary(def);
                    pick.joinAnotherKingdom(atk, pCaptured: false, pRebellion: false);
                }
                else if (defWon && GetHegemon(def) == atk)
                {
                    GodReleaseTributary(def);
                }
            }
            else if (kind == FeudalWarSubjugation)
            {
                if (atkWon && def.isAlive() && atk.isAlive())
                {
                    GodMakeTributary(atk, def);
                }
                else if (defWon && atk.isAlive() && def.isAlive() && GetHegemon(atk) == def)
                {
                    GodReleaseTributary(atk);
                }
            }
            else if (kind == FeudalWarUprising)
            {
                // atk = Rebel uprising army, def = Target kingdom
                if (defWon && def.isAlive())
                {
                    int gain = def.data != null ? CK3UrgentDecision.AdjustMandate(def, 12) : 0;
                    if (CK3LordPlaySystem.GetPlayerKingdom() == def)
                        CK3LordPlaySystem.ApplyVassalActionDelta(40, -15,
                            "平定起义军 " + atk.name + "，威望+40，天命+" + gain + "！",
                            "Crushed uprising " + atk.name + " (+40 Prestige, +" + gain + " Mandate)!");
                }
            }

            HierarchyVersion++;
            // Re-sync alliances for pacified / newly-subjugated vassals after feudal war ends!
            if (def.isAlive()) SyncRealmAllianceWithVassals(def);
            if (atk.isAlive()) SyncRealmAllianceWithVassals(atk);
            CK3InstitutionSystem.NotifyExternalStateChanged();
        }

        // =====================================================================
        // Reverse CK3 Domain Cycle: Reclaim Vassal Land (keeps ck3_liege_id during war!)
        // =====================================================================
        public static bool TryReclaimVassalLand(Kingdom liege, Kingdom preferredVassal, out string msg)
        {
            msg = string.Empty;
            if (liege == null || !liege.isAlive() || !liege.isCiv() || liege.wild) return false;
            int lim = liege.getMaxCities();
            int cur = liege.countCities();
            if (cur >= lim)
            {
                msg = CK3InstitutionSystem.L(
                    string.Format("当前直辖 {0}/{1} 已达城市上限，无法继续收回封地！", cur, lim),
                    string.Format("At city cap ({0}/{1}), cannot revoke more.", cur, lim));
                return false;
            }

            List<Kingdom> vassals = GetVassals(liege);
            if (vassals.Count == 0)
            {
                msg = CK3InstitutionSystem.L("暂无旗下封臣可供收回领地。", "No vassals to revoke from.");
                return false;
            }

            Kingdom targetV = (preferredVassal != null && preferredVassal.isAlive() && GetHegemon(preferredVassal) == liege)
                ? preferredVassal : null;
            if (targetV == null)
            {
                Vector2 capPos = liege.capital != null ? liege.capital.city_center : Vector2.zero;
                float bestScore = float.MaxValue;
                for (int i = 0; i < vassals.Count; i++)
                {
                    Kingdom v = vassals[i];
                    if (v == null || !v.isAlive() || v.countCities() <= 0 || v.isEnemy(liege)) continue;
                    bool wasGranted = false;
                    if (v.data != null) v.data.get(KeyFromGrant, out wasGranted, false);
                    bool withholding = IsWithholdingTribute(v);
                    float dist = v.capital != null ? (v.capital.city_center - capPos).magnitude : 999f;
                    float sc = dist + v.countCities() * 28f - (wasGranted ? 120f : 0f) - (withholding ? 90f : 0f);
                    if (sc < bestScore) { bestScore = sc; targetV = v; }
                }
            }
            if (targetV == null || targetV.cities == null || targetV.cities.Count == 0) return false;
            if (targetV.isEnemy(liege)) { msg = "正在与该封臣交战中！"; return false; }

            KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(liege);
            int auth = lInfo != null ? lInfo.CrownAuth : 0;
            int mandate = lInfo != null ? lInfo.Mandate : 60;
            string djNm;
            bool isDeJure = CK3InstitutionSystem.IsRightfulDeJureLiege(liege, targetV, out djNm);

            bool strongVassal = targetV.countCities() >= 3 && targetV.power >= liege.power * 0.55f;
            float refuseChance = (strongVassal ? 0.38f : 0.08f) - auth * 0.08f - (isDeJure ? 0.12f : 0f) + (mandate < 45 ? 0.22f : 0f);
            if (refuseChance > 0.15f && UnityEngine.Random.value < refuseChance)
            {
                // Keep ck3_liege_id intact during the Revocation War! Peace settlement resolves annex vs independence.
                WarTypeAsset wt = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
                if (World.world != null && World.world.wars != null && wt != null)
                {
                    War war = World.world.wars.newWar(liege, targetV, wt);
                    if (war != null) _warKinds[war.id] = FeudalWarRevocation;
                }
                ExpandedRealmIds.Add(GetTopSovereign(liege).id);
                HierarchyVersion++;
                msg = CK3InstitutionSystem.L(
                    string.Format("⚔ {0} 抗命拒交封地，引发收回战争！（战期间封臣自动在地图高亮显形）", targetV.name),
                    string.Format("⚔ {0} refused revocation and sparked a war!", targetV.name));
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return false;
            }

            Vector2 lCap = liege.capital != null ? liege.capital.city_center : Vector2.zero;
            City pickCity = null;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < targetV.cities.Count; i++)
            {
                City c = targetV.cities[i];
                if (c == null || !c.isAlive()) continue;
                if (targetV.countCities() > 1 && c.isCapitalCity()) continue;
                float d2 = (c.city_center - lCap).sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; pickCity = c; }
            }
            if (pickCity == null) pickCity = targetV.cities[0];

            string cName = pickCity.name;
            string vName = targetV.name;
            bool fullMerge = targetV.countCities() <= 1;

            try
            {
                if (fullMerge) GodReleaseTributary(targetV);
                pickCity.joinAnotherKingdom(liege, pCaptured: false, pRebellion: false);
                if (lInfo != null)
                {
                    int mCost = (isDeJure || IsWithholdingTribute(targetV)) ? 2 : 5;
                    lInfo.Mandate = Math.Max(0, lInfo.Mandate - mCost);
                    if (liege.data != null) liege.data.set("ck3_mandate", lInfo.Mandate);
                }
                HierarchyVersion++;
                CK3InstitutionSystem.NotifyExternalStateChanged();
                msg = CK3InstitutionSystem.L(
                    fullMerge
                        ? string.Format("👑 收回封地：{0} 已和平并入 {1} 直辖（当前 {2}/{3}）！", vName, liege.name, liege.countCities(), liege.getMaxCities())
                        : string.Format("👑 收回城邑：自 {0} 处收回 {1} 归入直辖（当前 {2}/{3}）！", vName, cName, liege.countCities(), liege.getMaxCities()),
                    fullMerge
                        ? string.Format("Reclaimed {0} into {1}!", vName, liege.name)
                        : string.Format("Revoked {1} from {0}!", vName, cName));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] TryReclaimVassalLand failed: " + ex.Message);
                return false;
            }
        }

        // =====================================================================
        // Yearly Feudal Tick: Tribute, AI Vassal Rebellions, De Jure Vassalization & Two-Way Cap Cycle
        // =====================================================================
        public static void YearlyTick()
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            EnsureLogsAndLocalization();
            EnsureLoadedAndMigrated();
            SyncAllVassalAlliances();

            List<Kingdom> kList = World.world.kingdoms.list;
            _payersByLiegeScratch.Clear();
            _goldByLiegeScratch.Clear();
            Dictionary<long, int> payersByLiege = _payersByLiegeScratch;
            Dictionary<long, int> goldByLiege = _goldByLiegeScratch;
            int aiRevoltsThisYear = 0;

            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            for (int i = 0; i < kList.Count; i++)
            {
                Kingdom trib = kList[i];
                if (trib == null || !trib.isAlive() || !trib.isCiv() || trib.wild) continue;
                Kingdom heg = GetHegemon(trib);
                if (heg == null) continue;

                KingdomInstitution hegInfo = CK3InstitutionSystem.GetInfo(heg);
                KingdomInstitution tInfo = CK3InstitutionSystem.GetInfo(trib);
                int hegTier = GetEffectiveTitleTier(heg);
                int hegMandate = hegInfo != null ? hegInfo.Mandate : 65;
                int tTier = GetEffectiveTitleTier(trib);

                // Strict CK3 Rank Enforcement: if a vassal rises to equal or exceed its liege's title tier,
                // the vassalization bond immediately dissolves!
                if (hegTier <= tTier)
                {
                    GodReleaseTributary(trib);
                    continue;
                }

                // Autonomous AI Vassal Politics: Independence / Liberty War under weak liege or harsh tax!
                if (aiRevoltsThisYear < 1 && trib != playerK && !trib.isEnemy(heg) && !HasCouncilSeat(trib))
                {
                    bool weakLiege = hegMandate < 36 || hegTier <= tTier;
                    bool harshUnrest = GetObligation(trib) >= ObligationHarsh && trib.power >= heg.power * 0.40f;
                    bool withholding = IsWithholdingTribute(trib);
                    if ((weakLiege || harshUnrest || withholding) && UnityEngine.Random.value < (weakLiege ? 0.14f : 0.05f))
                    {
                        string warMsg;
                        int wKind = weakLiege ? FeudalWarIndependence : FeudalWarLiberty;
                        if (TryStartVassalWar(trib, wKind, true, out warMsg))
                        {
                            aiRevoltsThisYear++;
                            continue;
                        }
                    }
                }

                // Skip tribute collection while rebelling or withholding
                if (trib.isEnemy(heg) || IsWithholdingTribute(trib)) continue;
                if (!trib.hasKing() || trib.king == null || !trib.king.isAlive()) continue;
                int gold = trib.king.data.money;
                if (gold < 5) continue;

                int payment = AnnualDues(heg, trib, gold, out _);
                payment = CK3CourtFunds.AnnualPayment(trib, heg, payment);
                if (payment == 0) continue;

                int prevP, prevG;
                payersByLiege.TryGetValue(heg.id, out prevP);
                goldByLiege.TryGetValue(heg.id, out prevG);
                payersByLiege[heg.id] = prevP + 1;
                goldByLiege[heg.id] = prevG + payment;
            }

            foreach (KeyValuePair<long, int> kv in payersByLiege)
            {
                Kingdom heg = World.world.kingdoms.get(kv.Key);
                if (heg == null || !heg.isAlive()) continue;
                KingdomInstitution hegInfo = CK3InstitutionSystem.GetInfo(heg);
                if (hegInfo != null && hegInfo.Mandate < 100)
                {
                    hegInfo.Mandate = Math.Min(100, hegInfo.Mandate + 1);
                    if (heg.data != null) heg.data.set("ck3_mandate", hegInfo.Mandate);
                }
                int gold;
                if (goldByLiege.TryGetValue(kv.Key, out gold) && gold >= 12)
                {
                    LogTributaryEvent("ck3_tribute_paid", heg.name, kv.Value.ToString(), gold.ToString());
                }
            }

            TryAutonomousDeJureVassalization();
            TickAnnualTributesYearly();
            EvaluateYearlyFactionUltimatums();

            // Authentic CK3 Two-Way Dynamic Domain Cycle driven directly by native Kingdom.getMaxCities()
            if (AutoReleaseExcessVassals)
            {
                int autoReleasedThisYear = 0;
                int autoReclaimedThisYear = 0;
                for (int i = 0; i < kList.Count; i++)
                {
                    Kingdom k = kList[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    KingdomInstitution ki = CK3InstitutionSystem.GetInfo(k);
                    if (ki == null || ki.Tier < CK3InstitutionSystem.TierDuchy) continue;
                    int lim = k.getMaxCities();
                    int cur = k.countCities();

                    if (autoReleasedThisYear < 8 && cur > lim && (!k.hasEnemies() || cur > lim + 4))
                    {
                        string unusedMsg;
                        if (ReleaseExcessDomainAsVassals(k, 8, out unusedMsg) > 0)
                            autoReleasedThisYear++;
                    }
                    else if (autoReclaimedThisYear < 2 && cur < lim && !k.hasEnemies() && CountTributaries(k) > 0 && ki.CrownAuth >= 1 && ki.Mandate >= 45)
                    {
                        string unusedMsg;
                        if (TryReclaimVassalLand(k, null, out unusedMsg))
                            autoReclaimedThisYear++;
                    }
                }
            }
        }

        private static void TryAutonomousDeJureVassalization()
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            List<Kingdom> list = World.world.kingdoms.list;
            int conversions = 0;
            for (int i = 0; i < list.Count && conversions < 2; i++)
            {
                Kingdom suz = list[i];
                if (suz == null || !suz.isAlive() || !suz.isCiv() || suz.wild) continue;
                if (CK3LordPlaySystem.IsActive && suz == CK3LordPlaySystem.GetPlayerKingdom()) continue;
                KingdomInstitution sInfo = CK3InstitutionSystem.GetInfo(suz);
                if (sInfo == null || sInfo.Tier < CK3InstitutionSystem.TierKingdom) continue;

                for (int j = 0; j < list.Count; j++)
                {
                    Kingdom cand = list[j];
                    if (cand == null || cand == suz || !cand.isAlive() || !cand.isCiv() || cand.wild) continue;
                    if (CK3LordPlaySystem.IsActive && cand == CK3LordPlaySystem.GetPlayerKingdom()) continue;
                    if (IsTributary(cand) || IsHegemon(cand) || suz.isEnemy(cand)) continue;
                    string djTitle;
                    if (!CK3InstitutionSystem.IsRightfulDeJureLiege(suz, cand, out djTitle)) continue;
                    string reason;
                    if (EvaluateVassalizationOffer(suz, cand, out reason) >= 18)
                    {
                        if (GodMakeTributary(suz, cand))
                        {
                            conversions++;
                            break;
                        }
                    }
                }
            }
        }

        // =====================================================================
        // T2: 4 Feudal Factions & Ultimatums (4 大封建派系最后通牒)
        // =====================================================================

        private const string FactionKey = "ck3_urgent_faction_v1";
        private const string FactionDatesKey = "ck3_urgent_delays_v1";

        internal static void RestoreDispatch(SaveCustomData saved, int year)
        {
            ActivePlayerFactionUltimatum = null;
            saved.get(FactionDatesKey, out string dates, string.Empty);
            CK3CourtDispatches.ReadDelays(dates, year, FactionCooldownUntilYear, VassalSubsidyCalmUntilYear);
            saved.get(FactionKey, out string raw, string.Empty);
            var item = CK3CourtDispatches.Faction(raw, year);
            if (item == null) return;
            Kingdom liege = World.world.kingdoms.get(item.LiegeId);
            Kingdom leader = World.world.kingdoms.get(item.LeaderId);
            if (!CK3CourtAuthority.Live(liege) || !CurrentFactionMember(liege, leader)) return;
            item.LiegeName = liege.name;
            item.LeaderName = leader.name;
            item.FactionName = FactionName(item.FactionType);
            item.DemandSummaryZh = FactionDemandSummary(item.FactionType);
            ActivePlayerFactionUltimatum = item;
        }

        internal static void SaveDispatch(SaveCustomData saved, int year)
        {
            saved.set(FactionKey, CK3CourtDispatches.Write(ActivePlayerFactionUltimatum));
            saved.set(FactionDatesKey, CK3CourtDispatches.WriteDelays(
                FactionCooldownUntilYear, VassalSubsidyCalmUntilYear, year));
        }

        public static string FactionName(int factionType)
        {
            switch (factionType)
            {
                case FactionIndependence: return CK3InstitutionSystem.L("割据独立派", "Independence Faction");
                case FactionAutonomy: return CK3InstitutionSystem.L("诸侯自治派", "Autonomy Faction");
                case FactionClaimant: return CK3InstitutionSystem.L("宗室换君派", "Claimant Faction");
                case FactionDecentralize: return CK3InstitutionSystem.L("分权派", "Decentralize Faction");
                default: return CK3InstitutionSystem.L("封建派系", "Feudal Faction");
            }
        }

        private static string FactionDemandSummary(int factionType)
        {
            switch (factionType)
            {
                case FactionIndependence: return CK3InstitutionSystem.L("要求派系封臣独立，准许后天命最多降低 12", "Grant faction members independence at a cost of up to 12 Mandate");
                case FactionAutonomy: return CK3InstitutionSystem.L("要求减免岁贡至宽松档并降低王权", "Demand lenient tribute & lowered Crown Authority");
                case FactionClaimant: return CK3InstitutionSystem.L("要求另立新君。即使无人接位，让步仍会使天命最多降低 15", "Demand abdication. Conceding costs up to 15 Mandate even if no successor is available");
                case FactionDecentralize: return CK3InstitutionSystem.L("要求释放超额直辖城邑并削减王权", "Demand releasing excess domain & decentralizing crown");
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Groups discontent vassals of a liege into the 4 CK3/Wanguo feudal factions and computes PowerRatio.
        /// O(direct vassals) — lightweight &amp; safe for both UI and yearly tick.
        /// </summary>
        public static List<FeudalFactionInfo> EvaluateFactionsForLiege(Kingdom liege)
        {
            List<FeudalFactionInfo> result = new List<FeudalFactionInfo>(4);
            if (liege == null || !liege.isAlive() || !liege.isCiv()) return result;

            List<Kingdom> vassals = GetVassals(liege);
            if (vassals == null || vassals.Count == 0) return result;

            int curYear = Date.getCurrentYear();
            int liegeWarriors = Math.Max(8, liege.countTotalWarriors() + liege.countCities() * 4);
            KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(liege);
            int mandate = lInfo != null ? lInfo.Mandate : 65;
            int crownAuth = lInfo != null ? lInfo.CrownAuth : 1;
            bool overDomain = liege.countCities() > liege.getMaxCities();
            Actor liegeKing = liege.hasKing() && liege.king != null && liege.king.isAlive() ? liege.king : null;

            FeudalFactionInfo[] buckets = new FeudalFactionInfo[4];
            int[] leaderWarriors = new int[4];

            for (int i = 0; i < vassals.Count; i++)
            {
                Kingdom v = vassals[i];
                if (v == null || !v.isAlive() || v.isEnemy(liege)) continue;

                // Subsidized vassals stay calm temporarily
                int calmUntil;
                if (VassalSubsidyCalmUntilYear.TryGetValue(v.id, out calmUntil) && curYear < calmUntil) continue;

                List<OpinionModifier> mods;
                int op = CK3PersonalDiplomacySystem.EvaluateOpinion(liege, v, out mods);
                bool withholding = IsWithholdingTribute(v);
                int ob = GetObligation(v);
                bool hasSeat = HasCouncilSeat(v);

                // Discontent score check: loyal council vassals or warm friends don't join hostile factions
                if (hasSeat && op >= -5 && !withholding) continue;
                bool discontent = withholding || op <= -12 || (ob >= ObligationHarsh && op < 18) || (mandate < 42 && op < 20) || (overDomain && op < 10);
                if (!discontent) continue;

                // Assign to the most fitting of the 4 factions
                int fType;
                bool diffCult = v.getCulture() != null && liege.getCulture() != null && v.getCulture() != liege.getCulture();
                Actor vKing = v.hasKing() && v.king != null && v.king.isAlive() ? v.king : null;
                bool sameClan = liegeKing != null && vKing != null && liegeKing.hasClan() && vKing.hasClan() && liegeKing.clan == vKing.clan;

                if (sameClan && (mandate < 55 || op <= -20))
                {
                    fType = FactionClaimant;
                }
                else if ((diffCult && op <= -15) || GetVassalKind(v) == KindTributary || mandate < 38)
                {
                    fType = FactionIndependence;
                }
                else if (overDomain && crownAuth >= 2)
                {
                    fType = FactionDecentralize;
                }
                else if (ob >= ObligationHarsh || withholding || crownAuth >= 2)
                {
                    fType = FactionAutonomy;
                }
                else
                {
                    fType = FactionIndependence;
                }

                if (buckets[fType] == null)
                {
                    buckets[fType] = new FeudalFactionInfo
                    {
                        Type = fType,
                        NameZh = FactionName(fType),
                        LiegeWarriors = liegeWarriors
                    };
                }

                int vw = Math.Max(4, v.countTotalWarriors() + v.countCities() * 3);
                buckets[fType].MemberIds.Add(v.id);
                buckets[fType].TotalWarriors += vw;
                if (vw > leaderWarriors[fType])
                {
                    leaderWarriors[fType] = vw;
                    buckets[fType].LeaderId = v.id;
                    buckets[fType].LeaderName = v.name;
                }
            }

            for (int f = 0; f < 4; f++)
            {
                if (buckets[f] != null && buckets[f].MemberIds.Count > 0)
                {
                    buckets[f].PowerRatio = (float)buckets[f].TotalWarriors / Math.Max(1f, liegeWarriors);
                    result.Add(buckets[f]);
                }
            }
            result.Sort(delegate (FeudalFactionInfo a, FeudalFactionInfo b) { return b.PowerRatio.CompareTo(a.PowerRatio); });
            return result;
        }

        private static void EvaluateYearlyFactionUltimatums()
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            int curYear = Date.getCurrentYear();
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            // Prune stale player faction ultimatum if liege/leader vanished
            if (ActivePlayerFactionUltimatum != null)
            {
                Kingdom pl = World.world.kingdoms.get(ActivePlayerFactionUltimatum.LiegeId);
                Kingdom ld = World.world.kingdoms.get(ActivePlayerFactionUltimatum.LeaderId);
                if (!_answeringFaction && (!ReferenceEquals(ActivePlayerFactionUltimatum.SourceMap, World.world.map_stats) ||
                    !CK3CourtAuthority.Live(pl) || !CurrentFactionMember(pl, ld)))
                {
                    ActivePlayerFactionUltimatum = null;
                }
            }

            List<Kingdom> list = World.world.kingdoms.list;
            int aiUltimatumsThisYear = 0;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom liege = list[i];
                if (liege == null || !liege.isAlive() || !liege.isCiv() || liege.wild) continue;
                if (ActivePlayerFactionUltimatum?.LiegeId == liege.id || CountTributaries(liege) == 0) continue;

                List<FeudalFactionInfo> factions = EvaluateFactionsForLiege(liege);
                if (factions.Count == 0) continue;
                FeudalFactionInfo top = factions[0];
                if (top.PowerRatio < FactionUltimatumThreshold) continue;

                string cdKey = liege.id + ":" + top.Type;
                int cdUntil;
                if (FactionCooldownUntilYear.TryGetValue(cdKey, out cdUntil) && curYear < cdUntil) continue;

                if (liege == playerK)
                {
                    if (ActivePlayerFactionUltimatum != null) continue;
                    ActivePlayerFactionUltimatum = new PendingFactionUltimatum
                    {
                        LiegeId = liege.id,
                        LiegeName = liege.name,
                        FactionType = top.Type,
                        FactionName = top.NameZh,
                        LeaderId = top.LeaderId,
                        LeaderName = top.LeaderName,
                        MemberIds = new List<long>(top.MemberIds),
                        DemandSummaryZh = FactionDemandSummary(top.Type),
                        PowerRatio = top.PowerRatio,
                        Year = curYear
                    };
                    FactionCooldownUntilYear[cdKey] = curYear + 5;
                    CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format(
                        CK3InstitutionSystem.L("【派系最后通牒】{0}（军力比 {1:P0}）向朝廷递交最后通牒！",
                            "[Faction Ultimatum] {0} ({1:P0} power) issued an ultimatum!"),
                        top.NameZh, top.PowerRatio));
                }
                else if (aiUltimatumsThisYear < 1)
                {
                    FactionCooldownUntilYear[cdKey] = curYear + 7;
                    aiUltimatumsThisYear++;
                    KingdomInstitution lInfo = CK3InstitutionSystem.GetInfo(liege);
                    int mandate = lInfo != null ? lInfo.Mandate : 65;
                    bool aiYields = (top.PowerRatio >= 1.35f && mandate < 45);
                    if (aiYields)
                    {
                        ApplyFactionConcession(liege, top.Type, top.MemberIds);
                    }
                    else
                    {
                        LaunchFactionCivilWar(liege, top.Type, top.LeaderId, top.MemberIds);
                    }
                }
            }
        }

        /// <summary>
        /// Resolves ActivePlayerFactionUltimatum:
        /// 0 = 让步妥协, 1 = 赐银拉拢(-50g/+25好感/休眠5年), 2 = 逮捕震慑(50%瓦解+8天命 / 50%爆发内战), 3 = 严词拒绝(立即内战).
        /// </summary>
        public static bool ResolvePlayerFactionUltimatum(int choice, out string msg)
        {
            PendingFactionUltimatum u = ActivePlayerFactionUltimatum;
            if (u == null || _answeringFaction || (uint)choice > 3 || !CK3UrgentDecision.Ready)
            {
                msg = CK3InstitutionSystem.L("当前无可执行的派系裁决。", "No faction decision available.");
                return false;
            }
            Kingdom liege = World.world.kingdoms.get(u.LiegeId);
            Kingdom leader = World.world.kingdoms.get(u.LeaderId);
            if (!ReferenceEquals(u.SourceMap, World.world.map_stats) || !CK3CourtAuthority.Live(liege) ||
                !CurrentFactionMember(liege, leader) || (uint)u.FactionType > FactionDecentralize ||
                u.MemberIds == null || !u.MemberIds.Contains(u.LeaderId))
            {
                ActivePlayerFactionUltimatum = null;
                msg = CK3InstitutionSystem.L("领地或首领归属已变，派系通牒作废。", "Faction no longer valid. Ultimatum dismissed.");
                return false;
            }
            if (!CK3CourtAuthority.MayRule(liege))
            {
                msg = CK3InstitutionSystem.L("仅本国领主可裁决这份派系通牒。", "Only this realm's liege can decide.");
                return false;
            }

            _answeringFaction = true;
            try
            {
                var members = new List<long>(u.MemberIds.Count);
                var seen = new HashSet<long>();
                foreach (long id in u.MemberIds)
                    if (seen.Add(id) && CurrentFactionMember(liege, World.world.kingdoms.get(id))) members.Add(id);
                if (!DecideFaction(u, choice, liege, leader, members, out msg)) return false;
                ActivePlayerFactionUltimatum = null;
                BumpHierarchyVersion();
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return true;
            }
            finally { _answeringFaction = false; }
        }

        private static bool CurrentFactionMember(Kingdom liege, Kingdom member)
        {
            if (!CK3CourtAuthority.Live(member) || member == liege || member.isEnemy(liege) || liege.isEnemy(member))
                return false;
            // The hierarchy cache can lag behind an external title reassignment.
            member.data.get(KeyLiegeId, out long current, -1L);
            return current == liege.id && GetHegemon(member) == liege;
        }

        private static bool DecideFaction(PendingFactionUltimatum u, int choice, Kingdom liege, Kingdom leader,
            List<long> members, out string msg)
        {
            int year = Date.getCurrentYear();
            string key = liege.id + ":" + u.FactionType;
            if (choice == 0)
            {
                string detail = ApplyFactionConcession(liege, u.FactionType, members);
                if (string.IsNullOrEmpty(detail))
                {
                    msg = CK3InstitutionSystem.L("当前无法落实让步条件，未扣威望。", "No concession possible. No prestige spent.");
                    return false;
                }
                FactionCooldownUntilYear[key] = year + 8;
                msg = string.Format(CK3InstitutionSystem.L("朝廷向【{0}】让步。{1}", "Conceded to {0}. {1}"), u.FactionName, detail);
                CK3LordPlaySystem.ApplyVassalActionDelta(-25, 10, msg, msg);
                return true;
            }
            if (choice == 1)
            {
                if (!CK3UrgentDecision.TryPay(liege, leader, 50, out msg)) return false;
                int gain = GrantOpinion(liege, leader, 25);
                VassalSubsidyCalmUntilYear[leader.id] = year + 5;
                FactionCooldownUntilYear[key] = year + 5;
                msg = string.Format(CK3InstitutionSystem.L("赐银 50 金拉拢{0}（好感 +{1}），【{2}】休眠 5 年。",
                    "Paid {0} 50 gold (+{1} Opinion). {2} is dormant for 5 years."), leader.name, gain, u.FactionName);
                CK3LordPlaySystem.ApplyVassalActionDelta(-5, -6, msg, msg);
                return true;
            }

            if (choice == 2 && !u.ArrestFailed)
            {
                if (UnityEngine.Random.value < 0.50f)
                {
                    FactionCooldownUntilYear[key] = year + 8;
                    foreach (long id in members) VassalSubsidyCalmUntilYear[id] = year + 5;
                    int gained = CK3UrgentDecision.AdjustMandate(liege, 8);
                    msg = string.Format(CK3InstitutionSystem.L("首领{0}伏罪求饶，【{1}】瓦解，天命 +{2}。",
                        "{0} backed down. {1} dissolved (+{2} Mandate)."), leader.name, u.FactionName, gained);
                    CK3LordPlaySystem.ApplyVassalActionDelta(35, -8, msg, msg);
                    return true;
                }
                // A blocked native war must not turn repeated clicks into a free reroll.
                u.ArrestFailed = true;
            }
            if (!LaunchFactionCivilWar(liege, u.FactionType, u.LeaderId, members))
            {
                msg = choice == 2 ? CK3InstitutionSystem.L("逮捕失手，内战尚未发起。再试逮捕仍会引发内战。",
                    "Arrest failed. Retrying this choice will try to start the civil war again.") :
                    CK3InstitutionSystem.L("未能发起派系内战，通牒仍待裁决。", "Civil war could not start. Ultimatum remains pending.");
                return false;
            }
            msg = (choice == 2 ? CK3InstitutionSystem.L("逮捕失手！", "Arrest failed. ") :
                CK3InstitutionSystem.L("朝廷拒绝通牒！", "Ultimatum rejected. ")) + string.Format(
                CK3InstitutionSystem.L("{0}率【{1}】起兵，内战已开始。", "{0} led {1} into civil war."), leader.name, u.FactionName);
            CK3LordPlaySystem.ApplyVassalActionDelta(choice == 2 ? 10 : 20, choice == 2 ? 12 : 6, msg, msg);
            return true;
        }

        private static int GrantOpinion(Kingdom giver, Kingdom target, int amount)
        {
            Actor first = CK3CourtAuthority.Ruler(giver), second = CK3CourtAuthority.Ruler(target);
            int before = CK3PersonalDiplomacySystem.GetRecord(first, second, false)?.SwayBonus ?? 0;
            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(giver, target, amount);
            return (CK3PersonalDiplomacySystem.GetRecord(first, second, false)?.SwayBonus ?? before) - before;
        }

        private static bool LowerCrownAuthority(Kingdom liege, KingdomInstitution info)
        {
            if (info == null || info.CrownAuth <= 0) return false;
            info.CrownAuth--;
            liege.data.set("ck3_crown_auth", info.CrownAuth);
            CK3InstitutionSystem.RefreshCityCapBonus(liege, info);
            return true;
        }

        private static string ApplyFactionConcession(Kingdom liege, int factionType, List<long> memberIds)
        {
            if (liege == null || !liege.isAlive() || World.world == null || World.world.kingdoms == null) return string.Empty;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(liege);

            switch (factionType)
            {
                case FactionIndependence:
                {
                    int freed = 0;
                    foreach (long id in memberIds)
                    {
                        Kingdom member = World.world.kingdoms.get(id);
                        if (CurrentFactionMember(liege, member) && GodReleaseTributary(member)) freed++;
                    }
                    if (freed == 0) return string.Empty;
                    int lost = -CK3UrgentDecision.AdjustMandate(liege, -12);
                    return string.Format(CK3InstitutionSystem.L("准许 {0} 家封臣独立，天命 −{1}。",
                        "Granted independence to {0} vassals (−{1} Mandate)."), freed, lost);
                }
                case FactionAutonomy:
                {
                    int changed = 0;
                    foreach (long id in memberIds)
                    {
                        Kingdom member = World.world.kingdoms.get(id);
                        if (!CurrentFactionMember(liege, member) ||
                            (GetObligation(member) == ObligationLenient && !IsWithholdingTribute(member))) continue;
                        member.data.set(KeyObligation, ObligationLenient);
                        member.data.set(KeyWithholdTribute, false);
                        changed++;
                    }
                    bool lowered = LowerCrownAuthority(liege, info);
                    if (!lowered && changed == 0) return string.Empty;
                    return (changed > 0 ? string.Format(CK3InstitutionSystem.L("{0} 家封臣改按宽松契约进贡。",
                        "{0} vassals are now on lenient terms. "), changed) : "") +
                        (lowered ? CK3InstitutionSystem.L("王权降一级。", "Crown Authority fell by one.") : "");
                }
                case FactionClaimant:
                {
                    Actor old = CK3CourtAuthority.Ruler(liege), successor = null;
                    if (old != null && liege.units != null && liege.countCities() > 0)
                    {
                        foreach (Actor person in liege.units)
                        {
                            if (person == null || person == old || person.data == null || person.kingdom != liege ||
                                CK3DynastySystem.TryFindLiveActor(person.id) != person || !person.isAdult()) continue;
                            successor = person;
                            break;
                        }
                    }
                    if (successor != null) liege.setKing(successor, false);
                    bool crowned = successor != null && CK3CourtAuthority.Ruler(liege) == successor;
                    int lost = -CK3UrgentDecision.AdjustMandate(liege, -15);
                    if (!crowned && lost == 0) return string.Empty;
                    return crowned ? string.Format(CK3InstitutionSystem.L("新君{0}登基，天命 −{1}。",
                        "{0} took the throne (−{1} Mandate)."), successor.getName(), lost) :
                        string.Format(CK3InstitutionSystem.L("宗室逼宫妥协，天命 −{0}。", "Royal compromise (−{0} Mandate)."), lost);
                }
                case FactionDecentralize:
                {
                    int released = ReleaseExcessDomainAsVassals(liege, 4, out _);
                    bool lowered = LowerCrownAuthority(liege, info);
                    if (!lowered && released == 0) return string.Empty;
                    return (released > 0 ? string.Format(CK3InstitutionSystem.L("析出 {0} 处超额直辖领地。",
                        "Released {0} excess domains. "), released) : "") +
                        (lowered ? CK3InstitutionSystem.L("王权降一级。", "Crown Authority fell by one.") : "");
                }
                default: return string.Empty;
            }
        }

        private static bool LaunchFactionCivilWar(Kingdom liege, int factionType, long leaderId, List<long> memberIds)
        {
            if (!CK3CourtAuthority.Live(liege) || World.world.wars == null) return false;
            Kingdom leader = World.world.kingdoms.get(leaderId);
            if (!CurrentFactionMember(liege, leader)) return false;
            WarTypeAsset wt = WarTypeLibrary.rebellion ?? WarTypeLibrary.normal;
            if (wt == null) return false;
            War w = World.world.wars.newWar(leader, liege, wt);
            if (w == null || !w.isAlive() || w.hasEnded() || w.main_attacker != leader || w.main_defender != liege) return false;

            int warKind = factionType == FactionIndependence ? FeudalWarIndependence :
                factionType == FactionClaimant ? FeudalWarClaimLiege : FeudalWarLiberty;
            RegisterFeudalWar(w.id, warKind);
            LeaveLiegeAllianceForRebellion(leader, liege);
            foreach (long id in memberIds)
            {
                Kingdom member = World.world.kingdoms.get(id);
                if (member == leader || !CurrentFactionMember(liege, member) || w.isDefender(member) || w.isAttacker(member)) continue;
                w.joinAttackers(member);
                if (w.isAttacker(member)) LeaveLiegeAllianceForRebellion(member, liege);
            }
            BumpHierarchyVersion();
            return true;
        }

        // =====================================================================
        // T2: Annual Tribute Pact (澶渊岁币 · map_stats["ck3_annual_tributes"]) & Vassal Subsidies (拨款附庸)
        // =====================================================================

        private static void EnsureTributesLoaded()
        {
            if (_tributesLoaded) return;
            _tributesLoaded = true;
            AnnualTributes.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            string raw;
            World.world.map_stats.custom_data.get(KeyAnnualTributesMapStats, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                string[] f = parts[i].Split(',');
                if (f.Length < 5) continue;
                long pid, rid;
                int g, sy, ey;
                if (long.TryParse(f[0], out pid) &&
                    long.TryParse(f[1], out rid) &&
                    int.TryParse(f[2], out g) &&
                    int.TryParse(f[3], out sy) &&
                    int.TryParse(f[4], out ey))
                {
                    if (g > 0 && ey > sy)
                    {
                        // Old saves have five fields, without a payment year.
                        int paid = int.MinValue;
                        if (f.Length > 5 && int.TryParse(f[5], out int year) && year >= sy && year < ey)
                            paid = year;
                        AnnualTributes.Add(new AnnualTributePact
                        {
                            PayerId = pid,
                            ReceiverId = rid,
                            GoldPerYear = g,
                            StartYear = sy,
                            EndYear = ey,
                            LastPaidYear = paid
                        });
                    }
                }
            }
        }

        public static void FlushTributesToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            EnsureTributesLoaded();
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            if (AnnualTributes.Count == 0)
            {
                World.world.map_stats.custom_data.set(KeyAnnualTributesMapStats, string.Empty);
                return;
            }
            StringBuilder sb = new StringBuilder(128);
            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p == null) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(p.PayerId).Append(',')
                  .Append(p.ReceiverId).Append(',')
                  .Append(p.GoldPerYear).Append(',')
                  .Append(p.StartYear).Append(',')
                  .Append(p.EndYear);
                if (p.LastPaidYear != int.MinValue) sb.Append(',').Append(p.LastPaidYear);
            }
            World.world.map_stats.custom_data.set(KeyAnnualTributesMapStats, sb.ToString());
        }

        public static bool TrySignAnnualTribute(Kingdom payer, Kingdom receiver, int goldPerYear, out string msg)
        {
            msg = string.Empty;
            if (!CK3UrgentDecision.Ready || !CK3CourtAuthority.Live(payer) || !CK3CourtAuthority.Live(receiver) ||
                payer == receiver || !CK3CourtAuthority.MayRule(payer))
            {
                msg = CK3InstitutionSystem.L("请以付币国领主身份向别国缔约。", "Only the paying realm may offer annual tribute to another realm.");
                return false;
            }
            if (payer.isEnemy(receiver))
            {
                msg = CK3InstitutionSystem.L("交战期间无法缔结岁币和平盟约，请先议和。", "Cannot sign annual tribute while at war.");
                return false;
            }
            EnsureTributesLoaded();
            int curYear = Date.getCurrentYear();
            int gold = Mathf.Clamp(goldPerYear <= 0 ? 15 : goldPerYear, 5, 100);

            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p != null && p.EndYear > curYear &&
                    ((p.PayerId == payer.id && p.ReceiverId == receiver.id) || (p.PayerId == receiver.id && p.ReceiverId == payer.id)))
                {
                    msg = CK3InstitutionSystem.L("双方已有生效中的岁币盟约。", "An annual tribute pact already exists between these realms.");
                    return false;
                }
            }

            AnnualTributes.Add(new AnnualTributePact
            {
                PayerId = payer.id,
                ReceiverId = receiver.id,
                GoldPerYear = gold,
                StartYear = curYear,
                EndYear = curYear + AnnualTributeDurationYears
            });

            CK3PersonalDiplomacySystem.AddDirectOpinionBonus(payer, receiver, 18);
            FlushTributesToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(
                CK3InstitutionSystem.L("📜 缔结澶渊岁币之盟：{0} 每年向 {1} 奉纳 {2} 金，换取 {3} 年和平互市！",
                    "Signed Annual Tribute: {0} pays {1} {2}g/yr for {3}y peace!"),
                payer.name, receiver.name, gold, AnnualTributeDurationYears);
            if (CK3LordPlaySystem.IsActive && (CK3LordPlaySystem.GetPlayerKingdom() == payer || CK3LordPlaySystem.GetPlayerKingdom() == receiver))
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(5, -5, msg, msg);
            }
            return true;
        }

        public static bool CancelAnnualTribute(Kingdom payer, Kingdom receiver, out string msg)
        {
            msg = string.Empty;
            if (!CK3UrgentDecision.Ready || !CK3CourtAuthority.Live(payer) || !CK3CourtAuthority.Live(receiver) ||
                payer == receiver || !CK3CourtAuthority.MayRule(payer))
            {
                msg = CK3InstitutionSystem.L("仅付币国可停付岁币。", "Only the paying realm may stop its tribute.");
                return false;
            }
            EnsureTributesLoaded();
            int curYear = Date.getCurrentYear();
            int idx = -1;
            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p != null && p.PayerId == payer.id && p.ReceiverId == receiver.id)
                {
                    idx = i;
                    if (curYear < p.EndYear) break;
                }
            }
            if (idx < 0)
            {
                msg = HasAnnualTributeBetween(payer, receiver)
                    ? CK3InstitutionSystem.L("仅付币国可停付岁币。", "Only the paying realm may stop its tribute.")
                    : CK3InstitutionSystem.L("当前没有生效的岁币盟约。", "No active tribute pact.");
                return false;
            }

            AnnualTributePact removed = AnnualTributes[idx];
            AnnualTributes.RemoveAt(idx);
            bool earlyBreak = curYear < removed.EndYear;
            if (earlyBreak)
            {
                // Grant receiver a 5-year "讨取岁币" CB & opinion penalty
                TributeDefaultCbUntilYear[receiver.id + ":" + payer.id] = curYear + 5;
                CK3PersonalDiplomacySystem.AddDirectOpinionBonus(payer, receiver, -30);
            }
            FlushTributesToMapStats();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = earlyBreak
                ? string.Format(CK3InstitutionSystem.L("⚠ {0} 提前停付岁币！{1} 获得 5 年「讨取岁币」宣战理由（好感 -30）！", "{0} broke annual tribute! {1} gained a 5y Tribute CB (-30 Opinion)!"), payer.name, receiver.name)
                : CK3InstitutionSystem.L("已解除到期岁币盟约。", "Ended expired annual tribute pact.");
            return true;
        }

        public static List<AnnualTributePact> GetAnnualTributePacts(Kingdom k)
        {
            List<AnnualTributePact> res = new List<AnnualTributePact>(4);
            if (k == null) return res;
            EnsureTributesLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p != null && p.EndYear > curYear && (p.PayerId == k.id || p.ReceiverId == k.id))
                    res.Add(p);
            }
            return res;
        }

        public static bool HasAnnualTributeBetween(Kingdom a, Kingdom b)
        {
            if (a == null || b == null || a == b) return false;
            EnsureTributesLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p != null && p.EndYear > curYear &&
                    ((p.PayerId == a.id && p.ReceiverId == b.id) || (p.PayerId == b.id && p.ReceiverId == a.id)))
                    return true;
            }
            return false;
        }

        public static int GetYearlyTributeNet(Kingdom k)
        {
            if (k == null) return 0;
            EnsureTributesLoaded();
            int curYear = Date.getCurrentYear();
            int net = 0;
            for (int i = 0; i < AnnualTributes.Count; i++)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p == null || p.EndYear <= curYear) continue;
                if (p.ReceiverId == k.id) net += p.GoldPerYear;
                else if (p.PayerId == k.id) net -= p.GoldPerYear;
            }
            return net;
        }

        public static bool HasTributeDefaultCB(Kingdom receiver, Kingdom defector)
        {
            if (receiver == null || defector == null) return false;
            int until;
            if (TributeDefaultCbUntilYear.TryGetValue(receiver.id + ":" + defector.id, out until))
            {
                return Date.getCurrentYear() < until;
            }
            return false;
        }

        private static void TickAnnualTributesYearly()
        {
            EnsureTributesLoaded();
            if (AnnualTributes.Count == 0 || World.world == null || World.world.kingdoms == null) return;
            int curYear = Date.getCurrentYear();

            for (int i = AnnualTributes.Count - 1; i >= 0; i--)
            {
                AnnualTributePact p = AnnualTributes[i];
                if (p == null)
                {
                    AnnualTributes.RemoveAt(i);
                    continue;
                }
                Kingdom payer = World.world.kingdoms.get(p.PayerId);
                Kingdom receiver = World.world.kingdoms.get(p.ReceiverId);
                if (!CK3CourtAuthority.Live(payer) || !CK3CourtAuthority.Live(receiver) || payer == receiver || payer.isEnemy(receiver))
                {
                    AnnualTributes.RemoveAt(i);
                    continue;
                }
                bool notify = TabletopControlUI.Instance != null && CK3LordPlaySystem.IsActive &&
                    (CK3LordPlaySystem.GetPlayerKingdom() == payer || CK3LordPlaySystem.GetPlayerKingdom() == receiver);
                if (curYear >= p.EndYear)
                {
                    AnnualTributes.RemoveAt(i);
                    if (notify) TabletopControlUI.Instance.ShowToast(string.Format(CK3InstitutionSystem.L(
                        "{0}与{1}的岁币盟约已到期，本年不再收付。", "Tribute between {0} and {1} has expired. No payment due."),
                        payer.name, receiver.name));
                    continue;
                }
                if (p.LastPaidYear == curYear || curYear < p.StartYear) continue;
                // Automatic settlement must also work between two AI realms.
                Actor king = CK3CourtAuthority.Ruler(payer);
                if (king != null && king.money < p.GoldPerYear && CK3CourtAuthority.Ruler(receiver) != null)
                {
                    TributeDefaultCbUntilYear[receiver.id + ":" + payer.id] = curYear + 5;
                    CK3PersonalDiplomacySystem.AddDirectOpinionBonus(payer, receiver, -25);
                    AnnualTributes.RemoveAt(i);
                    if (notify) TabletopControlUI.Instance.ShowToast(string.Format(CK3InstitutionSystem.L(
                        "{0}私库不足 {2} 金，岁币违约，未扣金。{1} 获得 5 年「讨取岁币」宣战理由。",
                        "{0} defaulted on {2} gold of tribute. No debit. {1} gains a 5-year Tribute CB."),
                        payer.name, receiver.name, p.GoldPerYear));
                    continue;
                }
                int previous = p.LastPaidYear;
                p.LastPaidYear = curYear;
                if (!CK3UrgentDecision.TryPay(payer, receiver, p.GoldPerYear, out string reason))
                {
                    p.LastPaidYear = previous;
                    if (notify) TabletopControlUI.Instance.ShowToast(string.Format(CK3InstitutionSystem.L(
                        "{0}向{1}交付岁币暂缓。{2}", "Tribute from {0} to {1} deferred. {2}"), payer.name, receiver.name, reason));
                }
            }
            // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)
        }

        /// <summary>Subsidize a loyal or wavering vassal (default 30g): transfers gold, +22 personal opinion, calms faction unrest!</summary>
        public static bool TrySubsidizeVassal(Kingdom liege, Kingdom vassal, int gold, out string msg)
        {
            msg = string.Empty;
            if (!CK3UrgentDecision.Ready || !CK3CourtAuthority.Live(liege) || !CK3CourtAuthority.MayRule(liege) ||
                !CurrentFactionMember(liege, vassal))
            {
                msg = CK3InstitutionSystem.L("仅可向本国未反叛的直属附庸拨款。", "Can only subsidize your own non-rebelling direct vassals.");
                return false;
            }

            int amount = gold > 0 ? gold : 30;
            if (!CK3UrgentDecision.TryPay(liege, vassal, amount, out msg)) return false;
            if (vassal.data != null) vassal.data.set(KeyWithholdTribute, false);

            int gain = GrantOpinion(liege, vassal, 22);
            int calm = Math.Max(CalmYears(vassal), 4);
            VassalSubsidyCalmUntilYear[vassal.id] = Date.getCurrentYear() + calm;
            BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            msg = string.Format(
                CK3InstitutionSystem.L("向附庸 {0} 拨款 {1} 金，好感 +{2}，该附庸 {3} 年内不参加新派系。",
                    "Subsidized {0} ({1}g) for +{2} Opinion and {3} years away from new factions."),
                vassal.name, amount, gain, calm);
            if (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == liege)
            {
                CK3LordPlaySystem.ApplyVassalActionDelta(8, -4, msg, msg);
            }
            return true;
        }

        public static void EnsureLogsAndLocalization()
        {
            if (!_logRegistered && AssetManager.world_log_library != null && AssetManager.world_log_library.list != null)
            {
                try
                {
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_tributary_joined",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconAlliance",
                        color = Toolbox.color_log_good,
                        text_replacer = delegate (WorldLogMessage msg, ref string txt)
                        {
                            txt = txt.Replace("$vassal$", msg.special1 ?? string.Empty)
                                     .Replace("$hegemon$", msg.special2 ?? string.Empty);
                        }
                    });
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_tributary_released",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconAlliance",
                        color = Toolbox.color_log_warning,
                        text_replacer = delegate (WorldLogMessage msg, ref string txt)
                        {
                            txt = txt.Replace("$vassal$", msg.special1 ?? string.Empty)
                                     .Replace("$hegemon$", msg.special2 ?? string.Empty);
                        }
                    });
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_tribute_paid",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconMoney",
                        color = Toolbox.color_log_neutral,
                        text_replacer = delegate (WorldLogMessage msg, ref string txt)
                        {
                            txt = txt.Replace("$hegemon$", msg.special1 ?? string.Empty)
                                     .Replace("$count$", msg.special2 ?? string.Empty)
                                     .Replace("$gold$", msg.special3 ?? string.Empty);
                        }
                    });
                    _logRegistered = true;
                }
                catch (Exception ex)
                {
                    _logRegistered = true;
                    Debug.LogWarning("[CK3TabletopMod] Tributary log registration failed: " + ex.Message);
                }
            }

            string lang = CK3InstitutionSystem.UseHanzi ? "zh" : "en";
            if (_locLang == lang && LocalizedTextManager.stringExists("ck3_tributary_joined")) return;
            _locLang = lang;

            LocalizedTextManager.add("ck3_tributary_joined",
                CK3InstitutionSystem.L("$vassal$ 称臣纳贡，成为 $hegemon$ 的封臣。", "$vassal$ swore fealty to $hegemon$."),
                true, string.Empty, false);
            LocalizedTextManager.add("ck3_tributary_released",
                CK3InstitutionSystem.L("$vassal$ 脱离 $hegemon$ 独立自主。", "$vassal$ gained independence from $hegemon$."),
                true, string.Empty, false);
            LocalizedTextManager.add("ck3_tribute_paid",
                CK3InstitutionSystem.L("$count$ 名封臣向 $hegemon$ 缴纳岁贡黄金 $gold$。", "$count$ vassals paid $gold$ gold in tribute to $hegemon$."),
                true, string.Empty, false);
        }

        private static void LogTributaryEvent(string id, string s1, string s2, string s3)
        {
            try
            {
                EnsureLogsAndLocalization();
                WorldLogAsset asset = AssetManager.world_log_library != null ? AssetManager.world_log_library.get(id) : null;
                if (asset == null) return;
                new WorldLogMessage(asset, s1, s2, s3).add();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Tributary log failed: " + ex.Message);
            }
        }
    }
}
