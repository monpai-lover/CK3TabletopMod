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
        private static bool councilOpen;

        internal static bool SelectParish(Religion faith, City city)
        {
            if (!Ready() || !Live(faith) || !Live(city) || city.units == null) return false;
            bool present = false;
            foreach (Actor person in city.units)
                if (Live(person) && person.city == city && person.kingdom == city.kingdom && person.religion == faith)
                { present = true; break; }
            if (!present) return false;
            ++revision;
            ResetView();
            viewFaith = faith.id;
            viewTown = city.id;
            return true;
        }

        private static void ResetView()
        {
            viewFaith = viewTown = 0;
            selected = Rite.Pilgrimage;
            councilOpen = false;
        }

        // These windows are pooled. A callback is valid for one rendering of a
        // particular world, year, religion and role, including portrait clicks.
        private static int revision;

        private sealed class Page
        {
            private readonly int frame = ++revision, year = Date.getCurrentYear();
            private readonly long faithId = viewFaith;
            private readonly Ledger session = ledger;
            private readonly Religion faith;
            private readonly bool lord = CK3LordPlaySystem.IsActive;
            private readonly Kingdom player = CK3LordPlaySystem.GetPlayerKingdom();
            private readonly long rulerId = CK3LordPlaySystem.PlayerActorId;
            internal readonly UnityAction Refresh;

            internal Page(Religion subject, UnityAction refresh)
            {
                faith = subject;
                Refresh = refresh;
            }

            internal UnityAction WhileOpen(Transform panel, UnityAction click)
            {
                return () =>
                {
                    if (frame != revision || panel == null || !panel.gameObject.activeInHierarchy || !CK3InstitutionSystem.Ready ||
                        !ScrollWindow.isCurrentWindow("religion") || !Ready() || session != ledger ||
                        !Live(faith) || faith.id != faithId || faith != SelectedMetas.selected_religion) return;
                    if (year != Date.getCurrentYear() || lord != CK3LordPlaySystem.IsActive ||
                        (lord && (player != CK3LordPlaySystem.GetPlayerKingdom() ||
                            rulerId != CK3LordPlaySystem.PlayerActorId)))
                    {
                        Folio.Toast("年份或领主已变，请重新核对教务。");
                        Refresh();
                        return;
                    }
                    click();
                };
            }

            internal void Choice(Transform parent, string label, Color accent, UnityAction click,
                bool active = false, bool enabled = true)
            {
                Folio.Choice(parent, label, accent, WhileOpen(parent, click), active, enabled);
            }

            internal UnityAction Inspect(Actor actor)
            {
                var viewer = new Person(actor);
                City city = viewer.Id == 0 ? null : actor.city;
                Religion belief = viewer.Id == 0 ? null : actor.religion;
                return () =>
                {
                    if (!viewer.Matches(actor) || viewer.Id == 0 || actor.city != city || actor.religion != belief)
                    {
                        Folio.Toast("此人的去向或信仰已变。");
                        Refresh();
                        return;
                    }
                    CK3MetaWideWindowPatches.JumpToLiveActor(actor);
                };
            }

            internal UnityAction Town(City city, bool visit = false)
            {
                long id = Live(city) ? city.id : 0;
                Kingdom owner = id == 0 ? null : city.kingdom;
                return () =>
                {
                    if (!Live(city) || city.id != id || city.kingdom != owner)
                    {
                        Folio.Toast("这座城邑已易主或消失。");
                        Refresh();
                        return;
                    }
                    if (!visit)
                    {
                        viewTown = id;
                        Refresh();
                        return;
                    }
                    if (World.world.move_camera != null) World.world.move_camera.focusOn(city.city_center);
                    SelectedMetas.selected_city = city;
                    ScrollWindow.showWindow("city");
                };
            }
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
            var page = new Page(religion, refresh);
            ShowShrine(parent, page, rec, year, census, fund);
            if (census.Towns.Count > 0)
                ShowCongregations(parent, page, religion, rec, census, fund, year);
            else Folio.Body(parent, "城中尚无信徒。待成年信徒定居后可供灯行礼。", Native.ColMuted);

            if (rec.Events == null || rec.Events.Count == 0) return;
            var log = Folio.Panel(parent, Folio.Faith, "近年教事");
            for (int i = rec.Events.Count - 1; i >= Math.Max(0, rec.Events.Count - 3); i--)
            {
                WanguoMetaEvent entry = rec.Events[i];
                if (entry != null) Folio.Body(log, "第 " + entry.Year + " 年  ·  " + entry.Kind + "    " +
                    Folio.Short(entry.SummaryZh, 140), i == rec.Events.Count - 1 ? Native.ColGold : Native.ColMuted);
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

        private static void ShowShrine(Transform parent, Page page, WanguoReligionRecord rec, int year, Census census, Treasury fund)
        {
            Customs customs = census.Customs;
            var box = Folio.Panel(parent, Folio.Faith, "十二灯台  ·  " + Folio.Short(rec.Name) + "      第 " + year + " 年");
            var row = Native.CreateHRow(box, 8);
            DrawLamp(row, fund.Incense);
            var details = Native.CreateVCol(row, 3f, true);
            int room = Capacity - fund.Incense;
            Folio.Body(details, "香火  " + fund.Incense + " / " + Capacity + "     岁献 +" + customs.Income +
                (room < customs.Income ? "（可收 " + room + "）" : "") +
                "    每盏 5 点", Native.ColGold, 9).fontStyle = FontStyle.Bold;
            Folio.Body(details, "教众 +" + customs.Offerings + "   圣城 +" + customs.ShrineGift +
                "   领袖 +" + customs.HeadGift + "   什一税 +" + customs.Tithe, Folio.Faith);
            Folio.Body(details, "在世 " + census.Members + " 人    " + census.Towns.Count + " 城    可供奉 " +
                census.FreeAdults + " 人");
            Folio.Body(details, "未失守城中的成年信徒满 1 / 20 / 100 人，岁献 1 / 2 / 3 点。", Native.ColMuted, 7);
            var links = Native.CreateHRow(box, 4);
            long head = census.Head == null ? 0 : census.Head.id;
            page.Choice(links, "圣城  " + Name(census.Holy) + " · " + ShrineLabel(census.State), Native.ColGold,
                page.Town(census.Holy, true), enabled: Live(census.Holy));
            page.Choice(links, head == 0 ? "领袖虚席" : rec.HeadTitleZh + "  " + Folio.Short(census.Head.getName()),
                Folio.Faith, page.Inspect(census.Head), enabled: head > 0);

            string benefit = "岁礼轮值   每年一名成年信徒领祷，能升级者基础经验 +" + customs.AnnualXp +
                "，所在城动荡 −" + customs.AnnualPeace + "。";
            Folio.Body(box, benefit + (customs.Teaching != null ? " 「" + customs.Teaching + "」加授经验。" : "") +
                (customs.Charitable ? " 行善济世加倍安民。" : ""));
            Actor singer = CK3DynastySystem.TryFindLiveActor(fund.Celebrant);
            if (Live(singer) && Live(singer.religion) && singer.religion.id == rec.ReligionId)
            {
                page.Choice(Native.CreateHRow(box, 0), "第 " + fund.LastYear + " 年领祷  ·  " +
                    Folio.Short(singer.getName()) + "     查看人物", Folio.Faith, page.Inspect(singer));
            }
        }

        private static void ShowCongregations(Transform parent, Page page, Religion religion, WanguoReligionRecord rec,
            Census census, Treasury fund, int year)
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
            var box = Folio.Panel(parent, Folio.Faith, "教众集会  ·  选择教区      " + (index + 1) + " / " + towns.Count,
                "每教每年可行一次大礼、审一件教区议案。君主可在「宫廷 · 听讼 · 四司赞助」用私库供奉国教，每国每年一次。");
            int start = index / 3 * 3;
            var pages = Native.CreateHRow(box, 3);
            if (towns.Count > 3)
            {
                City prev = towns[start == 0 ? towns.Count - 1 : start - 1].City;
                Native.CreateButton(pages, "上页", 30, 20, page.WhileOpen(pages, page.Town(prev)));
            }
            for (int i = start; i < Math.Min(towns.Count, start + 3); i++)
            {
                string label = Folio.Short(towns[i].City.name, 6) + (towns[i].Occupied ? "  失守" : "  " + towns[i].Members + "人");
                page.Choice(pages, label, Folio.Faith, page.Town(towns[i].City), index == i);
            }
            if (towns.Count > 3)
            {
                City next = towns[start + 3 >= towns.Count ? 0 : start + 3].City;
                Native.CreateButton(pages, "下页", 30, 20, page.WhileOpen(pages, page.Town(next)));
            }

            long guide = town.Guide == null ? 0 : town.Guide.id;
            var people = Native.CreateHRow(box, 4);
            page.Choice(people, Name(town.City) + " · " + Folio.Short(town.City.kingdom.name, 7) + "领",
                Native.ColGold, page.Town(town.City, true));
            page.Choice(people, guide == 0 ? "主礼人虚席" : "主礼人  " + Folio.Short(town.Guide.getName()),
                Folio.Faith, page.Inspect(town.Guide), enabled: guide > 0);

            ShowResidents(box, town, religion);
            Folio.Body(box, "成年信徒  " + town.Adults + "     动荡  " +
                CK3UprisingEventSystem.GetCityUnrest(town.City) + " / 100     宽容  " + rec.ToleranceScore +
                "     热忱  " + rec.ZealScore);
            Hearing issue = Hearing.For(religion.id, year, rec.Rules);
            var actions = Native.CreateHRow(box, 4);
            page.Choice(actions, "教区法会" + (fund.LastRite == year ? "  ·  已行" : ""), Native.ColGold,
                () => { councilOpen = false; page.Refresh(); }, !councilOpen);
            page.Choice(actions, "教法议事  ·  " + (fund.LastCouncil == year ? "已裁" : issue == null ? "待议" : issue.Title),
                Folio.Faith, () => { councilOpen = true; page.Refresh(); }, councilOpen);
            if (CK3MapReplaySystem.IsReplaying)
            {
                Folio.Body(box, "地图回放期间暂停行礼与议事。", Native.ColAmber);
                return;
            }
            if (councilOpen)
            {
                ShowCouncil(box, page, religion, rec, census, town, fund, year, issue);
                return;
            }
            if (fund.LastRite == year)
            {
                Folio.Body(box, "本教今年已行大礼，明年再聚。", Native.ColAmber);
                return;
            }
            Rite rite = selected;
            var plan = new Assembly(religion, census, town, rite, year);
            var rites = Native.CreateHRow(box, 3);
            for (int i = 0; i < 3; i++)
            {
                Rite item = (Rite)i;
                page.Choice(rites, RiteName(item) + "   " + census.Customs.Cost(item) + " 香火", Folio.Faith,
                    () => { selected = item; page.Refresh(); }, rite == item);
            }
            string blocked = !CanDirect(town.City, religion) ? "领主模式下仅可为本国国教在本国城邑行礼。" :
                plan.Block;
            if (blocked != null)
            {
                Folio.Body(box, blocked, Native.ColAmber);
                return;
            }
            Folio.Body(box, Preview(rite, census, plan, town), Native.ColGold);
            ShowParticipants(box, page, rite, census.Customs, plan);
            if (!fund.CanSpend(year, plan.Cost))
            {
                Folio.Body(box, "尚缺 " + Math.Max(0, plan.Cost - fund.Incense) +
                    " 点香火，待来年供灯或由宫廷赞助。", Native.ColAmber);
                return;
            }
            var proposal = new Proposal(religion, rec, census, town, rite, year, fund, plan);
            page.Choice(Native.CreateHRow(box, 0), "在" + Name(town.City) + "主持" + RiteName(rite) +
                "    香火  " + fund.Incense + " → " + (fund.Incense - plan.Cost), Native.ColGold, () =>
            {
                Folio.Toast(Convene(proposal));
                page.Refresh();
            }, true);
        }

        private static void ShowCouncil(Transform parent, Page page, Religion faith, WanguoReligionRecord rec,
            Census census, Parish town, Treasury fund, int year, Hearing issue)
        {
            if (fund.LastCouncil == year)
            {
                Folio.Body(parent, "本教今年已议一案，明年再听呈文。大礼另计。", Native.ColGold);
                return;
            }
            if (issue == null)
            {
                Folio.Body(parent, "本年所议教规尚未载入，暂缓裁决。", Native.ColMuted);
                return;
            }

            var box = Folio.Panel(parent, Folio.Faith, issue.Title + "    ·    依「" + issue.Rule + "」审议", issue.Question);
            string blocked = !CanDirect(town.City, faith) ? "领主仅可在本国教区裁决国教事务。" :
                town.Occupied ? "此城失守，请改选其他教区。" :
                town.Guide == null ? "此地尚无成年信徒主礼，请改选其他教区。" : null;
            if (blocked != null)
            {
                Folio.Body(box, blocked, Native.ColAmber);
                return;
            }

            var hearing = new Council(faith, rec, census, town, year, fund, issue);
            var row = Native.CreateHRow(box, 4);
            Actor guide = town.Guide;
            UnityAction inspect = page.WhileOpen(row, page.Inspect(guide));
            CK3MetaWideWindowPatches.CreateNativeActorPortraitBox(row, guide, null, guide.id, 22, inspect);
            var lines = Native.CreateVCol(row, 2f, true);
            Folio.Body(lines, Name(town.City) + "呈文    主礼人  " + Folio.Short(guide.getName(), 9), Native.ColGold);
            Precedent advice = hearing.Advice;
            if (advice.Doctrine != null)
            {
                string effect = advice.Effect == Counsel.Practice && !hearing.Learns ?
                    "主礼无法升级，经验加授无效" : advice.EffectText;
                Folio.Body(lines, "引「" + advice.Doctrine + "」" + advice.Maxim + "，" + effect + "。", Folio.Faith);
            }
            RulingButton(box, page, hearing, false);
            RulingButton(box, page, hearing, true);
            Folio.Body(box, "全教每年可选一城裁决一案。仅结算所列效果，不改人物婚姻与亲缘。", Native.ColMuted, 7);
        }

        private static void RulingButton(Transform parent, Page page, Council hearing, bool second)
        {
            Verdict preview = hearing.Preview(second);
            page.Choice(Native.CreateHRow(parent, 0), (second ? "乙  " : "甲  ") + DecisionText(preview),
                second ? Folio.Faith : Native.ColGold, () =>
                {
                    Folio.Toast(hearing.Resolve(second));
                    page.Refresh();
                }, enabled: preview.Available);
        }

        private static void ShowResidents(Transform parent, Parish town, Religion faith)
        {
            // The city list can also lag a move. Use the same resident count as
            // the guide, the parish selector and the sermon receipt.
            City city = town.City;
            int local = town.Members, other = 0, unaffiliated = 0;
            if (city.units != null)
            {
                foreach (Actor person in city.units)
                {
                    if (!Live(person) || person.city != city || person.kingdom != city.kingdom) continue;
                    if (person.religion == faith) continue;
                    if (person.religion != null) other++;
                    else unaffiliated++;
                }
            }
            int total = local + other + unaffiliated;
            Religion dominant = city.getReligion(), state = city.kingdom.getReligion();
            Folio.Body(parent, "城中奉行  " + (Live(dominant) ? Folio.Short(dominant.name, 10) : "未立") +
                "     国教  " + (Live(state) ? Folio.Short(state.name, 10) : "未立"), Native.ColGold);
            if (total > 0)
            {
                var bar = Native.CreateHRow(parent, 0);
                Segment(bar, local, Folio.Faith);
                Segment(bar, other, Native.ColGold);
                Segment(bar, unaffiliated, Native.ColMuted);
                var legend = Native.CreateHRow(parent, 8);
                Folio.Body(legend, "本教 " + local, Folio.Faith);
                Folio.Body(legend, "他教 " + other, Native.ColGold);
                Folio.Body(legend, "未入教 " + unaffiliated, Native.ColMuted);
                Folio.Body(legend, "在城 " + total);
            }
            Kingdom realm = city.kingdom;
            Folio.Body(parent, string.Format("文化、文字与国教等合计    贡税 ×{0:0.00}    兵额 ×{1:0.00}    年度动荡 {2:+#;-#;0}",
                CK3WanguoMetaSystem.GetCultureScriptTaxMultiplier(realm),
                CK3WanguoMetaSystem.GetCultureReligionWarriorMultiplier(realm),
                CK3WanguoMetaSystem.GetCulturalUnrestDelta(realm, city)), Folio.Culture);
        }

        private static void Segment(Transform parent, int count, Color color)
        {
            if (count <= 0) return;
            var band = new GameObject("Congregation", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            band.transform.SetParent(parent, false);
            var image = band.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            var size = band.GetComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0;
            size.flexibleWidth = count;
            size.minHeight = size.preferredHeight = 4;
        }

        private static void ShowParticipants(Transform parent, Page page, Rite rite, Customs customs, Assembly plan)
        {
            RectTransform row = null;
            for (int i = 0; i < plan.People.Count; i++)
            {
                if (i % 2 == 0) row = Native.CreateHRow(parent, 3);
                Actor actor = plan.People[i];
                string name = Folio.Short(actor.getName(), 7);
                string label = rite == Rite.Alms ? "伤者  " + name + "   生命 +" +
                        Treatment(actor.getHealth(), actor.getMaxHealth()) :
                    rite == Rite.Sermon ? "听众  " + name + "   未入教" :
                    "信徒  " + name + (CanLearn(actor) ? "   基础经验 +" + customs.PilgrimXp : "   无法升级");
                UnityAction inspect = page.WhileOpen(row, page.Inspect(actor));
                CK3MetaWideWindowPatches.CreateNativeActorPortraitBox(row, actor, null, actor.id, 20, inspect);
                Folio.Choice(row, label, Folio.Faith, inspect);
            }
        }

        private static string Preview(Rite rite, Census census, Assembly plan, Parish town)
        {
            Customs c = census.Customs;
            if (rite == Rite.Pilgrimage)
                return "赴圣城行礼   " + plan.People.Count + " / " + Pilgrims +
                    " 名信徒，能升级者基础经验各 +" + c.PilgrimXp + "，教派声望 +" + Renown + "。" +
                    (c.PilgrimFaith ? " 朝圣教义减免 4 香火。" : "") +
                    (c.Teaching != null ? " 「" + c.Teaching + "」加授经验。" : "");
            int unrest = c.UnrestAfter(rite, plan.Unrest, plan.People.Count);
            if (rite == Rite.Alms)
                return "开设施济所   动荡 " + plan.Unrest + " → " + unrest +
                    (plan.People.Count == 0 ? "，本次仅安抚城民。" :
                    "，救治 " + plan.People.Count + " 名伤者，每人至多恢复 " + Heal + " 点生命。") +
                    (c.Inclusive ? " 宽容达 70，全城可受济。" : " 仅救治本教信徒。") +
                    (c.Charitable ? " 行善济世减免 3 香火。" : "");
            return "听众 " + plan.People.Count + " / " + c.Listeners +
                " 人，每人入教使教派声望 +1。" +
                (town.Guide != null && CanLearn(town.Guide) ? " 讲者基础经验 +" + PreacherXp + "。" : "") +
                (c.Friction > 0 ? " 宽容低，若有人入教，动荡 " + plan.Unrest + " → " + unrest + "。" : "") +
                " 热忱满 70、传教热忱、积极宣教各增一席。" +
                (c.KinOnly ? " 唯限本族，仅限与讲者同文化者。" : "") +
                " 个人入教不直接改变全城信仰。";
        }
    }
}
