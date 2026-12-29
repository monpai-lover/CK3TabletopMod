using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal sealed partial class Town
        {
            internal int LastMonth = -1;
            internal int NextPerson = -1;
            internal int ProducedThrough = -1;
            internal bool Settling;
        }

        static int importedMonth, scheduledMonth;
        static int settlementDebt, settlementLead;
        static readonly Queue<Town> due = new Queue<Town>();

        static void ClearCalendar()
        {
            due.Clear();
            settlementDebt = settlementLead = 0;
            importedMonth = scheduledMonth = 0;
        }

        static void BeginCalendar(int month)
        {
            due.Clear();
            settlementDebt = settlementLead = 0;
            importedMonth = scheduledMonth = month;
            foreach (var t in order)
            {
                t.Settling = false;
                t.LastMonth = t.ProducedThrough = month;
                t.NextPerson = -1;
            }
        }

        // Loaded citizens inherit the save's clock once the map is ready.
        // Newborns and retiring actors start this month. In particular an
        // empty city cannot bill its first resident for the preceding years.
        static void JoinCalendar(Town t, int index, int month)
        {
            t.Conditions[index].Through = month < 0 ? -1 : month;
            t.Conditions[index].Cycle = 0;
            if (month < 0 || index != 0) return;
            t.LastMonth = t.ProducedThrough = month;
            t.NextPerson = -1;
        }

        static void QueueMonth(Town t, int month)
        {
            if (t.Settling || t.Count == 0 || t.LastMonth >= month) return;
            t.NextPerson = t.Count-1;
            t.Settling = true;
            due.Enqueue(t);
        }

        // A relocation moves each person's paid-through month with their
        // vitals. Revisit a destination already in flight, skipping all paid
        // residents. Production is tracked separately and never repeated.
        static void MergeCalendar(Town from, Town to, int previousCount, int month)
        {
            if (previousCount == to.Count) return;
            if (previousCount == 0)
            {
                to.LastMonth = from.LastMonth;
                to.ProducedThrough = month;
            }
            else to.LastMonth = Math.Min(from.LastMonth,to.LastMonth);
            if (to.Settling) to.NextPerson = to.Count-1;
            else QueueMonth(to,month);
        }

        // Leave one of the two deferrable batches for spatial indexing.
        // A busy frame still advances the queue, even if every tick is
        // marked busy. Individual month stamps decide which meals are due.
        static int BatchBudget(int normal, bool busy, bool spatial)
        {
            int requested=ResidentSchedule.Requested(normal);
            if (requested>=0)
            {
                // Use render time measured on previous frames. At most two
                // ordinary grants may be outstanding, with 3/4 held back
                // for the next spatial rebuild. Even persistent overload
                // cannot defer an entire tick or grow a multi-month queue.
                int limit=spatial ? normal*2 : normal+normal/4;
                int target=spatial ? normal/16 : Math.Min(normal+normal/2,Math.Max(normal/16,requested));
                // A little work from the same month's queue can run early.
                // Enough for two adjacent busy ticks before a grid refresh.
                // Two full under-runs remain the hard limit even if every
                // frame is expensive. Never borrow from an unopened month.
                int balance=settlementDebt-Math.Min(settlementLead,normal*7/8);
                int delta=target>=normal ? Math.Min(target-normal,balance+normal*7/8) :
                    -Math.Min(normal-target,Math.Max(0,limit-balance));
                balance-=delta;
                settlementDebt=Math.Max(0,balance);
                settlementLead=Math.Max(0,-balance);
                return normal+delta;
            }
            settlementLead=0;
            if (busy)
            {
                int limit = spatial ? normal*2 : normal;
                int request = spatial ? normal-normal/16 : normal/2;
                int saved = Math.Min(request, Math.Max(0,limit-settlementDebt));
                settlementDebt += saved;
                return normal-saved;
            }
            int extra = Math.Min(settlementDebt,normal/2);
            settlementDebt -= extra;
            return normal+extra;
        }

        // A WorldBox month is five world seconds. Spread the work across
        // about 200 normal ticks. Use the actual simulation delta at higher
        // speeds, keeping a ceiling even on a large jump of the world clock.
        static void RunCalendar(int month, double elapsed)
        {
            if (scheduledMonth != month)
            {
                scheduledMonth = month;
                for (int i=0; i<order.Count; i++) QueueMonth(order[i],month);
            }
            if (due.Count == 0) { settlementDebt = settlementLead = 0; return; }
            PrepareSettlement();
            double share = Math.Min(.10,Math.Max(.005,elapsed * .25));
            int normal = Math.Max(768,(int)Math.Ceiling(Registered * share));
            bool busy = elapsed <= .10001 && Registered >= 100000 && ResidentSchedule.Loaded;
            int remaining = BatchBudget(normal,busy,busy && ResidentSchedule.Spatial);
            int granted = remaining;
            int passes = Math.Max(8,(int)Math.Ceiling(order.Count * share) * 2);
            while (due.Count > 0 && remaining > 0 && passes-- > 0)
            {
                var t = due.Dequeue();
                if (t.Count == 0 || t.LastMonth >= month ||
                    (!t.Unsettled && (t.City == null || !t.City.isAlive())))
                {
                    t.Settling = false;
                    continue;
                }
                int step = t.LastMonth + 1;
                if (t.ProducedThrough < step)
                {
                    t.ProducedThrough = step;
                    if (!t.Unsettled) Produce(t);
                }
                if (t.NextPerson < 0 || t.NextPerson >= t.Count) t.NextPerson = t.Count-1;
                // At a three-month nutrition interval, every age (12) or
                // family (96) event is also a nutrition tick for that ID.
                // Other months can stamp the sequential vitals array alone.
                // Children check the adult boundary each month. House
                // occupants, custom intervals and full records always take
                // the ordinary per-person path.
                int dueCycle = decayInterval == 3 ? 1+((3-step%3)%3) : 0;
                int yearly = (12-step%12)%12;
                // Keep a cursor across consecutive quiet records. Publish it
                // before each event and re-read the backing array afterward:
                // births can resize it and a migration can reset the cursor.
                var bodies=t.Conditions;
                int next=t.NextPerson, paid=0;
                var choice=default(MealChoice);
                bool importedPaid=importedMonth>=step;
                while (next >= 0 && remaining > 0)
                {
                    int index=next--;
                    remaining--;
                    // Swapping the tail into this index after a death or a
                    // promotion must not give the moved citizen a second turn.
                    ref var body=ref bodies[index];
                    if (body.Through>=step || (importedPaid && body.Through<0)) continue;
                    body.Through=step;
                    int cycle=body.Cycle;
                    if (cycle!=0 && dueCycle!=0 &&
                        ((cycle!=dueCycle && (body.FastFlags&4)==0) ||
                         TryQuiet(t,ref body,cycle==dueCycle,body.Annual==yearly,hungerLaw,index,ref choice)))
                    {
                        paid++;
                        continue;
                    }
                    t.NextPerson=next;
                    Settled+=paid;
                    paid=0;
                    // A full update may run callbacks or alter a diet.
                    choice=default(MealChoice);
                    Settle(t.Members[index],step);
                    Settled++;
                    next=t.NextPerson;
                    bodies=t.Conditions;
                }
                t.NextPerson=next;
                Settled+=paid;
                if (t.NextPerson >= 0) due.Enqueue(t);
                else
                {
                    t.Settling = false;
                    t.LastMonth = step;
                    t.City?.setStatusDirty();
                    QueueMonth(t,month);
                }
            }
            ResidentSchedule.Finished(granted-remaining);
            // Do not keep credit for an unspent part of the grant if a
            // pass limit ended the frame before the full batch ran.
            if (due.Count == 0) settlementDebt = settlementLead = 0;
            else if (remaining>0) settlementLead=Math.Max(0,settlementLead-remaining);
        }
    }
}
