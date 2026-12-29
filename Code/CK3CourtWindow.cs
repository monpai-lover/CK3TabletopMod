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
    internal static class CK3CourtWindow
    {
        private const string WindowId = "ck3_court";
        private enum Page { Petitions, Urgent, Ministers, Captives }
        private static readonly string[] Labels = { "听讼", "急奏", "朝会与选官", "天牢" };
        private static readonly string[] Ministries = { "户部 · 赈济", "兵部 · 募卒", "礼部 · 修史" };
        private static readonly string[] FactionChoices = { "让步", "赐银 50 金", "逮捕首领", "拒绝 · 开战" };
        private static readonly Color Red = new Color32(250, 126, 108, 255);
        private static ScrollWindow window;
        private static RectTransform content;
        private static MapStats world;
        private static long realmId, cityId, confirmCaptive;
        private static Page page;
        private static int revision;
        private static string result;
        private delegate bool Decision(out string message);

        internal static bool Visible
        {
            get { return window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        private static bool Live(Kingdom realm)
        {
            return realm != null && realm.data != null && !realm.isRekt() && realm.isAlive() &&
                realm.isCiv() && !realm.wild;
        }

        private static bool Authorized(Kingdom k)
        {
            return !Lord.IsActive || Lord.GetPlayerKingdom() == k;
        }

        internal static bool IsCurrent(Kingdom realm)
        {
            return Visible && Live(realm) && realm.id == realmId && World.world != null &&
                ReferenceEquals(World.world.map_stats, world) && World.world.kingdoms != null &&
                World.world.kingdoms.get(realmId) == realm && !SmoothLoader.isLoading() &&
                TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && !CK3MapReplaySystem.IsReplaying;
        }

        internal static void Clear()
        {
            revision++;
            realmId = cityId = confirmCaptive = 0;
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

        internal static void Open(Kingdom realm)
        {
            if (!Live(realm) || World.world == null || World.world.map_stats == null ||
                !CK3InstitutionSystem.Ready || CK3MapReplaySystem.IsReplaying) return;
            Drama.EnsureLoaded();
            CK3CourtDocket.EnsureLoaded();
            world = World.world.map_stats;
            realmId = realm.id;
            cityId = confirmCaptive = 0;
            result = string.Empty;
            page = UrgentCount(realm) != 0 ? Page.Urgent : Page.Petitions;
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

        internal static string ButtonLabel(Kingdom realm)
        {
            if (!Live(realm)) return "宫廷";
            int n = UrgentCount(realm) + CK3CourtDocket.PendingCount(realm);
            return n > 0 ? "宫廷 " + n : "宫廷";
        }

        internal static void Refresh()
        {
            if (!Visible || World.world == null || World.world.kingdoms == null) return;
            var realm = World.world.kingdoms.get(realmId);
            if (!IsCurrent(realm)) { Clear(); return; }
            confirmCaptive = 0;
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
            bool govern = Authorized(k);
            if (govern) CK3CourtDocket.ReceivePetitions(k);
            int petitions = CK3CourtDocket.PendingCount(k);
            int urgent = UrgentCount(k);
            var prisoners = Drama.GetCaptivesOf(k);
            var info = CK3InstitutionSystem.GetInfo(k);
            var ruler = k.hasKing() && k.king != null && k.king.isAlive() ? k.king : null;
            var hero = Native.CreateNativeBox(content, 4, 2);
            CK3HeraldryBannerAssets.CreateRealmHeroBanner(hero, k,
                Folio.Short(k.name, 15) + "  ·  第 " + Date.getCurrentYear() + " 年",
                (ruler == null ? "君位空悬" : Folio.Short(ruler.getName(), 14) + "  ·  私库 " + ruler.money + " 金") +
                (info != null ? "  ·  天命 " + info.Mandate : "") + "  ·  " + k.countCities() + " 城");
            Transform tabs = Native.CreateHRow(content, 2f);
            for (int i = 0; i < Labels.Length; i++)
            {
                Page target = (Page)i;
                int count = i == 0 ? petitions : i == 1 ? urgent : i == 3 ? prisoners.Count : 0;
                Folio.Choice(tabs, Labels[i] + (count > 0 ? "  " + count : ""),
                    target == Page.Urgent && urgent > 0 ? Red : Folio.Court, () =>
                {
                    if (token != revision || !IsCurrent(k) || page == target) return;
                    page = target;
                    confirmCaptive = 0;
                    result = string.Empty;
                    Render(k, true);
                }, page == target);
            }
            if (!govern) Folio.Body(content, "正在旁观他国宫廷。领主模式下只能替自己的国家裁决。", Folio.Script);
            if (!string.IsNullOrEmpty(result)) Folio.Body(content, result, Folio.Culture);
            if (page == Page.Petitions)
                CK3CourtDocket.Build(content, k, () => { if (token == revision && IsCurrent(k)) Render(k, false); });
            else if (page == Page.Urgent) Urgent(k, urgent);
            else if (page == Page.Ministers) MinistriesPage(k, ruler);
            else Prisoners(k, prisoners);
            Layout(scroll);
        }

        // Every button belongs to exactly one render pass, one realm and one world.
        private static void ActionButton(Transform parent, Kingdom k, string label, Decision action,
            bool enabled = true, bool danger = false, Func<bool> valid = null)
        {
            int token = revision;
            Folio.Choice(parent, label, danger ? Red : Folio.Court, () =>
            {
                if (token != revision || !IsCurrent(k) || !Authorized(k)) return;
                string message;
                if (valid != null && !valid()) message = "局势已变，本次裁决未执行。";
                else action(out message);
                confirmCaptive = 0;
                result = message;
                Folio.Toast(message);
                if (IsCurrent(k)) Render(k, false);
                else if (Visible) Clear();
            }, false, enabled && Authorized(k));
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
                Folio.Body(box, "怀柔需 35 金，私库不足时改扣 6 天命。自治会析出封臣。" +
                    (Lord.IsActive ? "离间需 30 威望，" : "离间") + "有 35% 几率激化反抗。");
                var row = Native.CreateHRow(box, 2f);
                string[] labels = { "出兵镇压", "怀柔减税", "准许自治", "离间首领" };
                for (int i = 0; i < labels.Length; i++)
                {
                    int index = i;
                    ActionButton(row, k, labels[i], (out string m) => CK3UprisingEventSystem.ResolveChoice(index, out m),
                        danger:i == 0 || i == 3, valid:() => uprising == CK3UprisingEventSystem.PendingEvent);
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
                Folio.Body(box, "削权有六成机会使天命增加 10，失败则起兵。处决使天命增加 6，全境动荡增加 10。");
                var row = Native.CreateHRow(box, 2f);
                string[] choices = { "封赏 40 金", "削夺兵权", "处决权臣" };
                for (int i = 0; i < choices.Length; i++)
                {
                    int choice = i;
                    ActionButton(row, k, choices[i], (out string m) => Drama.ResolvePlayerCourtCrisis(choice, out m),
                        danger:i == 2, valid:() => crisis == Drama.PendingPlayerCourtCrisis);
                }
            }
            var faction = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (faction != null && faction.LiegeId == k.id)
            {
                var box = Folio.Panel(content, Red, faction.FactionName + "  ·  " + faction.LeaderName +
                    "  ·  军力比 " + Mathf.RoundToInt(faction.PowerRatio * 100f) + "%", faction.DemandSummaryZh);
                Folio.Body(box, "逮捕首领有五成机会平息派系并增加 8 天命，失败将引发内战。");
                var row = Native.CreateHRow(box, 2f);
                for (int i = 0; i < FactionChoices.Length; i++)
                {
                    int choice = i;
                    ActionButton(row, k, FactionChoices[i], (out string m) =>
                        CK3TributarySystem.ResolvePlayerFactionUltimatum(choice, out m), danger:i >= 2,
                        valid:() => faction == CK3TributarySystem.ActivePlayerFactionUltimatum);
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
                    succession.OldRulerName + " 在位 " + succession.ReignYears + " 年，今由 " + succession.NewRulerName + " 承继。");
                ActionButton(box, k, "昭告天下", (out string m) =>
                {
                    Lord.DismissSuccessionCard(); m = "继位诏书已宣读。"; return true;
                }, valid:() => succession == Lord.ActiveSuccessionCard);
            }
            var ev = Lord.ActiveEvent;
            if (ev == null) return;
            var narrative = Folio.Panel(content, Folio.Faith, ev.TitleZh, ev.BodyZh);
            for (int i = 0; i < ev.Choices.Count; i++)
            {
                int choice = i;
                LordEventChoice option = ev.Choices[i];
                if (!string.IsNullOrEmpty(option.HintZh)) Folio.Body(narrative, option.HintZh);
                ActionButton(narrative, k, option.LabelZh, (out string m) =>
                {
                    Lord.ResolveEventChoice(choice);
                    bool done = Lord.ActiveEvent != ev;
                    m = done ? option.LabelZh : "私库不足，本案仍待裁决。";
                    return done;
                }, enabled:option.GoldCost <= 0 || (k.hasKing() && k.king != null && k.king.money >= option.GoldCost),
                    valid:() => Lord.ActiveEvent == ev && Lord.GetPlayerKingdom() == k);
            }
        }

        private static void MinistriesPage(Kingdom k, Actor ruler)
        {
            bool spring = Drama.CanHoldSpringCourtThisYear(k);
            var court = Folio.Panel(content, Folio.Court, spring ? "春季大朝会  ·  择一议行" : "本年朝会已毕",
                "赈济令每城动荡降低 10 并补给小麦 8，募卒在都城增兵至多 4 人，修史增加天命 6 并记入国史。");
            var actions = Native.CreateHRow(court, 2f);
            for (int i = 0; i < Ministries.Length; i++)
            {
                int ministry = i;
                ActionButton(actions, k, Ministries[i], (out string m) => Drama.TryHoldSpringCourt(k, ministry, out m),
                    spring && (i != 1 || k.capital != null));
            }
            List<ExamScholar> pool = Drama.GetExamScholars(k);
            var exams = Folio.Panel(content, Folio.Script, "殿试  ·  待任进士 " + pool.Count + " / 6",
                "每年最多开科一次，取前三名。委任后该城动荡降低 18，主官得 20 金，天命增加 4。");
            bool exam = Drama.CanHoldExamThisYear(k);
            ActionButton(exams, k, !exam ? "本年已经开科" : pool.Count >= 6 ? "名额已满，请先委任" :
                ruler == null || ruler.money < 30 ? "私库不足 30 金" : "开科取士  ·  30 金",
                (out string m) => Drama.TryHoldExamNow(k, out m),
                exam && pool.Count < 6 && ruler != null && ruler.money >= 30);

            var cities = new List<City>();
            if (k.cities != null)
                foreach (City c in k.cities)
                    if (c != null && c.isAlive() && c.kingdom == k) cities.Add(c);
            cities.Sort((a, b) => CK3UprisingEventSystem.GetCityUnrest(b).CompareTo(CK3UprisingEventSystem.GetCityUnrest(a)));
            if (cities.Count == 0 || pool.Count == 0) return;
            int current = cities.FindIndex(c => c.id == cityId);
            if (current < 0) current = 0;
            City target = cities[current];
            cityId = target.id;
            var route = Native.CreateHRow(exams, 3f);
            int token = revision;
            Folio.Choice(route, "上一城", Folio.Language, () =>
            {
                if (!IsCurrent(k) || revision != token) return;
                cityId = cities[(current + cities.Count - 1) % cities.Count].id;
                Render(k, false);
            }, enabled:cities.Count > 1);
            Folio.Choice(route, Folio.Short(target.name, 10) + "  ·  动荡 " + CK3UprisingEventSystem.GetCityUnrest(target),
                Folio.Script, null, true);
            Folio.Choice(route, "下一城", Folio.Language, () =>
            {
                if (!IsCurrent(k) || revision != token) return;
                cityId = cities[(current + 1) % cities.Count].id;
                Render(k, false);
            }, enabled:cities.Count > 1);
            for (int i = 0; i < pool.Count; i++)
            {
                ExamScholar scholar = pool[i];
                int slot = i;
                var row = Native.CreateHRow(exams, 3f);
                Folio.Body(row, scholar.Year + " 年  ·  " + scholar.RankTitle + "  " + scholar.Name + "  ·  " + scholar.Specialty);
                ActionButton(row, k, "委任", (out string m) => Drama.TryAppointScholarToCity(k, slot, target, out m),
                    valid:() => target.isAlive() && target.kingdom == k && target.id == cityId &&
                        Drama.GetExamScholars(k).IndexOf(scholar) == slot);
            }
        }

        private static void Prisoners(Kingdom k, List<CaptiveRecord> prisoners)
        {
            string emperor;
            if (Drama.IsHoldingPuppetEmperor(k, out emperor))
            {
                var royal = Folio.Panel(content, Folio.Script, "奉天子  ·  " + emperor, "奉迎期间每年获得 3 威望。归政将解除对应的附庸关系。");
                ActionButton(royal, k, "归政并释放", (out string m) => Drama.ReleasePuppetEmperor(k, out m));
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
                if (confirmCaptive == id)
                {
                    ActionButton(row, k, "确认处决 " + Folio.Short(prisoner.ActorName), (out string m) =>
                        Drama.TryExecuteCaptive(k, id, out m), danger:true, valid:valid);
                    Folio.Choice(row, "暂缓", Folio.Language, () =>
                    {
                        if (IsCurrent(k) && confirmCaptive == id) { confirmCaptive = 0; Render(k, false); }
                    });
                    continue;
                }
                ActionButton(row, k, "索赎", (out string m) => Drama.TryRansomCaptive(k, id, out m), valid:valid);
                ActionButton(row, k, "招降", (out string m) => Drama.TryRecruitCaptive(k, id, out m), valid:valid);
                ActionButton(row, k, "释放", (out string m) => Drama.TryReleaseCaptive(k, id, out m), valid:valid);
                int token = revision;
                Folio.Choice(row, "处决…", Red, () =>
                {
                    if (!IsCurrent(k) || !Authorized(k) || revision != token || !valid()) return;
                    confirmCaptive = id;
                    Render(k, false);
                }, enabled:Authorized(k));
            }
        }
    }
}
