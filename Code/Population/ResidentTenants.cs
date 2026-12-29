using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Checking a valid house cannot change the world. Read each stripe
    // without writing to actors, residents, docks or the dirty set. Only
    // the prefix ending before the FIRST eviction is safe: an eviction or
    // cancelled behaviour can affect any of the following occupants.
    internal sealed class ResidentTenants
    {
        internal const int Parts=8;
        internal sealed class Stripe
        {
            internal int[] Positions=Array.Empty<int>();
            internal int Next,Count;
        }
        internal readonly Stripe[] Rows=new Stripe[Parts];
        internal readonly Action<int> Work;
        List<Actor> actors;
        HashSet<Building> changed;
        Building first,second;
        int dirty;

        internal ResidentTenants()
        {
            for(int i=0;i<Parts;i++)Rows[i]=new Stripe();
            Work=Scan;
        }

        internal void Begin(List<Actor> list,HashSet<Building> homes,Building one,Building two)
        {
            actors=list;
            changed=homes;
            dirty=homes.Count;
            first=one;
            second=two;
            int capacity=(list.Count+Parts-1)/Parts;
            for(int i=0;i<Parts;i++)
                if(Rows[i].Positions.Length<capacity)
                    Rows[i].Positions=new int[Math.Max(2*Rows[i].Positions.Length,capacity)];
        }

        internal void End()
        {
            actors=null;
            changed=null;
            first=second=null;
        }

        static bool Valid(Building b)
        {
            return b._alive && b.data!=null && b.data.state!=BuildingState.Ruins &&
                b.animation_state!=BuildingAnimationState.OnRemove && b.data.state!=BuildingState.Removed &&
                b.asset!=null && (b.state_ownership!=BuildingOwnershipState.World || !b.asset.city_building);
        }

        internal void Scan(int lane)
        {
            var row=Rows[lane];
            var list=actors;
            int n=list.Count;
            int stop=(int)((long)n*(lane+1)/Parts);
            int pos=0;
            row.Next=n;
            for(int i=(int)((long)n*lane/Parts);i<stop;i++)
            {
                var a=list[i];
                if(a==null){row.Next=i;break;}
                var home=a.home_building;
                var inside=a.inside_building;
                if((home!=null && (!Valid(home) || (home.asset.city_building &&
                    (home.current_tile?.zone==null || home.city!=a.city)))) ||
                    (inside!=null && !Valid(inside)))
                {
                    row.Next=i;
                    break;
                }
                if(home!=null && dirty>0 &&
                    (dirty<=2 ? home==first || home==second : changed.Contains(home)))
                    row.Positions[pos++]=i;
            }
            row.Count=pos;
        }
    }
}
