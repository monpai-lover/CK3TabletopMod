using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CK3TabletopMod
{
    // The game creates new ActorData with many fields already set to
    // their serialized defaults. Json.NET normally assigns these again
    // via reflection for each missing key. Limit the shorter initial
    // presence table to the known WorldBox contract and fresh instances.
    internal static class ResidentDefaults
    {
        internal static bool Fresh(ActorData a)
        {
            return a!=null && a.GetType()==typeof(ActorData) &&
                a.saved_items==null && a.inventory==null && a.x==0 && a.y==0 &&
                a.transportID==-1 && a.homeBuildingID==-1 && a.profession==UnitProfession.Nothing &&
                a.past_names==null && a.custom_data_int==null && a.custom_data_long==null &&
                a.custom_data_float==null && a.custom_data_bool==null &&
                a.custom_data_string==null && a.custom_data_flags==null &&
                a.cityID==-1 && a.civ_kingdom_id==-1 && a.favorite_food=="" && a.head==-1 &&
                a.culture==-1 && a.clan==-1 && a.subspecies==-1 && a.language==-1 &&
                a.plot==-1 && a.religion==-1 && a.family==-1 && a.army==-1 &&
                a.lover==-1 && a.best_friend_id==-1 && a.renown==0 && a.kills==0 &&
                a.food_consumed==0 && a.age_overgrowth==1 && a.births==0 &&
                a.parent_id_1==-1 && a.parent_id_2==-1 && a.ancestor_family==-1 &&
                a.generation==1 && a.pollen==0 && a.loot==0 && a.money==0 &&
                a.happiness==0 && a.stamina==0 && a.mana==0 && a.level==1 &&
                a.experience==0 && a.phenotype_shade==0 && a.phenotype_index==0 &&
                a.health==100 && !a.custom_name && a.name_culture_id==-1 &&
                a.died_time==0 && !a.favorite;
        }

        // Only called once per reader. Keep every legacy setter and the
        // fields it may modify, in the contract's order. A missing actorID
        // can set id to zero. That operation must still take place.
        internal static JsonProperty[] Plan(JsonSerializer reader,JsonPropertyCollection keys)
        {
            if(reader==null || reader.GetType()!=typeof(JsonSerializer) ||
                reader.DefaultValueHandling!=DefaultValueHandling.IgnoreAndPopulate ||
                reader.ContractResolver?.GetType()!=typeof(DefaultContractResolver) ||
                reader.Converters.Count!=4 || reader.Converters[0].GetType()!=typeof(LongJsonConverter) ||
                reader.Converters[1].GetType()!=typeof(LongListJsonConverter) ||
                reader.Converters[2].GetType()!=typeof(NullableLongJsonConverter) ||
                reader.Converters[3].GetType()!=typeof(NullableLongListJsonConverter) ||
                !(reader.ContractResolver.ResolveContract(typeof(ActorData)) is JsonObjectContract contract) ||
                contract.CreatedType!=typeof(ActorData) || contract.Converter!=null ||
                contract.ItemRequired!=null || contract.ItemConverter!=null ||
                contract.OnDeserializingCallbacks.Count!=0 || contract.OnDeserializedCallbacks.Count!=0 ||
                contract.OnErrorCallbacks.Count!=0 || contract.OverrideCreator!=null ||
                contract.ExtensionDataSetter!=null || !ReferenceEquals(keys,contract.Properties) ||
                keys.Count!=68) return null;

            var keep=new List<JsonProperty>();
            // Desktop Json.NET uses dynamic providers, Unity uses reflection.
            var dynamicProvider=typeof(JsonSerializer).Assembly.GetType("Newtonsoft.Json.Serialization.DynamicValueProvider");
            var sample=new ActorData();
            if(!Fresh(sample))return null;
            foreach(var p in keys)
            {
                if(p.Required!=Required.Default || p.PropertyName!=p.UnderlyingName ||
                    p.Converter!=null || p.ItemConverter!=null || p.ShouldDeserialize!=null ||
                    p.SetIsSpecified!=null || p.ValueProvider==null ||
                    (p.ValueProvider.GetType()!=typeof(ReflectionValueProvider) && p.ValueProvider.GetType()!=dynamicProvider) ||
                    (p.DeclaringType!=typeof(ActorData) && p.DeclaringType!=typeof(BaseSystemData) &&
                     p.DeclaringType!=typeof(BaseObjectData)))return null;
                switch(p.PropertyName)
                {
                    case "actorID": case "firstName": case "statsID": case "hunger":
                    case "traits": case "gender": case "age": case "id": case "name":
                    case "asset_id": case "nutrition": case "saved_traits": case "sex": case "created_time":
                        keep.Add(p);
                        continue;
                    case "from_db": case "obsidian_name_id":
                        if(!p.Ignored)return null;
                        continue;
                    case "saved_items": case "inventory": case "x": case "y":
                    case "transportID": case "homeBuildingID": case "profession":
                    case "past_names": case "custom_data_int": case "custom_data_long":
                    case "custom_data_float": case "custom_data_bool": case "custom_data_string":
                    case "custom_data_flags": case "cityID": case "civ_kingdom_id":
                    case "favorite_food": case "head": case "culture": case "clan": case "subspecies":
                    case "language": case "plot": case "religion": case "family": case "army":
                    case "lover": case "best_friend_id": case "renown": case "kills":
                    case "food_consumed": case "age_overgrowth": case "births":
                    case "parent_id_1": case "parent_id_2": case "ancestor_family": case "generation":
                    case "pollen": case "loot": case "money": case "happiness": case "stamina":
                    case "mana": case "level": case "experience": case "phenotype_shade":
                    case "phenotype_index": case "health": case "custom_name":
                    case "name_culture_id": case "died_time": case "favorite":
                        if(!p.Readable || !p.Writable || p.Ignored)return null;
                        object expected=p.DefaultValue;
                        if(expected==null && p.PropertyType.IsValueType)
                        {
                            if(p.PropertyName!="x" && p.PropertyName!="y" && p.PropertyName!="custom_name")
                                return null;
                            expected=Activator.CreateInstance(p.PropertyType);
                        }
                        if(!Equals(p.ValueProvider.GetValue(sample),expected))return null;
                        break;
                    default: return null;
                }
            }
            return keep.Count==14 ? keep.ToArray() : null;
        }
    }
}
