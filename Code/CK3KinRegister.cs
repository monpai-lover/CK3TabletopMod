using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Read one record without calling Resident.Data (which expands a
        // compact resident permanently). Do not generate names, move the
        // walker, change a parent count or materialize their spouse.
        internal static bool KinLookup(long id,out KinNote note)
        {
            note=default;
            if(!Enabled || !people.TryGetValue(id,out var resident))return false;
            note=KinRead(resident);
            return true;
        }

        internal static KinSpelling KinSpellingFor(long id)
        {
            if(!Enabled || !people.TryGetValue(id,out var resident))return default;
            return KinSpellingOf(id,resident);
        }
        static KinSpelling KinSpellingOf(long id,Resident resident)
        {
            var data=resident.Full;
            return CK3KinRegister.ReadSpelling(id,data,data==null?resident.Packed.Extras:null);
        }

        static KinNote KinRead(Resident resident,bool loss=false)
        {
            var a=resident.Full;
            var home=resident.Home;
            var note=a!=null?CK3KinRegister.From(a,null):
                CK3KinRegister.From(in resident.Packed,home.Unsettled?-1:home.City?.id??-1,loss);
            // A captured town changes the entire roster's citizenship. Full
            // ActorData can still contain its value from the previous save.
            note.RealmId=home.Realm;
            return note;
        }

        // Only used by the explicit "inspect person" action. Looking at a
        // card, moving around the tree and viewing a pie never admit anyone.
        internal static Actor VisitKin(long id)
        {
            if(!Enabled || Config.worldLoading || !people.TryGetValue(id,out var resident))return null;
            var trip=resident.Journey;
            if(trip!=null && trip.Tile!=null && trip.Person==resident)
                return Admit(resident,trip.Tile,trip.Position,18.0);
            var tile=HomeTile(resident);
            return tile==null?null:Admit(resident,tile,tile.pos,18.0);
        }

        internal static bool MovingIdentity(long id)
        {
            return Enabled && (changing.Contains(id) || people.ContainsKey(id));
        }

        static void KinLoss(Resident resident,AttackType cause)
        {
            var note=KinRead(resident,true);
            CK3KinRegister.Remember(in note,cause,KinSpellingOf(note.Id,resident));
        }
    }

    internal static partial class CK3KinRegister
    {
        const string Roles="ck3_lineage_offices";
        const string NextId="ck3_next_person";
        static KinArchive past=new KinArchive();
        static KinSpellings spellings=new KinSpellings();
        static KinCountries countries=new KinCountries(past);
        static LifeJournal journal=new LifeJournal();
        static KinLinks children=new KinLinks();
        static MapStats owner;
        static readonly Dictionary<long,string> pendingJobs=new Dictionary<long,string>();
        internal static int Count {get{return past.Count;}}
        internal static bool DeceasedAt(int ordinal,out KinNote p){return past.RowAt(ordinal,out p);}
        internal static int Events {get{return journal.Count;}}
        internal static int Damaged {get{return past.Damaged+journal.Damaged+spellings.Damaged+countries.Damaged;}}
        internal static bool HasChildren(long id){return children.HasChildren(id);}
        internal static IReadOnlyList<long> Children(long id){return children.Children(id);}
        internal static void Link(long child,long a,long b)
        {
            if(a>=0 || b>=0)children.Link(child,a,b);
        }
        internal static IEnumerable<LifeEvent> History(long id)
        {
            EnsureArchive();
            return journal.Entries(id);
        }
        internal static bool Surname(long id,out LifeEvent line)
        {
            EnsureArchive();
            return journal.Surname(id,out line);
        }
        internal static void Clear()
        {
            past=new KinArchive();
            spellings=new KinSpellings();
            countries=new KinCountries(past);
            banners.Clear();
            missingBanners.Clear();
            journal=new LifeJournal();
            children=new KinLinks();
            pendingJobs.Clear();
            owner=null;
        }

        internal static void Reserve(long id)
        {
            var stats=World.world?.map_stats;
            if(stats!=null && id>=stats.id_unit && id<long.MaxValue-1)stats.id_unit=id+1;
        }

        static void EnsureArchive()
        {
            var stats=World.world?.map_stats;
            if(stats==null || owner==stats)return;
            if(owner!=null)Clear();
            owner=stats;
            if(stats.custom_data==null)return;
            string Read(string k){stats.custom_data.get(k,out string v,null);return v;}
            past.Load(Read,Link);
            spellings.Load(Read);
            Reserve(spellings.High);
            countries.Load(Read);
            Reserve(countries.High);
            journal.Load(Read);
            Reserve(past.High);
            Reserve(journal.High);
            if(long.TryParse(Read(NextId),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out long next) && next>stats.id_unit && next<long.MaxValue)
                stats.id_unit=next;
            if(Damaged!=0)Debug.LogWarning("[CK3TabletopMod] Unreadable life pages: "+Damaged);
        }

        internal static void Ready()
        {
            if(CK3NativeEngine.IsActive || World.world?.units==null)return;
            EnsureArchive();
            long high=0;
            foreach(var actor in World.world.units.dict.Values)
            {
                var data=actor?.data;
                if(data==null)continue;
                high=KinPersonIds.Include(high,data.id);
                high=KinPersonIds.Relatives(high,data.parent_id_1,data.parent_id_2,data.lover);
                Link(data.id,data.parent_id_1,data.parent_id_2);
            }
            Reserve(high);
        }

        internal static void Save()
        {
            if(World.world?.map_stats==null || CK3NativeEngine.IsActive)return;
            EnsureArchive();
            if(owner==null)return;
            foreach(var pair in pendingJobs)StoreWork(pair.Key,pair.Value);
            pendingJobs.Clear();
            if(owner.custom_data==null)owner.custom_data=new SaveCustomData();
            void Store(string key,string value){owner.custom_data.set(key,value);}
            Store(NextId,owner.id_unit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var pending=ResidentPreview.ClaimHistory(owner);
            if(pending!=null)
            {
                Action<string,object> put=pending.Put;
                past.Snapshot(put);
                spellings.Snapshot(put);
                countries.Snapshot(put);
                journal.Snapshot(put);
                return;
            }
            past.Save(Store);
            spellings.Save(Store);
            countries.Save(Store);
            journal.Save(Store);
        }

        internal static void Event(long id,LifeKind kind,long related=-1,int code=0,string text=null,int year=0)
        {
            if(id<0 || CK3NativeEngine.IsActive || Config.worldLoading || World.world?.map_stats==null)return;
            EnsureArchive();
            var e=new LifeEvent{Id=id,Related=related,Kind=kind,Year=year>0?year:Math.Max(1,Date.getCurrentYear()),Code=code,Text=text};
            journal.Add(in e);
        }

        static void StoreWork(long id,string job)
        {
            if(!string.IsNullOrEmpty(job) && journal.Work(id)!=job)Event(id,LifeKind.Trade,text:job);
        }

        internal static void BeforeRetire(Actor actor)
        {
            if(pendingJobs.TryGetValue(actor.id,out var job))pendingJobs.Remove(actor.id);
            StoreWork(actor.id,actor.citizen_job?.id??job);
        }

        internal static string LastWork(long id)
        {
            return pendingJobs.TryGetValue(id,out var job)?job:journal.Work(id);
        }

        static void Place(ref KinNote p,long town,long culture,long faith)
        {
            p.Town=town;p.Culture=culture;p.Faith=faith;
            var w=World.world;
            if(town>=0)p.CityName=w.cities?.get(town)?.name;
            if(faith>=0)p.FaithName=w.religions?.get(faith)?.name;
            if(culture<0)return;
            var c=w.cultures?.get(culture);
            if(c?.data==null)return;
            p.CultureName=c.name;
            c.data.get("ck3_eth_name",out string title,null);
            if(!string.IsNullOrWhiteSpace(title))p.Ethnicity=title;
        }

        static string House(long clan,long family)
        {
            if(clan>=0)return CK3DynastySystem.GetHouse(clan)?.Name??World.world.clans?.get(clan)?.name;
            return family<0?null:World.world.families?.get(family)?.name;
        }

        // A later marriage, conversion or promotion is a biographical fact
        // about the ancestor. It must not change an existing child's origins.
        // No eager migration of unknown pre-mod biographies on load.
        internal static bool ReadOrigin(long id,out LifeOrigin info)
        {
            EnsureArchive();
            return journal.TryOrigin(id,out info);
        }
        static void NoteFounder(long key,bool transmitted=true)
        {
            if(key<0 || journal.HasOrigin(key) || past.Contains(key) || Lookup(key,out var p)==Source.Unknown ||
                p.A>=0 || p.B>=0 || p.Id!=key || p.End>0)return;
            journal.CaptureFounder(in p,Math.Max(1,Date.getCurrentYear()),transmitted);
        }
        static void BeforeOriginChange(Actor actor,bool replacing)
        {
            var data=actor.data;
            if(data.generation!=1 || data.parent_id_1!=-1 || data.parent_id_2!=-1)return;
            bool transmitted=HasChildren(actor.id);
            // A first assignment is not a conversion. Preserve evidence before
            // a real change even for someone who has not had a child yet.
            if(transmitted || replacing)NoteFounder(actor.id,transmitted);
        }
        internal static void RecordBirth(ActorData data,long city,string cityName)
        {
            if(data==null || data.id<0 || Config.worldLoading || CK3NativeEngine.IsActive)return;
            EnsureArchive();
            if(journal.Birth(data.id)!=0)return;
            Event(data.id,LifeKind.Born,city,text:cityName);
            if(data.parent_id_1!=data.id)NoteFounder(data.parent_id_1);
            if(data.parent_id_2!=data.id && data.parent_id_2!=data.parent_id_1)NoteFounder(data.parent_id_2);
        }

        internal static int BirthYear(long id,double born,int aged)
        {
            // A native newborn starts with age_overgrowth=1. Never subtract
            // initial age, accelerated ageing or magic from a witnessed birth.
            int year=journal.Birth(id);
            if(year>0)return year;
            // Unlike currentYear - floor(age), this never oscillates around
            // birthdays. Negative creation timestamps are not evidence.
            return born<0 || double.IsNaN(born) || double.IsInfinity(born) ? 0 :
                Math.Max(1,Date.getYear(born)-Math.Max(0,aged));
        }

        static KinNote IdentityOf(in ResidentWorld.Compact d,bool loss)
        {
            var relatives=d.Kin;
            var before=CK3DynastySystem.GetMemberRecord(d.Id);
            long clan=before!=null && before.HouseId>0 ? before.HouseId : -1;
            long family=relatives?.OriginFamily??-1;
            int roles=(d.Extras?.ReadInt(Roles)??0)|(before?.RoleFlags??0);
            if(clan>=0)roles|=LineagePerson.Noble;
            var slice=loss?d.Label:default;
            string name=slice.Chars!=null?null:d.Name;
            var p=new KinNote{
                Id=d.Id,A=relatives?.first??-1,B=relatives?.second??-1,Mate=d.Lover,
                Clan=clan,Family=family,Household=relatives?.Family??-1,Generation=relatives?.Generation??1,
                Name=string.IsNullOrEmpty(name)?before?.Name:name,NameChars=slice.Chars,Start=slice.Offset,Length=slice.Length,
                Year=BirthYear(d.Id,d.Born,d.Years),Sex=(int)d.Sex,Role=roles,Face=d.Head,Skin=d.Skin,Shade=d.Shade,
                Occupation=1+(int)UnitProfession.Unit,HouseName=House(clan,family),Asset=d.Group.Asset
            };
            return p;
        }

        internal static KinNote From(in ResidentWorld.Compact d,long town,bool loss)
        {
            var p=IdentityOf(in d,loss);
            Place(ref p,town,d.Group.Culture,d.Group.Religion);
            return p;
        }

        // The roster has already validated this row. City capture is
        // authoritative even when a native record still has the old realm.
        internal static void RememberPacked(in ResidentWorld.Compact row,long city,long realm,
            AttackType cause,bool reuse,ref ResidentWorld.LossPlace place)
        {
            var p=IdentityOf(in row,true);
            var group=row.Group;
            p.RealmId=realm;
            if(reuse)
            {
                p.Town=city;p.Faith=group.Religion;p.Culture=group.Culture;
                p.CityName=place.CityName;p.FaithName=place.FaithName;
                p.CultureName=place.CultureName;p.Ethnicity=place.Ethnicity;
            }
            else
            {
                Place(ref p,city,group.Culture,group.Religion);
                place.City=city;place.Realm=realm;
                place.CityName=p.CityName;place.FaithName=p.FaithName;
                place.CultureName=p.CultureName;place.Ethnicity=p.Ethnicity;
            }
            var notes=row.Extras;
            var spelling=notes==null?default:ReadSpelling(p.Id,null,notes);
            place.Ready=false;
            if(!PublishLoss(ref p,cause))return;
            if(p.RealmId>0)
            {
                if(!reuse)
                {
                    var country=World.world.kingdoms?.get(p.RealmId);
                    place.Nation=country?.name;
                    place.Banner=Banner(p.RealmId,country);
                }
                countries.Note(p.Id,p.RealmId,place.Nation,false,0,place.Banner);
            }
            place.Ready=true;
            NotifyLoss(in p,in spelling);
        }

        internal static KinNote From(ActorData d,Actor actor)
        {
            var prev=CK3DynastySystem.GetMemberRecord(d.id);
            d.get(Roles,out int roles,0);
            long clan=actor==null?d.clan:actor.clan?.id??-1;
            long household=actor==null?d.family:actor.family?.id??-1;
            long family=d.ancestor_family>=0?d.ancestor_family:household;
            long culture=actor==null?d.culture:actor.culture?.id??-1;
            long faith=actor==null?d.religion:actor.religion?.id??-1;
            long city=actor==null?d.cityID:actor.city?.id??-1;
            if(prev!=null)
            {
                roles|=prev.RoleFlags;
                if(clan<0 && prev.HouseId>0)clan=prev.HouseId;
            }
            if(clan>=0)roles|=LineagePerson.Noble;
            if(actor!=null)
            {
                if(actor.isWarrior())roles|=CK3DynastySystem.RoleWarrior;
                if(actor.isKing())roles|=LineagePerson.King;
                if(actor.isCityLeader())roles|=LineagePerson.Lord;
                if(actor.clan!=null && actor.clan.getChief()==actor)roles|=LineagePerson.Chief;
            }
            var p=new KinNote{
                Id=d.id,A=d.parent_id_1,B=d.parent_id_2,
                Mate=actor==null?d.lover:actor.lover?.id??-1,
                Clan=clan,Family=family,Household=household,Generation=d.generation,Custom=d.custom_name,
                Name=string.IsNullOrEmpty(d.name)?prev?.Name:d.name,Year=BirthYear(d.id,d.created_time,d.age_overgrowth),
                Sex=(int)d.sex,Role=roles,Face=d.head,Skin=d.phenotype_index,Shade=d.phenotype_shade,
                Occupation=1+(int)(actor==null?d.profession:actor.getProfession()),Job=actor?.citizen_job?.id,
                Fame=d.renown,Kills=d.kills,HouseName=House(clan,family),Asset=d.asset_id
            };
            p.RealmId=actor==null?d.civ_kingdom_id:
                actor.kingdom?.asset?.civ==true?actor.kingdom.id:-1;
            Place(ref p,city,culture,faith);
            return p;
        }

        // Do not expand registered residents, mutate AW keys or write a
        // display name back to WorldBox. Read only for a card or a death.
        internal static KinSpelling ReadSpelling(long id,ActorData data,ResidentWorld.Notes notes)
        {
            var fields=data?.custom_data_string?.dict;
            if(fields==null && notes==null)return default;
            string Field(string key)
            {
                if(notes!=null)return notes.ReadLabel(key);
                return fields.TryGetValue(key,out var value)?value:null;
            }
            string given=Field("aw_given_name");
            if(!KinNames.Trusted(given))return default;
            string shi=Field("clan_name");
            if(!KinNames.Trusted(shi))return default;
            string xing=Field("chinese_family_name");
            if(!KinNames.Trusted(xing))xing=Field("family_name");
            if(!KinNames.Trusted(xing))return default;
            var spelling=new KinSpelling{Id=id,Given=given,Shi=shi,Xing=xing,Original=Field("aw_chinese_name")};
            if(data?.past_names!=null)
            {
                List<string> prior=null;
                foreach(var entry in data.past_names)
                {
                    string name=entry.name;
                    if(string.IsNullOrWhiteSpace(name))continue;
                    if(string.IsNullOrWhiteSpace(spelling.Original))spelling.Original=name;
                    if(name==data.name || name==spelling.Original)continue;
                    if(prior==null)prior=new List<string>();
                    if(!prior.Contains(name))prior.Add(name);
                }
                if(prior!=null)spelling.Previous=prior.ToArray();
            }
            return spelling;
        }

        internal static KinSpelling Spelling(long id,Source source)
        {
            if(source==Source.Archive)return spellings.Get(id);
            if(source==Source.Registry)return ResidentWorld.KinSpellingFor(id);
            if(source!=Source.Actor)return default;
            var data=World.world?.units?.get(id)?.data;
            return data?.id==id?ReadSpelling(id,data,null):default;
        }

        internal static void Remember(in KinNote note,AttackType cause,in KinSpelling spelling)
        {
            var record=note;
            if(!PublishLoss(ref record,cause))return;
            if(record.RealmId>0)
            {
                var realm=World.world.kingdoms?.get(record.RealmId);
                countries.Note(record.Id,record.RealmId,realm?.name,false,0,Banner(record.RealmId,realm));
            }
            NotifyLoss(in record,in spelling);
        }

        static bool PublishLoss(ref KinNote record,AttackType cause)
        {
            EnsureArchive();
            if(owner==null)return false;
            record.End=Math.Max(1,Date.getCurrentYear());
            record.Cause=1+(int)cause;
            if(pendingJobs.TryGetValue(record.Id,out var job))
            {
                pendingJobs.Remove(record.Id);
                if(record.Job==null)record.Job=job;
            }
            return past.Add(in record);
        }

        static void NotifyLoss(in KinNote record,in KinSpelling spelling)
        {
            if(spelling.Given!=null && spelling.Id==record.Id)spellings.Add(in spelling);
            Link(record.Id,record.A,record.B);
            if(record.Mate>=0 && record.Mate!=record.Id && !past.Contains(record.Mate))
                Event(record.Mate,LifeKind.Widowed,record.Id);
        }

        internal enum Source { Unknown, Actor, Registry, Archive, Dynasty }
        internal static Source Lookup(long id,out KinNote note)
        {
            note=default;
            if(id<0 || World.world?.units==null)return Source.Unknown;
            var a=World.world.units.get(id);
            if(a!=null && a.data!=null && a.id==id && a.isAlive() && !a.isRekt())
            {
                note=From(a.data,a);
                return Source.Actor;
            }
            if(ResidentWorld.KinLookup(id,out note))return Source.Registry;
            EnsureArchive();
            if(past.TryGet(id,out note))return Source.Archive;
            // A legacy record has at most one authenticated parent. Never
            // infer the second from the other parent's spouse or surname.
            var m=CK3DynastySystem.GetMemberRecord(id);
            if(m==null || m.ActorId!=id)return Source.Unknown;
            long clan=m.HouseId>0?m.HouseId:-1;
            note=new KinNote{
                Id=id,A=m.ParentActorId,B=-1,Mate=m.SpouseActorId,Clan=clan,Family=-1,Name=m.Name,
                Year=m.BirthYear,End=m.DeathYear,Sex=m.IsFemale?1:0,Role=m.RoleFlags|(clan>=0?LineagePerson.Noble:0),
                Face=m.HeadId,Skin=m.PhenotypeIdx,Shade=m.PhenotypeShade,Kills=m.Kills,
                HouseName=House(clan,-1),Asset=m.AssetId,Household=-1,Town=-1,Culture=-1,Faith=-1,Generation=m.Generation
            };
            return Source.Dynasty;
        }

        // KingdomBanner.setupBanner uses the current ruler's banner set,
        // two sprite layers and these two colors. Cache only immutable values.
        struct FlagStamp
        {
            internal string Group,Text;
            internal int Background,Icon,Palette,Year,Version,Graph;
            internal bool National;
            internal CK3NationalFlagSystem.ArchiveState State;
        }
        static readonly Dictionary<long,FlagStamp> banners=new Dictionary<long,FlagStamp>();
        static readonly HashSet<long> missingBanners=new HashSet<long>();
        static string NativeBanner(Kingdom realm,string group,int bg,int icon)
        {
            if(string.IsNullOrEmpty(group) || bg<0 || icon<0)return null;
            var set=AssetManager.kingdom_banners_library?.get(group);
            if(set?.backgrounds==null || set.icons==null ||
                set.backgrounds.Count==0 || set.icons.Count==0)return null;
            if(bg>=set.backgrounds.Count)bg=0;
            if(icon>=set.icons.Count)icon=0;
            var colors=realm.getColor();
            if(colors==null)return null;
            var value=ColorUtility.ToHtmlStringRGBA(colors.getColorMainSecond())+
                ColorUtility.ToHtmlStringRGBA(colors.getColorBanner())+
                set.backgrounds[bg]+"\n"+set.icons[icon];
            return KinBanner.Split(value,out _,out _,out _,out _) ? value : null;
        }

        static string Banner(long id,Kingdom realm)
        {
            if(id<=0)return null;
            bool known=banners.TryGetValue(id,out var stamp);
            if(realm?.data==null || realm.id!=id)return known?stamp.Text:null;
            var data=realm.data;
            int bg=data.banner_background_id,icon=data.banner_icon_id,palette=data.color_id;
            int year=Date.getCurrentYear(),version=CK3NationalFlagSystem.HistoryVersion;
            int graph=CK3TributarySystem.HierarchyVersion;
            bool use=CK3NationalFlagSystem.Enabled && TabletopConfig.Enabled;
            string group=null;
            try{group=realm.getActorAsset()?.banner_id;}
            catch(Exception){ /* The original species can be unavailable on an old save. */ }
            CK3NationalFlagSystem.ArchiveState state=null;
            if(use)
            {
                try{state=CK3NationalFlagSystem.ArchiveState.Current(realm,stamp.State);}
                catch(Exception){ /* The native layers can still be used. */ }
            }
            if(known && stamp.State==state && stamp.Group==group && stamp.Background==bg && stamp.Icon==icon &&
                stamp.Palette==palette && stamp.Year==year && stamp.Version==version &&
                stamp.Graph==graph && stamp.National==use)return stamp.Text;
            string value=null;
            try{value=NativeBanner(realm,group,bg,icon);}
            catch(Exception){ /* A missing banner library does not invalidate nationality. */ }
            if(use)
            {
                try{value=CK3NationalFlagSystem.ArchiveFlag(realm,value);}
                catch(Exception){ /* Preserve the two native layers if a modded design is unavailable. */ }
            }
            if(value!=null)banners[id]=new FlagStamp{Group=group,Background=bg,Icon=icon,Palette=palette,Text=value,
                Year=year,Version=version,Graph=graph,National=use,State=state};
            return value;
        }

        internal static string ReadBanner(in KinCountry country)
        {
            if(country.Realm<=0)return null;
            if(!string.IsNullOrEmpty(country.Banner))return country.Banner;
            var manager=World.world?.kingdoms;
            if(manager==null || Config.worldLoading)return null;
            long id=country.Realm;
            var active=manager.get(id);
            var value=Banner(id,active);
            if(value!=null || active!=null || Config.disable_db || !missingBanners.Add(id))return value;
            // Legacy name-only rows can use the game's own dead-kingdom
            // record. Only queried when drawing a visible page.
            try{return Banner(id,manager.db_get(id));}
            catch(Exception){return null;}
        }

        internal static KinCountry Nationality(in KinNote note,Source source)
        {
            var current=source==Source.Actor || source==Source.Registry;
            if(current && note.RealmId>0)
                return new KinCountry{Id=note.Id,Realm=note.RealmId,Name=World.world.kingdoms?.get(note.RealmId)?.name};
            EnsureArchive();
            var last=countries.Get(note.Id);
            if(last.Realm>0)
            {
                if(!last.Former && last.Year==0)last.Year=note.End;
                return last;
            }
            if(current)return default;
            // Some legacy rows were synthesized from a household founder.
            // Their assigned household realm is not personal evidence.
            var prior=CK3DynastySystem.GetMemberRecord(note.Id);
            if(prior==null || prior.ActorId!=note.Id || prior.RealmId<=0 ||
                (prior.HeadId<0 && (prior.RoleFlags&CK3DynastySystem.RoleFounder)!=0))return default;
            return new KinCountry{Id=note.Id,Realm=prior.RealmId,Name=prior.RealmName,Year=note.End};
        }

        internal static void LeftCountry(long id,long realm,string name,int year,Kingdom previous=null)
        {
            if(realm<=0 || Config.worldLoading || CK3NativeEngine.IsActive)return;
            EnsureArchive();
            if(owner!=null)countries.Note(id,realm,name,true,Math.Max(1,year),Banner(realm,previous??World.world.kingdoms?.get(realm)));
        }

        internal static IEnumerable<KinCountry> Departures(long id)
        {
            EnsureArchive();
            return countries.Departures(id);
        }

        // WorldBox makes survivors nomads before removing a kingdom. Keep
        // their last real affiliation separate from current citizenship.
        [HarmonyPatch(typeof(Actor),"setKingdom")]
        internal static class LeavingNation
        {
            static void Prefix(Actor __instance,Kingdom __0)
            {
                var old=__instance.kingdom;
                if(old==__0 || old?.asset?.civ!=true || old.id<=0 || !Participates(__instance))return;
                LeftCountry(__instance.id,old.id,old.name,Date.getCurrentYear(),old);
            }
        }

        static bool Participates(Actor actor)
        {
            return actor?.data!=null && actor.isAlive() && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                !ResidentWorld.MovingIdentity(actor.id) && !actor.isRekt() && actor.asset!=null &&
                !actor.asset.is_boat && (actor.isSapient() || actor.city!=null || actor.family!=null);
        }

        static void Office(Actor actor,int role)
        {
            actor.data.get(Roles,out int previous,0);
            if((previous&role)==0)actor.data.set(Roles,previous|role);
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.setProfession))]
        internal static class Appointment
        {
            static void Prefix(Actor __instance,UnitProfession pType)
            {
                var a=__instance;
                if(!Participates(a))return;
                var previous=a.getProfession();
                if(previous==pType)return;
                if(previous==UnitProfession.King || pType==UnitProfession.King)Office(a,LineagePerson.King);
                if(previous==UnitProfession.Leader || pType==UnitProfession.Leader)Office(a,LineagePerson.Lord);
                if(previous==UnitProfession.Warrior || pType==UnitProfession.Warrior)Office(a,CK3DynastySystem.RoleWarrior);
                if(previous==UnitProfession.Nothing && pType==UnitProfession.Unit)return;
                bool king=pType==UnitProfession.King;
                Event(a.id,LifeKind.Office,king?a.kingdom?.id??-1:a.city?.id??-1,(int)pType,king?a.kingdom?.name:a.city?.name);
            }
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.setClan))]
        internal static class Nobility
        {
            static void Prefix(Actor __instance,Clan pObject)
            {
                var a=__instance;
                if(a.clan==pObject || !Participates(a))return;
                BeforeOriginChange(a,a.clan!=null || a.family!=null || a.data.ancestor_family>=0);
                Office(a,LineagePerson.Noble);
                if(a.clan!=null)Event(a.id,LifeKind.LeftHouse,a.clan.id,text:a.clan.name);
                if(pObject!=null)Event(a.id,LifeKind.JoinedHouse,pObject.id,text:pObject.name);
            }
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.becomeLoversWith))]
        internal static class Marriage
        {
            static void Postfix(Actor __instance,Actor pTarget)
            {
                if(pTarget==null || pTarget==__instance || __instance.lover!=pTarget || pTarget.lover!=__instance ||
                   !Participates(__instance))return;
                Event(__instance.id,LifeKind.Married,pTarget.id);
                Event(pTarget.id,LifeKind.Married,__instance.id);
            }
        }

        // The native separation action calls setLover(null) once per partner.
        // Archive each person's side once. Handoffs clear references too.
        [HarmonyPatch(typeof(Actor),nameof(Actor.setLover))]
        internal static class Separation
        {
            static void Prefix(Actor __instance,Actor pActor)
            {
                if(pActor!=null || __instance.lover==null || !Participates(__instance))return;
                var former=__instance.lover;
                if(former!=__instance && Participates(former) && !past.Contains(former.id))
                    Event(__instance.id,LifeKind.Separated,former.id);
            }
        }

        // These assignments can happen during LOD retirement, admission and
        // pooled actor initialization. Only transitions of an existing person
        // are biography entries. The job is coalesced until a save or handoff.
        [HarmonyPatch(typeof(Actor),nameof(Actor.setCitizenJob))]
        internal static class Employment
        {
            static void Postfix(Actor __instance,CitizenJobAsset pJobAsset)
            {
                if(pJobAsset?.id!=null && Participates(__instance))pendingJobs[__instance.id]=pJobAsset.id;
            }
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.setCity))]
        internal static class Relocation
        {
            static void Prefix(Actor __instance,City pCity)
            {
                if(pCity==null || pCity==__instance.city || !Participates(__instance))return;
                if(__instance.city!=null || __instance.data.cityID>=0 && __instance.data.cityID!=pCity.id)
                    Event(__instance.id,LifeKind.Travel,pCity.id,text:pCity.name);
            }
        }
        [HarmonyPatch(typeof(Actor),nameof(Actor.setReligion))]
        internal static class Conversion
        {
            static void Prefix(Actor __instance,Religion pObject)
            {
                if(pObject==null || __instance.religion==null || pObject==__instance.religion || !Participates(__instance))return;
                Event(__instance.id,LifeKind.Faith,pObject.id,text:pObject.name);
            }
        }
        [HarmonyPatch(typeof(Actor),nameof(Actor.setCulture))]
        internal static class CultureChange
        {
            static void Prefix(Actor __instance,Culture pCulture)
            {
                if(pCulture==__instance.culture || !Participates(__instance))return;
                BeforeOriginChange(__instance,__instance.culture!=null);
                if(pCulture==null || __instance.culture==null)return;
                Event(__instance.id,LifeKind.Culture,pCulture.id,text:pCulture.name);
            }
        }
        [HarmonyPatch(typeof(Actor),nameof(Actor.setFamily))]
        internal static class FamilyChange
        {
            static void Prefix(Actor __instance,Family pObject)
            {
                if(pObject==__instance.family || !Participates(__instance))return;
                BeforeOriginChange(__instance,__instance.family!=null);
                if(__instance.family==null)return;
                // Do not let joining a spouse's household erase a birth family.
                var d=__instance.data;
                if(d.ancestor_family<0)d.ancestor_family=__instance.family.id;
                if(pObject!=null)Event(__instance.id,LifeKind.Family,pObject.id,text:pObject.name);
            }
        }
        [HarmonyPatch(typeof(Actor),"increaseKills")]
        internal static class Victories
        {
            static void Postfix(Actor __instance)
            {
                if(!Participates(__instance))return;
                Event(__instance.id,LifeKind.Victory,code:__instance.data.kills);
            }
        }
        [HarmonyPatch(typeof(NanoObject),nameof(NanoObject.setName))]
        internal static class Names
        {
            static void Prefix(NanoObject __instance,string pName)
            {
                if(!(__instance is Actor a) || a.data==null || string.IsNullOrEmpty(a.data.name) ||
                    a.data.name==pName || string.IsNullOrEmpty(pName) || !Participates(a))return;
                Event(a.id,LifeKind.Renamed,text:a.data.name);
            }
        }

        [HarmonyPatch(typeof(CK3InstitutionSystem),"PushHistoryEntry")]
        internal static class Title
        {
            static void Prefix(DeJureTitle title,int year,long realmId,string rulerName)
            {
                if(title==null || realmId<=0 || Config.worldLoading || CK3NativeEngine.IsActive)return;
                var king=World.world?.kingdoms?.get(realmId)?.king;
                if(!Participates(king) || king.data.name!=rulerName || string.IsNullOrEmpty(rulerName))return;
                if(title.History.Count>0)
                {
                    var prior=title.History[title.History.Count-1];
                    if(prior.RealmId==realmId && prior.RulerName==rulerName && prior.Year==year)return;
                }
                Office(king,LineagePerson.King);
                Event(king.id,LifeKind.Title,realmId,text:title.Name,year:year);
            }
        }

        [HarmonyPatch]
        internal static class Birth
        {
            static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Actor),nameof(Actor.setParent1));
                yield return AccessTools.Method(typeof(Actor),nameof(Actor.setParent2));
            }
            static void Postfix(Actor __instance)
            {
                var a=__instance.data;
                if(a!=null)Link(a.id,a.parent_id_1,a.parent_id_2);
            }
        }

        [HarmonyPatch(typeof(Actor),"die",new Type[]{typeof(bool),typeof(AttackType),typeof(bool),typeof(bool)})]
        internal static class Death
        {
            [HarmonyPriority(Priority.First)]
            static void Prefix(Actor __instance,AttackType pType)
            {
                var a=__instance;
                // pCountDeath only controls the native statistics. Eaten and
                // silently erased residents can still be alive on entry here.
                if(!Participates(a))return;
                var record=From(a.data,a);
                Remember(in record,pType,ReadSpelling(record.Id,a.data,null));
            }
        }

        // map.meta is the slot browser preview. Reading the saved world uses
        // SavedMap.mapStats. Serialize the preview with shallow copies only,
        // so it cannot duplicate the whole population archive into every
        // menu scan or mutate a frozen world being written in the background.
        [HarmonyPatch(typeof(MapMetaData),nameof(MapMetaData.toJson))]
        internal static class SlimPreview
        {
            // Restrict extra filtering to the one metadata object staged
            // for an automatic snapshot. Nested saves, exports, slot edits
            // and calls to native replacement writers keep existing behavior.
            [ThreadStatic] static MapMetaData staged;
            internal static string SerializeSnapshot(MapMetaData data)
            {
                var prior=staged;
                staged=data;
                try { return data.toJson(); }
                finally { staged=prior; }
            }

            static readonly System.Reflection.MethodInfo Clone=AccessTools.Method(typeof(object),"MemberwiseClone");
            struct Original
            {
                internal MapStats Stats;
                internal CustomDataContainer<string> Strings;
            }
            static void Prefix(MapMetaData __instance,out Original __state)
            {
                __state=default;
                var stats=__instance.mapStats;
                var data=stats?.custom_data;
                var strings=data?.custom_data_string?.dict;
                bool snapshot=ReferenceEquals(staged,__instance);
                if(Clone==null || strings==null || (!snapshot && !strings.ContainsKey("ck3_lives_2") &&
                    !strings.ContainsKey("ck3_events_2") && !strings.ContainsKey("ck3_pedigree_1") &&
                    !strings.ContainsKey("ck3_countries_1") && !strings.ContainsKey("ck3_spelling_1")))return;
                var preview=(MapStats)Clone.Invoke(stats,null);
                var copy=(SaveCustomData)Clone.Invoke(data,null);
                var small=new CustomDataContainer<string>();
                __state=new Original{Stats=stats,Strings=small};
                LifePreview.Copy(strings,small.dict,snapshot);
                copy.custom_data_string=small;
                preview.custom_data=copy;
                __instance.mapStats=preview;
            }
            static void Finalizer(MapMetaData __instance,Original __state)
            {
                if(__state.Stats==null)return;
                __instance.mapStats=__state.Stats;
                __state.Strings.Dispose();
            }
        }

        [HarmonyPatch(typeof(SaveManager),nameof(SaveManager.currentWorldToSavedMap))]
        internal static class Saving { static void Prefix(){Save();} }

        [HarmonyPatch(typeof(MapBox),nameof(MapBox.finishingUpLoading))]
        internal static class Opening { static void Postfix(){Ready();} }

        [HarmonyPatch(typeof(MapBox),nameof(MapBox.clearWorld))]
        internal static class Closed { static void Postfix(){Clear();} }
    }
}
