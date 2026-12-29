using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3NationalFlagSystem
    {
        // Never render flags during a death, a change of citizenship or a
        // save. Persist the inputs of the same renderer as the nation panel.
        // Keep the actual colours, seal and overlord at that time, including
        // multiple changes in the same year. Do not infer them from a name.
        static readonly Dictionary<string,CachedFlag> memorials=new Dictionary<string,CachedFlag>(StringComparer.Ordinal);
        static readonly Queue<string> memorialOrder=new Queue<string>();

        static void ClearMemorials()
        {
            foreach(var entry in memorials.Values)DestroyCachedFlag(entry);
            memorials.Clear();
            memorialOrder.Clear();
        }

        static void StoreColor(BinaryWriter writer,Color c)
        {
            writer.Write(c.r);writer.Write(c.g);writer.Write(c.b);writer.Write(c.a);
        }
        static Color ReadColor(BinaryReader reader)
        {
            var color=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
            for(int i=0;i<4;i++)
                if(!(color[i]>=-1f && color[i]<=4f))throw new InvalidDataException();
            return color;
        }

        // Government, title and religion can change without advancing the
        // calendar or touching the editor's history counter. Check these
        // directly. Share the immutable key across deaths in the same state.
        internal sealed class ArchiveState
        {
            long id;
            int style,tier,gov,mask,palette;
            string kind,spec;
            ArchiveState parent;
            internal static ArchiveState Current(Kingdom k,ArchiveState old,int depth=0)
            {
                if(k==null || k.data==null || k.isRekt())return null;
                int style=CK3InstitutionSystem.GetKingdomArchStyle(k);
                int tier=ResolveTier(k),gov=ResolveGov(k);
                ResolveReligionSealInfo(k,out string kind,out bool theo,out bool devout);
                int mask=(theo?1:0)|(devout?2:0)|(IsJuntaFlagState(k,gov)?4:0);
                string spec=ReadRawSpecString(k);
                var up=depth<2?ResolveNonRebelHegemon(k):null;
                var parent=up!=null && up!=k?Current(up,old?.parent,depth+1):null;
                if(old!=null && old.id==k.id && old.style==style && old.gov==gov && old.tier==tier &&
                    old.mask==mask && old.kind==kind && old.spec==spec && old.palette==k.data.color_id &&
                    old.parent==parent)return old;
                return new ArchiveState{id=k.id,style=style,tier=tier,gov=gov,mask=mask,
                    kind=kind,spec=spec,palette=k.data.color_id,parent=parent};
            }
        }

        static void WriteFlag(BinaryWriter writer,Kingdom k,int depth)
        {
            int arch=CK3InstitutionSystem.GetKingdomArchStyle(k);
            int civ=MapArchToCiv(arch),tier=ResolveTier(k),gov=ResolveGov(k);
            var spec=ResolveFlagSpec(k,civ,arch,tier);
            ResolveReligionSealInfo(k,out string religion,out bool theocracy,out bool devout);
            ResolveKingdomColors(k,out var primary,out var secondary);
            var hegemon=depth<2?ResolveNonRebelHegemon(k):null;
            int held=civ==CivWestern?CountHeldKingdomTitles(k):0;
            writer.Write(checked((byte)arch));
            writer.Write(checked((byte)tier));
            writer.Write(checked((byte)gov));
            writer.Write(checked((ushort)held));
            writer.Write(spec.Seed);
            writer.Write(checked((byte)spec.Division));
            writer.Write(checked((byte)spec.Emblem));
            writer.Write((byte)((theocracy?1:0)|(devout?2:0)|(IsJuntaFlagState(k,gov)?4:0)));
            StoreColor(writer,primary);
            StoreColor(writer,secondary);
            writer.Write(religion??"");
            bool canton=hegemon!=null && hegemon!=k;
            writer.Write(canton);
            if(canton)WriteFlag(writer,hegemon,depth+1);
        }
        internal static string ArchiveFlag(Kingdom k,string original)
        {
            if(!Enabled || !TabletopConfig.Enabled || k==null || k.data==null || k.isRekt())return original;
            using(var stream=new MemoryStream(192))
            {
                using(var w=new BinaryWriter(stream,Encoding.UTF8,true))WriteFlag(w,k,0);
                if(stream.Length>768)return original;
                return KinBanner.Combine(original,Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length));
            }
        }

        static Color[] ReadFlag(BinaryReader reader,int depth,out int civ)
        {
            if(depth>2)throw new InvalidDataException();
            int arch=reader.ReadByte(),tier=reader.ReadByte(),gov=reader.ReadByte();
            civ=MapArchToCiv(arch);
            int held=reader.ReadUInt16();
            var spec=new FlagSpec{Seed=reader.ReadInt32(),Division=reader.ReadByte(),Emblem=reader.ReadByte()};
            int mask=reader.ReadByte();
            if(mask>7 || arch>63 || tier>32 || gov>63 || spec.Seed<0 ||
                spec.Division>=GetDivisionCount(civ) || spec.Emblem>=GetEmblemCount(civ))
                throw new InvalidDataException();
            var primary=ReadColor(reader);
            var secondary=ReadColor(reader);
            string religion=reader.ReadString();
            if(religion.Length>128)throw new InvalidDataException();
            Color32[] canton=null;
            int parentCiv=CivEastAsia;
            if(reader.ReadBoolean())canton=DownsampleCantonThumb(ReadFlag(reader,depth+1,out parentCiv));
            return RenderRawFlagPixels(civ,arch,tier,gov,(mask&4)!=0,religion,(mask&1)!=0,
                (mask&2)!=0,spec,primary,secondary,held,canton,parentCiv,depth);
        }

        // Live kingdom lookup and texture upload are main-thread operations.
        // The pixel shaders below only work with value types and disjoint
        // ranges of the owner's managed scratch buffer. Every job joins
        // before the next layer can read or overwrite a pixel.
        [ThreadStatic] static bool familyDraw;
        static void DrawRows(int begin,int end,Action<int> paint)
        {
            if(familyDraw && end-begin>=40 && ResidentWorld.Enabled && World.world!=null &&
                ResidentDispatch.RunBlocks((end-begin+7)/8,block=>
                {
                    int start=begin+block*8,stop=Math.Min(start+8,end);
                    for(int y=start;y<stop;y++)paint(y);
                },null))return;
            for(int y=begin;y<end;y++)paint(y);
        }
        internal static Sprite FamilyFlag(in KinCountry country)
        {
            bool previous=familyDraw;
            try{familyDraw=true;return FindFamilyFlag(in country);}
            finally{familyDraw=previous;}
        }

        static Sprite FindFamilyFlag(in KinCountry country)
        {
            if(!Enabled || !TabletopConfig.Enabled || country.Realm<=0)return null;
            try
            {
                // For a current citizen, use the exact live sprite (including
                // a recently edited flag). A name-only legacy entry may use
                // recorded history, but must not inherit a newer banner.
                if(string.IsNullOrEmpty(country.Banner))
                {
                    var active=World.world?.kingdoms?.get(country.Realm);
                    if(active!=null && !active.isRekt() && !country.Former && country.Year<=0)
                        return GetFlagSprite(active);
                    if(country.Year>0)
                    {
                        var entries=GetFlagHistory(country.Realm);
                        for(int i=entries.Count-1;i>=0;i--)
                            if(entries[i].Year<=country.Year)
                                return GetFlagSpriteForHistoryEntry(country.Realm,entries[i]);
                    }
                    return null;
                }
                string design=KinBanner.Design(country.Banner);
                if(design==null)return null;
                if(LiveCache.TryGetValue(country.Realm,out var drawn) && drawn?.Sprite!=null &&
                    drawn.RenderedDesign==design)return drawn.Sprite;
                if(memorials.TryGetValue(design,out var prior) && prior.Sprite!=null)return prior.Sprite;
                var bytes=Convert.FromBase64String(design);
                Color[] raw;
                using(var stream=new MemoryStream(bytes,false))
                using(var reader=new BinaryReader(stream,Encoding.UTF8))
                {
                    raw=ReadFlag(reader,0,out _);
                    if(stream.Position!=stream.Length)return null;
                }
                if(memorials.Count>=192)
                {
                    var key=memorialOrder.Dequeue();
                    DestroyCachedFlag(memorials[key]);
                    memorials.Remove(key);
                }
                var tex=UploadFlagTexture32(ApplyClothAndFrameTo32(raw));
                var item=new CachedFlag{Tex=tex,Sprite=CreateFlagSprite(tex)};
                if(prior==null)memorialOrder.Enqueue(design);
                else DestroyCachedFlag(prior);
                memorials[design]=item;
                return item.Sprite;
            }
            catch(Exception)
            {
                // No exception from an old design should break the family
                // window. The two native layers remain a separate fallback.
                return null;
            }
        }
    }
}
