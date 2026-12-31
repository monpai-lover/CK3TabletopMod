using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Page=CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    internal sealed class CK3KinScroll : MonoBehaviour,IBeginDragHandler,IDragHandler,IEndDragHandler,IScrollHandler
    {
        internal CK3KinPanel Panel;
        public void OnBeginDrag(PointerEventData e){e.eligibleForClick=false;e.Use();}
        public void OnDrag(PointerEventData e)
        {
            Panel.Pan(e.delta);
            e.eligibleForClick=false;
            e.Use();
        }
        public void OnEndDrag(PointerEventData e){e.eligibleForClick=false;e.Use();}
        public void OnScroll(PointerEventData e)
        {
            var view=(RectTransform)transform;
            if(e.scrollDelta.y!=0 && RectTransformUtility.ScreenPointToLocalPointInRectangle(view,e.position,e.pressEventCamera,out var v))
                Panel.Zoom(e.scrollDelta.y>0?1.15f:1/1.15f,new Vector2(v.x,-v.y));
            e.Use();
        }
    }

    internal sealed partial class CK3KinPanel
    {
        const float GraphW=864,GraphH=536,CellW=186,CellH=125,NodeW=168,NodeH=86;
        static readonly Vector2 Center=new Vector2(GraphW/2,GraphH/2);
        readonly Dictionary<long,Vector2> points=new Dictionary<long,Vector2>();
        CK3KinLayout layout;
        RectTransform display,layer,details;
        Text zoomText;
        float shownZoom;
        bool shownMap;
        float scale;
        Vector2 origin,lower,upper;
        int segment;
        // At most 220 places on this layer. Keep already visited cards until
        // the layer changes to avoid rebuilding them while panning back.
        readonly HashSet<long> drawnCards=new HashSet<long>();
        bool addOnPan;
        internal RectTransform FocusCard {get;private set;}

        void ShowTree()
        {
            var t=Query.Tree;
            ButtonAt(body,"LocateSelf",L("回到入口","Go to root"),41,127,143,46,()=>Focus(Query.Root),2);
            ButtonAt(body,"LocateFamous",t.Famous<0?L("暂无直系祖先","No known ancestors"):L("最有名的祖先","Most famous"),
                193,127,189,46,t.Famous<0?null:(UnityAction)(()=>Focus(t.Famous)));
            ButtonAt(body,"LocatePower",t.Nearby<0?L("暂无权贵记录","No office known"):L("最近的权贵祖先","Nearest noble"),
                391,127,212,46,t.Nearby<0?null:(UnityAction)(()=>Focus(t.Nearby)));
            ButtonAt(body,"ZoomOut","−",627,127,47,46,()=>Zoom(1/1.2f,Center),0,24);
            shownZoom=-1;
            zoomText=Label(body,"",675,127,73,46,17,Ink,TextAnchor.MiddleCenter,true);
            ButtonAt(body,"ZoomIn","+",748,127,47,46,()=>Zoom(1.2f,Center),0,24);
            ButtonAt(body,"FitTree",L("全览","Fit"),805,127,100,46,FitAll);
            display=Box(body,"PedigreeViewport",41,186,GraphW,GraphH,new Color32(225,210,176,255),true);
            Grain(display,.78f,true);
            display.gameObject.AddComponent<RectMask2D>();
            display.gameObject.AddComponent<CK3KinScroll>().Panel=this;
            Frame(body,37,182,GraphW+8,GraphH+8);
            Recenter();
        }

        void Recenter()
        {
            overview=null;
            var family=Query.Tree;
            layout=new CK3KinLayout(family,family.Depth.ContainsKey(Selected)?Selected:Query.Root,140);
            points.Clear();
            foreach(var p in layout.Nodes.Values)
                points[p.Id]=new Vector2((float)p.LocalX*CellW,p.Row*CellH);
            if(Query.Mate>=0)points[Query.Mate]=new Vector2(CellW,0);
            for(int i=0;i<Query.Children.Count;i++)
                points[Query.Children[i]]=new Vector2((i-(Query.Children.Count-1)*.5f)*CellW,CellH);
            lower=upper=Vector2.zero;
            foreach(var p in points.Values){lower=Vector2.Min(lower,p);upper=Vector2.Max(upper,p);}
            if(!points.ContainsKey(Selected))Selected=Query.Root;
            Query.Select(Selected);
            scale=points.Count>=7?.87f:1.02f;
            origin=Center-points[Selected]*scale;
            if(restoreTree.HasValue && restoreTree.Value.Person==Selected)
            {
                var b=restoreTree.Value;
                if(b.Map)ShowOverview();
                scale=b.Scale;
                origin=b.Position;
            }
            if(overview==null)Redraw();else MoveLayer();
            SidePanel();
        }

        CK3KinLayout.Overview overview;

        void ShowOverview()
        {
            Remove(layer);
            drawnCards.Clear();
            addOnPan=false;
            layer=Area(display,"Overview",0,0,GraphW,GraphH);
            guides=null;
            overview=new CK3KinLayout.Overview(layout,Query.Root,Selected,Query.Mate,Query.Children,GraphW,GraphH);
            FocusCard=null;
            origin=Vector2.zero;
            scale=1f;
            shownMap=true;shownZoom=scale;
            zoomText.text=L("缩略","Map");
            var marks=overview.Marks;
            void Route(long a,long b,bool active)
            {
                var p=marks[a];var q=marks[b];
                var color=active?Red:Bronze;
                float w=active?2.8f:1.35f,mid=(p.Y+q.Y)*.5f;
                if(p.Y==q.Y)mid=p.Y-p.H*.5f-4;
                Box(layer,"From",p.X-w*.5f,Mathf.Min(p.Y,mid),w,Mathf.Abs(p.Y-mid)+.8f,color);
                Box(layer,"Relation",Mathf.Min(p.X,q.X)-w*.5f,mid-w*.5f,Mathf.Abs(q.X-p.X)+w,w,color);
                Box(layer,"To",q.X-w*.5f,Mathf.Min(q.Y,mid),w,Mathf.Abs(q.Y-mid)+.8f,color);
            }
            for(int pass=0;pass<2;pass++)
                foreach(var line in overview.Links)
                    if(line.Active==(pass==1))Route(line.Parent,line.Child,line.Active);
            if(Query.Mate>=0)
            {
                var root=marks[Query.Root];
                float len=marks[Query.Mate].X-root.X;
                Box(layer,"Marriage",root.X,root.Y-1,len,2,Red);
            }
            foreach(long id in Query.Children)
            {
                var child=Query.Get(id).Person;
                if(Query.Mate>=0 && (child.A==Query.Mate || child.B==Query.Mate))Route(Query.Mate,id,false);
                Route(Query.Root,id,id==Selected);
            }
            // Draw the guide rules behind the central marks and their sex icons.
            if(overview.Compressed)PathGuide(Query.Tree);
            foreach(var mark in marks.Values)Mark(mark);
            // Keep callouts outside the nodes and buttons, and only where
            // there is enough negative space to read a complete name.
            Rect earlier=default;
            void PointOut(long id,string role,Color accent)
            {
                if(!marks.TryGetValue(id,out var m) || m.W>60 || m.H<7)return;
                const float w=158,h=28;
                if(m.Y<h*.5f+6 || m.Y+h*.5f+6>GraphH)return;
                for(int sign=-1;sign<=1;sign+=2)
                {
                    float x=m.X+sign*(m.W*.5f+12)+(sign<0?-w:0);
                    var r=new Rect(x,m.Y-h*.5f,w,h);
                    if(r.xMin<6 || r.xMax>GraphW-6 || r.Overlaps(earlier))continue;
                    bool free=true;
                    foreach(var q in marks.Values)
                    {
                        if(q.Id==id)continue;
                        float edge=sign>0?r.xMax:m.X;
                        float start=sign>0?m.X:r.xMin;
                        if(Math.Abs(q.Y-m.Y)<(h+q.H)*.5f+5 && q.X+q.W*.5f>start-4 && q.X-q.W*.5f<edge+4)
                        {free=false;break;}
                    }
                    if(!free)continue;
                    earlier=r;
                    float line=sign>0?m.X+m.W*.5f:x+w;
                    Box(layer,"Pointer",line,m.Y-.8f,12,1.6f,accent);
                    var label=Box(layer,"Jump_"+id,x,r.yMin,w,h,accent,true);
                    Label(label,role+"  "+Query.Get(id).Name,5,0,w-10,h,15,Milk,TextAnchor.MiddleCenter,true);
                    Tap(label,()=>Focus(id));
                    return;
                }
                if(!overview.TryHeader(id,GraphW,w,h,out float hx,out float hy) ||
                    new Rect(hx-2,hy-2,w+4,h+6).Overlaps(earlier))return;
                earlier=new Rect(hx,hy,w,h);
                Box(layer,"Pointer",m.X-.8f,hy+h,1.6f,4,accent);
                var heading=Box(layer,"Jump_"+id,hx,hy,w,h,accent,true);
                Label(heading,role+"  "+Query.Get(id).Name,5,0,w-10,h,15,Milk,TextAnchor.MiddleCenter,true);
                Tap(heading,()=>Focus(id));
            }
            var family=Query.Tree;
            if(overview.Compressed)return;
            PointOut(family.Famous,L("名祖","Fame"),family.Famous==Selected?Red:Green);
            if(family.Nearby!=family.Famous)
                PointOut(family.Nearby,L("权贵","Office"),family.Nearby==Selected?Red:Green);
        }

        List<CK3KinLayout.Overview.PathLabel> guides;

        void PathGuide(CK3Pedigree family)
        {
            guides=overview.PathLabels(layout,family.Famous,family.Nearby,GraphW,GraphH);
            foreach(var item in guides)
            {
                long id=item.Id;
                bool left=item.X<Center.x, focus=id==Selected;
                bool famous=id==family.Famous, noble=id==family.Nearby;
                var card=Query.Get(id);
                var tone=focus?Red:famous || noble?Green:Bronze;
                float edge=left?item.X+item.W:item.X,turn=Center.x+(left?-24:24),mid=item.Y+item.H/2;
                Box(layer,"IndexPointer",Math.Min(Center.x,turn),item.AnchorY-1,25,2,tone);
                Box(layer,"IndexTurn",turn-1,Math.Min(mid,item.AnchorY)-1,2,Math.Abs(item.AnchorY-mid)+2,tone);
                Box(layer,"IndexRule",Math.Min(turn,edge),mid-1,Math.Abs(turn-edge)+1,2,tone);
                var tag=Box(layer,"PathIndex_"+id,item.X,item.Y,item.W,item.H,tone,true);
                bool dark=focus || famous || noble;
                if(!dark)Box(tag,"IndexPaper",1.5f,1.5f,item.W-3,item.H-3,Milk);
                SexIcon(tag,card,6,6.5f,20,dark);
                string title=famous?L("名祖","Fame"):noble?L("权贵","Office"):L("上","Up");
                string branch=title+" "+item.Depth+L(" 代","");
                Label(tag,branch,31,1,94,item.H-2,16,dark?Gold:Dim,TextAnchor.MiddleLeft,true);
                Label(tag,card.Name,128,1,item.W-134,item.H-2,18,dark?Milk:Ink,TextAnchor.MiddleCenter,true);
                Tap(tag,()=>Focus(id));
            }
        }

        void Mark(CK3KinLayout.Overview.Mark p)
        {
            long id=p.Id;
            bool focus=id==Selected, main=id==Query.Root, path=layout.Path.Contains(id);
            bool notable=id==Query.Tree.Nearby || id==Query.Tree.Famous;
            var color=focus?Red:main?Green:path?Red:notable?Green:Bronze;
            float w=p.W,h=p.H;
            bool text=w>=61 && h>=22;
            var r=Box(layer,"FamilyPerson_"+id,p.X-w*.5f,p.Y-h*.5f,w,h,color,true);
            if(focus)FocusCard=r;
            if(w>=6 && h>=6)
            {
                float border=!text?(focus?1.65f:1.05f):(main || focus || path)?2:1.35f;
                Box(r,"Mark",border,border,w-border*2,h-border*2,
                    focus?(text?Red:Milk):main?(text?Green:Milk):notable?Gold:path?(Color)new Color32(242,193,151,255):Milk);
            }
            var card=Query.Get(id);
            if(text)
            {
                float left=4;
                if(w>109 && h>=31)
                {
                    Picture(r,card,23,3,h-6,h-6);
                    left=h+20;
                }
                float sex=Mathf.Min(18,h-6);
                // Keep the native red and blue sprites legible against the two dark fills.
                SexIcon(r,card,4,(h-sex)*.5f,sex,focus || main);
                left=Mathf.Max(sex+6,left);
                float split=h>=34 && w-left>55?h*.55f:h-1;
                Label(r,card.Name,left,1,w-left-3,split-1,16,focus || main?Milk:Ink,TextAnchor.MiddleCenter,true);
                if(split<h-1)
                    Label(r,Query.Relationship(id),left,split-1,w-left-3,h-split,13,focus || main?Gold:Dim,TextAnchor.MiddleCenter);
            }
            else
            {
                float s=Mathf.Min(w,h)*.89f;
                SexIcon(r,card,(w-s)*.5f,(h-s)*.5f,s,(focus || main) && s>=10);
            }
            Tap(r,()=>Focus(id));
        }

        void FitAll()
        {
            var size=upper-lower+new Vector2(NodeW+40,NodeH+32);
            float fit=Mathf.Min(GraphW/size.x,GraphH/size.y);
            if(fit<.50f || points.Count>220)
            {
                if(overview==null)ShowOverview();
                else { origin=Vector2.zero;scale=1f;MoveLayer(); }
                return;
            }
            scale=Mathf.Min(fit,1.22f);
            origin=Center-(lower+upper)*(.5f*scale);
            MoveLayer();
        }

        internal void Pan(Vector2 pixels)
        {
            if(layer==null)return;
            origin+=new Vector2(pixels.x,-pixels.y)/GetComponent<Canvas>().scaleFactor;
            MoveLayer();
        }

        internal void Zoom(float factor,Vector2 pointer)
        {
            if(layer==null || !(factor>0))return;
            var local=(pointer-origin)/scale;
            float requested=scale*factor;
            // The compressed rows in the overview do not share a single
            // affine transform with the detail layout. Anchor the closest
            // visible person across that transition without selecting them.
            if(overview!=null && requested>1.01f)
            {
                long id=overview.Nearest(local.x,local.y);
                var mark=overview.Marks[id];
                var anchor=origin+new Vector2(mark.X,mark.Y)*scale;
                if(guides!=null)
                    foreach(var tag in guides)
                        if(local.x>=tag.X && local.x<=tag.X+tag.W && local.y>=tag.Y && local.y<=tag.Y+tag.H)
                        {id=tag.Id;anchor=pointer;break;}
                if(!points.TryGetValue(id,out var point))return;
                overview=null;
                scale=.52f;
                origin=anchor-point*scale;
                Redraw();
                return;
            }
            if(overview==null && requested<.45f &&
                (points.Count>220 || Mathf.Min(GraphW/(upper.x-lower.x+NodeW+40),GraphH/(upper.y-lower.y+NodeH+32))<.50f))
            {
                long id=Selected;
                float best=float.MaxValue;
                var oldOrigin=origin;
                float oldScale=scale;
                ShowOverview();
                foreach(var pair in overview.Marks)
                {
                    float distance=(points[pair.Key]-local).sqrMagnitude;
                    if(distance<best){best=distance;id=pair.Key;}
                }
                var anchor=oldOrigin+points[id]*oldScale;
                if(overview.Marks.TryGetValue(id,out var mark))origin=anchor-new Vector2(mark.X,mark.Y);
                MoveLayer();
                return;
            }
            scale=overview!=null?Mathf.Clamp(requested,.45f,1f):Mathf.Clamp(requested,.45f,1.75f);
            origin=pointer-local*scale;
            MoveLayer();
        }

        int VisibleRow(){return Mathf.RoundToInt((Center.y-origin.y)/(CellH*scale));}
        void MoveLayer()
        {
            // Panning is unconstrained, including in the compact overview.
            // Fit and Home remain accessible even if every node is off-screen.
            if(overview==null && points.Count>220 && Math.Abs(VisibleRow()-segment)>5){Redraw();return;}
            if(addOnPan)
            {
                var center=(Center-origin)/scale;
                foreach(var pair in points)
                {
                    if(drawnCards.Contains(pair.Key))continue;
                    var delta=pair.Value-center;
                    if(!CK3KinLayout.ShowCard(delta.x,delta.y,scale,
                        pair.Key==Selected || pair.Key==Query.Root || layout.Path.Contains(pair.Key)))continue;
                    Node(pair.Key,pair.Value);
                    drawnCards.Add(pair.Key);
                }
                if(drawnCards.Count==points.Count)addOnPan=false;
            }
            layer.localScale=new Vector3(scale,scale,1);
            layer.anchoredPosition=new Vector2(origin.x,-origin.y);
            if(shownZoom!=scale || shownMap!=(overview!=null))
            {
                shownZoom=scale;
                shownMap=overview!=null;
                zoomText.text=shownMap?L("缩略","Map"):Mathf.RoundToInt(scale*100)+"%";
            }
        }
        bool InSegment(Vector2 p){return points.Count<=220 || Math.Abs(p.y/CellH-segment)<=18;}

        void Redraw()
        {
            Remove(layer);
            layer=Area(display,"Generations",0,0,GraphW,GraphH);
            segment=VisibleRow();
            FocusCard=null;
            for(int pass=0;pass<2;pass++)
            {
                foreach(var l in layout.Lines)
                {
                    if(l.Active!=(pass==1))continue;
                    Connect(points[l.Parent],points[l.Child],l.Active);
                }
            }
            if(Query.Mate>=0 && InSegment(Vector2.zero))
                for(int i=-1;i<=1;i+=2)
                    Box(layer,"Marriage",NodeW/2,i*3,CellW-NodeW,2,Red);
            foreach(long id in Query.Children)
            {
                Connect(Vector2.zero,points[id],id==Selected);
                var c=Query.Get(id).Person;
                if(Query.Mate>=0 && (c.A==Query.Mate || c.B==Query.Mate))
                    Connect(points[Query.Mate],points[id],false);
            }
            if(Query.Tree.People.Count==1)
                Label(layer,L("尚无可核对的双亲记录","No recorded parents available"),-200,-123,400,46,20,Dim,TextAnchor.MiddleCenter);
            drawnCards.Clear();
            addOnPan=points.Count>32 && points.Count<=220;
            if(!addOnPan)
                foreach(var p in points)
                    if(InSegment(p.Value))Node(p.Key,p.Value);
            MoveLayer();
        }

        void Connect(Vector2 p,Vector2 q,bool on)
        {
            if(!InSegment(p) && !InSegment(q) && (p.y-segment*CellH)*(q.y-segment*CellH)>0)return;
            var color=on?Red:Bronze;
            float w=on?4:2;
            float sign=p.y<=q.y?1:-1;
            float start=p.y+sign*NodeH*.5f,end=q.y-sign*NodeH*.5f;
            if(layout.Folded && q.y<=-2*CellH && q.y-p.y==CellH)
            {
                // The midpoint of neighboring elbow connectors would
                // overlap. Keep the two short stems on each card and
                // separate their arms throughout the space between rows.
                const float stem=5;
                Box(layer,"From",p.x-w*.5f,start,w,stem+1,color);
                Box(layer,"To",q.x-w*.5f,end-stem-1,w,stem+1,color);
                float dx=q.x-p.x,dy=end-start-2*stem;
                var arm=Box(layer,"Relation",(p.x+q.x)*.5f,(start+end)*.5f,
                    Mathf.Sqrt(dx*dx+dy*dy)+1,w,color);
                arm.pivot=Middle;
                arm.localRotation=Quaternion.Euler(0,0,-Mathf.Atan2(dy,dx)*Mathf.Rad2Deg);
                return;
            }
            float mid=(start+end)*.5f;
            if(p.y==q.y){start=end=p.y-NodeH*.5f;mid=start-13;}
            Box(layer,"From",p.x-w*.5f,Mathf.Min(start,mid),w,Mathf.Abs(start-mid)+1,color);
            Box(layer,"Relation",Mathf.Min(p.x,q.x)-w*.5f,mid-w*.5f,Mathf.Abs(q.x-p.x)+w,w,color);
            Box(layer,"To",q.x-w*.5f,Mathf.Min(end,mid),w,Mathf.Abs(end-mid)+1,color);
        }

        static void SexIcon(RectTransform parent,CK3KinQuery.Card record,float x,float y,float size,bool plate)
        {
            int sex=record.Person.Sex;
            if(plate)
            {
                Box(parent,"SexRim",x-1,y-1,size+2,size+2,Bronze);
                Box(parent,"SexPaper",x,y,size,size,Milk);
                x+=1;y+=1;size-=2;
            }
            bool man=sex==(int)ActorSex.Male;
            Sprite sprite=man || sex==(int)ActorSex.Female?
                SpriteTextureLoader.getSprite(man?"ui/icons/IconMale":"ui/icons/IconFemale"):null;
            if(sprite!=null)
            {
                var rect=Area(parent,"SexIcon",x,y,size,size);
                Paint(rect,Color.white,false,sprite).preserveAspect=true;
            }
            else Label(parent,"?",x,y,size,size,16,Dim,TextAnchor.MiddleCenter,true).name="SexUnknown";
        }

        static Color32 FlagColor(uint rgba)
        {
            return new Color32((byte)(rgba>>24),(byte)(rgba>>16),(byte)(rgba>>8),(byte)rgba);
        }

        // Use the native two-layer flag without a draggable KingdomBanner:
        // the whole card remains one family navigation target, even for an
        // extinct country which has no selectable in-world object.
        static Text FlagName(RectTransform parent,KinCountry country,string value,float x,float y,float w,float h,
            int fontSize,Color tint,TextAnchor align,bool bold=false)
        {
            // Keep each row a single navigation target. Use the same 3:2
            // national flag as the kingdom screen when this mod supplies it.
            var banner=CK3NationalFlagSystem.FamilyFlag(in country);
            if(banner!=null)
            {
                float height=Mathf.Min(26,h-4);
                float width=height*1.5f;
                float gap=width+4;
                var name=Label(parent,value,x+gap,y,w-gap,h,fontSize,tint,align,bold);
                float length=Mathf.Min(w-gap,Mathf.Ceil(name.preferredWidth)+3);
                float extra=w-gap-length;
                float start=x+(align==TextAnchor.MiddleRight?extra:align==TextAnchor.MiddleCenter?extra*.5f:0);
                name.rectTransform.sizeDelta=new Vector2(length,h);
                name.rectTransform.anchoredPosition=new Vector2(start+gap,-y);
                float top=y+(h-height)*.5f;
                Paint(Area(parent,"CountryFlag",start,top,width,height),Color.white,false,banner).preserveAspect=true;
                return name;
            }
            string flag=CK3KinRegister.ReadBanner(in country);
            if(KinBanner.Split(flag,out var cloth,out var emblem,out uint ground,out uint ink))
            {
                Sprite bg=SpriteTextureLoader.getSprite(cloth),icon=SpriteTextureLoader.getSprite(emblem);
                if(bg!=null && icon!=null)
                {
                    float side=Mathf.Min(h-2,28),gap=side+3;
                    var name=Label(parent,value,x+gap,y,w-gap,h,fontSize,tint,align,bold);
                    float width=Mathf.Min(w-gap,Mathf.Ceil(name.preferredWidth)+3);
                    float leftover=w-gap-width;
                    float start=x+(align==TextAnchor.MiddleRight?leftover:align==TextAnchor.MiddleCenter?leftover*.5f:0);
                    name.rectTransform.sizeDelta=new Vector2(width,h);
                    name.rectTransform.anchoredPosition=new Vector2(start+gap,-y);
                    float top=y+(h-side)*.5f;
                    Paint(Area(parent,"CountryCloth",start,top,side,side),FlagColor(ground),false,bg).preserveAspect=true;
                    Paint(Area(parent,"CountryEmblem",start,top,side,side),FlagColor(ink),false,icon).preserveAspect=true;
                    return name;
                }
            }
            return Label(parent,value,x,y,w,h,fontSize,tint,align,bold);
        }

        static void Picture(RectTransform parent,CK3KinQuery.Card person,float x,float y,float w,float h)
        {
            var pic=Box(parent,"Portrait",x,y,w,h,person.Living?new Color32(222,203,159,255):new Color32(212,201,180,255));
            var sprite=person.Portrait();
            if(sprite!=null)Paint(Area(pic,"Sprite",3,3,w-6,h-6),Color.white,false,sprite).preserveAspect=true;
            else Label(pic,L("人","?"),0,0,w,h,23,Dim,TextAnchor.MiddleCenter,true);
        }

        void Node(long id,Vector2 p)
        {
            bool focus=id==Selected;
            var record=Query.Get(id);
            Color outer=focus?Red:id==Query.Root?Green:layout.Path.Contains(id)?Red:Bronze;
            var r=Box(layer,"FamilyPerson_"+id,p.x-NodeW/2,p.y-NodeH/2,NodeW,NodeH,outer,true);
            if(focus)FocusCard=r;
            var inner=Box(r,"Card",3,3,NodeW-6,NodeH-6,focus?Red:record.Living?Milk:Page.ColBookPaperWarm);
            var click=Tap(r,()=>Focus(id));
            click.targetGraphic=inner.GetComponent<Image>();
            var colors=click.colors;
            colors.highlightedColor=colors.selectedColor=new Color(1,.90f,.71f,1);
            click.colors=colors;
            Picture(inner,record,7,11,43,58);
            SexIcon(inner,record,30,54,20,true);
            var name=record.Name;
            if(name.Length>=8 && name.IndexOf('·')>0)name=name.Replace("·","\n");
            Label(inner,name,53,1,106,34,17,focus?Milk:Ink,TextAnchor.MiddleCenter,true);
            var tag=Query.Relationship(id);
            if(!record.Living)tag+=" · "+record.Status;
            Label(inner,tag,53,35,105,21,15,focus?Gold:id==Query.Root?Green:Dim,TextAnchor.MiddleCenter,focus).name="Kinship";
            FlagName(inner,record.CountryRecord,record.Country,52,56,107,22,14,focus?Milk:Ink,TextAnchor.MiddleCenter).name="KinCountry";
        }

        void SidePanel()
        {
            Remove(details);
            details=Box(body,"PersonDetails",929,126,350,596,Page.ColBookPaperWarm);
            Grain(details,.53f);
            Frame(details,0,0,350,596);
            var card=Query.Get(Selected);
            var a=card.Person;
            string rel=L("本人   /   称谓参照","Self   /   Reference");
            if(Selected!=Query.Root)rel+=L("    ·    入口为","   ·   Root is ")+Query.Relationship(Query.Root);
            Label(details,rel,24,15,302,34,19,Red,TextAnchor.MiddleLeft,true);
            Picture(details,card,24,62,79,95);
            SexIcon(details,card,78,135,26,true);
            Label(details,card.Name,118,57,210,52,24,Ink,TextAnchor.MiddleLeft,true);
            Label(details,card.Status+"  ·  "+card.Role,119,111,205,32,18,card.Living?Green:Dim,TextAnchor.MiddleLeft,true);
            Box(details,"Rule",24,174,302,1,Bronze);
            string years=a.Year<=0?L("不详","Unknown"):a.Year+L(" 年","")+(a.End>0?" – "+a.End+L(" 年",""):"");
            void Data(int y,string key,string value)
            {
                Label(details,key,24,y,90,28,17,Dim);
                Label(details,value,119,y,206,28,18,Ink,TextAnchor.MiddleRight,true);
            }
            var spelling=card.Spelling;
            bool imported=spelling.Given!=null;
            if(imported && card.Name!=a.Name)
                Label(details,L("存档名  ","Saved  ")+a.Name,119,143,205,27,16,Dim,TextAnchor.MiddleLeft);
            Data(imported?176:179,a.End>0?L("生卒","Lifespan"):L("生年","Born"),years);
            int countryY=imported?205:213;
            Label(details,L("国籍","Nationality"),24,countryY,90,28,17,Dim);
            FlagName(details,card.CountryRecord,card.Country,119,countryY,206,28,18,Ink,TextAnchor.MiddleRight,true).name="CountryDetails";
            Data(imported?234:247,L("民族","Ethnicity"),a.Ethnicity??L("未知","Unknown"));
            if(imported)
            {
                Data(263,L("姓 / 氏","Xing / Shi"),spelling.Xing+"  /  "+spelling.Shi);
                Data(292,L("家族","House"),card.House);
            }
            else Data(281,L("姓氏 / 家族","Line / house"),LineText(a.Id)+"  /  "+card.House);
            Data(imported?321:315,L("个人名望","Renown"),a.Fame+L("    /    战绩 ","    /    Kills ")+a.Kills);
            Box(details,"Rule",24,352,302,1,Bronze);
            bool highest=Selected==Query.Tree.Famous;
            bool tied=highest && Query.Tree.TopCount>1;
            string title=highest && Selected==Query.Tree.Nearby?
                (tied?L("名望并列最高 · 最近权贵","Top tie · Nearest noble"):L("名望最高 · 最近权贵","Top renown · Nearest noble")):
                tied?L("名望并列最高","Tied for highest renown"):
                highest?L("名望最高","Highest renown"):
                Selected==Query.Tree.Nearby?L("最近的权贵祖先","Nearest noble"):L("直系寻根","Trace ancestry");
            Label(details,title,24,362,302,33,18,Red,TextAnchor.MiddleLeft,true);
            string why=L("同分按身份、战绩、代数、编号排序。\n权贵含统治者、领主、族长和贵族。",
                "Ties use rank, kills, generation and ID.\nOffices include rulers, lords and nobles.");
            if(Selected==Query.Tree.Nearby)why=L("先看代数，同辈再比名望与身份。\n已卸任的权贵也计入。",
                "Fewest generations first. Ties use renown, rank and kills. Past offices count.");
            if(tied)
                why=L("共"+Query.Tree.TopCount+"位直系祖先并列。\n按身份、战绩、代数和编号排序。",
                    Query.Tree.TopCount+" ancestors tie for top renown.\nTies use rank, kills, generation and ID.");
            Label(details,why,24,400,302,72,16,Dim,TextAnchor.UpperLeft,false,true).name="RankingHint";
            long id=Selected;
            ButtonAt(details,"FollowSubject",L("从此人查家谱","Trace this person"),24,476,302,44,id==Query.Root?null:
                (UnityAction)(()=>Load(id)),0,18);
            ButtonAt(details,"InspectSubject",card.Living?L("查看人物","Open profile"):L("仅存档案","Archived"),
                24,529,145,44,card.Living?(UnityAction)(()=>Inspect(id)):null,card.Living?2:0,18);
            ButtonAt(details,"ShowLife",L("生平档案","Life record"),177,529,149,44,()=>ShowLife(id,0),1,18);
        }

        void Inspect(long id)
        {
            var a=World.world.units.get(id)??ResidentWorld.VisitKin(id);
            if(a==null || !a.isAlive() || a.isRekt() || a.id!=id)return;
            Close();
            if(id!=owner)ActionLibrary.openUnitWindow(a);
        }
    }
}
