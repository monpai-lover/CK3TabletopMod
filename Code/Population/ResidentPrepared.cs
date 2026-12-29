using System.Collections.Generic;

namespace CK3TabletopMod
{
    // A single SavedMap.create invocation owns the ticket list. No reference
    // or readiness flag escapes into another autosave or into a manual save.
    internal sealed class ResidentPrepared<TActor,TRow> where TActor:class where TRow:class
    {
        struct Ticket
        {
            internal TActor Actor;
            internal TRow Row;
            internal long Id;
        }
        readonly List<Ticket> ready;
        int index;
        internal int Remaining {get{return ready.Count-index;}}
        internal ResidentPrepared(int capacity){ready=new List<Ticket>(capacity);}
        internal void Note(TActor actor,TRow row,long id)
        {
            ready.Add(new Ticket{Actor=actor,Row=row,Id=id});
        }
        internal bool Take(TActor actor,TRow row,long id)
        {
            if(index==ready.Count)return false;
            var item=ready[index];
            if(!ReferenceEquals(item.Actor,actor) || !ReferenceEquals(item.Row,row) || item.Id!=id)return false;
            index++;
            return true;
        }
    }
}
