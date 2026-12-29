#if CK3_RULE_TESTS
using System.Collections.Generic;
using static CK3TabletopMod.CK3CultureExchange;
using Integration = CK3TabletopMod.CK3IntegrationRules;

namespace CK3TabletopMod
{
    internal static class CultureTests
    {
        private static void SilkStations()
        {
            foreach (int a in new[] { -1, 0, 18, 39, 40, 41, 60, 79, 80, 81, 99, 100, 101 })
            foreach (int b in new[] { 0, 39, 40, 72, 79, 80, 100 })
            {
                int rate = SilkRate(System.Math.Min(a, b));
                int next = SilkGoal(a, b);
                Check.Equal(a >= 80 && b >= 80 ? 8 : a >= 40 && b >= 40 ? 7 : 6, rate,
                    "Both trading stations need to qualify");
                Check.Equal(next, SilkGoal(b, a), "Either city may be the weaker endpoint");
                if (next == 0) Check.Equal(8, rate, "Only maximum prosperity skips the target");
                else
                {
                    Check.Equal(rate, SilkRate(next - 1), "No gain before the displayed threshold");
                    Check.Equal(rate + 1, SilkRate(next), "Endpoint prompt matches annual simulation");
                }
            }
        }

        private static void CivicIntegration()
        {
            var basic = Integration.Annual(Integration.Integrate, false, false, false, 59, false, false);
            var force = Integration.Annual(Integration.Resettle, false, true, true, 60, true, true);
            Check.Equal(6, basic.Total, "Gentle integration");
            Check.Equal(33, force.Total, "Policy, syllabary, academy, literacy, related culture and capital");
            Check.Equal(0, Integration.Annual(Integration.Autonomy, false, true, true, 100, true, true).Total,
                "Autonomy pauses even capitals");
            Check.Equal(0, Integration.Annual(Integration.Resettle, true, true, true, 100, true, true).Total,
                "Sieges pause integration");
            Check.Equal(17, basic.YearsLeft(0), "Ceiling years for integration");
            Check.Equal(1, force.YearsLeft(67), "Final year estimate");
            const long local = 4294967711, target = 9349202729;
            Check.Equal(54, Integration.Progress(54, 0, 0, local, target), "Old percentages survive the first survey");
            Check.Equal(85, Integration.Progress(85, local, target, local, target), "Same cultures under a new ruler");
            Check.Equal(0, Integration.Progress(99, local, target, local, target + 1), "A new destination starts from zero");
            Check.Equal(0, Integration.Progress(99, local, target, local + 1, target), "A new source starts from zero");
            Check.Equal(0, Integration.Progress(99, 0, target, local, target), "Incomplete stamp is not a v1 city");
            Check.Equal(0, Integration.Progress(99, 0, 0, target, target), "No conversion to own culture");
            Check.Equal(0, Integration.Needed(0, 0), "No imaginary residents");
            Check.Equal(2, Integration.Needed(3, 0), "Leave a minority in a hamlet");
            Check.Equal(4, Integration.Needed(10, 3), "Count existing members first");
            Check.Equal(0, Integration.Needed(10, 8), "Majority over target needs no action");
            foreach (int n in new[] { 1, 2, 5, 13, 407, int.MaxValue })
            {
                int need = Integration.Needed(n, 0);
                Check.True(need > n / 2 && need <= n, "Majority cannot exceed population");
                Check.Equal(0, Integration.Needed(n, need), "Repeat application is stable");
            }
        }

        private static void MarriageDecree()
        {
            // An existing save may resume between the decree and culture stages.
            for (int year = 199; year <= 206; year++)
            {
                int left = year >= 200 && year < 205 ? 205 - year : 0;
                Check.Equal(left, Integration.MarriageYears(200, 205, year, false), "Remaining term on the city page");
                Check.Equal(left, Integration.MarriageYears(200, 205, year + 1, true), "Next settlement agrees with preview");
            }
            Check.Equal(1, Integration.MarriageYears(200, 205, 205, true), "Keep the fifth year when the slot reopens");
            Check.Equal(0, Integration.MarriageYears(205, 210, 205, true), "Renewal never doubles the final payment");
            Check.Equal(0, Integration.MarriageYears(205, 200, 203, false), "Ignore a reversed term");
            var factors = new Integration.Factors { MarriageYears = 5 };
            Check.Equal(10, factors.Under(Integration.Integrate).Total, "Marriage helps a town learn the realm culture");
            Check.Equal(14, factors.Under(Integration.Integrate).YearsLeft(0), "Five boosted years then nine ordinary ones");
            Check.Equal(0, factors.Under(Integration.Autonomy).Total, "Marriage cannot override autonomy");
            factors.Occupied = true;
            Check.Equal(0, factors.Under(Integration.Resettle).Total, "Marriage cannot override occupation");
            Check.Equal(37, Integration.MaxSpeed, "Policy bar includes the temporary bonus");

            // Simulate each projected date, including exact expiry and an
            // unfinished final year. Use independent rates for the reference.
            factors.Occupied = false;
            foreach (int policy in new[] { Integration.Integrate, Integration.Resettle })
            for (int term = 0; term <= 5; term++)
            {
                factors.MarriageYears = term;
                int normal = policy == Integration.Integrate ? 6 : 15;
                for (int progress = 0; progress < 100; progress++)
                {
                    var preview = factors.Forecast(policy, progress, 30, 5, 4, true);
                    int elapsed = 0;
                    for (int p = progress; p < 100; elapsed++) p += normal + (elapsed < term ? 4 : 0);
                    Check.Equal(elapsed, preview.Years, "Policy comparison honors remaining decree years");
                }
            }
        }

        private static void PolicyPreviews()
        {
            for (int combination = 0; combination < 128; combination++)
            {
                var factors = new Integration.Factors
                {
                    Occupied = (combination & 1) != 0, Phonetic = (combination & 2) != 0,
                    Schools = (combination & 4) != 0, Literacy = (combination & 8) != 0 ? 59 : 60,
                    SharedCircle = (combination & 16) != 0, Capital = (combination & 32) != 0,
                    Lenient = (combination & 64) != 0
                };
                int baseline = factors.SharedCircle ? 3 : 7;
                int adjustment = factors.Lenient ? 4 : 0;
                var gentle = factors.Forecast(Integration.Integrate, 57, 60, 15, 20, true);
                var stay = factors.Forecast(Integration.Autonomy, 57, 60, 15, 20, true);
                var fast = factors.Forecast(Integration.Resettle, 57, 60, 15, 20, true);
                var unknown = factors.Forecast(Integration.Resettle, 57, 60, 15, 20, false);
                Check.Equal(System.Math.Max(0, baseline - adjustment), gentle.CulturalUnrest, "starting unrest");
                Check.Equal(System.Math.Max(0, (factors.SharedCircle ? 1 : 2) - adjustment),
                    stay.CulturalUnrest, "autonomy penalty falls before leniency");
                Check.Equal(baseline + 5 - adjustment, fast.CulturalUnrest, "resettlement penalty");
                Check.True(stay.Speed == 0 && stay.Years == 0 && stay.Residents == 0 && stay.Languages == 0,
                    "autonomy pauses demographic change");
                Check.True(unknown.Languages == 0 && unknown.Speed == fast.Speed && gentle.Languages == 0,
                    "only a known official language under resettlement can affect speakers");
                if (factors.Occupied)
                {
                    Check.True(gentle.Speed == 0 && fast.Years == 0 && fast.Residents == 0 &&
                        fast.Languages == 0, "lost town shows no expected conversions");
                    continue;
                }
                int speed = 6 + (factors.Phonetic ? 3 : 0) + (factors.Schools ? 3 : 0) +
                    (factors.Literacy < 60 ? 0 : 2) + (factors.SharedCircle ? 4 : 0) + (factors.Capital ? 6 : 0);
                Check.True(gentle.Speed == speed && fast.Speed == speed + 9, "pair of rates from one census");
                Check.True(gentle.Years == 1 + 42 / speed && fast.Years == 1 + 42 / (speed + 9),
                    "round up unfinished year");
                Check.True(gentle.Residents == 27 && fast.Residents == 27 && fast.Languages == 22,
                    "current members and speakers credited separately");
            }
        }

        internal static void Run()
        {
            CivicIntegration();
            MarriageDecree();
            SilkStations();
            PolicyPreviews();
            var native = new[] { "丝路行商", "水利农耕" };
            var source = new Town { Id = long.MaxValue, Realm = 2, Culture = 12, Traditions = native, Merchant = true };
            var target = new Town { Id = 43, Realm = 1, Culture = 11, Traditions = new[] { "丝路行商" },
                Academy = true, PolicyBonus = 2 };
            var ledger = new Ledger { Year = 70 };
            var choices = new List<Route>();
            var planner = new Planner(ledger, target, choices);
            planner.Offer(source, Road.Border, true, 100, 0);
            Check.True(!planner.Current.Open, "War blocks a cross-border lesson");
            source.Occupied = true;
            planner.Offer(source, Road.Border, false, 100, 0);
            Check.True(!planner.Current.Open, "Occupied cities cannot teach");
            source.Occupied = false;
            planner.Offer(source, Road.Border, false, 0, 0);
            Check.Equal("水利农耕", planner.Current.Study.Tradition, "Only unfamiliar traditions travel");
            Check.Equal(11, planner.Current.Annual, "Border, teacher, academy, autonomy");
            planner.Offer(source, Road.Silk, false, 65, 80, 515, "通事传译");
            Check.Equal(16, planner.Current.Annual, "Healthy silk hubs and mutual understanding");
            var link = planner.Current;
            Check.True(link.Interpreter == 515 && link.Speech == 2 && link.Comprehension == 65 && link.Channel == "通事传译",
                "The selected route retains the interpreter and score behind its annual gain");
            link.Interpreter++;
            Check.True(!link.Matches(planner.Current) && link.QuoteKey() != planner.Current.QuoteKey(),
                "A substitute interpreter cannot use the old route quote");
            link = planner.Current;
            link.Comprehension++;
            Check.True(!link.Matches(planner.Current), "Re-evaluate a changed regional score");
            var written = new Planner(ledger, target, null);
            written.Offer(source, Road.Border, false, 40, 0, 0, "同语系亲属");
            Check.True(written.Current.Interpreter == 0 && written.Current.Speech == 1 && written.Current.Channel == "同语系亲属",
                "A related language does not invent an interpreter");
            Check.Equal(1, choices.Count, "Only the strongest path per practice is offered");
            Check.Equal(Road.Silk, choices[0].Study.Road, "Silk path beats a border");
            Check.Equal(Gift.Wheat, LocalGift(planner.Current.Study.Tradition), "Irrigation feeds grain stores");
            Check.Equal(0, ledger.Settle(planner.Current, 70).Progress, "Ignore duplicate yearly tick");
            Check.Equal(16, ledger.Settle(planner.Current, 73).Progress, "No windfall for a newly discovered route");

            ledger.Studies[target.Id] = ledger.Settle(planner.Current, 71);
            ledger.Year = 71;
            Check.Equal(long.MaxValue, Ledger.Read(ledger.Save(), native, 71).Studies[43].Teacher, "City IDs retain 64 bits");
            ledger.Focus[target.Realm] = target.Id;
            var blocked = new Planner(ledger, target, null);
            var rival = new Town { Id = 4, Realm = 3, Culture = 13, Traditions = new[] { "铁甲重骑" } };
            blocked.Offer(rival, Road.Silk, false, 100, 100);
            Check.Equal(-5, blocked.Current.Annual, "Cannot silently switch to a different culture or subject");
            Check.Equal(11, ledger.Settle(blocked.Current, 72).Progress, "A broken route loses knowledge");
            Check.Equal(0, ledger.Settle(blocked.Current, int.MaxValue).Progress, "Decay is bounded");
            Lesson sponsored;
            Check.True(!ledger.TryFund(1, 71, blocked.Current, out sponsored) && ledger.CanSponsor(1, 71),
                "Blocked lessons do not consume grants");
            target.Occupied = true;
            var seized = new Planner(ledger, target, null);
            Check.Equal(0, seized.Current.Annual, "Occupation freezes existing knowledge");
            target.Occupied = false;

            target.Restless = true;
            target.PolicyBonus = -2;
            source.Id = 17;
            var next = new Planner(ledger, target, null);
            next.Offer(source, Road.Capital, false, 35, 0);
            Check.True(!next.Current.Open, "A captured capital cannot teach through a stale domestic link");
            source.Realm = target.Realm;
            next.Offer(source, Road.Capital, false, 35, 0);
            Check.Equal(17L, next.Current.Study.Teacher, "An alternate teacher can preserve the same tradition");
            Check.Equal(16, next.Current.Study.Progress, "Resuming a course preserves progress");
            Check.Equal(9, next.Current.Annual, "Capital, speech, commerce, education, focus, forced policy, unrest");
            Check.Equal(43, ledger.Settle(next.Current, 74).Progress, "Catch up a continuing route");
            Check.True(ledger.TryFund(1, 71, next.Current, out sponsored), "Open lessons accept sponsorship");
            Check.Equal(41, sponsored.Progress, "A court supplies 25 points");
            Check.True(!ledger.TryFund(1, 71, next.Current, out sponsored), "No double funding");
            var saved = Ledger.Read(ledger.Save(), native, 71);
            Check.Equal(ledger.Save(), saved.Save(), "Stable snapshot including focus and court grant");
            Check.True(!saved.CanSponsor(1, 71) && saved.CanSponsor(1, 72), "Reload retains the cooldown");

            var pupil = new Town { Id = 18, Realm = 1, Culture = 11, Traditions = target.Traditions };
            var before = new Planner(saved, pupil, null);
            before.Offer(target, Road.Border, false, 100, 0);
            Check.True(!before.Current.Open, "Novices cannot teach");
            saved.Studies[target.Id] = saved.Studies[target.Id].Advance(50, 72);
            var advanced = new Planner(saved, target, null);
            advanced.Offer(source, Road.Border, false, 100, 0);
            Check.True(saved.TryFund(1, 72, advanced.Current, out sponsored), "New year allows another grant");
            Check.True(sponsored.Learned && !saved.IsFocused(1, target.Id), "Graduation releases focus");
            Check.Equal(72, sponsored.LearnedYear, "Record the first completion year");
            Check.Equal(72, sponsored.Advance(-10, 73).LearnedYear, "Mastery does not decay when a teacher leaves");
            Check.True(!sponsored.Applies(12, target.Traditions), "Culture changes invalidate a stale local practice");
            Check.True(!sponsored.Applies(11, native), "A native skill cannot also generate a foreign reward");

            var relay = new Planner(saved, pupil, null);
            relay.Offer(target, Road.Border, false, 100, 0);
            Check.True(relay.Current.Study.Relay, "Graduates can teach their neighbors of the same culture");
            Check.Equal(12L, relay.Current.Study.Origin, "The original cultural source survives relay");
            Check.Equal(5, relay.Current.Annual, "Second-hand teaching is slower");
            saved.Studies[pupil.Id] = relay.Current.Study.Advance(14, 73);
            var recovered = Ledger.Read(saved.Save() + "\nT|12|11|12|4|unknown|2|0|0|0\nT|9|11|12|4|水利农耕|1|130|72|1\nbad", native, 73);
            Check.Equal(2, recovered.Studies.Count, "Discard invalid lines without losing other towns");
            Check.True(recovered.Studies[pupil.Id].Relay, "Relay survives a save");
            Check.True(recovered.CanSponsor(1, 73), "Stale yearly grants are discarded");
            Check.Equal(0, Ledger.Read(null, native, 0).Studies.Count, "Older saves start empty");
            ResidentTeachers();
            VerifyOffers();
            AdoptTradition();
        }

        private static void ResidentTeachers()
        {
            // The unit registry and the city registry can legitimately reuse a number.
            var host = new Town { Id = 3, Culture = 11, Realm = 7, Traditions = new[] { "世家门阀" } };
            var teacher = new Town { Id = 3, Culture = 12, Realm = 7, Traditions = new[] { "书院兴学" } };
            var ledger = new Ledger { Year = 18 };
            var study = new Planner(ledger, host, null);
            study.Offer(teacher, Road.Border, false, 100, 0);
            Check.True(!study.Current.Open, "Cities cannot be their own neighbors");
            teacher.Realm = 8;
            study.Offer(teacher, Road.Residents, false, 100, 0);
            Check.True(!study.Current.Open, "An enemy or foreign actor cannot teach as a local resident");
            teacher.Realm = 7;
            study.Offer(teacher, Road.Residents, false, 100, 0);
            Route first = study.Current;
            Check.True(first.Open && !first.Study.Relay, "An actor with the same numeric ID can teach an isolated town");
            Check.Equal(7, first.Annual, "Understanding the teacher's language gives a local bonus");
            Check.Equal(Gift.School, LocalGift(first.Study.Tradition), "The city will benefit from its new school");
            ledger.Studies[host.Id] = ledger.Settle(first, 19);
            ledger.Year = 19;
            var loaded = Ledger.Read(ledger.Save(), teacher.Traditions, 19);
            Check.Equal(ledger.Save(), loaded.Save(), "Local teachers survive a round trip");
            var newTeacher = new Planner(loaded, host, null);
            teacher.Id++;
            newTeacher.Offer(teacher, Road.Residents, false, 0, 0);
            Check.Equal(7, newTeacher.Current.Study.Progress, "Changing teacher preserves the same practice");
            Check.Equal(4L, newTeacher.Current.Study.Teacher, "The new resident is credited");
            Check.Equal(2, loaded.Settle(new Planner(loaded, host, null).Current, 20).Progress,
                "The last teacher emigrating causes decay");
            var invalid = Ledger.Read("19\nT|3|11|12|3|书院兴学|0|7|0|0\nT|4|11|12|3|书院兴学|3|7|0|1",
                teacher.Traditions, 19);
            Check.Equal(0, invalid.Studies.Count, "Reject self-routes and actor/city relay collisions");

            // A graduate's city can be numerically identical to an unrelated immigrant.
            var other = new Town { Id = 9, Culture = 13, Realm = 7, Traditions = new[] { "万国译馆" } };
            loaded.Studies[host.Id] = loaded.Studies[host.Id].Advance(100, 19);
            var options = new List<Route>();
            var contact = new Planner(loaded, other, options);
            contact.Offer(host, Road.Residents, false, 0, 0);
            Check.Equal(1, options.Count, "A resident cannot relay a similarly numbered city's workshop");
            Check.Equal("世家门阀", contact.Current.Study.Tradition, "Only the resident's own practice is offered");
        }

        private static void VerifyOffers()
        {
            var host = new Town { Id = 3, Realm = 7, Culture = 10, Traditions = new[] { "科举取士" } };
            var teacher = new Town { Id = 4, Realm = 8, Culture = 12, Traditions = new[] { "水利农耕" } };
            var ledger = new Ledger();
            var planner = new Planner(ledger, host, null);
            planner.Offer(teacher, Road.Border, false, 0, 0);
            Route shown = planner.Current;
            Route changed = shown;
            Check.True(changed.Matches(shown) && changed.QuoteKey() == shown.QuoteKey(), "A stable proposal can go through");
            changed.TeacherRealm++;
            Check.True(!changed.Matches(shown) && changed.QuoteKey() != shown.QuoteKey(),
                "Occupation or annexation changes the teaching party");
            changed = shown;
            changed.Study.Teacher++;
            Check.True(!changed.Matches(shown) && changed.QuoteKey() != shown.QuoteKey(),
                "An identically named replacement teacher needs a new approval");
            changed = shown;
            changed.Study.Road = Road.Residents;
            Check.True(!changed.Matches(shown) && changed.QuoteKey() != shown.QuoteKey(),
                "An actor and city with the same ID cannot share a payment");
            changed = shown;
            changed.Study.Progress++;
            Check.True(!changed.Matches(shown) && changed.QuoteKey() != shown.QuoteKey(),
                "A progress change invalidates a stale grant");
            changed = shown;
            changed.Focused = true;
            Check.True(!changed.Matches(shown) && changed.FirstForCourt(shown),
                "An old priority toggle cannot cancel a newly focused lesson");
            changed = shown;
            changed.Occupied = true;
            Check.True(!changed.Matches(shown) && !changed.Open, "Occupation suspends an advertised route");
        }

        private static void AdoptTradition()
        {
            var native = new[] { "科举取士", "书院兴学", "世家门阀" };
            var book = new Ledger { Year = 52 };
            var learned = new Lesson { Town = 17, Host = 10, Origin = 21, Tradition = "水利农耕", Teacher = 3,
                Progress = 100, LearnedYear = 51, Road = Road.Residents };
            book.Studies[17] = learned;
            var proposal = new Reform(learned, 7, 1, native[1], 2);
            Check.True(proposal.Matches(book, 7, 10, native, 2, 52), "Last reform is available even if the original teacher died");
            Check.True(!proposal.Matches(book, 8, 10, native, 2, 52), "A new lord must approve the reform");
            Check.True(!proposal.Matches(book, 7, 20, native, 2, 52), "Changed host culture");
            Check.True(!proposal.Matches(book, 7, 10, native, 1, 52), "Reform quota changed");
            Check.True(!proposal.Matches(book, 7, 10, native, 2, 50), "No future graduate");
            Check.True(!new Reform(learned, 7, 1, native[1], 3).Matches(book, 7, 10, native, 3, 52), "Three reforms maximum");
            Check.True(!new Reform(learned, 7, 3, native[1], 2).Matches(book, 7, 10, native, 2, 52), "Reject a nonexistent slot");
            Check.True(!new Reform(learned, 7, 1, native[2], 2).Matches(book, 7, 10, native, 2, 52), "Recheck displaced tradition");
            var changed = learned;
            changed.Progress = 99;
            book.Studies[17] = changed;
            Check.True(!proposal.Matches(book, 7, 10, native, 2, 52), "Incomplete apprenticeship cannot be spent");
            changed = learned;
            changed.Teacher++;
            book.Studies[17] = changed;
            Check.True(!proposal.Matches(book, 7, 10, native, 2, 52), "Recheck teacher from the completed course");
            book.Studies[17] = learned;

            var duplicate = learned;
            duplicate.Town = 18;
            Check.True(learned.EarlierThan(duplicate), "Tied years pick the lower town ID");
            duplicate.LearnedYear--;
            Check.True(duplicate.EarlierThan(learned), "The earliest eligible workshop takes precedence");
            book.Studies[18] = duplicate;
            var different = learned;
            different.Town = 19;
            different.Tradition = "铁甲重骑";
            different.Progress = different.LearnedYear = 0;
            book.Studies[19] = different;
            book.Focus[7] = 18;
            book.Focus[8] = 19;
            book.Focus[9] = 99;
            book.Sponsored[7] = 52;
            var pupil = new Town { Id = 20, Realm = 4, Culture = 22, Traditions = native };
            var teacher = new Town { Id = 17, Realm = 7, Culture = 10, Traditions = native };
            var prior = new Planner(book, pupil, null);
            prior.Offer(teacher, Road.Border, false, 40, 0);
            book.Studies[20] = prior.Current.Study.Advance(25, 52);

            teacher.Traditions = new[] { native[0], learned.Tradition, native[2] };
            Check.True(!proposal.Matches(book, 7, 10, teacher.Traditions, 2, 52), "Cannot import an already native practice");
            book.Integrate(learned);
            Check.True(!book.Studies.ContainsKey(17) && !book.Studies.ContainsKey(18), "Retire all copies of the now-native reward");
            Check.True(!proposal.Matches(book, 7, 10, native, 2, 52), "A consumed course cannot be replayed");
            Check.True(!book.Focus.ContainsKey(7) && book.IsFocused(8, 19) && book.IsFocused(9, 99), "Preserve other priorities");
            Check.True(book.Studies.ContainsKey(19) && book.Studies[19].Progress == 0, "A different course opened this year survives");
            Check.True(!book.CanSponsor(7, 52) && book.Year == 52, "Adoption does not reset the court or the calendar");
            var after = new Planner(book, pupil, null);
            after.Offer(teacher, Road.Border, false, 40, 0);
            Check.True(after.Current.Open && after.Current.Study.Relay, "Students abroad still learn from the same town");
            Check.Equal(25, after.Current.Study.Progress, "A foreign student's progress is preserved");
            Check.Equal(21L, after.Current.Study.Origin, "The source of an ongoing relay remains recorded");
            var saved = Ledger.Read(book.Save(), new[] { "水利农耕", "铁甲重骑" }, 52);
            Check.True(!saved.Studies.ContainsKey(17) && saved.Studies.Count == 2 && !saved.CanSponsor(7, 52),
                "The workshop cannot reappear after reload");
        }
    }
}
#endif
