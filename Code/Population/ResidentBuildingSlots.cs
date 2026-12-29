using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Mono enumerates a HashSet in occupied slot order. Keep one compact
    // chunk identifier per slot. Update it only at a confirmed membership
    // change or relocation. Never write to the manager or the native set.
    internal sealed class ResidentBuildingSlots
    {
        internal delegate int Locate(HashSet<Building> source,Building building);
        internal delegate int Revision(HashSet<Building> source);
        readonly Locate find;
        readonly Revision changed;
        readonly Dictionary<Building,int> pending=new Dictionary<Building,int>();
        int[] id=Array.Empty<int>();
        Building[] entries=Array.Empty<Building>();
        MapChunk[] owners;
        HashSet<Building> source;
        int version,limit,live;
        internal int Rebuilds,Updates;
        internal long Read,Reused;

        internal ResidentBuildingSlots(Locate position,Revision revision)
        {
            find=position;
            changed=revision;
        }

        bool Place(Building b,int slot)
        {
            var c=b.current_tile?.chunk;
            if(c==null || (uint)c.id>=(uint)owners.Length || !ReferenceEquals(c,owners[c.id]) ||
                (uint)slot>=4194304)return false;
            if(slot>=entries.Length)
            {
                int count=Math.Max(slot+256,entries.Length*2);
                Array.Resize(ref entries,count);
                Array.Resize(ref id,count);
            }
            if(entries[slot]!=null)return false;
            entries[slot]=b;
            id[slot]=c.id;
            if(limit<=slot)limit=slot+1;
            live++;
            return true;
        }

        internal bool Build(HashSet<Building> set,MapChunk[] world)
        {
            pending.Clear();
            source=null;
            owners=world;
            if(entries.Length<set.Count)
            {
                id=new int[set.Count+256];
                entries=new Building[id.Length];
            }
            else
            {
                Array.Clear(entries,0,limit);
                Array.Clear(id,0,limit);
            }
            limit=live=0;
            int last=-1;
            foreach(var b in set)
            {
                int next=find(set,b);
                if(next<=last || !Place(b,next))return false;
                last=next;
            }
            if(live!=set.Count)return false;
            version=changed(set);
            source=set;
            Rebuilds++;
            return true;
        }

        // Touch before changing either the manager or the building. A single
        // reference may be destroyed and reissued between two spatial jobs.
        internal void Touch(Building b)
        {
            if(source==null || b==null)return;
            if(changed(source)!=version && !Refresh(source))return;
            if(!pending.ContainsKey(b))pending.Add(b,find(source,b));
        }

        bool Invalid()
        {
            source=null;
            pending.Clear();
            return false;
        }

        internal bool Refresh(HashSet<Building> set)
        {
            if(source==null || set!=source)return Invalid();
            int next=changed(set);
            if(pending.Count==0)return version==next && live==set.Count || Invalid();
            // Erase first. A new building can take the slot of a retired one.
            int writes=0;
            foreach(var pair in pending)
            {
                int old=pair.Value;
                if(old<0)continue;
                if(old>=limit || entries[old]!=pair.Key)return Invalid();
                entries[old]=null;
                live--;
            }
            foreach(var pair in pending)
            {
                int slot=find(set,pair.Key),old=pair.Value;
                if(slot!=old)
                {
                    if(slot>=0 && old>=0)return Invalid();
                    writes++;
                }
                if(slot>=0 && !Place(pair.Key,slot))return Invalid();
            }
            if(live!=set.Count || unchecked(next-version)!=writes)return Invalid();
            Updates+=pending.Count;
            pending.Clear();
            version=next;
            return true;
        }

        internal void Collect(bool[] dirty,List<Building> output)
        {
            output.Clear();
            var area=id;
            var all=entries;
            for(int i=0;i<limit;i++)
                if(dirty[area[i]] && all[i]!=null)output.Add(all[i]);
            Read+=live;
            Reused+=live-output.Count;
        }
    }
}
