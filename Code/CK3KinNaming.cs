using System;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3DynastySystem
    {
        // WorldBox assigns great clan and family before choosing a baby's sex.
        // Defer the dynasty hook for the child until makeBaby has returned.
        [ThreadStatic] static int deliveryDepth;

        [HarmonyPatch(typeof(BabyMaker),nameof(BabyMaker.makeBaby))]
        internal static class NamingAtBirth
        {
            static void Prefix(out int __state){__state=deliveryDepth++;}
            static void Finalizer(int __state){deliveryDepth=__state;}
            static void Postfix(Actor __result)
            {
                var baby=__result;
                if(!TabletopConfig.Enabled || CK3NativeEngine.IsActive || Config.worldLoading ||
                    baby?.data==null || !baby.isAlive() || !baby.isSapient())return;
                var d=baby.data;
                CK3KinRegister.Link(d.id,d.parent_id_1,d.parent_id_2);
                CK3KinRegister.RecordBirth(d,baby.city?.id??-1,baby.city?.name);
                if(d.ancestor_family<0 && baby.family!=null)d.ancestor_family=baby.family.id;
                if(!d.custom_name && string.IsNullOrEmpty(d.name))baby.getName();
                if(baby.clan==null)return;
                EnsureLoaded();
                int year=Date.getCurrentYear();
                var h=EnsureHouseFromLiveClan(baby.clan,
                    GetOrAssignCultureNamingStyle(baby.clan.getClanCulture()??baby.culture,baby.kingdom),year);
                if(h!=null){UpsertMemberFromLiveActor(baby,h,year);StateVersion++;}
            }
        }

        static bool KnownLine(long id,out LifeEvent line)
        {
            return CK3KinRegister.Surname(id,out line) && KinNames.Trusted(line.Text) &&
                line.Code>=0 && line.Code<StyleCount;
        }

        static void RegisterSurname(long id,string surname,int style,long source)
        {
            if(!KinNames.Trusted(surname) || KnownLine(id,out _))return;
            CK3KinRegister.Event(id,LifeKind.Line,source,style,surname);
        }

        // An imported house may have stored the place and surname together.
        // Only normalize that derived value, never a custom house or personal name.
        static string PlaceLine(Clan clan)
        {
            var data=clan?.data;
            if(data==null || data.custom_name)return null;
            string line=KinNames.PlaceLine(clan.name,data.founder_city_name,data.founder_actor_name);
            if(line==null || data.founder_actor_id<0)return line;
            var founder=World.world?.units?.get(data.founder_actor_id);
            return line!=null && founder?.data?.custom_name==true ? string.Empty:line;
        }

        static string HouseSurname(long id,ref int style)
        {
            if(id<0)return null;
            var clan=World.world?.clans?.get(id);
            var h=GetHouse(id);
            // A player named house is a caption, not evidence of a surname.
            if(clan?.data?.custom_name==true)return null;
            string verified=PlaceLine(clan);
            if(verified!=null)
            {
                if(verified.Length!=0)style=StyleHuaxia;
                return verified;
            }
            if(h!=null && KinNames.Trusted(h.Surname))
            {
                if(h.NamingStyle>=0 && h.NamingStyle<StyleCount)style=h.NamingStyle;
                return h.Surname;
            }
            var label=clan?.name;
            if(!KinNames.Trusted(label) || !label.EndsWith("氏",StringComparison.Ordinal))return null;
            var sn=KinNames.Strip(label);
            return KinNames.Trusted(sn)?sn:null;
        }

        // Preserve the original precedence of one's own great clan, then the
        // parents' great clans in parent order. Only after that use recorded
        // commoner lines. Lookup checks active, roster, deceased and old rolls.
        static string LineFor(ActorData d,long clan,ref int style,out long source)
        {
            source=KinNames.House;
            if(KnownLine(d.id,out var prior))
            {
                style=prior.Code;source=prior.Related;
                return prior.Text;
            }
            var own=HouseSurname(clan,ref style);
            if(!string.IsNullOrEmpty(own))
            {
                for(int i=0;i<2;i++)
                {
                    long id=i==0?d.parent_id_1:d.parent_id_2;
                    if(id>=0 && id!=d.id && KnownLine(id,out var parentLine) && parentLine.Text==own)
                    {source=id;break;}
                }
                return own;
            }

            string ordinary=null;
            long person=-1;
            int naming=style;
            for(int i=0;i<2;i++)
            {
                long id=i==0?d.parent_id_1:d.parent_id_2;
                if(id<0 || id==d.id || i==1 && id==d.parent_id_1)continue;
                CK3KinRegister.Lookup(id,out var parent);
                if(parent.Id==id && parent.Clan>=0)
                {
                    var sn=HouseSurname(parent.Clan,ref style);
                    if(!string.IsNullOrEmpty(sn)){source=id;return sn;}
                }
                if(ordinary==null && KnownLine(id,out var line))
                {
                    ordinary=line.Text;person=id;naming=line.Code;
                }
            }
            if(ordinary!=null){source=person;style=naming;return ordinary;}
            source=d.parent_id_1>=0 || d.parent_id_2>=0?KinNames.FirstRecorded:KinNames.Founder;
            return string.Empty;
        }

        static string ResolveInheritedSurname(Actor actor,ref int style)
        {
            return actor?.data==null?string.Empty:LineFor(actor.data,actor.clan?.id??-1,ref style,out _);
        }

        static string FounderSurname(int style,string species,long seed)
        {
            int s=Mathf.Clamp(style,0,StyleCount-1);
            var fromLibrary=CK3WordLibraryLoader.PickSurname(s,species,seed);
            if(KinNames.Trusted(fromLibrary))return fromLibrary.Trim();
            var pool=SurnamePools[s];
            return pool[(int)(Hash64(seed,53L)%(ulong)pool.Length)];
        }

        static string NameFor(ActorData data,long clan,int style,ActorSex sex,long seed,bool noble,string species,bool commit)
        {
            string sn=LineFor(data,clan,ref style,out var source);
            if(string.IsNullOrEmpty(sn))
            {
                // For a new branch whose parents have no reliable names, siblings
                // share a stable seed. Do not backfill that name onto either parent.
                long first=data.parent_id_1,second=data.parent_id_2;
                long baseId=first<0?(second<0?data.id:second):second<0?first:Math.Min(first,second);
                long familySeed=unchecked(World.world.map_stats.life_dna+baseId*543);
                sn=FounderSurname(style,species,familySeed);
            }
            string full=GenerateUnitName(style,sn,sex,seed,noble,species);
            if(commit && !string.IsNullOrEmpty(full))RegisterSurname(data.id,sn,style,source);
            return full;
        }

        internal static void NameResidentBaby(ActorData baby)
        {
            if(!TabletopConfig.Enabled || baby==null || baby.custom_name || !string.IsNullOrEmpty(baby.name))return;
            var w=World.world;
            var culture=w.cultures?.get(baby.culture);
            var kingdom=w.kingdoms?.get(baby.civ_kingdom_id);
            int style=GetOrAssignCultureNamingStyle(culture,kingdom);
            if(culture==null && kingdom?.getCulture()==null)
                style=CK3CultureBinding.ForFounder(baby.asset_id,style,Hash64(baby.id,281L));
            long seed=unchecked(w.map_stats.life_dna+baby.id*543);
            baby.name=NameFor(baby,baby.clan,style,baby.sex,seed,false,baby.asset_id,true);
        }

        static string ForFounder(Actor founder,ref int style)
        {
            if(founder?.data==null)return null;
            if(string.IsNullOrEmpty(founder.data.name) && !founder.data.custom_name)founder.getName();
            if(KnownLine(founder.id,out var prior)){style=prior.Code;return prior.Text;}
            if(founder.data.custom_name)return null;
            return ResolveInheritedSurname(founder,ref style);
        }

        static void SyncActorNameWithHouse(Actor actor,DynastyHouseRecord house)
        {
            if(actor?.data==null || actor.data.custom_name || house==null || !KinNames.Trusted(house.Surname) ||
                actor.clan?.data?.custom_name==true || KnownLine(actor.id,out _))return;
            string cur=actor.getName();
            if(KnownLine(actor.id,out _) || string.IsNullOrWhiteSpace(cur))return;
            int style=house.NamingStyle;
            if(KinNames.Matches(cur,house.Surname,style))
            {
                long source=PlaceLine(actor.clan)==house.Surname?KinNames.Legacy:KinNames.House;
                RegisterSurname(actor.id,house.Surname,style,source);
                return;
            }
            // Only attach a surname to a verifiable, previously generated
            // given name. A caption, imported full name or nickname stays intact.
            long seed=unchecked(World.world.map_stats.life_dna+actor.id*543);
            string given=GenerateUnitName(style,string.Empty,actor.data.sex,seed,false,actor.data.asset_id);
            if(!string.Equals(given,cur,StringComparison.Ordinal))return;
            string full=KinNames.Append(cur,house.Surname,style);
            if(full!=cur)actor.setName(full,pTrack:false);
            RegisterSurname(actor.id,house.Surname,style,KinNames.House);
        }
    }
}
