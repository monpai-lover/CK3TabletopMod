using System;
using System.Threading;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal sealed partial class ResidentSection
    {
        // Keep ordinary scalar rows in contiguous arrays instead of making a
        // managed object (and a pooled list for each item) during capture.
        // Preserve the original type on output so the engine's JSON field
        // names, ordering and default-value rules still apply.
        struct Header
        {
            internal long Id, Culture;
            internal string Name;
            internal double Created, Died;
            internal bool Custom, Favorite;

            internal void Read(BaseSystemData value)
            {
                Id=value.id; Culture=value.name_culture_id; Name=value.name;
                Created=value.created_time; Died=value.died_time;
                Custom=value.custom_name; Favorite=value.favorite;
            }

            internal void Set(BaseSystemData value)
            {
                value.id=Id; value.name_culture_id=Culture; value.name=Name;
                value.created_time=Created; value.died_time=Died;
                value.custom_name=Custom; value.favorite=Favorite;
            }
        }

        struct BuildingRow
        {
            Header header;
            long city;
            string asset;
            int x,y,health,frame;
            BuildingState state;
            float growth;

            internal void Read(BuildingData b)
            {
                header.Read(b);
                city=b.cityID; asset=b.asset_id; x=b.mainX; y=b.mainY;
                health=b.health; frame=b.frameID; state=b.state; growth=b.grow_time;
            }

            internal void Set(BuildingData b)
            {
                header.Set(b);
                b.cityID=city; b.asset_id=asset; b.mainX=x; b.mainY=y;
                b.health=health; b.frameID=frame; b.state=state; b.grow_time=growth;
            }
        }

        struct ItemRow
        {
            Header header;
            long creator, kingdom;
            string asset, material, by, origin;
            int durability, kills, count;
            bool made;
            string first, second;
            string[] rest;

            internal void Read(ItemData item)
            {
                header.Read(item);
                creator=item.creator_id; kingdom=item.creator_kingdom_id;
                asset=item.asset_id; material=item.material; by=item.by; origin=item.from;
                durability=item.durability; kills=item.kills; made=item.created_by_player;
                var mods=item.modifiers;
                count=mods.Count;
                if (count>0) first=mods[0];
                if (count>1) second=mods[1];
                if (count>2)
                {
                    rest=new string[count-2];
                    for(int i=2;i<count;i++)rest[i-2]=mods[i];
                }
            }

            internal void Set(ItemData item)
            {
                header.Set(item);
                item.creator_id=creator; item.creator_kingdom_id=kingdom;
                item.asset_id=asset; item.material=material; item.by=by; item.from=origin;
                item.durability=durability; item.kills=kills; item.created_by_player=made;
                var mods=item.modifiers;
                mods.Clear();
                if (count>0) mods.Add(first);
                if (count>1) mods.Add(second);
                for(int i=2;i<count;i++)mods.Add(rest[i-2]);
            }
        }

        // Each job has one stripe. Only a completed writer can publish
        // its cleared rows. Concurrent snapshots therefore never alias,
        // including after a failed write. Limit the retained capacity to
        // 48 * 1024 buildings and 48 * 512 items across all maps.
        sealed class Page
        {
            internal const int Stripes=48;
            static readonly BuildingRow[][] houses=new BuildingRow[Stripes][];
            static readonly ItemRow[][] equipment=new ItemRow[Stripes][];
            internal readonly int Begin;
            readonly int stripe,count;
            internal readonly BuildingRow[] Houses;
            internal readonly ItemRow[] Gear;

            internal Page(int slot,int start,int end,bool items)
            {
                stripe=slot;
                Begin=start;
                count=end-start;
                if(items)Gear=Take(equipment,512);
                else Houses=Take(houses,1024);
            }

            T[] Take<T>(T[][] slots,int limit)
            {
                if(count>limit)return new T[count];
                var a=Interlocked.Exchange(ref slots[stripe],null);
                return a!=null && a.Length>=count ? a : new T[(count+127)&~127];
            }

            internal void Release()
            {
                if(Gear!=null)Return(equipment,Gear,512);
                else Return(houses,Houses,1024);
            }

            void Return<T>(T[][] slots,T[] data,int limit)
            {
                if(data.Length>limit)return;
                // Preserve no previous names, modifiers or custom references.
                // Unused capacity is either initial or already clear.
                Array.Clear(data,0,count);
                Interlocked.CompareExchange(ref slots[stripe],data,null);
            }
        }
        Page[] leases;

        static bool PlainHouses()
        {
            return KnownFields(typeof(BuildingData),
                "id","name","name_culture_id","custom_name","created_time","died_time","favorite",
                "past_names","custom_data_int","custom_data_long","custom_data_float","custom_data_bool",
                "custom_data_string","custom_data_flags","health","state","mainX","mainY","asset_id",
                "cityID","grow_time","resources","books","frameID");
        }

        internal int PackedRows { get; private set; }

        // Json.NET consumes one entry completely before advancing. The
        // temporary DTOs and weapon modifiers are private to this writer.
        IEnumerable<object> ExpandRows(object[] rows)
        {
            BuildingData house=pooled ? null : new BuildingData();
            ItemData item=pooled ? new ItemData() : null;
            try
            {
                for(int i=0;i<rows.Length;i++)
                {
                    if (!(rows[i] is Page page)) yield return rows[i];
                    else if (pooled)
                    {
                        page.Gear[i-page.Begin].Set(item);
                        yield return item;
                    }
                    else
                    {
                        page.Houses[i-page.Begin].Set(house);
                        yield return house;
                    }
                }
            }
            finally { item?.modifiers.Dispose(); }
        }
    }
}
