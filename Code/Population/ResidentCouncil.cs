namespace CK3TabletopMod
{
    // Only the ordinary job step is phased. A city's own countdown, capture
    // logic, supplies, construction and destruction all run on every tick.
    internal struct ResidentCouncil
    {
        int waiting;
        internal bool Held;
        double urgentUntil;

        internal void Alert(double now){urgentUntil=now+3.0;}
        internal bool Alerted(double now){return urgentUntil>now;}

        internal bool Run(long id,int tick,bool calm)
        {
            if(!calm || waiting>=2 || ((ulong)id+(uint)tick)%3==0)
            {
                waiting=0;
                return true;
            }
            waiting++;
            return false;
        }

        // A quiet city may keep one high score for the normal passive cache
        // lifetime. Never extend an extension. A wake restores an already
        // due request before updateSingleTasks dispatches it, on this tick.
        internal float Loyalty(float timer,float elapsed,double age,bool calm)
        {
            if(Held)
            {
                if(!calm || age<0 || age>=2.95 || timer<=elapsed)
                {
                    Held=false;
                    return 0;
                }
            }
            else if(calm && timer<=elapsed && age>=0 && age<2.80)
            {
                Held=true;
                return elapsed+(float)System.Math.Min(.90,2.90-age);
            }
            return timer;
        }
    }
}
