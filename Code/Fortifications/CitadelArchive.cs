using System;
using System.IO;
namespace CK3TabletopMod.Fortifications
{
    internal sealed partial class CitadelPlan
    {
        // Format 4 stores the surveyed path itself. Re-running the optimizer
        // after a new road or house is built would move a damaged wall.
        internal string Encode()
        {
            using(var stream=new MemoryStream(1024))
            using(var w=new BinaryWriter(stream))
            {
                w.Write((byte)4);w.Write(X);w.Write(Y);w.Write(ManualSeal);
                w.Write((ushort)Ring.Length);w.Write((ushort)Ring[0]);
                for(int i=1;i<Ring.Length;i+=4)
                {
                    int pack=0;
                    for(int a=0;a<4 && i+a<Ring.Length;a++)
                        pack|=Array.IndexOf(Steps,Ring[i+a]-Ring[i+a-1])<<(a*2);
                    w.Write((byte)pack);
                }
                for(int i=0;i<4;i++){w.Write((ushort)Gates[i]);w.Write(Closed[i]);}
                w.Write((short)First);w.Write(SpansReady);w.Write((byte)BridgeWork);
                foreach(var p in Parts)
                {
                    w.Write((byte)(p.Work|(p.Staked?128:0)));w.Write((byte)p.Health);
                    if(p.Broken)w.Write((byte)p.Patch);
                }
                int n=0;foreach(int k in Streets)if((Land[k]&Bridge)!=0)n++;
                w.Write((ushort)n);
                foreach(int k in Streets)if((Land[k]&Bridge)!=0)w.Write((ushort)k);
                return Convert.ToBase64String(stream.ToArray());
            }
        }
        static bool ReadDeck(BinaryReader r,CitadelPlan p)
        {
            int n=r.ReadUInt16();if(n>Count)return false;
            for(int j=0;j<n;j++)
            {
                int k=r.ReadUInt16();if(!p.Inside(k))return false;
                if((p.Land[k]&Water)!=0)
                {
                    p.Land[k]|=Bridge|Walk;
                    if(p.SpansReady)p.Land[k]|=Road;
                }
            }
            return true;
        }
        static CitadelPlan ReadLegacy(BinaryReader r,int format,int x,int y,byte[] map)
        {
            int l=r.ReadByte(),right=r.ReadByte(),b=r.ReadByte(),t=r.ReadByte();
            if(right-l<12 || t-b<12 || l<4 || b<4 || right>=W-4 || t>=W-4)return null;
            var gates=new int[4];var closed=new bool[4];
            for(int d=0;d<4;d++)
            {
                int k=r.ReadInt16();if((uint)k>=Count)return null;
                if((d&1)==0?(k/W!=(d==0?t:b) || k%W<l+3 || k%W>right-3):
                   (k%W!=(d==1?right:l) || k/W<b+3 || k/W>t-3))return null;
                gates[d]=k;closed[d]=r.ReadBoolean();
            }
            var p=Create(x,y,map,gates,Rectangle(l,right,b,t),false);if(p==null)return null;
            var old=new CitadelPlan(x,y,l,right,b,t,gates,map);
            if(r.ReadByte()!=old.Parts.Count)return null;
            Array.Copy(closed,p.Closed,4);
            for(int i=0;i<old.Parts.Count;i++)
            {
                var seg=old.Parts[i];int work=r.ReadByte(),hp=r.ReadByte(),cost=seg.Gate?28:4*seg.Length;
                if(work>cost || hp>seg.Max || work<cost && hp!=0)return null;
                int left=work;
                for(int j=0;j<(seg.Gate?1:seg.Length);j++)
                {
                    int id=p.PartOf[seg.At(j)]-1;var part=p.Parts[id];
                    part.Staked=true;p.Surveyed++;
                    part.Work=seg.Gate?work:Math.Min(4,left)*part.Cost/4;left=Math.Max(0,left-4);
                    part.Done=part.Work==part.Cost;
                    part.Health=part.Done?(work==cost?hp:part.Max):0;
                    if(part.Done)p.Completed++;
                    if(part.Broken)p.Destroyed++;
                    p.Parts[id]=part;
                }
            }
            p.SpansReady=true;
            return format==3 && !ReadDeck(r,p)?null:p;
        }
        internal static CitadelPlan Decode(string text,Func<int,int,byte[]> snapshot)
        {
            if(string.IsNullOrEmpty(text) || text.Length>8192)return null;
            try
            {
                using(var s=new MemoryStream(Convert.FromBase64String(text)))
                using(var r=new BinaryReader(s))
                {
                    int format=r.ReadByte();if(format<2 || format>4)return null;
                    int x=r.ReadInt32(),y=r.ReadInt32();bool manual=r.ReadBoolean();
                    var map=snapshot(x,y);if(map==null || map.Length!=Count)return null;
                    CitadelPlan p;
                    if(format<4)p=ReadLegacy(r,format,x,y,map);
                    else
                    {
                        int n=r.ReadUInt16();if(n<32 || n>320)return null;
                        int[] ring=new int[n];ring[0]=r.ReadUInt16();
                        for(int i=1;i<n;i+=4)
                        {
                            int bits=r.ReadByte();
                            for(int j=0;j<4 && i+j<n;j++,bits>>=2)ring[i+j]=ring[i+j-1]+Steps[bits&3];
                        }
                        var gates=new int[4];var closed=new bool[4];
                        for(int d=0;d<4;d++){gates[d]=r.ReadUInt16();closed[d]=r.ReadBoolean();}
                        p=Create(x,y,map,gates,ring,false);if(p==null)return null;
                        Array.Copy(closed,p.Closed,4);
                        p.First=r.ReadInt16();if(p.First< -1 || p.First>=p.Trail.Length)return null;
                        p.SpansReady=r.ReadBoolean();p.BridgeWork=r.ReadByte();
                        for(int i=0;i<p.Parts.Count;i++)
                        {
                            var part=p.Parts[i];int state=r.ReadByte();
                            part.Staked=(state&128)!=0;part.Work=state&127;part.Health=r.ReadByte();
                            part.Done=part.Work==part.Cost;
                            if(part.Work>part.Cost || part.Health>part.Max || !part.Done && part.Health!=0 ||
                               !part.Staked && part.Work!=0)return null;
                            if(part.Staked)p.Surveyed++;
                            if(part.Done)p.Completed++;
                            if(part.Broken){part.Patch=r.ReadByte();if(part.Patch>=part.Max)return null;p.Destroyed++;}
                            p.Parts[i]=part;
                        }
                        if(!ReadDeck(r,p))return null;
                    }
                    if(p==null || s.Position!=s.Length)return null;
                    p.ManualSeal=manual;p.WorkFaces(false);CitadelStreets.Layout(p);
                    return p;
                }
            }
            catch(FormatException){return null;}
            catch(EndOfStreamException){return null;}
        }
    }
}
