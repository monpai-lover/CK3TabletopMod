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
        public int GoldCost;
        internal LordEventEffect Terms;
        public Action<Kingdom, Actor> Apply;
    }

    public sealed class LordNarrativeEvent
    {
        public int EventId;
        internal int IssuedYear;
        internal long CapitalId;
        internal City RecruitingCapital;
        public string TitleZh;
        public string TitleEn;
        public string BodyZh;
        public string BodyEn;
        public List<LordEventChoice> Choices = new List<LordEventChoice>(3);
    }

    public struct ArmyOrderState
    {
        public long ArmyId;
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

        private static readonly string[] DecisionDates =
        {
            "ck3_lord_feast_year", "ck3_lord_hunt_year", "ck3_lord_tour_year",
            "ck3_lord_heir_year", "ck3_lord_guard_year", "ck3_lord_decree_year"
        };
        private static readonly int[] DecisionIntervals = { 3, 3, 5, 4, 2, 6 };
        private static readonly LordEventEffect[] PaidDecisions =
        {
            new LordEventEffect(gold: -40, prestige: 45, stress: -28, mandate: 5),
            new LordEventEffect(gold: -35, prestige: 55, stress: -32, trait: "strong"),
            new LordEventEffect(gold: -60, prestige: 85, mandate: 15)
        };

        // Narrative event cadence & modals
        private static int _lastTickYear = -1;
        private static int _nextEventYear = -1;
        private static int _lastEventId = -1;
        private static MapStats _world;
        private static Kingdom _realm;
        private static Actor _ruler;
        private static bool _acting;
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
            Actor ruler = GetPlayerRuler();
            if (ruler == null || _prestige < amount || CK3MapReplaySystem.IsReplaying || SmoothLoader.isLoading()) return false;
            _prestige -= amount;
            SyncStatsToActor(ruler);
            SaveToMapStats();
            return true;
        }

        public static void ApplyVassalActionDelta(int prestigeDelta, int stressDelta, string chronicleZh, string chronicleEn)
        {
            Actor ruler = GetPlayerRuler();
            if (ruler == null || CK3MapReplaySystem.IsReplaying || SmoothLoader.isLoading()) return;
            _prestige = Mathf.Clamp(_prestige + prestigeDelta, 0, 99999);
            _stress = Mathf.Clamp(_stress + stressDelta, 0, 100);
            SyncStatsToActor(ruler);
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
            _world = null;
            _realm = null;
            _ruler = null;
            _acting = false;
            _playerKingdomId = -1;
            _playerActorId = -1;
            _lastRulerName = string.Empty;
            _lastRulerKills = 0;
            _reignStartYear = 0;
            _prestige = 120;
            _stress = 12;
            _lifestyle = LordLifestyle.Martial;
            _rulerLeadsArmy = false;
            _selectedArmyId = -1;
            _inspectedForeignKingdomId = -1;
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            ArmyOrders.Clear();
            Chronicle.Clear();
            _lastTickYear = -1;
            _nextEventYear = -1;
            _lastEventId = -1;
            LastYearReportZh = string.Empty;
            _snapKingdomId = -1L;
        }

        public static void OnWorldReady()
        {
            OnWorldCleared();
            _world = World.world?.map_stats;
            TryLoadFromMapStats();
        }

        public static Kingdom GetPlayerKingdom()
        {
            if (!_active || _playerKingdomId <= 0 || World.world == null || !ReferenceEquals(_world, World.world.map_stats))
                return null;
            return CK3CourtAuthority.Live(_realm) && _realm.id == _playerKingdomId ? _realm : null;
        }

        public static Actor GetPlayerRuler()
        {
            Actor ruler = CK3CourtAuthority.Ruler(GetPlayerKingdom());
            return ruler != null && ruler == _ruler && ruler.id == _playerActorId ? ruler : null;
        }

        // F5 is also available with institutions disabled. Ordinary pause
        // allows rulings, whereas loading and historical replay do not.
        private static bool InteractiveWorld()
        {
            return TabletopConfig.Enabled && !CK3NativeEngine.IsActive && !SmoothLoader.isLoading() &&
                !CK3MapReplaySystem.IsReplaying && World.world != null && World.world.map_stats != null &&
                World.world.kingdoms != null && World.world.units != null;
        }

        private static bool CurrentLord(Kingdom k, Actor ruler)
        {
            return InteractiveWorld() && k != null && k == GetPlayerKingdom() && ruler != null && ruler == GetPlayerRuler();
        }

        public static void ToggleLordMode()
        {
            if (_acting || !InteractiveWorld()) return;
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
            if (_acting) return;
            _active = false;
            _selectedArmyId = -1;
            _playerKingdomId = -1;
            _playerActorId = -1;
            _realm = null;
            _ruler = null;
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            ArmyOrders.Clear();
            SaveToMapStats();
            ShowToast(CK3InstitutionSystem.L("已退出领主扮演模式，恢复自由观察", "Exited Lord Play Mode"));
        }

        private static void EnterLordModeShell()
        {
            // Keep WorldBox's 2D pixel units visible in Lord Mode (user preference: never auto-hide units!)
            _world = World.world.map_stats;
            _active = true;
        }

        public static void AssumeControlOfKingdom(Kingdom k)
        {
            if (_acting || !InteractiveWorld() || !CK3CourtAuthority.Live(k)) return;
            if (_active && ReferenceEquals(_world, World.world.map_stats) && _realm == k && _playerKingdomId == k.id)
            {
                Tick();
                return;
            }

            EnterLordModeShell();
            _realm = k;
            _playerKingdomId = k.id;
            _selectedArmyId = -1;
            _inspectedForeignKingdomId = -1;
            ArmyOrders.Clear();
            ActiveEvent = null;
            ActiveSuccessionCard = null;

            int curYear = Date.getCurrentYear();
            _reignStartYear = curYear;
            _lastTickYear = curYear;
            _lastEventId = -1;
            _nextEventYear = curYear + 3;

            Actor ruler = _ruler = CK3CourtAuthority.Ruler(k);
            if (ruler != null)
            {
                _playerActorId = ruler.id;
                _lastRulerName = ruler.getName();
                _lastRulerKills = ruler.data != null ? ruler.data.kills : 0;
                ruler.data.get("ck3_prestige", out int savedP, 150);
                ruler.data.get("ck3_stress", out int savedS, 12);
                _prestige = Mathf.Clamp(savedP, 0, 99999);
                _stress = Mathf.Clamp(savedS, 0, 100);

                // Grant the opening allowance once, only after a verified credit.
                ruler.data.get("ck3_starting_purse", out int funded, 0);
                if (funded == 0)
                {
                    _acting = true;
                    try
                    {
                        if (ruler.money >= 120 || TryChangePurse(k, ruler, 120 - ruler.money, out _))
                            ruler.data.set("ck3_starting_purse", 1);
                    }
                    finally { _acting = false; }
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
            TryDismissSuccessionCard(ActiveSuccessionCard, out _);
        }

        internal static bool TryDismissSuccessionCard(LordSuccessionCard expected, out string msg)
        {
            if (_acting || expected == null || !ReferenceEquals(expected, ActiveSuccessionCard) ||
                !CurrentLord(_realm, _ruler))
            {
                msg = CK3InstitutionSystem.L("继位情况已变，请核对在位君主。", "The succession notice is no longer current.");
                return false;
            }
            ActiveSuccessionCard = null;
            SaveToMapStats();
            msg = CK3InstitutionSystem.L("继位诏书已宣读。", "The succession was proclaimed.");
            return true;
        }

        public static void ResolveEventChoice(int choiceIndex)
        {
            TryResolveEventChoice(ActiveEvent, choiceIndex, out string msg);
            ShowToast(msg);
        }

        internal static bool TryResolveEventChoice(LordNarrativeEvent expected, int choiceIndex, out string msg)
        {
            Kingdom realm = _realm;
            Actor ruler = _ruler;
            if (_acting || expected == null || !ReferenceEquals(expected, ActiveEvent) ||
                ActiveSuccessionCard != null || !CurrentLord(realm, ruler))
            {
                msg = CK3InstitutionSystem.L("此议已不在当前君主案前。", "This ruler cannot decide that case.");
                return false;
            }
            if (choiceIndex == -1)
            {
                ActiveEvent = null;
                SaveToMapStats();
                msg = CK3InstitutionSystem.L("本次提议作罢，未动用私库。", "Declined without spending any gold.");
                return true;
            }
            LordEventEffect terms = CK3LordEventRules.Offer(expected.EventId, choiceIndex);
            if (terms == null || expected.Choices == null || choiceIndex >= expected.Choices.Count ||
                expected.Choices[choiceIndex]?.Terms != terms)
            {
                msg = CK3InstitutionSystem.L("无效的裁决选项。", "Invalid choice.");
                return false;
            }
            if (ruler.money < terms.Cost)
            {
                msg = CK3InstitutionSystem.L("本议需 " + terms.Cost + " 金，私库现有 " + ruler.money + " 金。",
                    "Need " + terms.Cost + " gold. The purse holds " + ruler.money + ".");
                return false;
            }

            _acting = true;
            try
            {
                if (terms.Recruits > 0)
                {
                    if (!TryMuster(realm, ruler, expected.RecruitingCapital, expected.CapitalId,
                        terms.Recruits, terms.Cost, out _, out msg)) return false;
                }
                else if (!TryApplyTerms(realm, ruler, terms, out msg)) return false;

                ActiveEvent = null;
                SyncStatsToActor(ruler);
                SaveToMapStats();
                AddChronicle(CK3InstitutionSystem.L(expected.TitleZh, expected.TitleEn) + " · " + msg);
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return true;
            }
            finally { _acting = false; }
        }

        // Native spendMoney and addMoney update ActorData before the effect
        // accesses current_tile. A failed effect must not leave a debit behind.
        private static bool TryChangePurse(Kingdom k, Actor ruler, int delta, out string msg)
        {
            msg = string.Empty;
            if (delta == 0) return true;
            if (ruler.current_tile == null || ruler.current_tile.zone == null)
            {
                msg = CK3InstitutionSystem.L("君主所在位置尚未确定，私库未动。", "Ruler location unavailable. No gold changed hands.");
                return false;
            }
            var purse = ruler.data;
            int before = purse.money;
            if (delta < 0 && before < -delta)
            {
                msg = CK3InstitutionSystem.L("私库不足，需 " + -delta + " 金。", "The ruler needs " + -delta + " gold.");
                return false;
            }
            if (before + delta >= 0 && before + delta <= 99999)
            {
                try
                {
                    if (delta < 0) ruler.spendMoney(-delta);
                    else ruler.addMoney(delta);
                    if (purse.money == before + delta && CurrentLord(k, ruler) && ruler.data == purse) return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Lord treasury transfer failed: " + ex.Message);
                }
                purse.money = before;
            }
            msg = CK3InstitutionSystem.L("交割未能完成，私库余额不变。", "Payment failed. The original balance was restored.");
            return false;
        }

        private static bool TryApplyTerms(Kingdom k, Actor ruler, LordEventEffect terms, out string msg)
        {
            var purse = ruler.data;
            int gold = purse.money;
            int health = ruler.getHealth();
            int mandate = CK3UrgentDecision.Mandate(k);
            LordEventDelta delta = terms.Project(gold, _prestige, _stress, mandate, health, ruler.getMaxHealth());
            bool tryTrait = terms.Trait != null && !ruler.hasTrait(terms.Trait);
            msg = CK3InstitutionSystem.L("该选项已无可得收益，未扣费。请另择一项或作罢。",
                "This choice offers no further benefit. Choose another option or decline.");
            if (!delta.BenefitsRuler && !tryTrait) return false;
            if (!TryChangePurse(k, ruler, delta.Gold, out msg)) return false;

            bool applied = false, addedTrait = false;
            try
            {
                if (delta.Health > 0) ruler.setHealth(health + delta.Health);
                if (tryTrait)
                {
                    addedTrait = ruler.addTrait(terms.Trait, false) && ruler.hasTrait(terms.Trait);
                    if (addedTrait) ruler.setStatsDirty();
                }
                if (!CurrentLord(k, ruler) || ruler.data != purse ||
                    (delta.Health > 0 && ruler.getHealth() != health + delta.Health))
                {
                    msg = CK3InstitutionSystem.L("未能施行，私库余额不变。", "The order failed. No gold was spent.");
                    return false;
                }
                if (delta.Mandate != 0) delta.Mandate = CK3UrgentDecision.AdjustMandate(k, delta.Mandate);
                if (!delta.BenefitsRuler && !addedTrait)
                {
                    msg = CK3InstitutionSystem.L("已达上限，私库余额不变。", "The benefit is already at its limit. No gold spent.");
                    return false;
                }
                _prestige += delta.Prestige;
                _stress += delta.Stress;
                applied = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Lord event effect failed: " + ex.Message);
                msg = CK3InstitutionSystem.L("未能施行，私库余额不变。", "The order failed. No gold was spent.");
                return false;
            }
            finally
            {
                if (!applied)
                {
                    purse.money = gold;
                    if (delta.Health > 0 && ruler.data == purse && ruler.isAlive()) purse.health = health;
                    if (tryTrait && ruler.data == purse && ruler.hasTrait(terms.Trait)) ruler.removeTrait(terms.Trait);
                }
            }
            msg = CK3InstitutionSystem.L(Describe(terms, true, delta, addedTrait), Describe(terms, false, delta, addedTrait));
            return true;
        }

        // =====================================================================
        // Slow Tick: Succession Watch, Yearly Lifestyle/Economy, Narrative Events, Order Tracking
        // =====================================================================

        public static void Tick()
        {
            if (_acting || !_active || !InteractiveWorld() || !ReferenceEquals(_world, World.world.map_stats)) return;
            Kingdom k = GetPlayerKingdom();
            if (k == null)
            {
                // Keep the realm picker available after annexation. A reused
                // numeric ID cannot inherit the old orders or personal cases.
                if (_playerKingdomId > 0)
                {
                    _realm = null;
                    _ruler = null;
                    _playerKingdomId = _playerActorId = _selectedArmyId = -1;
                    ActiveEvent = null;
                    ActiveSuccessionCard = null;
                    ArmyOrders.Clear();
                    SaveToMapStats();
                }
                return;
            }
            _realm = k;
            int year = Date.getCurrentYear();
            Actor curKing = CK3CourtAuthority.Ruler(k);
            if (curKing == null)
            {
                // Keep the previous ruler's identity for the eventual notice,
                // but never ask a regency to pay for that ruler's private orders.
                _ruler = null;
                if (ActiveEvent != null || ActiveSuccessionCard != null)
                {
                    ActiveEvent = null;
                    ActiveSuccessionCard = null;
                    SaveToMapStats();
                }
                return;
            }
            if (curKing.id != _playerActorId || (_ruler != null && _ruler != curKing))
            {
                bool succeeding = _playerActorId > 0;
                ActiveEvent = null;
                ActiveSuccessionCard = null;
                if (succeeding)
                {
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    ActiveSuccessionCard = new LordSuccessionCard
                    {
                        OldRulerName = string.IsNullOrEmpty(_lastRulerName) ? CK3InstitutionSystem.L("前任君主", "Predecessor") : _lastRulerName,
                        ReignYears = Math.Max(1, year - _reignStartYear),
                        OldKills = _lastRulerKills,
                        NewRulerName = curKing.getName(),
                        RealmTitle = info != null ? CK3InstitutionSystem.ComposeTitle(k.name, info.Tier) : k.name,
                        GovLabel = info != null ? CK3InstitutionSystem.GovLabel(info.Gov) : string.Empty
                    };
                    _stress = Math.Max(0, _stress - 15);
                    _prestige = Math.Max(80, _prestige / 2);
                }
                _ruler = curKing;
                _playerActorId = curKing.id;
                _lastRulerName = curKing.getName();
                _lastRulerKills = curKing.data.kills;
                _reignStartYear = year;
                _nextEventYear = year + 3;
                SyncStatsToActor(curKing);
                SaveToMapStats();
                if (succeeding)
                {
                    string notice = CK3InstitutionSystem.L(_lastRulerName + " 继位，承掌 " + k.name + "。",
                        _lastRulerName + " succeeded to the throne of " + k.name + ".");
                    AddChronicle(notice);
                    TriggerCriticalAutoPause(notice);
                }
            }
            else
            {
                _ruler = curKing;
                _lastRulerName = curKing.getName();
                _lastRulerKills = curKing.data.kills;
            }

            UpdateActiveArmyOrders(k);
            if (_lastTickYear < 0) _lastTickYear = year;
            if (year > _lastTickYear)
            {
                _lastTickYear = year;
                _acting = true;
                try { OnNewGameYear(k, curKing, year); }
                finally { _acting = false; }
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
                TryChangePurse(k, ruler, Math.Max(0, Math.Min(yearlyGold, 99999 - ruler.money)), out _);
                if (!CurrentLord(k, ruler)) return;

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

        private static bool CanOpenCourt(Kingdom k)
        {
            return TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready && InteractiveWorld() &&
                (_active ? CurrentLord(k, _ruler) : CK3CourtAuthority.Live(k));
        }

        public static List<HelmInboxItem> GetPendingHelmItems(Kingdom k)
        {
            List<HelmInboxItem> items = new List<HelmInboxItem>(8);
            if (!CK3CourtAuthority.Live(k)) return items;
            bool court = CanOpenCourt(k);
            if (court && _active && ActiveSuccessionCard != null)
            {
                LordSuccessionCard card = ActiveSuccessionCard;
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = CK3InstitutionSystem.L("新君继位 · " + card.NewRulerName, "Succession · " + card.NewRulerName),
                    Consequence = CK3InstitutionSystem.L("查看前任治绩，宣读继位诏书。", "Review the last reign and proclaim succession."),
                    Action = delegate { if (ActiveSuccessionCard == card && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }
            if (court && _active && ActiveEvent != null)
            {
                LordNarrativeEvent story = ActiveEvent;
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = CK3InstitutionSystem.L(story.TitleZh, story.TitleEn),
                    Consequence = CK3InstitutionSystem.L("查阅提议与私库开支。", "Review the proposal and its cost."),
                    Action = delegate { if (ActiveEvent == story && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }

            // 1. [0 红急] 敌国战书待裁决
            WarUltimatum ult = CK3WarSystem.PendingPlayerUltimatum;
            if (court && ult != null && ult.TargetId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("战书：{0} 要求{1}", "Ultimatum: {0} demands {1}"), ult.SenderName, ult.DemandSummaryZh),
                    Consequence = CK3InstitutionSystem.L("接受条件后，对方十年内不得向本国宣战。拒绝则迎战。",
                        "Accept for ten years of protection against the sender, or reject and face war."),
                    Action = delegate { if (ult == CK3WarSystem.PendingPlayerUltimatum && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }

            // 1b. [0 红急] 封建派系最后通牒
            PendingFactionUltimatum fUlt = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (court && fUlt != null && fUlt.LiegeId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("派系通牒：{0}（军力比 {1:P0}）", "Faction Ultimatum: {0} ({1:P0})"), fUlt.FactionName, fUlt.PowerRatio),
                    Consequence = fUlt.ArrestFailed ? CK3InstitutionSystem.L("逮捕失手，再试会引发内战。",
                        "The arrest failed. Retrying leads to civil war.") : fUlt.DemandSummaryZh,
                    Action = delegate { if (fUlt == CK3TributarySystem.ActivePlayerFactionUltimatum && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }

            // 1c. [0 红急] 天下大乱
            int chaosBoiling, chaosTotal;
            if (court && CK3UprisingEventSystem.IsRealmInGrandChaos(k, out chaosBoiling, out chaosTotal))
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
            if (court && hChoice != null && hChoice.HolderKingdomId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("挟天子抉择：奉迎 {0} 天子「{1}」", "Hostage Emperor: Seize {0}'s {1}"), hChoice.PuppetKingdomName, hChoice.PuppetEmperorName),
                    Consequence = CK3InstitutionSystem.L("奉迎即停战，天命最多增加 18。放弃后按原战分继续。", "Accept for peace and up to 18 Mandate. Decline to resume normal warscore rules."),
                    Action = delegate { if (hChoice == CK3CourtDramaSystem.PendingPlayerHostageChoice && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }

            // 1e. [0 红急] 权臣朝局危机
            CourtCrisisEvent cCrisis = CK3CourtDramaSystem.PendingPlayerCourtCrisis;
            if (court && cCrisis != null && cCrisis.KingdomId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("朝局危机：权臣「{0}」图谋政变", "Court Crisis: {0} Plotting Coup"), cCrisis.PlotterName),
                    Consequence = CK3InstitutionSystem.L("须决断封赏拉拢、削夺兵权或先下手处决", "Choose a reward, dismissal or execution"),
                    Action = delegate { if (cCrisis == CK3CourtDramaSystem.PendingPlayerCourtCrisis && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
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
            if (court && up != null && up.KingdomId == k.id)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 0,
                    Title = string.Format(CK3InstitutionSystem.L("起义急报：{0}（动荡 {1}）", "Uprising: {0} (Unrest {1})"), up.CityName, up.UnrestScore),
                    Consequence = up.IntrigueFailed ? CK3InstitutionSystem.L("离间已败露，再试必将激起反抗。",
                        "The plot was exposed. A second attempt will provoke a revolt.") :
                        CK3InstitutionSystem.L("怀柔需 35 金，私库不足时改扣 6 天命。" + (_active ? "离间需 30 威望。" : string.Empty),
                            "Relief costs 35 gold or, if short, 6 Mandate." + (_active ? " Intrigue needs 30 Prestige." : string.Empty)),
                    Action = delegate { if (up == CK3UprisingEventSystem.PendingEvent && CanOpenCourt(k)) CK3CourtWindow.Open(k); }
                });
            }

            int petitions = court
                ? CK3CourtDocket.PendingCount(k) : 0;
            if (petitions > 0)
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = CK3InstitutionSystem.L("听讼待批 " + petitions + " 件", petitions + " petitions"),
                    Consequence = CK3InstitutionSystem.L("可查原委和期限，逾期将失信于民。", "Hear petitions before their deadlines."),
                    Action = delegate { if (CanOpenCourt(k)) CK3CourtWindow.OpenPetitions(k); }
                });

            // 3. [0/2] 可强制胜利或危急的战争
            foreach (War w in k.getWars())
            {
                if (w == null || !w.isAlive() || w.hasEnded() || w.isTotalWar() ||
                    CK3CourtDramaSystem.AwaitsHostageDecision(w)) continue;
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
            List<CaptiveRecord> capList = court ? CK3CourtDramaSystem.GetCaptivesOf(k) : null;
            if (capList != null && capList.Count > 0)
            {
                items.Add(new HelmInboxItem
                {
                    Urgency = 1,
                    Title = string.Format(CK3InstitutionSystem.L("天牢俘虏：{0} 人待处置", "Royal Dungeon: {0} Captives"), capList.Count),
                    Consequence = CK3InstitutionSystem.L("可勒索赎金、招降效力、明正典刑或仁德释还", "Ransom, Recruit, Execute, or Release captives"),
                    Action = delegate { if (CanOpenCourt(k)) CK3CourtWindow.OpenCaptives(k); }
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
            Kingdom k = GetPlayerKingdom();
            if (k == null || (uint)decisionId >= DecisionDates.Length) return 0;
            k.data.get(DecisionDates[decisionId], out int last, -999);
            int year = Date.getCurrentYear();
            if (last < 0 || last > year) return 0;
            return Math.Max(0, DecisionIntervals[decisionId] - (year - last));
        }

        public static bool ExecuteDecision(int decisionId)
        {
            Kingdom k = GetPlayerKingdom();
            Actor ruler = GetPlayerRuler();
            if (_acting || (uint)decisionId >= DecisionDates.Length || !CurrentLord(k, ruler)) return false;
            _acting = true;
            try { return ExecuteDecision(k, ruler, decisionId); }
            finally { _acting = false; }
        }

        private static bool ExecuteDecision(Kingdom k, Actor ruler, int decisionId)
        {
            int cd = GetDecisionCooldownLeft(decisionId);
            if (cd > 0)
            {
                ShowToast(CK3InstitutionSystem.L("决议冷却中（剩余 " + cd + " 年）", "On cooldown (" + cd + "y left)"));
                return false;
            }

            int y = Date.getCurrentYear();

            switch (decisionId)
            {
                case 0: // Feast
                case 1: // Hunt
                case 2: // Grand Tour
                {
                    if (!TryApplyTerms(k, ruler, PaidDecisions[decisionId], out string result))
                    {
                        ShowToast(result);
                        return false;
                    }
                    string title = decisionId == 0 ? CK3InstitutionSystem.L("盛大宴会", "Grand Feast") :
                        decisionId == 1 ? CK3InstitutionSystem.L("皇家围猎", "Royal Hunt") :
                        CK3InstitutionSystem.L("巡幸疆域", "Grand Tour");
                    AddChronicle(title + " · " + result);
                    ShowToast(title + " · " + result);
                    break;
                }
                case 3: // 宫廷联姻 / 求嗣 (Marriage / Seek Heir)
                {
                    if (!ruler.isAdult())
                    {
                        ShowToast(CK3InstitutionSystem.L("君主尚未成年。", "The ruler has not come of age."));
                        return false;
                    }
                    if (ruler.lover == null || !ruler.lover.isAlive())
                    {
                        Actor spouse = FindBestSpouse(k, ruler);
                        if (spouse != null)
                        {
                            ruler.setLover(spouse);
                            spouse.setLover(ruler);
                            if (ruler.lover != spouse || spouse.lover != ruler)
                            {
                                ShowToast(CK3InstitutionSystem.L("婚约未成，未计冷却。", "No marriage was made. No cooldown applied."));
                                return false;
                            }
                            _prestige += 40;
                            _stress = Mathf.Clamp(_stress - 12, 0, 100);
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
                        Actor spouse = ruler.lover;
                        if (spouse.data == null || spouse.isRekt() || !spouse.isAdult() || spouse.lover != ruler ||
                            World.world.units.get(spouse.id) != spouse)
                        {
                            ShowToast(CK3InstitutionSystem.L("配偶已变更或不在世，未计冷却。", "The marriage is no longer valid. No cooldown applied."));
                            return false;
                        }
                        City capital = k.capital;
                        if (capital != null && (capital.isRekt() || !capital.isAlive() || capital.kingdom != k)) capital = null;
                        WorldTile birthTile = ruler.current_tile ?? capital?.getTile();
                        Actor baby = birthTile == null ? null :
                            BabyMaker.makeBaby(ruler, spouse, ActorSex.None, false, 0, birthTile, true, true);
                        if (baby == null)
                        {
                            ShowToast(CK3InstitutionSystem.L("此次未得子嗣，未计冷却。", "No child was born. No cooldown applied."));
                            return false;
                        }
                        if (ruler.clan != null) baby.setClan(ruler.clan);
                        if (capital != null) baby.joinCity(capital);
                        baby.setKingdom(k);
                        _prestige += 50;
                        _stress = Mathf.Clamp(_stress - 15, 0, 100);
                        AddChronicle(CK3InstitutionSystem.L("皇室添丁：" + baby.getName() + " 诞生。",
                            "A royal child was born, " + baby.getName() + "."));
                        ShowToast(CK3InstitutionSystem.L("皇室添丁：" + baby.getName(), "Royal birth: " + baby.getName()));
                    }
                    break;
                }
                case 4: // 招募禁卫近卫 (Muster Royal Guards)
                {
                    City city = k.capital;
                    if (!TryMuster(k, ruler, city, city?.id ?? 0, 12, 50, out _, out string result))
                    {
                        ShowToast(result);
                        return false;
                    }
                    _selectedArmyId = city.army.id;
                    if (_rulerLeadsArmy) city.army.setCaptain(ruler, false);
                    AddChronicle(result);
                    ShowToast(result);
                    break;
                }
                case 5: // 颁布王室法典 (Royal Decree)
                {
                    int costPrestige = 120;
                    if (_prestige < costPrestige) { ShowToast(CK3InstitutionSystem.L("威望不足（需 120 威望）", "Need 120 Prestige")); return false; }
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    if (info != null && info.CrownAuth < 3)
                    {
                        int target = info.CrownAuth + 1;
                        CK3InstitutionSystem.GodSetCrownAuthority(k, target);
                        if (info.CrownAuth != target)
                        {
                            ShowToast(CK3InstitutionSystem.L("王权未能提升，未耗威望。", "Crown authority was unchanged. No prestige spent."));
                            return false;
                        }
                        AddChronicle(CK3InstitutionSystem.L("颁布王室新典：王权提升至 Lv." + (info.CrownAuth) + "！",
                            "Enacted Royal Decree: Crown Authority raised to Lv." + (info.CrownAuth) + "!"));
                        ShowToast(CK3InstitutionSystem.L("王室法典生效：王权提升！", "Royal Decree: Crown Authority Raised!"));
                    }
                    else
                    {
                        int gain = CK3UrgentDecision.AdjustMandate(k, 18);
                        if (gain <= 0)
                        {
                            ShowToast(CK3InstitutionSystem.L("天命已满，未耗威望。", "Mandate is at its limit. No prestige spent."));
                            return false;
                        }
                        string result = CK3InstitutionSystem.L("盛世法典 · 天命 +" + gain, "Imperial Code · Mandate +" + gain);
                        AddChronicle(result);
                        ShowToast(result);
                    }
                    _prestige -= costPrestige;
                    break;
                }
            }

            _prestige = Mathf.Clamp(_prestige, 0, 99999);
            k.data.set(DecisionDates[decisionId], y);
            SyncStatsToActor(ruler);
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
            return pk != null && a != null && a.isAlive() && a.getKingdom() == pk;
        }

        public static bool TryGetArmyOrder(long armyId, out ArmyOrderState order)
        {
            return ArmyOrders.TryGetValue(armyId, out order);
        }

        public static int RallyAllArmies()
        {
            Kingdom k = GetPlayerKingdom();
            Actor ruler = GetPlayerRuler();
            if (_acting || !CurrentLord(k, ruler) || k.capital == null || k.capital.isRekt()) return 0;
            _acting = true;
            try { return RallyAllArmies(k, ruler); }
            finally { _acting = false; }
        }

        private static int RallyAllArmies(Kingdom k, Actor ruler)
        {
            WorldTile rallyTile = k.capital.getTile();
            if (rallyTile == null) return 0;

            int rallied = 0;
            bool hasArmy = false;
            long firstArmyId = -1;
            List<City> cities = k.cities;
            if (cities != null)
            {
                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (c == null || c.isRekt() || !c.isAlive() || c.kingdom != k ||
                        World.world.cities == null || World.world.cities.get(c.id) != c) continue;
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
                    if (OwnArmy(k, c, a) && HasAssignedSoldier(c, a))
                    {
                        hasArmy = true;
                        if (!IssueMarchOrder(a.id, rallyTile, silent: true)) continue;
                        if (firstArmyId < 0) firstArmyId = a.id;
                        rallied++;
                    }
                }
            }

            // Keep the free opening levy for unarmed realms, drawing its
            // soldiers and first captain from the actual capital population.
            if (!hasArmy)
            {
                City capital = k.capital;
                if (!TryMuster(k, ruler, capital, capital.id, 10, 0, out _, out string result))
                {
                    ShowToast(result);
                    return 0;
                }
                _selectedArmyId = capital.army.id;
                if (_rulerLeadsArmy) capital.army.setCaptain(ruler, false);
                ShowToast(result);
                return 1;
            }

            if (firstArmyId > 0) _selectedArmyId = firstArmyId;
            if (rallied > 0)
            {
                ShowToast(CK3InstitutionSystem.L("已集结 " + rallied + " 支王师！右键任意陆地或敌城即可指挥行军攻城！",
                    "Rallied " + rallied + " royal armies! Right-click any land or enemy city to march!"));
            }
            else
            {
                ShowToast(CK3InstitutionSystem.L("已有军团，但当前无法集结。", "Your existing armies could not rally."));
            }
            return rallied;
        }

        public static bool IssueMarchOrder(long armyId, WorldTile targetTile, bool silent = false)
        {
            if (targetTile == null || World.world == null || World.world.armies == null) return false;
            Army army = World.world.armies.get(armyId);
            if (!IsPlayerArmy(army)) return false;

            City city = army.getCity();
            if (city == null || city.isRekt()) return false;

            Kingdom pk = GetPlayerKingdom();
            City enemyCity = (targetTile.zone != null && targetTile.zone.city != null &&
                              targetTile.zone.city.kingdom != null && targetTile.zone.city.kingdom.isEnemy(pk))
                ? targetTile.zone.city
                : null;

            ArmyOrderState ord = new ArmyOrderState
            {
                ArmyId = armyId,
                TargetX = targetTile.x,
                TargetY = targetTile.y,
                TargetCityId = enemyCity != null ? enemyCity.id : -1,
                IssuedTime = Time.unscaledTime
            };
            ArmyOrders[armyId] = ord;

            // Immediately push into native WorldBox City order + Captain task for zero-latency march!
            city.target_attack_zone = targetTile.zone;
            city.target_attack_city = enemyCity;

            Actor cap = army.getCaptain();
            if (cap == null && army.units != null && army.units.Count > 0)
            {
                cap = army.units[0];
                if (cap != null && cap.isAlive()) army.setCaptain(cap, false);
            }
            if (cap != null && cap.isAlive())
            {
                cap.cancelAllBeh();
                cap.goTo(targetTile);
                cap.setTask("warrior_army_leader_move_to_attack_target", true, false, true);
            }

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
            ArmyOrders.Remove(armyId);
            if (World.world != null && World.world.armies != null)
            {
                Army a = World.world.armies.get(armyId);
                if (a != null && a.getCity() != null)
                {
                    a.getCity().target_attack_zone = null;
                    a.getCity().target_attack_city = null;
                }
            }
        }

        /// <summary>Called from CK3LordArmyPatches (Harmony Prefix on CityBehCheckAttackZone.execute).</summary>
        public static bool TryMaintainManualOrder(City pCity)
        {
            if (pCity == null || !pCity.hasArmy()) return false;
            Army army = pCity.army;
            if (army == null || !army.isAlive()) return false;

            ArmyOrderState ord;
            if (!ArmyOrders.TryGetValue(army.id, out ord)) return false;

            WorldTile tile = World.world.GetTile(ord.TargetX, ord.TargetY);
            if (tile == null || tile.zone == null)
            {
                ArmyOrders.Remove(army.id);
                return false;
            }

            pCity.target_attack_zone = tile.zone;
            City enemyCity = (tile.zone.city != null && tile.zone.city.kingdom != null && tile.zone.city.kingdom.isEnemy(pCity.kingdom))
                ? tile.zone.city
                : null;
            pCity.target_attack_city = enemyCity;
            return true;
        }

        private static void UpdateActiveArmyOrders(Kingdom pk)
        {
            if (ArmyOrders.Count == 0 || World.world == null || World.world.armies == null) return;
            StaleOrderScratch.Clear();

            foreach (KeyValuePair<long, ArmyOrderState> kv in ArmyOrders)
            {
                Army a = World.world.armies.get(kv.Key);
                if (a == null || !a.isAlive() || a.getKingdom() != pk || a.units == null || a.units.Count == 0)
                {
                    StaleOrderScratch.Add(kv.Key);
                    continue;
                }

                WorldTile targetTile = World.world.GetTile(kv.Value.TargetX, kv.Value.TargetY);
                if (targetTile == null)
                {
                    StaleOrderScratch.Add(kv.Key);
                    continue;
                }

                bool isEnemySiege = targetTile.zone != null && targetTile.zone.city != null &&
                                    targetTile.zone.city.kingdom != null && targetTile.zone.city.kingdom.isEnemy(pk);

                Actor cap = a.getCaptain();
                if (cap != null && cap.isAlive())
                {
                    float dx = cap.current_position.x - kv.Value.TargetX;
                    float dy = cap.current_position.y - kv.Value.TargetY;
                    if (!isEnemySiege && (dx * dx + dy * dy) <= 36.0f)
                    {
                        StaleOrderScratch.Add(kv.Key);
                        if (a.getCity() != null)
                        {
                            a.getCity().target_attack_zone = null;
                            a.getCity().target_attack_city = null;
                        }
                    }
                }
            }

            for (int i = 0; i < StaleOrderScratch.Count; i++)
            {
                ArmyOrders.Remove(StaleOrderScratch[i]);
            }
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
            if (!CurrentLord(k, ruler) || ActiveEvent != null || ActiveSuccessionCard != null) return;
            bool atWar = k.hasEnemies();
            bool cold = CK3EraAtmosphereController.Instance != null && CK3EraAtmosphereController.Instance.SnowAmount > 0.35f;
            bool boats = k.countBoats() > 0;
            bool canRecruit = k.capital?.data != null && CanMuster(k, k.capital, k.capital.id, out _);
            int mandate = CK3UrgentDecision.Mandate(k);
            var pool = new List<int>(24);
            for (int i = 0; i < CK3LordEventRules.Count; i++)
            {
                int weight = CK3LordEventRules.Weight(i, _lastEventId, atWar, cold, boats, canRecruit, _stress, mandate);
                for (int j = 0; j < weight; j++) pool.Add(i);
            }
            if (pool.Count == 0) return;
            _lastEventId = pool[UnityEngine.Random.Range(0, pool.Count)];
            ActiveEvent = BuildNarrativeEvent(_lastEventId, k, ruler);
        }

        private static LordNarrativeEvent BuildNarrativeEvent(int id, Kingdom k, Actor ruler)
        {
            if (id < 0 || id >= CK3LordEventRules.Count || k == null || ruler == null) return null;
            string rName = k.name;
            string kingName = ruler.getName() ?? rName;
            City capital = CK3LordEventRules.NeedsCapital(id) ? k.capital : null;
            var ev = new LordNarrativeEvent
            {
                EventId = id,
                IssuedYear = Date.getCurrentYear(),
                CapitalId = capital != null && capital.data != null ? capital.id : 0,
                RecruitingCapital = capital
            };

            switch (id)
            {
                case 0:
                    ev.TitleZh = "军前请战·边关急报"; ev.TitleEn = "War Council at the Frontier";
                    ev.BodyZh = rName + " 战云密布，先锋大将入帐请命：愿率死士夜袭敌营，或加固壁垒以待援军。";
                    ev.BodyEn = "Your vanguard commander asks permission for a daring night raid or a disciplined fortification.";
                    AddChoice(ev, "准许夜袭", "Authorize the raid");
                    AddChoice(ev, "拨银加固壁垒", "Fortify the camp");
                    break;
                case 1:
                    ev.TitleZh = "凯旋献俘·论功行赏"; ev.TitleEn = "Triumphal Spoils";
                    ev.BodyZh = "前线捷报频传，缴获大批甲胄粮草。群臣期盼 " + kingName + " 颁旨定夺战利品归属。";
                    ev.BodyEn = "Captured war spoils arrive at court. How shall you distribute the triumph?";
                    AddChoice(ev, "论功赏军", "Reward the troops");
                    AddChoice(ev, "收归内库", "Replenish the treasury");
                    break;
                case 2:
                    ev.TitleZh = "夜阑忧国·心神俱疲"; ev.TitleEn = "Sleepless Nights of Rule";
                    ev.BodyZh = "案牍堆积如山，烛火摇曳。近侍见 " + kingName + " 眉头紧锁，劝请暂歇朝政。";
                    ev.BodyEn = "Stacks of decrees weigh heavily on your mind as the palace candles burn low.";
                    AddChoice(ev, "微服游园听琴", "Rest in the gardens");
                    AddChoice(ev, "秉烛批阅奏章", "Work through the night");
                    break;
                case 3:
                    ev.TitleZh = "边郡上书·暗流涌动"; ev.TitleEn = "Murmurs Among the Magnates";
                    ev.BodyZh = "乡绅联名上书，称岁赋繁重，请朝廷出资分担军役。朝堂一时争论不休。";
                    ev.BodyEn = "Several provincial magnates petition for lighter levies, testing your authority.";
                    AddChoice(ev, "拨款安抚边郡", "Relieve the provinces");
                    AddChoice(ev, "严词驳回", "Rebuke the petitioners");
                    break;
                case 4:
                    ev.TitleZh = "丝路商团·异域贡宝"; ev.TitleEn = "Caravan from Distant Realms";
                    ev.BodyZh = "一支满载香料、锦缎与奇书的远方商队抵达 " + rName + " 首都，请求特许通商。";
                    ev.BodyEn = "A wealthy merchant caravan carrying silks and rare manuscripts seeks a royal charter.";
                    AddChoice(ev, "收税发给通关文牒", "Tax the caravan");
                    AddChoice(ev, "购藏异域典籍", "Buy rare manuscripts");
                    break;
                case 5:
                    ev.TitleZh = "开科取士·寒门英才"; ev.TitleEn = "A Brilliant Scholar at Court";
                    ev.BodyZh = "殿试中一位寒门士子策论针砭时弊、条理分明，令主考官惊叹不已。";
                    ev.BodyEn = "A common-born scholar dazzles the court examiners with visionary statecraft.";
                    AddChoice(ev, "赐座中枢议政", "Hear the scholar's advice");
                    AddChoice(ev, "派往州郡查账", "Audit provincial taxes");
                    break;
                case 6:
                    ev.TitleZh = "五谷丰登·祥瑞呈献"; ev.TitleEn = "Bountiful Harvest";
                    ev.BodyZh = "今年风调雨顺，田畴金浪翻涌，地方官献上嘉禾称颂圣明。";
                    ev.BodyEn = "Golden fields yield an extraordinary harvest across your provinces.";
                    AddChoice(ev, "开仓与民同乐", "Share the harvest");
                    AddChoice(ev, "变卖贡粮充实私库", "Sell the grain tribute");
                    break;
                case 7:
                    ev.TitleZh = "宫廷刺客·暗影袭来"; ev.TitleEn = "Shadow in the Corridor";
                    ev.BodyZh = "深夜长廊寒光一闪，幸得贴身护卫舍命格挡，擒获一名来历不明的刺客！";
                    ev.BodyEn = "Your bodyguard intercepts a blade in the dark and captures the assassin alive.";
                    AddChoice(ev, "严审幕后主使", "Interrogate the assassin");
                    AddChoice(ev, "重赏护卫", "Reward the bodyguard");
                    break;
                case 8:
                    ev.TitleZh = "大雪封道·赈灾济民"; ev.TitleEn = "Bitter Winter Relief";
                    ev.BodyZh = "严寒席卷北境，山道积雪没膝，饥民聚集城门祈求朝廷开仓施粥。";
                    ev.BodyEn = "Heavy blizzards bury the northern roads as hungry villagers gather at the gates.";
                    AddChoice(ev, "运粮赈济灾民", "Deliver winter relief");
                    AddChoice(ev, "请乡绅筹资", "Seek local support");
                    break;
                case 9:
                    ev.TitleZh = "能工巧匠·神兵铸成"; ev.TitleEn = "Masterwork Armory";
                    ev.BodyZh = "将作监大匠耗时三载，为 " + kingName + " 制成一副新铠。御医请君主趁试甲之际疗养旧伤，军官却盼着用这笔钱整训守军。";
                    ev.BodyEn = "The smiths present new armor. Your physician urges rest while the officers ask to outfit fresh recruits.";
                    AddChoice(ev, "重赏工匠，疗养旧伤", "Reward the smith and recover");
                    AddChoice(ev, "制甲征募都城守军", "Equip new city guards");
                    break;
                case 10:
                    ev.TitleZh = "太史观星·天象示警"; ev.TitleEn = "Portents in the Heavens";
                    ev.BodyZh = "彗星划破夜空，民间议论纷纷。太史令入宫奏报，请圣裁应对之策。";
                    ev.BodyEn = "A bright comet streaks across the night sky, stirring whispers across the realm.";
                    AddChoice(ev, "登坛祭天安民", "Hold public rites");
                    AddChoice(ev, "驳斥灾异之说", "Dismiss the omen");
                    break;
                case 11:
                    ev.TitleZh = "番邦使节·朝觐献马"; ev.TitleEn = "Foreign Envoys at Court";
                    ev.BodyZh = "远邦使团携骏马珍禽入觐，盛赞 " + rName + " 声教远播，愿永结修好。";
                    ev.BodyEn = "Envoys from a distant land bring fine steeds and praise your realm's splendor.";
                    AddChoice(ev, "设宴回礼", "Receive the envoys in state");
                    AddChoice(ev, "收礼从简", "Accept the gifts simply");
                    break;
                case 12:
                    ev.TitleZh = "猛将投效·校场点兵"; ev.TitleEn = "A Renowned Captain Offers Service";
                    ev.BodyZh = "一位久经沙场的名将前来投效，愿为 " + rName + " 在都城招募并教练新兵。";
                    ev.BodyEn = "A seasoned captain offers to recruit and train residents of the capital.";
                    AddChoice(ev, "请名将教练都城新兵", "Commission a drillmaster");
                    AddChoice(ev, "礼送离境", "Politely decline");
                    break;
                case 13:
                    ev.TitleZh = "名医入宫·养生良方"; ev.TitleEn = "Court Physician's Tonic";
                    ev.BodyZh = "御医采得深山灵药，进献安神延年汤剂，可驱疲惫、固元气。";
                    ev.BodyEn = "Your court physician brews a rare restorative tonic for your health and spirit.";
                    AddChoice(ev, "服药静养", "Take the tonic");
                    AddChoice(ev, "赐药军中", "Share the medicine");
                    break;
                case 14:
                    ev.TitleZh = "修撰国史·铭刻功业"; ev.TitleEn = "Commissioning the Royal Chronicle";
                    ev.BodyZh = "翰林学士奏请修撰本朝实录，将 " + kingName + " 的丰功伟绩传颂千秋。";
                    ev.BodyEn = "Court chroniclers propose compiling an illuminated chronicle of your dynasty.";
                    AddChoice(ev, "拨款精印实录", "Fund a fine edition");
                    AddChoice(ev, "据实直书", "Order a plain account");
                    break;
                case 15:
                    ev.TitleZh = "海港兴商·宝船启航"; ev.TitleEn = "Maritime Trade Venture";
                    ev.BodyZh = "沿海大港商贾云集，提议由朝廷准许商船结队远航，与王室分享收益。";
                    ev.BodyEn = "Coastal merchants invite the crown to share in the proceeds of a grand voyage.";
                    AddChoice(ev, "准商船远航分利", "Share the voyage proceeds");
                    AddChoice(ev, "按例征收关税", "Collect port duties");
                    break;
            }
            UpdateRecruitmentQuote(ev);
            return ev;
        }

        private static void UpdateRecruitmentQuote(LordNarrativeEvent ev)
        {
            if (!CK3LordEventRules.NeedsCapital(ev.EventId)) return;
            City city = ev.RecruitingCapital;
            bool exists = city != null && city.data != null && city.isAlive() && !city.isRekt() && city.id == ev.CapitalId;
            foreach (LordEventChoice option in ev.Choices)
            {
                int count = option.Terms.Recruits;
                if (count <= 0) continue;
                string target = exists ? city.name : null;
                option.HintZh = Describe(option.Terms, true) + (exists ?
                    " · 限原都城 " + target + "，至多募兵 " + count + " 人" : " · 原都城已失，无法募兵");
                option.HintEn = Describe(option.Terms, false) + (exists ?
                    " · Enlist up to " + count + " at " + target + " only" : " · Original capital unavailable");
            }
        }

        private static void AddChoice(LordNarrativeEvent ev, string zh, string en)
        {
            int index = ev.Choices.Count;
            LordEventEffect terms = CK3LordEventRules.Offer(ev.EventId, index);
            ev.Choices.Add(new LordEventChoice
            {
                LabelZh = zh,
                LabelEn = en,
                HintZh = Describe(terms, true),
                HintEn = Describe(terms, false),
                GoldCost = terms.Cost,
                Terms = terms,
                // Preserve the old delegate surface without exposing a second
                // way to bypass eligibility checks or collect the same award.
                Apply = (k, ruler) =>
                {
                    if (CurrentLord(k, ruler)) TryResolveEventChoice(ev, index, out _);
                }
            });
        }

        private static string Describe(LordEventEffect terms, bool zh, LordEventDelta? actual = null, bool trait = false)
        {
            var parts = new List<string>(5);
            bool preview = !actual.HasValue;
            int gold = actual?.Gold ?? terms.Gold;
            if (gold < 0) parts.Add(zh ? "支出 " + (-gold) + " 金" : "Cost " + (-gold) + " gold");
            else if (gold > 0) parts.Add(zh ? (preview ? "至多入库 " : "入库 ") + gold + " 金" :
                (preview ? "Up to +" : "+") + gold + " gold");

            string cap = preview ? (zh ? "至多 " : "up to ") : string.Empty;
            AddChange(parts, zh ? "威望" : "Prestige", actual?.Prestige ?? terms.Prestige, cap);
            AddChange(parts, zh ? "天命" : "Mandate", actual?.Mandate ?? terms.Mandate, cap);
            AddChange(parts, zh ? "压力" : "Stress", actual?.Stress ?? terms.Stress, cap);
            if (terms.Heal && preview) parts.Add(zh ? "恢复全部生命" : "Restore health");
            if (actual?.Health > 0) AddChange(parts, zh ? "生命" : "Health", actual.Value.Health, string.Empty);
            if (terms.Trait != null && (preview || trait))
            {
                string name = terms.Trait == "brave" ? (zh ? "勇敢" : "Brave") :
                    terms.Trait == "strong" ? (zh ? "强壮" : "Strong") : (zh ? "睿智" : "Wise");
                parts.Add(zh ? (preview ? "可获" : "获得") + name : (preview ? "May gain " : "Gained ") + name);
            }
            return string.Join(" · ", parts);
        }

        private static void AddChange(List<string> parts, string name, int value, string cap)
        {
            if (value != 0) parts.Add(name + " " + cap + (value > 0 ? "+" : "−") + Math.Abs(value));
        }

        // =====================================================================
        // Helpers & .wbox Persistence
        // =====================================================================

        private static bool OwnArmy(Kingdom k, City city, Army army)
        {
            return army != null && army.isAlive() && !army.isRekt() && army.getCity() == city &&
                army.getKingdom() == k && World.world.armies != null && World.world.armies.get(army.id) == army;
        }

        private static bool HasAssignedSoldier(City city, Army army)
        {
            // Actor.setArmy marks army.units dirty until the manager's next
            // update. A second click while paused must not raise another levy.
            if (city.units == null) return false;
            foreach (Actor actor in city.units)
                if (actor != null && actor.army == army && actor.city == city && actor.kingdom == city.kingdom &&
                    actor.isAlive() && !actor.isRekt() && actor.isWarrior() && World.world.units.get(actor.id) == actor)
                    return true;
            return false;
        }

        private static bool CanMuster(Kingdom k, City city, long id, out string reason)
        {
            if (city == null || city.data == null || city.id != id || k.capital != city || city.kingdom != k ||
                !city.isAlive() || city.isRekt() || World.world.cities == null || World.world.cities.get(id) != city)
                reason = CK3InstitutionSystem.L("原都城已更换或不再属本国，未扣费。",
                    "The original capital is no longer yours or the seat has moved. No gold spent.");
            else if (CK3WarSystem.IsCityOccupied(city))
                reason = CK3InstitutionSystem.L("都城已被占领，未扣费。", "The capital is occupied. No gold spent.");
            else if (city.units == null || city.status == null || World.world.armies == null ||
                (city.army != null && city.army.isAlive() && !OwnArmy(k, city, city.army)))
                reason = CK3InstitutionSystem.L("都城驻军交接未定，未扣费。", "Capital garrison unavailable. No gold spent.");
            else if (city.isArmyFull() || city.countWarriors() >= city.getMaxWarriors())
                reason = CK3InstitutionSystem.L("都城军队已满编，未扣费。", "The capital army is already full. No gold spent.");
            else
            {
                reason = string.Empty;
                return true;
            }
            return false;
        }

        private static bool TryMuster(Kingdom k, Actor ruler, City city, long id, int limit, int price,
            out int enlisted, out string msg)
        {
            enlisted = 0;
            if (!CanMuster(k, city, id, out msg)) return false;
            var purse = ruler.data;
            int before = purse.money;
            if (!TryChangePurse(k, ruler, -price, out msg)) return false;

            // Snapshot only prospective civilians, on a manual command. If a
            // native army callback fails mid-enlistment, never leave free units.
            var civilians = new List<Actor>();
            bool complete = false;
            try
            {
                if (!CanMuster(k, city, id, out msg)) return false;
                foreach (Actor actor in city.units)
                    if (actor != null && actor.data != null && actor.city == city && actor.kingdom == k &&
                        actor.isAlive() && !actor.isRekt() && !actor.hasArmy() && actor.isProfession(UnitProfession.Unit))
                        civilians.Add(actor);
                enlisted = CK3CourtDramaSystem.RecruitLocal(k, city, limit);
                if (enlisted <= 0)
                {
                    msg = CK3InstitutionSystem.L("都城没有可编入军队的合资格居民，未扣费。",
                        "No eligible residents could join the capital army. No gold spent.");
                    return false;
                }
                msg = CK3InstitutionSystem.L("征募期间军籍已变，未扣费。", "The roster changed during enlistment. No gold spent.");
                if (!CurrentLord(k, ruler) || k.capital != city || city.kingdom != k || city.id != id ||
                    World.world.cities.get(id) != city || CK3WarSystem.IsCityOccupied(city) ||
                    !OwnArmy(k, city, city.army)) return false;
                int present = 0;
                foreach (Actor actor in civilians)
                    if (actor.army == city.army && actor.city == city && actor.kingdom == k && actor.isAlive() &&
                        !actor.isRekt() && actor.isWarrior() && World.world.units.get(actor.id) == actor) present++;
                if (present != enlisted) return false;
                complete = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Lord enlistment failed: " + ex.Message);
                msg = CK3InstitutionSystem.L("未能完成编军，私库余额不变。", "Muster failed. No gold spent.");
                return false;
            }
            finally
            {
                if (!complete)
                {
                    if (price > 0) purse.money = before;
                    foreach (Actor actor in civilians)
                        if (actor.isAlive() && !actor.isRekt() && actor.city == city && actor.isWarrior())
                            actor.stopBeingWarrior();
                    enlisted = 0;
                }
            }
            msg = CK3InstitutionSystem.L(city.name + " 实募 " + enlisted + " 人入军" + (price > 0 ? "，支出 " + price + " 金。" : "。"),
                "Enlisted " + enlisted + " in " + city.name + (price > 0 ? " for " + price + " gold." : "."));
            return true;
        }

        private static Actor FindWarriorInCity(City city)
        {
            if (city == null || city.units == null) return null;
            for (int i = 0; i < city.units.Count; i++)
            {
                Actor u = city.units[i];
                if (u != null && u.isAlive() && !u.isRekt() && u.city == city && u.kingdom == city.kingdom &&
                    u.isWarrior() && !u.hasArmy() && World.world.units.get(u.id) == u) return u;
            }
            return null;
        }

        private static void AssignCityWarriorsToArmy(City city, Army army)
        {
            if (city == null || army == null || city.units == null) return;
            for (int i = 0; i < city.units.Count; i++)
            {
                Actor u = city.units[i];
                if (u != null && u.isAlive() && !u.isRekt() && u.city == city && u.kingdom == city.kingdom &&
                    u.isWarrior() && !u.hasArmy() && World.world.units.get(u.id) == u)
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
                if (u == null || u == ruler || u.data == null || !u.isAlive() || u.isRekt() || !u.isAdult() ||
                    u.kingdom != k || World.world.units.get(u.id) != u) continue;
                if (u.lover != null && u.lover.isAlive()) continue;
                if (u.data.sex == ruler.data.sex) continue;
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
            if (k != null && k.data != null) CK3UrgentDecision.AdjustMandate(k, delta);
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
            if (World.world == null || World.world.map_stats == null || !ReferenceEquals(_world, World.world.map_stats)) return;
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
            cd.set("ck3_lord_event", ActiveEvent != null ? ActiveEvent.EventId : -1);
            cd.set("ck3_lord_event_next", _nextEventYear);
            cd.set("ck3_lord_event_last", _lastEventId);
            cd.set("ck3_lord_reign_start", _reignStartYear);
            cd.set("ck3_lord_tick_year", _lastTickYear);
            cd.set("ck3_lord_ruler_name", _lastRulerName ?? string.Empty);
            cd.set("ck3_lord_ruler_kills", _lastRulerKills);
            cd.set("ck3_lord_succession_v1", CK3LordEventRules.WriteSuccession(_playerKingdomId, _playerActorId, ActiveSuccessionCard));
            cd.set("ck3_lord_event_owner_v1", ActiveEvent == null ? string.Empty :
                CK3LordEventRules.WriteEvent(_playerKingdomId, _playerActorId, ActiveEvent.EventId, ActiveEvent.IssuedYear, ActiveEvent.CapitalId));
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
            int pending;
            cd.get("ck3_lord_event", out pending, -1);
            cd.get("ck3_lord_event_next", out _nextEventYear, -1);
            cd.get("ck3_lord_event_last", out _lastEventId, -1);
            int year = Date.getCurrentYear();
            cd.get("ck3_lord_reign_start", out _reignStartYear, year);
            cd.get("ck3_lord_tick_year", out _lastTickYear, year);
            cd.get("ck3_lord_ruler_name", out _lastRulerName, string.Empty);
            cd.get("ck3_lord_ruler_kills", out _lastRulerKills, 0);
            if (_lastTickYear < 0 || _lastTickYear > year) _lastTickYear = year;
            if (_reignStartYear < 0 || _reignStartYear > year) _reignStartYear = year;
            if (_lastRulerKills < 0) _lastRulerKills = 0;
            // IDs are portable only at load. Once bound, commands must keep the
            // exact registered objects, even across two maps with matching IDs.
            if (kid > 0 && World.world.kingdoms != null)
            {
                Kingdom saved = World.world.kingdoms.get(kid);
                if (CK3CourtAuthority.Live(saved)) _realm = saved;
            }
            Actor ruler = CK3CourtAuthority.Ruler(_realm);
            if (ruler == null || ruler.id != aid) return;
            _ruler = ruler;
            _lastRulerName = _ruler.getName();
            _lastRulerKills = _ruler.data.kills;

            cd.get("ck3_lord_succession_v1", out string card, string.Empty);
            ActiveSuccessionCard = CK3LordEventRules.ReadSuccession(card, kid, aid);
            if (ActiveSuccessionCard != null || pending < 0 || pending >= CK3LordEventRules.Count) return;

            // Original saves stored just an event ID alongside the ruler ID.
            // Migrate only for the same registered ruler, never for a successor.
            cd.get("ck3_lord_event_owner_v1", out string owner, string.Empty);
            if (string.IsNullOrEmpty(owner))
            {
                ActiveEvent = BuildNarrativeEvent(pending, _realm, _ruler);
                return;
            }
            if (!CK3LordEventRules.ReadEvent(owner, kid, aid, pending, year, out int issued, out long city)) return;
            ActiveEvent = BuildNarrativeEvent(pending, _realm, _ruler);
            ActiveEvent.IssuedYear = issued;
            ActiveEvent.CapitalId = city;
            ActiveEvent.RecruitingCapital = city > 0 && World.world.cities != null ? World.world.cities.get(city) : null;
            UpdateRecruitmentQuote(ActiveEvent);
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
