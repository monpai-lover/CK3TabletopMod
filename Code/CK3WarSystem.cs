using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public struct CK3WarScoreBreakdown
    {
        public int Total;         // -100..+100 from main_attacker perspective
        public int Occupation;    // Occupied cities points
        public int Capital;       // Capital occupation bonus (+25/-25)
        public int Battles;       // Casualties delta points
        public int Ticking;       // War goal control bonus (+10/-10)
        public int AtkOccupied;   // Enemy cities occupied by attacker
        public int DefOccupied;   // Attacker cities occupied by defender
    }

    public sealed class CityOccupationRecord
    {
        public long CityId;
        public long OccupierId;
        public long WarId;
        public int OccupiedYear;      // Year occupied (for real CK3 ticking warscore)
        public float LiberationTicks; // 0..100 when original owner counter-sieges
        public long ThirdPartyId;     // Active hostile third-party besieger contesting occupation
        public float ThirdPartyTicks; // 0..100 for third-party takeover
    }

    public sealed class PeaceCityOffer
    {
        public long CityId;
        public string CityName;
        public int Cost;
        public string Reason;
        public bool Selected;
    }

    public sealed class PeaceTermsPreview
    {
        public long WarId;
        public WarWinner Winner;
        public int Budget;
        public int UsedCost;
        public int DisarmCost;
        public int ReparationsCost;
        public bool IncludeDisarm10y;
        public bool IncludeReparations;
        public List<PeaceCityOffer> Cities = new List<PeaceCityOffer>(8);
        public string SummaryZh;
    }

    public sealed class PeaceTreatyRecord
    {
        public long VictorId;
        public long LoserId;
        public int EndYear;
        public bool Disarm;
        public bool Reparations;
        public int ReparationsPerYear;
    }

    public sealed partial class WarUltimatum
    {
        internal readonly MapStats SourceMap = World.world?.map_stats;
    }

    /// <summary>
    /// Authentic CK3 Warscore, Siege, Occupation, Peace Terms &amp; Ultimatum Engine.
    /// - Intercepts City.finishCapture during active wars so captured cities become OCCUPIED
    ///   (with refined diagonal hatching under map names) rather than flipping permanently mid-war!
    /// - Tracks Warscore (-100..+100) from Occupation, Capital Fall, Battles &amp; Ticking Goal.
    /// - Enforces peace with De Jure/Claim peace cost pricing, anti-exclave contiguity, 10y Disarmament &amp; Reparations.
    /// - Supports Pre-War Ultimatums (先礼后兵战书) with AI yield evaluation or player auto-pause choice.
    /// - Intercepts loss of a liege's last direct city to try borrowing land from loyal vassals!
    /// </summary>
    public static class CK3WarSystem
    {
        private const string MapStatsKey = "ck3_occupations";
        private const string TreatiesMapStatsKey = "ck3_peace_treaties";

        public const int DisarmClauseCost = 15;
        public const int ReparationsClauseCost = 12;
        public const int TreatyDurationYears = 10;

        private static readonly Dictionary<long, CityOccupationRecord> Occupations = new Dictionary<long, CityOccupationRecord>(32);
        private static readonly List<PeaceTreatyRecord> Treaties = new List<PeaceTreatyRecord>(16);
        private static readonly FieldInfo CityCaptureTicksField = AccessTools.Field(typeof(City), "_capture_ticks");
        private static readonly FieldInfo CityVisualCaptureTicksField = AccessTools.Field(typeof(City), "last_visual_capture_ticks");
        private static bool _loaded;
        private static bool _settlingWarGuard;
        public static int OccupationVersion { get; private set; }
        public static WarUltimatum PendingPlayerUltimatum { get; private set; }
        private static bool _answeringUltimatum;

        public static void OnWorldCleared()
        {
            Occupations.Clear();
            Treaties.Clear();
            PendingPlayerUltimatum = null;
            _loaded = false;
            OccupationVersion++;
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            Occupations.Clear();
            Treaties.Clear();
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;

            string raw;
            World.world.map_stats.custom_data.get(MapStatsKey, out raw, string.Empty);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] parts = raw.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string[] f = parts[i].Split(',');
                    if (f.Length < 3) continue;
                    long cid, oid, wid;
                    if (long.TryParse(f[0], out cid) && long.TryParse(f[1], out oid) && long.TryParse(f[2], out wid))
                    {
                        int occYr = Date.getCurrentYear();
                        if (f.Length >= 4) int.TryParse(f[3], out occYr);
                        Occupations[cid] = new CityOccupationRecord { CityId = cid, OccupierId = oid, WarId = wid, OccupiedYear = occYr };
                    }
                }
            }

            string tRaw;
            World.world.map_stats.custom_data.get(TreatiesMapStatsKey, out tRaw, string.Empty);
            if (!string.IsNullOrEmpty(tRaw))
            {
                string[] tParts = tRaw.Split(';');
                for (int i = 0; i < tParts.Length; i++)
                {
                    if (string.IsNullOrEmpty(tParts[i])) continue;
                    string[] f = tParts[i].Split(',');
                    if (f.Length < 6) continue;
                    long vid, lid;
                    int endY, dis, rep, repGold;
                    if (long.TryParse(f[0], out vid) &&
                        long.TryParse(f[1], out lid) &&
                        int.TryParse(f[2], out endY) &&
                        int.TryParse(f[3], out dis) &&
                        int.TryParse(f[4], out rep) &&
                        int.TryParse(f[5], out repGold))
                    {
                        Treaties.Add(new PeaceTreatyRecord
                        {
                            VictorId = vid,
                            LoserId = lid,
                            EndYear = endY,
                            Disarm = dis > 0,
                            Reparations = rep > 0,
                            ReparationsPerYear = Math.Max(0, repGold)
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

            if (Occupations.Count == 0)
            {
                World.world.map_stats.custom_data.set(MapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder sb = new StringBuilder(128);
                foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
                {
                    CityOccupationRecord r = kv.Value;
                    if (r == null) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(r.CityId).Append(',').Append(r.OccupierId).Append(',').Append(r.WarId).Append(',').Append(r.OccupiedYear);
                }
                World.world.map_stats.custom_data.set(MapStatsKey, sb.ToString());
            }

            if (Treaties.Count == 0)
            {
                World.world.map_stats.custom_data.set(TreatiesMapStatsKey, string.Empty);
            }
            else
            {
                StringBuilder tb = new StringBuilder(128);
                for (int i = 0; i < Treaties.Count; i++)
                {
                    PeaceTreatyRecord t = Treaties[i];
                    if (t == null) continue;
                    if (tb.Length > 0) tb.Append(';');
                    tb.Append(t.VictorId).Append(',')
                      .Append(t.LoserId).Append(',')
                      .Append(t.EndYear).Append(',')
                      .Append(t.Disarm ? 1 : 0).Append(',')
                      .Append(t.Reparations ? 1 : 0).Append(',')
                      .Append(t.ReparationsPerYear);
                }
                World.world.map_stats.custom_data.set(TreatiesMapStatsKey, tb.ToString());
            }
        }

        public static bool IsCityOccupied(City c)
        {
            if (c == null) return false;
            EnsureLoaded();
            return Occupations.ContainsKey(c.id);
        }

        public static Kingdom GetOccupier(City c)
        {
            if (c == null || World.world == null || World.world.kingdoms == null) return null;
            EnsureLoaded();
            CityOccupationRecord rec;
            if (!Occupations.TryGetValue(c.id, out rec)) return null;
            Kingdom occ = World.world.kingdoms.get(rec.OccupierId);
            if (occ == null || !occ.isAlive())
            {
                Occupations.Remove(c.id);
                return null;
            }
            return occ;
        }

        public static void ClearOccupation(City c)
        {
            if (c == null) return;
            EnsureLoaded();
            if (Occupations.Remove(c.id))
            {
                OccupationVersion++;
                RefreshPaperHighlight();
            }
        }

        /// <summary>Find the primary active non-total war between two kingdoms.</summary>
        public static War FindActiveWar(Kingdom a, Kingdom b)
        {
            if (a == null || b == null || World.world == null || World.world.wars == null) return null;
            foreach (War w in a.getWars())
            {
                if (w == null || !w.isAlive() || w.hasEnded() || w.isTotalWar()) continue;
                if (w.isInWarWith(a, b)) return w;
            }
            return null;
        }

        public static bool IsCityOccupiedByFriendlySide(City c, Kingdom attacker)
        {
            if (c == null || attacker == null) return false;
            Kingdom occ = GetOccupier(c);
            if (occ == null) return false;
            return occ == attacker || !occ.isEnemy(attacker);
        }

        public static void ClearVanillaCaptureState(City city)
        {
            if (city == null) return;
            try
            {
                city.being_captured_by = null;
                if (CityCaptureTicksField != null) CityCaptureTicksField.SetValue(city, 0f);
                if (CityVisualCaptureTicksField != null) CityVisualCaptureTicksField.SetValue(city, 0);
            }
            catch { }
        }

        private static void RetargetArmiesAwayFromOccupiedCity(City occupiedCity, Kingdom occupier)
        {
            if (occupiedCity == null || occupier == null || World.world == null || World.world.cities == null || World.world.cities.list == null)
                return;
            List<City> list = World.world.cities.list;
            for (int i = 0; i < list.Count; i++)
            {
                City c = list[i];
                if (c == null || !c.isAlive() || c.target_attack_city != occupiedCity) continue;
                if (c.kingdom == occupier || (c.kingdom != null && !c.kingdom.isEnemy(occupier)))
                {
                    c.target_attack_city = null;
                    c.target_attack_zone = null;
                }
            }
        }

        public static bool IsCityOccupiedByEnemy(City c, Kingdom ourKingdom)
        {
            if (c == null || ourKingdom == null) return false;
            Kingdom occ = GetOccupier(c);
            return occ != null && occ.isEnemy(ourKingdom);
        }

        public static void ClearStaleOccupiedTargetPrefix(City pCity)
        {
            if (pCity == null || !pCity.isAlive() || pCity.kingdom == null || !pCity.kingdom.isAlive()) return;
            EnsureLoaded();
            if (Occupations.Count == 0) return;
            if (pCity.target_attack_city != null && IsCityOccupiedByFriendlySide(pCity.target_attack_city, pCity.kingdom))
            {
                pCity.target_attack_city = null;
                pCity.target_attack_zone = null;
            }
        }

        /// <summary>
        /// Harmony Postfix helper for CityBehCheckAttackZone.execute:
        /// Prevents attacking armies from parking forever on an already-occupied enemy city, and
        /// redirects them cleanly to the nearest UNOCCUPIED enemy city (or an occupied friendly city to liberate!).
        /// </summary>
        public static void RedirectAttackTargetBeforeOrAfter(City pCity)
        {
            if (pCity == null || !pCity.isAlive() || pCity.kingdom == null || !pCity.kingdom.isAlive()) return;
            if (!pCity.hasAnyWarriors()) return;
            EnsureLoaded();
            if (Occupations.Count == 0) return;

            // If currently targeting a city already occupied by our side, immediately drop that stale order!
            City curTarget = pCity.target_attack_city;
            if (curTarget != null && IsCityOccupiedByFriendlySide(curTarget, pCity.kingdom))
            {
                pCity.target_attack_city = null;
                pCity.target_attack_zone = null;
                curTarget = null;
            }

            if (curTarget != null || !pCity.isOkToSendArmy()) return;

            // Pick nearest UNOCCUPIED enemy city (or enemy city held by a hostile 3rd party),
            // or liberate one of our own / allied cities currently under enemy occupation!
            City bestTarget = null;
            float bestDistSq = float.MaxValue;
            Kingdom ourK = pCity.kingdom;

            // 1. Check enemy cities not already occupied by our side
            if (World.world != null && World.world.cities != null && World.world.cities.list != null)
            {
                List<City> allCities = World.world.cities.list;
                for (int i = 0; i < allCities.Count; i++)
                {
                    City ec = allCities[i];
                    if (ec == null || !ec.isAlive() || ec.kingdom == null || !ec.kingdom.isAlive()) continue;
                    if (!ourK.isEnemy(ec.kingdom)) continue;
                    if (IsCityOccupiedByFriendlySide(ec, ourK)) continue;
                    if (!ec.reachableFrom(pCity)) continue;
                    float dSq = Toolbox.SquaredDistVec2Float(ec.city_center, pCity.city_center);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestTarget = ec;
                    }
                }
            }

            // 2. If no unoccupied enemy city is reachable, check if our own homeland / ally has an occupied city to liberate!
            if (bestTarget == null && World.world != null && World.world.cities != null)
            {
                foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
                {
                    CityOccupationRecord r = kv.Value;
                    if (r == null) continue;
                    City oc = World.world.cities.get(r.CityId);
                    if (oc == null || !oc.isAlive() || oc.kingdom == null) continue;
                    if (oc.kingdom != ourK && oc.kingdom.isEnemy(ourK)) continue;
                    Kingdom occ = World.world.kingdoms != null ? World.world.kingdoms.get(r.OccupierId) : null;
                    if (occ == null || !occ.isEnemy(ourK)) continue;
                    if (!oc.reachableFrom(pCity)) continue;
                    float dSq = Toolbox.SquaredDistVec2Float(oc.city_center, pCity.city_center);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestTarget = oc;
                    }
                }
            }

            if (bestTarget != null)
            {
                pCity.target_attack_city = bestTarget;
                if (bestTarget.buildings != null && bestTarget.buildings.Count > 0)
                {
                    Building bld = bestTarget.buildings.GetRandom();
                    pCity.target_attack_zone = (bld != null && bld.current_tile != null) ? bld.current_tile.zone : null;
                }
                if (pCity.target_attack_zone == null && bestTarget.hasZones())
                {
                    pCity.target_attack_zone = bestTarget.zones.GetRandom();
                }
            }
        }

        /// <summary>
        /// Harmony Prefix helper for City.finishCapture:
        /// 1. Protects a Liege losing its last direct city by attempting to borrow 1 city from a loyal vassal!
        /// 2. Records CK3 Occupation instead of instantly flipping permanent ownership during active wars.
        /// 3. Immediately clears vanilla capture ticks &amp; redirects armies to the next unoccupied enemy city.
        /// 4. Immediately settles the war when total occupation / +-100% warscore is achieved!
        /// Returns false to skip vanilla finishCapture when handled as an occupation.
        /// </summary>
        public static bool HandleFinishCapturePrefix(City city, Kingdom capturer)
        {
            if (city == null || capturer == null || !city.isAlive() || !capturer.isAlive()) return true;
            Kingdom owner = city.kingdom;
            if (owner == null || owner == capturer || !owner.isCiv() || !capturer.isCiv()) return true;

            War war = FindActiveWar(capturer, owner);
            if (war == null) return true; // Let edge/non-war captures run normally

            // Track occupation rather than permanent transfer mid-war!
            EnsureLoaded();
            ClearVanillaCaptureState(city);
            // The native capture meter may fill again while a city remains
            // occupied. Preserve liberation progress and the first court ruling.
            if (IsOccupiedBy(city, capturer, war)) return false;
            // Vanilla disbands the entire garrison and clears each profession.
            Actor veteran = CK3CourtDramaSystem.FindDefendingWarrior(city);
            city.removeSoldiers();
            Occupations[city.id] = new CityOccupationRecord
            {
                CityId = city.id,
                OccupierId = capturer.id,
                WarId = war.id,
                OccupiedYear = Date.getCurrentYear(),
                LiberationTicks = 0f,
                ThirdPartyId = -1L,
                ThirdPartyTicks = 0f
            };
            OccupationVersion++;
            RefreshPaperHighlight();

            // Immediately retarget friendly armies away from this now-occupied city so they advance cleanly!
            RetargetArmiesAwayFromOccupiedCity(city, capturer);

            // T3 Court Drama: Captive roll, Emperor Hostage check & Siege Milestone
            CK3CourtDramaSystem.OnCityCaptured(city, capturer, war, veteran);

            // An AI may already have made peace here. A player's live choice
            // takes priority even if this capture also reached 100% warscore.
            if (war.isAlive() && !war.hasEnded() && !CK3CourtDramaSystem.AwaitsHostageDecision(war))
                CheckOccupationResult(city, capturer, owner, war);
            return false;
        }

        // Do not load records here. War and court saves restore in separate
        // lifecycle steps. An occupation in a different war is never a match.
        internal static bool IsOccupiedBy(City city, Kingdom occupier, War war)
        {
            CityOccupationRecord rec;
            return city != null && city.data != null && occupier != null && war != null &&
                Occupations.TryGetValue(city.id, out rec) && rec != null &&
                rec.OccupierId == occupier.id && rec.WarId == war.id;
        }

        internal static void ResumeAfterHostageDecision(EmperorHostageChoice choice)
        {
            if (choice == null || World.world == null || World.world.wars == null ||
                World.world.kingdoms == null || World.world.cities == null) return;
            Kingdom holder = World.world.kingdoms.get(choice.HolderKingdomId);
            Kingdom owner = World.world.kingdoms.get(choice.PuppetKingdomId);
            War war = World.world.wars.get(choice.WarId);
            if (!CK3CourtAuthority.Live(holder) || !CK3CourtAuthority.Live(owner) ||
                war == null || !war.isAlive() || war.hasEnded() || !holder.isEnemy(owner) ||
                CK3CourtDramaSystem.AwaitsHostageDecision(war)) return;

            EnsureLoaded();
            City city = owner.capital;
            if (!IsOccupiedBy(city, holder, war) || !city.isAlive() || city.isRekt() ||
                (choice.CityId > 0 && choice.CityId != city.id) || city.kingdom != owner ||
                World.world.cities.get(city.id) != city) return;
            CheckOccupationResult(city, holder, owner, war);
        }

        private static void CheckOccupationResult(City city, Kingdom capturer, Kingdom owner, War war)
        {
            // If EVERY direct city of owner is now occupied, check Liege Survival by Borrowing Vassal Land!
            if (CountUnoccupiedCities(owner) == 0 && CK3TributarySystem.CountTributaries(owner) > 0)
            {
                string bMsg;
                if (CK3TributarySystem.TryBorrowCityFromVassal(owner, out bMsg))
                {
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(bMsg))
                        TabletopControlUI.Instance.ShowToast(bMsg);
                    return; // Liege survives on borrowed vassal land!
                }
            }

            // Recompute Warscore AFTER recording occupation & checking vassal borrow
            bool isCap = city.isCapitalCity();
            CK3WarScoreBreakdown ws = ComputeWarscore(war);
            int dispScore = war.isAttacker(capturer) ? ws.Total : -ws.Total;
            if (TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(string.Format(
                    "🏴 {0} 攻占了 {1}（{2}）· 战分 {3:+#;-#;0}%",
                    capturer.name, city.name, isCap ? "首都陷落+25%" : "已占领", dispScore));
            }

            // Auto-enforce peace at +-100% Warscore (includes 100% Total Occupation!)
            if (ws.Total >= 100)
            {
                SettleWar(war, WarWinner.Attackers);
            }
            else if (ws.Total <= -100)
            {
                SettleWar(war, WarWinner.Defenders);
            }
        }

        /// <summary>
        /// Harmony Prefix helper for City.updateCapture:
        /// - Purges stale occupation if occupier is no longer at war with city.kingdom.
        /// - If original owner or its allies counter-siege, accumulate liberation progress to recapture cleanly!
        /// - If a hostile third party besieges an occupied city, lets them seize the occupation instead of deadlocking!
        /// </summary>
        public static bool HandleUpdateCapturePrefix(City city, float pElapsed, Dictionary<Kingdom, int> capturingUnits)
        {
            if (city == null || capturingUnits == null) return true;
            EnsureLoaded();
            CityOccupationRecord rec;
            if (!Occupations.TryGetValue(city.id, out rec)) return true;

            Kingdom occ = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(rec.OccupierId) : null;
            War war = World.world != null && World.world.wars != null ? World.world.wars.get(rec.WarId) : null;
            if (occ == null || !occ.isAlive() || war == null || !war.isAlive() || war.hasEnded() ||
                city.kingdom == null || !occ.isEnemy(city.kingdom))
            {
                ClearOccupation(city);
                return true;
            }

            ClearVanillaCaptureState(city);

            // Tally occupying defenders vs liberating forces vs hostile third-party besiegers
            int libCount = 0;
            int occCount = 0;
            Kingdom bestThird = null;
            int thirdCount = 0;
            foreach (KeyValuePair<Kingdom, int> kv in capturingUnits)
            {
                Kingdom k = kv.Key;
                if (k == null || !k.isAlive() || kv.Value <= 0) continue;
                if (k == occ || !k.isEnemy(occ))
                {
                    occCount += kv.Value;
                }
                else if (k == city.kingdom || !k.isEnemy(city.kingdom))
                {
                    libCount += kv.Value;
                }
                else if (k.isEnemy(city.kingdom) && k.isEnemy(occ))
                {
                    if (kv.Value > thirdCount)
                    {
                        thirdCount = kv.Value;
                        bestThird = k;
                    }
                }
            }

            if (libCount > 0 && libCount >= occCount && libCount >= thirdCount)
            {
                rec.ThirdPartyTicks = Math.Max(0f, rec.ThirdPartyTicks - 0.8f);
                rec.LiberationTicks += (1.35f + 0.45f * Mathf.Min(12, libCount)) * Mathf.Max(0.5f, pElapsed * 10f);
                if (rec.LiberationTicks >= 100f)
                {
                    ClearOccupation(city);
                    if (TabletopControlUI.Instance != null)
                        TabletopControlUI.Instance.ShowToast(string.Format("🕊 {0} 光复了沦陷城邑「{1}」！", city.kingdom.name, city.name));
                }
            }
            else if (bestThird != null && thirdCount > occCount && thirdCount > libCount)
            {
                if (rec.ThirdPartyId != bestThird.id)
                {
                    rec.ThirdPartyId = bestThird.id;
                    rec.ThirdPartyTicks = 0f;
                }
                rec.LiberationTicks = Math.Max(0f, rec.LiberationTicks - 0.6f);
                rec.ThirdPartyTicks += (1.2f + 0.4f * Mathf.Min(12, thirdCount)) * Mathf.Max(0.5f, pElapsed * 10f);
                if (rec.ThirdPartyTicks >= 100f)
                {
                    War thirdWar = FindActiveWar(bestThird, city.kingdom);
                    if (thirdWar != null)
                    {
                        rec.OccupierId = bestThird.id;
                        rec.WarId = thirdWar.id;
                        rec.OccupiedYear = Date.getCurrentYear();
                        rec.LiberationTicks = 0f;
                        rec.ThirdPartyId = -1L;
                        rec.ThirdPartyTicks = 0f;
                        OccupationVersion++;
                        RefreshPaperHighlight();
                        RetargetArmiesAwayFromOccupiedCity(city, bestThird);
                        if (!CK3CourtDramaSystem.AwaitsHostageDecision(thirdWar))
                        {
                            CK3WarScoreBreakdown tws = ComputeWarscore(thirdWar);
                            if (tws.Total >= 100) SettleWar(thirdWar, WarWinner.Attackers);
                            else if (tws.Total <= -100) SettleWar(thirdWar, WarWinner.Defenders);
                        }
                    }
                }
            }
            else
            {
                if (rec.LiberationTicks > 0f) rec.LiberationTicks = Math.Max(0f, rec.LiberationTicks - 0.6f);
                if (rec.ThirdPartyTicks > 0f) rec.ThirdPartyTicks = Math.Max(0f, rec.ThirdPartyTicks - 0.6f);
            }
            return false; // Prevent vanilla instant-flip while occupied
        }

        public static int CountUnoccupiedCities(Kingdom k)
        {
            if (k == null || k.cities == null) return 0;
            EnsureLoaded();
            int cnt = 0;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c != null && c.isAlive() && !Occupations.ContainsKey(c.id)) cnt++;
            }
            return cnt;
        }

        private static int CountLivingCities(Kingdom k)
        {
            if (k == null || k.cities == null) return 0;
            int cnt = 0;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c != null && c.isAlive()) cnt++;
            }
            return cnt;
        }

        /// <summary>
        /// Authentic CK3 Warscore (-100..+100 from main_attacker perspective):
        /// - Proportional occupation score (-80..+80) so 1-city / 2-city Counties properly hit 100%!
        /// - Capital fall bonus (+25/-25)
        /// - Real yearly ticking warscore (+10..+40 / -10..-40) while holding enemy cities
        /// - Instant +-100% Total Occupation rule when main_defender or main_attacker has 0 unoccupied cities!
        /// </summary>
        public static CK3WarScoreBreakdown ComputeWarscore(War war)
        {
            CK3WarScoreBreakdown b = new CK3WarScoreBreakdown();
            if (war == null || !war.isAlive()) return b;
            EnsureLoaded();

            Kingdom atk = war.main_attacker;
            Kingdom def = war.main_defender;
            if (atk == null || def == null) return b;

            int atkSideTotal = 0;
            int atkSideUnocc = 0;
            foreach (Kingdom ak in war.getAttackers())
            {
                if (ak == null || !ak.isAlive()) continue;
                atkSideTotal += CountLivingCities(ak);
                atkSideUnocc += CountUnoccupiedCities(ak);
            }
            int defSideTotal = 0;
            int defSideUnocc = 0;
            foreach (Kingdom dk in war.getDefenders())
            {
                if (dk == null || !dk.isAlive()) continue;
                defSideTotal += CountLivingCities(dk);
                defSideUnocc += CountUnoccupiedCities(dk);
            }

            int defMainTotal = CountLivingCities(def);
            int defMainUnocc = CountUnoccupiedCities(def);
            int atkMainTotal = CountLivingCities(atk);
            int atkMainUnocc = CountUnoccupiedCities(atk);

            int curYear = Date.getCurrentYear();
            int capPts = 0;
            int earliestAtkOccYear = curYear;
            int earliestDefOccYear = curYear;

            foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
            {
                CityOccupationRecord r = kv.Value;
                if (r == null) continue;
                City c = World.world != null && World.world.cities != null ? World.world.cities.get(r.CityId) : null;
                if (c == null || !c.isAlive() || c.kingdom == null) continue;
                Kingdom occ = World.world.kingdoms != null ? World.world.kingdoms.get(r.OccupierId) : null;
                if (occ == null || !occ.isAlive()) continue;

                // Match occupations recorded under this war OR held by this war's belligerents against each other
                bool belongsToWar = (r.WarId == war.id) || war.isInWarWith(occ, c.kingdom);
                if (!belongsToWar) continue;

                int occYr = r.OccupiedYear > 0 ? r.OccupiedYear : curYear;
                if (war.isAttacker(occ) && war.isDefender(c.kingdom))
                {
                    b.AtkOccupied++;
                    if (occYr < earliestAtkOccYear) earliestAtkOccYear = occYr;
                    if (c.isCapitalCity() && c.kingdom == def) capPts += 25;
                }
                else if (war.isDefender(occ) && war.isAttacker(c.kingdom))
                {
                    b.DefOccupied++;
                    if (occYr < earliestDefOccYear) earliestDefOccYear = occYr;
                    if (c.isCapitalCity() && c.kingdom == atk) capPts -= 25;
                }
            }

            int atkOccPts = defSideTotal > 0 ? Mathf.RoundToInt(80f * b.AtkOccupied / defSideTotal) : 0;
            int defOccPts = atkSideTotal > 0 ? Mathf.RoundToInt(80f * b.DefOccupied / atkSideTotal) : 0;
            // Also reward dominating the main opponent directly even when allies exist
            if (defMainTotal > 0 && defMainUnocc == 0 && b.AtkOccupied > 0)
                atkOccPts = Math.Max(atkOccPts, 75);
            if (atkMainTotal > 0 && atkMainUnocc == 0 && b.DefOccupied > 0)
                defOccPts = Math.Max(defOccPts, 75);

            b.Occupation = Mathf.Clamp(atkOccPts - defOccPts, -80, 80);
            b.Capital = Mathf.Clamp(capPts, -25, 25);
            b.Battles = Mathf.Clamp((war.data.dead_defenders - war.data.dead_attackers) * 2, -45, 45);

            if (b.AtkOccupied > b.DefOccupied)
            {
                int heldYears = Math.Max(1, curYear - earliestAtkOccYear + 1);
                int capLimit = b.Capital > 0 ? 40 : 30;
                b.Ticking = Mathf.Clamp(10 + (heldYears - 1) * 7, 10, capLimit);
            }
            else if (b.DefOccupied > b.AtkOccupied)
            {
                int heldYears = Math.Max(1, curYear - earliestDefOccYear + 1);
                int capLimit = b.Capital < 0 ? 40 : 30;
                b.Ticking = -Mathf.Clamp(10 + (heldYears - 1) * 7, 10, capLimit);
            }

            b.Total = Mathf.Clamp(b.Occupation + b.Capital + b.Battles + b.Ticking, -100, 100);

            // Authentic CK3 Total Occupation Victory Rule:
            // If ALL cities of main_defender (or defender side) are occupied and attackers hold >=1 of them -> +100%!
            bool defTotallyOccupied = (defSideTotal > 0 && defSideUnocc == 0 && b.AtkOccupied > 0)
                                   || (defMainTotal > 0 && defMainUnocc == 0 && b.AtkOccupied > 0);
            bool atkTotallyOccupied = (atkSideTotal > 0 && atkSideUnocc == 0 && b.DefOccupied > 0)
                                   || (atkMainTotal > 0 && atkMainUnocc == 0 && b.DefOccupied > 0);

            if (defTotallyOccupied && !atkTotallyOccupied) b.Total = 100;
            else if (atkTotallyOccupied && !defTotallyOccupied) b.Total = -100;

            return b;
        }

        // =====================================================================
        // T1 Peace Cost Pricing, Contiguity & Post-War Treaties (10y Disarm / Reparations)
        // =====================================================================

        /// <summary>
        /// Evaluates warscore cost for taker to annex city c:
        /// - De Jure / Rightful claim: 0.5x base (28 -> 14)
        /// - Non-de-jure / Unclaimed:  3.0x base (28 -> 84)
        /// - Disconnected exclave:     additional x2.2 (capped at 95)
        /// </summary>
        public static int EvaluateCityPeaceCost(Kingdom taker, City c, War war, out string reason)
        {
            return EvaluateCityPeaceCostInternal(taker, c, war, null, out reason);
        }

        private static int EvaluateCityPeaceCostInternal(Kingdom taker, City c, War war, HashSet<long> virtualOwnedCityIds, out string reason)
        {
            reason = string.Empty;
            if (taker == null || c == null) return 24;

            bool isRightful = IsCityDeJureOrClaimedBy(taker, c);
            // County-scale pricing (each WorldBox City = 1 County <=24 zones):
            // Rightful/De Jure claim: 16 pts; Unclaimed contiguous: 36 pts; Disconnected exclave: x1.6 (cap 72)
            int cost = isRightful ? 16 : 36;
            reason = isRightful
                ? CK3InstitutionSystem.L("法理正统 0.5×", "De Jure 0.5x")
                : CK3InstitutionSystem.L("非法理宣称", "Unclaimed");

            bool contiguous = IsCityAdjacentToKingdom(c, taker, virtualOwnedCityIds);
            if (!contiguous)
            {
                cost = Math.Min(72, Mathf.RoundToInt(cost * 1.6f));
                reason += CK3InstitutionSystem.L(" · 跨海/飞地×1.6", " · Exclave x1.6");
            }
            return Mathf.Clamp(cost, 10, 72);
        }

        private static bool IsCityDeJureOrClaimedBy(Kingdom taker, City c)
        {
            if (taker == null || c == null) return false;
            if (CK3PersonalDiplomacySystem.HasValidClaimOnCity(taker, c)) return true;
            int di, ki, ei;
            CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei);
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(taker);
            if (info != null && ki >= 0 && info.CoreKingdom == ki) return true;

            DeJureTitle dt = CK3InstitutionSystem.GetDuchy(di);
            if (dt != null && dt.HolderId == taker.id) return true;
            DeJureTitle kt = CK3InstitutionSystem.GetDeJureKingdom(ki);
            if (kt != null && kt.HolderId == taker.id) return true;
            DeJureTitle et = CK3InstitutionSystem.GetDeJureEmpire(ei);
            if (et != null && et.HolderId == taker.id) return true;
            return false;
        }

        private static bool IsCityAdjacentToKingdom(City c, Kingdom k, HashSet<long> virtualOwnedCityIds)
        {
            if (c == null || k == null) return true;
            if (k.cities == null || k.cities.Count == 0) return true;

            if (c.neighbours_cities != null && c.neighbours_cities.Count > 0)
            {
                foreach (City nb in c.neighbours_cities)
                {
                    if (nb == null || !nb.isAlive()) continue;
                    if (nb.kingdom == k) return true;
                    if (virtualOwnedCityIds != null && virtualOwnedCityIds.Contains(nb.id)) return true;
                }
            }

            // Geometric proximity fallback (handles narrow straits / unrefreshed neighbour cache)
            Vector2 pos = c.city_center;
            const float maxDistSq = 44f * 44f;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City kc = k.cities[i];
                if (kc == null || !kc.isAlive()) continue;
                Vector2 d = kc.city_center - pos;
                if (d.x * d.x + d.y * d.y <= maxDistSq) return true;
            }
            if (virtualOwnedCityIds != null && virtualOwnedCityIds.Count > 0 && World.world != null && World.world.cities != null)
            {
                foreach (long vid in virtualOwnedCityIds)
                {
                    City vc = World.world.cities.get(vid);
                    if (vc == null || !vc.isAlive()) continue;
                    Vector2 d = vc.city_center - pos;
                    if (d.x * d.x + d.y * d.y <= maxDistSq) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Builds a deterministic preview of which occupied cities fit in the winner's warscore budget
        /// (greedy lowest-cost first with dynamic contiguity updates so borders stay clean!).
        /// </summary>
        public static PeaceTermsPreview BuildPeaceTermsPreview(War war, WarWinner winner, bool includeDisarm10y, bool includeReparations)
        {
            PeaceTermsPreview prev = new PeaceTermsPreview
            {
                WarId = war != null ? war.id : -1L,
                Winner = winner,
                IncludeDisarm10y = includeDisarm10y,
                IncludeReparations = includeReparations
            };
            if (war == null || !war.isAlive() || World.world == null || World.world.cities == null || World.world.kingdoms == null)
            {
                prev.SummaryZh = CK3InstitutionSystem.L("当前无有效战争。", "No active war.");
                return prev;
            }
            EnsureLoaded();

            if (winner != WarWinner.Attackers && winner != WarWinner.Defenders)
            {
                prev.Budget = 0;
                prev.SummaryZh = CK3InstitutionSystem.L("白和平：双方停战，归还全部占领城邑。", "White Peace: return all occupied cities.");
                return prev;
            }

            bool atkWon = winner == WarWinner.Attackers;
            Kingdom winMain = atkWon ? war.main_attacker : war.main_defender;
            Kingdom loseMain = atkWon ? war.main_defender : war.main_attacker;
            CK3WarScoreBreakdown ws = ComputeWarscore(war);
            int sideScore = atkWon ? ws.Total : -ws.Total;
            bool totalOcc = loseMain != null && CountLivingCities(loseMain) > 0 && CountUnoccupiedCities(loseMain) == 0;
            prev.Budget = totalOcc ? 100 : Math.Max(36, Math.Abs(sideScore));

            int used = 0;
            if (includeDisarm10y && used + DisarmClauseCost <= prev.Budget)
            {
                prev.DisarmCost = DisarmClauseCost;
                used += DisarmClauseCost;
            }
            else
            {
                prev.IncludeDisarm10y = false;
            }
            if (includeReparations && used + ReparationsClauseCost <= prev.Budget)
            {
                prev.ReparationsCost = ReparationsClauseCost;
                used += ReparationsClauseCost;
            }
            else
            {
                prev.IncludeReparations = false;
            }

            // Collect occupied enemy cities held by the winning side (including cross-war matched belligerents!)
            List<City> candidates = new List<City>(8);
            HashSet<long> seenCand = new HashSet<long>();
            foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
            {
                CityOccupationRecord r = kv.Value;
                if (r == null) continue;
                City c = World.world.cities.get(r.CityId);
                Kingdom occ = World.world.kingdoms.get(r.OccupierId);
                if (c == null || !c.isAlive() || occ == null || !occ.isAlive()) continue;
                bool occOnWinSide = atkWon ? war.isAttacker(occ) : war.isDefender(occ);
                bool ownerOnLoseSide = atkWon ? war.isDefender(c.kingdom) : war.isAttacker(c.kingdom);
                if (!occOnWinSide || !ownerOnLoseSide) continue;
                if (seenCand.Add(c.id)) candidates.Add(c);
            }

            // Iteratively pick cheapest city (re-evaluating contiguity after each pick!)
            HashSet<long> pickedIds = new HashSet<long>();
            List<City> remaining = new List<City>(candidates);
            while (remaining.Count > 0)
            {
                int bestIdx = -1;
                int bestCost = int.MaxValue;
                string bestReason = string.Empty;
                for (int i = 0; i < remaining.Count; i++)
                {
                    string rsn;
                    int cost = EvaluateCityPeaceCostInternal(winMain, remaining[i], war, pickedIds, out rsn);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestIdx = i;
                        bestReason = rsn;
                    }
                }
                if (bestIdx < 0) break;

                City chosen = remaining[bestIdx];
                remaining.RemoveAt(bestIdx);
                bool canAfford = (used + bestCost) <= prev.Budget;
                int effectiveCost = bestCost;
                // Guarantee at least 1 occupied conquest on decisive victory so 100% victory never cedes 0 cities!
                if (!canAfford && pickedIds.Count == 0 && (totalOcc || Math.Abs(sideScore) >= 40))
                {
                    canAfford = true;
                    effectiveCost = Math.Max(0, prev.Budget - used);
                }
                if (canAfford)
                {
                    used += effectiveCost;
                    pickedIds.Add(chosen.id);
                }
                prev.Cities.Add(new PeaceCityOffer
                {
                    CityId = chosen.id,
                    CityName = chosen.name,
                    Cost = effectiveCost,
                    Reason = bestReason,
                    Selected = canAfford
                });
            }

            prev.UsedCost = used;
            int selCount = 0;
            for (int i = 0; i < prev.Cities.Count; i++) if (prev.Cities[i].Selected) selCount++;

            StringBuilder sb = new StringBuilder(96);
            sb.AppendFormat(CK3InstitutionSystem.L("战分预算 {0}/{1}", "Budget {0}/{1}"), prev.UsedCost, prev.Budget);
            sb.AppendFormat(CK3InstitutionSystem.L(" · 割城 {0}/{1} 座", " · Cede {0}/{1} cities"), selCount, prev.Cities.Count);
            if (prev.IncludeDisarm10y) sb.Append(CK3InstitutionSystem.L(" · 10年裁军停战", " · 10y Disarm"));
            if (prev.IncludeReparations) sb.Append(CK3InstitutionSystem.L(" · 10年战争赔款", " · 10y Reparations"));
            prev.SummaryZh = sb.ToString();
            return prev;
        }

        /// <summary>
        /// Enforces a CK3/Wanguo peace treaty with budgeted city cessions (preventing border gore/exclaves),
        /// optional 10-year disarmament + truce, and optional 10-year annual war reparations!
        /// </summary>
        public static bool TryEnforcePeaceWithTerms(War war, WarWinner winner, bool includeDisarm10y, bool includeReparations, out string msg)
        {
            msg = string.Empty;
            if (war == null || !war.isAlive() || war.hasEnded() || World.world == null || World.world.wars == null)
            {
                msg = CK3InstitutionSystem.L("当前战争已结束或无效。", "War is no longer active.");
                return false;
            }
            EnsureLoaded();

            if (_settlingWarGuard)
            {
                msg = CK3InstitutionSystem.L("和约正在结算中。", "Settlement already in progress.");
                return false;
            }
            _settlingWarGuard = true;
            try
            {
                return TryEnforcePeaceWithTermsCore(war, winner, includeDisarm10y, includeReparations, out msg);
            }
            finally
            {
                _settlingWarGuard = false;
            }
        }

        private static bool TryEnforcePeaceWithTermsCore(War war, WarWinner winner, bool includeDisarm10y, bool includeReparations, out string msg)
        {
            msg = string.Empty;
            int fwKind = CK3TributarySystem.GetFeudalWarKind(war);
            PeaceTermsPreview prev = BuildPeaceTermsPreview(war, winner, includeDisarm10y, includeReparations);

            List<CityOccupationRecord> warOccs = new List<CityOccupationRecord>(8);
            foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
            {
                CityOccupationRecord r = kv.Value;
                if (r == null) continue;
                bool match = (r.WarId == war.id);
                if (!match && World.world.cities != null && World.world.kingdoms != null)
                {
                    City rc = World.world.cities.get(r.CityId);
                    Kingdom ro = World.world.kingdoms.get(r.OccupierId);
                    if (rc != null && ro != null && war.isInWarWith(ro, rc.kingdom)) match = true;
                }
                if (match) warOccs.Add(r);
            }

            Kingdom atk = war.main_attacker;
            Kingdom def = war.main_defender;
            bool atkWon = winner == WarWinner.Attackers;
            Kingdom winMain = atkWon ? atk : def;
            Kingdom loseMain = atkWon ? def : atk;

            // Archive exact peace terms into Nation Wiki before ending war!
            CK3NationWikiSystem.RecordCompletedWar(war, winner, prev.SummaryZh);

            // End war first (triggers CK3TributarySystem.OnWarEnded via Harmony Prefix!)
            World.world.wars.endWar(war, winner);

            int cededCount = 0;
            if (fwKind == CK3TributarySystem.FeudalWarNone &&
                (winner == WarWinner.Attackers || winner == WarWinner.Defenders) &&
                winMain != null && winMain.isAlive())
            {
                for (int i = 0; i < prev.Cities.Count; i++)
                {
                    PeaceCityOffer offer = prev.Cities[i];
                    if (offer == null || !offer.Selected) continue;
                    City c = World.world.cities.get(offer.CityId);
                    if (c == null || !c.isAlive()) continue;

                    Kingdom loser = c.kingdom;
                    if (loser != null && loser.countCities() <= 1 && CK3TributarySystem.CountTributaries(loser) > 0)
                    {
                        string bm;
                        if (!CK3TributarySystem.TryBorrowCityFromVassal(loser, out bm))
                            CK3TributarySystem.ReleaseAllVassalsOnCollapse(loser);
                    }
                    if (c.kingdom != winMain)
                    {
                        if (loser != null && c.data != null)
                            c.data.set(CK3UprisingEventSystem.KeyFormerKingdomId, loser.id.ToString());
                        ClearVanillaCaptureState(c);
                        c.joinAnotherKingdom(winMain, pCaptured: true, pRebellion: false);
                        Occupations.Remove(c.id);
                        cededCount++;
                    }
                }
            }

            // Record 10-year Disarmament / Reparations treaty if checked and loser still stands
            if ((prev.IncludeDisarm10y || prev.IncludeReparations) &&
                winMain != null && winMain.isAlive() &&
                loseMain != null && loseMain.isAlive())
            {
                int curYear = Date.getCurrentYear();
                int repGold = prev.IncludeReparations ? Mathf.Clamp(10 + loseMain.countCities() * 2, 10, 25) : 0;
                AddOrUpdateTreaty(winMain.id, loseMain.id, curYear + TreatyDurationYears, prev.IncludeDisarm10y, prev.IncludeReparations, repGold);
            }

            for (int i = 0; i < warOccs.Count; i++) Occupations.Remove(warOccs[i].CityId);
            OccupationVersion++;
            FlushToMapStats();
            RefreshPaperHighlight();
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();

            if (winner == WarWinner.Peace)
            {
                msg = CK3InstitutionSystem.L("🕊 双方签订白和平，战事平息。", "Signed White Peace.");
                if (atk != null && def != null)
                {
                    CK3KingdomArchive.RecordMilestone(atk.id, "和约", string.Format("与 {0} 签订白和平，罢兵休战。", def.name), def.id, def.name);
                    CK3KingdomArchive.RecordMilestone(def.id, "和约", string.Format("与 {0} 签订白和平，罢兵休战。", atk.name), atk.id, atk.name);
                }
            }
            else
            {
                msg = string.Format(
                    CK3InstitutionSystem.L("🕊 和约签订：{0} 获胜（割得 {1} 城{2}{3}）", "Peace signed: {0} wins ({1} cities{2}{3})"),
                    winMain != null ? winMain.name : "胜方",
                    cededCount,
                    prev.IncludeDisarm10y ? CK3InstitutionSystem.L(" · 10年裁军", " · 10y Disarm") : string.Empty,
                    prev.IncludeReparations ? CK3InstitutionSystem.L(" · 10年赔款", " · 10y Reparations") : string.Empty);
                if (winMain != null && loseMain != null)
                {
                    CK3KingdomArchive.RecordMilestone(winMain.id, "和约",
                        string.Format("战胜 {0} 订立城下之盟，获割 {1} 城。", loseMain.name, cededCount),
                        loseMain.id, loseMain.name);
                    CK3KingdomArchive.RecordMilestone(loseMain.id, "和约",
                        string.Format("战败于 {0} 签和约割让 {1} 城。", winMain.name, cededCount),
                        winMain.id, winMain.name);
                }
            }

            if (TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(msg);
            }
            return true;
        }

        private static void AddOrUpdateTreaty(long victorId, long loserId, int endYear, bool disarm, bool reparations, int repPerYear)
        {
            for (int i = 0; i < Treaties.Count; i++)
            {
                PeaceTreatyRecord t = Treaties[i];
                if (t != null && t.VictorId == victorId && t.LoserId == loserId)
                {
                    t.EndYear = Math.Max(t.EndYear, endYear);
                    t.Disarm = t.Disarm || disarm;
                    t.Reparations = t.Reparations || reparations;
                    if (repPerYear > t.ReparationsPerYear) t.ReparationsPerYear = repPerYear;
                    return;
                }
            }
            Treaties.Add(new PeaceTreatyRecord
            {
                VictorId = victorId,
                LoserId = loserId,
                EndYear = endYear,
                Disarm = disarm,
                Reparations = reparations,
                ReparationsPerYear = repPerYear
            });
        }

        public static bool HasActiveTruceOrDisarm(Kingdom attacker, Kingdom defender, out string reason)
        {
            reason = string.Empty;
            if (attacker == null || defender == null) return false;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < Treaties.Count; i++)
            {
                PeaceTreatyRecord t = Treaties[i];
                if (t == null || t.EndYear <= curYear) continue;
                if (t.Disarm && t.LoserId == attacker.id && t.VictorId == defender.id)
                {
                    reason = string.Format(
                        CK3InstitutionSystem.L("受战后裁军停战条约约束（剩余 {0} 年）", "Bound by disarmament truce ({0}y left)"),
                        t.EndYear - curYear);
                    return true;
                }
            }
            if (CK3TributarySystem.HasAnnualTributeBetween(attacker, defender))
            {
                reason = CK3InstitutionSystem.L("双方存在生效中的澶渊岁币和平盟约，不可直接兴兵（须先解除岁币）", "Bound by active Annual Tribute peace pact");
                return true;
            }
            return false;
        }

        public static bool IsDisarmed(Kingdom k, out int yearsLeft)
        {
            yearsLeft = 0;
            if (k == null) return false;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < Treaties.Count; i++)
            {
                PeaceTreatyRecord t = Treaties[i];
                if (t != null && t.Disarm && t.LoserId == k.id && t.EndYear > curYear)
                {
                    yearsLeft = Math.Max(yearsLeft, t.EndYear - curYear);
                }
            }
            return yearsLeft > 0;
        }

        public static int GetYearlyReparationsNet(Kingdom k)
        {
            if (k == null) return 0;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            int net = 0;
            for (int i = 0; i < Treaties.Count; i++)
            {
                PeaceTreatyRecord t = Treaties[i];
                if (t == null || !t.Reparations || t.EndYear <= curYear) continue;
                if (t.VictorId == k.id) net += t.ReparationsPerYear;
                else if (t.LoserId == k.id) net -= t.ReparationsPerYear;
            }
            return net;
        }

        public static List<PeaceTreatyRecord> GetActiveTreaties(Kingdom k)
        {
            List<PeaceTreatyRecord> res = new List<PeaceTreatyRecord>(4);
            if (k == null) return res;
            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < Treaties.Count; i++)
            {
                PeaceTreatyRecord t = Treaties[i];
                if (t != null && t.EndYear > curYear && (t.VictorId == k.id || t.LoserId == k.id))
                    res.Add(t);
            }
            return res;
        }

        // =====================================================================
        // T1 Pre-War Ultimatum (战前「先礼后兵」战书)
        // =====================================================================

        /// <summary>
        /// Sends a formal pre-war ultimatum demanding a border/de-jure city, vassalage, or 40g tribute.
        /// Weak/friendly AI may submit peacefully; player targets trigger Auto-Pause and PendingPlayerUltimatum!
        /// </summary>
        public static bool TrySendWarUltimatum(Kingdom sender, Kingdom target, int cbKind, out string msg)
        {
            if (_answeringUltimatum || !CK3UrgentDecision.Ready || !CK3CourtAuthority.Live(sender) ||
                !CK3CourtAuthority.Live(target) || sender == target || (uint)cbKind > CK3PersonalDiplomacySystem.CbSubjugation ||
                (!CK3CourtAuthority.MayRule(sender) && !CK3CourtAuthority.MayRule(target)))
            {
                msg = CK3InstitutionSystem.L("战书目标、宣战理由或领主权限无效。", "Invalid ultimatum or authority.");
                return false;
            }
            if (cbKind == CK3PersonalDiplomacySystem.CbSubjugation &&
                (CK3TributarySystem.GetHegemon(target) == sender ||
                CK3TributarySystem.GetEffectiveTitleTier(sender) <= CK3TributarySystem.GetEffectiveTitleTier(target)))
            {
                msg = CK3InstitutionSystem.L("对方已臣服或爵位不低于本国，不能要求称臣。", "Cannot demand vassalage from this realm.");
                return false;
            }
            if (sender.isEnemy(target))
            {
                msg = CK3InstitutionSystem.L("双方已在交战中，无需下战书。", "Already at war.");
                return false;
            }
            string truceReason;
            if (HasActiveTruceOrDisarm(sender, target, out truceReason))
            {
                msg = truceReason;
                return false;
            }

            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            WarUltimatum pending = PendingPlayerUltimatum;
            if (pending != null && !CurrentUltimatum(pending, World.world.kingdoms.get(pending.SenderId),
                World.world.kingdoms.get(pending.TargetId)))
                pending = PendingPlayerUltimatum = null;
            if (pending != null && (target == playerK ||
                (pending.SenderId == sender.id && pending.TargetId == target.id) ||
                (pending.SenderId == target.id && pending.TargetId == sender.id)))
            {
                msg = CK3InstitutionSystem.L("已有待决战书，请先裁决原件。", "Resolve the existing ultimatum first.");
                return false;
            }
            WarUltimatum u = BuildUltimatum(sender, target, cbKind);

            // If target is player-controlled, hold for player's decision + auto-pause!
            if (playerK != null && target == playerK)
            {
                PendingPlayerUltimatum = u;
                CK3LordPlaySystem.TriggerCriticalAutoPause(string.Format(
                    CK3InstitutionSystem.L("【战书】{0} 要求：{1}", "[Ultimatum] {0} demands: {1}"),
                    sender.name, u.DemandSummaryZh));
                msg = string.Format(
                    CK3InstitutionSystem.L("📜 收到 {0} 战书：{1}（请于待决事项中裁决）", "Received ultimatum from {0}: {1}"),
                    sender.name, u.DemandSummaryZh);
                return true;
            }

            // AI target evaluates yield vs war
            float senderPow = sender.countTotalWarriors() + sender.countCities() * 8f + 10f;
            float targetPow = target.countTotalWarriors() + target.countCities() * 8f + 10f;
            float ratio = senderPow / Math.Max(1f, targetPow);
            List<OpinionModifier> opMods;
            int opinion = CK3PersonalDiplomacySystem.EvaluateOpinion(target, sender, out opMods);

            float yieldChance;
            if (ratio >= 2.5f) yieldChance = 0.62f;
            else if (ratio >= 1.8f) yieldChance = 0.40f;
            else if (ratio >= 1.3f) yieldChance = 0.22f;
            else yieldChance = 0.06f;

            if (cbKind == CK3PersonalDiplomacySystem.CbSubjugation) yieldChance -= 0.16f;
            yieldChance += opinion * 0.0025f;
            yieldChance = Mathf.Clamp(yieldChance, 0.03f, 0.80f);

            _answeringUltimatum = true;
            try
            {
                if (UnityEngine.Random.value < yieldChance)
                {
                    if (!ExecuteUltimatumYield(u, sender, target, out msg)) return false;
                    msg = string.Format(CK3InstitutionSystem.L("{0} 接受战书，{1}。", "{0} yielded to your ultimatum, {1}."),
                        target.name, msg);
                    return true;
                }
                if (!StartUltimatumWar(u, sender, target))
                {
                    msg = string.Format(CK3InstitutionSystem.L("{0} 拒绝战书，宣战未能生效。",
                        "{0} refused the ultimatum. War declaration failed."), target.name);
                    return false;
                }
                string cause = cbKind == CK3PersonalDiplomacySystem.CbSubjugation ? CK3InstitutionSystem.L("迫使称臣战", "Subjugation War") :
                    cbKind == CK3PersonalDiplomacySystem.CbDeJureClaim ? CK3InstitutionSystem.L("法理宣称战", "De Jure Claim War") :
                    CK3InstitutionSystem.L("征服战争", "Conquest War");
                msg = string.Format(CK3InstitutionSystem.L("{0} 拒绝战书，{1}已经开始。",
                    "{0} refused the ultimatum. The {1} has begun."), target.name, cause);
                if (CK3CourtAuthority.MayRule(sender)) CK3LordPlaySystem.ApplyVassalActionDelta(15, 4, msg, msg);
                return true;
            }
            finally { _answeringUltimatum = false; }
        }

        public static bool AcceptPlayerUltimatum(out string msg)
        {
            return AnswerPlayerUltimatum(true, out msg);
        }

        public static bool RejectPlayerUltimatum(out string msg)
        {
            return AnswerPlayerUltimatum(false, out msg);
        }

        private static bool AnswerPlayerUltimatum(bool accept, out string msg)
        {
            WarUltimatum u = PendingPlayerUltimatum;
            if (u == null || _answeringUltimatum || !CK3UrgentDecision.Ready)
            {
                msg = CK3InstitutionSystem.L("当前无可裁决的战书。", "No ultimatum available.");
                return false;
            }
            Kingdom sender = World.world.kingdoms.get(u.SenderId);
            Kingdom target = World.world.kingdoms.get(u.TargetId);
            if (!CurrentUltimatum(u, sender, target))
            {
                PendingPlayerUltimatum = null;
                msg = CK3InstitutionSystem.L("战局、条约或所索城邑已有变化。原战书作废，未付款。", "Ultimatum expired. No payment made.");
                return false;
            }
            if (!CK3CourtAuthority.MayRule(target))
            {
                msg = CK3InstitutionSystem.L("仅受书国领主可裁决战书。", "Only the recipient can answer this ultimatum.");
                return false;
            }

            _answeringUltimatum = true;
            try
            {
                if (accept)
                {
                    if (!ExecuteUltimatumYield(u, sender, target, out msg)) return false;
                    msg = string.Format(CK3InstitutionSystem.L("接受{0}战书，{1}。对方十年内不得再向我方开战。",
                        "Accepted {0}'s ultimatum ({1}) for a 10-year truce."), sender.name, msg);
                }
                else
                {
                    if (!StartUltimatumWar(u, sender, target))
                    {
                        msg = CK3InstitutionSystem.L("对方未能宣战，战书仍待裁决。", "War declaration failed. Ultimatum remains pending.");
                        return false;
                    }
                    msg = string.Format(CK3InstitutionSystem.L("拒绝{0}的战书，两国已开战。", "Rejected {0}'s ultimatum. War has begun."), sender.name);
                }

                PendingPlayerUltimatum = null;
                if (CK3CourtAuthority.MayRule(target))
                    CK3LordPlaySystem.ApplyVassalActionDelta(accept ? -25 : 20, accept ? 12 : 5, msg, msg);
                return true;
            }
            finally { _answeringUltimatum = false; }
        }

        // The general declaration action breaks alliances and grants the active
        // player an attacker bonus. Here the player can be on either side.
        private static bool StartUltimatumWar(WarUltimatum order, Kingdom sender, Kingdom target)
        {
            WarTypeAsset type = WarTypeLibrary.normal;
            if (type == null || type.total_war || World.world.wars == null) return false;
            bool allied = CK3PersonalDiplomacySystem.ArePersonallyAllied(sender, target);
            if (type.alliance_join && sender.hasAlliance() && sender.getAlliance() == target.getAlliance())
            {
                // startWar enlists a shared alliance on BOTH sides. Leave common
                // allies neutral for this war, without changing the global asset.
                type = new WarTypeAsset
                {
                    id = type.id, name_template = type.name_template, localized_type = type.localized_type,
                    localized_war_name = type.localized_war_name, path_icon = type.path_icon,
                    kingdom_for_name_attacker = type.kingdom_for_name_attacker, can_end_with_plot = type.can_end_with_plot,
                    forced_war = type.forced_war, alliance_join = false
                };
            }
            War war = World.world.diplomacy != null ? World.world.diplomacy.startWar(sender, target, type) :
                World.world.wars.newWar(sender, target, type);
            if (war == null || !war.isAlive() || war.hasEnded() || war.main_attacker != sender || war.main_defender != target)
                return false;
            if (allied) CK3PersonalDiplomacySystem.TryBreakPersonalAlliance(sender, target, out _);
            if (order.CbKind == CK3PersonalDiplomacySystem.CbSubjugation)
                CK3TributarySystem.RegisterFeudalWar(war.id, CK3TributarySystem.FeudalWarSubjugation);
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        private static bool DemandCity(Kingdom target, City city)
        {
            return city != null && city.data != null && city.isAlive() && !city.isRekt() && city.kingdom == target &&
                target.countCities() > 1 && city != target.capital && !city.isCapitalCity() &&
                World.world.cities != null && World.world.cities.get(city.id) == city && !IsCityOccupied(city);
        }

        private static bool CurrentUltimatum(WarUltimatum order, Kingdom sender, Kingdom target)
        {
            if ((uint)order.CbKind > CK3PersonalDiplomacySystem.CbSubjugation ||
                !ReferenceEquals(order.SourceMap, World.world.map_stats) || !CK3CourtAuthority.Live(sender) ||
                !CK3CourtAuthority.Live(target) || sender == target || sender.isEnemy(target) ||
                HasActiveTruceOrDisarm(sender, target, out _)) return false;
            if (order.CbKind == CK3PersonalDiplomacySystem.CbSubjugation)
                return CK3TributarySystem.GetHegemon(target) != sender;
            return order.DemandCityId <= 0 ? order.DemandGold == 40 :
                DemandCity(target, World.world.cities?.get(order.DemandCityId));
        }

        private const string DemandKey = "ck3_urgent_war_v1";

        internal static void SaveDispatch(SaveCustomData saved)
        {
            saved.set(DemandKey, CK3CourtDispatches.Write(PendingPlayerUltimatum));
        }

        internal static void RestoreDispatch(SaveCustomData saved, int year)
        {
            PendingPlayerUltimatum = null;
            saved.get(DemandKey, out string raw, string.Empty);
            var u = CK3CourtDispatches.Ultimatum(raw, year);
            if (u == null) return;
            Kingdom sender = World.world.kingdoms.get(u.SenderId);
            Kingdom target = World.world.kingdoms.get(u.TargetId);
            if (!CurrentUltimatum(u, sender, target)) return;
            DescribeUltimatum(u, sender, target, u.DemandCityId > 0 ? World.world.cities.get(u.DemandCityId) : null);
            PendingPlayerUltimatum = u;
        }

        private static void DescribeUltimatum(WarUltimatum u, Kingdom sender, Kingdom target, City city)
        {
            u.SenderName = sender.name;
            u.TargetName = target.name;
            u.DemandCityName = city != null ? city.name : string.Empty;
            if (u.CbKind == CK3PersonalDiplomacySystem.CbSubjugation)
                u.DemandSummaryZh = CK3InstitutionSystem.L("奉表称臣为附庸", "Submit as Tributary Vassal");
            else if (city != null)
                u.DemandSummaryZh = string.Format(CK3InstitutionSystem.L("割让边城「{0}」", "Cede city {0}"), city.name);
            else
                u.DemandSummaryZh = CK3InstitutionSystem.L("一次奉纳 40 金", "One-time payment of 40 gold");
        }

        private static WarUltimatum BuildUltimatum(Kingdom sender, Kingdom target, int cbKind)
        {
            bool submits = cbKind == CK3PersonalDiplomacySystem.CbSubjugation;
            City city = submits ? null : FindBestUltimatumCity(sender, target);
            var u = new WarUltimatum
            {
                SenderId = sender.id,
                TargetId = target.id,
                CbKind = cbKind,
                DemandCityId = city != null ? city.id : -1L,
                DemandGold = submits || city != null ? 0 : 40,
                SentYear = Date.getCurrentYear()
            };
            DescribeUltimatum(u, sender, target, city);
            return u;
        }

        private static City FindBestUltimatumCity(Kingdom sender, Kingdom target)
        {
            if (target == null || target.cities == null || target.cities.Count <= 1) return null;
            City best = null;
            int bestScore = int.MaxValue;
            for (int i = 0; i < target.cities.Count; i++)
            {
                City c = target.cities[i];
                if (!DemandCity(target, c)) continue;
                string rsn;
                int cost = EvaluateCityPeaceCostInternal(sender, c, null, null, out rsn);
                if (cost < bestScore)
                {
                    bestScore = cost;
                    best = c;
                }
            }
            return best;
        }

        private static bool ExecuteUltimatumYield(WarUltimatum u, Kingdom sender, Kingdom target, out string execMsg)
        {
            if (u.CbKind == CK3PersonalDiplomacySystem.CbSubjugation)
            {
                if (!CK3TributarySystem.GodMakeTributary(sender, target))
                {
                    execMsg = CK3InstitutionSystem.L("未能缔结封臣契约，停战条约未生效。", "Vassalage failed. No truce signed.");
                    return false;
                }
                execMsg = CK3InstitutionSystem.L("奉表称臣", "Submitted as vassal");
            }
            else if (u.DemandCityId > 0)
            {
                City c = World.world.cities?.get(u.DemandCityId);
                if (!DemandCity(target, c))
                {
                    execMsg = CK3InstitutionSystem.L("所索城邑不可割让，未改收金钱。", "The demanded city cannot be ceded. No gold taken.");
                    return false;
                }
                c.joinAnotherKingdom(sender, pCaptured: false, pRebellion: false);
                if (c.kingdom != sender)
                {
                    execMsg = CK3InstitutionSystem.L("割让未完成，停战条约未生效。", "Cession failed. No truce signed.");
                    return false;
                }
                c.data.set(CK3UprisingEventSystem.KeyFormerKingdomId, target.id.ToString());
                execMsg = string.Format(CK3InstitutionSystem.L("割让「{0}」", "Ceded {0}"), c.name);
            }
            else
            {
                if (!CK3UrgentDecision.TryPay(target, sender, u.DemandGold, out execMsg)) return false;
                execMsg = string.Format(CK3InstitutionSystem.L("一次赔付 {0} 金", "Paid {0} gold in full"), u.DemandGold);
            }

            // Only a completed concession prevents the sender from demanding more.
            AddOrUpdateTreaty(target.id, sender.id, Date.getCurrentYear() + TreatyDurationYears, true, false, 0);
            FlushToMapStats();
            CK3TributarySystem.BumpHierarchyVersion();
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        // Annual reparations may be partial, unlike the price in a war ultimatum.
        private static void TransferGoldBetweenRulers(Kingdom payer, Kingdom receiver, int amount)
        {
            Actor from = CK3CourtAuthority.Ruler(payer), to = CK3CourtAuthority.Ruler(receiver);
            if (from == null || to == null || from == to) return;
            int actual = Math.Min(amount, Math.Min(from.money, 99999 - to.money));
            if (actual <= 0) return;
            from.spendMoney(actual);
            to.addMoney(actual);
        }

        /// <summary>Settles war cleanly: transfers occupied cities via Peace Cost Budget, triggers feudal outcomes, clears occupations!</summary>
        public static void SettleWar(War war, WarWinner winner)
        {
            string unused;
            TryEnforcePeaceWithTerms(war, winner, false, false, out unused);
        }

        public static void CleanupWarOccupations(War war)
        {
            if (war == null) return;
            EnsureLoaded();
            List<long> rm = null;
            foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
            {
                if (kv.Value != null && kv.Value.WarId == war.id)
                {
                    if (rm == null) rm = new List<long>(4);
                    rm.Add(kv.Key);
                }
            }
            if (rm != null)
            {
                for (int i = 0; i < rm.Count; i++) Occupations.Remove(rm[i]);
                OccupationVersion++;
                RefreshPaperHighlight();
            }
        }

        public static void YearlyTick()
        {
            if (World.world == null || World.world.wars == null) return;
            EnsureLoaded();

            // 1. Clean up stale occupations (ended wars, dead kingdoms/cities, or non-enemy occupiers!)
            if (Occupations.Count > 0)
            {
                List<long> stale = null;
                foreach (KeyValuePair<long, CityOccupationRecord> kv in Occupations)
                {
                    CityOccupationRecord r = kv.Value;
                    War w = r != null ? World.world.wars.get(r.WarId) : null;
                    City c = r != null && World.world.cities != null ? World.world.cities.get(r.CityId) : null;
                    Kingdom occ = r != null && World.world.kingdoms != null ? World.world.kingdoms.get(r.OccupierId) : null;
                    if (w == null || !w.isAlive() || w.hasEnded() ||
                        c == null || !c.isAlive() || c.kingdom == null ||
                        occ == null || !occ.isAlive() || !occ.isEnemy(c.kingdom))
                    {
                        if (stale == null) stale = new List<long>(4);
                        stale.Add(kv.Key);
                    }
                }
                if (stale != null)
                {
                    for (int i = 0; i < stale.Count; i++) Occupations.Remove(stale[i]);
                    OccupationVersion++;
                    RefreshPaperHighlight();
                }
            }

            // 1B. Authentic CK3 Active-War Resolution & Anti-Stalemate Engine!
            // Settles 100% total-occupation wars immediately and ends AI decisive/stalemate wars cleanly!
            if (World.world.wars.list != null && World.world.wars.list.Count > 0)
            {
                List<War> activeWars = new List<War>(World.world.wars.list);
                Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

                for (int wi = 0; wi < activeWars.Count; wi++)
                {
                    War w = activeWars[wi];
                    if (w == null || !w.isAlive() || w.hasEnded() || w.isTotalWar() ||
                        CK3CourtDramaSystem.AwaitsHostageDecision(w)) continue;

                    Kingdom atk = w.main_attacker;
                    Kingdom def = w.main_defender;
                    if (atk == null || !atk.isAlive() || CountLivingCities(atk) == 0)
                    {
                        SettleWar(w, WarWinner.Defenders);
                        continue;
                    }
                    if (def == null || !def.isAlive() || CountLivingCities(def) == 0)
                    {
                        SettleWar(w, WarWinner.Attackers);
                        continue;
                    }

                    CK3WarScoreBreakdown ws = ComputeWarscore(w);
                    int warAge = Math.Max(0, w.getAge());

                    // Instant settlement on +-100% warscore (including 100% Total Occupation!)
                    if (ws.Total >= 100)
                    {
                        SettleWar(w, WarWinner.Attackers);
                        continue;
                    }
                    if (ws.Total <= -100)
                    {
                        SettleWar(w, WarWinner.Defenders);
                        continue;
                    }

                    bool playerInvolved = playerK != null && (w.isAttacker(playerK) || w.isDefender(playerK));
                    if (playerInvolved) continue;

                    // AI-vs-AI automatic peace decisions:
                    // - Decisive occupation advantage after 2+ years -> enforce victory!
                    // - Sustained advantage after 4+ years -> enforce partial peace!
                    // - Long stalemate after 7+ years -> White Peace (zero forever-frozen wars!)
                    if (warAge >= 2 && ws.Total >= 60 && ws.AtkOccupied > 0)
                    {
                        SettleWar(w, WarWinner.Attackers);
                    }
                    else if (warAge >= 2 && ws.Total <= -60 && ws.DefOccupied > 0)
                    {
                        SettleWar(w, WarWinner.Defenders);
                    }
                    else if (warAge >= 4 && ws.Total >= 40 && ws.AtkOccupied > 0)
                    {
                        SettleWar(w, WarWinner.Attackers);
                    }
                    else if (warAge >= 4 && ws.Total <= -40 && ws.DefOccupied > 0)
                    {
                        SettleWar(w, WarWinner.Defenders);
                    }
                    else if (warAge >= 7 && Math.Abs(ws.Total) < 40)
                    {
                        SettleWar(w, WarWinner.Peace);
                    }
                    else if (warAge >= 12)
                    {
                        WarWinner finalWin = ws.Total >= 20 ? WarWinner.Attackers
                            : (ws.Total <= -20 ? WarWinner.Defenders : WarWinner.Peace);
                        SettleWar(w, finalWin);
                    }
                }
            }

            // 2. Process active post-war treaties (10y Disarmament enforcement & Annual Reparations)
            int curYear = Date.getCurrentYear();
            if (Treaties.Count > 0 && World.world.kingdoms != null)
            {
                for (int i = Treaties.Count - 1; i >= 0; i--)
                {
                    PeaceTreatyRecord t = Treaties[i];
                    if (t == null || curYear >= t.EndYear)
                    {
                        Treaties.RemoveAt(i);
                        continue;
                    }
                    Kingdom victor = World.world.kingdoms.get(t.VictorId);
                    Kingdom loser = World.world.kingdoms.get(t.LoserId);
                    if (victor == null || !victor.isAlive() || loser == null || !loser.isAlive())
                    {
                        Treaties.RemoveAt(i);
                        continue;
                    }

                    // Annual war reparations transfer
                    if (t.Reparations && t.ReparationsPerYear > 0)
                    {
                        TransferGoldBetweenRulers(loser, victor, t.ReparationsPerYear);
                    }

                    // 10-year Disarmament constraint: end unauthorized early re-aggression against victor & curb excess muster
                    if (t.Disarm)
                    {
                        War earlyWar = FindActiveWar(loser, victor);
                        if (earlyWar != null && earlyWar.main_attacker == loser)
                        {
                            World.world.wars.endWar(earlyWar, WarWinner.Peace);
                        }
                        if (loser.cities != null)
                        {
                            int lim = Math.Min(loser.cities.Count, 8);
                            for (int ci = 0; ci < lim; ci++)
                            {
                                City lc = loser.cities[ci];
                                if (lc == null || !lc.isAlive() || lc.army == null || !lc.army.isAlive() || lc.army.units == null) continue;
                                int maxAllowed = Math.Max(4, lc.getPopulationPeople() / 5);
                                if (lc.army.units.Count > maxAllowed)
                                {
                                    int toDemob = Math.Min(3, lc.army.units.Count - maxAllowed);
                                    for (int d = lc.army.units.Count - 1; d >= 0 && toDemob > 0; d--)
                                    {
                                        Actor wUnit = lc.army.units[d];
                                        if (wUnit != null && wUnit.isAlive() && !wUnit.isKing() && !wUnit.isCityLeader())
                                        {
                                            wUnit.setProfession(UnitProfession.Unit, true);
                                            wUnit.setArmy(null);
                                            toDemob--;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            // Persistence flushed uniformly by CK3InstitutionSystem.FlushToMapStats() on save (zero yearly serialization GC)

            // 3. Prune expired/invalid pending player ultimatum
            if (PendingPlayerUltimatum != null && World.world.kingdoms != null)
            {
                Kingdom s = World.world.kingdoms.get(PendingPlayerUltimatum.SenderId);
                Kingdom tgt = World.world.kingdoms.get(PendingPlayerUltimatum.TargetId);
                if (!_answeringUltimatum && !CurrentUltimatum(PendingPlayerUltimatum, s, tgt))
                {
                    PendingPlayerUltimatum = null;
                }
            }
        }

        private static void RefreshPaperHighlight()
        {
            if (PaperMapRenderer.Instance != null)
            {
                PaperMapRenderer.Instance.UpdateHighlightTexture();
            }
        }
    }
}
