using System;
using UnityEngine;
using P=CK3TabletopMod.Fortifications.CitadelPlan;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        // Keep the game's own draw_walls group, camera visibility, world
        // material, pooling, sorting layer and building zoom animation.
        static QuantumSpriteAsset pixelGroup,unitGroup,weaponGroup;
        static readonly System.Collections.Generic.List<int> highBodies=new System.Collections.Generic.List<int>(32),
            highWeapons=new System.Collections.Generic.List<int>(32);
        static readonly System.Collections.Generic.List<LayerOverride> raised=new System.Collections.Generic.List<LayerOverride>(64);
        static void ResetHigh()
        {
            foreach(var item in raised)if(item.Renderer!=null)item.Renderer.sortingOrder=item.Order;
            raised.Clear();highBodies.Clear();highWeapons.Clear();
        }
        static void DrawHigh(QuantumSpriteAsset asset)
        {
            if(deck.Count==0 || Perspective() || asset?.group_system==null)return;
            bool weapon=asset==weaponGroup;
            var indices=weapon?highWeapons:highBodies;
            if(indices.Count==0)return;
            var batch=asset.group_system.getAll();
            foreach(int i in indices)
            {
                if(batch==null || i>=batch.Length || batch[i]==null)continue;
                var r=batch[i].sprite_renderer;
                if(r==null)continue;
                raised.Add(new LayerOverride{Renderer=r,Order=r.sortingOrder});
                r.sortingOrder=weapon?5:4;
            }
        }
        static readonly Sprite[] details=new Sprite[74];
        static readonly float[] standardX=new float[54],standardY=new float[54];
        static int flatSubmissions,worldWalls;
        struct LayerOverride
        {
            internal SpriteRenderer Renderer;
            internal int Order;
        }
        static readonly System.Collections.Generic.List<LayerOverride> trimLayers=new System.Collections.Generic.List<LayerOverride>(64);
        static void RestoreLayers()
        {
            foreach(var change in trimLayers)
                if(change.Renderer!=null)change.Renderer.sortingOrder=change.Order;
            trimLayers.Clear();
        }
        static readonly System.Collections.Generic.Dictionary<int,Sprite> pennants=new System.Collections.Generic.Dictionary<int,Sprite>();
        static void BindPixels()
        {
            var group=AssetManager.quantum_sprites?.get("draw_walls");
            if(group==pixelGroup || group==null)return;
            if(pixelGroup!=null)pixelGroup.draw_call-=DrawPixels;
            pixelGroup=group;
            group.draw_call+=DrawPixels;
            if(unitGroup!=null)unitGroup.draw_call-=DrawHigh;
            if(weaponGroup!=null)weaponGroup.draw_call-=DrawHigh;
            unitGroup=AssetManager.quantum_sprites?.get("draw_units");
            weaponGroup=AssetManager.quantum_sprites?.get("unit_items");
            if(unitGroup!=null)unitGroup.draw_call+=DrawHigh;
            if(weaponGroup!=null)weaponGroup.draw_call+=DrawHigh;
        }
        static void ReleasePixels()
        {
            if(pixelGroup!=null)pixelGroup.draw_call-=DrawPixels;
            if(unitGroup!=null)unitGroup.draw_call-=DrawHigh;
            if(weaponGroup!=null)weaponGroup.draw_call-=DrawHigh;
            unitGroup=weaponGroup=null;ResetHigh();RestoreLayers();pixelGroup=null;worldWalls=flatSubmissions=0;
            foreach(var s in pennants.Values)if(s!=null)
            {
                var tex=s.texture;UnityEngine.Object.Destroy(s);UnityEngine.Object.Destroy(tex);
            }
            pennants.Clear();
            for(int i=0;i<details.Length;i++)
            {
                var s=details[i];if(s==null)continue;
                var t=s.texture;
                UnityEngine.Object.Destroy(s);UnityEngine.Object.Destroy(t);details[i]=null;
            }
        }
        // Original 8-pixel grid for structures without a native equivalent.
        // A single sprite is shared by every city using the same state.
        sealed class PixelArt
        {
            readonly int width,height;
            readonly Color32[] data;
            internal PixelArt(int w,int h){width=w;height=h;data=new Color32[w*h];}
            internal void R(int x,int y,int w,int h,int hex)
            {
                var c=new Color32((byte)(hex>>16),(byte)(hex>>8),(byte)hex,255);
                int limit=Math.Min(width,x+w),top=Math.Min(height,y+h);
                for(int j=Math.Max(0,y);j<top;j++)
                    for(int i=Math.Max(0,x);i<limit;i++)data[j*width+i]=c;
            }
            internal Sprite Finish(int id,float pivot)
            {
                var tex=new Texture2D(width,height,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,
                    wrapMode=TextureWrapMode.Clamp,name="CK3_CityDefence_"+id};
                tex.SetPixels32(data);tex.Apply(false,true);
                var s=Sprite.Create(tex,new Rect(0,0,width,height),new Vector2(.5f,pivot/height),1,0,SpriteMeshType.FullRect);
                s.name=tex.name;return s;
            }
        }
        const int Edge=0x262135,Blue=0x455a72,Stone=0x71869a,Top=0xbac6c7,Light=0xe9e1bf,
            Door=0x86352a,DoorHi=0xc45d38,Wood=0x67342a,Oak=0xbd7743,Sun=0xffcb53;
        const int trimGate=0xc5aa7e;
        static Sprite Standard(int rgb)
        {
            if(pennants.TryGetValue(rgb,out var flag))return flag;
            var a=new PixelArt(9,11);
            a.R(0,0,1,11,Wood);a.R(1,5,7,5,Edge);a.R(1,6,6,4,rgb);
            a.R(2,7,2,2,Sun);a.R(0,10,1,1,Sun);
            flag=a.Finish(88,0);pennants[rgb]=flag;return flag;
        }
        static Sprite Detail(int id)
        {
            Sprite found=details[id];if(found!=null)return found;
            PixelArt a;int pivot=4;
            if(id>=44 && id<54 || id<=9)
            {
                var cut=CitadelCarving.Make(id>=44?id-44:id,id>=44);
                a=new PixelArt(cut.Width,cut.Height);
                for(int i=0;i<cut.Pixels.Length;i++)if(cut.Pixels[i]!=0)
                    a.R(i%cut.Width,i/cut.Width,1,1,cut.Pixels[i]);
                pivot=cut.Pivot;
                standardX[id]=cut.FlagX*.125f;
                standardY[id]=(cut.FlagY-cut.Pivot)*.125f;
            }
            else if(id==42 || id==43)
            {
                a=new PixelArt(10,10);pivot=5;
                a.R(0,0,10,10,Edge);
                a.R(1,1,8,8,Oak);
                for(int j=1;j<9;j+=2)
                {
                    if(id==42)a.R(j,1,1,8,Wood);
                    else a.R(1,j,8,1,Wood);
                }
                for(int j=0;j<=9;j+=9)
                {
                    if(id==42)a.R(0,j,10,1,trimGate);else a.R(j,0,1,10,trimGate);
                }
                if(id==42)
                {
                    a.R(0,1,10,1,0x67442e);a.R(0,8,10,1,0x67442e);
                    a.R(0,9,10,1,0xb6966a);a.R(0,0,10,1,0x5c3e30);
                }
                else
                {
                    a.R(1,0,1,10,0x67442e);a.R(8,0,1,10,0x67442e);
                    a.R(0,0,1,10,0xb6966a);a.R(9,0,1,10,0x5c3e30);
                }
                a.R(0,0,2,2,Wood);a.R(8,8,2,2,Wood);a.R(0,1,2,1,0xe6c48c);a.R(8,9,2,1,0xe6c48c);
            }
            else if(id>=62)
            {
                int stage=1+(id-62)/4,dir=(id-62)%4;
                bool vertical=(dir&1)!=0;
                a=new PixelArt(vertical?12:8,vertical?8:16);
                if(!vertical)
                {
                    a.R(0,7,8,6,Edge);a.R(0,8,8,4,0x746c67);
                    a.R(0,10,8,2,trimGate);a.R(0,12,8,1,0xe1cbaa);
                    for(int j=0;j<8;j+=3)
                    {
                        if(stage<3)a.R(j,2+stage*2,1,7-stage*2,0x313948);
                        a.R(j,10,2,2,Stone);
                    }
                    a.R(0,5+stage,8,1,0x353746);a.R(2,8,4,1,0x77d8b5);
                }
                else
                {
                    a.R(0,0,12,1,0x413742);a.R(0,7,12,1,0x413742);
                    int width=4-stage;
                    for(int j=1;j<12;j+=3)
                    {
                        a.R(j,0,1,width,0x465361);a.R(j,8-width,1,width,0x465361);
                    }
                    a.R(4,0,4,8,0x776d63);a.R(4,0,1,8,0xe1cbaa);
                    a.R(5,3,2,2,0x77d8b5);
                }
            }
            else if(id>=18)
            {
                bool rear=id>=54;
                bool burnt=(id>=34 && id<42) || id>=58;
                int which=rear?18+((id-54)&3):burnt?id-16:id;
                if(which<26)
                {
                    bool side=which>=22;
                    int variety=(which-18)&3;
                    int brick=burnt?0x695649:0x79797a;
                    int dark=burnt?0x483f3e:0x4f535f;
                    int trim=burnt?0x9a805c:0xc0bcaf;
                    int paving=burnt?0x78634e:0x999890;
                    if(!side)
                    {
                        // All walk surfaces lie 8 px above the foot. A tile
                        // extends four pixels towards and away from camera.
                        a=new PixelArt(8,19);
                        a.R(0,0,8,9,0x37333b);
                        a.R(0,1,8,7,dark);
                        for(int row=0;row<3;row++)
                        for(int u=-1;u<3;u++)
                        {
                            int at=4*u+(row%2)*2;
                            a.R(at,2*row+2,4,1,brick);
                            a.R(at,2*row+1,3,1,(variety+row+u)%4==0?0x888682:brick);
                        }
                        if(!rear && variety==1)
                        {
                            a.R(2,3,3,1,paving);a.R(3,4,1,3,Edge);a.R(2,6,3,1,dark);
                        }
                        if(variety==0)
                        {
                            a.R(0,0,2,7,dark);
                            a.R(0,1,1,6,paving);
                            a.R(0,2,2,1,brick);
                        }
                        if(rear && variety==2)
                        {
                            a.R(1,3,6,4,dark);a.R(2,3,4,3,0x464048);
                            a.R(1,1,6,2,brick);a.R(1,5,1,2,trim);
                        }
                        a.R(0,7,8,1,0x48464b);
                        a.R(0,8,8,8,paving);
                        a.R(0,9,8,1,dark);a.R(0,10,8,1,brick);
                        a.R(variety%2==0?0:3,12,4,1,brick);
                        a.R(0,14,8,1,0x55525c);a.R(0,15,8,1,trim);
                        a.R(0,8,8,1,trim);
                        for(int r=0;r<2;r++)
                        {
                            if(burnt && r==0)continue;
                            int m=4*r;
                            a.R(m,9,3,2,dark);a.R(m,10,2,1,trim);
                            a.R(m,15,3,3,dark);a.R(m,16,2,1,brick);a.R(m,17,2,1,trim);
                        }
                        if(burnt){a.R(1,2,2,3,Edge);a.R(2,5,2,2,Edge);a.R(1,7,1,3,Edge);}
                    }
                    else
                    {
                        // In the plan view the vertical curtain's front
                        // face is hidden. Show only the top and its margins.
                        a=new PixelArt(10,8);
                        a.R(0,0,10,8,dark);
                        a.R(2,0,6,8,paving);
                        a.R(3,(variety&1)*3+1,3,1,brick);
                        for(int k=0;k<2;k++)
                        {
                            int u=k==0?0:8;
                            for(int j=0;j<8;j+=4)
                            {
                                a.R(u,j,2,3,brick);
                                if(!burnt || j!=0)a.R(u,j+1,2,2,k==0?trim:0xaea99b);
                            }
                        }
                        if(burnt){a.R(2,2,4,1,Edge);a.R(5,3,3,2,Edge);}
                    }
                }
                else if(which<30)
                {
                    // Stone lintel and a grated water opening, no solid base.
                    bool side=(which&1)!=0;
                    a=new PixelArt(side?12:8,side?8:16);
                    if(!side)
                    {
                        a.R(0,7,8,6,Edge);a.R(0,8,8,4,0x746c67);
                        a.R(0,10,8,2,trimGate);a.R(0,12,8,1,0xe1cbaa);
                        for(int j=0;j<8;j+=3){a.R(j,2,1,7,0x313948);a.R(j,10,2,2,Stone);}
                        a.R(0,4,8,1,0x353746);a.R(2,6,4,1,0xb6a78b);
                    }
                    else
                    {
                        a.R(0,0,12,1,0x413742);a.R(0,7,12,1,0x413742);
                        for(int j=1;j<12;j+=3)a.R(j,0,1,8,0x465361);
                        a.R(4,0,4,8,0x776d63);a.R(4,0,1,8,0xe1cbaa);
                    }
                }
                else
                {
                    int d=which-30;
                    if((d&1)==0)
                    {
                        // The far ramp runs towards camera and looks long;
                        // the near ramp runs away and is foreshortened.
                        bool far=d==P.North;
                        a=new PixelArt(8,far?32:26);pivot=far?24:0;
                        int start=far?0:8,length=far?32:16;
                        a.R(0,start,8,length,0x504b4a);
                        a.R(1,start,6,length,0x8b8173);
                        for(int j=0;j<8;j++)
                        {
                            int v=start+j*(far?4:2);
                            if(far)a.R(1,v+1,6,1,0x665e59);
                            a.R(1,v+(far?3:1),6,1,0xc6b9a4);
                        }
                    }
                    else
                    {
                        // A run on X still climbs upwards on screen.
                        a=new PixelArt(20,17);pivot=4;
                        for(int j=0;j<8;j++)
                        {
                            int run=j*20/8,wide=(j+1)*20/8-run;
                            int u=d==P.East?run:20-run-wide;
                            a.R(u,0,wide,9+j,0x504b4a);
                            if(j>0)a.R(u,1,wide,j,0x746e69);
                            a.R(u,2+j,wide,6,0xb9aa94);
                            a.R(u+(d==P.East?wide-1:0),2+j,1,6,0x887968);
                            a.R(u,8+j,wide,1,trimGate);
                        }
                    }
                }
            }
            else if(id==10 || id==11)
            {
                a=new PixelArt(8,13);
                for(int x=1;x<8;x+=5){a.R(x,1,1,11,Wood);a.R(x,9,1,3,Oak);}
                for(int y=3;y<11;y+=5){a.R(0,y,8,2,Wood);a.R(0,y+1,8,1,Oak);}
                for(int i=1;i<=5;i++)a.R(i,i+2,1,1,Sun);
                if(id==11){a.R(0,1,8,5,Blue);a.R(0,4,8,2,Stone);}
            }
            else if(id==12)
            {
                a=new PixelArt(8,10);a.R(0,2,8,2,Edge);a.R(1,4,3,2,Stone);a.R(5,3,2,2,Top);a.R(2,5,2,1,Top);
            }
            else if(id==13)
            {
                a=new PixelArt(8,8);a.R(1,3,6,1,Wood);a.R(2,4,4,1,Sun);
            }
            else if(id==14)
            {
                a=new PixelArt(8,15);a.R(0,1,8,10,Edge);a.R(0,2,8,8,Blue);a.R(0,3,7,2,Stone);a.R(2,6,6,2,Stone);
                a.R(0,9,8,2,Top);a.R(1,11,5,3,Edge);a.R(2,11,3,2,Light);
            }
            else if(id==15 || id==16)
            {
                int w=id==15?16:26;
                a=new PixelArt(w,19);pivot=8;
                a.R(3,1,w-6,16,Edge);a.R(4,2,w-8,13,Wood);a.R(1,5,w-2,11,Edge);
                for(int y=6;y<16;y+=2)a.R(2,y,w-4,1,Oak);
                for(int x=4;x<w-2;x+=w-9)a.R(x,4,2,13,Blue);
                a.R(0,8,w,3,Stone);a.R(w/2-2,0,4,6,Blue);a.R(w/2-1,0,2,2,Top);
            }
            else
            {
                a=new PixelArt(9,11);pivot=0;
                a.R(0,0,1,11,Wood);a.R(1,5,7,5,Edge);a.R(1,6,6,4,0xb73328);a.R(2,7,2,2,Sun);
            }
            return details[id]=a.Finish(id,pivot);
        }
        static void Put(QuantumSpriteAsset pool,Sprite sprite,Vector3 at,float scale,Material mat,int order=0)
        {
            if(sprite==null)return;
            var next=pool.group_system.getNext();
            next.setSprite(sprite);next.setPosOnly(ref at);next.setScale(scale,scale);next.setSharedMat(mat);
            if(order!=0)
            {
                var r=next.sprite_renderer;
                trimLayers.Add(new LayerOverride{Renderer=r,Order=r.sortingOrder});
                r.sortingOrder+=order;
            }
            flatSubmissions++;
        }
        static void DrawPixels(QuantumSpriteAsset pool)
        {
            // The native pool recycles renderers. Return all our temporary
            // sorting changes before this frame is submitted to Unity.
            RestoreLayers();
            flatSubmissions=worldWalls=0;
            if(!Present || Perspective() || CK3MapReplaySystem.IsReplaying || World.world==null ||
                pool?.group_system==null || PaperMapRenderer.ShouldHide2DEntitiesForPaperMap && TabletopConfig.Enabled)return;
            var w=World.world;
            var mat=LibraryMaterials.instance.mat_world_object;
            float unit=w.quality_changer.getTweenBuildingsValue();
            if(unit<.01f || mat==null)return;
            var view=w.move_camera._visible_bounds;
            foreach(var f in forts)
            {
                var p=f.Plan;
                if(p.X+26<view.xMin || p.Y+26<view.yMin || p.X-26>view.xMax || p.Y-26>view.yMax)continue;
                foreach(var seg in p.Parts)
                {
                    if(!p.Visible(seg))continue;
                    for(int j=0;j<seg.Length;j++)
                    {
                        int k=seg.At(j);
                        if(p.Retained(k))continue;
                        var tile=Tile(p,k);
                        if(tile?.zone==null || !tile.zone.visible)continue;
                        var at=tile.posV3;
                        at.z=Mathf.Repeat(at.x*.0001f,.1f);
                        int kind;
                        if(seg.Broken)kind=12;
                        else if(!seg.Done)kind=seg.Work==0?13:seg.Work*2<seg.Cost?10:11;
                        else if(seg.Gate)
                        {
                            if(j!=1)continue;
                            kind=(f.East?0:5)+((seg.Side&1)==0?0:2)+(p.Closed[seg.Side]?1:0);
                            if(seg.Side==P.North || seg.Side==P.West)kind+=44;
                            at.z-=.11f;
                        }
                        else if(p.Tower(k))
                        {
                            kind=(f.East?4:9)+(p.Edge(k-P.W)?44:0);at.z-=.08f;
                        }
                        else
                        {
                            int d=p.Corner(k)?(p.Inside(k+P.W)?P.South:P.North):seg.Side;
                            int along=(d&1)==0?tile.x:tile.y;
                            kind=p.WaterGate(k)?(p.Opening(k)==0?26+d:62+4*(p.Opening(k)-1)+d):18+4*(d&1)+(along&3)+(seg.Health<seg.Max/2?16:0);
                            if(d==P.North && !p.WaterGate(k))kind=54+(along&3)+(seg.Health<seg.Max/2?4:0);
                            if((d&1)!=0)at.y+=unit;
                            worldWalls++;
                        }
                        bool tower=kind<10 || kind>=44 && kind<54;
                        Put(pool,Detail(kind),at,unit*.125f,mat,tower?2:0);
                        if(tower)
                        {
                            at.x+=unit*standardX[kind];at.y+=unit*standardY[kind];at.z-=.05f;
                            Put(pool,Standard(f.Color),at,unit*.125f,mat,3);
                            if(seg.Gate)
                            {
                                int step=(seg.Side&1)==0?1:P.W;
                                for(int sign=-1;sign<=1;sign+=2)
                                {
                                    int jx=k+sign*p.StairOffset(seg.Side,sign)*step;
                                    if(!p.StairClear(jx,seg.Side) || !p.Pass(jx-P.Steps[seg.Side]) || !p.Pass(jx-2*P.Steps[seg.Side]) ||
                                       !p.Pass(jx-3*P.Steps[seg.Side]))continue;
                                    var stair=Tile(p,jx).posV3;stair.z=-.03f;
                                    if((seg.Side&1)!=0)stair.x-=P.DX[seg.Side]*1.75f*unit;
                                    Put(pool,Detail(30+seg.Side),stair,unit*.125f,mat,1);
                                }
                            }
                        }
                    }
                }
                if(p.Bridges>0)
                foreach(int k in p.Streets)
                {
                    if((p.Land[k]&(P.Bridge|P.Road))!=(P.Bridge|P.Road))continue;
                    var t=Tile(p,k);
                    if(t?.zone==null || !t.zone.visible || !(t.Type.road || Deck(t)))continue;
                    var pt=t.posV3;pt.z=-.065f;
                    bool along=p.OnStreet(k-1) && p.OnStreet(k+1);
                    Put(pool,Detail(along?42:43),pt,unit*.125f,mat);
                }
                if(f.Ram>=0)
                {
                    int s=f.Ram;
                    var at=Tile(p,p.Gates[s]).posV3;
                    float step=2.32f-.49f*Mathf.Cos((float)(w.getCurWorldTime()%2.35)*2.6737f);
                    at.x+=P.DX[s]*step;at.y+=P.DY[s]*step;at.z=-.17f;
                    Put(pool,Detail(15+(s&1)),at,unit*.125f,mat);
                }
            }
        }
    }
}
