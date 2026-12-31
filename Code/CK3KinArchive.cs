using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CK3TabletopMod
{
    // Native and legacy saves can omit dead people but still name their
    // numeric IDs in relationships. Only look at unit fields, never a
    // family, realm, location, job, culture or synthetic surname source.
    internal static class KinPersonIds
    {
        internal static long Include(long high,long person)
        {
            return person>high && person<long.MaxValue-1 ? person : high;
        }
        internal static long Relatives(long high,long a,long b,long mate)
        {
            return Include(Include(Include(high,a),b),mate);
        }
    }

    internal static class LifePreview
    {
        static bool Page(string key,string prefix)
        {
            if(!key.StartsWith(prefix,StringComparison.Ordinal))return false;
            int n=prefix.Length;
            if(key.Length==n)return true;
            if(key.Length<=n+1 || key[n]!='_')return false;
            for(int i=n+1;i<key.Length;i++)if(key[i]<'0' || key[i]>'9')return false;
            return true;
        }
        // The six values below are full world histories. Native autosave
        // rotation reads the menu twice, but loads the world from SavedMap.
        // Match only our exact keys. Keep other mods, counters and versions.
        static bool WorldOnly(string key)
        {
            switch(key)
            {
                case "ck3_dynasty_v1":
                case "ck3_replay_rle":
                case "ck3_dejure_titles":
                case "ck3_dejure_zones":
                case "ck3_chronicle_v2":
                case "ck3_wanguo_meta_v1":
                    return true;
                default:
                    return false;
            }
        }

        internal static void Copy(Dictionary<string,string> source, Dictionary<string,string> menu, bool snapshot)
        {
            foreach(var pair in source)
            {
                if(IsPage(pair.Key) || (snapshot && WorldOnly(pair.Key))) continue;
                menu[pair.Key]=pair.Value;
            }
        }

        internal static bool IsPage(string key)
        {
            return Page(key,"ck3_countries_1") || Page(key,"ck3_spelling_1") || Page(key,"ck3_lives_2") || Page(key,"ck3_events_2") || Page(key,"ck3_pedigree_1");
        }
    }

    // Imported personal names can distinguish ancestral surname (xing)
    // from house (shi). Only imported records need this optional side table.
    internal struct KinSpelling
    {
        internal long Id;
        internal string Given,Xing,Shi,Original;
        internal string[] Previous;
    }

    // Keep the original biography page format and the exact in-game name.
    // Older worlds without this table remain readable without guessing.
    internal sealed class KinSpellings : LifePages<KinSpelling>
    {
        readonly KinIndex index=new KinIndex();
        internal KinSpellings():base("ck3_spelling_1",0x314d414e,false){}
        protected override long Owner(in KinSpelling row){return row.Id;}
        protected override bool Exists(long id){return index.Get(id)>0;}
        protected override int Publish(in KinSpelling row,int address)
        {
            index.Put(row.Id,address);
            return 0;
        }
        internal void Load(Func<string,string> get){Restore(get);}
        internal void Add(in KinSpelling row){if(row.Given!=null)Append(in row);}
        internal KinSpelling Get(long id)
        {
            int address=index.Get(id);
            return address==0?default:Fetch(address,out _);
        }
        protected override void Write(KinBytes b,in KinSpelling row)
        {
            b.Number(row.Id);b.Word(row.Given);b.Word(row.Xing);b.Word(row.Shi);b.Word(row.Original);
            b.Number(row.Previous?.Length??0);
            if(row.Previous!=null)foreach(var name in row.Previous)b.Word(name);
        }
        protected override KinSpelling Read(KinBytes b)
        {
            var result=new KinSpelling{Id=b.Long(),Given=b.Word(),Xing=b.Word(),Shi=b.Word(),Original=b.Word()};
            int n=b.Int();
            if(n<0 || n>65536)throw new InvalidDataException();
            if(n>0)
            {
                result.Previous=new string[n];
                for(int i=0;i<n;i++)result.Previous[i]=b.Word();
            }
            return result;
        }
    }

    // Store the original two resource keys instead of mutable library positions.
    // Validate save data before asking Unity to look up a banner sprite.
    internal static class KinBanner
    {
        const string Tag="KF1:";
        internal static string Combine(string native,string design)
        {
            if(string.IsNullOrEmpty(design) || design.Length>1024)return native;
            return Tag+design+(string.IsNullOrEmpty(native)?"":"\r"+native);
        }
        internal static string Design(string value)
        {
            if(value==null || !value.StartsWith(Tag,StringComparison.Ordinal))return null;
            int end=value.IndexOf('\r');
            if(end<0)end=value.Length;
            int length=end-Tag.Length;
            return length>0 && length<=1024 ? value.Substring(Tag.Length,length) : null;
        }
        static bool Valid(string path,string part)
        {
            return path.StartsWith("banners_kingdoms/",StringComparison.Ordinal) &&
                path.IndexOf(part,StringComparison.Ordinal)>16 && !path.EndsWith("/",StringComparison.Ordinal) &&
                !path.Contains("..") && !path.Contains("\\") && !path.Contains(":") && !path.Contains("\n") &&
                !path.Contains("\r") && !path.Contains("\0");
        }
        internal static bool Split(string value,out string cloth,out string emblem,out uint ground,out uint ink)
        {
            cloth=emblem=null;ground=ink=0;
            if(value==null || value.Length<18 || value.Length>3077)return false;
            if(value.StartsWith(Tag,StringComparison.Ordinal))
            {
                int split=value.IndexOf('\r');
                if(split<0 || split>1028)return false;
                value=value.Substring(split+1);
                if(value.Length<18)return false;
            }
            if(value.Length>2048)return false;
            int n=value.IndexOf('\n',16);
            if(n<17 || !uint.TryParse(value.Substring(0,8),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ground) ||
                !uint.TryParse(value.Substring(8,8),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ink))return false;
            cloth=value.Substring(16,n-16);
            emblem=value.Substring(n+1);
            return Valid(cloth,"/background/") && Valid(emblem,"/icon/");
        }
    }

    // A separate append-only stream keeps the V1/V2 death rows readable.
    // Names are interned inside each compressed page. IDs, never names or
    // current city owners, distinguish a former kingdom from a new namesake.
    internal struct KinCountry
    {
        internal long Id,Realm;
        internal string Name,Banner;
        internal bool Former;
        internal int Year;
        internal string Label(bool extinct,bool chinese)
        {
            if(Realm<=0)return chinese?"未知":"Unknown";
            string title=string.IsNullOrWhiteSpace(Name)?"#"+Realm:Name;
            return (Former?(chinese?"原属":"Formerly "):"")+title+
                (extinct?(chinese?"（已灭亡）":" (extinct)"):"");
        }
    }

    internal sealed class KinCountries : LifePages<KinCountry>
    {
        // Most death records have one country entry in the same order.
        // Reuse the immutable life address for those runs. Departures, repeated
        // IDs, holes and out-of-order data still have their own latest index.
        // The on-disk formats stay independent, even after a damaged page.
        struct Run
        {
            internal int Start,End,Offset;
        }
        readonly List<Run> runs=new List<Run>();
        readonly KinArchive lives;
        readonly KinIndex latest=new KinIndex();
        internal KinCountries(KinArchive source=null):base("ck3_countries_1",0x314e5443,true){lives=source;}

        internal int SharedRows
        {
            get {int n=0;foreach(var r in runs)n+=r.End-r.Start+1;return n;}
        }

        int Find(int life)
        {
            if(life==0 || runs.Count==0 || life>runs[runs.Count-1].End)return 0;
            int low=0,high=runs.Count-1;
            while(low<=high)
            {
                int mid=(low+high)>>1;
                var r=runs[mid];
                if(life<r.Start)high=mid-1;
                else if(life>r.End)low=mid+1;
                else return life+r.Offset;
            }
            return 0;
        }

        int Head(long id)
        {
            if(id<0)return 0;
            int head=latest.Get(id);
            return head!=0 || lives==null ? head : Find(lives.Address(id));
        }

        bool Share(int life,int address)
        {
            int n=runs.Count;
            if(n>0)
            {
                var last=runs[n-1];
                if(life<=last.End)return false;
                if(life==last.End+1 && last.Offset==address-life)
                {
                    last.End=life;
                    runs[n-1]=last;
                    return true;
                }
            }
            // Bound the extra memory even if every other row is an exception.
            if(n>=32+Count/40)return false;
            runs.Add(new Run {Start=life, End=life, Offset=address-life});
            return true;
        }
        protected override long Owner(in KinCountry row){return row.Id;}
        protected override int Publish(in KinCountry row,int address)
        {
            int previous=latest.Get(row.Id);
            if(previous==0 && lives!=null)
            {
                int life=lives.Address(row.Id);
                if(life!=0 && !row.Former && Share(life,address))return 0;
                previous=Find(life);
            }
            latest.Put(row.Id,address);
            return previous;
        }
        internal void Load(Func<string,string> get){Restore(get);}
        internal void Note(long id,long realm,string name,bool former,int year=0,string banner=null)
        {
            if(id<0 || realm<=0)return;
            var row=new KinCountry{Id=id,Realm=realm,Name=name,Former=former,Year=year,Banner=banner};
            Append(in row);
        }
        internal KinCountry Get(long id)
        {
            int addr=Head(id);
            return addr>0?Fetch(addr,out _):default;
        }
        internal IEnumerable<KinCountry> Departures(long id)
        {
            int address=Head(id);
            while(address>0)
            {
                var row=Fetch(address,out int previous);
                if(row.Id!=id || previous>=address)yield break;
                if(row.Former)yield return row;
                address=previous;
            }
        }
        protected override void Write(KinBytes b,in KinCountry row)
        {
            b.Number(row.Id);
            // Zero was never a valid realm. Unmarked name-only records still read
            // exactly as before. Repeated flags use the page's string pool.
            if(!string.IsNullOrEmpty(row.Banner)){b.Number(0);b.Field(0,row.Banner);}
            b.Number(row.Former?-row.Realm:row.Realm);
            if(row.Former)b.Number(row.Year);
            b.Field(1,row.Name);
        }
        protected override KinCountry Read(KinBytes b)
        {
            long person=b.Long(),realm=b.Long();
            string banner=null;
            if(realm==0){banner=b.Word();realm=b.Long();}
            if(realm==0 || realm==long.MinValue)throw new InvalidDataException();
            int year=realm<0?b.Int():0;
            if(year<0)throw new InvalidDataException();
            return new KinCountry{Id=person,Realm=Math.Abs(realm),Former=realm<0,Year=year,Name=b.Word(),Banner=banner};
        }
    }

    internal struct KinNote
    {
        internal long Id,A,B,Mate,Clan,Family,Household,Town,Culture,Faith;
        // For current people only. Archived affiliations live in KinCountries.
        internal long RealmId {get;set;}
        // 0 means no historical evidence for occupation or cause. Otherwise
        // these are one plus the corresponding WorldBox enum value.
        internal int Year,End,Sex,Role,Face,Skin,Shade,Fame,Kills,Occupation,Cause,Generation;
        internal bool Custom;
        internal string Name,Ethnicity,HouseName,Asset,CityName,CultureName,FaithName,Job;
        // The compact name is borrowed only during Add, never kept in a page.
        internal char[] NameChars;
        internal int Start,Length;
    }

    internal enum LifeKind : byte
    {
        Line=1, Married, Widowed, Office, JoinedHouse, Travel, Victory, Title,
        Renamed, Family, Faith, Culture, Distinction, LeftHouse, Separated, Born, Trade, Origins
    }
    internal struct LifeEvent
    {
        internal long Id,Related;
        internal LifeKind Kind;
        internal int Year,Code;
        internal string Text;
    }

    // At the first witnessed birth, remember each founder's recorded origins.
    // The family's label and ethnicity may both contain any punctuation; the
    // signed split point stores the UTF-16 length and whether this was a clan.
    internal struct LifeOrigin
    {
        internal long Id;
        internal int Year;
        internal bool Clan,Pending;
        // The length uses at most 24 bits under the page size bound.
        // A provisional record protects a known field before a first birth
        // when the other affiliation has not yet been assigned.
        const int Open=1<<30;
        internal static bool Provisional(int code){return ((code<0?~code:code)&Open)!=0;}
        internal string Ethnicity,HouseName;
        internal string Group {get{return Id<0?null:(Clan?"C":"F")+Id;}}
        internal void Complete(in KinNote person)
        {
            if(!Pending)return;
            if(Id<0)
            {
                Clan=person.Clan>=0;
                Id=Clan?person.Clan:person.Family;
                HouseName=person.HouseName;
            }
            else if(string.IsNullOrEmpty(Ethnicity))Ethnicity=person.Ethnicity;
        }
        internal static LifeEvent Note(in KinNote p,int year,bool pending=false)
        {
            int length=(p.Ethnicity?.Length??0)|(pending?Open:0);
            return new LifeEvent{Id=p.Id,Kind=LifeKind.Origins,Year=year,Related=p.Clan>=0?p.Clan:p.Family,
                Code=p.Clan>=0?~length:length,Text=string.Concat(p.Ethnicity,p.HouseName)};
        }
        internal static LifeOrigin Decode(in LifeEvent e)
        {
            bool clan=e.Code<0;
            int n=(clan?~e.Code:e.Code)&~Open;
            string s=e.Text??string.Empty;
            if(n>s.Length || e.Kind!=LifeKind.Origins)return new LifeOrigin{Id=-1};
            return new LifeOrigin{Id=e.Related,Year=e.Year,Clan=clan,Pending=Provisional(e.Code),
                Ethnicity=n==0?null:s.Substring(0,n),HouseName=n>=s.Length?null:s.Substring(n)};
        }
    }

    // A sealed page is reused by both the journal and the save snapshot.
    // Keep plain V2 blocks when smaller. Repeated runs use a bounded backward
    // distance within this page only, never a dependency on a different page.
    internal sealed class KinFold
    {
        const int Header=9;
        // Each slot holds the exact four bytes, a nonzero page stamp,
        // and the one-based position (32 + 16 + 16 bits). Offsets only
        // refer to this page. Clear before reusing any stamp.
        readonly ulong[] offsets=new ulong[4096];
        uint epoch;
        byte[] scratch;
        static uint Checksum(byte[] b,int n,int first)
        {
            uint h=2166136261u;
            for(int i=first;i<n;i++)h=unchecked((h^b[i])*16777619u);
            return h;
        }
        static uint Word(byte[] b,int i)
        {
            return (uint)(b[i]|b[i+1]<<8|b[i+2]<<16|b[i+3]<<24);
        }
        internal string Pack(byte[] b,int n)
        {
            byte[] src=Encode(b,n,out int size);
            return Convert.ToBase64String(src,0,size);
        }

        // Keep one independently owned byte sequence for a sealed page.
        // No buffer rented by the encoder escapes to the snapshot thread.
        internal byte[] Seal(byte[] b,int n)
        {
            byte[] src=Encode(b,n,out int size);
            var page=new byte[size];
            Buffer.BlockCopy(src,0,page,0,size);
            return page;
        }
        byte[] Encode(byte[] b,int n,out int size)
        {
            size=n;
            if(n<192 || n>65535)return b;
            if(scratch==null || scratch.Length<n)scratch=new byte[Math.Max(8192,n)];
            epoch=unchecked(epoch+65536u);
            if(epoch==0)
            {
                Array.Clear(offsets,0,offsets.Length);
                epoch=65536u;
            }
            int i=0,from=0,at=Header;
            uint key=Word(b,0);
            while(true)
            {
                int bucket=(int)(unchecked(key*2654435761u)>>20);
                ulong hit=offsets[bucket],tag=((ulong)key<<32)|epoch;
                offsets[bucket]=tag|(uint)(i+1);
                if((hit & ~65535UL)!=tag)
                {
                    if(++i>n-4)break;
                    // Little-endian window advances by a single byte.
                    key=(key>>8)|((uint)b[i+3]<<24);
                    continue;
                }
                int previous=unchecked((ushort)hit)-1;
                int len=4;
                int max=Math.Min(131,n-i);
                while(len<max && b[i+len]==b[previous+len])len++;
                if(!CopyLiterals(b,from,i,ref at,n) || at+3>=n)return b;
                int distance=i-previous;
                scratch[at++]=(byte)(128+len-4);
                scratch[at++]=(byte)distance;
                scratch[at++]=(byte)(distance>>8);
                i+=len;
                from=i;
                if(i>n-4)break;
                key=Word(b,i);
            }
            if(!CopyLiterals(b,from,n,ref at,n) || at>=n-n/12)return b;
            // The integer signature of a raw V2 page never starts with zero.
            scratch[0]=0;scratch[1]=75;scratch[2]=3;
            scratch[3]=(byte)n;scratch[4]=(byte)(n>>8);
            uint sum=Checksum(scratch,at,Header);
            for(int j=0;j<4;j++)scratch[5+j]=(byte)(sum>>(8*j));
            size=at;
            return scratch;
        }
        bool CopyLiterals(byte[] b,int first,int stop,ref int at,int capacity)
        {
            while(first<stop)
            {
                int run=Math.Min(stop-first,128);
                if(at+run+1>=capacity)return false;
                scratch[at++]=(byte)(run-1);
                if(run<16)for(int j=0;j<run;j++)scratch[at+j]=b[first+j];
                else Buffer.BlockCopy(b,first,scratch,at,run);
                at+=run;first+=run;
            }
            return true;
        }
        internal static byte[] Restore(string text)
        {
            // Queried rows are cached, so their buffers must be independent.
            byte[] own=null;
            return LoadPage(text,ref own,out _);
        }

        // During bulk restore we only keep validated offsets and the encoded
        // string. Reuse one bounded expansion buffer across compressed pages.
        // The current payload length, never its capacity, bounds every read.
        internal static byte[] LoadPage(string text,ref byte[] scratch,out int length)
        {
            return Expand(Convert.FromBase64String(text),ref scratch,out length);
        }
        internal static byte[] Decode(byte[] src)
        {
            byte[] own=null;
            return Expand(src,ref own,out _);
        }
        static byte[] Expand(byte[] src,ref byte[] scratch,out int length)
        {
            length=src.Length;
            if(length==0 || src[0]!=0)return src;
            if(src.Length<=Header || src[1]!=75 || src[2]!=3)throw new InvalidDataException();
            int n=src[3]|src[4]<<8;
            if(n<=src.Length || n<192 || Word(src,5)!=Checksum(src,src.Length,Header))throw new InvalidDataException();
            if(scratch==null || scratch.Length<n)scratch=new byte[n];
            var output=scratch;
            length=n;
            int pos=0,at=Header;
            while(at<src.Length)
            {
                int token=src[at++],len=(token&127)+(token>=128?4:1);
                if(len>n-pos)throw new InvalidDataException();
                if(token<128)
                {
                    if(len>src.Length-at)throw new InvalidDataException();
                    Buffer.BlockCopy(src,at,output,pos,len);
                    at+=len;
                }
                else
                {
                    if(src.Length-at<2)throw new InvalidDataException();
                    int distance=src[at]|src[at+1]<<8;
                    at+=2;
                    if(distance<=0 || distance>pos)throw new InvalidDataException();
                    for(int i=0;i<len;i++)output[pos+i]=output[pos-distance+i];
                }
                pos+=len;
            }
            if(pos!=n)throw new InvalidDataException();
            return output;
        }
    }

    // Each page is independent. A reference to a repeated word is the byte
    // offset of its first literal in this page. No global string interning
    // and no mutable engine references survive a change of world.
    internal sealed class KinBytes
    {
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Encoding Output=new UTF8Encoding(false,false);
        readonly Dictionary<string,int> words=new Dictionary<string,int>(StringComparer.Ordinal);
        // A flag or a town name is often the very same string on consecutive
        // rows. Keep the literal address, never a reference to the writer's
        // last back-reference. A miss still uses the page-wide ordinal pool.
        struct Literal
        {
            internal string Value;
            internal int Address;
        }
        Literal[] recent;
        internal byte[] Bytes;
        internal int At,Limit;
        internal bool Checking;
        internal void Begin(int signature)
        {
            words.Clear();At=0;
            if(recent!=null)Array.Clear(recent,0,recent.Length);
            if(Bytes==null)Bytes=new byte[16384];
            Number(signature);At+=5;
        }
        internal void Open(byte[] data,int offset,int length,bool check=false)
        {
            Bytes=data;At=offset;Limit=length;Checking=check;
        }
        KinFold packer;
        void Header(int rows)
        {
            // Signature occupies five bytes. Check both count and byte
            // length so a valid prefix of the records is not a valid page.
            Bytes[5]=(byte)rows;
            for(int i=0;i<4;i++)Bytes[6+i]=(byte)(At>>(8*i));
            if(packer==null)packer=new KinFold();
        }
        internal string Finish(int rows)
        {
            Header(rows);
            return packer.Pack(Bytes,At);
        }
        internal byte[] Seal(int rows)
        {
            Header(rows);
            return packer.Seal(Bytes,At);
        }
        void Space(int n)
        {
            if(Bytes.Length-At<n)Array.Resize(ref Bytes,Math.Max(Bytes.Length*2,checked(At+n)));
        }
        // Most fields are sentinels or small numbers. Keep the signed
        // one-byte case in the caller without a second capacity check.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal void Number(long value)
        {
            ulong bits=unchecked((ulong)((value<<1)^(value>>63)));
            if(bits<128 && At<Bytes.Length){Bytes[At++]=(byte)bits;return;}
            LongNumber(bits);
        }
        void LongNumber(ulong bits)
        {
            if(At+10>Bytes.Length)Space(10);
            while(bits>=128){Bytes[At++]=(byte)(bits|128);bits>>=7;}
            Bytes[At++]=(byte)bits;
        }
        internal long Long()
        {
            ulong value=0;
            for(int shift=0;shift<=63;shift+=7)
            {
                if(At>=Limit)throw new InvalidDataException();
                byte b=Bytes[At++];
                if(shift==63 && b>1)throw new InvalidDataException();
                value|=(ulong)(b&127)<<shift;
                if(b<128)return unchecked((long)(value>>1)^-(long)(value&1));
            }
            throw new InvalidDataException();
        }
        internal int Int()
        {
            long n=Long();
            if(n<int.MinValue || n>int.MaxValue)throw new InvalidDataException();
            return (int)n;
        }
        internal void Field(int column,string value)
        {
            if(string.IsNullOrEmpty(value)){Number(0);return;}
            if(recent==null)recent=new Literal[7];
            ref var last=ref recent[column];
            if(last.Value==value){Number(-last.Address);return;}
            if(words.TryGetValue(value,out int offset))Number(-offset);
            else
            {
                offset=At;
                words.Add(value,offset);
                Word(value,false);
            }
            last.Value=value;
            last.Address=offset;
        }
        internal void Word(string value,bool pool=true)
        {
            if(string.IsNullOrEmpty(value)){Number(0);return;}
            if(pool)
            {
                if(words.TryGetValue(value,out int literal)){Number(-literal);return;}
                words.Add(value,At);
            }
            // For 21 or fewer UTF-16 units the encoder emits at most 63
            // bytes, including its replacement fallback. Reserve one byte
            // for the length and let the real UTF-8 encoder count as it writes.
            if(value.Length<=21 && Bytes.Length-At>=64)
            {
                int count=Output.GetBytes(value,0,value.Length,Bytes,At+1);
                Bytes[At]=(byte)(count<<1);
                At+=count+1;
                return;
            }
            int bytes=Output.GetByteCount(value);
            Number(bytes);Space(bytes);
            At+=Output.GetBytes(value,0,value.Length,Bytes,At);
        }
        internal void Word(char[] chars,int start,int length)
        {
            if((uint)length<=21 && Bytes.Length-At>=64)
            {
                int count=Output.GetBytes(chars,start,length,Bytes,At+1);
                Bytes[At]=(byte)(count<<1);
                At+=count+1;
                return;
            }
            int bytes=Output.GetByteCount(chars,start,length);
            Number(bytes);Space(bytes);
            At+=Output.GetBytes(chars,start,length,Bytes,At);
        }
        internal string Word()
        {
            int start=At,n=Int(),next=At;
            if(n==0)return null;
            if(n<0)
            {
                if(n==int.MinValue || -n>=start)throw new InvalidDataException();
                At=-n;
                n=Int();
                if(n<=0 || n>start-At)throw new InvalidDataException();
            }
            else
            {
                if(n>Limit-At)throw new InvalidDataException();
                next=At+n;
            }
            int pos=At;At=next;
            if(Checking){Utf8.GetCharCount(Bytes,pos,n);return null;}
            return Utf8.GetString(Bytes,pos,n);
        }
    }

    // IDs use 1-based row addresses. Each sealed page owns immutable
    // bytes or an existing save string. Decode only a small working set
    // when reading individual records.
    internal abstract class LifePages<T> where T:struct
    {
        protected const int Size=128;
        const int MaxPages=1048576;
        sealed class Page
        {
            // Only positions within this page. Rare custom names and very
            // long notes can exceed 64 KiB. Promote that page alone, including
            // a partially filled tail. The serialized offsets remain unchanged.
            internal ushort[] At=new ushort[Size];
            int[] wide;
            internal void Place(int row,int position)
            {
                if(wide==null)
                {
                    if(position<=ushort.MaxValue){At[row]=(ushort)position;return;}
                    wide=new int[Size];
                    for(int i=0;i<row;i++)wide[i]=At[i];
                    At=null;
                }
                wide[row]=position;
            }
            internal int Offset(int row){return wide==null?At[row]:wide[row];}
            internal int[] Previous;
            internal int First,Rows;
            internal string Text;
            internal byte[] Block;
            internal string SavedKey;
            internal string AsText()
            {
                if(Text==null && Block!=null)
                {
                    Text=Convert.ToBase64String(Block);
                    Block=null;
                }
                return Text;
            }
        }
        readonly string key;
        readonly int signature;
        readonly List<Page> pages=new List<Page>();
        readonly KinBytes current=new KinBytes(),reader=new KinBytes();
        readonly byte[][] cache=new byte[16][];
        readonly Page[] tags=new Page[16];
        readonly bool linked;
        Page tail=new Page();
        int used,flushed;
        bool dirty;
        internal int Count {get;private set;}
        internal int Damaged {get;private set;}
        internal long High {get;private set;}
        protected void IncludePerson(long id){High=KinPersonIds.Include(High,id);}
        protected LifePages(string k,int magic,bool histories)
        {
            key=k;signature=magic;linked=histories;
            current.Begin(signature);
        }
        protected abstract void Write(KinBytes target,in T row);
        protected abstract T Read(KinBytes source);
        protected abstract long Owner(in T row);
        protected abstract int Publish(in T row,int address);
        protected virtual bool Exists(long id){return false;}
        protected virtual void LoadOther(Func<string,string> get){}
        protected virtual void SealOther(Action<string,string> put){}
        protected void Damage(){Damaged++;}
        static string PageKey(string k,int i){return k+"_"+i.ToString(CultureInfo.InvariantCulture);}
        protected bool Append(in T row)
        {
            long id=Owner(in row);
            if(id<0 || Exists(id) || pages.Count>=MaxPages)return false;
            int start=current.At;
            Write(current,in row);
            tail.Place(used,start);
            Index(tail,used,pages.Count,id,in row);
            used++;
            if(used==Size || current.At>=1048576)
            {
                tail.Block=current.Seal(used);
                pages.Add(tail);
                tail=new Page();used=0;
                current.Begin(signature);
            }
            dirty=true;
            return true;
        }
        void Index(Page page,int slot,int n,long id,in T row)
        {
            if(slot==0)page.First=Count;
            page.Rows=slot+1;
            int previous=Publish(in row,1+n*Size+slot);
            if(linked && previous>0)
            {
                if(page.Previous==null)page.Previous=new int[Size];
                page.Previous[slot]=previous;
            }
            IncludePerson(id);
            Count++;
        }
        // Binary search by validated row count. Missing pages are skipped
        // without forcing a scan of all people when browsing older records.
        internal bool RowAt(int ordinal,out T item)
        {
            item=default;
            if(ordinal<0 || ordinal>=Count)return false;
            int left=0,right=pages.Count;
            while(left<right)
            {
                int mid=(left+right)/2;
                Page p=pages[mid];
                if(ordinal<p.First+p.Rows)right=mid;else left=mid+1;
            }
            var page=left==pages.Count?tail:pages[left];
            int row=ordinal-page.First;
            if(row<0 || row>=page.Rows)return false;
            item=Fetch(left*Size+row+1,out _);
            return true;
        }
        protected T Fetch(int address,out int previous)
        {
            int n=(address-1)/Size,slot=(address-1)%Size;
            var page=n==pages.Count?tail:pages[n];
            previous=page.Previous==null?0:page.Previous[slot];
            if(n==pages.Count)reader.Open(current.Bytes,page.Offset(slot),current.At);
            else
            {
                int index=n&(cache.Length-1);
                if(tags[index]!=page)
                {
                    cache[index]=page.Block==null?KinFold.Restore(page.Text):KinFold.Decode(page.Block);
                    tags[index]=page;
                }
                var bytes=cache[index];
                reader.Open(bytes,page.Offset(slot),bytes.Length);
            }
            return Read(reader);
        }
        // Automatic snapshots take immutable references. Do not advance the
        // live dictionary's watermark here. A second capture, an interrupted
        // save or a manual export must still see the same unflushed pages.
        internal void Snapshot(Action<string,object> put)
        {
            if(!dirty)return;
            for(int i=flushed;i<pages.Count;i++)
            {
                var p=pages[i];
                if(p.SavedKey==null)p.SavedKey=PageKey(key,i);
                put(p.SavedKey,(object)p.Block??p.Text);
            }
            if(used>0)put(PageKey(key,pages.Count),current.Seal(used));
            put(key,(pages.Count+(used>0?1:0)).ToString(CultureInfo.InvariantCulture));
        }

        internal void Save(Action<string,string> put)
        {
            SealOther(put);
            if(!dirty)return;
            for(int i=flushed;i<pages.Count;i++)
            {
                var p=pages[i];
                put(p.SavedKey??PageKey(key,i),p.AsText());
                p.SavedKey=null;
            }
            if(used>0)put(PageKey(key,pages.Count),current.Finish(used));
            put(key,(pages.Count+(used>0?1:0)).ToString(CultureInfo.InvariantCulture));
            flushed=pages.Count;
            dirty=false;
        }
        protected void Restore(Func<string,string> get)
        {
            if(pages.Count!=0 || Count!=0)throw new InvalidOperationException("Book already open");
            string value=get(key);
            if(!string.IsNullOrEmpty(value))
            {
                if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<0 || n>MaxPages)
                    Damage();
                else
                {
                    var test=new T[Size];
                    byte[] scratch=null;
                    var ids=new HashSet<long>();
                    for(int i=0;i<n;i++)
                    {
                        var page=new Page();
                        int count=0;
                        try
                        {
                            page.Text=get(PageKey(key,i));
                            if(string.IsNullOrEmpty(page.Text)||page.Text.Length>16777216)throw new InvalidDataException();
                            var bytes=KinFold.LoadPage(page.Text,ref scratch,out int length);
                            reader.Open(bytes,0,length,true);
                            if(reader.Int()!=signature || reader.At!=5 || length<=10 ||
                                bytes[5]==0 || bytes[5]>Size || (bytes[6]|bytes[7]<<8|bytes[8]<<16|bytes[9]<<24)!=length)
                                throw new InvalidDataException();
                            reader.At=10;
                            ids.Clear();
                            while(reader.At<length)
                            {
                                if(count>=Size)throw new InvalidDataException();
                                page.Place(count,reader.At);
                                var row=Read(reader);
                                long id=Owner(in row);
                                if(id<0 || (!linked && (Exists(id) || !ids.Add(id))))throw new InvalidDataException();
                                test[count++]=row;
                            }
                            if(count!=bytes[5])throw new InvalidDataException();
                        }
                        catch(Exception ex) when(ex is FormatException || ex is InvalidDataException || ex is DecoderFallbackException)
                        {
                            Damage();pages.Add(new Page{First=Count});
                            continue;
                        }
                        for(int j=0;j<count;j++)Index(page,j,i,Owner(in test[j]),in test[j]);
                        pages.Add(page);
                    }
                }
            }
            reader.Open(null,0,0);
            flushed=pages.Count;
            LoadOther(get);
        }
    }

    internal sealed class KinArchive : LifePages<KinNote>
    {
        readonly KinIndex index=new KinIndex();
        Action<long,long,long> link;
        internal KinArchive():base("ck3_lives_2",0x324e494b,false){}
        protected override long Owner(in KinNote row){return row.Id;}
        protected override bool Exists(long id){return index.Get(id)>0;}
        protected override int Publish(in KinNote row,int address)
        {
            index.Put(row.Id,address);
            // Publish runs only after the entire page has validated.
            IncludePerson(row.A);IncludePerson(row.B);IncludePerson(row.Mate);
            link?.Invoke(row.Id,row.A,row.B);
            return 0;
        }
        internal bool Add(in KinNote row){return Append(in row);}
        internal int Address(long id){return index.Get(id);}
        internal bool Contains(long id){return Exists(id);}
        internal bool TryGet(long id,out KinNote record)
        {
            int pos=index.Get(id);
            record=pos==0?default:Fetch(pos,out _);
            return pos!=0 && record.Id==id;
        }
        protected override void Write(KinBytes b,in KinNote p)
        {
            b.Number(p.Id);b.Number(p.A);b.Number(p.B);b.Number(p.Mate);b.Number(p.Clan);
            b.Number(p.Family);b.Number(p.Household);b.Number(p.Town);b.Number(p.Culture);b.Number(p.Faith);
            b.Number(p.Year);b.Number(p.End);b.Number(p.Sex);b.Number(p.Role);
            b.Number(p.Face);b.Number(p.Skin);b.Number(p.Shade);b.Number(p.Fame);b.Number(p.Kills);
            b.Number(p.Occupation);b.Number(p.Cause);b.Number(p.Generation);b.Number(p.Custom?1:0);
            if(p.NameChars==null)b.Word(p.Name,false);
            else b.Word(p.NameChars,p.Start,p.Length);
            b.Field(0,p.Ethnicity);b.Field(1,p.HouseName);b.Field(2,p.Asset);
            b.Field(3,p.CityName);b.Field(4,p.CultureName);b.Field(5,p.FaithName);b.Field(6,p.Job);
        }
        protected override KinNote Read(KinBytes b)
        {
            return new KinNote{
                Id=b.Long(),A=b.Long(),B=b.Long(),Mate=b.Long(),Clan=b.Long(),Family=b.Long(),
                Household=b.Long(),Town=b.Long(),Culture=b.Long(),Faith=b.Long(),
                Year=b.Int(),End=b.Int(),Sex=b.Int(),Role=b.Int(),Face=b.Int(),Skin=b.Int(),
                Shade=b.Int(),Fame=b.Int(),Kills=b.Int(),Occupation=b.Int(),Cause=b.Int(),
                Generation=b.Int(),Custom=b.Int()!=0,Name=b.Word(),Ethnicity=b.Word(),
                HouseName=b.Word(),Asset=b.Word(),CityName=b.Word(),CultureName=b.Word(),FaithName=b.Word(),Job=b.Word()
            };
        }
        internal void Load(Func<string,string> get,Action<long,long,long> add)
        {
            link=add;
            try{Restore(get);}
            finally{link=null;}
        }
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static string OldWord(BinaryReader reader)
        {
            int n=reader.ReadUInt16();
            if(n==0)return null;
            if(n>1536 || reader.BaseStream.Length-reader.BaseStream.Position<n)throw new InvalidDataException();
            return Utf8.GetString(reader.ReadBytes(n));
        }
        // Keep all original V1 keys untouched. Import missing rows after V2,
        // never manufacturing a profession, a cause or a present household.
        protected override void LoadOther(Func<string,string> get)
        {
            const string key="ck3_pedigree_1";
            var value=get(key);
            if(string.IsNullOrEmpty(value))return;
            if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<0 || n>65536)
            {Damage();return;}
            var records=new KinNote[Size];
            var ids=new HashSet<long>();
            for(int i=0;i<n;i++)
            {
                int count=0;
                try
                {
                    var text=get(key+"_"+i.ToString(CultureInfo.InvariantCulture));
                    if(string.IsNullOrEmpty(text)||text.Length>1100000)throw new InvalidDataException();
                    using(var stream=new MemoryStream(Convert.FromBase64String(text),false))
                    using(var read=new BinaryReader(stream,Utf8))
                    {
                        if(read.ReadInt32()!=0x314e494b || stream.Length==4)throw new InvalidDataException();
                        ids.Clear();
                        while(stream.Position<stream.Length)
                        {
                            if(count>=Size)throw new InvalidDataException();
                            long id=read.ReadInt64();
                            if(id<0 || !ids.Add(id))throw new InvalidDataException();
                            records[count++]=new KinNote{
                                Id=id,A=read.ReadInt64(),B=read.ReadInt64(),Mate=read.ReadInt64(),
                                Clan=read.ReadInt64(),Family=read.ReadInt64(),Year=read.ReadInt32(),
                                End=read.ReadInt32(),Sex=read.ReadInt32(),Role=read.ReadInt32(),Face=read.ReadInt32(),
                                Skin=read.ReadInt32(),Shade=read.ReadInt32(),Fame=read.ReadInt32(),Kills=read.ReadInt32(),
                                Name=OldWord(read),Ethnicity=OldWord(read),HouseName=OldWord(read),Asset=OldWord(read),
                                Household=-1,Town=-1,Culture=-1,Faith=-1
                            };
                        }
                    }
                }
                catch(Exception ex) when(ex is FormatException || ex is EndOfStreamException ||
                    ex is InvalidDataException || ex is DecoderFallbackException)
                {Damage();continue;}
                for(int j=0;j<count;j++)Append(in records[j]);
            }
        }
    }

    // A separate sparse stream keeps the steady-state resident row unchanged.
    // Links are rebuilt from validated pages. No page contains a pointer to
    // another page, so a damaged page cannot invalidate later history.
    internal sealed class LifeJournal : LifePages<LifeEvent>
    {
        readonly KinIndex head=new KinIndex(),names=new KinIndex(),trades=new KinIndex(),births=new KinIndex(),roots=new KinIndex();
        internal LifeJournal():base("ck3_events_2",0x32545645,true){}
        protected override long Owner(in LifeEvent row){return row.Id;}
        protected override void Write(KinBytes b,in LifeEvent e)
        {
            b.Number(e.Id);b.Number((int)e.Kind);b.Number(e.Year);b.Number(e.Related);
            b.Number(e.Code);b.Word(e.Text);
        }
        protected override LifeEvent Read(KinBytes b)
        {
            long id=b.Long();
            int kind=b.Int();
            if(kind<1 || kind>(int)LifeKind.Origins)throw new InvalidDataException();
            return new LifeEvent{Id=id,Kind=(LifeKind)kind,Year=b.Int(),Related=b.Long(),Code=b.Int(),Text=b.Word()};
        }
        protected override int Publish(in LifeEvent row,int address)
        {
            int old=head.Get(row.Id);
            head.Put(row.Id,address);
            if(row.Kind==LifeKind.Line || row.Kind==LifeKind.Married ||
               row.Kind==LifeKind.Widowed || row.Kind==LifeKind.Separated)IncludePerson(row.Related);
            if(row.Kind==LifeKind.Line)names.Put(row.Id,address);
            if(row.Kind==LifeKind.Trade)trades.Put(row.Id,address);
            // Indexed by year, not by the location of the event. Reads when
            // a person dies must not cause random page decoding.
            if(row.Kind==LifeKind.Born && row.Year>0)births.Put(row.Id,row.Year);
            // Negative addresses denote an incomplete pre-birth entry.
            // The first sealed origin is immutable, including any unknowns.
            if(row.Kind==LifeKind.Origins && roots.Get(row.Id)<=0)
                roots.Put(row.Id,LifeOrigin.Provisional(row.Code)?-address:address);
            return old;
        }
        internal bool Add(in LifeEvent e){return Append(in e);}
        internal void Load(Func<string,string> get){Restore(get);}
        internal bool Surname(long id,out LifeEvent line)
        {
            int pos=names.Get(id);
            line=pos==0?default:Fetch(pos,out _);
            return pos!=0 && line.Id==id;
        }
        internal bool HasOrigin(long id){return roots.Get(id)>0;}
        internal void CaptureFounder(in KinNote person,int year,bool transmitted)
        {
            if(person.Id<0 || person.Generation!=1 || person.A!=-1 || person.B!=-1 || HasOrigin(person.Id))return;
            var origin=person;
            bool already=TryOrigin(person.Id,out var first);
            if(already)
            {
                first.Complete(in person);
                origin.Ethnicity=first.Ethnicity;
                origin.HouseName=first.HouseName;
                origin.Clan=first.Clan?first.Id:-1;
                origin.Family=first.Clan?-1:first.Id;
            }
            bool noHouse=origin.Clan<0 && origin.Family<0;
            bool noEthnicity=string.IsNullOrEmpty(origin.Ethnicity);
            if(!transmitted && noHouse && noEthnicity)return;
            bool pending=!transmitted && (noHouse || noEthnicity && person.Culture<0);
            if(pending && already)return;
            var entry=LifeOrigin.Note(in origin,year,pending);
            Add(in entry);
        }
        internal bool TryOrigin(long id,out LifeOrigin info)
        {
            info=default;
            int pos=Math.Abs(roots.Get(id));
            if(pos==0)return false;
            var row=Fetch(pos,out _);
            if(row.Id!=id || row.Kind!=LifeKind.Origins)return false;
            info=LifeOrigin.Decode(in row);
            return true;
        }
        internal int Birth(long id){return births.Get(id);}
        internal string Work(long id)
        {
            int pos=trades.Get(id);
            return pos==0?null:Fetch(pos,out _).Text;
        }
        internal bool Any(long id){return head.Get(id)!=0;}
        internal IEnumerable<LifeEvent> Entries(long id)
        {
            int pos=head.Get(id);
            while(pos>0)
            {
                var e=Fetch(pos,out int previous);
                if(e.Id!=id)yield break;
                yield return e;
                if(previous>=pos)yield break;
                pos=previous;
            }
        }
    }
}
