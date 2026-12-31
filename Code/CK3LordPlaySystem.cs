using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    public enum LordLifestyle
    {
        Martial = 0,
        Diplomacy = 1,
        Stewardship = 2,
        Intrigue = 3,
        Learning = 4
    }

    public sealed class LordEventChoice
    {
        public string LabelZh;
        public string LabelEn;
        public string HintZh;
        public string HintEn;
        public Action<Kingdom, Actor> Apply;
    }

    public sealed class LordNarrativeEvent
    {
        public int EventId;
        public string TitleZh;
        public string TitleEn;
        public string BodyZh;
        public string BodyEn;
        public List<LordEventChoice> Choices = new List<LordEventChoice>(3);
    }

    public sealed class LordSuccessionCard
    {
        public string OldRulerName;
        public int ReignYears;
        public int OldKills;
        public string NewRulerName;
        public string RealmTitle;
        public string GovLabel;
    }

    public struct ArmyOrderState
    {
        public long ArmyId;
        internal long KingdomId, HomeCityId, TargetKingdomId;
        public int TargetX;
        public int TargetY;
        public long TargetCityId;
        public float IssuedTime;
    }

    public sealed class HelmInboxItem
    {
        public int Urgency;      // 0=红急 / 1=金缓 / 2=绿喜
        public string Title;
        public string Consequence;
        public Action Action;
    }

    public sealed class HelmGoalProgress
    {
        public string Id;
        public string TitleZh;
        public string DetailZh;
        public float Progress01; // 0..1
        public bool Completed;
    }

    /// <summary>
    /// Tier 4 (#111): CK3-Style Playable Lord Mode Engine (F5).
    /// - Play as any kingdom's ruler (or found a tribe from 0 in wilderness) with seamless dynamic succession handoff.
    /// - 5 Lifestyles, 6 real-world Decisions (Feast, Hunt, Grand Tour, Marriage/Heir, Muster Royal Guards, Royal Decree),
    ///   and 16 contextual Chinese/English CK3 narrative events with real mechanical consequences.
    /// - Direct 3D Army Command (Select own army -> Right-click map/enemy city to march & siege via CityBehCheckAttackZone hook)
    ///   and direct Diplomacy (Declare War, Make Peace, Form Alliance, Demand Tribute).
    /// </summary>
    public static class CK3LordPlaySystem
    {
        private static readonly string[] LifestyleZh = new string[] { "军事统帅", "外交纵横", "内政治理", "宫廷谋略", "博学修身" };
        private static readonly string[] LifestyleEn = new string[] { "Martial", "Diplomacy", "Stewardship", "Intrigue", "Learning" };

        private static bool _active;
        private static long _playerKingdomId = -1;
        private static long _playerActorId = -1;
        private static string _lastRulerName = string.Empty;
        private static int _lastRulerKills;
        private static int _reignStartYear;
        private static LordLifestyle _lifestyle = LordLifestyle.Martial;
        private static int _prestige = 120;
        private static int _stress = 12;
        private static bool _rulerLeadsArmy;

        // Decision cooldowns (stored by game year)
        private static int _cdFeastYear = -999;
        private static int _cdHuntYear = -999;
        private static int _cdTourYear = -999;
        private static int _cdHeirYear = -999;
        private static int _cdGuardYear = -999;
        private static int _cdDecreeYear = -999;

        // Narrative event cadence & modals
        private static int _lastTickYear = -1;
        private static int _nextEventYear = -1;
        private static int _lastEventId = -1;
        public static LordNarrativeEvent ActiveEvent { get; private set; }
        public static LordSuccessionCard ActiveSuccessionCard { get; private set; }

        // Direct 3D Army Command state
        private static long _selectedArmyId = -1;
        private static long _inspectedForeignKingdomId = -1;
        private static readonly Dictionary<long, ArmyOrderState> ArmyOrders = new Dictionary<long, ArmyOrderState>(16);
        private static readonly List<long> StaleOrderScratch = new List<long>(16);

        // Recent chronicle entries for UI
        private static readonly List<string> Chronicle = new List<string>(12);

        // T1 Helm Mode (掌舵中枢): Auto-Pause & Yearly Comparison Snapshot
        public static bool AutoPauseOnCriticalEvents = true;
        public static string LastYearReportZh { get; private set; }
        private static long _snapKingdomId = -1L;
        private static int _snapCities;
        private static int _snapPop;
        private static int _snapGold;
        private static int _snapMandate;
        private static int _snapVassals;

        public static bool IsActive { get { return _active; } }
        public static long PlayerKingdomId { get { return _playerKingdomId; } }
        public static long PlayerActorId { get { return _playerActorId; } }
        public static LordLifestyle Lifestyle { get { return _lifestyle; } }
        public static int Prestige { get { return _prestige; } }
        public static int Stress { get { return _stress; } }

        public static bool TrySpendPrestige(int amount)
        {
            if (amount <= 0) return true;
            if (_prestige < amount) return false;
            _prestige -= amount;
            SyncStatsToActor(GetPlayerRuler());
            return true;
        }

        public static void ApplyVassalActionDelta(int prestigeDelta, int stressDelta, string chronicleZh, string chronicleEn)
        {
            if (!_active) return;
            _prestige = Mathf.Clamp(_prestige + prestigeDelta, 0, 99999);
            _stress = Mathf.Clamp(_stress + stressDelta, 0, 100);
            SyncStatsToActor(GetPlayerRuler());
            if (!string.IsNullOrEmpty(chronicleZh) || !string.IsNullOrEmpty(chronicleEn))
            {
                AddChronicle(CK3InstitutionSystem.L(chronicleZh, chronicleEn));
            }
            SaveToMapStats();
        }
        public static bool RulerLeadsArmy { get { return _rulerLeadsArmy; } set { _rulerLeadsArmy = value; SaveToMapStats(); } }
        public static long SelectedArmyId { get { return _selectedArmyId; } }
        public static long InspectedForeignKingdomId { get { return _inspectedForeignKingdomId; } set { _inspectedForeignKingdomId = value; } }
        public static int ActiveOrderCount { get { return ArmyOrders.Count; } }
        public static List<string> RecentChronicle { get { return Chronicle; } }

        public static string LifestyleName(LordLifestyle ls)
        {
            int idx = Mathf.Clamp((int)ls, 0, LifestyleZh.Length - 1);
            return CK3InstitutionSystem.L(LifestyleZh[idx], LifestyleEn[idx]);
        }

        // =====================================================================
        // Lifecycle & Persistence
        // =====================================================================

        public static void OnWorldCleared()
        {
            _active = false;
            _playerKingdomId = -1;
            _playerActorId = -1;
            _selectedArmyId = -1;
            _inspectedForeignKingdomId = -1;
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            ArmyOrders.Clear();
            Chronicle.Clear();
            _lastTickYear = -1;
            _nextEventYear = -1;
            _cdFeastYear = _cdHuntYear = _cdTourYear = _cdHeirYear = _cdGuardYear = _cdDecreeYear = -999;
            LastYearReportZh = string.Empty;
            _snapKingdomId = -1L;
        }

        public static void OnWorldReady()
        {
            ArmyOrders.Clear();
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            _selectedArmyId = -1;
            _inspectedForeignKingdomId = -1;
            _lastTickYear = -1;
            TryLoadFromMapStats();
        }

        public static Kingdom GetPlayerKingdom()
        {
            if (!_active || _playerKingdomId <= 0 || World.world == null || World.world.kingdoms == null) return null;
            Kingdom k = World.world.kingdoms.get(_playerKingdomId);
            if (k == null || !k.isAlive() || k.isRekt() || !k.isCiv()) return null;
            return k;
        }

        public static Actor GetPlayerRuler()
        {
            Kingdom k = GetPlayerKingdom();
            if (k == null) return null;
            if (k.hasKing() && k.king != null && k.king.isAlive() && !k.king.isRekt())
            {
                return k.king;
            }
            if (_playerActorId > 0 && World.world.units != null)
            {
                Actor a = World.world.units.get(_playerActorId);
                if (a != null && a.isAlive() && !a.isRekt() && a.kingdom == k) return a;
            }
            return null;
        }

        public static void ToggleLordMode()
        {
            if (_active)
            {
                ExitLordMode();
            }
            else
            {
                Kingdom target = ResolveInitialKingdomTarget();
                if (target != null)
                {
                    AssumeControlOfKingdom(target);
                }
                else
                {
                    // Activate lord UI even in empty wilderness so player can click "Found Tribe from 0"!
                    EnterLordModeShell();
                    ShowToast(CK3InstitutionSystem.L("CK3 领主模式已开启：可点击「从 0 创立初民部落」开局！", "CK3 Lord Mode active: click 'Found Tribe' to start!"));
                }
            }
        }

        public static void ExitLordMode()
        {
            _active = false;
            _selectedArmyId = -1;
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            ArmyOrders.Clear();
            SaveToMapStats();
            ShowToast(CK3InstitutionSystem.L("已退出领主扮演模式，恢复自由观察", "Exited Lord Play Mode"));
        }

        private static void EnterLordModeShell()
        {
            // Keep WorldBox's 2D pixel units visible in Lord Mode (user preference: never auto-hide units!)
            _active = true;
        }

        public static void AssumeControlOfKingdom(Kingdom k)
        {
            if (k == null || !k.isAlive() || k.isRekt() || !k.isCiv()) return;

            EnterLordModeShell();
            _playerKingdomId = k.id;
            _selectedArmyId = -1;
            _inspectedForeignKingdomId = -1;
            ArmyOrders.Clear();
            ActiveEvent = null;
            ActiveSuccessionCard = null;

            int curYear = Date.getCurrentYear();
            _reignStartYear = curYear;
            _nextEventYear = curYear + 3;

            Actor ruler = k.hasKing() ? k.king : null;
            if (ruler != null && ruler.isAlive())
            {
                _playerActorId = ruler.id;
                _lastRulerName = ruler.getName();
                _lastRulerKills = ruler.data != null ? ruler.data.kills : 0;
                if (ruler.data != null)
                {
                    int savedP, savedS;
                    ruler.data.get("ck3_prestige", out savedP, 150);
                    ruler.data.get("ck3_stress", out savedS, 12);
                    _prestige = Mathf.Clamp(savedP, 0, 99999);
                    _stress = Mathf.Clamp(savedS, 0, 100);
                }
                else
                {
                    _prestige = 150;
                    _stress = 12;
                }
                // Ensure a playable Day-1 royal treasury so Feasts/Hunts/Guards are immediately usable
                if (ruler.money < 120)
                {
                    ruler.addLoot(120 - ruler.money);
                }
            }
            else
            {
                _playerActorId = -1;
                _lastRulerName = k.name;
                _lastRulerKills = 0;
                _prestige = 150;
                _stress = 12;
            }

            // Pick initial lifestyle based on realm government
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null)
            {
                if (info.Gov == CK3InstitutionSystem.GovCelestial || info.Gov == CK3InstitutionSystem.GovAdministrative)
                    _lifestyle = LordLifestyle.Stewardship;
                else if (info.Gov == CK3InstitutionSystem.GovRepublic)
                    _lifestyle = LordLifestyle.Diplomacy;
                else
                    _lifestyle = LordLifestyle.Martial;
            }

            AddChronicle(CK3InstitutionSystem.L(
                "元年登基：亲政执掌 " + k.name + "。",
                "Assumed direct rule over " + k.name + "."));
            CaptureYearlySnapshot(k);
            LastYearReportZh = string.Empty;
            SaveToMapStats();

            if (k.capital != null && !k.capital.isRekt() && World.world != null && World.world.move_camera != null)
            {
                World.world.move_camera.focusOn(k.capital.city_center);
            }
            ShowToast(CK3InstitutionSystem.L("领主掌舵模式：正在扮演 " + k.name,
                "Lord Mode: Ruling " + k.name));
        }

        /// <summary>Spawns a brand-new 1-city starting tribe in an empty wilderness map and assumes control!</summary>
        public static bool FoundTribeFromZero()
        {
            if (World.world == null || World.world.tiles_list == null || MapBox.width <= 0) return false;
            int w = MapBox.width;
            int h = MapBox.height;

            // Prefer near camera center if walkable land; otherwise spiral out from map center
            int cx = w / 2;
            int cy = h / 2;
            if (World.world.camera != null)
            {
                Vector3 cpos = World.world.camera.transform.position;
                if (cpos.x > 8f && cpos.x < w - 8f && cpos.y > 8f && cpos.y < h - 8f)
                {
                    cx = Mathf.RoundToInt(cpos.x);
                    cy = Mathf.RoundToInt(cpos.y);
                }
            }

            WorldTile spot = FindWalkableUnclaimedTile(cx, cy, Mathf.Max(w, h) / 2);
            if (spot == null)
            {
                ShowToast(CK3InstitutionSystem.L("未找到适合建城的空旷陆地！", "No free land tile found!"));
                return false;
            }

            Actor founder = World.world.units.spawnNewUnit("human", spot, false, false, 6f, null, false, true);
            if (founder == null) return false;
            Kingdom k = World.world.kingdoms.makeNewCivKingdom(founder, null, true);
            if (k == null) return false;
            City city = World.world.cities.buildFirstCivilizationCity(founder);
            if (city == null) return false;
            k.setCapital(city);

            for (int i = 0; i < 10; i++)
            {
                Actor u = World.world.units.spawnNewUnit("human", spot, false, false, 6f, null, false, true);
                if (u != null)
                {
                    u.setKingdom(k);
                    u.joinCity(city);
                }
            }
            World.world.buildings.addBuilding("hall_human_0", spot, false, false, BuildPlacingType.New);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            AssumeControlOfKingdom(k);
            return true;
        }

        public static void SetLifestyle(LordLifestyle ls)
        {
            if (_lifestyle == ls) return;
            _lifestyle = ls;
            SaveToMapStats();
            ShowToast(CK3InstitutionSystem.L("已切换生活方式：", "Lifestyle changed: ") + LifestyleName(ls));
        }

        public static void DismissSuccessionCard()
        {
            ActiveSuccessionCard = null;
        }

        public static void ResolveEventChoice(int choiceIndex)
        {
            LordNarrativeEvent ev = ActiveEvent;
            if (ev == null) return;
            ActiveEvent = null;
            if (choiceIndex < 0 || choiceIndex >= ev.Choices.Count) return;

            Kingdom k = GetPlayerKingdom();
            Actor ruler = GetPlayerRuler();
            if (k == null) return;

            try
            {
                if (ev.Choices[choiceIndex].Apply != null)
                {
                    ev.Choices[choiceIndex].Apply(k, ruler);
                }
                SyncStatsToActor(ruler);
                SaveToMapStats();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Event choice error: " + ex.Message);
            }
        }

        // =====================================================================
        // Slow Tick: Succession Watch, Yearly Lifestyle/Economy, Narrative Events, Order Tracking
        // =====================================================================

        public static void Tick()
        {
            if (!_active || SmoothLoader.isLoading() || World.world == null) return;

            Kingdom k = GetPlayerKingdom();
            if (k == null)
            {
                // Player kingdom was annexed or vanished -> keep shell alive so user can pick another realm
                return;
            }

            // 1. Dynamic Succession Handoff Check
            Actor curKing = k.hasKing() ? k.king : null;
            if (curKing != null && curKing.isAlive() && !curKing.isRekt())
            {
                if (_playerActorId > 0 && curKing.id != _playerActorId)
                {
                    int years = Mathf.Max(1, Date.getCurrentYear() - _reignStartYear);
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    ActiveSuccessionCard = new LordSuccessionCard
                    {
                        OldRulerName = string.IsNullOrEmpty(_lastRulerName) ? CK3InstitutionSystem.L("先君", "Predecessor") : _lastRulerName,
                        ReignYears = years,
                        OldKills = _lastRulerKills,
                        NewRulerName = curKing.getName(),
                        RealmTitle = info != null ? CK3InstitutionSystem.ComposeTitle(k.name, info.Tier) : k.name,
                        GovLabel = info != null ? CK3InstitutionSystem.GovLabel(info.Gov) : string.Empty
                    };
                    _playerActorId = curKing.id;
                    _lastRulerName = curKing.getName();
                    _lastRulerKills = curKing.data != null ? curKing.data.kills : 0;
                    _reignStartYear = Date.getCurrentYear();
                    _stress = Mathf.Clamp(_stress - 15, 0, 100);
                    _prestige = Mathf.Max(80, _prestige / 2);
                    SyncStatsToActor(curKing);
                    SaveToMapStats();
                    AddChronicle(CK3InstitutionSystem.L(
                        "先君驾崩，新君 " + curKing.getName() + " 继位。",
                        "Succession: " + curKing.getName() + " ascended the throne."));
                    TriggerCriticalAutoPause(CK3InstitutionSystem.L(
                        "先君驾崩，新君 " + curKing.getName() + " 继位！",
                        "Succession: " + curKing.getName() + " ascended!"));
                }
                else
                {
                    _playerActorId = curKing.id;
                    _lastRulerName = curKing.getName();
                    _lastRulerKills = curKing.data != null ? curKing.data.kills : 0;
                }
            }

            // 2. Maintain/Prune Army March Orders
            UpdateActiveArmyOrders(k);

            // 3. Yearly Lifestyle Progression & Narrative Events
            int year = Date.getCurrentYear();
            if (_lastTickYear < 0) _lastTickYear = year;
            if (year > _lastTickYear)
            {
                _lastTickYear = year;
                OnNewGameYear(k, curKing, year);
            }
        }

        private static void OnNewGameYear(Kingdom k, Actor ruler, int year)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int tier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;

            // Yearly Prestige income based on realm tier & lifestyle
            int gainPrestige = 12 + tier * 8 + (_lifestyle == LordLifestyle.Diplomacy ? 14 : 0);
            _prestige = Mathf.Clamp(_prestige + gainPrestige, 0, 99999);

            // Yearly Stewardship gold bonus to ruler / capital
            if (ruler != null && ruler.isAlive())
            {
                int yearlyGold = 18 + tier * 10 + (_lifestyle == LordLifestyle.Stewardship ? 25 : 0);
                ruler.addLoot(yearlyGold);

                // Lifestyle passive stress / health / mandate effects
                if (_lifestyle == LordLifestyle.Learning) _stress = Mathf.Clamp(_stress - 4, 0, 100);
                else if (k.hasEnemies()) _stress = Mathf.Clamp(_stress + 5, 0, 100);
                else _stress = Mathf.Clamp(_stress + 1, 0, 100);

                if (_lifestyle == LordLifestyle.Martial && ruler.getHealth() < ruler.getMaxHealth())
                {
                    ruler.setHealth(Mathf.Min(ruler.getMaxHealth(), ruler.getHealth() + 25));
                }
                SyncStatsToActor(ruler);
            }

            if (info != null && _lifestyle == LordLifestyle.Diplomacy)
            {
                AdjustRealmMandate(k, 2);
            }

            // Narrative Event Trigger (every 3..6 years when no modal is open)
            if (_nextEventYear < 0) _nextEventYear = year + 3;
            if (year >= _nextEventYear && ActiveEvent == null && ActiveSuccessionCard == null)
            {
                _nextEventYear = year + UnityEngine.Random.Range(3, 7);
                TriggerContextualEvent(k, ruler);
            }

            // Build yearly comparison brief (年初 vs 年末)
            UpdateYearlyComparisonReport(k, year);

            SaveToMapStats();
        }

        // =====================================================================
        // T1 Helm Mode Hub (扮演「掌舵」中枢：自动暂停 / 待决收件箱 / 4 大目标 / 数值拆解 / 年报)
        // =====================================================================

        public static void TriggerCriticalAutoPause(string reasonZh)
        {
            if (AutoPauseOnCriticalEvents && !Config.paused)
            {
                Config.paused = true;
            }
            if (!string.IsNullOrEmpty(reasonZh))
            {
                string prefix = AutoPauseOnCriticalEvents ? "⏸ 自动暂停 · " : "⚠ 紧急政情 · ";
                ShowToast(prefix + reasonZh);
            }
        }

        private static void CaptureYearlySnapshot(Kingdom k)
        {
            if (k == null || !k.isAlive())
            {
                _snapKingdomId = -1L;
                return;
            }
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            _snapKingdomId = k.id;
            _snapCities = k.countCities();
            _snapPop = k.getPopulationTotal();
            _snapGold = ruler != null ? ruler.money : 0;
            _snapMandate = info != null ? info.Mandate : 65;
            _snapVassals = CK3TributarySystem.CountTributaries(k);
        }

        private static void UpdateYearlyComparisonReport(Kingdom k, int year)
        {
            if (k == null || !k.isAlive()) return;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            Actor ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            int curCities = k.countCities();
            int curPop = k.getPopulationTotal();
            int curGold = ruler != null ? ruler.money : 0;
            int curMandate = info != null ? info.Mandate : 65;
            int curVassals = CK3TributarySystem.CountTributaries(k);

            if (_snapKingdomId != k.id)
            {
                CaptureYearlySnapshot(k);
                return;
            }

            int dC = curCities - _snapCities;
            int dP = curPop - _snapPop;
            int dG = curGold - _snapGold;
            int dM = curMandate - _snapMandate;
            int dV = curVassals - _snapVassals;

            LastYearReportZh = string.Format(
                CK3InstitutionSystem.L(
                    "{0} 年年终简报：城邑 {1}({2:+#;-#;0}) · 人口 {3}({4:+#;-#;0}) · 私库 {5}({6:+#;-#;0}) · 天命 {7}({8:+#;-#;0}) · 封臣 {9}({10:+#;-#;0})",
                    "Year {0} Report: Cities {1}({2:+#;-#;0}) · Pop {3}({4:+#;-#;0}) · Gold {5}({6:+#;-#;0}) · Mandate {7}({8:+#;-#;0}) · Vassals {9}({10:+#;-#;0})"),
                year, curCities, dC, curPop, dP, curGold, dG, curMandate, dM, curVassals, dV);

            _snapCities = curCities;
            _snapPop = curPop;
            _snapGold = curGold;
            _snapMandate = curMandate;
            _snapVassals = curVassals;
        }

        public static List<HelmInboxItem> GetPendingHelmItems()
        {
            Kingdom k = GetPlayerKingdom();
            if (k == null && SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive() && SelectedMetas.selected_kingdom.isCiv())
            {
                k = SelectedMetas.selected_kingdom;
            }
            return GetPendingHelmItems(k);
        }

        public static List<HelmInboxItem> GetPendingHelmItems(Kingdom k)
        {
            List<HelmInboxItem> items = new List<HelmInboxItem>(8);
            if (k == null || !k.isAlive() || !k.isCiv()) return items;

            // 1. [0 红急] 敌国战书待裁决
            WarUltimatum ult = CK3WarSystem.PendingPlayerUltimatum;
            if (ult != null && ult.TargetId == k.id)
            {
                Kingdom sender = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(ult.SenderId) : null;
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("战书：{0} 要求{1}", "Ultimatum: {0} demands {1}"), ult.SenderName, ult.DemandSummaryZh),
                    Consequence = CK3InstitutionSystem.L("拒则立刻爆发战争，允则让步换取 10 年和平", "Reject -> War immediately; Accept -> Concede for 10y truce"),
                    Action = delegate
                    {
                        if (sender != null && sender.isAlive()) CK3DiplomacyNativeWindow.Open(k, sender);
                        else CK3DiplomacyNativeWindow.OpenForKingdomWindow(k);
                    }
                });
            }

            // 1b. [0 红急] 封建派系最后通牒
            PendingFactionUltimatum fUlt = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (fUlt != null && fUlt.LiegeId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("派系通牒：{0}（军力比 {1:P0}）", "Faction Ultimatum: {0} ({1:P0})"), fUlt.FactionName, fUlt.PowerRatio),
                    Consequence = fUlt.DemandSummaryZh,
                    Action = delegate { CK3GovernanceNativeWindow.Open(k); }
                });
            }

            // 1c. [0 红急] 天下大乱
            int chaosBoiling, chaosTotal;
            if (CK3UprisingEventSystem.IsRealmInGrandChaos(k, out chaosBoiling, out chaosTotal))
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("天下大乱：{0}/{1} 城动荡沸腾", "Grand Chaos: {0}/{1} cities boiling"), chaosBoiling, chaosTotal),
                    Consequence = CK3InstitutionSystem.L("每年天命 -4 且各地起义频发，请速调治安律法或颁行赈灾", "-4 Mandate/yr & revolts; raise policing law or issue Tax Relief"),
                    Action = delegate { CK3InternalAffairsNativeWindow.Open(k); }
                });
            }

            // 1d. [0 红急] 挟天子以令诸侯抉择
            EmperorHostageChoice hChoice = CK3CourtDramaSystem.PendingPlayerHostageChoice;
            if (hChoice != null && hChoice.HolderKingdomId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("挟天子抉择：奉迎 {0} 天子「{1}」", "Hostage Emperor: Seize {0}'s {1}"), hChoice.PuppetKingdomName, hChoice.PuppetEmperorName),
                    Consequence = CK3InstitutionSystem.L("奉迎可立得天命 +18 与傀儡朝贡，弃则照常灭国", "Accept -> +18 Mandate & puppet liege; Decline -> continue war"),
                    Action = delegate { CK3InternalAffairsNativeWindow.Open(k); }
                });
            }

            // 1e. [0 红急] 权臣朝局危机
            CourtCrisisEvent cCrisis = CK3CourtDramaSystem.PendingPlayerCourtCrisis;
            if (cCrisis != null && cCrisis.KingdomId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("朝局危机：权臣「{0}」图谋政变", "Court Crisis: {0} Plotting Coup"), cCrisis.PlotterName),
                    Consequence = CK3InstitutionSystem.L("须决断封赏拉拢、削夺兵权或先下手处决", "Decide: Bribe, Strip Command, or Execute"),
                    Action = delegate { CK3InternalAffairsNativeWindow.Open(k); }
                });
            }

            // 1f. [0 红急] 国际外交危机
            DiplomaticCrisisEvent crisis = CK3GrandStrategyExtras.ActiveCrisis;
            if (crisis != null)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("外交危机：{0} vs {1}（{2}%）", "Crisis: {0} vs {1} ({2}%)"),
                        crisis.AggressorName, crisis.DefenderName, crisis.Escalation),
                    Consequence = string.Format(CK3InstitutionSystem.L("围绕「{0}」列强站队，第 {1} 年将爆发全面大战或折中", "Flashpoint {0}; resolves Year {1}"),
                        crisis.FlashpointCityName, crisis.DeadlineYear),
                    Action = delegate { CK3GrandStrategyNativeWindow.Open(k, 0); }
                });
            }

            // 2. [0 红急] 待决起义事件
            CK3UprisingEventData up = CK3UprisingEventSystem.PendingEvent;
            if (up != null &&
                (up.KingdomId == k.id ||
                 (World.world != null && World.world.kingdoms != null &&
                  CK3TributarySystem.IsInRealmOf(World.world.kingdoms.get(up.KingdomId), k))))
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("起义急报：{0}（动荡 {1}）", "Uprising: {0} (Unrest {1})"), up.CityName, up.UnrestScore),
                    Consequence = CK3InstitutionSystem.L("不及时处置将爆发敌对起义军割据", "Unchecked unrest erupts into hostile rebel war"),
                    Action = delegate { CK3UprisingEventSystem.OpenEventWindow(); }
                });
            }

            // 3. [0/2] 可强制胜利或危急的战争
            foreach (War w in k.getWars())
            {
                if (w == null || !w.isAlive() || w.hasEnded() || w.isTotalWar()) continue;
                bool isMainAtk = w.main_attacker == k;
                bool isMainDef = w.main_defender == k;
                if (!isMainAtk && !isMainDef) continue;
                CK3WarScoreBreakdown ws = CK3WarSystem.ComputeWarscore(w);
                int myScore = isMainAtk ? ws.Total : -ws.Total;
                Kingdom foe = isMainAtk ? w.main_defender : w.main_attacker;
                if (foe == null || !foe.isAlive()) continue;

                if (myScore >= 55)
                {
                    Kingdom foeCap = foe;
                    items.Add(new HelmInboxItem
                    {
                        Urgency = 2,
                        Title = string.Format(CK3InstitutionSystem.L("可强制胜和：对 {0} 战分 +{1}%", "Enforce Victory vs {0} (+{1}%)"), foe.name, myScore),
                        Consequence = CK3InstitutionSystem.L("可签订和约割城、裁军 10 年或索取赔款", "Sign treaty for cities, 10y disarm, or reparations"),
                        Action = delegate { CK3DiplomacyNativeWindow.Open(k, foeCap); }
                    });
                }
                else if (myScore <= -55)
                {
                    Kingdom foeCap = foe;
                    items.Add(new HelmInboxItem
                    {
                        Urgency = 0,
                        Title = string.Format(CK3InstitutionSystem.L("战局危急：对 {0} 战分 {1}%", "War Critical vs {0} ({1}%)"), foe.name, myScore),
                        Consequence = CK3InstitutionSystem.L("战分达 -100% 将被迫城下之盟", "At -100% warscore, enemy enforces harsh terms"),
                        Action = delegate { CK3DiplomacyNativeWindow.Open(k, foeCap); }
                    });
                }
            }

            // 4. [1 金缓] 超额直辖城邑
            int cities = k.countCities();
            int cap = k.getMaxCities();
            if (cities > cap)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = string.Format(CK3InstitutionSystem.L("直辖超额：{0}/{1} 城", "Over Domain Cap: {0}/{1}"), cities, cap),
                    Consequence = CK3InstitutionSystem.L("每超 1 城压低忠诚与天命，建议分封附庸或提升王权", "Lowers loyalty & mandate; grant vassal or raise authority"),
                    Action = delegate { CK3InternalAffairsNativeWindow.Open(k); }
                });
            }

            // 5. [1 金缓] 空闲朝廷诏令槽
            int activeDecrees = CK3DecreeSystem.GetActiveDecrees(k).Count;
            if (activeDecrees < CK3DecreeSystem.MaxDecrees)
            {
                int freeSlots = CK3DecreeSystem.MaxDecrees - activeDecrees;
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = string.Format(CK3InstitutionSystem.L("空闲诏令槽：{0}/{1} 可颁行", "Free Decree Slots: {0}/{1}"), freeSlots, CK3DecreeSystem.MaxDecrees),
                    Consequence = CK3InstitutionSystem.L("可颁布徙民/兴学/赈灾/整军/通婚等 5 年国策", "Issue 5-year decrees for growth, mandate, or integration"),
                    Action = delegate { CK3InternalAffairsNativeWindow.Open(k); }
                });
            }

            // 5b. [1 金缓] 天牢待处置俘虏
            List<CaptiveRecord> capList = CK3CourtDramaSystem.GetCaptivesOf(k);
            if (capList != null && capList.Count > 0)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = string.Format(CK3InstitutionSystem.L("天牢俘虏：{0} 人待处置", "Royal Dungeon: {0} Captives"), capList.Count),
                    Consequence = CK3InstitutionSystem.L("可勒索赎金、招降效力、明正典刑或仁德释还", "Ransom, Recruit, Execute, or Release captives"),
                    Action = delegate { CK3DiplomacyNativeWindow.OpenForKingdomWindow(k); }
                });
            }

            // 6b. [1/2] 丝路商道中断告警或世界奇观实控提示
            List<SilkRoadNode> silkNodes = CK3GrandStrategyExtras.GetSilkRoadNodes();
            int disruptedMine = 0;
            int healthyMine = 0;
            for (int i = 0; i < silkNodes.Count; i++)
            {
                if (silkNodes[i] != null && silkNodes[i].ControllerKingdomId == k.id)
                {
                    if (silkNodes[i].Disrupted) disruptedMine++;
                    else healthyMine++;
                }
            }
            if (disruptedMine > 0)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = string.Format(CK3InstitutionSystem.L("丝路中断：本国 {0} 处重镇商道受阻", "Silk Road Disrupted: {0} Hubs"), disruptedMine),
                    Consequence = CK3InstitutionSystem.L("战乱导致商道繁荣下滑，可兴修驿站护商恢复收益", "War hurts trade; invest -25g to restore prosperity"),
                    Action = delegate { CK3GrandStrategyNativeWindow.Open(k, 3); }
                });
            }
            else if (healthyMine > 0 || CK3GrandStrategyExtras.GetWonderCityCapBonus(k) > 0)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 2,
                    Title = string.Format(CK3InstitutionSystem.L("丝路奇观：掌控 {0} 处丝路重镇", "Silk Road & Wonders: {0} Hubs"), healthyMine),
                    Consequence = CK3InstitutionSystem.L("查看天下大势·世界奇观实效与丝路岁入", "Inspect World Wonders & Silk Road trade income"),
                    Action = delegate { CK3GrandStrategyNativeWindow.Open(k, 2); }
                });
            }

            // 6. [2 绿喜] 可创立 / 可篡夺新头衔
            List<TitleListItem> availTitles = CK3InstitutionSystem.GetCreatableOrUsurpableTitlesForKingdom(k);
            if (availTitles != null && availTitles.Count > 0)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 2,
                    Title = string.Format(CK3InstitutionSystem.L("可创立/篡夺头衔：{0} 项", "Creatable/Usurpable Titles: {0}"), availTitles.Count),
                    Consequence = CK3InstitutionSystem.L("创立头衔可获大量天命、威望与法理宣称", "Grants Mandate, Prestige, and De Jure claims"),
                    Action = delegate { CK3TitleManagerNativeWindow.Open(k); }
                });
            }

            items.Sort(delegate (HelmInboxItem a, HelmInboxItem b) { return a.Urgency.CompareTo(b.Urgency); });
            return items;
        }

        /// <summary>Evaluates the 4 grand endgame goals for Helm Mode.</summary>
        public static List<HelmGoalProgress> EvaluateHelmGoals(Kingdom k)
        {
            List<HelmGoalProgress> goals = new List<HelmGoalProgress>(4);
            if (k == null || !k.isAlive()) return goals;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);

            // Goal 1: 法理帝国统一 >= 80%
            int deJurePct = ComputeCoreDeJureControlPct(k, info);
            goals.Add(new HelmGoalProgress
            {
                Id = "unify_empire",
                TitleZh = CK3InstitutionSystem.L("法理帝国统一（≥80%）", "De Jure Empire Unity (>=80%)"),
                DetailZh = string.Format("{0}% / 80%", deJurePct),
                Progress01 = Mathf.Clamp01(deJurePct / 80f),
                Completed = deJurePct >= 80
            });

            // Goal 2: 天命盛世 >= 90
            int mandate = info != null ? info.Mandate : 65;
            goals.Add(new HelmGoalProgress
            {
                Id = "mandate_90",
                TitleZh = CK3InstitutionSystem.L("天命盛世（≥90）", "Golden Mandate (>=90)"),
                DetailZh = string.Format("{0} / 90", mandate),
                Progress01 = Mathf.Clamp01(mandate / 90f),
                Completed = mandate >= 90
            });

            // Goal 3: 天下第一强国
            int rank, totalRealms;
            ComputeWorldPowerRank(k, out rank, out totalRealms);
            bool isFirst = (rank == 1 && totalRealms > 0);
            float rankProg = totalRealms <= 1 ? 1f : Mathf.Clamp01(1f - (float)(rank - 1) / Math.Max(1, totalRealms - 1));
            goals.Add(new HelmGoalProgress
            {
                Id = "great_power_1",
                TitleZh = CK3InstitutionSystem.L("天下第一强国", "World #1 Great Power"),
                DetailZh = string.Format(CK3InstitutionSystem.L("当前第 {0} / {1} 名", "Rank #{0} / {1}"), rank, Math.Max(1, totalRealms)),
                Progress01 = isFirst ? 1f : rankProg,
                Completed = isFirst
            });

            // Goal 4: 国祚三百载
            int age = Math.Max(0, k.getAge());
            goals.Add(new HelmGoalProgress
            {
                Id = "dynasty_300y",
                TitleZh = CK3InstitutionSystem.L("国祚三百载", "300-Year Dynasty"),
                DetailZh = string.Format(CK3InstitutionSystem.L("{0} / 300 年", "{0} / 300 yrs"), age),
                Progress01 = Mathf.Clamp01(age / 300f),
                Completed = age >= 300
            });

            return goals;
        }

        private static int ComputeCoreDeJureControlPct(Kingdom k, KingdomInstitution info)
        {
            if (k == null || World.world == null || World.world.cities == null || World.world.cities.list == null) return 0;
            int targetEmp = -1;
            int targetKing = info != null ? info.CoreKingdom : -1;
            if (targetKing >= 0)
            {
                DeJureTitle dk = CK3InstitutionSystem.GetDeJureKingdom(targetKing);
                if (dk != null && dk.Parent >= 0) targetEmp = dk.Parent;
            }
            if (targetEmp < 0 && targetKing < 0)
            {
                // Fallback: share of total world cities held by realm + vassals
                int totalW = 0, heldW = 0;
                List<City> allC = World.world.cities.list;
                for (int i = 0; i < allC.Count; i++)
                {
                    City c = allC[i];
                    if (c == null || !c.isAlive() || c.kingdom == null || !c.kingdom.isCiv()) continue;
                    totalW++;
                    if (c.kingdom == k || CK3TributarySystem.IsInRealmOf(c.kingdom, k)) heldW++;
                }
                return totalW > 0 ? Mathf.RoundToInt(heldW * 100f / totalW) : 0;
            }

            int total = 0, owned = 0;
            List<City> list = World.world.cities.list;
            for (int i = 0; i < list.Count; i++)
            {
                City c = list[i];
                if (c == null || !c.isAlive()) continue;
                int di, ki, ei;
                CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei);
                bool inScope = (targetEmp >= 0) ? (ei == targetEmp) : (ki == targetKing);
                if (!inScope) continue;
                total++;
                if (c.kingdom == k || (c.kingdom != null && CK3TributarySystem.IsInRealmOf(c.kingdom, k)))
                    owned++;
            }
            return total > 0 ? Mathf.RoundToInt(owned * 100f / total) : 0;
        }

        private static void ComputeWorldPowerRank(Kingdom k, out int rank, out int totalRealms)
        {
            rank = 1;
            totalRealms = 0;
            if (k == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            int myScore = CalcKingdomPowerScore(k);
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom other = list[i];
                if (other == null || !other.isAlive() || other.isRekt() || !other.isCiv() || other.wild) continue;
                totalRealms++;
                if (other != k && CalcKingdomPowerScore(other) > myScore)
                    rank++;
            }
        }

        private static int CalcKingdomPowerScore(Kingdom k)
        {
            if (k == null || !k.isAlive()) return 0;
            return k.getPopulationTotal()
                 + k.countTotalWarriors() * 4
                 + k.countCities() * 35
                 + CK3TributarySystem.CountTributaries(k) * 25;
        }

        /// <summary>Returns red/green yearly Mandate breakdown for clickable top-bar popover.</summary>
        public static List<OpinionModifier> GetMandateBreakdown(Kingdom k)
        {
            List<OpinionModifier> list = new List<OpinionModifier>(8);
            if (k == null || !k.isAlive()) return list;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);

            if (k.hasKing() && k.king != null && k.king.isAlive())
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("君主在位亲政", "Living Monarch"), 1));
            else
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("无君摄政动荡", "Regency / No King"), -3));

            if (k.hasEnemies())
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("战火消耗国运", "At War"), -2));
            else
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("四海升平无战事", "At Peace"), 1));

            if (info != null)
            {
                if (CK3InstitutionSystem.IsFeudalLikeGov(info.Gov) && info.DomainCount > CK3InstitutionSystem.GetDomainLimit(info))
                    list.Add(new OpinionModifier(CK3InstitutionSystem.L("直辖领地超额", "Over Domain Limit"), -2));
                if (info.Cities >= 4 && info.HeldDuchies > 0)
                    list.Add(new OpinionModifier(CK3InstitutionSystem.L("法理公国拱卫", "De Jure Duchies Held"), 1));
            }

            int decBonus = CK3DecreeSystem.GetYearlyMandateBonus(k);
            if (decBonus != 0)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("朝廷诏令（兴学/赈灾）", "Active Royal Decrees"), decBonus));

            int polLaw = CK3UprisingEventSystem.GetPolicingLaw(k);
            if (polLaw == CK3UprisingEventSystem.PolicingAutonomous)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("治安律法：乡里自治", "Policing: Local Autonomy"), 1));
            else if (polLaw == CK3UprisingEventSystem.PolicingBaojia)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("治安律法：保甲连坐", "Policing: Baojia Watch"), -2));

            int chB, chT;
            if (CK3UprisingEventSystem.IsRealmInGrandChaos(k, out chB, out chT))
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("天下大乱动荡失序", "Grand Chaos Unrest"), -4));

            if (_active && k == GetPlayerKingdom() && _lifestyle == LordLifestyle.Diplomacy)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("外交生活方式", "Diplomacy Lifestyle"), 2));

            return list;
        }

        /// <summary>Returns red/green City Cap breakdown mirroring Kingdom.getMaxCities() + CK3InstitutionSystem.GetCK3CityCapBonus.</summary>
        public static List<OpinionModifier> GetCityCapBreakdown(Kingdom k)
        {
            List<OpinionModifier> list = new List<OpinionModifier>(8);
            if (k == null || !k.isAlive()) return list;

            int totalCap = k.getMaxCities();
            int ck3Bonus = CK3InstitutionSystem.GetCK3CityCapBonus(k);
            int vanillaBase = Math.Max(1, totalCap - ck3Bonus);
            list.Add(new OpinionModifier(CK3InstitutionSystem.L("原版基础与君主管治", "Base & Ruler Stewardship"), vanillaBase));

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null)
            {
                if (info.CrownAuth > 0)
                    list.Add(new OpinionModifier(string.Format(CK3InstitutionSystem.L("王权等级 Lv.{0}", "Crown Authority Lv.{0}"), info.CrownAuth), info.CrownAuth));

                if (CK3InstitutionSystem.IsBureaucraticGov(info.Gov))
                    list.Add(new OpinionModifier(CK3InstitutionSystem.L("官僚/天朝政体加成", "Bureaucratic / Celestial Gov"), 2));
                else if (info.Gov == CK3InstitutionSystem.GovTribal || info.Gov == CK3InstitutionSystem.GovNomad)
                    list.Add(new OpinionModifier(CK3InstitutionSystem.L("部落/游牧政体限制", "Tribal / Nomad Gov"), -1));

                int tierBonus = 0;
                if (info.Tier >= CK3InstitutionSystem.TierKingdom) tierBonus += 1;
                if (info.Tier >= CK3InstitutionSystem.TierEmpire) tierBonus += 1;
                if (info.Tier >= CK3InstitutionSystem.TierHegemony) tierBonus += 2;
                if (tierBonus > 0)
                    list.Add(new OpinionModifier(CK3InstitutionSystem.L("头衔阶位加成（" + CK3InstitutionSystem.TierLabel(info.Tier) + "）", "Title Tier (" + CK3InstitutionSystem.TierLabel(info.Tier) + ")"), tierBonus));
            }

            if (CK3TributarySystem.HasCouncilSeat(k))
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("御前会议席位", "Council Seat Privilege"), 1));

            int wonderCap = CK3GrandStrategyExtras.GetWonderCityCapBonus(k);
            if (wonderCap > 0)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("世界奇观加成", "World Wonder Bonus"), wonderCap));

            return list;
        }

        /// <summary>Returns red/green yearly Royal Treasury breakdown for clickable top-bar popover.</summary>
        public static List<OpinionModifier> GetTreasuryBreakdown(Kingdom k)
        {
            List<OpinionModifier> list = new List<OpinionModifier>(8);
            if (k == null || !k.isAlive()) return list;

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int tier = info != null ? Math.Max(0, info.Tier) : CK3InstitutionSystem.TierKingdom;
            int baseIncome = 18 + tier * 10;
            list.Add(new OpinionModifier(CK3InstitutionSystem.L("王室岁俸与直辖赋税", "Crown Tax & Domain Income"), baseIncome));

            if (_active && k == GetPlayerKingdom() && _lifestyle == LordLifestyle.Stewardship)
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("内政治理生活方式", "Stewardship Lifestyle"), 25));

            // Estimated vassal tribute income
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);
            if (vassals != null && vassals.Count > 0)
            {
                int tribIn = 0;
                for (int i = 0; i < vassals.Count; i++)
                {
                    Kingdom v = vassals[i];
                    if (v == null || !v.isAlive()) continue;
                    float rate = CK3TributarySystem.GetObligationRate(v);
                    tribIn += Math.Max(2, Mathf.RoundToInt((v.countCities() * 12 + 10) * rate));
                }
                if (tribIn > 0)
                    list.Add(new OpinionModifier(string.Format(CK3InstitutionSystem.L("附庸岁贡（{0} 国）", "Vassal Tribute ({0})"), vassals.Count), tribIn));
            }

            // Tribute paid to liege
            Kingdom liege = CK3TributarySystem.GetHegemon(k);
            if (liege != null && liege.isAlive())
            {
                float rate = CK3TributarySystem.GetObligationRate(k);
                int tribOut = Math.Max(2, Mathf.RoundToInt((k.countCities() * 12 + 10) * rate));
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("向宗主 " + liege.name + " 纳贡", "Tribute to " + liege.name), -tribOut));
            }

            // Post-war reparations net
            int repNet = CK3WarSystem.GetYearlyReparationsNet(k);
            if (repNet != 0)
                list.Add(new OpinionModifier(
                    repNet > 0 ? CK3InstitutionSystem.L("战后赔款收入", "War Reparations Received") : CK3InstitutionSystem.L("战后赔款支出", "War Reparations Paid"),
                    repNet));

            // Annual tribute pact net (澶渊岁币)
            int annTribNet = CK3TributarySystem.GetYearlyTributeNet(k);
            if (annTribNet != 0)
                list.Add(new OpinionModifier(
                    annTribNet > 0 ? CK3InstitutionSystem.L("澶渊岁币收入", "Annual Tribute Received") : CK3InstitutionSystem.L("澶渊岁币支出", "Annual Tribute Paid"),
                    annTribNet));

            // Tax relief decree upkeep
            if (CK3DecreeSystem.HasDecree(k, CK3DecreeSystem.DecreeTaxRelief))
                list.Add(new OpinionModifier(CK3InstitutionSystem.L("减税赈灾诏令开销", "Tax Relief Decree Upkeep"), -8));

            return list;
        }

        // =====================================================================
        // 6 Actionable CK3 Life Decisions (Real World Effects + Cooldowns)
        // =====================================================================

        public static int GetDecisionCooldownLeft(int decisionId)
        {
            int y = Date.getCurrentYear();
            switch (decisionId)
            {
                case 0: return Mathf.Max(0, _cdFeastYear + 3 - y);
                case 1: return Mathf.Max(0, _cdHuntYear + 3 - y);
                case 2: return Mathf.Max(0, _cdTourYear + 5 - y);
                case 3: return Mathf.Max(0, _cdHeirYear + 4 - y);
                case 4: return Mathf.Max(0, _cdGuardYear + 2 - y);
                case 5: return Mathf.Max(0, _cdDecreeYear + 6 - y);
                default: return 0;
            }
        }

        public static bool ExecuteDecision(int decisionId)
        {
            Kingdom k = GetPlayerKingdom();
            Actor ruler = GetPlayerRuler();
            if (k == null) return false;
            int cd = GetDecisionCooldownLeft(decisionId);
            if (cd > 0)
            {
                ShowToast(CK3InstitutionSystem.L("决议冷却中（剩余 " + cd + " 年）", "On cooldown (" + cd + "y left)"));
                return false;
            }

            int y = Date.getCurrentYear();
            int gold = ruler != null ? ruler.money : 0;

            switch (decisionId)
            {
                case 0: // 举办盛大宴会 (Feast)
                {
                    int cost = 40;
                    if (ruler != null && gold < cost) { ShowToast(CK3InstitutionSystem.L("金币不足（需 40 金）", "Need 40 Gold")); return false; }
                    if (ruler != null) ruler.addLoot(-cost);
                    _stress = Mathf.Clamp(_stress - 28, 0, 100);
                    _prestige += 45;
                    AdjustRealmMandate(k, 5);
                    _cdFeastYear = y;
                    SyncStatsToActor(ruler);
                    AddChronicle(CK3InstitutionSystem.L("于都城大宴群臣，压力骤降，百官归心。", "Hosted a Grand Feast; stress fell and vassals rejoiced."));
                    ShowToast(CK3InstitutionSystem.L("盛大宴会：压力 -28，威望 +45，天命 +5", "Grand Feast: Stress -28, Prestige +45, Mandate +5"));
                    break;
                }
                case 1: // 皇家围猎 (Hunt)
                {
                    int cost = 35;
                    if (ruler != null && gold < cost) { ShowToast(CK3InstitutionSystem.L("金币不足（需 35 金）", "Need 35 Gold")); return false; }
                    if (ruler != null)
                    {
                        ruler.addLoot(-cost);
                        ruler.addTrait("strong", false);
                        ruler.setStatsDirty();
                    }
                    _stress = Mathf.Clamp(_stress - 32, 0, 100);
                    _prestige += 55;
                    _cdHuntYear = y;
                    SyncStatsToActor(ruler);
                    AddChronicle(CK3InstitutionSystem.L("率侍卫秋狝围猎，射获巨鹿，威望大振。", "Led a Royal Hunt, lowering stress and bolstering martial fame."));
                    ShowToast(CK3InstitutionSystem.L("皇家围猎：压力 -32，威望 +55，体魄强健", "Royal Hunt: Stress -32, Prestige +55"));
                    break;
                }
                case 2: // 巡幸疆域 (Grand Tour)
                {
                    int cost = 60;
                    if (ruler != null && gold < cost) { ShowToast(CK3InstitutionSystem.L("金币不足（需 60 金）", "Need 60 Gold")); return false; }
                    if (ruler != null) ruler.addLoot(-cost);
                    _prestige += 85;
                    AdjustRealmMandate(k, 15);
                    _cdTourYear = y;
                    SyncStatsToActor(ruler);
                    AddChronicle(CK3InstitutionSystem.L("车驾巡幸四方州郡，抚慰边民，天命大固。", "Conducted a Grand Tour across the realm, boosting Mandate +15."));
                    ShowToast(CK3InstitutionSystem.L("巡幸疆域：天命 +15，威望 +85", "Grand Tour: Mandate +15, Prestige +85"));
                    break;
                }
                case 3: // 宫廷联姻 / 求嗣 (Marriage / Seek Heir)
                {
                    if (ruler == null || !ruler.isAlive())
                    {
                        ShowToast(CK3InstitutionSystem.L("当前无在位君主", "No living ruler"));
                        return false;
                    }
                    if (ruler.lover == null || !ruler.lover.isAlive())
                    {
                        Actor spouse = FindBestSpouse(k, ruler);
                        if (spouse != null)
                        {
                            ruler.setLover(spouse);
                            spouse.setLover(ruler);
                            _prestige += 40;
                            _stress = Mathf.Clamp(_stress - 12, 0, 100);
                            _cdHeirYear = y;
                            SyncStatsToActor(ruler);
                            AddChronicle(CK3InstitutionSystem.L("大婚纳妃：" + ruler.getName() + " 与 " + spouse.getName() + " 结为连理。",
                                "Royal Wedding: " + ruler.getName() + " wed " + spouse.getName() + "."));
                            ShowToast(CK3InstitutionSystem.L("宫廷大婚成功：" + spouse.getName(), "Royal Wedding: " + spouse.getName()));
                        }
                        else
                        {
                            ShowToast(CK3InstitutionSystem.L("国内暂无适龄配偶", "No eligible spouse in realm"));
                            return false;
                        }
                    }
                    else
                    {
                        WorldTile birthTile = ruler.current_tile ?? (k.capital != null ? k.capital.getTile() : null);
                        if (birthTile == null) return false;
                        Actor baby = BabyMaker.makeBaby(ruler, ruler.lover, ActorSex.None, false, 0, birthTile, true, true);
                        if (baby != null)
                        {
                            if (ruler.clan != null) baby.setClan(ruler.clan);
                            if (k.capital != null) baby.joinCity(k.capital);
                            baby.setKingdom(k);
                            _prestige += 50;
                            _stress = Mathf.Clamp(_stress - 15, 0, 100);
                            _cdHeirYear = y;
                            SyncStatsToActor(ruler);
                            AddChronicle(CK3InstitutionSystem.L("皇室喜得贵子：" + baby.getName() + " 诞生，国本稳固！",
                                "Royal Heir Born: " + baby.getName() + " secures the dynasty!"));
                            ShowToast(CK3InstitutionSystem.L("喜得皇嗣：" + baby.getName(), "Heir Born: " + baby.getName()));
                        }
                    }
                    break;
                }
                case 4: // 招募禁卫近卫 (Muster Royal Guards)
                {
                    int cost = 50;
                    if (ruler != null && gold < cost) { ShowToast(CK3InstitutionSystem.L("金币不足（需 50 金）", "Need 50 Gold")); return false; }
                    City cap = k.capital;
                    if (cap == null || cap.isRekt()) { ShowToast(CK3InstitutionSystem.L("王国暂无首都", "No capital city")); return false; }
                    WorldTile spawnTile = cap.getTile();
                    if (spawnTile == null) return false;

                    if (ruler != null) ruler.addLoot(-cost);
                    Army army = EnsureCityArmy(cap, ruler, spawnTile);
                    int spawned = 0;
                    string raceId = (ruler != null && ruler.asset != null) ? ruler.asset.id : "human";
                    Subspecies sub = ruler != null ? ruler.subspecies : null;

                    for (int i = 0; i < 12; i++)
                    {
                        Actor guard = World.world.units.spawnNewUnit(raceId, spawnTile, false, false, 6f, sub, false, true);
                        if (guard == null) continue;
                        guard.setKingdom(k);
                        guard.joinCity(cap);
                        guard.setProfession(UnitProfession.Warrior, true);
                        if (army != null) guard.setArmy(army);
                        if (i < 4) guard.addTrait("veteran", false);
                        spawned++;
                    }
                    if (_rulerLeadsArmy && army != null && ruler != null && ruler.isAlive())
                    {
                        army.setCaptain(ruler, false);
                    }
                    if (army != null) _selectedArmyId = army.id;
                    _cdGuardYear = y;
                    SyncStatsToActor(ruler);
                    AddChronicle(CK3InstitutionSystem.L("于首都招募 " + spawned + " 名精锐禁卫编入中军。",
                        "Mustered " + spawned + " elite Royal Guards at the capital."));
                    ShowToast(CK3InstitutionSystem.L("招募禁卫完成：+" + spawned + " 精兵并已选中中军！",
                        "Mustered +" + spawned + " Royal Guards (Army Selected!)"));
                    break;
                }
                case 5: // 颁布王室法典 (Royal Decree)
                {
                    int costPrestige = 120;
                    if (_prestige < costPrestige) { ShowToast(CK3InstitutionSystem.L("威望不足（需 120 威望）", "Need 120 Prestige")); return false; }
                    _prestige -= costPrestige;
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    if (info != null && info.CrownAuth < 3)
                    {
                        CK3InstitutionSystem.GodSetCrownAuthority(k, info.CrownAuth + 1);
                        AddChronicle(CK3InstitutionSystem.L("颁布王室新典：王权提升至 Lv." + (info.CrownAuth) + "！",
                            "Enacted Royal Decree: Crown Authority raised to Lv." + (info.CrownAuth) + "!"));
                        ShowToast(CK3InstitutionSystem.L("王室法典生效：王权提升！", "Royal Decree: Crown Authority Raised!"));
                    }
                    else
                    {
                        AdjustRealmMandate(k, 18);
                        AddChronicle(CK3InstitutionSystem.L("颁布盛世法典：天命大增 +18！", "Enacted Imperial Code: Mandate +18!"));
                        ShowToast(CK3InstitutionSystem.L("盛世法典生效：天命 +18！", "Imperial Code: Mandate +18!"));
                    }
                    _cdDecreeYear = y;
                    SyncStatsToActor(ruler);
                    break;
                }
            }

            SaveToMapStats();
            return true;
        }

        // =====================================================================
        // Direct 3D Army Command (Rally, Select, Right-Click March & Siege!)
        // =====================================================================

        public static void SelectArmy(long armyId)
        {
            _selectedArmyId = armyId;
        }

        public static bool IsPlayerArmy(Army a)
        {
            Kingdom pk = GetPlayerKingdom();
            if (pk == null || a?.data == null || !a.isAlive() || a.getKingdom() != pk) return false;
            City city = a.getCity();
            return city?.data != null && city.isAlive() && city.kingdom == pk && city.army == a;
        }

        public static bool TryGetArmyOrder(long armyId, out ArmyOrderState order)
        {
            return ArmyOrders.TryGetValue(armyId, out order) &&
                   OrderCurrent(World.world?.armies?.get(armyId), order, out _);
        }

        private static bool OwnsOrder(Army army, ArmyOrderState order)
        {
            return IsPlayerArmy(army) && army.id == order.ArmyId &&
                   army.getCity().id == order.HomeCityId && army.getKingdom().id == order.KingdomId;
        }

        private static bool OrderCurrent(Army army, ArmyOrderState order, out WorldTile tile)
        {
            tile = null;
            if (!OwnsOrder(army, order) || army.units == null || army.units.Count == 0) return false;
            tile = World.world.GetTile(order.TargetX, order.TargetY);
            if (tile?.zone == null) return false;
            City target = tile.zone.city;
            if (order.TargetCityId > 0)
                return target?.data != null && target.isAlive() && target.id == order.TargetCityId &&
                       target.kingdom?.data != null && target.kingdom.id == order.TargetKingdomId &&
                       target.kingdom.isEnemy(army.getKingdom());

            Actor cap = army.getCaptain();
            return CK3BattleTactics.Alive(cap) && cap.army == army && cap.city == army.getCity() &&
                   cap.ai?.task?.id == CK3BattleTactics.RallyWait && !cap.has_attack_target &&
                   cap.attackedBy == null && (cap.tile_target == tile || cap.current_tile == tile) &&
                   CK3BattleTactics.Ground(tile, tile) &&
                   (target?.kingdom == null || !target.kingdom.isEnemy(army.getKingdom()));
        }

        // Capital centres often contain a building. Pick nearby open ground
        // for the mass-rally action only, never redirect a player's map click.
        private static WorldTile CapitalRallyTile(City capital, WorldTile center)
        {
            for (int radius = 0; radius <= 4; radius++)
            for (int x = -radius; x <= radius; x++)
            for (int y = -radius; y <= radius; y++)
            {
                if (Math.Abs(x) != radius && Math.Abs(y) != radius) continue;
                WorldTile tile = World.world.GetTile(center.x + x, center.y + y);
                if (tile?.zone?.city == capital && CK3BattleTactics.Ground(tile, center) &&
                    !tile.isTargeted() && !tile.hasUnits()) return tile;
            }
            return null;
        }

        public static int RallyAllArmies()
        {
            Kingdom k = GetPlayerKingdom();
            if (k == null || k.capital == null || k.capital.isRekt()) return 0;
            WorldTile rallyTile = k.capital.getTile();
            if (rallyTile == null) return 0;

            int rallied = 0;
            bool standing = false;
            long firstArmyId = -1;
            List<City> cities = k.cities;
            if (cities != null)
            {
                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (c == null || c.isRekt()) continue;
                    Army a = c.army;
                    if (a == null || !a.isAlive())
                    {
                        // Auto-form army from idle warriors if city has any
                        Actor lead = FindWarriorInCity(c);
                        if (lead != null)
                        {
                            a = World.world.armies.newArmy(lead, c);
                            if (a != null)
                            {
                                AssignCityWarriorsToArmy(c, a);
                            }
                        }
                    }
                    // A newly assigned captain can precede the manager's
                    // roster refresh. Never raise a second levy in that gap.
                    if (a?.data != null && a.isAlive() &&
                        (a.units?.Count > 0 || CK3BattleTactics.Alive(a.getCaptain())))
                    {
                        standing = true;
                        WorldTile post = CapitalRallyTile(k.capital, rallyTile);
                        if (post == null || !IssueMarchOrder(a.id, post, silent: true)) continue;
                        if (firstArmyId < 0) firstArmyId = a.id;
                        rallied++;
                    }
                }
            }

            // If no standing armies exist yet (e.g. Year 1 bookmark start), raise a starter Royal Levy at the capital immediately!
            if (!standing && k.capital != null && !k.capital.isRekt())
            {
                Actor ruler = GetPlayerRuler();
                Army levy = EnsureCityArmy(k.capital, ruler, rallyTile);
                if (levy != null && levy.isAlive())
                {
                    int currentSize = levy.units != null ? levy.units.Count : 0;
                    int need = Mathf.Max(0, 10 - currentSize);
                    string raceId = (ruler != null && ruler.asset != null) ? ruler.asset.id : "human";
                    Subspecies sub = ruler != null ? ruler.subspecies : null;
                    for (int i = 0; i < need; i++)
                    {
                        Actor u = World.world.units.spawnNewUnit(raceId, rallyTile, false, false, 6f, sub, false, true);
                        if (u == null) continue;
                        u.setKingdom(k);
                        u.joinCity(k.capital);
                        u.setProfession(UnitProfession.Warrior, true);
                        u.setArmy(levy);
                    }
                    if (_rulerLeadsArmy && ruler != null && ruler.isAlive())
                    {
                        levy.setCaptain(ruler, false);
                    }
                    firstArmyId = levy.id;
                    rallied = 1;
                }
            }

            if (firstArmyId > 0) _selectedArmyId = firstArmyId;
            if (rallied > 0)
            {
                ShowToast(CK3InstitutionSystem.L("已集结 " + rallied + " 支王师！右键空地或敌城下达命令。",
                    "Rallied " + rallied + " royal armies! Right-click open ground or an enemy city."));
            }
            else
            {
                ShowToast(standing
                    ? CK3InstitutionSystem.L("军团繁忙或首都附近无可用集结地。", "Armies busy or no open rally point near the capital.")
                    : CK3InstitutionSystem.L("尚无可集结军团，可先点击「招募禁卫」！", "No armies ready — click 'Muster Guards' first!"));
            }
            return rallied;
        }

        private const string SiegeTask = "warrior_army_leader_move_to_attack_target";

        public static bool IssueMarchOrder(long armyId, WorldTile targetTile, bool silent = false)
        {
            if (!CK3BattleTactics.OrdersEnabled || targetTile?.zone == null || World.world.armies == null) return false;
            Army army = World.world.armies.get(armyId);
            if (!IsPlayerArmy(army) || army.units == null || army.units.Count == 0) return false;
            City city = army.getCity();
            Actor cap = army.getCaptain();
            if (!CK3BattleTactics.ReadyToMarch(cap) || cap.army != army ||
                cap.city != city || cap.kingdom != city.kingdom) return false;

            City enemyCity = targetTile.zone.city;
            if (enemyCity != null && (enemyCity.data == null || !enemyCity.isAlive() || enemyCity.kingdom?.data == null)) return false;
            if (enemyCity != null && !enemyCity.kingdom.isEnemy(city.kingdom)) enemyCity = null;
            if (enemyCity == null)
            {
                if (!CK3BattleTactics.Rally(army, targetTile, out _)) return false;
            }
            else
            {
                if (targetTile.zone.centerTile == null ||
                    AssetManager.tasks_actor == null || !AssetManager.tasks_actor.has(SiegeTask)) return false;
                CK3BattleTactics.ReleaseRanks(army, false);
            }

            ArmyOrderState ord = new ArmyOrderState
            {
                ArmyId = armyId,
                KingdomId = city.kingdom.id,
                HomeCityId = city.id,
                TargetKingdomId = enemyCity?.kingdom.id ?? -1,
                TargetX = targetTile.x,
                TargetY = targetTile.y,
                TargetCityId = enemyCity != null ? enemyCity.id : -1,
                IssuedTime = Time.unscaledTime
            };
            ArmyOrders[armyId] = ord;

            city.target_attack_zone = targetTile.zone;
            city.target_attack_city = enemyCity;
            // The native siege task checks the zone and chooses its own
            // approach. Cleaning the task after goTo would erase the route.
            if (enemyCity != null) cap.setTask(SiegeTask, true, false, true);

            if (!silent)
            {
                string dest = enemyCity != null
                    ? CK3InstitutionSystem.L("攻城目标: " + enemyCity.name, "Siege: " + enemyCity.name)
                    : string.Format("({0}, {1})", targetTile.x, targetTile.y);
                ShowToast(CK3InstitutionSystem.L("全军开拔 → ", "Army Marching → ") + dest);
            }
            return true;
        }

        public static void CancelArmyOrder(long armyId)
        {
            // The map arrow is removed on captain arrival. A later cancel
            // can still dismiss this player's remaining rally task.
            if(!ArmyOrders.ContainsKey(armyId) && CK3BattleTactics.Active.TryGetValue(armyId,out var d) &&
                d.Rally!=null && IsPlayerArmy(d.Army) && d.Army.id==armyId &&
                World.world?.armies?.get(armyId)==d.Army && d.Captain?.data!=null &&
                d.Valid(d.Army,d.Army.getCaptain(),d.Army.getKingdom()) && d.RallyCity==d.Army.getCity().id)
            {
                CK3BattleTactics.ReleaseRanks(d.Army,true);
                return;
            }
            FinishArmyOrder(armyId, true);
        }

        private static void FinishArmyOrder(long armyId, bool halt)
        {
            if (!ArmyOrders.TryGetValue(armyId, out var order)) return;
            ArmyOrders.Remove(armyId);
            Army army = World.world?.armies?.get(armyId);
            if (!OwnsOrder(army, order)) return;
            City city = army.getCity();
            if (halt && order.TargetCityId < 0 && army.units != null)
                CK3BattleTactics.ReleaseRanks(army, true);
            var tile = World.world.GetTile(order.TargetX, order.TargetY);
            if (tile?.zone == null || city.target_attack_zone != tile.zone ||
                (city.target_attack_city?.id ?? -1) != order.TargetCityId) return;
            Actor cap = army.getCaptain();
            if (order.TargetCityId > 0 && cap?.ai?.task?.id == SiegeTask &&
                cap.army == army && cap.city == city && CK3BattleTactics.ReadyToMarch(cap))
                CK3BattleTactics.StopPost(cap);
            city.target_attack_zone = null;
            city.target_attack_city = null;
        }

        /// <summary>Called from CK3LordArmyPatches before CityBehCheckAttackZone.execute.</summary>
        public static bool TryMaintainManualOrder(City pCity)
        {
            Army army = pCity?.army;
            if (army?.data == null || !ArmyOrders.TryGetValue(army.id, out var order) ||
                army.getCity() != pCity || !OrderCurrent(army, order, out var tile)) return false;
            pCity.target_attack_zone = tile.zone;
            pCity.target_attack_city = order.TargetCityId > 0 ? tile.zone.city : null;
            return true;
        }

        private static void UpdateActiveArmyOrders(Kingdom pk)
        {
            if (ArmyOrders.Count == 0 || World.world?.armies == null) return;
            StaleOrderScratch.Clear();
            foreach (var kv in ArmyOrders)
            {
                Army army = World.world.armies.get(kv.Key);
                if (kv.Value.KingdomId != pk.id || !OrderCurrent(army, kv.Value, out var tile) ||
                    kv.Value.TargetCityId < 0 && army.getCaptain().current_tile == tile)
                    StaleOrderScratch.Add(kv.Key);
            }
            // Reaching the goal ends the marching order, not the arrival wait.
            for (int i = 0; i < StaleOrderScratch.Count; i++)
                FinishArmyOrder(StaleOrderScratch[i], false);
        }

        // =====================================================================
        // Player Diplomacy Actions (Verified #110 APIs)
        // =====================================================================

        public static bool DeclareWarOn(Kingdom target)
        {
            Kingdom pk = GetPlayerKingdom();
            if (pk == null || target == null || target == pk || !target.isAlive() || !target.isCiv()) return false;
            if (World.world.wars.getWar(pk, target, false) != null)
            {
                ShowToast(CK3InstitutionSystem.L("双方已在交战中！", "Already at war!"));
                return false;
            }
            World.world.diplomacy.startWar(pk, target, WarTypeLibrary.normal, true);
            _prestige = Mathf.Max(0, _prestige - 25);
            AddChronicle(CK3InstitutionSystem.L("亲颁宣战诏书，挥师讨伐 " + target.name + "！",
                "Declared war upon " + target.name + "!"));
            ShowToast(CK3InstitutionSystem.L("已向 " + target.name + " 正式宣战！", "War declared on " + target.name + "!"));
            return true;
        }

        public static bool MakePeace(War war)
        {
            if (war == null || !war.isAlive() || war.hasEnded()) return false;
            World.world.wars.endWar(war, WarWinner.Nobody);
            _stress = Mathf.Clamp(_stress - 10, 0, 100);
            AddChronicle(CK3InstitutionSystem.L("签署停战和约，休养生息。", "Signed a peace treaty to restore the realm."));
            ShowToast(CK3InstitutionSystem.L("已缔结和平停战！", "Peace treaty signed!"));
            return true;
        }

        public static bool FormAllianceWith(Kingdom target)
        {
            Kingdom pk = GetPlayerKingdom();
            if (pk == null || target == null || target == pk || !target.isAlive() || !target.isCiv()) return false;
            if (pk.isEnemy(target))
            {
                ShowToast(CK3InstitutionSystem.L("敌对国需先停战方可结盟！", "Make peace before allying!"));
                return false;
            }
            if (pk.hasAlliance() && target.hasAlliance())
            {
                ShowToast(CK3InstitutionSystem.L("双方已有同盟！", "Both realms are already in alliances!"));
                return false;
            }
            if (pk.hasAlliance())
            {
                pk.getAlliance().join(target, true, false);
            }
            else if (target.hasAlliance())
            {
                target.getAlliance().join(pk, true, false);
            }
            else
            {
                World.world.alliances.newAlliance(pk, target);
            }
            _prestige += 25;
            AddChronicle(CK3InstitutionSystem.L("与 " + target.name + " 缔结同盟。", "Forged an alliance with " + target.name + "."));
            ShowToast(CK3InstitutionSystem.L("已与 " + target.name + " 结盟！", "Allied with " + target.name + "!"));
            return true;
        }

        // =====================================================================
        // 16 Rich Chinese/English CK3 Narrative Events
        // =====================================================================

        private static void TriggerContextualEvent(Kingdom k, Actor ruler)
        {
            bool atWar = k.hasEnemies();
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int mandate = info != null ? info.Mandate : 70;
            bool isCold = CK3EraAtmosphereController.Instance != null && CK3EraAtmosphereController.Instance.SnowAmount > 0.35f;

            // Weighted contextual pool (0..15)
            List<int> pool = new List<int>(16);
            for (int i = 0; i < 16; i++)
            {
                if (i == _lastEventId) continue;
                pool.Add(i);
            }
            if (atWar) { pool.Add(0); pool.Add(1); pool.Add(12); }
            if (_stress >= 55) { pool.Add(2); pool.Add(13); }
            if (mandate < 55) { pool.Add(3); pool.Add(10); }
            if (isCold) { pool.Add(8); pool.Add(8); }

            int picked = pool[UnityEngine.Random.Range(0, pool.Count)];
            _lastEventId = picked;
            ActiveEvent = BuildNarrativeEvent(picked, k, ruler);
        }

        private static LordNarrativeEvent BuildNarrativeEvent(int id, Kingdom k, Actor ruler)
        {
            string rName = k.name;
            string kingName = ruler != null ? ruler.getName() : rName;
            LordNarrativeEvent ev = new LordNarrativeEvent { EventId = id };

            switch (id)
            {
                case 0:
                    ev.TitleZh = "军前请战·边关急报"; ev.TitleEn = "War Council at the Frontier";
                    ev.BodyZh = rName + " 战云密布，先锋大将入帐请命：愿率死士夜袭敌营，或加固壁垒以待援军。";
                    ev.BodyEn = "Your vanguard commander asks permission for a daring night raid or a disciplined fortification.";
                    AddChoice(ev, "批复奇袭（威望+60，压力+10）", "Approve night raid (+60 Prestige, +10 Stress)", "铁血军威", "Bold",
                        (kg, ac) => { _prestige += 60; _stress = Mathf.Clamp(_stress + 10, 0, 100); if (ac != null) ac.addTrait("brave", false); });
                    AddChoice(ev, "稳扎稳打（金币-20，天命+8）", "Fortify lines (-20 Gold, +8 Mandate)", "稳健用兵", "Cautious",
                        (kg, ac) => { if (ac != null) ac.addLoot(-20); AdjustRealmMandate(kg, 8); });
                    break;
                case 1:
                    ev.TitleZh = "凯旋献俘·论功行赏"; ev.TitleEn = "Triumphal Spoils";
                    ev.BodyZh = "前线捷报频传，缴获大批甲胄粮草。群臣期盼 " + kingName + " 颁旨定夺战利品归属。";
                    ev.BodyEn = "Captured war spoils arrive at court. How shall you distribute the triumph?";
                    AddChoice(ev, "尽数赏赐三军（威望+80，天命+6）", "Reward the troops (+80 Prestige, +6 Mandate)", "军心振奋", "Generous",
                        (kg, ac) => { _prestige += 80; AdjustRealmMandate(kg, 6); });
                    AddChoice(ev, "充入内库充盈国用（金币+75，压力-5）", "Fill the royal treasury (+75 Gold, -5 Stress)", "充实国库", "Pragmatic",
                        (kg, ac) => { if (ac != null) ac.addLoot(75); _stress = Mathf.Clamp(_stress - 5, 0, 100); });
                    break;
                case 2:
                    ev.TitleZh = "夜阑忧国·心神俱疲"; ev.TitleEn = "Sleepless Nights of Rule";
                    ev.BodyZh = "案牍堆积如山，烛火摇曳。近侍见 " + kingName + " 眉头紧锁，劝请暂歇朝政。";
                    ev.BodyEn = "Stacks of decrees weigh heavily on your mind as the palace candles burn low.";
                    AddChoice(ev, "微服游园听琴（金币-25，压力-30）", "Stroll incognito (-25 Gold, -30 Stress)", "舒缓心神", "Relax",
                        (kg, ac) => { if (ac != null) ac.addLoot(-25); _stress = Mathf.Clamp(_stress - 30, 0, 100); });
                    AddChoice(ev, "秉烛批阅不辍（威望+45，压力+14）", "Work through the night (+45 Prestige, +14 Stress)", "勤政爱民", "Diligent",
                        (kg, ac) => { _prestige += 45; _stress = Mathf.Clamp(_stress + 14, 0, 100); AdjustRealmMandate(kg, 5); });
                    break;
                case 3:
                    ev.TitleZh = "藩镇上表·暗流涌动"; ev.TitleEn = "Murmurs Among the Magnates";
                    ev.BodyZh = "数位边郡封臣联名上书，借口岁赋繁重请求减免军役。朝堂气氛顿显紧张。";
                    ev.BodyEn = "Several provincial magnates petition for lighter levies, testing your authority.";
                    AddChoice(ev, "恩威并施安抚地方（金币-45，天命+12）", "Grant tax relief (-45 Gold, +12 Mandate)", "怀柔安邦", "Appease",
                        (kg, ac) => { if (ac != null) ac.addLoot(-45); AdjustRealmMandate(kg, 12); });
                    AddChoice(ev, "严词申斥震慑百官（威望+70，压力+12）", "Rebuke them firmly (+70 Prestige, +12 Stress)", "彰显王威", "Firm",
                        (kg, ac) => { _prestige += 70; _stress = Mathf.Clamp(_stress + 12, 0, 100); });
                    break;
                case 4:
                    ev.TitleZh = "丝路商团·异域贡宝"; ev.TitleEn = "Caravan from Distant Realms";
                    ev.BodyZh = "一支满载香料、锦缎与奇书的远方商队抵达 " + rName + " 首都，请求特许通商。";
                    ev.BodyEn = "A wealthy merchant caravan carrying silks and rare manuscripts seeks a royal charter.";
                    AddChoice(ev, "赐予通关文牒征商税（金币+90）", "Grant charter & tax (+90 Gold)", "商路繁荣", "Trade",
                        (kg, ac) => { if (ac != null) ac.addLoot(90); });
                    AddChoice(ev, "重金购藏异域典籍（金币-30，威望+65，压力-10）", "Buy rare manuscripts (-30 Gold, +65 Prestige)", "礼贤尚学", "Scholar",
                        (kg, ac) => { if (ac != null) { ac.addLoot(-30); ac.addTrait("wise", false); } _prestige += 65; _stress = Mathf.Clamp(_stress - 10, 0, 100); });
                    break;
                case 5:
                    ev.TitleZh = "开科取士·寒门英才"; ev.TitleEn = "A Brilliant Scholar at Court";
                    ev.BodyZh = "殿试中一位寒门士子策论针砭时弊、条理分明，令主考官惊叹不已。";
                    ev.BodyEn = "A common-born scholar dazzles the court examiners with visionary statecraft.";
                    AddChoice(ev, "破格提拔入中枢（天命+10，威望+40）", "Appoint to the high council (+10 Mandate, +40 Prestige)", "唯才是举", "Merit",
                        (kg, ac) => { AdjustRealmMandate(kg, 10); _prestige += 40; });
                    AddChoice(ev, "派往州郡督查税赋（金币+65）", "Send to audit provincial taxes (+65 Gold)", "开源节流", "Tax",
                        (kg, ac) => { if (ac != null) ac.addLoot(65); });
                    break;
                case 6:
                    ev.TitleZh = "五谷丰登·祥瑞呈献"; ev.TitleEn = "Bountiful Harvest";
                    ev.BodyZh = "今年风调雨顺，田畴金浪翻涌，地方官献上嘉禾称颂圣明。";
                    ev.BodyEn = "Golden fields yield an extraordinary harvest across your provinces.";
                    AddChoice(ev, "开仓减赋与民同乐（天命+12，压力-12）", "Lower taxes & celebrate (+12 Mandate, -12 Stress)", "仁德之君", "Benevolent",
                        (kg, ac) => { AdjustRealmMandate(kg, 12); _stress = Mathf.Clamp(_stress - 12, 0, 100); });
                    AddChoice(ev, "广积军粮充实武库（金币+80，威望+25）", "Stockpile grain & coin (+80 Gold, +25 Prestige)", "居安思危", "Store",
                        (kg, ac) => { if (ac != null) ac.addLoot(80); _prestige += 25; });
                    break;
                case 7:
                    ev.TitleZh = "宫廷刺客·暗影袭来"; ev.TitleEn = "Shadow in the Corridor";
                    ev.BodyZh = "深夜长廊寒光一闪，幸得贴身护卫舍命格挡，擒获一名来历不明的刺客！";
                    ev.BodyEn = "Your bodyguard intercepts a blade in the dark and captures the assassin alive.";
                    AddChoice(ev, "严审幕后主使（威望+55，压力+10）", "Interrogate ruthlessly (+55 Prestige, +10 Stress)", "明察暗访", "Intrigue",
                        (kg, ac) => { _prestige += 55; _stress = Mathf.Clamp(_stress + 10, 0, 100); });
                    AddChoice(ev, "重赏护卫增设禁军（金币-35，压力-12）", "Reward guard & reinforce security (-35 Gold, -12 Stress)", "固若金汤", "Guard",
                        (kg, ac) => { if (ac != null) ac.addLoot(-35); _stress = Mathf.Clamp(_stress - 12, 0, 100); });
                    break;
                case 8:
                    ev.TitleZh = "大雪封道·赈灾济民"; ev.TitleEn = "Bitter Winter Relief";
                    ev.BodyZh = "严寒席卷北境，山道积雪没膝，饥民聚集城门祈求朝廷开仓施粥。";
                    ev.BodyEn = "Heavy blizzards bury the northern roads as hungry villagers gather at the gates.";
                    AddChoice(ev, "倾囊赈济活民无数（金币-50，天命+16，威望+50）", "Open the granaries (-50 Gold, +16 Mandate)", "仁政归心", "Mercy",
                        (kg, ac) => { if (ac != null) ac.addLoot(-50); AdjustRealmMandate(kg, 16); _prestige += 50; });
                    AddChoice(ev, "命地方豪绅自行募捐（威望-20，金币+20）", "Let local lords handle it (-20 Prestige, +20 Gold)", "节省内库", "Frugal",
                        (kg, ac) => { _prestige = Mathf.Max(0, _prestige - 20); if (ac != null) ac.addLoot(20); });
                    break;
                case 9:
                    ev.TitleZh = "能工巧匠·神兵铸成"; ev.TitleEn = "Masterwork Armory";
                    ev.BodyZh = "将作监大匠耗时三载，为 " + kingName + " 锻出一副精工明光铠与百炼宝剑。";
                    ev.BodyEn = "Your master smiths unveil a magnificent suit of ceremonial armor and a fine blade.";
                    AddChoice(ev, "重赏工匠亲佩宝剑（金币-35，威望+90）", "Reward smiths & wear it (-35 Gold, +90 Prestige)", "君临天下", "Glory",
                        (kg, ac) => { if (ac != null) { ac.addLoot(-35); ac.setHealth(ac.getMaxHealth()); } _prestige += 90; });
                    AddChoice(ev, "推广工艺武装禁卫（金币-45，首都+6精兵）", "Equip elite guards (-45 Gold, +6 Warriors)", "强军利器", "Army",
                        (kg, ac) => { if (ac != null) ac.addLoot(-45); SpawnBonusGuards(kg, ac, 6); });
                    break;
                case 10:
                    ev.TitleZh = "太史观星·天象示警"; ev.TitleEn = "Portents in the Heavens";
                    ev.BodyZh = "彗星划破夜空，民间议论纷纷。太史令入宫奏报，请圣裁应对之策。";
                    ev.BodyEn = "A bright comet streaks across the night sky, stirring whispers across the realm.";
                    AddChoice(ev, "登坛祭天颁罪己安民诏（金币-30，天命+14）", "Hold grand rites (-30 Gold, +14 Mandate)", "敬天法祖", "Rites",
                        (kg, ac) => { if (ac != null) ac.addLoot(-30); AdjustRealmMandate(kg, 14); });
                    AddChoice(ev, "斥为无稽宣扬圣德（威望+55，压力-8）", "Dismiss superstition (+55 Prestige, -8 Stress)", "理性自信", "Rational",
                        (kg, ac) => { _prestige += 55; _stress = Mathf.Clamp(_stress - 8, 0, 100); });
                    break;
                case 11:
                    ev.TitleZh = "番邦使节·朝觐献马"; ev.TitleEn = "Foreign Envoys at Court";
                    ev.BodyZh = "远邦使团携骏马珍禽入觐，盛赞 " + rName + " 声教远播，愿永结修好。";
                    ev.BodyEn = "Envoys from a distant land bring fine steeds and praise your realm's splendor.";
                    AddChoice(ev, "隆礼厚赐扬国威（金币-30，威望+85，天命+6）", "Lavish banquet (-30 Gold, +85 Prestige)", "万邦来朝", "Splendor",
                        (kg, ac) => { if (ac != null) ac.addLoot(-30); _prestige += 85; AdjustRealmMandate(kg, 6); });
                    AddChoice(ev, "收受贡礼简化仪节（金币+50，威望+20）", "Accept gifts modestly (+50 Gold, +20 Prestige)", "务实外交", "Modest",
                        (kg, ac) => { if (ac != null) ac.addLoot(50); _prestige += 20; });
                    break;
                case 12:
                    ev.TitleZh = "猛将投效·请缨出征"; ev.TitleEn = "A Renowned Captain Offers Service";
                    ev.BodyZh = "一位久经沙场的名将携麾下亲兵前来投奔，愿为 " + rName + " 冲锋陷阵！";
                    ev.BodyEn = "A seasoned mercenary captain and his retainers swear fealty to your banner.";
                    AddChoice(ev, "高薪厚禄纳入麾下（金币-45，首都+8老兵）", "Hire the warband (-45 Gold, +8 Veterans)", "如虎添翼", "Recruit",
                        (kg, ac) => { if (ac != null) ac.addLoot(-45); SpawnBonusGuards(kg, ac, 8); });
                    AddChoice(ev, "礼送出境以防尾大不掉（威望+30，天命+5）", "Politely decline (+30 Prestige, +5 Mandate)", "防微杜渐", "Safe",
                        (kg, ac) => { _prestige += 30; AdjustRealmMandate(kg, 5); });
                    break;
                case 13:
                    ev.TitleZh = "名医入宫·养生良方"; ev.TitleEn = "Court Physician's Tonic";
                    ev.BodyZh = "御医采得深山灵药，进献安神延年汤剂，可驱疲惫、固元气。";
                    ev.BodyEn = "Your court physician brews a rare restorative tonic for your health and spirit.";
                    AddChoice(ev, "欣然服药静养数日（金币-25，压力-28，回满生命）", "Drink the tonic (-25 Gold, -28 Stress, Full HP)", "延年益寿", "Heal",
                        (kg, ac) => { if (ac != null) { ac.addLoot(-25); ac.setHealth(ac.getMaxHealth()); } _stress = Mathf.Clamp(_stress - 28, 0, 100); });
                    AddChoice(ev, "赐予军中伤员（威望+55，天命+6）", "Share with wounded soldiers (+55 Prestige, +6 Mandate)", "爱兵如子", "Noble",
                        (kg, ac) => { _prestige += 55; AdjustRealmMandate(kg, 6); });
                    break;
                case 14:
                    ev.TitleZh = "修撰国史·铭刻功业"; ev.TitleEn = "Commissioning the Royal Chronicle";
                    ev.BodyZh = "翰林学士奏请修撰本朝实录，将 " + kingName + " 的丰功伟绩传颂千秋。";
                    ev.BodyEn = "Court chroniclers propose compiling an illuminated chronicle of your dynasty.";
                    AddChoice(ev, "拨款精印传世典籍（金币-45，威望+110）", "Fund illuminated chronicle (-45 Gold, +110 Prestige)", "青史留名", "Legacy",
                        (kg, ac) => { if (ac != null) ac.addLoot(-45); _prestige += 110; });
                    AddChoice(ev, "据实直书不尚虚华（天命+10，压力-10）", "Order a plain, honest record (+10 Mandate, -10 Stress)", "实事求是", "Honest",
                        (kg, ac) => { AdjustRealmMandate(kg, 10); _stress = Mathf.Clamp(_stress - 10, 0, 100); });
                    break;
                default:
                    ev.TitleZh = "海港兴商·宝船启航"; ev.TitleEn = "Maritime Trade Venture";
                    ev.BodyZh = "沿海大港商贾云集，提议由朝廷出资合建远洋商队，往来四海牟取厚利。";
                    ev.BodyEn = "Coastal merchants invite the crown to co-sponsor a grand maritime voyage.";
                    AddChoice(ev, "入股出海博取厚利（金币+110，压力+8）", "Sponsor the fleet (+110 Gold, +8 Stress)", "财源滚滚", "Venture",
                        (kg, ac) => { if (ac != null) ac.addLoot(110); _stress = Mathf.Clamp(_stress + 8, 0, 100); });
                    AddChoice(ev, "征收常关稳健经营（金币+55，威望+30）", "Levy steady port duties (+55 Gold, +30 Prestige)", "稳健进益", "Steady",
                        (kg, ac) => { if (ac != null) ac.addLoot(55); _prestige += 30; });
                    break;
            }
            return ev;
        }

        private static void AddChoice(LordNarrativeEvent ev, string lZh, string lEn, string hZh, string hEn, Action<Kingdom, Actor> apply)
        {
            ev.Choices.Add(new LordEventChoice
            {
                LabelZh = lZh,
                LabelEn = lEn,
                HintZh = hZh,
                HintEn = hEn,
                Apply = apply
            });
        }

        // =====================================================================
        // Helpers & .wbox Persistence
        // =====================================================================

        private static void SpawnBonusGuards(Kingdom k, Actor ruler, int count)
        {
            if (k == null || k.capital == null || k.capital.isRekt()) return;
            WorldTile t = k.capital.getTile();
            if (t == null) return;
            Army army = EnsureCityArmy(k.capital, ruler, t);
            string raceId = (ruler != null && ruler.asset != null) ? ruler.asset.id : "human";
            Subspecies sub = ruler != null ? ruler.subspecies : null;
            for (int i = 0; i < count; i++)
            {
                Actor u = World.world.units.spawnNewUnit(raceId, t, false, false, 6f, sub, false, true);
                if (u == null) continue;
                u.setKingdom(k);
                u.joinCity(k.capital);
                u.setProfession(UnitProfession.Warrior, true);
                if (army != null) u.setArmy(army);
            }
        }

        private static Army EnsureCityArmy(City city, Actor fallbackLeader, WorldTile spawnTile)
        {
            if (city.army != null && city.army.isAlive()) return city.army;
            Actor lead = FindWarriorInCity(city);
            if (lead == null)
            {
                string raceId = (fallbackLeader != null && fallbackLeader.asset != null) ? fallbackLeader.asset.id : "human";
                Subspecies sub = fallbackLeader != null ? fallbackLeader.subspecies : null;
                lead = World.world.units.spawnNewUnit(raceId, spawnTile, false, false, 6f, sub, false, true);
                if (lead != null)
                {
                    lead.setKingdom(city.kingdom);
                    lead.joinCity(city);
                    lead.setProfession(UnitProfession.Warrior, true);
                }
            }
            if (lead == null) return null;
            Army a = World.world.armies.newArmy(lead, city);
            if (a != null) AssignCityWarriorsToArmy(city, a);
            return a;
        }

        private static Actor FindWarriorInCity(City city)
        {
            if (city == null || city.units == null) return null;
            for (int i = 0; i < city.units.Count; i++)
            {
                Actor u = city.units[i];
                if (u != null && u.isAlive() && !u.isRekt() && u.isWarrior()) return u;
            }
            return null;
        }

        private static void AssignCityWarriorsToArmy(City city, Army army)
        {
            if (city == null || army == null || city.units == null) return;
            for (int i = 0; i < city.units.Count; i++)
            {
                Actor u = city.units[i];
                if (u != null && u.isAlive() && !u.isRekt() && u.isWarrior() && u.army == null)
                {
                    u.setArmy(army);
                }
            }
        }

        private static Actor FindBestSpouse(Kingdom k, Actor ruler)
        {
            if (k == null || ruler == null || k.units == null) return null;
            Actor best = null;
            float bestScore = -1f;
            for (int i = 0; i < k.units.Count; i++)
            {
                Actor u = k.units[i];
                if (u == null || u == ruler || !u.isAlive() || u.isRekt() || !u.isAdult()) continue;
                if (u.lover != null && u.lover.isAlive()) continue;
                if (u.data != null && ruler.data != null && u.data.sex == ruler.data.sex) continue;
                float score = u.stats["diplomacy"] + u.stats["stewardship"] + u.stats["intelligence"];
                if (score > bestScore)
                {
                    bestScore = score;
                    best = u;
                }
            }
            return best;
        }

        private static void AdjustRealmMandate(Kingdom k, int delta)
        {
            if (k == null || k.data == null) return;
            int m;
            k.data.get("ck3_mandate", out m, 65);
            m = Mathf.Clamp(m + delta, 0, 100);
            k.data.set("ck3_mandate", m);
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null) info.Mandate = m;
        }

        private static void SyncStatsToActor(Actor ruler)
        {
            if (ruler == null || ruler.data == null) return;
            ruler.data.set("ck3_prestige", _prestige);
            ruler.data.set("ck3_stress", _stress);
            ruler.data.set("ck3_lifestyle", (int)_lifestyle);
        }

        private static Kingdom ResolveInitialKingdomTarget()
        {
            if (World.world == null || World.world.kingdoms == null) return null;
            // 1. Prefer kingdom currently inspected in F6 or selected in vanilla UI
            if (SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive() && SelectedMetas.selected_kingdom.isCiv())
            {
                return SelectedMetas.selected_kingdom;
            }
            // 2. Otherwise pick largest living civ kingdom (e.g., Northern Song / Tang / HRE / Byzantium!)
            Kingdom best = null;
            int bestScore = -1;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || k.isRekt() || !k.isCiv()) continue;
                int score = k.getPopulationTotal() + k.countCities() * 40;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = k;
                }
            }
            return best;
        }

        private static WorldTile FindWalkableUnclaimedTile(int cx, int cy, int maxRadius)
        {
            int w = MapBox.width;
            int h = MapBox.height;
            WorldTile[] tiles = World.world.tiles_list;
            for (int r = 0; r <= maxRadius; r += 3)
            {
                for (int dy = -r; dy <= r; dy += Mathf.Max(1, r))
                {
                    for (int dx = -r; dx <= r; dx += Mathf.Max(1, r))
                    {
                        int tx = cx + dx;
                        int ty = cy + dy;
                        if (tx < 6 || ty < 6 || tx >= w - 6 || ty >= h - 6) continue;
                        WorldTile t = tiles[ty * w + tx];
                        if (t == null || t.Type == null || t.zone == null || t.zone.city != null) continue;
                        if (t.Type.ocean || t.Type.liquid || t.Type.lava || t.Type.mountains || t.Type.summit) continue;
                        return t;
                    }
                }
            }
            return null;
        }

        private static void AddChronicle(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            string entry = string.Format("[{0}] {1}", Date.getCurrentYear(), line);
            Chronicle.Insert(0, entry);
            if (Chronicle.Count > 10) Chronicle.RemoveAt(Chronicle.Count - 1);
        }

        private static void SaveToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null)
            {
                World.world.map_stats.custom_data = new SaveCustomData();
            }
            SaveCustomData cd = World.world.map_stats.custom_data;
            cd.set("ck3_lord_active", _active ? 1 : 0);
            cd.set("ck3_player_kingdom_id", _playerKingdomId.ToString());
            cd.set("ck3_player_actor_id", _playerActorId.ToString());
            cd.set("ck3_lifestyle", (int)_lifestyle);
            cd.set("ck3_prestige", _prestige);
            cd.set("ck3_stress", _stress);
            cd.set("ck3_ruler_leads_army", _rulerLeadsArmy ? 1 : 0);
        }

        private static void TryLoadFromMapStats()
        {
            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            SaveCustomData cd = World.world.map_stats.custom_data;
            int act;
            cd.get("ck3_lord_active", out act, 0);
            if (act <= 0) return;

            string kStr, aStr;
            cd.get("ck3_player_kingdom_id", out kStr, "-1");
            cd.get("ck3_player_actor_id", out aStr, "-1");
            long kid, aid;
            long.TryParse(kStr, out kid);
            long.TryParse(aStr, out aid);

            int ls, pr, st, lead;
            cd.get("ck3_lifestyle", out ls, 0);
            cd.get("ck3_prestige", out pr, 150);
            cd.get("ck3_stress", out st, 12);
            cd.get("ck3_ruler_leads_army", out lead, 0);

            _playerKingdomId = kid;
            _playerActorId = aid;
            _lifestyle = (LordLifestyle)Mathf.Clamp(ls, 0, 4);
            _prestige = Mathf.Clamp(pr, 0, 99999);
            _stress = Mathf.Clamp(st, 0, 100);
            _rulerLeadsArmy = lead > 0;
            EnterLordModeShell();
        }

        private static void ShowToast(string msg)
        {
            if (TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(msg, 2.8f);
            }
        }
    }

    public class CK3LordPlayRuntime : MonoBehaviour
    {
        public static CK3LordPlayRuntime Instance { get; private set; }
        private float _tickTimer;

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void Update()
        {
            if (!CK3LordPlaySystem.IsActive) return;
            _tickTimer += Time.unscaledDeltaTime;
            if (_tickTimer >= 0.45f)
            {
                _tickTimer = 0.0f;
                CK3LordPlaySystem.Tick();
            }
        }
    }
}
