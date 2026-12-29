using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Page=CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    internal sealed partial class CK3KinPanel
    {
        internal bool LifeOpen {get;private set;}
        internal long LifeId {get;private set;}
        static string Unknown {get{return L("未记载","Unknown");}}
        static string LineText(long id)
        {
            return CK3KinRegister.Surname(id,out var line) && KinNames.Trusted(line.Text) ? line.Text:Unknown;
        }
        static string Value(string value,long id=-1)
        {
            if(!string.IsNullOrWhiteSpace(value))return value;
            return id<0?Unknown:"#"+id;
        }
        static string YearLabel(int year){return year>0?year+L(" 年",""):Unknown;}
        static string WorkName(string code)
        {
            if(string.IsNullOrEmpty(code))return null;
            switch(code)
            {
                case "builder":return L("建筑工","Builder");
                case "gatherer_bushes":return L("采集者","Gatherer");
                case "gatherer_herbs":return L("采药人","Herbalist");
                case "gatherer_honey":return L("采蜜人","Honey gatherer");
                case "farmer":return L("农民","Farmer");
                case "hunter":return L("猎人","Hunter");
                case "woodcutter":return L("伐木工","Woodcutter");
                case "miner":case "miner_deposit":return L("矿工","Miner");
                case "road_builder":return L("筑路工","Road builder");
                case "cleaner":case "manure_cleaner":return L("清洁工","Cleaner");
                case "attacker":return L("战斗员","Fighter");
                default:return code;
            }
        }
        static string Occupation(int code)
        {
            switch((UnitProfession)code)
            {
                case UnitProfession.King:return L("统治者","Ruler");
                case UnitProfession.Leader:return L("领主","Lord");
                case UnitProfession.Warrior:return L("军人","Soldier");
                case UnitProfession.Unit:return L("居民","Resident");
                case UnitProfession.Nothing:return L("无职务","No office");
                default:return Unknown;
            }
        }
        static string Cause(int code)
        {
            switch((AttackType)(code-1))
            {
                case AttackType.Acid:return L("酸蚀","Acid");
                case AttackType.Fire:return L("火灾","Fire");
                case AttackType.Plague:return L("瘟疫","Plague");
                case AttackType.Infection:return L("感染","Infection");
                case AttackType.Tumor:return L("肿瘤","Tumor");
                case AttackType.Divine:return L("神力","Divine power");
                case AttackType.AshFever:return L("灰烬热","Ash fever");
                case AttackType.Metamorphosis:return L("形态转变","Metamorphosis");
                case AttackType.Starvation:return L("饥饿","Starvation");
                case AttackType.Eaten:return L("被吞食","Eaten");
                case AttackType.Age:return L("寿终","Old age");
                case AttackType.Weapon:return L("兵刃","Weapon");
                case AttackType.Poison:return L("中毒","Poison");
                case AttackType.Gravity:return L("坠落","Fall");
                case AttackType.Drowning:return L("溺亡","Drowning");
                case AttackType.Water:return L("水害","Water");
                case AttackType.Explosion:return L("爆炸","Explosion");
                case AttackType.Smile:return L("微笑","Smile");
                case AttackType.Other:return L("其他","Other");
                default:return Unknown;
            }
        }

        struct LifeRow
        {
            internal int Year;
            internal string Action,Details;
            internal KinCountry Country;
            internal long Person;
        }

        static string Caption(long id)
        {
            if(id<0)return Unknown;
            var source=CK3KinRegister.Lookup(id,out var p);
            if(source==CK3KinRegister.Source.Unknown || string.IsNullOrWhiteSpace(p.Name))return "#"+id;
            var card=new CK3KinQuery.Card{Person=p,Source=source};
            return card.Name+"  #"+id;
        }

        static LifeRow Describe(LifeEvent e)
        {
            string what=string.Empty,value=Value(e.Text,e.Related);
            long target=-1;
            switch(e.Kind)
            {
                case LifeKind.Line:
                    what=L("姓氏","Surname");
                    string source=e.Related>=0?L("承自 ","From ")+Caption(e.Related):
                        e.Related==KinNames.Legacy?L("旧谱核对，始祖与地名相符","Founder and city verified"):
                        e.Related==KinNames.House?L("氏族传承","House"):
                        e.Related==KinNames.FirstRecorded?L("本支首记，父母姓氏不详","First recorded, parents unknown"):L("初次命名","Initial naming");
                    value=e.Text+"    ·    "+source;target=e.Related;
                    break;
                case LifeKind.Origins:
                    var origin=LifeOrigin.Decode(in e);
                    what=L("传承来源","Lineage");
                    value=Value(origin.Ethnicity)+"    /    "+Value(origin.HouseName,origin.Id);
                    break;
                case LifeKind.Married:what=L("结为伴侣","Marriage");target=e.Related;value=Caption(target);break;
                case LifeKind.Widowed:what=L("丧偶","Widowed");target=e.Related;value=Caption(target);break;
                case LifeKind.Separated:what=L("分离","Separated");target=e.Related;value=Caption(target);break;
                case LifeKind.Office:
                    what=L("职务变更","Office");value=Occupation(e.Code)+(e.Related>=0?"    ·    "+value:"");break;
                case LifeKind.JoinedHouse:what=L("加入氏族","Joined house");break;
                case LifeKind.LeftHouse:what=L("离开氏族","Left house");break;
                case LifeKind.Travel:what=L("迁居","Moved");break;
                case LifeKind.Victory:what=L("战功","Victory");value=L("累计击败 ","Defeated ")+e.Code+L(" 人","");break;
                case LifeKind.Title:what=L("取得头衔","Title");break;
                case LifeKind.Renamed:what=L("曾用名","Earlier name");break;
                case LifeKind.Family:what=L("变更家庭","Household");break;
                case LifeKind.Faith:what=L("改信","Converted");break;
                case LifeKind.Culture:what=L("文化变更","Culture");break;
                case LifeKind.Trade:what=L("职业","Work");value=WorkName(e.Text);break;
                default:what=L("记事","Record");break;
            }
            return new LifeRow{Year=e.Year,Action=what,Details=value,Person=target};
        }

        void LifeHeader(string title,string subtitle)
        {
            LifeOpen=true;Origins=false;
            Remove(body);
            body=Area(book,"LifeBook",0,0,W,H);
            var seal=Area(body,"Seal",38,32,59,59);
            Paint(seal,Color.white,false,Page.SpriteBookSeal,Image.Type.Sliced);
            Label(seal,L("志","L"),0,0,59,59,33,Milk,TextAnchor.MiddleCenter,true);
            Label(body,title,113,24,418,44,30,Ink,TextAnchor.MiddleLeft,true);
            Label(body,subtitle,114,66,458,30,17,Dim);
            var field=Box(body,"LookupField",563,40,180,45,Page.ColBookPaperWarm,true);
            Frame(field,0,0,180,45);
            var label=Label(field,"",12,5,156,35,18,Ink);
            var cue=Label(field,L("输入人物编号","Unit ID"),12,5,156,35,17,Dim);
            var input=field.gameObject.AddComponent<InputField>();
            input.textComponent=label;
            input.placeholder=cue;
            input.contentType=InputField.ContentType.IntegerNumber;
            input.characterLimit=19;
            input.targetGraphic=field.GetComponent<Image>();
            void Search()
            {
                if(!long.TryParse(input.text,out long id) || id<0 ||
                    CK3KinRegister.Lookup(id,out _)==CK3KinRegister.Source.Unknown)
                {
                    input.text="";
                    cue.text=L("未找到此编号","ID not found");cue.color=Red;return;
                }
                ShowLife(id,0);
            }
            ButtonAt(body,"LookupLife",L("查阅","Find"),751,40,91,45,Search,2,18);
            ButtonAt(body,"BrowseLives",L("已故名册","Deceased"),856,40,130,45,()=>BrowseLives(0,CK3KinRegister.Count),0,18);
            ButtonAt(body,"LifeBack",L("族谱","Tree"),999,40,89,47,ReturnToTree,2,18);
            BookControls();
            Box(body,"HeaderRule",37,107,W-74,2,Bronze);
            Box(body,"FooterRule",37,H-60,W-74,1,Bronze);
            Label(body,L("按游戏内记录整理。未记载的旧档资料保留未知。姓氏、家族、现居家庭分别记录。",
                "Game records only. Missing history stays unknown. Surnames and households are recorded separately."),
                43,H-55,1120,35,16,Dim);
        }

        void BrowseLives(int page,int count)
        {
            const int rows=18;
            int pages=Math.Max(1,(count+rows-1)/rows);
            page=(page+pages)%pages;
            if(!LifeOpen || !browsing)Remember();
            browsing=true;
            archiveEntries=count;
            recordPage=page;
            LifeHeader(L("已故名册","Book of the deceased"),L("收录 ","Recorded ")+count+L(" 人  ·  按入册先后倒序排列","  ·  Most recent first"));
            for(int i=0;i<rows;i++)
            {
                int ordinal=count-1-page*rows-i;
                if(!CK3KinRegister.DeceasedAt(ordinal,out var p))break;
                float x=43+626*(i/9),y=133+58*(i%9);
                var line=Box(body,"Stored_"+p.Id,x,y,603,53,i%2==0?Page.ColBookPaperWarm:Milk,true);
                var card=new CK3KinQuery.Card{Person=p,Source=CK3KinRegister.Source.Archive};
                SexIcon(line,card,15,14,24,false);
                Label(line,card.Name,54,4,201,45,19,Ink,TextAnchor.MiddleLeft,true);
                Label(line,"#"+p.Id,260,4,108,45,16,Dim);
                Label(line,YearLabel(p.End),379,4,96,45,17,Dim);
                Label(line,Cause(p.Cause),478,4,107,45,17,Red,TextAnchor.MiddleRight);
                Tap(line,()=>ShowLife(p.Id,0));
            }
            if(count==0)Label(body,L("本世界还没有已故记录","No deceased records in this world"),120,360,1080,45,22,Dim,TextAnchor.MiddleCenter);
            ButtonAt(body,"EarlierLives","<",535,667,50,42,pages>1?(UnityAction)(()=>BrowseLives(page-1,count)):null);
            Label(body,(page+1)+" / "+pages,589,665,142,46,18,Ink,TextAnchor.MiddleCenter,true);
            ButtonAt(body,"LaterLives",">",735,667,50,42,pages>1?(UnityAction)(()=>BrowseLives(page+1,count)):null);
        }

        void ShowLife(long id,int page)
        {
            var kind=CK3KinRegister.Lookup(id,out var a);
            if(kind==CK3KinRegister.Source.Unknown)return;
            if(!LifeOpen || browsing || LifeId!=id)Remember();
            browsing=false;
            recordPage=page;
            LifeId=id;
            var card=new CK3KinQuery.Card{Person=a,Source=kind};
            LifeHeader(L("生平档案","Life record"),card.Name+"    /    #"+id);
            var profile=Box(body,"Identity",40,126,414,594,Page.ColBookPaperWarm);
            Grain(profile,.48f,true);
            Frame(profile,0,0,414,594);
            Picture(profile,card,24,25,86,102);
            SexIcon(profile,card,89,107,26,true);
            Label(profile,card.Name,132,20,259,55,25,Ink,TextAnchor.MiddleLeft,true).name="LifeName";
            Label(profile,card.Status+"   ·   "+card.Role,133,77,246,28,18,card.Living?Green:Red,TextAnchor.MiddleLeft,true);
            Label(profile,YearLabel(a.Year)+(a.End>0?"  –  "+YearLabel(a.End):"")+
                (a.Custom?L("  ·  自定义名","  ·  Custom"):""),133,105,246,28,16,Dim);
            Box(profile,"Rule",24,145,366,1,Bronze);
            var spelling=card.Spelling;
            bool imported=spelling.Given!=null;
            void Fact(int i,string key,string value)
            {
                int y=imported?152+29*i:153+32*i;
                Label(profile,key,24,y,115,29,17,Dim);
                Label(profile,value,139,y,250,29,18,Ink,TextAnchor.MiddleRight,true).name="LifeField"+i;
            }
            if(imported)
            {
                Fact(0,L("姓 / 氏","Xing / Shi"),spelling.Xing+"  /  "+spelling.Shi);
                Label(profile,L("原名 / 存档名","First / saved"),24,505,115,31,17,Dim);
                Label(profile,Value(spelling.Original)+"  /  "+Value(a.Name),139,505,250,31,18,Ink,TextAnchor.MiddleRight,true).name="LifeOriginal";
            }
            else Fact(0,L("传承姓氏","Surname"),LineText(id));
            Fact(1,L("家族","House"),card.House);
            Fact(2,L("世代","Generation"),a.Generation>0?L("第 ","")+a.Generation+L(" 代",""):Unknown);
            Fact(3,L("本家 / 现家","Origin / home"),Value(null,a.Family)+"    /    "+Value(null,a.Household));
            Fact(4,L("民族","Ethnicity"),Value(a.Ethnicity));
            Fact(5,L("文化","Culture"),Value(a.CultureName,a.Culture));
            Fact(6,L("信仰","Faith"),Value(a.FaithName,a.Faith));
            Fact(7,L("所在城镇","Town"),Value(a.CityName,a.Town));
            string job=WorkName(a.Job??CK3KinRegister.LastWork(id));
            string main=Occupation(a.Occupation-1);
            Fact(8,L("职务 / 末次职业","Office / last job"),main+(job!=null?"  ·  "+job:""));
            Fact(9,L("名望 / 战绩","Fame / kills"),a.Fame+"    /    "+a.Kills);
            Fact(10,card.Living?L("在册状态","Source"):L("死因","Cause"),
                !card.Living?Cause(a.Cause):kind==CK3KinRegister.Source.Registry?L("居民名册","Roster"):L("在场人物","Active"));
            int countryY=imported?152+29*11:153+32*11;
            Label(profile,L("国籍","Nationality"),24,countryY,115,29,17,Dim);
            FlagName(profile,card.CountryRecord,card.Country,139,countryY,250,29,18,Ink,TextAnchor.MiddleRight,true).name="LifeField11";
            ButtonAt(profile,"FamilyOfLife",L("以此人为入口查族谱","Open this family tree"),23,545,367,38,()=>{
                Load(id);
            },2,17);

            const int perPage=8;
            var children=CK3KinRegister.Children(id);
            var family=Box(body,"Relations",476,126,802,126,Page.ColBookPaperWarm);
            Grain(family,.43f);
            Frame(family,0,0,802,126);
            void Relative(int column,string title,long key)
            {
                float x=18+column*196;
                Label(family,title,x,12,180,32,17,Dim,TextAnchor.MiddleCenter);
                bool has=key>=0 && key!=id && CK3KinRegister.Lookup(key,out _)!=CK3KinRegister.Source.Unknown;
                ButtonAt(family,"Relative"+column,Caption(key),x,50,180,52,has?(UnityAction)(()=>ShowLife(key,0)):null,0,16);
            }
            string Parent(long key)
            {
                if(key<0 || CK3KinRegister.Lookup(key,out var p)==CK3KinRegister.Source.Unknown)return L("双亲","Parent");
                return p.Sex==0?L("父亲","Father"):p.Sex==1?L("母亲","Mother"):L("双亲","Parent");
            }
            Relative(0,Parent(a.A),a.A);
            Relative(1,Parent(a.B),a.B);
            Relative(2,L("配偶","Spouse"),a.Mate);
            Label(family,L("子女","Children"),606,12,178,32,17,Dim,TextAnchor.MiddleCenter);
            ButtonAt(family,"LifeChildren",children.Count+L(" 人  ·  查看","   ·   View"),606,50,178,52,
                children.Count>0?(UnityAction)(()=>Load(id)):null,0,16);

            var events=Area(body,"Chronicle",476,267,802,453);
            Label(events,L("生平纪事","Life events"),12,0,325,45,23,Ink,TextAnchor.MiddleLeft,true);
            Label(events,L("新近在前  ·  点人物追溯","Newest first  ·  Select a relative"),375,3,411,40,16,Dim,TextAnchor.MiddleRight);
            Box(events,"Rule",8,49,786,1,Bronze);
            int total=0;
            void Draw(LifeRow row)
            {
                int i=total++-perPage*page;
                if(i<0 || i>=perPage)return;
                var r=Box(events,"Event"+i,8,58+i*42,786,40,i%2==0?Page.ColBookPaperWarm:Milk);
                Label(r,YearLabel(row.Year),13,0,104,40,17,Dim);
                Label(r,row.Action,128,0,142,40,18,Red,TextAnchor.MiddleLeft,true);
                bool jump=row.Person>=0 && row.Person!=id &&
                    CK3KinRegister.Lookup(row.Person,out _)!=CK3KinRegister.Source.Unknown;
                if(row.Country.Realm>0)
                    FlagName(r,row.Country,row.Details,275,0,493,40,17,Ink,TextAnchor.MiddleLeft).name="EarlierCountry";
                else Label(r,row.Details,275,0,493,40,17,jump?Green:Ink,TextAnchor.MiddleLeft,jump);
                if(jump)Tap(r,()=>ShowLife(row.Person,0));
            }
            if(a.End>0)Draw(new LifeRow{Year=a.End,Action=L("去世","Died"),Details=Cause(a.Cause),Person=-1});
            string birthplace=null;
            using(var countries=CK3KinRegister.Departures(id).GetEnumerator())
            {
                bool more=countries.MoveNext();
                void DepartedSince(int year)
                {
                    while(more && countries.Current.Year>=year)
                    {
                        var c=countries.Current;
                        c.Former=false;
                        Draw(new LifeRow{Year=c.Year,Action=L("离开原属国","Left country"),
                            Details=CK3KinQuery.Card.CountryText(c),Country=c,Person=-1});
                        more=countries.MoveNext();
                    }
                }
                foreach(var e in CK3KinRegister.History(id))
                {
                    DepartedSince(e.Year);
                    if(e.Kind==LifeKind.Born)
                    {
                        if(!string.IsNullOrEmpty(e.Text) || e.Related>=0)birthplace=Value(e.Text,e.Related);
                        continue;
                    }
                    if(total>=perPage*page && total<perPage*(page+1))Draw(Describe(e));
                    else total++;
                }
                DepartedSince(0);
            }
            if(spelling.Previous!=null)
                for(int n=spelling.Previous.Length-1;n>=0;n--)
                    Draw(new LifeRow{Action=L("曾用名","Earlier name"),Details=spelling.Previous[n],Person=-1});
            if(a.Year>0)Draw(new LifeRow{Year=a.Year,Action=L("出生","Born"),Details=(birthplace!=null?birthplace+"   ·   ":"")+Caption(a.A)+"    /    "+Caption(a.B),Person=-1});
            if(total==0)Label(events,L("没有可核对的生平记录","No surviving life events"),10,125,782,42,18,Dim,TextAnchor.MiddleCenter);
            int pages=Math.Max(1,(total+perPage-1)/perPage);
            ButtonAt(events,"LifePrev","<",276,404,50,40,page>0?(UnityAction)(()=>ShowLife(id,page-1)):null);
            Label(events,(page+1)+" / "+pages,330,404,142,40,18,Ink,TextAnchor.MiddleCenter,true);
            ButtonAt(events,"LifeNext",">",476,404,50,40,page+1<pages?(UnityAction)(()=>ShowLife(id,page+1)):null);
        }
    }
}
