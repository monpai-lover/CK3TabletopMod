using System;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // A resident can move between towns and between rows of a crowded
        // town. Links therefore keep an independent slot + generation, never
        // a row or a strong reference to the next person in a long chain.
        internal readonly partial struct Resident : IEquatable<Resident>
        {
            const int Shift=10, Size=1<<Shift, Mask=Size-1;
            readonly int slot;
            readonly uint stamp;
            int Offset { get { return slot & Mask; } }

            struct State
            {
                internal uint Stamp;
                internal int Index, PlaceId;
                internal bool Child, Hungry;
                internal Resident PrevAt, NextAt, NextHere;
            }

            sealed class Page
            {
                internal readonly State[] Rows=new State[Size];
                // Creation touches one full record at a time, even when
                // every new resident will immediately be packed. Keep this
                // one reference inline until several full records coexist.
                int OneAt;
                ActorData One;
                ActorData[] People;
                Trip[] Routes;
                internal ActorData Person(int at)
                {
                    return People!=null ? People[at] : OneAt==at ? One : null;
                }
                internal Trip Route(int at) { return Routes==null ? null : Routes[at]; }
                internal void SetRoute(int at,Trip value)
                {
                    if(Routes==null)
                    {
                        if(value==null)return;
                        System.Threading.Interlocked.CompareExchange(ref Routes,new Trip[Size],null);
                    }
                    Routes[at]=value;
                }
                internal double[] Fire;
                internal readonly Town Primary;
                internal Town[] Owners;

                internal Page(Town first) { Primary=first; }

                // Record creation, expansion and packing run on the owner.
                // Parallel queries do not change the full/packed decision.
                internal void SetPerson(int at,ActorData value)
                {
                    if(People!=null) People[at]=value;
                    else if(One==null || OneAt==at)
                    {
                        OneAt=at;
                        One=value;
                    }
                    else if(value!=null)
                    {
                        var people=new ActorData[Size];
                        people[OneAt]=One;
                        people[at]=value;
                        People=people;
                        One=null;
                    }
                }

                internal void Assign(int at,Town home)
                {
                    if (Owners==null)
                    {
                        if (Primary==home) return;
                        Owners=new Town[Size];
                        for (int i=0;i<Size;i++) Owners[i]=Primary;
                    }
                    Owners[at]=home;
                }
            }

            static Page[] pages=Array.Empty<Page>();
            static uint generation;
            static int pending=-1, previous=-1, free=-1;
            internal static int Allocated { get; private set; }

            Resident(int id,uint version) { slot=id; stamp=version; }
            internal bool Empty { get { return stamp==0; } }
            public bool Equals(Resident other) { return slot==other.slot && stamp==other.stamp; }
            public override bool Equals(object obj) { return obj is Resident other && Equals(other); }
            public override int GetHashCode() { return unchecked(slot*397 ^ (int)stamp); }
            public static bool operator ==(Resident a,Resident b) { return a.Equals(b); }
            public static bool operator !=(Resident a,Resident b) { return !a.Equals(b); }

            // Old trip lists may outlive their passenger. Index and Journey
            // report absence, other accesses must never touch a replacement.
            Page Alive
            {
                get
                {
                    if (stamp==0 || slot>=Allocated) return null;
                    var p=pages[slot>>Shift];
                    return p.Rows[Offset].Stamp==stamp ? p : null;
                }
            }
            Page Checked { get { return Alive ?? throw new InvalidOperationException("Stale resident slot"); } }
            ref State Row { get { return ref Checked.Rows[Offset]; } }
            internal int Index
            {
                get { var p=Alive; return p==null ? -1 : p.Rows[Offset].Index; }
                set { Row.Index=value; }
            }
            internal Town Home
            {
                get { var p=Checked; return p.Owners==null ? p.Primary : p.Owners[Offset]; }
                set { Checked.Assign(Offset,value); }
            }
            internal Trip Journey
            {
                get { var p=Alive; return p==null ? null : p.Route(Offset); }
                set { Checked.SetRoute(Offset,value); }
            }
            // A retained trip only needs one generation check. Read the
            // current town and age from that same page while projections
            // hold the simulation still, including residents who moved.
            internal bool Follows(Trip trip,out Town town,out bool young)
            {
                var p=Alive;
                int at=Offset;
                if (p==null || trip==null || p.Route(at)!=trip || p.Rows[at].Index<0)
                {
                    town=null;
                    young=false;
                    return false;
                }
                town=p.Owners==null ? p.Primary : p.Owners[at];
                young=p.Rows[at].Child;
                return true;
            }
            internal double FireAfter
            {
                get { var fire=Checked.Fire; return fire==null ? 0 : fire[Offset]; }
                set { var p=Checked; if (p.Fire==null) p.Fire=new double[Size]; p.Fire[Offset]=value; }
            }
            internal ActorData Full
            {
                get
                {
                    var p=Checked;
                    return p.Person(Offset);
                }
                set { Checked.SetPerson(Offset,value); }
            }
            internal ref bool Child { get { return ref Row.Child; } }
            internal ref bool Hungry { get { return ref Row.Hungry; } }
            internal ref int PlaceId { get { return ref Row.PlaceId; } }
            internal ref Resident PrevAt { get { return ref Row.PrevAt; } }
            internal ref Resident NextAt { get { return ref Row.NextAt; } }
            internal ref Resident NextHere { get { return ref Row.NextHere; } }

            // Allocation, retirement, and world unload run on the owner
            // thread. Parallel street captures only update disjoint towns.
            internal static Resident Create(Town home,int index,ActorData full,bool child,bool hungry)
            {
                int id=free;
                if (id<0)
                {
                    id=Allocated;
                    if ((id & Mask)==0)
                    {
                        int page=id>>Shift;
                        if (page>=pages.Length) Array.Resize(ref pages,Math.Max(4,page*2));
                        pages[page]=new Page(home);
                    }
                    Allocated++;
                }
                var p=pages[id>>Shift];
                int at=id&Mask;
                ref var row=ref p.Rows[at];
                if (free>=0) free=row.PlaceId;
                p.Assign(at,home);
                p.SetPerson(at,full);
                generation=unchecked(generation+1);
                if (generation==0) generation=1;
                row=new State { Stamp=generation, Index=index, PlaceId=-2, Child=child, Hungry=hungry };
                return new Resident(id,generation);
            }

            // Handoffs can still inspect Full, and a second hit in the
            // same tick must be able to follow NextHere through a victim.
            // After detachment the old address doubles as a free-list link.
            internal void Retire()
            {
                var p=Checked;
                ref var row=ref p.Rows[Offset];
                if (row.Index<0) throw new InvalidOperationException("Duplicate resident retirement");
                row.Index=-1;
                row.PlaceId=pending;
                pending=slot;
                p.SetRoute(Offset,null);
            }

            internal static void Advance()
            {
                int id=previous;
                previous=pending;
                pending=-1;
                while (id>=0)
                {
                    var p=pages[id>>Shift];
                    int at=id&Mask;
                    ref var row=ref p.Rows[at];
                    int next=row.PlaceId;
                    p.SetPerson(at,null);
                    if (p.Fire!=null) p.Fire[at]=0;
                    if (p.Owners!=null) p.Owners[at]=null;
                    row=new State { PlaceId=free };
                    free=id;
                    id=next;
                }
            }

            internal static void ResetPages()
            {
                // Keep the sequence across map changes.
                pages=Array.Empty<Page>();
                Allocated=0;
                pending=previous=free=-1;
            }
        }
    }
}
