using System;
using System.Collections.Generic;
using System.Reflection;

namespace CK3TabletopMod
{
    internal sealed partial class ResidentSection
    {
        static bool Civic(Type t)
        {
            return t==typeof(BookData) || t==typeof(LanguageData) || t==typeof(SubspeciesData) ||
                t==typeof(CityData) || t==typeof(KingdomData) || t==typeof(ClanData) ||
                t==typeof(ArmyData) || t==typeof(CultureData) || t==typeof(ReligionData) ||
                t==typeof(DiplomacyRelationData) || t==typeof(AllianceData) || t==typeof(WarData) || t==typeof(PlotData);
        }

        static bool KnownCivicProperty(FieldInfo f)
        {
            var t=f.DeclaringType;
            if(t==typeof(SubspeciesData))
                return f.Name=="saved_chromosome_data" && f.FieldType==typeof(List<ChromosomeData>) ||
                    (f.Name=="saved_traits" || f.Name=="saved_actor_birth_traits") && f.FieldType==typeof(List<string>);
            if(t==typeof(LanguageData))
                return f.Name=="structure" && f.FieldType==typeof(LanguageStructure) ||
                    f.Name=="saved_traits" && f.FieldType==typeof(List<string>);
            if(t==typeof(AllianceData))return f.Name=="kingdoms" && f.FieldType==typeof(List<long>);
            if(t==typeof(WarData) && f.FieldType==typeof(List<long>))
                return f.Name=="list_attackers" || f.Name=="list_defenders" ||
                    f.Name=="past_attackers" || f.Name=="past_defenders" ||
                    f.Name=="died_attackers" || f.Name=="died_defenders";
            if(t==typeof(CityData))
                return f.Name=="equipment" && f.FieldType==typeof(CityEquipment) ||
                    f.Name=="zones" && f.FieldType==typeof(List<ZoneData>) ||
                    f.Name=="past_rulers" && f.FieldType==typeof(List<LeaderEntry>);
            if(f.Name=="saved_traits" && f.FieldType==typeof(List<string>))
                return t==typeof(KingdomData) || t==typeof(ClanData) || t==typeof(CultureData) || t==typeof(ReligionData);
            if(f.FieldType==typeof(List<LeaderEntry>))
                return t==typeof(KingdomData) && f.Name=="past_rulers" ||
                    t==typeof(ClanData) && f.Name=="past_chiefs" ||
                    t==typeof(ArmyData) && f.Name=="past_captains";
            return t==typeof(CultureData) && f.Name=="onomastics" && f.FieldType==typeof(Dictionary<MetaType,string>);
        }

        static bool CivicContracts(Type t)
        {
            if(t==typeof(BookData))return true;
            if(t==typeof(SubspeciesData))
                return KnownFields(typeof(ChromosomeData),"loci","super_loci","void_loci","chromosome_type");
            if(t==typeof(LanguageData))
                return KnownFields(typeof(LanguageStructure),
                    "sets_vowels","sets_consonants","sets_onset_1","sets_onset_2","sets_codas_1","sets_codas_2",
                    "sets_diphthongs","syllables_start","syllables_mid","syllables_ends","word_patterns","word_weights",
                    "settings_articles","settings_prefixes","settings_suffixes") &&
                    KnownFields(typeof(ArticleSettings),"enabled","sets","separator") &&
                    KnownFields(typeof(PrefixesSettings),"enabled","sets","separator") &&
                    KnownFields(typeof(SuffixesSettings),"enabled","sets","separator");
            if(t==typeof(CityData) && (!KnownFields(typeof(ZoneData),"x","y") ||
                !KnownFields(typeof(CityEquipment),"item_storage_weapons","item_storage_helmets",
                    "item_storage_armor","item_storage_boots","item_storage_rings","item_storage_amulets")))
                return false;
            return t==typeof(CultureData) || t==typeof(ReligionData) ||
                t==typeof(DiplomacyRelationData) || t==typeof(AllianceData) || t==typeof(WarData) || t==typeof(PlotData) ||
                KnownFields(typeof(LeaderEntry),"id","color_id","name","timestamp_ago","timestamp_end");
        }

        static bool ListCopy<T>(List<T> source,out List<T> result)
        {
            result=null;
            if(!Standard(source))return false;
            if(source!=null)result=new List<T>(source);
            return true;
        }

        static bool Rulers(List<LeaderEntry> source,out List<LeaderEntry> target)
        {
            target=null;
            if(source==null)return true;
            if(!Standard(source))return false;
            target=new List<LeaderEntry>(source.Count);
            foreach(var value in source)
            {
                if(!Standard(value))return false;
                target.Add(value==null ? null : new LeaderEntry { id=value.id,name=value.name,
                    color_id=value.color_id,timestamp_ago=value.timestamp_ago,timestamp_end=value.timestamp_end });
            }
            return true;
        }

        static bool EquipmentList(List<long> source,ref List<long> target)
        {
            if (!Standard(source)) return false;
            if (source==null) target=null;
            else target.AddRange(source);
            return true;
        }

        static bool Stockroom(CityEquipment source,out CityEquipment target)
        {
            target=null;
            if(source==null)return true;
            if(!Standard(source))return false;
            // The internal slot dictionary references the six lists. Construct
            // a new one so it never points back into the live city.
            target=new CityEquipment();
            if(!EquipmentList(source.item_storage_weapons,ref target.item_storage_weapons) ||
                !EquipmentList(source.item_storage_helmets,ref target.item_storage_helmets) ||
                !EquipmentList(source.item_storage_armor,ref target.item_storage_armor) ||
                !EquipmentList(source.item_storage_boots,ref target.item_storage_boots) ||
                !EquipmentList(source.item_storage_rings,ref target.item_storage_rings) ||
                !EquipmentList(source.item_storage_amulets,ref target.item_storage_amulets))return false;
            return true;
        }

        // LanguageStructure's constructor consumes the world RNG. Clone the
        // record and detach its arrays, including each inner settings list.
        static T[] CopyLetters<T>(T[] values)
        {
            return values==null ? null : (T[])values.Clone();
        }

        static bool ScriptSettings<T>(T source,out T target) where T:StructureSettings
        {
            target=null;
            if(source==null)return true;
            if(!Standard(source))return false;
            target=(T)copy(source);
            target.enabled=CopyLetters(source.enabled);
            target.separator=CopyLetters(source.separator);
            if(source.sets!=null)
            {
                target.sets=new string[source.sets.Length][];
                for(int i=0;i<target.sets.Length;i++)target.sets[i]=CopyLetters(source.sets[i]);
            }
            return true;
        }

        static bool ScriptRecord(LanguageStructure source,out LanguageStructure target)
        {
            target=null;
            if(source==null)return true;
            if(!Standard(source))return false;
            target=(LanguageStructure)copy(source);
            target.sets_vowels=CopyLetters(source.sets_vowels);
            target.sets_consonants=CopyLetters(source.sets_consonants);
            target.sets_onset_1=CopyLetters(source.sets_onset_1);
            target.sets_onset_2=CopyLetters(source.sets_onset_2);
            target.sets_codas_1=CopyLetters(source.sets_codas_1);
            target.sets_codas_2=CopyLetters(source.sets_codas_2);
            target.sets_diphthongs=CopyLetters(source.sets_diphthongs);
            target.syllables_start=CopyLetters(source.syllables_start);
            target.syllables_mid=CopyLetters(source.syllables_mid);
            target.syllables_ends=CopyLetters(source.syllables_ends);
            target.word_patterns=CopyLetters(source.word_patterns);
            target.word_weights=CopyLetters(source.word_weights);
            return ScriptSettings(source.settings_articles,out target.settings_articles) &&
                ScriptSettings(source.settings_prefixes,out target.settings_prefixes) &&
                ScriptSettings(source.settings_suffixes,out target.settings_suffixes);
        }

        static bool SpeciesRecord(SubspeciesData source,SubspeciesData target)
        {
            var rows=source.saved_chromosome_data;
            if(!Standard(rows) || !ListCopy(source.saved_traits,out target.saved_traits) ||
                !ListCopy(source.saved_actor_birth_traits,out target.saved_actor_birth_traits))return false;
            if(rows==null)return true;
            var result=target.saved_chromosome_data=new List<ChromosomeData>(rows.Count);
            foreach(var row in rows)
            {
                if(row==null){ result.Add(null); continue; }
                if(!Standard(row))return false;
                var view=(ChromosomeData)copy(row);
                if(!ListCopy(row.loci,out view.loci) || !ListCopy(row.super_loci,out view.super_loci) ||
                    !ListCopy(row.void_loci,out view.void_loci))return false;
                result.Add(view);
            }
            return true;
        }

        // A town used to allocate a second ZoneData object for every zone
        // while the world was stopped. Keep coordinates in the worker's
        // private row and reconstruct a shared scratch list on the writer.
        readonly struct ZonePoint
        {
            internal readonly int X,Y;
            internal ZonePoint(ZoneData zone) { X=zone.x; Y=zone.y; }
        }

        ZonePoint[][] zonePages;

        static bool PackZones(CityData source,CityData target,ZonePoint[][] pages,int index)
        {
            var zones=source.zones;
            if(pages==null || zones.Count<8)return false;
            var cells=new ZonePoint[zones.Count];
            for(int i=0;i<cells.Length;i++)
            {
                var z=zones[i];
                if(z==null || !Standard(z))return false;
                cells[i]=new ZonePoint(z);
            }
            target.zones=null;
            pages[index]=cells;
            return true;
        }

        static void WriteCities(Newtonsoft.Json.JsonSerializer serializer,Newtonsoft.Json.JsonTextWriter json,
            object[] rows,ZonePoint[][] pages)
        {
            var storage=new List<ZoneData>();
            var view=new List<ZoneData>();
            json.WriteStartArray();
            for(int i=0;i<rows.Length;i++)
            {
                var points=pages[i];
                if(points==null) { serializer.Serialize(json,rows[i]); continue; }
                var city=(CityData)rows[i];
                view.Clear();
                for(int j=0;j<points.Length;j++)
                {
                    if(j==storage.Count)storage.Add(new ZoneData());
                    var z=storage[j];
                    z.x=points[j].X;
                    z.y=points[j].Y;
                    view.Add(z);
                }
                city.zones=view;
                try { serializer.Serialize(json,city); }
                finally { city.zones=null; }
            }
            json.WriteEndArray();
        }


        static bool CopyCivic(BaseSystemData source,BaseSystemData target,ZonePoint[][] pages,int index)
        {
            // The history on BaseSystemData is detached by CopyHistory.
            // A war owns six independent lists, including fallen participants.
            if(source is PlotData || source is BookData)return true;
            if(source is SubspeciesData species)return SpeciesRecord(species,(SubspeciesData)target);
            if(source is LanguageData language)
            {
                var script=(LanguageData)target;
                return ListCopy(language.saved_traits,out script.saved_traits) &&
                    ScriptRecord(language.structure,out script.structure);
            }
            if(source is AllianceData pact)
                return ListCopy(pact.kingdoms,out ((AllianceData)target).kingdoms);
            if(source is WarData war)
            {
                var w=(WarData)target;
                return ListCopy(war.list_attackers,out w.list_attackers) &&
                    ListCopy(war.list_defenders,out w.list_defenders) &&
                    ListCopy(war.past_attackers,out w.past_attackers) &&
                    ListCopy(war.past_defenders,out w.past_defenders) &&
                    ListCopy(war.died_attackers,out w.died_attackers) &&
                    ListCopy(war.died_defenders,out w.died_defenders);
            }
            if(source is CityData city)
            {
                var c=(CityData)target;
                if(!Standard(city.zones) || !Rulers(city.past_rulers,out c.past_rulers) ||
                    !Stockroom(city.equipment,out c.equipment))return false;
                if(city.zones==null || PackZones(city,c,pages,index))return true;
                c.zones=new List<ZoneData>(city.zones.Count);
                foreach(var z in city.zones)
                {
                    if(!Standard(z))return false;
                    c.zones.Add(z==null ? null : new ZoneData{x=z.x,y=z.y});
                }
                return true;
            }
            if(source is KingdomData k)
                return Rulers(k.past_rulers,out ((KingdomData)target).past_rulers) &&
                    ListCopy(k.saved_traits,out ((KingdomData)target).saved_traits);
            if(source is ClanData clan)
                return Rulers(clan.past_chiefs,out ((ClanData)target).past_chiefs) &&
                    ListCopy(clan.saved_traits,out ((ClanData)target).saved_traits);
            if(source is ArmyData army)
                return Rulers(army.past_captains,out ((ArmyData)target).past_captains);
            if(source is CultureData culture)
            {
                var c=(CultureData)target;
                var names=culture.onomastics;
                if(names!=null)
                {
                    if(!Standard(names) || names.Comparer!=EqualityComparer<MetaType>.Default)return false;
                    c.onomastics=new Dictionary<MetaType,string>(names,names.Comparer);
                }
                return ListCopy(culture.saved_traits,out c.saved_traits);
            }
            return source is ReligionData religion &&
                ListCopy(religion.saved_traits,out ((ReligionData)target).saved_traits);
        }
    }
}
