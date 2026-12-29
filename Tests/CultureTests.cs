#if CK3_RULE_TESTS
using System.Collections.Generic;
using static CK3TabletopMod.CK3CultureExchange;

namespace CK3TabletopMod
{
    internal static class CultureTests
    {
        internal static void Run()
        {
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
            planner.Offer(source, Road.Silk, false, 65, 80);
            Check.Equal(16, planner.Current.Annual, "Healthy silk hubs and mutual understanding");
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
        }
    }
}
#endif
