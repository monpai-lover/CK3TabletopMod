#if CK3_RULE_TESTS
using System;
using static CK3TabletopMod.CK3CourtDocket;

namespace CK3TabletopMod
{
    internal static class CourtTests
    {
        internal static void Run()
        {
            var a = new District { City = long.MaxValue, War = true, Hungry = 10, Soldiers = 12,
                Traders = 8, Pupils = 7, Unrest = 42, Neighbour = 2, OtherUnrest = 10,
                CourtSpeech = 1, HomeSpeech = 2, Comprehension = 40 };
            var b = a;
            b.City = 5;
            var ledger = new Ledger();
            Book court = ledger.Get(long.MaxValue);
            District best = new District();
            Cause cause = Cause.Market;
            court.Consider(a, 0, ref best, ref cause);
            court.Consider(b, 0, ref best, ref cause);
            Check.Equal(Cause.Hunger, cause, "Feed people before collecting taxes");
            Check.Equal(5L, best.City, "Equal needs have a deterministic settlement tie-break");
            Petition famine = court.File(a, cause, 0);
            Check.True(famine != null && famine.Due == 1 && famine.StillApplies(a), "The first year may file a petition");
            Check.True(!famine.StillApplies(b) && !famine.StillApplies(default(District)), "Missing or changed town");
            b = a;
            b.Hungry = 0;
            Check.True(!famine.StillApplies(b), "A resolved shortage should no longer carry a penalty");
            Check.True(Precedes(Cause.Hunger, 0.1f, 20, 0.25f, 10), "Feed the hungriest first");
            Check.True(Precedes(Cause.Market, 18, 20, 12, 10), "Tax wealthier households first");
            Check.True(Precedes(Cause.Muster, 2, 20, 8, 10), "Pay the poorest soldiers first");
            Check.True(Precedes(Cause.Apprentices, 2, 10, 2, 20), "Equal stipends use stable IDs");
            Check.True(court.File(a, Cause.Canal, 0) == null, "Opening the court twice gives no extra mail");
            Check.True(!court.Rule(famine, 1, Seal.Expire), "The last advertised year is inclusive");
            Check.True(court.Rule(famine, 1, Seal.Defer) && famine.Due == 2, "One extension");
            Check.True(!court.Rule(famine, 1, Seal.Defer), "No indefinite deferrals");
            Check.True(court.File(a, Cause.Hunger, 1) == null, "Do not duplicate a live petition");
            Petition canal = court.File(a, Cause.Canal, 1);
            b = a;
            b.Neighbour++;
            Check.True(!canal.StillApplies(b), "A new neighbour cannot inherit a labour obligation");
            b = a;
            b.OtherUnrest = b.Unrest - 9;
            Check.True(!canal.StillApplies(b), "Close a dispute when burdens have evened out");
            Petition testimony = court.File(a, Cause.Testimony, 2);
            b = a;
            b.CourtSpeech++;
            Check.True(!testimony.StillApplies(b), "A switch of official language closes the old case");
            b = a;
            b.Comprehension = 70;
            Check.True(!testimony.StillApplies(b), "An interpreter can resolve a language dispute");
            b.Comprehension = 64;
            b.Interpreter = 521;
            var quote = Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 8);
            Check.True(quote.Block == null && quote.Gold == -8 && quote.PayEach == 8 && quote.People == 1,
                "Eight gold goes to a registered interpreter");
            Check.True(Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 7).Block != null, "No unpaid translation");
            b.Interpreter++;
            Check.True(!quote.Equals(Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 8)), "Reconfirm a new interpreter");
            b.PurseFull = true;
            Check.True(Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 8).Block != null, "Full interpreter purse not overpaid");
            b.RoyalInterpreter = true;
            quote = Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 0);
            Check.True(quote.Block == null && quote.Gold == 0 && quote.People == 0, "The monarch can translate without a fee");
            Check.True(!court.CanFile(3), "Unreviewed pile is bounded");
            court.Note(2, Seal.Defer, "某|城;邻郡\n新书 📜");

            int purse = 16, calls = 0;
            var shown = new Offer { Key = "12|9", Preview = "学徒 60% → 75%" };
            Check.True(shown.Open && shown.SameAs(shown), "The shown project is still available");
            Check.True(!shown.SameAs(new Offer { Key = "20|9", Preview = shown.Preview }),
                "The next pupil may have the same name and score");
            Check.True(!shown.SameAs(new Offer { Key = shown.Key, Preview = "学徒 75% → 90%" }),
                "A changed benefit must be shown again");
            Check.True(!default(Offer).SameAs(default(Offer)), "Empty offers cannot be funded");
            Check.True(!court.Fund(Office.Printing, 2, purse - 1, price => { calls++; purse -= price; return true; }),
                "Insufficient gold is checked before the workshop is touched");
            Check.True(!court.Fund(Office.Printing, 2, purse, price => false),
                "A closed workshop refuses the gift");
            Check.Equal(16, purse, "The court charges nothing for a failed sponsorship");
            Check.True(court.Fund(Office.Printing, 2, purse, price => { calls++; purse -= price; return true; }),
                "A refusal does not consume the annual grant");
            Check.Equal(0, purse, "Deduct the precise price");
            Check.Equal(1, calls, "Only one eligible acceptance");
            Check.True(court.Available(Office.Worship, 2), "Each of the four offices has its own budget slot");
            string raw = ledger.Save();
            Ledger loaded = Ledger.Read(raw, 2);
            Check.Equal(raw, loaded.Save(), "Save round trip preserves long IDs, deadlines, Unicode notes and patron state");
            court = loaded.Get(long.MaxValue);
            Check.True(!court.Fund(Office.Printing, 2, 100, price => { purse -= price; return true; }), "Reload cannot pay twice");
            Check.True(court.Available(Office.Printing, 3), "A new year reopens the office");
            Check.True(!court.Rule(famine, 2, Seal.Assent), "Stale handles are invalid after reload");
            famine = court.Pending[0];
            Check.True(famine.Deferred && !court.Rule(famine, 2, Seal.Expire), "Deferral survives a save");
            Check.True(!court.Rule(famine, 3, Seal.Assent), "An overdue case rejects a stale button");
            Check.True(court.Rule(famine, 100, Seal.Expire) && !court.Rule(famine, 100, Seal.Expire),
                "Fast-forwarding charges a missed deadline only once");
            Check.True(court.Rule(court.Pending[0], 2, Seal.Withdraw), "Invalid petitions may be retired before their due date");
            Check.True(court.Rule(court.Pending[0], 2, Seal.Assent), "An ordinary verdict closes the case");
            Check.True(!court.CanFile(2), "Settlement does not refresh the year's delivery");
            Check.True(court.File(a, Cause.Canal, 3) == null && court.File(a, Cause.Hunger, 3) != null,
                "Issue-specific three-year cooldowns survive a save");

            var relief = Decision.Quote(Cause.Hunger, Seal.Assent, a, 100, 17);
            Check.True(relief.Block != null && relief.People == 6 && relief.Gold == -18 && relief.FoodPct == 50,
                "Limit servings to six and reject an unaffordable order");
            Check.Equal(0, relief.Mandate, "Full mandate cannot grow");
            var levy = Decision.Quote(Cause.Hunger, Seal.Alternative, a, 2, 0);
            Check.True(levy.Block == null && levy.Unrest == 3 && levy.Mandate == -2 && levy.People == 4 && levy.FoodPct == 25,
                "A poor ruler may levy a smaller meal at a political cost");
            var labour = Decision.Quote(Cause.Canal, Seal.Alternative, a, 50, 0);
            Check.True(labour.Unrest < 0 && labour.OtherUnrest > 0, "Redistribute the burden between two towns");
            var pay = Decision.Quote(Cause.Muster, Seal.Assent, a, 50, 15);
            Check.True(pay.People == 5 && -pay.Gold == pay.PayEach * pay.People, "Soldier pay conserves gold");
            Check.Equal(8, Decision.Quote(Cause.Muster, Seal.Alternative, a, 50, 0).XpEach, "Drill gives real experience");
            b = a;
            b.War = false;
            Check.Equal(0, b.Priority(Cause.Muster), "Peace retires the military request");
            Check.Equal(-8, Decision.Quote(Cause.Testimony, Seal.Assent, a, 50, 8).Gold, "Partial communication cuts fees");
            b.Comprehension = 0;
            Check.Equal(-14, Decision.Quote(Cause.Testimony, Seal.Assent, b, 50, 14).Gold, "An unfamiliar language costs more");
            var tax = Decision.Quote(Cause.Market, Seal.Alternative, a, 50, 0);
            Check.True(tax.Gold == 12 && tax.Gold + tax.PayEach * tax.People == 0, "A market tax is drawn from real purses");
            Check.True(Decision.Quote(Cause.Market, Seal.Alternative, a, 50, MaxGold).Block != null, "Prevent overfull treasury");
            var study = Decision.Quote(Cause.Apprentices, Seal.Assent, a, 50, 12);
            Check.True(study.XpEach == 6 && study.PayEach == 3 && study.Gold == -12, "Paid apprentices receive pay and training");
            Check.True(Decision.Quote(Cause.Muster, Seal.Defer, a, 0, 10).Block != null, "A deferral cannot spend missing mandate");
            b.Unrest = 98;
            var late = Decision.Quote(Cause.Hunger, Seal.Expire, b, 1, 0);
            Check.True(late.Mandate == -1 && late.Unrest == 2 && late.Block == null, "Only the actual lost mandate and added unrest are reported");

            for (int i = 0; i < 12; i++) court.Note(3, Seal.Patron, "Note " + i);
            Check.Equal(MaxHistory, court.History.Count, "Bound each realm's saved minutes");
            Check.Equal("Note 4", court.History[0].Text, "Keep the newest entries");
            string valid = loaded.Save();
            string id = long.MaxValue.ToString();
            var damaged = Ledger.Read(valid + "K|9|4|1|0|0|0|0|0|0\nP|" + id + "|0|17|0|0|3|0\nP|" +
                id + "|9|0|0|0|3|1\nH|" + id + "|2|0|bad!\nK|not-id|x", 3);
            Check.Equal(valid, damaged.Save(), "Bad dates, duplicate filings and corrupt records do not replace good ones");
            Check.Equal(0, Ledger.Read(null, 0).Courts.Count, "Old worlds have no fictitious petitions or expenses");
            AnnualGrants();
        }

        private static void AnnualGrants()
        {
            var ledger = new Ledger();
            Book book = ledger.Get(1);
            int purse = 16;
            bool nested = false;
            Func<int, bool> settle = price => { purse -= price; return true; };
            Check.True(book.Fund(Office.Printing, 10, purse, price =>
            {
                nested = book.Fund(Office.Translation, 10, purse, settle);
                return settle(price);
            }), "The first grant completes");
            Check.True(!nested && purse == 0 && book.Available(Office.Translation, 10),
                "The pending grant cannot spend the same purse twice");
            Check.True(!book.Fund(Office.Translation, 10, 10, null), "A missing payment channel cannot start a course");
            Check.True(!book.Fund(Office.Translation, 10, 10, price => false) && purse == 0,
                "An unconfirmed debit cannot record a grant");
            bool threw = false;
            try { book.Fund(Office.Translation, 10, 10, price => throw new InvalidOperationException("interrupted")); }
            catch (InvalidOperationException) { threw = true; }
            Check.True(threw && book.Available(Office.Translation, 10), "Interrupted grant releases the annual slot");
            Check.True(!book.Available(Office.Worship, 9) && !book.Available((Office)4, 11),
                "Reject earlier years and unknown offices");
            Check.True(ledger.Get(2).Available(Office.Printing, 10), "Grants are independent between courts");

            purse = 36;
            Check.True(book.Fund(Office.Translation, 10, purse, settle) && purse == 26,
                "Ten gold for tuition");
            Check.True(book.Fund(Office.Exchange, 10, purse, settle) && purse == 12,
                "Fourteen gold for a visiting teacher");
            Check.True(book.Fund(Office.Worship, 10, purse, settle) && purse == 0,
                "Twelve gold for worship");
            for (int i = 0; i < book.Visits.Length; i++)
                book.Visits[i] = new Destination { Subject = long.MaxValue - i, Target = i == 0 ? 5 : 700 + i };
            string grantSave = ledger.Save();
            book = Ledger.Read(grantSave, 11).Get(1);
            for (int i = 0; i < book.Visits.Length; ++i)
            {
                Check.Equal(long.MaxValue - i, book.Visits[i].Subject, "A grant remembers the correct language, culture or religion");
                Check.Equal((long)(i == 0 ? 5 : 700 + i), book.Visits[i].Target, "A grant remembers its volume, student or town");
            }
            string basic = grantSave.Substring(0, grantSave.IndexOf("V|", StringComparison.Ordinal));
            Book old = Ledger.Read(basic, 11).Get(1);
            Check.True(old.FundMask == 15 && old.Visits[0].Subject == 0, "Previous saves keep all annual limits without links");
            string damaged = "V|1|10|0|1|99999\nV|1|10|1|-2|2\nV|1|10|2|1|0\nV|1|11|3|1|2\n";
            old = Ledger.Read(basic + damaged, 11).Get(1);
            for (int i = 0; i < book.Visits.Length; i++)
                Check.Equal(0L, old.Visits[i].Subject, "Bad links do not point at other beneficiaries");
            Check.Equal(15, old.FundMask, "Bad links do not permit a second grant");
            Check.Equal(701L, Ledger.Read(grantSave + "V|1|10|1|8|7\n", 11).Get(1).Visits[1].Target,
                "A later duplicate cannot replace a real receipt");
            var first = new Offer { Key = "k", Preview = "p", Visit = book.Visits[1] };
            var changed = first;
            changed.Visit.Target++;
            Check.True(!first.SameAs(changed), "A different student must be reviewed before signing");
            changed = first;
            changed.Visit.Subject++;
            Check.True(!first.SameAs(changed), "A changed language must be reviewed before signing");
            Check.Equal(15, book.FundMask, "All four grants survive a save");
            purse = 12;
            Check.True(!book.Fund(Office.Worship, 11, purse, price => false) &&
                purse == 12 && book.FundYear == 10 && book.FundMask == 15,
                "A refused first proposal of the new year leaves old receipts intact");
            Check.True(book.Fund(Office.Worship, 11, purse, settle) &&
                purse == 0 && book.FundYear == 11 && book.FundMask == 8,
                "An accepted proposal starts a fresh year of patronage");
            for (int i = 0; i < book.Visits.Length; ++i)
                Check.Equal(0L, book.Visits[i].Subject, "The first grant of the new year clears old links");
        }
    }
}
#endif
