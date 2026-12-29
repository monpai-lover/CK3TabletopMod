using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Ink = CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    internal static partial class CK3CourtDocket
    {
        private static readonly string[] SubjectsZh = { "粥棚断炊", "两城争役", "戍卒请饷", "两语争讼", "市廛抽分", "寒门学徒" };
        private static readonly string[] AssentZh = { "拨金煮粥", "出资雇工", "补发军饷", "聘请通事", "免收市税", "带薪授艺" };
        private static readonly string[] AlternativeZh = { "向民借粮", "两城分役", "以操代饷", "依乡约断", "按户抽税", "以工代薪" };
        private static readonly string[] Stamps = { "准", "改", "缓", "逾", "销", "赐" };
        private static readonly string[] OfficeNames = { "刊坊委印", "译馆助学", "传习聘师", "国教供奉" };
        private static Session active;
        private static int page;
        private static long pageRealm;
        private static Petition selected;

        private static void ResetView()
        {
            active = null;
            pageRealm = 0;
            page = 0;
            selected = null;
        }

        internal static void EnterPetitions(Kingdom realm, bool patrons)
        {
            ResetView();
            pageRealm = realm.id;
            page = patrons ? 1 : 0;
        }

        private static string Heading(Petition p)
        {
            return Place(p.City) + " · " + SubjectsZh[(int)p.Cause];
        }

        private static string Ruling(Cause cause, Seal seal, District town)
        {
            if (cause == Cause.Testimony && seal == Seal.Assent && town.RoyalInterpreter) return "君主亲译";
            return seal == Seal.Defer ? "缓议一年" :
                (seal == Seal.Assent ? AssentZh : AlternativeZh)[(int)cause];
        }

        private static string OfficeName(Office office) { return OfficeNames[(int)office]; }

        private static string Signed(int n)
        {
            return n < 0 ? "−" + (-n) : "+" + n;
        }

        private static string Effects(Decision d, District town)
        {
            var parts = new List<string>(6);
            if (d.Gold != 0) parts.Add("私库 " + Signed(d.Gold) + " 金");
            if (d.FoodPct > 0) parts.Add(d.People + " 人各补 " + d.FoodPct + "% 饱食度");
            if (d.PayEach != 0) parts.Add((d.Interpreter != 0 ? "通事 " : d.People + " 人各 ") + Signed(d.PayEach) + " 金");
            if (d.XpEach > 0) parts.Add((d.PayEach == 0 ? d.People + " 人" : "") + "各授 " + d.XpEach + " 经验");
            if (d.Mandate != 0) parts.Add("天命 " + Signed(d.Mandate));
            if (d.Unrest != 0) parts.Add((d.OtherUnrest == 0 ? "" : "本城") + "动荡 " + Signed(d.Unrest));
            if (d.OtherUnrest != 0) parts.Add(Place(town.Neighbour) + "动荡 " + Signed(d.OtherUnrest));
            return parts.Count == 0 ? "维持现状" : string.Join("  ·  ", parts);
        }

        internal static void Build(Transform parent, Kingdom realm, UnityAction refresh)
        {
            if (!Ready() || !CK3CourtAuthority.Live(realm))
            {
                ResetView();
                Folio.Body(parent, "案牍尚未送达，待朝廷安定后再访。");
                return;
            }
            int year = Date.getCurrentYear();
            if (pageRealm != realm.id) EnterPetitions(realm, false);
            Book book;
            bool own = ReceivesMail(realm);
            ReceivePetitions(realm);
            if (!ledger.Courts.TryGetValue(realm.id, out book)) book = new Book();
            Actor king = CK3CourtAuthority.Ruler(realm);
            var tabs = Native.CreateHRow(parent, 3);
            var view = active = new Session(realm, king, year, book, tabs);
            Folio.Choice(tabs, "待批奏牍  " + book.Pending.Count, Folio.Court, () => Turn(view, 0, refresh), page == 0);
            Folio.Choice(tabs, "四司赞助", Folio.Court, () => Turn(view, 1, refresh), page == 1);
            Folio.Choice(tabs, "朱批簿  " + book.History.Count, Folio.Court, () => Turn(view, 2, refresh), page == 2);
            if (own && king == null) Folio.Body(parent, "王位空悬。待新君即位后可批复或拨款。", Ink.ColWarn);

            int purse = king == null ? 0 : king.money;
            if (page == 0) ShowPetitions(parent, view, realm, purse, refresh);
            if (page == 1) ShowPatrons(parent, view, realm, purse, refresh);
            if (page == 2 || book.History.Count > 0) ShowHistory(parent, book, page == 2);
        }

        private static void Turn(Session view, int next, UnityAction refresh)
        {
            if (!view.Viewing()) return;
            page = next;
            refresh();
        }

        private static Text PaperLine(Transform parent, string text, Color color, int size = 8)
        {
            Text line = Folio.Body(parent, text, color, size);
            line.GetComponent<Shadow>().enabled = false;
            return line;
        }

        private static string Plea(Cause cause, District town)
        {
            switch (cause)
            {
                case Cause.Hunger: return "粮户呈　城中 " + town.Hungry + " 人忍饥。粥棚今日见底，恳请拨金籴米。";
                case Cause.Canal: return "渠工呈　两城共饮一渠，修堤却只征我城。请与" + Place(town.Neighbour) +
                    "分役，彼城动荡 " + town.OtherUnrest + "。";
                case Cause.Muster: return "营吏呈　战事未息，" + town.Soldiers + " 名戍卒列名请饷。若再加操，家中生计何以为继？";
                case Cause.Testimony:
                    Language local = World.world.languages.get(town.HomeSpeech), official = World.world.languages.get(town.CourtSpeech);
                    return "乡老呈　民契用" + Folio.Short(local?.name, 8) + "，官牍用" + Folio.Short(official?.name, 8) +
                        "，互通仅 " + town.Comprehension + "%。两造各执一词，请通事对读。";
                case Cause.Market: return "市人呈　城内 " + town.Traders + " 名平民各有十二金以上。新市初开，望宽免市税。";
                default: return "匠师呈　有 " + town.Pupils + " 名成年乡民愿入行，身边各不足五金。若无工钱，恐难专心学艺。";
            }
        }

        private static void Visit(Session view, long cityId, long personId = 0)
        {
            if (!view.Viewing()) return;
            City city = World.world.cities.get(cityId);
            if (!Local(World.world.kingdoms.get(view.Realm), city))
            { Folio.Toast("此城已失守、易主或消失。"); return; }
            if (personId > 0)
            {
                Actor person = CK3DynastySystem.TryFindLiveActor(personId);
                if (Resident(city, person)) CK3MetaWideWindowPatches.JumpToLiveActor(person);
                else Folio.Toast("此人已不在当地。");
                return;
            }
            if (World.world.move_camera != null) World.world.move_camera.focusOn(city.city_center);
            SelectedMetas.selected_city = city;
            ScrollWindow.showWindow("city");
        }

        private static void ShowPetitions(Transform parent, Session view, Kingdom realm, int purse, UnityAction refresh)
        {
            List<Petition> list = view.Book.Pending;
            if (list.Count == 0)
            {
                var empty = Folio.Panel(parent, Folio.Court, "尚无待批奏牍");
                Folio.Body(empty, "每年最多递一封，优先报饥、争役与军情。同类请愿间隔三年。");
                Folio.Body(empty, "无事时可查四司的委印、助学、聘师与供奉。", Ink.ColMuted);
                Folio.Choice(Native.CreateHRow(empty, 0), "查阅四司呈报", Folio.Court, () => Turn(view, 1, refresh));
                return;
            }
            if (selected == null || !list.Contains(selected)) selected = list[0];
            if (list.Count > 1)
            {
                var choices = Native.CreateHRow(parent, 3);
                foreach (Petition item in list)
                {
                    string due = view.Year == item.Due ? " · 今岁止" : " · " + item.Due + "年止";
                    Folio.Choice(choices, SubjectsZh[(int)item.Cause] + due, item.Due == view.Year ? Folio.Court : Ink.ColGold,
                        () => { if (view.Viewing()) { selected = item; refresh(); } }, selected == item);
                }
            }
            Petition p = selected;
            var people = new List<Actor>(6);
            District town = Survey(realm, World.world.cities.get(p.City), p, people);
            if (!p.StillApplies(town)) { Folio.Body(parent, "案情已变，待本国复核。"); return; }

            // A single paper memorial among dark stone controls, with a real
            // red deadline seal. No overlaid hit areas or per-frame drawing.
            var paper = Ink.CreateWanguoBox(parent, 9, 3);
            paper.GetComponent<Image>().sprite = Ink.SpriteBookDoubleFrame;
            var title = Native.CreateHRow(paper, 5);
            bool urgent = view.Year >= p.Due;
            Ink.CreateBookSealBadge(title, urgent ? "限今岁" : p.Deferred ? "已缓" : "新呈",
                urgent ? Ink.ColBookSealBg : Ink.ColBookGoldInk, Ink.ColBookSealInk, 8);
            PaperLine(title, Heading(p), Ink.ColBookInk, 10).fontStyle = FontStyle.Bold;
            PaperLine(paper, "第 " + p.Filed + " 年呈　　限第 " + p.Due + " 年底前批复　　本城动荡 " + town.Unrest,
                Ink.ColBookInkMuted);
            PaperLine(paper, Plea(p.Cause, town), Ink.ColBookInkBody, 9);
            Ink.CreateBookRule(paper);
            int mandate = Mandate(realm);
            Decision expired = Decision.Quote(p.Cause, Seal.Expire, town, mandate, purse);
            PaperLine(paper, "逾期　" + Effects(expired, town) + "。若城失守、易主或事由消失则销案。", Ink.ColBookRubric);

            var links = Native.CreateHRow(parent, 4);
            Folio.Choice(links, "查访城邑  ·  " + Place(p.City), Ink.ColGold, () => Visit(view, p.City));
            if (p.Cause == Cause.Canal)
                Folio.Choice(links, "邻城  ·  " + Place(p.Partner), Ink.ColAzure, () => Visit(view, p.Partner));
            long[] seen = new long[people.Count];
            for (int i = 0; i < seen.Length; i++) seen[i] = people[i].id;
            if (p.Cause == Cause.Testimony)
            {
                if (town.RoyalInterpreter)
                    PaperLine(paper, "君主通晓两语，可亲自译审，无须另付酬金。", Ink.ColBookInk);
                else if (seen.Length > 0)
                {
                    Actor interpreter = people[0];
                    Folio.Choice(links, "本国通事  ·  " + Folio.Short(interpreter.getName(), 8), Ink.ColAzure, () =>
                    {
                        if (view.Viewing() && CK3DynastySystem.TryFindLiveActor(seen[0]) == interpreter &&
                            interpreter.kingdom == realm) CK3MetaWideWindowPatches.JumpToLiveActor(interpreter);
                        else Folio.Toast("通事已离任，请重阅此案。");
                    });
                }
                else PaperLine(paper, "本国尚无更合适的通事，可从外地聘请。", Ink.ColBookInkMuted);
            }
            else if (seen.Length > 0)
            {
                string first = p.Cause == Cause.Hunger ? "最饥者" : p.Cause == Cause.Market ? "最富户" : "最贫者";
                Folio.Choice(links, "名册首位  ·  " + first + " " + Folio.Short(people[0].getName(), 8),
                    Ink.ColAzure, () => Visit(view, p.City, seen[0]));
            }

            var box = Folio.Panel(parent, Folio.Court, "朱批　　择一落印");
            for (int i = 0; i < (p.Deferred ? 2 : 3); i++)
            {
                Seal seal = (Seal)i;
                Decision d = Decision.Quote(p.Cause, seal, town, mandate, purse);
                var row = Native.CreateHRow(box, 6);
                Button button = Folio.Choice(row, Ruling(p.Cause, seal, town), seal == Seal.Defer ? Ink.ColAzure : Folio.Court, () =>
                {
                    Folio.Toast(Decide(view, p, seal, d, seen));
                    refresh();
                }, enabled: view.Allowed && d.Block == null);
                Fixed(button, 75);
                string effect = Effects(d, town) + (seal == Seal.Defer ? "　改至第 " + (p.Due + 1) + " 年底，仅一次" : "");
                Folio.Body(row, effect + (d.Block == null ? "" : "　" + d.Block), d.Block == null ? Ink.ColFg : Ink.ColWarn);
            }
        }

        private static void Fixed(Button button, float width)
        {
            LayoutElement size = button.GetComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = width;
            size.flexibleWidth = 0;
        }

        private static string Benefit(Office office)
        {
            switch (office)
            {
                case Office.Printing: return "官语刊刻至多 +" + ScriptEdition.PatronPoints + "%，同语各国共用一次委印。";
                case Office.Translation: return "优先资助进度最高的本国学员，熟练度至多 +" + CK3LanguageSchoolLedger.SponsorGain + "%。";
                case Office.Exchange: return "延请异乡师傅，境内一城传习进度至多 +" + CK3CultureExchange.CourtProgress + "%。";
                default: return "国教香火至多 +" + CK3FaithSystem.CourtGift +
                    "，最不安的本国教区动荡至多 −" + CK3FaithSystem.CourtPeace + "。";
            }
        }

        private static string GrantHeading(Office office)
        {
            return OfficeName(office) + "　私库 −" + Prices[(int)office] + " 金　";
        }

        // Only display text comes from the minutes. Neither the payment guard
        // nor the destination ever relies on parsing names or a translated label.
        private static string GrantedBenefit(Session view, Office office)
        {
            string heading = GrantHeading(office);
            foreach (Minute entry in view.Book.History)
                if (entry.Year == view.Year && entry.Seal == Seal.Patron && entry.Text != null &&
                    entry.Text.StartsWith(heading, StringComparison.Ordinal) && entry.Text.Length > heading.Length)
                    return entry.Text.Substring(heading.Length);
            return Benefit(office);
        }

        private static void ShowPatrons(Transform parent, Session view, Kingdom realm, int purse, UnityAction refresh)
        {
            var box = Folio.Panel(parent, Folio.Court, "四司呈报　　私库 " + purse + " 金",
                "每司每年可拨一次。左栏从私库拨款，右栏免费查阅。");
            Color[] accents = { Folio.Script, Folio.Language, Folio.Culture, Folio.Faith };
            for (int i = 0; i < Offices; i++)
            {
                Office office = (Office)i;
                bool funded = !view.Book.Available(office, view.Year);
                int cost = Prices[i];
                Offer offer = !funded && view.Allowed ? Proposal(office, realm) : default(Offer);
                string note = funded ? "今年已拨款" : !offer.Open ? offer.Preview :
                    purse < cost ? "私库尚缺 " + (cost - purse) + " 金。" : Benefit(office);
                if (i > 0) Ink.CreateFadingRule(box);
                var row = Native.CreateHRow(box, 7);
                var button = Folio.Choice(row, OfficeName(office) + "  " + cost + " 金", accents[i], () =>
                {
                    Folio.Toast(Donate(view, office, offer));
                    refresh();
                }, enabled: view.Allowed && offer.Open && purse >= cost);
                Fixed(button, 87);
                var detail = Native.CreateVCol(row, 2, true);
                string text = funded ? GrantedBenefit(view, office) : offer.Open ? offer.Preview : Benefit(office);
                Folio.Body(detail, text, accents[i]);
                if (note != null) Folio.Body(detail, note, funded ? Ink.ColGood : Ink.ColMuted);
                Destination visit = funded ? view.Book.Visits[i] : offer.Visit;
                var link = Folio.Choice(row, DestinationLabel(office, visit), accents[i], () =>
                {
                    if (!view.Viewing()) return;
                    if (view.Year != Date.getCurrentYear() || World.world.kingdoms.get(view.Realm) != realm ||
                        funded == view.Book.Available(office, view.Year) ||
                        (!funded && offer.Open && !offer.SameAs(Proposal(office, realm))))
                    {
                        Folio.Toast("呈报有变，已刷新四司名册。");
                        refresh();
                        return;
                    }
                    FollowGrant(realm, office, visit);
                });
                Fixed(link, 45);
            }
        }

        private static void ShowHistory(Transform parent, Book book, bool all)
        {
            var panel = Folio.Panel(parent, Folio.Court, all ? "朱批簿　　近 " + MaxHistory + " 笔" : "最近批录");
            if (book.History.Count == 0) Folio.Body(panel, "批复、缓议、销案与拨款均记入此簿。", Ink.ColMuted);
            int start = all ? 0 : book.History.Count - 1;
            for (int i = book.History.Count - 1; i >= start; --i)
            {
                Minute m = book.History[i];
                var row = Native.CreateHRow(panel, 5);
                Color color = m.Seal == Seal.Expire ? Ink.ColSealRed : m.Seal == Seal.Defer ? Ink.ColBookAzureInk :
                    m.Seal == Seal.Withdraw ? Ink.ColBookInkMuted : Ink.ColBookJadeInk;
                Ink.CreateBookSealBadge(row, Stamps[(int)m.Seal], color, Ink.ColBookSealInk, 8);
                Folio.Body(row, "第 " + m.Year + " 年　" + Folio.Short(m.Text, 180),
                    i == book.History.Count - 1 ? Ink.ColFg : Ink.ColMuted);
            }
        }
    }
}
