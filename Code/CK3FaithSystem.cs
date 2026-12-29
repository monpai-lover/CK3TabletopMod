using System;
using System.Collections.Generic;
using Folio = CK3TabletopMod.CK3FolioUI;

namespace CK3TabletopMod
{
    internal static partial class CK3FaithSystem
    {
        private const string SaveKey = "ck3_faith_v1";
        private static MapStats loaded;
        private static Ledger ledger;

        internal static void OnWorldCleared()
        {
            loaded = null;
            ledger = null;
            ResetView();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || ReferenceEquals(loaded, World.world.map_stats)) return;
            OnWorldCleared();
            string raw = string.Empty;
            var store = World.world.map_stats.custom_data;
            if (store != null) store.get(SaveKey, out raw, string.Empty);
            ledger = Ledger.Read(raw, Date.getCurrentYear());
            loaded = World.world.map_stats;
        }

        internal static void FlushToMapStats()
        {
            if (ledger == null || World.world == null || !ReferenceEquals(loaded, World.world.map_stats)) return;
            if (loaded.custom_data == null) loaded.custom_data = new SaveCustomData();
            loaded.custom_data.set(SaveKey, ledger.Save());
        }

        private static bool Ready()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || SmoothLoader.isLoading() ||
                World.world == null || World.world.map_stats == null || World.world.cities == null ||
                World.world.kingdoms == null || World.world.units == null ||
                World.world.religions == null || World.world.religions.list == null) return false;
            EnsureLoaded();
            return ledger != null;
        }

        private static bool Live(Religion faith)
        {
            return faith != null && faith.isAlive() && !faith.isRekt() && faith.data != null && faith.id > 0 &&
                ReferenceEquals(World.world.religions.get(faith.id), faith);
        }

        private static bool Live(Kingdom realm)
        {
            return CK3CourtAuthority.Live(realm);
        }

        private static bool Live(City city)
        {
            return city != null && city.isAlive() && !city.isRekt() && city.data != null && city.id > 0 &&
                ReferenceEquals(World.world.cities.get(city.id), city) && Live(city.kingdom);
        }

        private static bool Live(Actor person)
        {
            return person != null && person.isAlive() && !person.isRekt() && person.data != null &&
                person.asset != null && person.id > 0 && ReferenceEquals(World.world.units.get(person.id), person);
        }

        private static string Name(City city)
        {
            return Live(city) ? Folio.Short(city.name, 9) : "旧址";
        }

        private static string ShrineLabel(Shrine state)
        {
            switch (state)
            {
                case Shrine.Home: return "国教奉祀";
                case Shrine.Shared: return "异邦共祀";
                case Shrine.Occupied: return "战乱封城";
                case Shrine.Empty: return "缺少成年信徒";
                default: return "圣城未立";
            }
        }

        private sealed class Parish
        {
            internal City City;
            internal bool Occupied;
            internal Actor Guide;
            internal int Members, Adults;
        }

        // setReligion updates the actor immediately, but the religion's unit list
        // can stay stale while paused. Read the registry without forcing an engine
        // update. A visible page asks for one faith, an annual tick shares one pass.
        private static Dictionary<Religion, List<Actor>> DirtyMembers(Religion only)
        {
            var groups = new Dictionary<Religion, List<Actor>>();
            foreach (Actor person in World.world.units)
            {
                Religion faith = person?.religion;
                if (faith == null || (only == null ? !faith.isDirtyUnits() : faith != only) || !person.isAlive())
                    continue;
                List<Actor> members;
                if (!groups.TryGetValue(faith, out members))
                {
                    members = new List<Actor>((faith.units?.Count ?? 0) + 4);
                    groups.Add(faith, members);
                }
                members.Add(person);
            }
            return groups;
        }

        private static List<Actor> CurrentMembers(Religion religion, Dictionary<Religion, List<Actor>> dirty = null)
        {
            if (!religion.isDirtyUnits()) return religion.units;
            List<Actor> members;
            (dirty ?? DirtyMembers(religion)).TryGetValue(religion, out members);
            return members;
        }

        // The engine's list of religion.cities only contains dominant faiths.
        // Group living people by residence so that minorities have their own congregations too.
        private sealed class Census
        {
            internal readonly Dictionary<long, Parish> Towns = new Dictionary<long, Parish>();
            internal readonly City Holy;
            internal readonly Shrine State;
            internal readonly Customs Customs;
            internal readonly Actor Head, Celebrant;
            internal int Members, FreeAdults;

            internal Census(Religion religion, WanguoReligionRecord rec, int year)
                : this(religion, rec, year, CurrentMembers(religion)) { }

            internal Census(Religion religion, WanguoReligionRecord rec, int year, List<Actor> people)
            {
                Holy = rec.HolyCityId > 0 ? World.world.cities.get(rec.HolyCityId) : null;
                int count = people == null ? 0 : people.Count;
                // Rotate the lead worshipper without sorting or drawing from WorldBox's RNG.
                int start = count == 0 ? 0 : (int)((religion.id % count + (long)year) % count);
                for (int i = 0; i < count; i++)
                {
                    Actor person = people[(start + i) % count];
                    if (!Live(person) || person.religion != religion) continue;
                    Members++;
                    if (person.id == rec.HeadActorId && person.isAdult()) Head = person;
                    City city = person.city;
                    if (!Live(city) || person.kingdom != city.kingdom) continue;
                    Parish parish;
                    if (!Towns.TryGetValue(city.id, out parish))
                    {
                        parish = new Parish { City = city, Occupied = CK3WarSystem.IsCityOccupied(city) };
                        Towns.Add(city.id, parish);
                    }
                    parish.Members++;
                    if (!person.isAdult()) continue;
                    parish.Adults++;
                    if (parish.Guide == null) parish.Guide = person;
                    if (parish.Occupied) continue;
                    FreeAdults++;
                    if (Celebrant == null) Celebrant = person;
                }

                Parish see;
                bool alive = Live(Holy);
                State = ShrineState(alive, alive && CK3WarSystem.IsCityOccupied(Holy),
                    alive && Towns.TryGetValue(Holy.id, out see) && see.Adults > 0,
                    alive && Holy.kingdom.getReligion() == religion);
                Customs = new Customs(rec.Doctrines, rec.Rules, rec.ToleranceScore, rec.ZealScore,
                    FreeAdults, Head != null, State);
            }
        }

        internal static bool TryOverview(Religion faith, WanguoReligionRecord rec, out int members, out int towns, out Actor head)
        {
            members = towns = 0;
            head = null;
            if (!Ready() || !Live(faith) || rec == null || rec.ReligionId != faith.id) return false;
            var census = new Census(faith, rec, Date.getCurrentYear());
            members = census.Members;
            towns = census.Towns.Count;
            head = census.Head;
            return true;
        }

        internal static void YearlyTick(int year)
        {
            if (year < 0 || !Ready()) return;
            Dictionary<Religion, List<Actor>> dirty = null;
            foreach (Religion religion in World.world.religions.list)
            {
                if (!Live(religion)) continue;
                Treasury fund = ledger.Get(religion.id);
                if (year <= fund.LastYear) continue;
                WanguoReligionRecord rec = CK3WanguoMetaSystem.GetOrCreateReligion(religion);
                if (rec == null) continue;
                if (dirty == null && religion.isDirtyUnits()) dirty = DirtyMembers(null);
                List<Actor> members = CurrentMembers(religion, dirty);
                CK3WanguoMetaSystem.RefreshReligionHeadAndHolyCity(religion, rec, year, true, members);
                var census = new Census(religion, rec, year, members);
                long seat = Live(census.Holy) ? census.Holy.id : 0;
                bool changed = fund.LastYear >= 0 && (seat != fund.HolyCity || fund.State != census.State);
                Actor singer = census.Celebrant;
                if (!fund.Advance(year, census.Customs, seat, census.State, singer == null ? 0 : singer.id)) continue;
                if (changed)
                {
                    string notice = seat == 0 ? "圣城已毁，四方朝圣暂歇。" :
                        Name(census.Holy) + " · " + ShrineLabel(census.State) + "，圣城岁贡 +" + census.Customs.ShrineGift + "。";
                    CK3WanguoMetaSystem.AddMetaEvent(rec.Events, year, "圣城", notice, seat);
                }
                if (singer == null) continue;
                if (CanLearn(singer)) singer.addExperience(census.Customs.AnnualXp);
                CK3UprisingEventSystem.AdjustCityUnrest(singer.city, -census.Customs.AnnualPeace);
            }

            var retired = new List<long>();
            foreach (long id in ledger.Accounts.Keys)
                if (!Live(World.world.religions.get(id))) retired.Add(id);
            foreach (long id in retired) ledger.Accounts.Remove(id);
            retired.Clear();
            foreach (var pair in ledger.Patrons)
                if (pair.Value < year) retired.Add(pair.Key);
            foreach (long id in retired) ledger.Patrons.Remove(id);
        }

        private static bool CanDirect(City city, Religion faith)
        {
            return Live(city) && (!CK3LordPlaySystem.IsActive ||
                (CK3CourtAuthority.MayRule(city.kingdom) && city.kingdom.getReligion() == faith));
        }

        private static string RiteName(Rite rite)
        {
            return rite == Rite.Pilgrimage ? "朝圣" : rite == Rite.Alms ? "施济" : "布道";
        }

        private static bool CanLearn(Actor person)
        {
            return person.asset.can_level_up && person.level < person.getMaxPossibleLevel();
        }

        // Freeze the people before invoking any engine actions. A conversion can change
        // the vanilla membership collections, so no native list is mutated mid-iteration.
        private sealed class Assembly
        {
            internal readonly List<Actor> People = new List<Actor>(4);
            internal readonly int Unrest, Cost;
            internal readonly string Block;

            internal Assembly(Religion faith, Census census, Parish town, Rite rite, int year)
            {
                Customs customs = census.Customs;
                Cost = customs.Cost(rite);
                City city = town.City;
                Unrest = CK3UprisingEventSystem.GetCityUnrest(city);
                if (town.Occupied) { Block = "此城失守，暂缓集会。"; return; }
                if (town.Guide == null) { Block = "此地尚无成年信徒主持仪式。"; return; }
                if (rite == Rite.Pilgrimage)
                {
                    if (customs.ShrineGift == 0) { Block = "待圣城恢复奉祀后再行朝圣。"; return; }
                    if (city.kingdom != census.Holy.kingdom && city.kingdom.isEnemy(census.Holy.kingdom))
                    { Block = "两国交战，朝圣之路断绝。"; return; }
                    People.Add(town.Guide);
                }
                int count = city.units == null ? 0 : city.units.Count;
                int limit = rite == Rite.Pilgrimage ? Pilgrims : rite == Rite.Alms ? Patients : customs.Listeners;
                for (int i = 0; i < count && People.Count < limit; i++)
                {
                    Actor p = city.units[(int)((year + (long)i) % count)];
                    if (!Live(p) || p.city != city || p.kingdom != city.kingdom || People.Contains(p)) continue;
                    if (rite == Rite.Pilgrimage && p.religion == faith && p.isAdult())
                        People.Add(p);
                    if (rite == Rite.Alms && (p.religion == faith || customs.Inclusive) &&
                        Treatment(p.getHealth(), p.getMaxHealth()) > 0) People.Add(p);
                    // Match the engine's immutable conversion gates before quoting a cost.
                    // tryToConvertToReligion still owns the actual conversion and renown.
                    if (rite == Rite.Sermon && customs.AcceptListener(p.isAdult(), p.isSameSpecies(town.Guide),
                        p.culture != null && p.culture == town.Guide.culture, p.religion != null,
                        p.isKing() || p.isCityLeader() || p.isFavorite()) &&
                        p.hasSubspecies() && p.subspecies.has_advanced_memory &&
                        (!p.hasCulture() || (!p.culture.isRekt() && p.culture.isPossibleToConvertToOtherMeta())))
                        People.Add(p);
                }
                if (rite == Rite.Alms && Unrest == 0 && People.Count == 0)
                    Block = "城中安定，也没有需要救治的人。";
                if (rite == Rite.Sermon && People.Count == 0)
                    Block = "暂无可入教的同物种成年平民。须有高级记忆、文化允许入教，且未信教、未被收藏。" +
                        (customs.KinOnly ? " 唯限本族，仅限与讲者同文化者。" : "");
            }
        }

        // The engine can reuse an object from a pool, or reassign an ID after loading.
        // A name, object reference or numeric ID alone does not identify the person on a button.
        private struct Person
        {
            internal readonly Actor Actor;
            internal readonly long Id;

            internal Person(Actor actor)
            {
                Actor = actor;
                Id = Live(actor) ? actor.id : 0;
            }

            internal bool Matches(Actor actor)
            {
                return ReferenceEquals(Actor, actor) && Id == (Live(actor) ? actor.id : 0);
            }
        }

        // Both a hearing and a rite must still have the advertised host,
        // officials, balance and city conditions when the player commits.
        private class Meeting
        {
            internal readonly Religion Faith;
            internal readonly long TownId;
            internal readonly int Year, Incense, Unrest;
            internal readonly bool Learns;
            protected readonly Customs Customs;
            private readonly Ledger session = ledger;
            private readonly City city, shrine;
            private readonly Kingdom owner, custodian;
            private readonly Religion stateFaith, cityFaith;
            private readonly Person king, leader, guide, head;
            private readonly long faithId, ownerId, seat;
            private readonly int members;

            internal Meeting(Religion faith, WanguoReligionRecord rec, Census census, Parish town,
                int year, Treasury fund, int unrest)
            {
                Faith = faith;
                faithId = faith.id;
                city = town.City;
                TownId = city.id;
                owner = city.kingdom;
                ownerId = owner.id;
                stateFaith = owner.getReligion();
                cityFaith = city.getReligion();
                king = new Person(owner.king);
                leader = new Person(city.leader);
                guide = new Person(town.Guide);
                head = new Person(census.Head);
                shrine = census.Holy;
                seat = rec.HolyCityId;
                custodian = Live(shrine) ? shrine.kingdom : null;
                Year = year;
                Incense = fund.Incense;
                Unrest = unrest;
                members = town.Members;
                Customs = census.Customs;
                Learns = CanLearn(town.Guide);
            }

            internal bool Recheck(out WanguoReligionRecord rec, out Census census, out Parish town, out Treasury fund)
            {
                rec = null;
                census = null;
                town = null;
                fund = null;
                if (!Ready() || CK3MapReplaySystem.IsReplaying || session != ledger ||
                    Year != Date.getCurrentYear() || !Live(Faith) ||
                    Faith.id != faithId || Faith != SelectedMetas.selected_religion || !CanDirect(city, Faith) ||
                    city.id != TownId || owner != city.kingdom || ownerId != owner.id ||
                    stateFaith != owner.getReligion() || cityFaith != city.getReligion() ||
                    !king.Matches(owner.king) || !leader.Matches(city.leader) ||
                    CK3UprisingEventSystem.GetCityUnrest(city) != Unrest) return false;
                rec = CK3WanguoMetaSystem.GetOrCreateReligion(Faith);
                if (rec == null || rec.ReligionId != faithId || seat != rec.HolyCityId) return false;
                fund = ledger.Get(faithId);
                if (Incense != fund.Incense) return false;
                census = new Census(Faith, rec, Year);
                return census.Towns.TryGetValue(TownId, out town) && city == town.City &&
                    !town.Occupied && town.Guide != null && guide.Matches(town.Guide) &&
                    head.Matches(census.Head) && members == town.Members && shrine == census.Holy &&
                    custodian == (Live(shrine) ? shrine.kingdom : null) && Customs.Equals(census.Customs);
            }
        }

        // Retain at most four beneficiaries rather than the whole census.
        private sealed class Proposal : Meeting
        {
            internal readonly Rite Rite;
            private readonly Person[] people;
            private readonly int[] values;

            internal Proposal(Religion faith, WanguoReligionRecord rec, Census census, Parish town,
                Rite rite, int year, Treasury fund, Assembly plan)
                : base(faith, rec, census, town, year, fund, plan.Unrest)
            {
                Rite = rite;
                people = new Person[plan.People.Count];
                values = new int[people.Length];
                for (int i = 0; i < people.Length; i++)
                {
                    people[i] = new Person(plan.People[i]);
                    values[i] = Benefit(plan.People[i]);
                }
            }

            private int Benefit(Actor actor)
            {
                if (Rite == Rite.Alms) return Treatment(actor.getHealth(), actor.getMaxHealth());
                return Rite == Rite.Pilgrimage && CanLearn(actor) ? Customs.PilgrimXp : 0;
            }

            internal bool Matches(Parish town, Assembly plan)
            {
                if ((Rite == Rite.Sermon && Learns != CanLearn(town.Guide)) || people.Length != plan.People.Count)
                    return false;
                for (int i = 0; i < people.Length; i++)
                    if (!people[i].Matches(plan.People[i]) || values[i] != Benefit(plan.People[i])) return false;
                return true;
            }
        }

        private static string Celebrate(Religion religion, Census census, Parish town, Rite rite, Assembly plan)
        {
            Customs customs = census.Customs;
            string origin = Name(town.City);
            var names = new List<string>(plan.People.Count);
            if (rite == Rite.Pilgrimage)
            {
                foreach (Actor p in plan.People)
                {
                    bool learns = CanLearn(p);
                    if (learns) p.addExperience(customs.PilgrimXp);
                    names.Add(Folio.Short(p.getName(), 7) + (learns ? " +" + customs.PilgrimXp : "（无法升级）"));
                }
                religion.addRenown(Renown);
                return origin + "赴" + Name(census.Holy) + "朝圣，教派声望 +" + Renown +
                    "。基础经验  " + string.Join("、", names) + "。";
            }
            if (rite == Rite.Alms)
            {
                int restored = 0;
                foreach (Actor p in plan.People)
                {
                    int before = p.getHealth();
                    p.restoreHealth(Treatment(before, p.getMaxHealth()));
                    int after = p.getHealth();
                    restored += after - before;
                    names.Add(Folio.Short(p.getName(), 7) + " " + before + "→" + after);
                }
                int afterAid = customs.UnrestAfter(rite, plan.Unrest, 0);
                CK3UprisingEventSystem.AdjustCityUnrest(town.City, afterAid - plan.Unrest);
                return origin + "施济，动荡 " + plan.Unrest + "→" + afterAid + "。" +
                    (names.Count == 0 ? "本次仅安抚城民。" : "合计恢复 " + restored + " 点生命。"
                    + string.Join("、", names) + "。");
            }

            bool taught = CanLearn(town.Guide);
            if (taught) town.Guide.addExperience(PreacherXp);
            foreach (Actor p in plan.People)
            {
                if (p.religion != null || !p.tryToConvertToReligion(religion) || p.religion != religion) continue;
                names.Add(Folio.Short(p.getName(), 7));
            }
            int converts = names.Count;
            int afterTalk = customs.UnrestAfter(rite, plan.Unrest, converts);
            CK3UprisingEventSystem.AdjustCityUnrest(town.City, afterTalk - plan.Unrest);
            return origin + "有 " + plan.People.Count + " 人听讲，" +
                (converts == 0 ? "无人入教" : string.Join("、", names) + "入教") +
                "。本城教众 " + town.Members + "→" + (town.Members + converts) + "，声望 +" + converts +
                "，动荡 " + plan.Unrest + "→" + afterTalk + (taught ? "，讲者基础经验 +" + PreacherXp : "") + "。";
        }

        private static string Convene(Proposal proposal)
        {
            const string stale = "教区、名单或仪式条件已变，请核对新预览。";
            Religion religion = proposal.Faith;
            int year = proposal.Year;
            WanguoReligionRecord rec;
            Census census;
            Parish town;
            Treasury fund;
            if (!proposal.Recheck(out rec, out census, out town, out fund)) return stale;
            Rite rite = proposal.Rite;
            var plan = new Assembly(religion, census, town, rite, year);
            if (plan.Block != null) return plan.Block;
            if (!proposal.Matches(town, plan) || !fund.Spend(year, plan.Cost)) return stale;
            string outcome = Celebrate(religion, census, town, rite, plan);
            CK3WanguoMetaSystem.AddMetaEvent(rec.Events, year, RiteName(rite),
                "香火 −" + plan.Cost + "  " + outcome, proposal.TownId);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return outcome;
        }

        private sealed class Council : Meeting
        {
            internal readonly Hearing Issue;
            internal readonly Precedent Advice;

            internal Council(Religion faith, WanguoReligionRecord rec, Census census, Parish town,
                int year, Treasury fund, Hearing issue)
                : base(faith, rec, census, town, year, fund, CK3UprisingEventSystem.GetCityUnrest(town.City))
            {
                Issue = issue;
                Advice = Precedent.For(faith.id, year, rec.Doctrines);
            }

            internal Verdict Preview(bool second)
            {
                return new Verdict(Issue, Advice, second, Incense, Unrest, Learns);
            }

            internal string Resolve(bool second)
            {
                const string stale = "教规、教区或案情已变，请重阅呈文。";
                WanguoReligionRecord rec;
                Census census;
                Parish town;
                Treasury fund;
                if (!Recheck(out rec, out census, out town, out fund) || rec.Events == null ||
                    Issue != Hearing.For(Faith.id, Year, rec.Rules) || Learns != CanLearn(town.Guide) ||
                    Advice.Doctrine != Precedent.For(Faith.id, Year, rec.Doctrines).Doctrine) return stale;

                Verdict verdict = Preview(second);
                if (!fund.Decide(Year, verdict)) return stale;
                string speaker = Folio.Short(town.Guide.getName(), 8);
                CK3UprisingEventSystem.AdjustCityUnrest(town.City, verdict.After - verdict.Unrest);
                if (verdict.Experience > 0) town.Guide.addExperience(verdict.Experience);
                string result = Name(town.City) + " · " + speaker + "依「" + Issue.Rule + "」" +
                    (Advice.Doctrine == null ? "" : "援引「" + Advice.Doctrine + "」") +
                    "裁定「" + Issue.Title + "」。" + DecisionText(verdict);
                CK3WanguoMetaSystem.AddMetaEvent(rec.Events, Year, "教法议事", result, TownId);
                CK3InstitutionSystem.NotifyExternalStateChanged();
                return result;
            }
        }

        private static string DecisionText(Verdict v)
        {
            string label = v.Label + "    ";
            if (v.Shortfall > 0) return label + "需 " + (v.Incense + v.Shortfall) +
                " 香火，尚缺 " + v.Shortfall + " 点    动荡可降至 " + v.After;
            if (!v.Available) return label + "此案已无可得收益";
            return label + "香火 " + v.Incense + "→" + v.Balance + "    动荡 " + v.Unrest + "→" + v.After +
                (v.Experience > 0 ? "    主礼基础经验 +" + v.Experience : "    主礼无法升级");
        }

        private static City Beneficiary(Kingdom realm, out string preview)
        {
            preview = "朝廷尚未就绪。";
            if (!Ready() || !Live(realm) || realm.cities == null) return null;
            preview = "地图回放期间暂缓供奉。";
            if (CK3MapReplaySystem.IsReplaying) return null;
            preview = "领主仅可为本国供奉。";
            if (!CK3CourtAuthority.MayRule(realm)) return null;
            Religion religion = realm.getReligion();
            preview = "本国尚未确立国教。";
            if (!Live(religion)) return null;
            int year = Date.getCurrentYear();
            preview = "本年已经供奉。";
            if (!ledger.CanDonateThisYear(realm.id, year)) return null;
            Treasury fund = ledger.Get(religion.id);
            City best = null;
            int high = -1;
            foreach (City city in realm.cities)
            {
                if (!Live(city) || city.kingdom != realm || city.units == null || CK3WarSystem.IsCityOccupied(city)) continue;
                int unrest = CK3UprisingEventSystem.GetCityUnrest(city);
                if (unrest < high || (unrest == high && city.id > best.id)) continue;
                foreach (Actor person in city.units)
                {
                    if (!Live(person) || person.city != city || person.kingdom != realm || person.religion != religion) continue;
                    best = city;
                    high = unrest;
                    break;
                }
            }
            preview = "未失守的城邑中暂无国教信徒。";
            if (best == null) return null;
            preview = "香火已满，境内教区安定。";
            if (!ledger.CanGive(realm.id, year, fund, high)) return null;
            int gift = Math.Min(CourtGift, Capacity - fund.Incense);
            int relief = Math.Min(CourtPeace, high);
            preview = Folio.Short(religion.name, 9) + (gift > 0 ? " 香火 +" + gift : " 香火已满") +
                " · " + Name(best) + (relief > 0 ? " 动荡 −" + relief : " 城中安定");
            return best;
        }

        internal static bool CanSponsor(Kingdom realm)
        {
            return Beneficiary(realm, out _) != null;
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key)
        {
            return CanSponsor(realm, out preview, out key, out _, out _);
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key,
            out long subject, out long target)
        {
            subject = target = 0;
            City city = Beneficiary(realm, out preview);
            if (city != null)
            {
                subject = realm.getReligion().id;
                target = city.id;
            }
            key = city == null ? null : realm.getReligion().id + "|" + city.id + "|" +
                (Live(city.leader) && city.leader.city == city && city.leader.kingdom == realm ? city.leader.id : 0);
            return city != null;
        }

        // The court charges its own price. Only record a grant with a live beneficiary.
        internal static bool TrySponsor(Kingdom realm, out string msg)
        {
            City city = Beneficiary(realm, out msg);
            if (city == null) return false;
            Religion faith = realm.getReligion();
            WanguoReligionRecord rec = CK3WanguoMetaSystem.GetOrCreateReligion(faith);
            int year = Date.getCurrentYear();
            int relief = Math.Min(CourtPeace, CK3UprisingEventSystem.GetCityUnrest(city));
            Treasury fund = ledger.Get(faith.id);
            if (rec == null || !ledger.Give(realm.id, year, fund, relief))
            {
                msg = "国教登记有变，请重新查阅。";
                return false;
            }
            CK3UprisingEventSystem.AdjustCityUnrest(city, -relief);
            msg = Folio.Short(realm.name) + "供奉" + msg + "。";
            CK3WanguoMetaSystem.AddMetaEvent(rec.Events, year, "供奉", msg, realm.id);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }
    }
}
