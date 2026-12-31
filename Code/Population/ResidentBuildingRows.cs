using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Read the same live buildings after the actor callbacks have finished.
    // Only the owner can touch the native save objects or collection pools.
    internal static class ResidentBuildingRows
    {
        internal static int Completed { get; private set; }

        struct Entry
        {
            internal BuildingData Data;
            internal List<CityStorageSlot> Slots;
            internal long City;
            internal int Frame;
            internal bool Custom;
        }

        static bool Compatible()
        {
            return ResidentGrid.Unmodified(typeof(BuildingManager),"GetEnumerator") &&
                ResidentGrid.Unmodified(typeof(ObjectContainer<Building>),"GetEnumerator") &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.prepareForSave)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.hasCity)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.getCity)) &&
                ResidentGrid.Unmodified(typeof(Building),"get_city") &&
                ResidentGrid.Unmodified(typeof(Building),"get_resources") &&
                ResidentGrid.Unmodified(typeof(CityResources),nameof(CityResources.save)) &&
                ResidentGrid.Unmodified(typeof(CityResources),nameof(CityResources.getSlots)) &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"get_id") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),nameof(BaseSystemData.save)) &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkInt") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkLong") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkFloat") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkBool") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkString") &&
                ResidentGrid.Unmodified(typeof(BaseSystemData),"checkFlags");
        }

        internal static bool TryAppend(BuildingManager manager,SavedMap map)
        {
            var container=manager?._container;
            var input=container?._hashSet;
            var output=map?.buildings;
            if(input==null || input.Count<16384 || input.Count>131072 ||
                manager.GetType()!=typeof(BuildingManager) || container.GetType()!=typeof(ObjectContainer<Building>) ||
                output==null || output.Count!=0 || output.GetType()!=typeof(List<BuildingData>) ||
                ResidentDispatch.ReadyReaders<3 || !Compatible())return false;

            // The native enumerator walks this set, including its holes.
            // A dirty list or array can still reflect an earlier membership.
            var buildings=new Building[input.Count];
            int pos=0;
            foreach(var item in input)buildings[pos++]=item;
            if(!Append(buildings,output,ResidentDispatch.RunCapture))return false;
            Completed++;
            return true;
        }

        internal static bool Append(Building[] source,List<BuildingData> rows,
            Func<int,Action<int>,Action,bool> submit)
        {
            if(rows.Count!=0)return false;
            const int parts=32;
            var work=new Entry[source.Length];
            var complete=new bool[parts];
            bool submitted=submit(parts,p=>
            {
                int end=source.Length*(p+1)/parts;
                for(int i=source.Length*p/parts;i<end;i++)
                {
                    var b=source[i];
                    if(b==null || b.GetType()!=typeof(Building))return;
                    var data=b.data;
                    if(data==null || data.GetType()!=typeof(BuildingData))return;
                    if(data.state==BuildingState.Removed)continue;
                    var zone=b.current_tile?.zone;
                    if(zone==null)return;
                    var city=zone.city;
                    if(city!=null && (city.GetType()!=typeof(City) || city.data==null))return;
                    long id=city==null ? -1 : city.data.id;
                    var bag=data.resources;
                    List<CityStorageSlot> kept=null;
                    if(bag!=null)
                    {
                        if(bag.GetType()!=typeof(CityResources) || bag._resources==null)return;
                        kept=new List<CityStorageSlot>();
                        // The Values view is lazily created on first access.
                        // Walk occupied dictionary entries in that same order.
                        foreach(var pair in bag._resources)
                        {
                            var slot=pair.Value;
                            if(slot==null)return;
                            if(slot.amount!=0)kept.Add(slot);
                        }
                    }
                    work[i]=new Entry {
                        Data=data,City=id,Frame=b.animData_index,Slots=kept,
                        Custom=data.custom_data_int!=null || data.custom_data_long!=null ||
                            data.custom_data_float!=null || data.custom_data_bool!=null ||
                            data.custom_data_string!=null || data.custom_data_flags!=null
                    };
                }
                complete[p]=true;
            },null);
            if(!submitted)return false;
            for(int i=0;i<parts;i++)if(!complete[i])return false;

            if(rows.Capacity<source.Length)rows.Capacity=source.Length;
            for(int i=0;i<work.Length;i++)
            {
                ref var entry=ref work[i];
                var data=entry.Data;
                if(data==null)continue;
                data.cityID=entry.City;
                if(entry.Slots!=null)data.resources.saved_resources=entry.Slots;
                data.frameID=entry.Frame;
                if(entry.Custom)data.save();
                rows.Add(data);
            }
            return true;
        }
    }
}
