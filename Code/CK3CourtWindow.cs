using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Drama = CK3TabletopMod.CK3CourtDramaSystem;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Lord = CK3TabletopMod.CK3LordPlaySystem;

namespace CK3TabletopMod
{
    /// <summary>A native court for the selected kingdom. Old event popups and this
    /// window use the same decisions. Pending objects are checked again on click.</summary>
    internal static partial class CK3CourtWindow
    {
        private const string WindowId = "ck3_court";
        private enum Page { Petitions, Urgent, Ministers, Captives, Stable }
        private static readonly string[] Labels = { "听讼", "急奏", "朝会与选官", "天牢", "骑营" };
        private static readonly string[] Ministries = { "户部 · 赈济", "兵部 · 募卒", "礼部 · 修史" };
        private static readonly string[] FactionChoices = { "让步", "赐银 50 金", "逮捕首领", "拒绝 · 开战" };
        private static readonly Color Red = new Color32(250, 126, 108, 255);
        private static ScrollWindow window;
        private static RectTransform content;
        private static MapStats world;
        private static long realmId, cityId;
        private static object confirmation;
        private static bool resultOk;
        private static Audience audience;
        private static Page page;
        private static int revision;
        private static string result;
        private delegate bool Decision(out string message);

        internal static bool Visible
        {
            get { return window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        // All decisions rendered together have the same signer. Recheck on
        // both the first click and confirmation, even when the calendar paused.
        private sealed class Audience
        {
            private readonly int year = Date.getCurrentYear();
            private readonly bool lord = Lord.IsActive;
            private readonly long id;
            internal readonly Actor Ruler;
            internal readonly bool Governs;

            internal Audience(Kingdom k)
            {
                Ruler = CK3CourtAuthority.Ruler(k);
                id = Ruler != null ? Ruler.id : 0;
                Governs = CK3CourtAuthority.CanSign(k, Ruler);
            }

            internal bool Current(Kingdom k)
            {
                return Governs && year == Date.getCurrentYear() && lord == Lord.IsActive &&
                    Ruler == CK3CourtAuthority.Ruler(k) && (Ruler == null || Ruler.id == id) &&
                    CK3CourtAuthority.CanSign(k, Ruler);
            }
        }

        internal static bool IsCurrent(Kingdom realm)
        {
            return Visible && CK3CourtAuthority.Live(realm) && realm.id == realmId &&
                ReferenceEquals(World.world.map_stats, world) && !SmoothLoader.isLoading() &&
                CK3InstitutionSystem.Ready && TabletopConfig.Enabled && TabletopConfig.EnableInstitutions &&
                !CK3MapReplaySystem.IsReplaying;
        }

        internal static void Clear()
        {
            revision++;
            realmId = cityId = riderId = vassalId = 0;
            feudal = false;
            armyPage = 0;
            practice = false;
            audience = null;
            confirmation = null;
            page = Page.Petitions;
            world = null;
            result = string.Empty;
            if (Visible) window.clickHide();
            if (content != null) Native.ClearChildrenImmediate(content);
        }

        internal static void OpenById(long id)
        {
            if (World.world != null && World.world.kingdoms != null)
                Open(World.world.kingdoms.get(id));
        }

        internal static void Open(Kingdom realm) { Open(realm, null); }
        internal static void OpenMinistries(Kingdom realm) { Open(realm, Page.Ministers); }
        internal static void OpenCaptives(Kingdom realm) { Open(realm, Page.Captives); }
        internal static void OpenPetitions(Kingdom realm, bool patrons = false)
        {
            if (!CK3CourtAuthority.Live(realm)) return;
            CK3CourtDocket.EnterPetitions(realm, patrons);
            Open(realm, Page.Petitions);
        }

        private static void Open(Kingdom realm, Page? preferred, long focus = 0)
        {
            if (!CK3CourtAuthority.Live(realm) || World.world.map_stats == null ||
                !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || SmoothLoader.isLoading() ||
                !CK3InstitutionSystem.Ready || CK3MapReplaySystem.IsReplaying) return;
            Drama.EnsureLoaded();
            CK3CourtDocket.EnsureLoaded();
            world = World.world.map_stats;
            realmId = realm.id;
            cityId = vassalId = 0;
            feudal = false;
            practice = false;
            riderId = focus;
            armyPage = 0;
            confirmation = null;
            result = string.Empty;
            page = preferred ?? (UrgentCount(realm) != 0 ? Page.Urgent : Page.Petitions);
            if (window == null || content == null)
            {
                window = Native.CreateNativeWindowShell(WindowId, "iconCrown", out content);
                if (window == null || content == null) return;
                CK3MetaWideWindowPatches.WidenMetaScrollWindow(window);
            }
            Render(realm, true);
            Native.ShowWindowReliable(window, WindowId);
            Native.EnsureScrollHierarchyActive(window, content);
            Layout(1f);
        }

        private static int UrgentCount(Kingdom k)
        {
            int total = 0;
            if (CK3UprisingEventSystem.PendingEvent?.KingdomId == k.id) total++;
            if (Drama.PendingPlayerCourtCrisis?.KingdomId == k.id) total++;
            if (Drama.PendingPlayerHostageChoice?.HolderKingdomId == k.id) total++;
            if (CK3TributarySystem.ActivePlayerFactionUltimatum?.LiegeId == k.id) total++;
            if (CK3WarSystem.PendingPlayerUltimatum?.TargetId == k.id) total++;
            if (Lord.IsActive && Lord.GetPlayerKingdom() == k)
            {
                if (Lord.ActiveEvent != null) total++;
                if (Lord.ActiveSuccessionCard != null) total++;
            }
            return total;
        }

        internal static string UrgentNotice(Kingdom k)
        {
            if (!CK3CourtAuthority.Live(k)) return null;
            int count = UrgentCount(k);
            if (count == 0) return null;
            string title = CK3UprisingEventSystem.PendingEvent?.KingdomId == k.id ? CK3UprisingEventSystem.PendingEvent.TitleZh :
                Drama.PendingPlayerHostageChoice?.HolderKingdomId == k.id ? "帝都陷落" :
                Drama.PendingPlayerCourtCrisis?.KingdomId == k.id ? "权臣谋变" :
                CK3TributarySystem.ActivePlayerFactionUltimatum?.LiegeId == k.id ? "派系通牒" :
                CK3WarSystem.PendingPlayerUltimatum?.TargetId == k.id ? "敌国战书" :
                Lord.ActiveSuccessionCard != null ? "新君继位" : Lord.ActiveEvent?.TitleZh;
            return "急奏 " + count + "  ·  " + Folio.Short(title, 9) + "   入朝裁决";
        }

        internal static string ButtonLabel(Kingdom realm)
        {
            if (!CK3CourtAuthority.Live(realm)) return "宫廷";
            int n = UrgentCount(realm) + CK3CourtDocket.PendingCount(realm);
            return n > 0 ? "宫廷 " + n : "宫廷";
        }

        internal static void Refresh()
        {
            if (!Visible || World.world == null || World.world.kingdoms == null) return;
            var realm = World.world.kingdoms.get(realmId);
            if (!IsCurrent(realm)) { Clear(); return; }
            confirmation = null;
            Render(realm, false);
        }

        private static void Layout(float position)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            if (window.scrollRect != null)
            {
                window.scrollRect.StopMovement();
                window.scrollRect.verticalNormalizedPosition = Mathf.Clamp01(position);
            }
        }

        private static void Render(Kingdom k, bool reset)
        {
            int token = ++revision;
            float scroll = !reset && window.scrollRect != null ? window.scrollRect.verticalNormalizedPosition : 1f;
            Native.ClearChildrenImmediate(content);
            if (window.titleText != null) window.titleText.text = "宫廷 · " + Folio.Short(k.name, 18);
            audience = new Audience(k);
            CK3CourtDocket.ReceivePetitions(k);
            int petitions = CK3CourtDocket.PendingCount(k);
            int urgent = UrgentCount(k);
            var prisoners = Drama.GetCaptivesOf(k);
            var info = CK3InstitutionSystem.GetInfo(k);
            var ruler = audience.Ruler;
            var hero = Native.CreateNativeBox(content, 4, 2);
            CK3HeraldryBannerAssets.CreateRealmHeroBanner(hero, k,
                Folio.Short(k.name, 15) + "  ·  第 " + Date.getCurrentYear() + " 年",
                (ruler == null ? "君位空悬" : Folio.Short(ruler.getName(), 14) + "  ·  私库 " + ruler.money + " 金") +
                (info != null ? "  ·  天命 " + info.Mandate : "") + "  ·  " + k.countCities() + " 城");
            Transform tabs = Native.CreateHRow(content, 2f);
            for (int i = 0; i < Labels.Length; i++)
            {
                Page target = (Page)i;
                if (target == Page.Stable && CK3NativeEngine.IsActive) continue;
                int count = i == 0 ? petitions : i == 1 ? urgent : i == 3 ? prisoners.Count : 0;
                Folio.Choice(tabs, Labels[i] + (count > 0 ? "  " + count : ""),
                    target == Page.Urgent && urgent > 0 ? Red : Folio.Court, () =>
                {
                    if (token != revision || !IsCurrent(k) || page == target) return;
                    page = target;
                    practice = false;
                    confirmation = null;
                    result = string.Empty;
                    Render(k, true);
                }, page == target);
            }
            if (!audience.Governs)
                Folio.Body(content, Lord.GetPlayerKingdom() == k ? "王位交接中，暂缓裁决。待新君就位后请重阅奏牍。" :
                    "正在旁观他国宫廷。领主模式下只能替自己的国家裁决。", Folio.Script);
            if (!string.IsNullOrEmpty(result)) Folio.Body(content, result, resultOk ? Folio.Culture : Folio.Script);
            if (page == Page.Petitions)
                CK3CourtDocket.Build(content, k, () => { if (token == revision && IsCurrent(k)) Render(k, false); });
            else if (page == Page.Urgent) Urgent(k, urgent);
            else if (page == Page.Ministers) MinistriesPage(k, ruler);
            else if (page == Page.Stable) StablePage(k);
            else Prisoners(k, prisoners);
            Layout(scroll);
        }

        // A command targets one year, realm, ruler and case. A second click
        // against a replaced case (even with the same actor ID) cannot confirm it.
        private static void ActionButton(Transform parent, Kingdom k, string label, Decision action,
            bool enabled = true, bool danger = false, Func<bool> valid = null, object confirm = null)
        {
            int token = revision;
            Audience view = audience;
            bool prompt = confirm != null && !ReferenceEquals(confirmation, confirm);
            Folio.Choice(parent, label + (prompt ? "…" : ""), danger ? Red : Folio.Court, () =>
            {
                if (token != revision || !IsCurrent(k) || view != audience) return;
                string message;
                resultOk = false;
                if (!view.Current(k) || (valid != null && !valid()))
                    message = "年份、君主或案情已有变化，请核对后重新裁决。";
                else if (prompt)
                {
                    confirmation = confirm;
                    result = string.Empty;
                    Render(k, false);
                    return;
                }
                else resultOk = action(out message);
                confirmation = null;
                result = message;
                Folio.Toast(message);
                if (IsCurrent(k)) Render(k, false);
                else if (Visible) Clear();
            }, false, enabled && view.Governs);
        }

        private static void CancelConfirmation(Transform row, Kingdom k)
        {
            int token = revision;
            Folio.Choice(row, "暂缓", Folio.Language, () =>
            {
                if (token != revision || !IsCurrent(k)) return;
                confirmation = null;
                Render(k, false);
            });
        }

        private static void Urgent(Kingdom k, int count)
        {
            if (count == 0)
                Folio.Panel(content, Folio.Culture, "内外无急报",
                    "权臣危机、奉迎天子、派系通牒和敌国要求将送到这里。扮演领主时也可裁决个人事件。");
            var uprising = CK3UprisingEventSystem.PendingEvent;
            if (uprising != null && uprising.KingdomId == k.id)
            {
                var box = Folio.Panel(content, Red, uprising.TitleZh, uprising.BodyZh);
                bool exposed = uprising.IntrigueFailed;
                Folio.Body(box, "怀柔用 35 金，钱不足则扣 6 天命。自治会分封此城。\n" +
                    (exposed ? "离间已败露，再试必然引发起兵。" + (Lord.IsActive ? "仍需 30 威望。" : "") :
                        (Lord.IsActive ? "离间需 30 威望，" : "离间") + "有 35% 几率引发起兵。"));
                var row = Native.CreateHRow(box, 2f);
                string[] labels = { "出兵镇压", "怀柔减税", "准许自治", exposed ? "离间 · 起兵" : "离间首领" };
                for (int i = 0; i < labels.Length; i++)
                {
                    int index = i;
                    ActionButton(row, k, labels[i], (out string m) => CK3UprisingEventSystem.ResolveChoice(index, out m),
                        danger:i == 0 || i == 3, valid:() => uprising == CK3UprisingEventSystem.PendingEvent &&
                            (index != 3 || exposed == uprising.IntrigueFailed));
                }
            }
            var hostage = Drama.PendingPlayerHostageChoice;
            if (hostage != null && hostage.HolderKingdomId == k.id)
            {
                var box = Folio.Panel(content, Folio.Court, "帝都陷落  ·  " + hostage.PuppetEmperorName, hostage.SummaryZh);
                var row = Native.CreateHRow(box, 2f);
                Func<bool> same = () => hostage == Drama.PendingPlayerHostageChoice;
                ActionButton(row, k, "奉迎天子 · 停战", Drama.AcceptHostageEmperor, valid:same);
                ActionButton(row, k, "继续攻伐", Drama.DeclineHostageEmperor, danger:true, valid:same);
            }
            var crisis = Drama.PendingPlayerCourtCrisis;
            if (crisis != null && crisis.KingdomId == k.id)
            {
                var box = Folio.Panel(content, Red, "朝局危机  ·  " + crisis.PlotterName, crisis.SummaryZh);
                var decision = crisis.Dismissal;
                string risk = decision == DismissalOutcome.Rebellion ? "权臣已抗命。再次削权仍会引发内战。" :
                    decision == DismissalOutcome.Peaceful ? "权臣已同意罢官，可以收回官印，天命最多增加 10。" :
                    "削权有六成机会和平罢官，天命最多增加 10，失败则起兵。";
                Folio.Body(box, risk + "处决使天命最多增加 6，全境各城动荡增加 10。");
                var row = Native.CreateHRow(box, 2f);
                Func<bool> same = () => crisis == Drama.PendingPlayerCourtCrisis && crisis.Dismissal == decision;
                if (ReferenceEquals(confirmation, crisis))
                {
                    ActionButton(row, k, "确认处决 " + Folio.Short(crisis.PlotterName), (out string m) =>
                        Drama.ResolvePlayerCourtCrisis(2, out m), danger:true, valid:same, confirm:crisis);
                    CancelConfirmation(row, k);
                }
                else
                {
                    ActionButton(row, k, "封赏 40 金", (out string m) => Drama.ResolvePlayerCourtCrisis(0, out m),
                        enabled:audience.Ruler != null && audience.Ruler.money >= 40, valid:same);
                    string dismiss = decision == DismissalOutcome.Rebellion ? "削权 · 开战" :
                        decision == DismissalOutcome.Peaceful ? "收回官印" : "削夺兵权";
                    ActionButton(row, k, dismiss, (out string m) => Drama.ResolvePlayerCourtCrisis(1, out m),
                        danger:decision == DismissalOutcome.Rebellion, valid:same);
                    ActionButton(row, k, "处决权臣", (out string m) => Drama.ResolvePlayerCourtCrisis(2, out m),
                        danger:true, valid:same, confirm:crisis);
                }
            }
            var faction = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (faction != null && faction.LiegeId == k.id)
            {
                var box = Folio.Panel(content, Red, faction.FactionName + "  ·  " + faction.LeaderName +
                    "  ·  军力比 " + Mathf.RoundToInt(faction.PowerRatio * 100f) + "%", faction.DemandSummaryZh);
                bool resisted = faction.ArrestFailed;
                Folio.Body(box, resisted ? "首领已拒捕。再次出兵逮捕将引发内战。" :
                    "逮捕首领有五成机会平息派系并增加至多 8 天命，失败将引发内战。");
                var row = Native.CreateHRow(box, 2f);
                for (int i = 0; i < FactionChoices.Length; i++)
                {
                    int choice = i;
                    ActionButton(row, k, choice == 2 && resisted ? "逮捕 · 开战" : FactionChoices[i],
                        (out string m) => CK3TributarySystem.ResolvePlayerFactionUltimatum(choice, out m),
                        danger:i >= 2, valid:() => faction == CK3TributarySystem.ActivePlayerFactionUltimatum &&
                            (choice != 2 || resisted == faction.ArrestFailed));
                }
            }
            var war = CK3WarSystem.PendingPlayerUltimatum;
            if (war != null && war.TargetId == k.id)
            {
                var box = Folio.Panel(content, Red, war.SenderName + "  ·  最后通牒", war.DemandSummaryZh);
                var row = Native.CreateHRow(box, 2f);
                Func<bool> same = () => war == CK3WarSystem.PendingPlayerUltimatum;
                ActionButton(row, k, "接受条件", CK3WarSystem.AcceptPlayerUltimatum, valid:same);
                ActionButton(row, k, "拒绝 · 迎战", CK3WarSystem.RejectPlayerUltimatum, danger:true, valid:same);
            }
            if (!Lord.IsActive || k != Lord.GetPlayerKingdom()) return;
            var succession = Lord.ActiveSuccessionCard;
            if (succession != null)
            {
                var box = Folio.Panel(content, Folio.Script, "世系更替  ·  " + succession.RealmTitle,
                    succession.OldRulerName + " 在位 " + succession.ReignYears + " 年，斩敌 " + succession.OldKills +
                    " 人。今由 " + succession.NewRulerName + " 承继" +
                    (string.IsNullOrEmpty(succession.GovLabel) ? "。" : "，沿用" + succession.GovLabel + "。"));
                ActionButton(box, k, "昭告天下",
                    (out string m) => Lord.TryDismissSuccessionCard(succession, out m),
                    valid:() => succession == Lord.ActiveSuccessionCard);
            }
            var ev = Lord.ActiveEvent;
            if (ev == null) return;
            if (succession != null)
            {
                Folio.Body(content, "宣读继位诏书后，再听取个人奏议。", Folio.Script);
                return;
            }
            var narrative = Folio.Panel(content, Folio.Faith, ev.TitleZh, ev.BodyZh);
            for (int i = 0; i < ev.Choices.Count; i++)
            {
                int choice = i;
                LordEventChoice option = ev.Choices[i];
                if (!string.IsNullOrEmpty(option.HintZh)) Folio.Body(narrative, option.HintZh);
                ActionButton(narrative, k, option.LabelZh,
                    (out string m) => Lord.TryResolveEventChoice(ev, choice, out m),
                    enabled:option.GoldCost <= 0 || (audience.Ruler != null && audience.Ruler.money >= option.GoldCost),
                    valid:() => Lord.ActiveEvent == ev && Lord.GetPlayerKingdom() == k);
            }
            ActionButton(narrative, k, "不议此事  ·  结束本案", (out string m) =>
                Lord.TryResolveEventChoice(ev, -1, out m), valid:() => Lord.ActiveEvent == ev);
        }

        private static string Practice(ExamScholar scholar)
        {
            if (scholar.Specialty == "统兵") return "每年募兵至多 1 人";
            if (scholar.Specialty == "理政") return "每年补贴至多 4 金";
            return "每年动荡 −3";
        }

        private static bool InRealm(City city, Kingdom k)
        {
            return city != null && city.data != null && city.isAlive() && !city.isRekt() &&
                city.kingdom == k && World.world.cities != null && World.world.cities.get(city.id) == city;
        }

        private static void MinistriesPage(Kingdom k, Actor ruler)
        {
            if (AudiencePage(k)) return;
            bool spring = Drama.CanHoldSpringCourtThisYear(k);
            int wheat = Drama.ReliefWheat(k);
            var court = Folio.Panel(content, Folio.Court, spring ? "春季大朝会  ·  择一议行" : "本年朝会已毕",
                "赈济使每座未失守城的动荡最多降低 10，粮仓最多补 " + wheat + " 份小麦" +
                (wheat > 8 ? "（官语已刊《赈济簿》）" : "") +
                "。募卒从都城征召至多 4 人。修史记入国史，天命最多增加 6。");
            var actions = Native.CreateHRow(court, 2f);
            City capital = k.capital;
            for (int i = 0; i < Ministries.Length; i++)
            {
                int ministry = i;
                ActionButton(actions, k, Ministries[i], (out string m) => Drama.TryHoldSpringCourt(k, ministry, out m),
                    spring && (i != 1 || (InRealm(capital, k) && !CK3WarSystem.IsCityOccupied(capital))),
                    valid:() => ministry == 0 ? Drama.ReliefWheat(k) == wheat : ministry != 1 || k.capital == capital);
            }

            List<ExamScholar> pool = Drama.GetExamScholars(k);
            var exams = Folio.Panel(content, Folio.Script, "殿试  ·  待任进士 " + pool.Count + " / 6",
                "每年最多开科一次，按空缺录取前三名。进士派驻官学，不替换当地城主。");
            bool exam = Drama.CanHoldExamThisYear(k);
            int seats = Math.Min(3, 6 - pool.Count);
            ActionButton(exams, k, !exam ? "本年已经开科" : seats <= 0 ? "名额已满，请先委任" :
                ruler == null || ruler.money < 30 ? "私库不足 30 金" : "开科取士  ·  30 金  ·  录取 " + seats + " 人",
                (out string m) => Drama.TryHoldExamNow(k, out m),
                exam && seats > 0 && ruler != null && ruler.money >= 30,
                valid:() => ruler != null && ruler.money >= 30 && Drama.CanHoldExamThisYear(k) &&
                    Math.Min(3, 6 - Drama.GetExamScholars(k).Count) == seats);

            var cities = new List<City>();
            if (k.cities != null)
                foreach (City c in k.cities)
                    if (InRealm(c, k)) cities.Add(c);
            if (cities.Count == 0) return;
            cities.Sort((a, b) =>
            {
                int diff = CK3UprisingEventSystem.GetCityUnrest(b).CompareTo(CK3UprisingEventSystem.GetCityUnrest(a));
                return diff != 0 ? diff : a.id.CompareTo(b.id);
            });
            int current = cities.FindIndex(c => c.id == cityId);
            if (current < 0) current = 0;
            City target = cities[current];
            cityId = target.id;
            int unrest = CK3UprisingEventSystem.GetCityUnrest(target);
            var seatsBox = Folio.Panel(content, Folio.Language, "官学  ·  驻城三年    " + (current + 1) + " / " + cities.Count);
            var route = Native.CreateHRow(seatsBox, 3f);
            int token = revision;
            Folio.Choice(route, "上一城", Folio.Language, () =>
            {
                if (!IsCurrent(k) || revision != token) return;
                cityId = cities[(current + cities.Count - 1) % cities.Count].id;
                Render(k, false);
            }, enabled:cities.Count > 1);
            Folio.Choice(route, Folio.Short(target.name, 9) + "  ·  动荡 " + unrest, Folio.Script, () =>
            {
                if (!IsCurrent(k) || revision != token || !InRealm(target, k)) return;
                CK3MetaWideWindowPatches.JumpToCity(target);
            }, true);
            Folio.Choice(route, "下一城", Folio.Language, () =>
            {
                if (!IsCurrent(k) || revision != token) return;
                cityId = cities[(current + 1) % cities.Count].id;
                Render(k, false);
            }, enabled:cities.Count > 1);
            bool occupied = CK3WarSystem.IsCityOccupied(target);
            if (Drama.TryGetResidentScholar(k, target, out ExamScholar scholar, out int throughYear))
            {
                Folio.Body(seatsBox, scholar.RankTitle + "  " + scholar.Name + "  ·  " + scholar.Specialty +
                    "    " + Practice(scholar) + "    驻至第 " + throughYear + " 年", Folio.Culture);
                if (occupied) Folio.Body(seatsBox, "城邑失守，任内停课。", Red);
                return;
            }
            if (!Drama.CanReceiveScholar(k, target))
            {
                Folio.Body(seatsBox, occupied ? "城邑失守，暂缓派驻。" : "本城目前无法接纳进士。", Folio.Script);
                return;
            }
            if (pool.Count == 0)
            {
                Folio.Body(seatsBox, "尚无进士候任。开科后可选择人选。");
                return;
            }
            Folio.Body(seatsBox, "到任时动荡 " + unrest + " → " + Math.Max(0, unrest - 18) +
                "，城主私库最多增加 20 金，无城主则归君主。天命最多增加 4。失守暂停，易主离任。");
            for (int i = 0; i < pool.Count; i++)
            {
                ExamScholar candidate = pool[i];
                int slot = i;
                string label = candidate.Year + " 年  " + candidate.RankTitle + "  " + Folio.Short(candidate.Name, 8) +
                    "  ·  " + candidate.Specialty + "  " + Practice(candidate) + "    委任";
                ActionButton(seatsBox, k, label, (out string m) => Drama.TryAppointScholarToCity(k, slot, target, out m),
                    valid:() => target.id == cityId && Drama.CanReceiveScholar(k, target) &&
                        CK3UprisingEventSystem.GetCityUnrest(target) == unrest && Drama.GetExamScholars(k).IndexOf(candidate) == slot);
            }
        }

        private static void Prisoners(Kingdom k, List<CaptiveRecord> prisoners)
        {
            string emperor;
            if (Drama.IsHoldingPuppetEmperor(k, out emperor))
            {
                var royal = Folio.Panel(content, Folio.Script, "奉天子  ·  " + emperor, "奉迎期间领主每年获得 3 威望。归政只解除奉迎时新签的附庸契约。");
                object hold = Drama.EmperorHoldToken(k);
                ActionButton(royal, k, "归政并释放", (out string m) => Drama.ReleasePuppetEmperor(k, out m),
                    valid:() => hold != null && ReferenceEquals(hold, Drama.EmperorHoldToken(k)));
            }
            if (prisoners.Count == 0)
                Folio.Panel(content, Folio.Language, "天牢空置", "战争中攻陷城邑有机会俘获将领、宗室和在位君主。");
            foreach (CaptiveRecord prisoner in prisoners)
            {
                long id = prisoner.Id;
                var box = Folio.Panel(content, Folio.Court, prisoner.RoleTag + "  ·  " + prisoner.ActorName,
                    prisoner.OriginKingdomName + "  ·  第 " + prisoner.CapturedYear + " 年入狱  ·  索赎上限 " +
                    prisoner.RansomGold + " 金");
                var row = Native.CreateHRow(box, 2f);
                Func<bool> valid = () => Drama.GetCaptivesOf(k).Contains(prisoner);
                if (ReferenceEquals(confirmation, prisoner))
                {
                    ActionButton(row, k, "确认处决 " + Folio.Short(prisoner.ActorName), (out string m) =>
                        Drama.TryExecuteCaptive(k, id, out m), danger:true, valid:valid, confirm:prisoner);
                    CancelConfirmation(row, k);
                    continue;
                }
                ActionButton(row, k, "索赎", (out string m) => Drama.TryRansomCaptive(k, id, out m), valid:valid);
                ActionButton(row, k, "招降", (out string m) => Drama.TryRecruitCaptive(k, id, out m), valid:valid);
                ActionButton(row, k, "释放", (out string m) => Drama.TryReleaseCaptive(k, id, out m), valid:valid);
                ActionButton(row, k, "处决", (out string m) => Drama.TryExecuteCaptive(k, id, out m),
                    danger:true, valid:valid, confirm:prisoner);
            }
        }
    }
}
