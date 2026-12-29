using System;

namespace CK3TabletopMod
{
    // Owner-thread estimates only. A short frame affects how much of this
    // month's queue runs now, never the month, age/food rolls, or tick rate.
    internal sealed class ResidentHeadroom
    {
        readonly double ticksPerMs;
        double tail, ticksPerPerson, start, end;

        internal ResidentHeadroom(long frequency)
        {
            ticksPerMs=frequency/1000.0;
        }

        internal void Reset() { start=end=tail=ticksPerPerson=0; }

        internal int Plan(int count,double due,double now)
        {
            start=now;
            end=0;
            if (tail<=0 || ticksPerPerson<=0 || due<=0) return -1;
            double available=due-now-tail-ticksPerMs*.15;
            if (available<=0) return 0;
            return (int)Math.Min(count+count/2,available/ticksPerPerson);
        }

        internal void Finished(int checkedCount,double now)
        {
            if(start<=0 || now<start) return;
            end=now;
            // Tiny partial batches include fixed town setup overhead.
            // Avoid treating them or a GC pause as ordinary per-person work.
            if (checkedCount>=1024 && now>start)
            {
                double sample=(now-start)/checkedCount;
                sample=Math.Max(ticksPerMs*.000002,Math.Min(ticksPerMs*.0003,sample));
                if(ticksPerPerson==0)ticksPerPerson=sample;
                else ticksPerPerson+=(Math.Min(sample,ticksPerPerson*2)-ticksPerPerson)*.125;
            }
            start=0;
        }

        internal void Rendered(double now)
        {
            if(end>0 && now>end)
            {
                double sample=Math.Min(9*ticksPerMs,now-end);
                if(tail==0) tail=sample;
                else tail+=(sample-tail)*.125;
            }
            start=end=0;
        }
    }
}
