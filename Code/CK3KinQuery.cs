using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    // This cache belongs to one open page. A selection never expands the
    // entire population index. Related people are revalidated when queried.
    internal sealed class CK3KinQuery
    {
        internal sealed class Card
        {
            internal KinNote Person;
            internal CK3KinRegister.Source Source;
            internal bool Living { get { return Source==CK3KinRegister.Source.Actor || Source==CK3KinRegister.Source.Registry; } }
            KinSpelling spelling;
            string display;
            void ReadName()
            {
                if(display!=null)return;
                spelling=CK3KinRegister.Spelling(Person.Id,Source);
                display=KinNames.TreeName(Person.Name,Person.Custom,spelling.Given,spelling.Xing,spelling.Shi);
                if(string.IsNullOrWhiteSpace(display))display=L("未具名","Unnamed")+" #"+Person.Id;
            }
            internal KinSpelling Spelling {get{ReadName();return spelling;}}
            internal string Name {get{ReadName();return display;}}
            KinCountry? nationality;
            internal KinCountry CountryRecord
            {
                get
                {
                    if(!nationality.HasValue)nationality=CK3KinRegister.Nationality(in Person,Source);
                    return nationality.Value;
                }
            }
            internal string Country
            {
                get
                {
                    var origin=CountryRecord;
                    if(origin.Realm<=0 && Living && Person.RealmId<0)return L("无国籍","Stateless");
                    return CountryText(origin);
                }
            }
            internal static string CountryText(KinCountry origin)
            {
                var realms=World.world?.kingdoms;
                var active=origin.Realm>0?realms?.get(origin.Realm):null;
                bool extinct=origin.Realm>0 && realms!=null && !Config.worldLoading &&
                    (active==null || active.isRekt());
                if(string.IsNullOrWhiteSpace(origin.Name))origin.Name=active?.name;
                return origin.Label(extinct,CK3InstitutionSystem.UseHanzi);
            }
            internal string Group
            {
                get
                {
                    if(Person.Clan>=0)return "C"+Person.Clan;
                    if(Person.Family>=0)return "F"+Person.Family;
                    return null;
                }
            }
            internal string House
            {
                get
                {
                    if(!string.IsNullOrWhiteSpace(Person.HouseName))return Person.HouseName;
                    if(Person.Clan>=0)return L("氏族","Clan")+" #"+Person.Clan;
                    if(Person.Family>=0)return L("家庭","Family")+" #"+Person.Family;
                    return L("未记载","Unrecorded");
                }
            }
            internal string Role
            {
                get
                {
                    int role=Person.Role;
                    if((role&LineagePerson.King)!=0)return L("统治者","Ruler");
                    if((role&LineagePerson.Lord)!=0)return L("领主","Lord");
                    if((role&LineagePerson.Chief)!=0)return L("族长","House head");
                    if((role&LineagePerson.Noble)!=0)return L("贵族","Noble");
                    if((role&CK3DynastySystem.RoleWarrior)!=0)return L("军人","Soldier");
                    return L("平民","Commoner");
                }
            }
            internal string Status
            {
                get
                {
                    if(Living)return L("在世","Living");
                    if(Source==CK3KinRegister.Source.Dynasty && Person.End<=0)return L("旧谱","Old roll");
                    return L("已故","Deceased");
                }
            }
            string recordedHouse;
            internal string SourceHouse {get{return recordedHouse??House;}}
            internal LineagePerson Origin()
            {
                // Dynasty-only generations count membership in a house and
                // cannot establish the first biological generation on their own.
                int generation=Source==CK3KinRegister.Source.Dynasty?0:Person.Generation;
                if(generation==1 && Person.A==-1 && Person.B==-1 && CK3KinRegister.ReadOrigin(Person.Id,out var root))
                {
                    root.Complete(in Person);
                    recordedHouse=!string.IsNullOrWhiteSpace(root.HouseName)?root.HouseName:
                        root.Id<0?L("未记载","Unrecorded"):(root.Clan?L("氏族","Clan"):L("家庭","Family"))+" #"+root.Id;
                    return new LineagePerson(Person.Id,Person.A,Person.B,root.Ethnicity,root.Group,Person.Fame,Person.Role,Person.Kills,generation);
                }
                return new LineagePerson(Person.Id,Person.A,Person.B,Person.Ethnicity,Group,Person.Fame,Person.Role,Person.Kills,generation);
            }
            Sprite cached;
            bool drawn;
            internal Sprite Portrait()
            {
                if(drawn)return cached;
                drawn=true;
                var p=Person;
                var record=new DynastyMemberRecord{
                    ActorId=p.Id,HouseId=p.Clan,Name=Name,IsDead=!Living,IsFemale=p.Sex==1,
                    RoleFlags=p.Role,AssetId=p.Asset,HeadId=p.Face,PhenotypeIdx=p.Skin,PhenotypeShade=p.Shade
                };
                if(Source==CK3KinRegister.Source.Registry)
                    cached=CK3PixelPortraitHelper.BuildSyntheticRecordSprite(record);
                else
                    cached=CK3PixelPortraitHelper.GetActorPortraitSprite(
                        Source==CK3KinRegister.Source.Actor?World.world.units.get(p.Id):null,record,out _);
                return cached;
            }
        }

        internal readonly CK3Pedigree Tree;
        internal readonly long Root;
        readonly Dictionary<long,Card> records=new Dictionary<long,Card>();
        internal readonly List<long> Children=new List<long>();
        const int ChildPageSize=12;
        internal int ChildPage {get;private set;}
        internal int ChildPages {get;private set;}
        internal long Mate=-1;
        internal int Count {get{return records.Count;}}
        static string L(string zh,string en){return CK3InstitutionSystem.L(zh,en);}

        internal CK3KinQuery(long subject)
        {
            Root=subject;
            Tree=CK3Pedigree.Read(subject,id=>Get(id)?.Origin());
            var root=Get(subject);
            if(root==null)return;
            long mate=root.Person.Mate;
            if(mate>=0 && mate!=subject && !Tree.People.ContainsKey(mate) && Get(mate)!=null)Mate=mate;
            ChildPages=Math.Max(1,(CK3KinRegister.Children(subject).Count+ChildPageSize-1)/ChildPageSize);
            ReadChildren(0);
        }

        internal void ReadChildren(int page)
        {
            relations=null;
            ChildPage=(page+ChildPages)%ChildPages;
            long subject=Root;
            var links=CK3KinRegister.Children(subject);
            int start=ChildPage*ChildPageSize;
            Children.Clear();
            for(int i=start;i<links.Count && i<start+ChildPageSize;i++)
            {
                long id=links[i];
                if(id==subject || id==Mate || Tree.People.ContainsKey(id))continue;
                var child=Get(id);
                if(child!=null && (child.Person.A==subject || child.Person.B==subject))Children.Add(id);
            }
        }

        internal Card Get(long id)
        {
            if(id<0)return null;
            if(!records.TryGetValue(id,out var card))
            {
                var source=CK3KinRegister.Lookup(id,out var note);
                card=source==CK3KinRegister.Source.Unknown?null:new Card{Person=note,Source=source};
                records.Add(id,card);
            }
            return card;
        }

        KinRelations relations;
        internal long Reference {get;private set;}
        internal void Select(long id)
        {
            if(relations==null)
            {
                relations=new KinRelations();
                foreach(long key in Tree.People.Keys)
                {
                    var note=Get(key).Person;
                    relations.Add(key,Tree.Parent(key,false),Tree.Parent(key,true),note.Mate,note.Sex);
                }
                void Attach(long key)
                {
                    var card=Get(key);
                    if(card==null)return;
                    var p=card.Person;
                    relations.Add(key,p.A,p.B,p.Mate,p.Sex);
                }
                Attach(Mate);
                foreach(long child in Children)Attach(child);
            }
            relations.Select(id);
            Reference=id;
        }
        internal string Relationship(long id)
        {
            if(relations==null)Select(Root);
            return relations.Caption(id,CK3InstitutionSystem.UseHanzi);
        }
    }
}
