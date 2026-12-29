using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Native money effects run *after* writing ActorData. Keep the original
    // purses until every debit, credit and final eligibility check succeeds.
    internal static class CK3CourtFunds
    {
        private const int Limit = 99999;
        private static bool busy;

        private struct Entry
        {
            private readonly Actor owner;
            private readonly ActorData purse;
            private readonly Kingdom realm;
            private readonly long id;
            private readonly int before, delta;
            private readonly bool sovereign;

            internal Entry(Actor actor, int amount, bool ruler)
            {
                owner = actor;
                purse = actor?.data;
                realm = actor?.kingdom;
                id = actor?.id ?? 0;
                before = purse?.money ?? 0;
                delta = amount;
                sovereign = ruler;
            }

            internal bool Current(int increment = 0)
            {
                return owner != null && purse != null && owner.data == purse && owner.kingdom == realm &&
                    id > 0 && owner.id == id && World.world?.units?.get(id) == owner &&
                    owner.isAlive() && !owner.isRekt() && purse.money == before + increment &&
                    (!sovereign || CK3CourtAuthority.Ruler(realm) == owner);
            }

            internal bool CanPost(bool quiet)
            {
                return Current() && before >= 0 && before <= Limit && delta >= -before && delta <= Limit - before &&
                    (quiet || delta == 0 || owner.current_tile?.zone != null);
            }

            internal bool SameAs(Entry other) => purse == other.purse || owner == other.owner;

            internal bool Post(bool quiet)
            {
                if (!Current()) return false;
                if (quiet) purse.money = before + delta;
                else if (delta < 0) owner.spendMoney(-delta);
                else if (delta > 0) owner.addMoney(delta);
                return Posted();
            }

            internal bool Posted() => Current(delta);
            internal void Restore() { purse.money = before; }
        }

        internal static bool Transfer(Actor payer, Actor recipient, int amount, bool toRuler, bool quiet = false)
        {
            if (busy || amount <= 0 || amount > Limit) return false;
            var debit = new Entry(payer, -amount, true);
            var credit = new Entry(recipient, amount, toRuler);
            if (debit.SameAs(credit) || !debit.CanPost(quiet) || !credit.CanPost(quiet)) return false;
            bool done = false;
            busy = true;
            try
            {
                done = debit.Post(quiet) && credit.Post(quiet) && debit.Posted();
                return done;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[CK3TabletopMod] Treasury transfer failed: " + ex.Message);
                return false;
            }
            finally
            {
                if (!done) { debit.Restore(); credit.Restore(); }
                busy = false;
            }
        }

        // Ordinary feudal dues and annual reparations can be partial. They
        // must work for AI realms as well, without spawning map-wide effects.
        internal static int AnnualPayment(Kingdom from, Kingdom to, int requested)
        {
            Actor payer = CK3CourtAuthority.Ruler(from), recipient = CK3CourtAuthority.Ruler(to);
            if (payer == null || recipient == null) return 0;
            int amount = Math.Min(requested, Math.Min(payer.money, Limit - recipient.money));
            return Transfer(payer, recipient, amount, true, true) ? amount : 0;
        }

        // The decision is made only once all balances are confirmed. A changed
        // quote or a refused grant returns false without losing a budget slot.
        internal static bool Settle(Actor ruler, int delta, Func<bool> accept,
            List<Actor> residents = null, int count = 0, int each = 0)
        {
            if (busy || accept == null || count < 0 || count > (residents?.Count ?? 0)) return false;
            int n = each == 0 ? 0 : count;
            var entries = new Entry[n + 1];
            entries[0] = new Entry(ruler, delta, true);
            for (int i = 1; i <= n; i++)
            {
                entries[i] = new Entry(residents[i - 1], each, false);
                for (int j = 0; j < i; j++) if (entries[j].SameAs(entries[i])) return false;
            }
            return Apply(entries, accept);
        }

        internal static bool Award(Actor recipient, int amount)
        {
            return !busy && amount > 0 && Apply(new[] { new Entry(recipient, amount, false) }, null);
        }

        private static bool Apply(Entry[] entries, Func<bool> accept)
        {
            foreach (Entry entry in entries) if (!entry.CanPost(false)) return false;
            bool done = false;
            busy = true;
            try
            {
                try
                {
                    foreach (Entry entry in entries) if (!entry.Post(false)) return false;
                    foreach (Entry entry in entries) if (!entry.Posted()) return false;
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[CK3TabletopMod] Treasury settlement failed: " + ex.Message);
                    return false;
                }
                done = accept == null || accept();
                return done;
            }
            finally
            {
                if (!done) foreach (Entry entry in entries) entry.Restore();
                busy = false;
            }
        }
    }
}
