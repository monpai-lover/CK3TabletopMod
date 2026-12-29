using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;

namespace CK3TabletopMod
{
    internal static partial class CK3CultureExchange
    {
        private static long viewCulture, selectedTown;
        private static bool outgoing, choosing;
        private static Reform? preview;
        private static int generation;

        // WorldBox reuses native windows. A button belongs to exactly one rendering
        // of one culture in one world, even when save files happen to reuse IDs.
        private sealed class View
        {
            private readonly int issue = ++generation;
            private readonly int year = Date.getCurrentYear();
            private readonly Ledger book = ledger;
            private readonly bool lord = CK3LordPlaySystem.IsActive;
            private readonly Kingdom player = CK3LordPlaySystem.GetPlayerKingdom();
            private readonly long ruler = CK3LordPlaySystem.PlayerActorId;
            private readonly Transform header;
            private readonly Culture subject;
            private readonly UnityAction refresh;

            internal View(Transform header, Culture subject, UnityAction refresh)
            {
                this.header = header;
                this.subject = subject;
                this.refresh = refresh;
            }

            internal UnityAction Bind(UnityAction action, bool edit = false)
            {
                return () =>
                {
                    if (issue != generation || header == null || !header.gameObject.activeInHierarchy ||
                        !CK3InstitutionSystem.Ready || CK3MapReplaySystem.IsReplaying ||
                        !Ready() || !ReferenceEquals(book, ledger) || !ScrollWindow.isCurrentWindow("culture") ||
                        SelectedMetas.selected_culture != subject || subject.data == null || !subject.isAlive() || subject.isRekt() ||
                        subject.id != viewCulture || World.world.cultures == null || World.world.cultures.get(viewCulture) != subject) return;
                    if (edit && (year != Date.getCurrentYear() || lord != CK3LordPlaySystem.IsActive ||
                        (lord && (player != CK3LordPlaySystem.GetPlayerKingdom() || ruler != CK3LordPlaySystem.PlayerActorId))))
                    {
                        Folio.Toast("年份或领主已变，请核对当前师承。");
                        refresh();
                        return;
                    }
                    action();
                };
            }
        }

        internal static bool SelectTown(Culture culture, City city)
        {
            if (!Ready() || !ValidCity(city) || new Network().Find(city).Study.Host != culture.id) return false;
            ResetView();
            viewCulture = culture.id;
            selectedTown = city.id;
            return true;
        }

        private static void ResetView()
        {
            generation++;
            viewCulture = selectedTown = 0;
            outgoing = choosing = false;
            preview = null;
        }

        internal static void Build(Transform parent, Culture culture, WanguoCultureRecord rec, UnityAction refresh)
        {
            // Only the render requested by a slot click may show its confirmation.
            // Changing tabs, years or towns always discards the pending choice.
            Reform? proposal = preview;
            preview = null;
            if (!Ready() || culture == null || culture.data == null || !culture.isAlive() || culture.isRekt() || rec == null || rec.CultureId != culture.id)
            {
                Folio.Body(parent, "待城邑安定后再访传习所。");
                return;
            }

            var network = new Network();
            var imports = new List<Route>();
            var exports = new List<Route>();
            var graduates = new List<long>();
            bool canReform = rec.HybridCount < HybridLimit && rec.Traditions != null && rec.Traditions.Length == 3 &&
                CK3WanguoMetaSystem.CanReformCulture(culture);
            int learned = 0;
            foreach (City city in World.world.cities.list)
            {
                Route route = network.Find(city);
                if (route.Study.Host == culture.id)
                {
                    imports.Add(route);
                    if (route.Study.Learned)
                    {
                        learned++;
                        if (canReform && city.getCulture() == culture && CanOrder(city)) graduates.Add(city.id);
                    }
                }
                if (route.Study.Origin == culture.id) exports.Add(route);
            }

            if (viewCulture != culture.id)
            {
                ResetView();
                viewCulture = culture.id;
                outgoing = imports.Count == 0 && exports.Count > 0;
            }

            var header = Folio.Panel(parent, Folio.Culture, "风物驿路  ·  " + Folio.Short(culture.name),
                "第 " + Date.getCurrentYear() + " 年    本地已立坊 " + learned + " 城    文化融合 " +
                rec.HybridCount + " / " + HybridLimit);
            var view = new View(header, culture, refresh);
            var tabs = Native.CreateHRow(header, 4f);
            Folio.Choice(tabs, "传入本地   " + imports.Count, Folio.Culture,
                view.Bind(() => Switch(false, 0, refresh)), !outgoing);
            Folio.Choice(tabs, "传往异乡   " + exports.Count, Folio.Culture,
                view.Bind(() => Switch(true, 0, refresh)), outgoing);
            if (graduates.Count > 0 && (outgoing || imports.Count > 1))
            {
                graduates.Sort();
                long next = graduates[(graduates.IndexOf(selectedTown) + 1) % graduates.Count];
                Folio.Choice(tabs, "可融合   " + graduates.Count + " 城", Native.ColGold,
                    view.Bind(() => Switch(false, next, refresh)));
            }

            List<Route> routes = outgoing ? exports : imports;
            if (routes.Count == 0)
            {
                var box = Folio.Panel(parent, Folio.Culture, outgoing ? "尚未远传" : "尚无外来技艺");
                if (rec.Traditions != null) Folio.Body(box, "本地传承   " + string.Join("  ·  ", rec.Traditions), Native.ColGold);
                Folio.Body(box, "异乡成年的居民可在城内传授故乡技艺。邻城、同国都城和相邻丝路商埠也能传入本地尚无的传统。");
                Folio.Body(box, "交战双方暂停往来，城邑失守时停教停学。");
                Folio.Body(box, "每城只设一坊。学成后可转授邻城，也可选择一项本地传统与之替换。");
                return;
            }

            routes.Sort((a, b) =>
            {
                if (a.Focused != b.Focused) return b.Focused.CompareTo(a.Focused);
                if (a.Open != b.Open) return b.Open.CompareTo(a.Open);
                if (a.Study.Progress != b.Study.Progress) return b.Study.Progress.CompareTo(a.Study.Progress);
                return a.Study.Town.CompareTo(b.Study.Town);
            });
            int index = routes.FindIndex(r => r.Study.Town == selectedTown);
            if (index < 0) { index = 0; choosing = false; }
            Route shown = routes[index];
            selectedTown = shown.Study.Town;
            RectTransform list = Native.CreateHRow(header, 3f);
            int start = index / 3 * 3;
            if (routes.Count > 3)
                Native.CreateButton(list, "上页", 31, 20,
                    view.Bind(() => Switch(outgoing, routes[start == 0 ? routes.Count - 1 : start - 1].Study.Town, refresh)));
            for (int i = start; i < Math.Min(start + 3, routes.Count); i++)
            {
                Lesson item = routes[i].Study;
                string status = item.Learned ? "立坊" : (routes[i].Open ? item.Progress + "%" : "停传");
                Folio.Choice(list, CityName(item.Town, 6) + "  " + status, Folio.Culture,
                    view.Bind(() => Switch(outgoing, item.Town, refresh)), i == index);
            }
            if (routes.Count > 3)
                Native.CreateButton(list, "下页", 31, 20,
                    view.Bind(() => Switch(outgoing, routes[start + 3 >= routes.Count ? 0 : start + 3].Study.Town, refresh)));

            City target = World.world.cities.get(selectedTown);
            if (!ValidCity(target)) return;
            ShowRoute(parent, shown, target, index + 1, routes.Count, view, network);
            if (outgoing)
            {
                var links = Native.CreateHRow(parent, 3f);
                Folio.Choice(links, "前往受业文化  ·  " + Folio.Short(target.getCulture().name),
                    Folio.Culture, view.Bind(() =>
                    {
                        if (!ValidCity(target) || target.id != shown.Study.Town) return;
                        Culture host = target.getCulture();
                        if (host == null || host.data == null || !host.isAlive() || host.id != shown.Study.Host) { refresh(); return; }
                        ResetView();
                        viewCulture = host.id;
                        selectedTown = target.id;
                        CK3MetaWideWindowPatches.OpenCulture(host);
                    }));
                Folio.Body(parent, "受业方决定传习重点与师承。立坊后，技艺可从当地继续传往邻城。", CK3WanguoTheme.ColMuted);
                return;
            }
            if (shown.Occupied) return;
            if (!CanOrder(target))
            {
                Folio.Body(parent, "领主模式下仅可安排本国城邑的传习。", CK3WanguoTheme.ColMuted);
                return;
            }
            var alternatives = new List<Route>();
            network.Find(target, alternatives);
            alternatives.RemoveAll(r => r.Study.Tradition == shown.Study.Tradition);
            alternatives.Sort((a, b) => string.CompareOrdinal(a.Study.Tradition, b.Study.Tradition));
            long realmId = target.kingdom.id;
            if (!shown.Study.Learned || choosing || alternatives.Count > 0)
            {
                var controls = Native.CreateHRow(parent, 4f);
                if (!shown.Study.Learned)
                    Folio.Choice(controls, shown.Focused ? "撤回本国扶持" : "列为本国重点  +4 / 年",
                        Folio.Culture, view.Bind(() => Change(target, realmId, shown, null, refresh), true),
                        shown.Focused, shown.Open || shown.Focused);
                Folio.Choice(controls, choosing ? "返回本业" : "另择师承  " + alternatives.Count, Native.ColGold,
                    view.Bind(() => { choosing = !choosing; refresh(); }, true), choosing, choosing || alternatives.Count > 0);
            }

            if (choosing)
            {
                var swap = Folio.Panel(parent, Native.ColGold, "改学其他技艺",
                    "选择后放弃本城原有进度和收益，从零学起。");
                foreach (Route candidate in alternatives)
                {
                    Lesson lesson = candidate.Study;
                    var row = Native.CreateHRow(swap, 0);
                    Folio.Choice(row, TeacherName(lesson, 8) + "  ·  " + lesson.Tradition + "    " +
                        GiftText(lesson.Tradition), Native.ColGold,
                        view.Bind(() => Change(target, realmId, shown, candidate, refresh), true));
                }
            }
            else if (shown.Study.Learned)
            {
                if (rec.HybridCount >= HybridLimit)
                    Folio.Body(parent, "本文化已完成三次融合。保留本坊，可继续享有岁效并向邻城传艺。", Native.ColGold);
                else if (!canReform || target.getCulture() != culture)
                    Folio.Body(parent, "领主可在本国主文化中融合学成的技艺。", CK3WanguoTheme.ColMuted);
                else
                    ShowReform(parent, culture, rec, target, shown.Study, proposal, view, refresh);
            }
            else
            {
                long prior;
                if (!shown.Focused && shown.Open && ledger.Focus.TryGetValue(realmId, out prior))
                    Folio.Body(parent, "本国目前扶持" + CityName(prior, 10) + "，改扶持本城将撤回该地加成。", Native.ColAmber);
                Folio.Body(parent, "每国可扶持一城，传习保留原有文化与母语。学成立坊后可向邻城传艺，也可融合为本地传统。",
                    CK3WanguoTheme.ColMuted);
            }
        }

        private static void ShowReform(Transform parent, Culture culture, WanguoCultureRecord rec, City town,
            Lesson study, Reform? proposal, View view, UnityAction refresh)
        {
            bool confirm = proposal.HasValue && proposal.Value.Study.Town == town.id &&
                proposal.Value.Matches(ledger, town.kingdom.id, culture.id, rec.Traditions, rec.HybridCount, Date.getCurrentYear());
            var box = Folio.Panel(parent, Native.ColGold, confirm ? "文化融合  ·  核对新旧传统" : "文化融合  ·  选择要替换的传统");
            Folio.Body(box, "纳入「" + study.Tradition + "」  " + CK3WanguoMetaSystem.GetCultureTraditionEffectZh(study.Tradition), Folio.Culture);
            if (!confirm)
            {
                var slots = Native.CreateHRow(box, 3f);
                for (int i = 0; i < rec.Traditions.Length; i++)
                {
                    var option = new Reform(study, town.kingdom.id, i, rec.Traditions[i], rec.HybridCount);
                    Folio.Choice(slots, "替换「" + option.Former + "」", Native.ColGold,
                        view.Bind(() => { preview = option; refresh(); }, true));
                }
                return;
            }

            Reform chosen = proposal.Value;
            Folio.Body(box, "失去「" + chosen.Former + "」  " + CK3WanguoMetaSystem.GetCultureTraditionEffectZh(chosen.Former), Native.ColAmber);
            Folio.Body(box, "本文化各城停止领取此艺的立坊岁效，融合次数将增至 " + (chosen.Count + 1) + " / " + HybridLimit + "。");
            var row = Native.CreateHRow(box, 4f);
            Folio.Choice(row, "取消", Native.ColGold, view.Bind(refresh));
            Folio.Choice(row, "确认融合「" + study.Tradition + "」", Folio.Culture, view.Bind(() =>
            {
                string message;
                Adopt(culture, town, chosen, out message);
                Folio.Toast(message);
                refresh();
            }, true));
        }

        private static void Switch(bool showOutgoing, long town, UnityAction refresh)
        {
            outgoing = showOutgoing;
            selectedTown = town;
            choosing = false;
            refresh();
        }

        private static string CityName(long id, int length)
        {
            City city = World.world.cities.get(id);
            return ValidCity(city) ? Folio.Short(city.name, length) : "故城";
        }

        private static void Visit(long id)
        {
            if (!Ready()) return;
            City city = World.world.cities.get(id);
            if (!ValidCity(city)) { Folio.Toast("此城已不复存在。"); return; }
            if (World.world.move_camera != null) World.world.move_camera.focusOn(city.city_center);
            SelectedMetas.selected_city = city;
            ScrollWindow.showWindow("city");
        }

        private static string RoadName(Road road)
        {
            if (road == Road.Residents) return "同城授艺";
            return road == Road.Silk ? "丝路商队" : road == Road.Capital ? "都城驿使" : "邻里往来";
        }

        private static string Interrupted(City target, Lesson lesson)
        {
            if (lesson.Road == Road.Residents) return "城内已无此艺的授业者";
            City teacher = World.world.cities.get(lesson.Teacher);
            if (!ValidCity(teacher)) return "原授业城已不复存在";
            if (CK3WarSystem.IsCityOccupied(teacher)) return "授业城失守";
            if (target.kingdom != teacher.kingdom && target.kingdom.isEnemy(teacher.kingdom)) return "两国交战";
            if (lesson.Road == Road.Silk) return "丝路中断或商埠已无此技";
            return "两城往来中断或师承有变";
        }

        private static string GiftText(string tradition)
        {
            switch (LocalGift(tradition))
            {
                case Gift.Wheat: return "粮仓小麦 +3";
                case Gift.Bread: return "粮仓面包 +2";
                case Gift.Coin: return "城主私库 +1 金";
                case Gift.School: return "城主经验 +3";
                case Gift.Drill: return "驻军前 3 人经验各 +2";
                case Gift.Interpreter: return "城内动荡 −1";
                default: return "城内动荡 −2";
            }
        }

        private static string GiftCondition(City town, Gift gift)
        {
            switch (gift)
            {
                case Gift.Bread:
                case Gift.Wheat:
                    if (!town.hasStockpiles()) return "本城暂无粮仓，建成后方可收粮。";
                    break;
                case Gift.School:
                case Gift.Coin:
                    if (!Resident(town.leader, town)) return "本城暂无城主，待任命后方可受益。";
                    if (gift == Gift.Coin && town.leader.money >= 99999) return "城主私库已满。";
                    if (gift == Gift.School && !town.leader.asset.can_level_up) return "现任城主无法获得经验。";
                    break;
                case Gift.Drill:
                    if (town.army == null || !town.army.isAlive() || town.army.units == null || town.army.units.Count == 0)
                        return "本城暂无驻军，待成军后方可操练。";
                    break;
            }
            return null;
        }

        private static string Breakdown(Route r)
        {
            var note = new StringBuilder(RoadName(r.Study.Road)).Append(" +").Append(r.Base);
            if (r.Speech != 0) note.Append("   互懂 +").Append(r.Speech);
            if (r.Merchant) note.Append("   商旅 +2");
            if (r.Academy) note.Append("   文教 +2");
            if (r.Policy != 0) note.Append(r.Policy > 0 ? "   自治 +2" : "   迁民 −2");
            if (r.Focused) note.Append("   扶持 +4");
            if (r.Study.Relay) note.Append("   转授 −2");
            if (r.Unrest) note.Append("   动荡 −2");
            if (r.Annual == 1) note.Append("   最低 +1");
            return note.ToString();
        }

        private static void ShowStations(Transform parent, Lesson lesson, View view, Network network)
        {
            int source = network.StationProsperity(lesson.Teacher);
            int destination = network.StationProsperity(lesson.Town);
            if (source < 0 || destination < 0) return;
            int threshold = SilkGoal(source, destination);
            Folio.Body(parent, threshold == 0 ? "两站繁荣均达 80%，丝路传习已获最高加成。" :
                "两站繁荣均达 " + threshold + "% 时，商队每年可多传 1 点。点站名查看护商费用。", Native.ColGold);
            var row = Native.CreateHRow(parent, 5f);
            void Station(long id, int prosperity)
            {
                City city = World.world.cities.get(id);
                if (!ValidCity(city)) return;
                Kingdom realm = city.kingdom;
                long realmId = realm.id;
                int deficit = threshold - prosperity;
                Color ink = deficit > 0 ? Native.ColAmber : Folio.Culture;
                string gap = deficit > 0 ? "  差 " + deficit : "";
                Folio.Choice(row, CityName(id, 6) + "驿  " + prosperity + "%" + gap + "  →", ink, view.Bind(() =>
                {
                    if (ValidCity(city) && city.id == id && city.kingdom == realm && realm.id == realmId)
                        CK3GrandStrategyNativeWindow.Open(realm, CK3GrandStrategyNativeWindow.TabSilkRoad);
                    else Folio.Toast("驿站归属已变，请重看传习路线。");
                }));
            }
            Station(lesson.Teacher, source);
            Station(lesson.Town, destination);
        }

        private static void ShowRoute(Transform parent, Route route, City target, int index, int count, View view, Network network)
        {
            Lesson s = route.Study;
            Color accent = route.Occupied || (!route.Open && !s.Learned) ? Native.ColAmber : Folio.Culture;
            Culture origin = World.world.cultures != null ? World.world.cultures.get(s.Origin) : null;
            string from = origin != null && origin.data != null && origin.isAlive() ? Folio.Short(origin.name, 9) : "远方旧俗";
            string title = s.Tradition + "   ·   " + (s.Learned ? "立坊" : s.Progress >= 50 ? "授艺" : "访学") +
                "  " + s.Progress + "%      " + index + " / " + count;
            var box = Folio.Panel(parent, accent, title,
                from + (s.Relay ? " 经他乡转授 " : " 传入 ") + Folio.Short(target.getCulture().name, 9) +
                "   ·   " + Folio.Short(target.kingdom.name, 9) + "领");
            DrawRoad(box, route);
            var journey = Native.CreateHRow(box, 5);
            if (s.Road == Road.Residents)
            {
                Actor teacher = CK3DynastySystem.TryFindLiveActor(s.Teacher);
                Folio.Choice(journey, "师傅  " + TeacherName(s, 8), Native.ColGold, view.Bind(() =>
                {
                    if (teacher != null && teacher.data != null && CK3DynastySystem.TryFindLiveActor(s.Teacher) == teacher)
                        CK3MetaWideWindowPatches.JumpToLiveActor(teacher);
                    else Folio.Toast("授业者已故。");
                }), false, teacher != null);
            }
            else Folio.Choice(journey, "师承  " + CityName(s.Teacher, 8), Native.ColGold,
                view.Bind(() => Visit(s.Teacher)), false, ValidCity(World.world.cities.get(s.Teacher)));
            Folio.Choice(journey, "受业  " + CityName(s.Town, 8), Folio.Culture, view.Bind(() => Visit(s.Town)));
            if (route.Occupied)
                Folio.Body(box, "受业城失守，暂停传习与收益，保留技艺。", accent);
            else if (s.Learned)
                Folio.Body(box, "第 " + s.LearnedYear + " 年经" + RoadName(s.Road) + "传成，现可向外授艺。", accent);
            else if (!route.Open)
                Folio.Body(box, Interrupted(target, s) + "。每年退 5 点，归零后另寻师承。", accent);
            else
            {
                Folio.Body(box, "每年 +" + route.Annual + " 点    预计 " +
                    ((100 - s.Progress + route.Annual - 1) / route.Annual) + " 年立坊", accent, 9);
                Folio.Body(box, Breakdown(route));
                if (s.Road == Road.Silk) ShowStations(box, s, view, network);
                Actor interpreter = route.Interpreter > 0 ? CK3DynastySystem.TryFindLiveActor(route.Interpreter) : null;
                if (interpreter != null)
                {
                    Folio.Choice(box, "本路通事  ·  " + Folio.Short(interpreter.getName(), 9) +
                        "  ·  互通 " + route.Comprehension + "%  →", Folio.Language, view.Bind(() =>
                    {
                        if (CK3DynastySystem.TryFindLiveActor(route.Interpreter) == interpreter &&
                            (interpreter.kingdom == target.kingdom || interpreter.kingdom?.id == route.TeacherRealm))
                            CK3MetaWideWindowPatches.JumpToLiveActor(interpreter);
                        else Folio.Toast("通事已离任，请复核传习路线。");
                    }));
                }
                else Folio.Body(box, "互通 " + route.Comprehension + "%  ·  " +
                    (string.IsNullOrEmpty(route.Channel) ? "尚无共同文字或两地通事" : route.Channel), Folio.Language);
            }
            Folio.Body(box, "立坊岁效    " + GiftText(s.Tradition), Native.ColGold);
            string condition = GiftCondition(target, LocalGift(s.Tradition));
            if (condition != null) Folio.Body(box, condition, Native.ColAmber);
        }

        private static void DrawRoad(Transform parent, Route route)
        {
            var lane = new GameObject("ExchangeRoad", typeof(RectTransform), typeof(CK3CultureRoad),
                typeof(UnityEngine.UI.LayoutElement));
            lane.transform.SetParent(parent, false);
            var size = lane.GetComponent<UnityEngine.UI.LayoutElement>();
            size.minHeight = size.preferredHeight = 44f;
            size.flexibleWidth = 1f;
            var scene = lane.GetComponent<CK3CultureRoad>();
            scene.raycastTarget = false;
            scene.Channel = route.Study.Road;
            scene.Progress = route.Study.Progress;
            scene.Halted = route.Occupied || (!route.Open && !route.Study.Learned);
        }

        private static void Change(City target, long realmId, Route expected, Route? replacement, UnityAction refresh)
        {
            if (!Ready()) return;
            if (!CanOrder(target) || target.id != expected.Study.Town || target.kingdom.id != realmId)
            {
                Folio.Toast("受业城归属已变，请重新选择。");
                refresh();
                return;
            }
            var alternatives = new List<Route>();
            Route current = new Network().Find(target, alternatives);
            if (!current.Matches(expected))
            {
                Folio.Toast("师承或传习进度已有变化，请重新选择。");
                refresh();
                return;
            }
            if (replacement.HasValue)
            {
                Lesson chosen = replacement.Value.Study;
                Route valid = alternatives.Find(r => r.Matches(replacement.Value));
                if (!valid.Open || chosen.Tradition == current.Study.Tradition)
                {
                    Folio.Toast("这条师承已中断。");
                    refresh();
                    return;
                }
                ledger.Studies[chosen.Town] = valid.Study;
                Folio.Toast(CityName(chosen.Town, 10) + "开始研习「" + chosen.Tradition + "」。");
            }
            else if (current.Focused) ledger.Focus.Remove(target.kingdom.id);
            else if (current.Open) ledger.Focus[target.kingdom.id] = target.id;
            choosing = false;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            refresh();
        }
    }
}
