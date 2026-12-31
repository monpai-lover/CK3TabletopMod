namespace CK3TabletopMod
{
    // Stack-local to one synchronous review of one army. No chunk or treaty
    // result may survive a call, even inside the same simulation update.
    internal struct PatrolSight<T> where T : class
    {
        T a, b, c, d;
        long first, second;
        int count;

        internal bool Clear(T chunk)
        {
            return chunk!=null && (chunk==a || chunk==b || chunk==c || chunk==d);
        }

        internal void Remember(T chunk)
        {
            if(chunk==null)return;
            d=c; c=b; b=a; a=chunk;
        }

        internal bool Friendly(long id)
        {
            return (count>0 && first==id) || (count>1 && second==id);
        }

        internal void Friend(long id)
        {
            second=first;
            first=id;
            if(count<2)++count;
        }
    }
}
