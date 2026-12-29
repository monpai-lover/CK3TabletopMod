using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static class ResidentSaveCounts
    {
        internal static int Completed { get; private set; }

        struct Totals
        {
            internal int Equipment, Favorites, Owned, Structures, Plants;
            internal bool Invalid;
        }

        // All counts come from the exact arrays being saved. Do not call
        // virtual asset lookups on a worker, or publish a provisional map.
        internal static MapMetaData Read(SavedMap map, Dictionary<string,BuildingAsset> kinds,
            Dictionary<string,EquipmentAsset> equipment, Func<int,Action<int>,Action,bool> dispatch)
        {
            var items=map.items;
            var houses=map.buildings;
            if (items==null || houses==null || items.Count+houses.Count<8192 ||
                kinds==null || equipment==null || kinds.Comparer!=EqualityComparer<string>.Default ||
                equipment.Comparer!=EqualityComparer<string>.Default) return map.getMeta();
            const int n=24;
            var counts=new Totals[n];
            bool ran=dispatch(n,p=>
            {
                Totals value=default(Totals);
                int end=(int)((long)houses.Count*(p+1)/n);
                for(int j=(int)((long)houses.Count*p/n);j<end;j++)
                {
                    var b=houses[j];
                    if(b==null || b.asset_id==null) {value.Invalid=true;break;}
                    if(!kinds.TryGetValue(b.asset_id,out var asset))continue;
                    if(asset==null) {value.Invalid=true;break;}
                    if(b.cityID!=-1)value.Owned++;
                    value.Structures++;
                    if(asset.flora)value.Plants++;
                }
                end=(int)((long)items.Count*(p+1)/n);
                for(int j=(int)((long)items.Count*p/n);j<end;j++)
                {
                    var item=items[j];
                    if(item==null || item.asset_id==null) {value.Invalid=true;break;}
                    if(!equipment.ContainsKey(item.asset_id))continue;
                    if(item.favorite)value.Favorites++;
                    value.Equipment++;
                }
                counts[p]=value;
            },null);
            if(!ran)return map.getMeta();
            foreach(var value in counts)if(value.Invalid)return map.getMeta();
            // Retain the native routine for everything except the two
            // independent lists. Restore original references on any failure.
            MapMetaData meta;
            try
            {
                map.items=new List<ItemData>();
                map.buildings=new List<BuildingData>();
                meta=map.getMeta();
            }
            finally { map.items=items; map.buildings=houses; }
            foreach(var value in counts)
            {
                meta.buildings+=value.Owned;
                meta.structures+=value.Structures;
                meta.vegetation+=value.Plants;
                meta.equipment+=value.Equipment;
                meta.favorite_items+=value.Favorites;
            }
            Completed++;
            return meta;
        }
    }
}
