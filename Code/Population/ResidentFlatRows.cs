using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CK3TabletopMod
{
    // Already detached scalar pages may contain tens of thousands of
    // buildings and items. Use Json.NET's actual property order, escaping,
    // number formatting and default values without boxing every scalar.
    internal sealed partial class ResidentSection
    {
        delegate void Put(JsonWriter writer,BaseSystemData source);

        static Put Scalar<T>(JsonProperty p,Func<BaseSystemData,T> read,Action<JsonWriter,T> write)
        {
            if(p.PropertyType!=typeof(T) || p.DefaultValue!=null && !(p.DefaultValue is T))return null;
            var omit=p.DefaultValue==null?default(T):(T)p.DefaultValue;
            string key=p.PropertyName;
            return (writer,row)=>
            {
                T value=read(row);
                if(EqualityComparer<T>.Default.Equals(value,omit))return;
                writer.WritePropertyName(key);
                write(writer,value);
            };
        }

        static Put Field(JsonProperty p,bool gear)
        {
            void Text(JsonWriter w,string value)=>w.WriteValue(value);
            void Number(JsonWriter w,int value)=>w.WriteValue(value);
            void Long(JsonWriter w,long value)=>w.WriteValue(value);
            void Flag(JsonWriter w,bool value)=>w.WriteValue(value);
            switch(p.UnderlyingName)
            {
                case "id":return Scalar(p,v=>v.id,Long);
                case "name":return Scalar(p,v=>v.name,Text);
                case "name_culture_id":return Scalar(p,v=>v.name_culture_id,Long);
                case "custom_name":return Scalar(p,v=>v.custom_name,Flag);
                case "favorite":return Scalar(p,v=>v.favorite,Flag);
                case "created_time":return Scalar(p,v=>v.created_time,(w,x)=>w.WriteValue(x));
                case "died_time":return Scalar(p,v=>v.died_time,(w,x)=>w.WriteValue(x));
            }
            if(!gear)
            {
                switch(p.UnderlyingName)
                {
                    case "cityID":return Scalar(p,v=>((BuildingData)v).cityID,Long);
                    case "asset_id":return Scalar(p,v=>((BuildingData)v).asset_id,Text);
                    case "mainX":return Scalar(p,v=>((BuildingData)v).mainX,Number);
                    case "mainY":return Scalar(p,v=>((BuildingData)v).mainY,Number);
                    case "health":return Scalar(p,v=>((BuildingData)v).health,Number);
                    case "frameID":return Scalar(p,v=>((BuildingData)v).frameID,Number);
                    case "state":return Scalar(p,v=>((BuildingData)v).state,(w,x)=>w.WriteValue((int)x));
                    case "grow_time":return Scalar(p,v=>((BuildingData)v).grow_time,(w,x)=>w.WriteValue(x));
                }
                return null;
            }
            switch(p.UnderlyingName)
            {
                case "asset_id":return Scalar(p,v=>((ItemData)v).asset_id,Text);
                case "material":return Scalar(p,v=>((ItemData)v).material,Text);
                case "creator_id":return Scalar(p,v=>((ItemData)v).creator_id,Long);
                case "creator_kingdom_id":return Scalar(p,v=>((ItemData)v).creator_kingdom_id,Long);
                case "durability":return Scalar(p,v=>((ItemData)v).durability,Number);
                case "created_by_player":return Scalar(p,v=>((ItemData)v).created_by_player,Flag);
                case "by":return Scalar(p,v=>((ItemData)v).by,Text);
                case "from":return Scalar(p,v=>((ItemData)v).from,Text);
                case "kills":return Scalar(p,v=>((ItemData)v).kills,Number);
                case "modifiers":
                    if(p.ShouldSerialize==null || p.PropertyType!=typeof(ListPool<string>))return null;
                    return (w,v)=>
                    {
                        if(!p.ShouldSerialize(v))return;
                        var mods=((ItemData)v).modifiers;
                        w.WritePropertyName(p.PropertyName);
                        w.WriteStartArray();
                        for(int i=0;i<mods.Count;i++)w.WriteValue(mods[i]);
                        w.WriteEndArray();
                    };
            }
            return null;
        }

        // Only fields proven absent by the page packer can be omitted
        // unconditionally. Any new field or changed contract uses the
        // original generic writer for the complete section.
        static Put[] Columns(JsonSerializer serializer,bool gear)
        {
            Type type=gear?typeof(ItemData):typeof(BuildingData);
            if(!(serializer.ContractResolver.ResolveContract(type) is JsonObjectContract contract) ||
                contract.Converter!=null || contract.ExtensionDataGetter!=null ||
                contract.OnSerializingCallbacks.Count!=0 || contract.OnSerializedCallbacks.Count!=0)return null;
            var plan=new List<Put>();
            foreach(var p in contract.Properties)
            {
                if(p.Ignored || !p.Readable)continue;
                var defaults=p.DefaultValueHandling ?? serializer.DefaultValueHandling;
                if((defaults & DefaultValueHandling.Ignore)==0 ||
                    (p.NullValueHandling??serializer.NullValueHandling)!=NullValueHandling.Include ||
                    p.Converter!=null || p.ItemConverter!=null || p.GetIsSpecified!=null ||
                    p.ShouldSerialize!=null && (!gear || p.UnderlyingName!="modifiers"))return null;
                switch(p.UnderlyingName)
                {
                    case "books":case "resources":
                        if(gear || p.DefaultValue!=null)return null;
                        continue;
                    case "past_names":case "custom_data_flags":case "custom_data_int":case "custom_data_long":
                    case "custom_data_float":case "custom_data_string":case "custom_data_bool":
                        if(p.DefaultValue!=null)return null;
                        continue;
                }
                var put=Field(p,gear);
                if(put==null)return null;
                plan.Add(put);
            }
            return plan.ToArray();
        }

        void WritePages(JsonSerializer serializer,JsonTextWriter json,object[] rows)
        {
            var columns=Columns(serializer,pooled);
            if(columns==null){serializer.Serialize(json,ExpandRows(rows));return;}
            var house=pooled?null:new BuildingData();
            var item=pooled?new ItemData():null;
            BaseSystemData value=pooled?(BaseSystemData)item:house;
            try
            {
                json.WriteStartArray();
                for(int i=0;i<rows.Length;i++)
                {
                    if(!(rows[i] is Page page))
                    {
                        serializer.Serialize(json,rows[i]);
                        continue;
                    }
                    if(pooled)page.Gear[i-page.Begin].Set(item);
                    else page.Houses[i-page.Begin].Set(house);
                    json.WriteStartObject();
                    for(int j=0;j<columns.Length;j++)columns[j](json,value);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            finally {item?.modifiers.Dispose();}
        }
    }
}
