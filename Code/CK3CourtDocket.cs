using System;
using System.Collections.Generic;
using Folio = CK3TabletopMod.CK3FolioUI;

namespace CK3TabletopMod
{
    internal static partial class CK3CourtDocket
    {
        private const string SaveKey = "ck3_court_docket_v1";
        private const string Stale = "朝廷、呈请人或案情有变。请核对新案卷后再落印。";
        private const int SurveySize = 24;
        private static MapStats loaded;
        private static Ledger ledger;
        private static int lastYear = -1;
        private static int reviewedFrame = -1, reviewedYear;
        private static long reviewedRealm;

        internal static void OnWorldCleared()
        {
            loaded = null;
            ledger = null;
            lastYear = -1;
            reviewedFrame = -1;
            ResetView();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || ReferenceEquals(loaded, World.world.map_stats)) return;
            OnWorldCleared();
            string raw = null;
            SaveCustomData store = World.world.map_stats.custom_data;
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
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || World.world == null ||
                World.world.map_stats == null || World.world.cities == null || World.world.kingdoms == null ||
                World.world.units == null || SmoothLoader.isLoading()) return false;
            EnsureLoaded();
            return ledger != null;
        }

        private static bool Local(Kingdom k, City city)
        {
            if (city == null || city.data == null || city.id <= 0 || !city.isAlive() || city.isRekt() ||
                city.kingdom != k || World.world.cities.get(city.id) != city || CK3WarSystem.IsCityOccupied(city) ||
                city.units == null) return false;
            // A recently abandoned town can retain dead or emigrated units until
            // the next city update. It cannot request or share a labour levy.
            for (int i = 0; i < city.units.Count; ++i)
                if (Resident(city, city.units[i])) return true;
            return false;
        }

        private static bool Resident(City city, Actor person)
        {
            return person != null && person.data != null && person.id > 0 && person.isAlive() && !person.isRekt() &&
                person.city == city && person.kingdom == city.kingdom && World.world.units.get(person.id) == person;
        }

        private static int Mandate(Kingdom realm)
        {
            int saved;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(realm);
            realm.data.get("ck3_mandate", out saved, info != null ? info.Mandate : 65);
            return Math.Min(100, Math.Max(0, saved));
        }

        private static string Place(long cityId)
        {
            City city = World.world.cities.get(cityId);
            return city != null && city.isAlive() && !city.isRekt() ? Folio.Short(city.name, 9) : "故城";
        }

        private static void Nominate(List<Actor> people, Cause cause, Actor actor)
        {
            if (people == null) return;
            float score = cause == Cause.Hunger ? actor.getNutritionRatio() : actor.money;
            int place = 0, limit = Places(cause);
            foreach (Actor other in people)
            {
                float next = cause == Cause.Hunger ? other.getNutritionRatio() : other.money;
                if (Precedes(cause, score, actor.id, next, other.id)) break;
                place++;
            }
            if (place >= limit) return;
            if (people.Count == limit) people.RemoveAt(limit - 1);
            people.Insert(place, actor);
        }

        // Survey eligible residents in one pass. Only the selected petition needs a
        // list of individual beneficiaries, and it never contains more than six.
        private static District Survey(Kingdom realm, City city, Petition petition = null, List<Actor> people = null)
        {
            var town = new District();
            if (!Local(realm, city)) return town;
            town.City = city.id;
            town.Unrest = CK3UprisingEventSystem.GetCityUnrest(city);
            town.War = realm.hasEnemies();
            Cause? topic = petition == null ? (Cause?)null : petition.Cause;

            if (town.Unrest >= 15 && (topic == null || topic == Cause.Canal) && city.neighbours_cities != null)
            {
                foreach (City peer in city.neighbours_cities)
                {
                    if (peer == null || peer == city || (petition != null && petition.Partner != peer.id) ||
                        !Local(realm, peer)) continue;
                    int other = CK3UprisingEventSystem.GetCityUnrest(peer);
                    if (town.Neighbour == 0 || other < town.OtherUnrest ||
                        (other == town.OtherUnrest && peer.id < town.Neighbour))
                    {
                        town.Neighbour = peer.id;
                        town.OtherUnrest = other;
                    }
                }
            }

            if (town.Unrest > 0 && World.world.languages != null && (topic == null || topic == Cause.Testimony))
            {
                Language home = city.getLanguage(), official = realm.getLanguage();
                if (home != null && official != null && home != official && home.isAlive() && official.isAlive() &&
                    !home.isRekt() && !official.isRekt() && World.world.languages.get(home.id) == home &&
                    World.world.languages.get(official.id) == official)
                {
                    town.HomeSpeech = home.id;
                    town.CourtSpeech = official.id;
                    town.Comprehension = CK3LanguageSchool.RegionalComprehension(home, official, realm, realm,
                        out Actor interpreter, out _);
                    if (interpreter != null)
                    {
                        town.Interpreter = interpreter.id;
                        town.RoyalInterpreter = interpreter == realm.king;
                        town.PurseFull = interpreter.money > MaxGold - 8;
                        if (topic == Cause.Testimony && !town.RoyalInterpreter) people?.Add(interpreter);
                    }
                }
            }
            if (topic == Cause.Canal || topic == Cause.Testimony) return town;

            int count = city.units.Count;
            for (int i = 0; i < count; i++)
            {
                Actor actor = city.units[i];
                if (!Resident(city, actor) || actor.asset == null) continue;
                if ((topic == null || topic == Cause.Hunger) && actor.isHungry() && actor.getNutrition() < actor.getMaxNutrition())
                {
                    town.Hungry++;
                    if (topic == Cause.Hunger) Nominate(people, Cause.Hunger, actor);
                }
                if (topic == Cause.Hunger || !actor.isAdult() || actor.isKing() || actor.isCityLeader()) continue;
                if (actor.isWarrior())
                {
                    if (town.War && actor.money <= MaxGold - 3 && actor.asset.can_level_up && actor.level < actor.getMaxPossibleLevel())
                    {
                        town.Soldiers++;
                        if (topic == Cause.Muster) Nominate(people, Cause.Muster, actor);
                    }
                }
                else if (actor.money >= 12 && !actor.isFavorite())
                {
                    town.Traders++;
                    if (topic == Cause.Market) Nominate(people, Cause.Market, actor);
                }
                else if (actor.money <= 4 && actor.asset.can_level_up && actor.level < actor.getMaxPossibleLevel())
                {
                    town.Pupils++;
                    if (topic == Cause.Apprentices) Nominate(people, Cause.Apprentices, actor);
                }
            }
            return town;
        }

        // Petitions may arrive during an interregnum. A living, verified
        // ruler is required only when signing or spending, not for filing.
        private static bool ReceivesMail(Kingdom realm)
        {
            return !CK3LordPlaySystem.IsActive || CK3LordPlaySystem.GetPlayerKingdom() == realm;
        }

        // Only an active lord's court or one deliberately opened in free play
        // receives new mail. Idle AI realms never accrue unattended penalties.
        private static void Receive(Kingdom realm, Book book, int year)
        {
            if (!book.CanFile(year) || realm.cities == null || realm.cities.Count == 0 || !ReceivesMail(realm)) return;
            int count = realm.cities.Count;
            var best = new District();
            Cause cause = Cause.Hunger;
            for (int i = 0; i < Math.Min(SurveySize, count); ++i)
            {
                City city = realm.cities[(int)(((long)year * SurveySize + i) % count)];
                book.Consider(Survey(realm, city), year, ref best, ref cause);
            }
            if (best.City != 0) book.File(best, cause, year);
        }

        private static void ApplyPublic(Kingdom realm, District town, Decision d)
        {
            if (d.Mandate != 0)
            {
                int next = Mandate(realm) + d.Mandate;
                realm.data.set("ck3_mandate", next);
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(realm);
                if (info != null) info.Mandate = next;
            }
            if (d.Unrest != 0) CK3UprisingEventSystem.AdjustCityUnrest(World.world.cities.get(town.City), d.Unrest);
            if (d.OtherUnrest != 0) CK3UprisingEventSystem.AdjustCityUnrest(World.world.cities.get(town.Neighbour), d.OtherUnrest);
        }

        private static bool Review(Kingdom realm, Book book, int year)
        {
            bool changed = false;
            for (int i = book.Pending.Count - 1; i >= 0; i--)
            {
                Petition p = book.Pending[i];
                District town = Survey(realm, World.world.cities.get(p.City), p);
                if (!p.StillApplies(town))
                {
                    if (book.Rule(p, year, Seal.Withdraw))
                        book.Note(year, Seal.Withdraw, Heading(p) + "　" +
                            (town.City == 0 ? "城邑失守、易主或已无人烟，撤案免罚。" : "原有案情已消解，撤案免罚。"));
                }
                else if (book.Rule(p, year, Seal.Expire))
                {
                    Decision d = Decision.Quote(p.Cause, Seal.Expire, town, Mandate(realm), 0);
                    ApplyPublic(realm, town, d);
                    book.Note(year, Seal.Expire, Heading(p) + "　逾期失信，" + Effects(d, town));
                    changed = true;
                }
            }
            return changed;
        }

        internal static void YearlyTick(int year)
        {
            if (year < 0 || !Ready() || year <= lastYear) return;
            lastYear = year;
            reviewedFrame = -1;
            bool changed = false;
            var retired = new List<long>();
            foreach (var pair in ledger.Courts)
            {
                Kingdom realm = World.world.kingdoms.get(pair.Key);
                if (!CK3CourtAuthority.Live(realm)) retired.Add(pair.Key);
                else if (pair.Value.Pending.Count > 0) changed |= Review(realm, pair.Value, year);
            }
            foreach (long id in retired) ledger.Courts.Remove(id);
            Kingdom player = CK3LordPlaySystem.GetPlayerKingdom();
            if (CK3CourtAuthority.Live(player)) Receive(player, ledger.Get(player.id), year);
            if (changed) CK3InstitutionSystem.NotifyExternalStateChanged();
        }

        // Called before the window draws its count badge and again by Build.
        // A single rebuild only surveys the current realm once.
        internal static void ReceivePetitions(Kingdom realm)
        {
            if (!Ready() || !CK3CourtAuthority.Live(realm) || !ReceivesMail(realm)) return;
            int frame = UnityEngine.Time.frameCount, year = Date.getCurrentYear();
            if (reviewedFrame == frame && reviewedYear == year && reviewedRealm == realm.id) return;
            reviewedFrame = frame;
            reviewedYear = year;
            reviewedRealm = realm.id;
            Book book = ledger.Get(realm.id);
            bool changed = Review(realm, book, year);
            Receive(realm, book, year);
            if (changed) CK3InstitutionSystem.NotifyExternalStateChanged();
        }

        // The window may query this in its header. Never scan actors or dispatch
        // events from a count badge.
        internal static int PendingCount(Kingdom realm)
        {
            Book book;
            return Ready() && CK3CourtAuthority.Live(realm) && ledger.Courts.TryGetValue(realm.id, out book) ? book.Pending.Count : 0;
        }

        // A stale button must not target a successor, a newly selected realm,
        // or a different save which happens to reuse the same object IDs.
        private sealed class Session
        {
            internal readonly Book Book;
            internal readonly int Year;
            internal readonly long Realm, Payer;
            internal readonly bool Allowed;
            private readonly Ledger world;
            private readonly Actor ruler;
            private readonly bool lord = CK3LordPlaySystem.IsActive;
            private readonly long player = CK3LordPlaySystem.PlayerActorId;
            private readonly UnityEngine.Transform tabs;

            internal Session(Kingdom k, Actor king, int year, Book book, UnityEngine.Transform header)
            {
                world = ledger;
                tabs = header;
                Realm = k.id;
                ruler = king;
                Payer = king == null ? 0 : king.id;
                Year = year;
                Book = book;
                Allowed = king != null && CK3CourtAuthority.CanSign(k, king);
            }

            internal bool Viewing()
            {
                return ReferenceEquals(this, active) && tabs != null && tabs.gameObject.activeInHierarchy &&
                    Ready() && ReferenceEquals(world, ledger) && CK3CourtWindow.IsCurrent(World.world.kingdoms.get(Realm));
            }

            internal bool Current(out Kingdom k, out Actor king)
            {
                k = null;
                king = null;
                if (!Allowed || !Viewing() || Year != Date.getCurrentYear() || lord != CK3LordPlaySystem.IsActive ||
                    (lord && player != CK3LordPlaySystem.PlayerActorId)) return false;
                k = World.world.kingdoms.get(Realm);
                Book current;
                if (!world.Courts.TryGetValue(Realm, out current) || current != Book) return false;
                king = CK3CourtAuthority.Ruler(k);
                return king != null && king == ruler && king.id == Payer && CK3CourtAuthority.CanSign(k, king);
            }
        }

        private static string Decide(Session view, Petition p, Seal seal, Decision quote, long[] seen)
        {
            Kingdom realm;
            Actor king;
            if (!view.Current(out realm, out king) || !view.Book.Pending.Contains(p)) return Stale;
            var people = new List<Actor>(6);
            District town = Survey(realm, World.world.cities.get(p.City), p, people);
            if (!p.StillApplies(town)) return Stale;
            Decision d = Decision.Quote(p.Cause, seal, town, Mandate(realm), king.money);
            if (d.Block != null) return d.Block;
            if (!quote.Equals(d) || d.People > seen.Length || d.People > people.Count) return Stale;
            for (int i = 0; i < d.People; i++) if (people[i].id != seen[i]) return Stale;
            if (!CK3CourtFunds.Settle(king, d.Gold, () =>
            {
                if (!view.Current(out Kingdom owner, out Actor payer) || owner != realm || payer != king) return false;
                City city = World.world.cities.get(p.City);
                if (!Local(realm, city)) return false;
                for (int i = 0; i < d.People; i++)
                {
                    // An interpreter may serve elsewhere within this realm.
                    if (d.Interpreter != 0)
                    {
                        if (people[i].id != d.Interpreter || people[i].kingdom != realm) return false;
                    }
                    else if (!Resident(city, people[i])) return false;
                }
                return view.Book.Rule(p, view.Year, seal);
            }, people, d.People, d.PayEach)) return "本案未能交割，款项未动。请核对后再批。";

            for (int i = 0; i < d.People; i++)
            {
                Actor person = people[i];
                if (d.XpEach > 0) person.addExperience(d.XpEach);
                if (d.FoodPct > 0)
                {
                    int amount = (int)Math.Max(1L, (long)person.getMaxNutrition() * d.FoodPct / 100);
                    person.addNutritionFromEating(amount, false, true);
                }
            }
            ApplyPublic(realm, town, d);
            string recipient = d.People == 0 ? "" : Folio.Short(people[0].getName(), 8) + (d.People == 1 ? "　" : "等　");
            string outcome = Heading(p) + "　" + Ruling(p.Cause, seal, town) + "　" + recipient + Effects(d, town) +
                (seal == Seal.Defer ? "　改至第 " + p.Due + " 年底。" : "");
            view.Book.Note(view.Year, seal, outcome);
            reviewedFrame = -1;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return outcome;
        }

        private static Offer Proposal(Office office, Kingdom realm)
        {
            var offer = new Offer();
            bool available;
            switch (office)
            {
                case Office.Printing: available = CK3ScriptWorkshop.CanSponsor(realm, out offer.Preview, out offer.Key,
                    out offer.Visit.Subject, out offer.Visit.Target); break;
                case Office.Translation: available = CK3LanguageSchool.CanSponsor(realm, out offer.Preview, out offer.Key,
                    out offer.Visit.Subject, out offer.Visit.Target); break;
                case Office.Exchange: available = CK3CultureExchange.CanSponsor(realm, out offer.Preview, out offer.Key,
                    out offer.Visit.Subject, out offer.Visit.Target); break;
                case Office.Worship: available = CK3FaithSystem.CanSponsor(realm, out offer.Preview, out offer.Key,
                    out offer.Visit.Subject, out offer.Visit.Target); break;
                default: return offer;
            }
            if (!available) offer.Key = null;
            return offer;
        }

        private static bool Sponsor(Office office, Kingdom realm, out string message)
        {
            switch (office)
            {
                case Office.Printing: return CK3ScriptWorkshop.TrySponsor(realm, out message);
                case Office.Translation: return CK3LanguageSchool.TrySponsor(realm, out message);
                case Office.Exchange: return CK3CultureExchange.TrySponsor(realm, out message);
                case Office.Worship: return CK3FaithSystem.TrySponsor(realm, out message);
                default: message = Stale; return false;
            }
        }

        private static string Donate(Session view, Office office, Offer shown)
        {
            Actor king;
            Kingdom realm;
            if (!view.Current(out realm, out king)) return Stale;
            int cost = Prices[(int)office];
            if (king.money < cost) return "君主私库不足，尚缺 " + (cost - king.money) + " 金。";
            Offer current = Proposal(office, realm);
            if (!current.Open) return current.Preview;
            if (!shown.SameAs(current)) return "受领人或拨款成效有变，请复核后再拨。此次未扣款。";
            string message = "本年此司已经获拨。";
            if (!view.Book.Fund(office, view.Year, king.money, price =>
            {
                message = "拨款未能交付，私库未动。";
                return CK3CourtFunds.Settle(king, -price, () =>
                {
                    if (!view.Current(out Kingdom owner, out Actor payer) || owner != realm || payer != king ||
                        !shown.SameAs(Proposal(office, realm))) return false;
                    return Sponsor(office, realm, out message);
                });
            })) return message;
            view.Book.Visits[(int)office] = shown.Visit;
            string receipt = GrantHeading(office) + Folio.Short(message, 130);
            view.Book.Note(view.Year, Seal.Patron, receipt);
            reviewedFrame = -1;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return receipt;
        }
    }
}
