using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;

namespace CK3TabletopMod
{
    internal static partial class CK3FaithSystem
    {
        private static long viewFaith, viewTown;
        private static Rite selected;

        private static void ResetView()
        {
            viewFaith = viewTown = 0;
            selected = Rite.Pilgrimage;
        }

        // The native scroll window is pooled. Ignore delayed events from a hidden
        // page, a superseded set of controls, or a world with recycled object IDs.
        private static UnityAction WhileOpen(Transform panel, UnityAction click)
        {
            MapStats map = loaded;
            long faithId = viewFaith;
            return () =>
            {
                if (panel == null || !panel.gameObject.activeInHierarchy || !ScrollWindow.isCurrentWindow("religion") ||
                    !Ready() || !ReferenceEquals(map, loaded) || faithId != viewFaith) return;
                Religion faith = SelectedMetas.selected_religion;
                if (Live(faith) && faith.id == faithId && World.world.religions.get(faithId) == faith) click();
            };
        }

        private static void Choice(Transform parent, string label, Color accent, UnityAction click,
            bool active = false, bool enabled = true)
        {
            Folio.Choice(parent, label, accent, WhileOpen(parent, click), active, enabled);
        }

        internal static void Build(Transform parent, Religion religion, WanguoReligionRecord rec, UnityAction refresh)
        {
            if (!Ready() || !Live(religion) || rec == null || rec.ReligionId != religion.id)
            {
                Folio.Body(parent, "教众尚未聚齐。待世界安定后再访。");
                return;
            }
            int year = Date.getCurrentYear();
            var census = new Census(religion, rec, year);
            Treasury fund = ledger.Get(religion.id);
            if (viewFaith != religion.id)
            {
                ResetView();
                viewFaith = religion.id;
                if (census.Customs.Charitable) selected = Rite.Alms;
            }
            ShowShrine(parent, rec, year, census, fund);
            if (census.Towns.Count > 0)
                ShowCongregations(parent, religion, rec, census, fund, year, refresh);
            else Folio.Body(parent, "城中尚无信徒。待成年信徒定居后可供灯行礼。", Native.ColMuted);

            if (rec.Events == null || rec.Events.Count == 0) return;
            var log = Folio.Panel(parent, Folio.Faith, "近年教事");
            for (int i = rec.Events.Count - 1; i >= Math.Max(0, rec.Events.Count - 3); i--)
            {
                WanguoMetaEvent entry = rec.Events[i];
                if (entry != null) Folio.Body(log, "第 " + entry.Year + " 年  ·  " + entry.Kind + "    " +
                    Folio.Short(entry.SummaryZh, 90), i == rec.Events.Count - 1 ? Native.ColGold : Native.ColMuted);
            }
        }

        private static void DrawLamp(Transform parent, int amount)
        {
            GameObject go = new GameObject("TwelveLamps", typeof(RectTransform), typeof(CanvasRenderer),
                typeof(CK3FaithLamp), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            LayoutElement size = go.GetComponent<LayoutElement>();
            size.preferredWidth = size.minWidth = size.preferredHeight = size.minHeight = 62;
            var lamp = go.GetComponent<CK3FaithLamp>();
            lamp.raycastTarget = false;
            lamp.Incense = amount;
            Text caption = Native.CreateText(go.transform, amount.ToString(), 10,
                Native.ColGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            caption.raycastTarget = false;
            caption.rectTransform.anchorMin = Vector2.zero;
            caption.rectTransform.anchorMax = Vector2.one;
            caption.rectTransform.offsetMin = caption.rectTransform.offsetMax = Vector2.zero;
        }

        private static void ShowShrine(Transform parent, WanguoReligionRecord rec, int year, Census census, Treasury fund)
        {
            Customs customs = census.Customs;
            var box = Folio.Panel(parent, Folio.Faith, "十二灯台  ·  " + Folio.Short(rec.Name) + "      第 " + year + " 年");
            var row = Native.CreateHRow(box, 8);
            DrawLamp(row, fund.Incense);
            var details = Native.CreateVCol(row, 3f, true);
            Folio.Body(details, "香火  " + fund.Incense + " / " + Capacity + "     每年 +" + customs.Income +
                "    每盏 5 点", Native.ColGold, 9).fontStyle = FontStyle.Bold;
            Folio.Body(details, "教众 +" + customs.Offerings + "   圣城 +" + customs.ShrineGift +
                "   领袖 +" + customs.HeadGift + "   什一税 +" + customs.Tithe, Folio.Faith);
            Folio.Body(details, "在世 " + census.Members + " 人    " + census.Towns.Count + " 城    可供奉 " +
                census.FreeAdults + " 人");
            Folio.Body(details, "未失守城中的成年信徒满 1 / 20 / 100 人，岁献 1 / 2 / 3 点。", Native.ColMuted, 7);
            var links = Native.CreateHRow(box, 4);
            long seat = rec.HolyCityId, head = census.Head == null ? 0 : census.Head.id;
            Choice(links, "圣城  " + Name(census.Holy) + " · " + ShrineLabel(census.State), Native.ColGold,
                () => Visit(seat), enabled: Live(census.Holy));
            Choice(links, head == 0 ? "领袖虚席" : rec.HeadTitleZh + "  " + Folio.Short(census.Head.getName()),
                Folio.Faith, () => Inspect(head), enabled: head > 0);

            string benefit = "岁礼轮值   每年一名成年信徒基础经验 +" + customs.AnnualXp +
                "，所在城动荡 −" + customs.AnnualPeace + "。";
            Folio.Body(box, benefit + (customs.Teaching != null ? " 「" + customs.Teaching + "」加授经验。" : "") +
                (customs.Charitable ? " 行善济世加倍安民。" : ""));
            Actor singer = CK3DynastySystem.TryFindLiveActor(fund.Celebrant);
            if (Live(singer) && singer.religion != null && singer.religion.id == rec.ReligionId)
            {
                long actorId = singer.id;
                Choice(Native.CreateHRow(box, 0), "第 " + fund.LastYear + " 年领祷  ·  " +
                    Folio.Short(singer.getName()) + "     查看人物", Folio.Faith, () => Inspect(actorId));
            }
        }

        private static void Visit(long cityId)
        {
            if (!Ready()) return;
            City city = World.world.cities.get(cityId);
            if (!Live(city)) { Folio.Toast("城邑已不复存在。"); return; }
            if (World.world.move_camera != null) World.world.move_camera.focusOn(city.city_center);
            SelectedMetas.selected_city = city;
            ScrollWindow.showWindow("city");
        }

        private static void Inspect(long actorId)
        {
            if (!Ready()) return;
            Actor person = CK3DynastySystem.TryFindLiveActor(actorId);
            if (Live(person)) CK3MetaWideWindowPatches.JumpToLiveActor(person);
            else Folio.Toast("此人已离世。");
        }

        private static void ShowCongregations(Transform parent, Religion religion, WanguoReligionRecord rec,
            Census census, Treasury fund, int year, UnityAction refresh)
        {
            var towns = new List<Parish>(census.Towns.Values);
            towns.Sort((a, b) =>
            {
                if (a.Occupied != b.Occupied) return a.Occupied.CompareTo(b.Occupied);
                if ((a.Guide == null) != (b.Guide == null)) return a.Guide == null ? 1 : -1;
                if (a.Members != b.Members) return b.Members.CompareTo(a.Members);
                return a.City.id.CompareTo(b.City.id);
            });
            int index = towns.FindIndex(t => t.City.id == viewTown);
            if (index < 0) index = Math.Max(0, towns.FindIndex(t => CanDirect(t.City, religion)));
            Parish town = towns[index];
            viewTown = town.City.id;
            var box = Folio.Panel(parent, Folio.Faith, "教众集会  ·  选城行礼      " + (index + 1) + " / " + towns.Count,
                "全教每年共行一次大礼。各国宫廷还可每年供奉一次，补充香火并安抚本国教众。");
            int start = index / 3 * 3;
            var pages = Native.CreateHRow(box, 3);
            if (towns.Count > 3)
            {
                long prev = towns[start == 0 ? towns.Count - 1 : start - 1].City.id;
                Native.CreateButton(pages, "上页", 30, 20, WhileOpen(pages, () => { viewTown = prev; refresh(); }));
            }
            for (int i = start; i < Math.Min(towns.Count, start + 3); i++)
            {
                long id = towns[i].City.id;
                string label = Folio.Short(towns[i].City.name, 6) + (towns[i].Occupied ? "  失守" : "  " + towns[i].Members + "人");
                Choice(pages, label, Folio.Faith, () => { viewTown = id; refresh(); }, index == i);
            }
            if (towns.Count > 3)
            {
                long next = towns[start + 3 >= towns.Count ? 0 : start + 3].City.id;
                Native.CreateButton(pages, "下页", 30, 20, WhileOpen(pages, () => { viewTown = next; refresh(); }));
            }

            long townId = town.City.id, guide = town.Guide == null ? 0 : town.Guide.id;
            var people = Native.CreateHRow(box, 4);
            Choice(people, Name(town.City) + " · " + Folio.Short(town.City.kingdom.name, 7) + "领",
                Native.ColGold, () => Visit(townId));
            Choice(people, guide == 0 ? "主礼人虚席" : "主礼人  " + Folio.Short(town.Guide.getName()),
                Folio.Faith, () => Inspect(guide), enabled: guide > 0);

            Rite rite = selected;
            var plan = new Assembly(religion, census, town, rite, year);
            Folio.Body(box, "成年信徒  " + town.Adults + "     动荡  " + plan.Unrest + " / 100     宽容  " +
                rec.ToleranceScore + "     热忱  " + rec.ZealScore);
            var rites = Native.CreateHRow(box, 3);
            for (int i = 0; i < 3; i++)
            {
                Rite item = (Rite)i;
                Choice(rites, RiteName(item) + "   " + census.Customs.Cost(item) + " 香火", Folio.Faith,
                    () => { selected = item; refresh(); }, rite == item);
            }
            Folio.Body(box, Preview(rite, census, plan), Native.ColGold);

            string blocked = !CanDirect(town.City, religion) ? "领主模式下仅可为本国国教在本国城邑行礼。" :
                fund.LastRite == year ? "本教今年已行大礼，明年再聚。" : plan.Block;
            if (blocked == null && !fund.CanSpend(year, plan.Cost))
                blocked = "尚缺 " + Math.Max(0, plan.Cost - fund.Incense) + " 点香火，待来年供灯或由宫廷赞助。";
            if (blocked != null)
            {
                Folio.Body(box, blocked, Native.ColAmber);
                return;
            }
            long faith = religion.id, owner = town.City.kingdom.id, seat = rec.HolyCityId;
            int cost = plan.Cost;
            MapStats map = loaded;
            Choice(Native.CreateHRow(box, 0), "在" + Name(town.City) + "主持" + RiteName(rite) +
                "    香火  " + fund.Incense + " → " + (fund.Incense - cost), Native.ColGold, () =>
            {
                Folio.Toast(Convene(map, faith, townId, owner, seat, guide, year, rite, cost));
                refresh();
            }, true);
        }

        private static string Preview(Rite rite, Census census, Assembly plan)
        {
            Customs c = census.Customs;
            if (rite == Rite.Pilgrimage)
                return "赴圣城行礼   " + plan.People.Count + " / " + Pilgrims + " 名信徒，基础经验各 +" + c.PilgrimXp +
                    "，教派声望 +" + Renown + "。" + (c.PilgrimFaith ? " 朝圣教义减免 4 香火。" : "") +
                    (c.Teaching != null ? " 「" + c.Teaching + "」加授经验。" : "");
            if (rite == Rite.Alms)
                return "开设施济所   动荡最多 −" + c.Relief + "，为 " + plan.People.Count + " 名伤者各恢复至多 " +
                    Heal + " 点生命。" + (c.Inclusive ? " 宽容达 70，全城可受济。" : " 仅救治本教信徒。") +
                    (c.Charitable ? " 行善济世减免 3 香火。" : "");
            return "讲者基础经验 +" + PreacherXp + "，听众 " + plan.People.Count + " / " + c.Listeners +
                " 人，每人入教使教派声望 +1。" +
                " 热忱满 70、传教热忱、积极宣教各增一席。" + (c.KinOnly ? " 唯限本族。" : "") +
                (c.Friction > 0 ? " 宽容过低，有人入教时动荡 +" + c.Friction + "。" : "");
        }
    }
}
