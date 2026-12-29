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

        private static void ResetView()
        {
            viewCulture = selectedTown = 0;
            outgoing = choosing = false;
        }

        internal static void Build(Transform parent, Culture culture, WanguoCultureRecord rec, UnityAction refresh)
        {
            if (!Ready() || culture == null || !culture.isAlive() || rec == null)
            {
                Folio.Body(parent, "待城邑安定后再访传习所。");
                return;
            }

            var network = new Network();
            var imports = new List<Route>();
            var exports = new List<Route>();
            int learned = 0;
            foreach (City city in World.world.cities.list)
            {
                Route route = network.Find(city);
                if (route.Study.Host == culture.id)
                {
                    imports.Add(route);
                    if (route.Study.Learned) learned++;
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
                "第 " + Date.getCurrentYear() + " 年    本地已立坊 " + learned + " 城    旧俗与母语仍由当地保留");
            var tabs = Native.CreateHRow(header, 4f);
            Folio.Choice(tabs, "传入本地   " + imports.Count, Folio.Culture,
                () => Switch(false, 0, refresh), !outgoing);
            Folio.Choice(tabs, "传往异乡   " + exports.Count, Folio.Culture,
                () => Switch(true, 0, refresh), outgoing);

            List<Route> routes = outgoing ? exports : imports;
            if (routes.Count == 0)
            {
                var box = Folio.Panel(parent, Folio.Culture, outgoing ? "尚未远传" : "尚无外来技艺");
                if (rec.Traditions != null) Folio.Body(box, "本地传承   " + string.Join("  ·  ", rec.Traditions), Native.ColGold);
                Folio.Body(box, "异俗经邻城、同国都城或相邻丝路商埠传来。两地需有不同的传统，且师徒两城未失守、两国未交战。");
                Folio.Body(box, "已立坊的城市也能向同文化的邻城转授所学。每城只设一坊。");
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
                    () => Switch(outgoing, routes[start == 0 ? routes.Count - 1 : start - 1].Study.Town, refresh));
            for (int i = start; i < Math.Min(start + 3, routes.Count); i++)
            {
                Lesson item = routes[i].Study;
                string status = item.Learned ? "立坊" : (routes[i].Open ? item.Progress + "%" : "停传");
                Folio.Choice(list, CityName(item.Town, 6) + "  " + status, Folio.Culture,
                    () => Switch(outgoing, item.Town, refresh), i == index);
            }
            if (routes.Count > 3)
                Native.CreateButton(list, "下页", 31, 20,
                    () => Switch(outgoing, routes[start + 3 >= routes.Count ? 0 : start + 3].Study.Town, refresh));

            City target = World.world.cities.get(selectedTown);
            if (!ValidCity(target)) return;
            ShowRoute(parent, shown, target, index + 1, routes.Count);
            if (outgoing)
            {
                var links = Native.CreateHRow(parent, 3f);
                Folio.Choice(links, "前往受业文化  ·  " + Folio.Short(target.getCulture().name),
                    Folio.Culture, () =>
                    {
                        if (!Ready() || !ValidCity(target) || World.world.cities.get(shown.Study.Town) != target) return;
                        Culture host = target.getCulture();
                        if (host == null || !host.isAlive() || host.id != shown.Study.Host) { refresh(); return; }
                        ResetView();
                        viewCulture = host.id;
                        selectedTown = target.id;
                        CK3MetaWideWindowPatches.OpenCulture(host);
                    });
                Folio.Body(parent, "受业方决定传习重点与师承。立坊后，技艺可从当地继续传往邻城。", CK3WanguoTheme.ColMuted);
                return;
            }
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
            var controls = Native.CreateHRow(parent, 4f);
            Folio.Choice(controls, shown.Focused ? "撤回本国扶持" : "列为本国重点  +4 / 年",
                Folio.Culture, () => Change(target, realmId, shown.Study, null, refresh), shown.Focused, shown.Open || shown.Focused);
            Folio.Choice(controls, choosing ? "返回本业" : "另择师承  " + alternatives.Count, Native.ColGold,
                () => { choosing = !choosing; refresh(); }, choosing, choosing || alternatives.Count > 0);

            if (choosing)
            {
                var swap = Folio.Panel(parent, Native.ColGold, "改学其他技艺",
                    "选择后放弃本城原有进度和收益，从零学起。");
                foreach (Route candidate in alternatives)
                {
                    Lesson lesson = candidate.Study;
                    var row = Native.CreateHRow(swap, 0);
                    Folio.Choice(row, CityName(lesson.Teacher, 8) + "  ·  " + lesson.Tradition + "    " +
                        GiftText(lesson.Tradition), Native.ColGold,
                        () => Change(target, realmId, shown.Study, lesson, refresh));
                }
            }
            else
            {
                Folio.Body(parent, "每国可扶持一城。技艺学成后在当地立坊，邻城可再传。择新师会舍弃旧业。",
                    CK3WanguoTheme.ColMuted);
            }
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
            return road == Road.Silk ? "丝路商队" : road == Road.Capital ? "都城驿使" : "邻里往来";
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

        private static void ShowRoute(Transform parent, Route route, City target, int index, int count)
        {
            Lesson s = route.Study;
            Color accent = route.Occupied || (!route.Open && !s.Learned) ? Native.ColAmber : Folio.Culture;
            Culture origin = World.world.cultures != null ? World.world.cultures.get(s.Origin) : null;
            string from = origin != null && origin.isAlive() ? Folio.Short(origin.name, 9) : "远方旧俗";
            string title = s.Tradition + "   ·   " + (s.Learned ? "立坊" : s.Progress >= 50 ? "授艺" : "访学") +
                "  " + s.Progress + "%      " + index + " / " + count;
            var box = Folio.Panel(parent, accent, title,
                from + (s.Relay ? " 经他乡转授 " : " 传入 ") + Folio.Short(target.getCulture().name, 9) +
                "   ·   " + Folio.Short(target.kingdom.name, 9) + "领");
            var journey = Native.CreateHRow(box, 5);
            Folio.Choice(journey, "师承  " + CityName(s.Teacher, 8), Native.ColGold,
                () => Visit(s.Teacher), false, ValidCity(World.world.cities.get(s.Teacher)));
            DrawRoad(journey, s.Progress, accent);
            Folio.Choice(journey, "受业  " + CityName(s.Town, 8), Folio.Culture, () => Visit(s.Town));
            if (route.Occupied)
                Folio.Body(box, "受业城失守，暂停传习与收益，保留技艺。", accent);
            else if (s.Learned)
                Folio.Body(box, "第 " + s.LearnedYear + " 年经" + RoadName(s.Road) + "传成，现可向外授艺。", accent);
            else if (!route.Open)
                Folio.Body(box, "师承中断，查验战乱、商道或传授方传统。每年退 5 点，归零后另寻师承。", accent);
            else
            {
                Folio.Body(box, "每年 +" + route.Annual + " 点    预计 " +
                    ((100 - s.Progress + route.Annual - 1) / route.Annual) + " 年立坊", accent, 9);
                Folio.Body(box, Breakdown(route));
            }
            Folio.Body(box, "立坊岁效    " + GiftText(s.Tradition), Native.ColGold);
        }

        // The route is a miniature itinerary. Marker and ledger number share the same progress.
        private static void DrawRoad(Transform parent, int progress, Color accent)
        {
            var lane = new GameObject("ExchangeRoad", typeof(RectTransform), typeof(UnityEngine.UI.LayoutElement));
            lane.transform.SetParent(parent, false);
            var layout = lane.GetComponent<UnityEngine.UI.LayoutElement>();
            layout.minHeight = layout.preferredHeight = 16;
            layout.preferredWidth = layout.minWidth = 88;
            float t = progress / 100f;
            Mark(lane.transform, 0f, 1f, 0f, 2f, CK3WanguoTheme.ColMuted);
            if (progress > 0) Mark(lane.transform, 0f, t, 0f, 2f, accent);
            for (int i = 0; i < 3; i++)
                Mark(lane.transform, i * 0.5f, i * 0.5f, 3f, 6f, i * 50 <= progress ? accent : CK3WanguoTheme.ColMuted);
            var seal = Mark(lane.transform, t, t, 7f, 7f, Native.ColGold);
            seal.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        private static RectTransform Mark(Transform parent, float begin, float end, float w, float h, Color color)
        {
            var obj = new GameObject("Waymark", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rect = obj.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(begin, 0.5f);
            rect.anchorMax = new Vector2(end, 0.5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = Vector2.zero;
            var image = obj.GetComponent<UnityEngine.UI.Image>();
            image.raycastTarget = false;
            image.color = color;
            return rect;
        }

        private static bool CanOrder(City target)
        {
            return ValidCity(target) && (!CK3LordPlaySystem.IsActive || CK3LordPlaySystem.GetPlayerKingdom() == target.kingdom);
        }

        private static void Change(City target, long realmId, Lesson expected, Lesson? replacement, UnityAction refresh)
        {
            if (!Ready()) return;
            if (!CanOrder(target) || World.world.cities.get(expected.Town) != target || target.kingdom.id != realmId)
            {
                Folio.Toast("受业城归属已变，请重新选择。");
                refresh();
                return;
            }
            var alternatives = new List<Route>();
            Route current = new Network().Find(target, alternatives);
            if (!current.Study.SamePractice(expected) || current.Study.Progress != expected.Progress)
            {
                Folio.Toast("传习进度已有变化，请重新选择。");
                refresh();
                return;
            }
            if (replacement.HasValue)
            {
                Lesson chosen = replacement.Value;
                Route valid = alternatives.Find(r => r.Study.SamePractice(chosen) && r.Study.Teacher == chosen.Teacher);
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
