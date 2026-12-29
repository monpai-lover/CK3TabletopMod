using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using Page=CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    // The sector geometry and hit test share the same clockwise boundaries.
    // Small shares remain selectable in the adjacent paged numeric list.
    internal sealed class CK3KinPie : MaskableGraphic, IPointerClickHandler, ICanvasRaycastFilter
    {
        internal sealed class Slice
        {
            internal double End;
            internal Color Fill;
            internal Action Pick;
        }
        internal readonly List<Slice> Segments=new List<Slice>();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r=rectTransform.rect;
            float radius=Mathf.Min(r.width,r.height)*.5f;
            double start=0;
            for(int i=0;i<Segments.Count;i++)
            {
                var part=Segments[i];
                double end=i==Segments.Count-1?1:Math.Min(1,part.End);
                double size=end-start;
                if(size<=0)continue;
                int steps=Math.Max(1,(int)Math.Ceiling(240*size));
                int center=vh.currentVertCount;
                vh.AddVert(r.center,part.Fill,Vector2.zero);
                for(int k=0;k<=steps;k++)
                {
                    double t=(start+size*k/steps)*Math.PI*2;
                    var edge=r.center+radius*new Vector2((float)Math.Sin(t),(float)Math.Cos(t));
                    vh.AddVert(edge,part.Fill,Vector2.zero);
                    if(k>0)vh.AddTriangle(center,center+k,center+k+1);
                }
                start=end;
            }
        }
        public bool IsRaycastLocationValid(Vector2 screen,Camera cam)
        {
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,screen,cam,out var local))return false;
            var r=rectTransform.rect;
            return (local-r.center).sqrMagnitude<=r.width*r.width*.25f;
        }
        public void OnPointerClick(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,e.position,e.pressEventCamera,out var local))return;
            var p=local-rectTransform.rect.center;
            double t=Math.Atan2(p.x,p.y)/(Math.PI*2);
            if(t<0)t++;
            for(int i=0;i<Segments.Count;i++)
            {
                if(t>=Segments[i].End && i+1<Segments.Count)continue;
                Segments[i].Pick?.Invoke();
                e.Use();
                break;
            }
        }
    }

    internal sealed partial class CK3KinPanel
    {
        static readonly Color32[] Swatches={
            new Color32(32,95,85,255),new Color32(149,52,40,255),
            new Color32(52,85,131,255),new Color32(155,95,22,255),
            new Color32(103,69,119,255),new Color32(94,104,49,255)
        };
        static readonly Color UnknownInk=new Color32(92,99,105,255),OtherInk=new Color32(195,163,109,255);
        int pageA,pageB;


        static string Percent(double value)
        {
            if(value<=0)return "0%";
            if(value<.0001)return "<0.01%";
            if(value>.99995 && value<1)return ">99.99%";
            return (value*100).ToString("0.##",CultureInfo.InvariantCulture)+"%";
        }
        void ShowCharts()
        {
            var t=Query.Tree;
            bool founder=t.People.TryGetValue(t.Self,out var person) && person.Founder;
            Label(body,founder?L("初代血脉","Founding origins"):L("双亲溯源","Origins by descent"),
                43,120,294,49,27,Ink,TextAnchor.MiddleLeft,true);
            string hint=founder?L("本人是初代。已记录的民族和家族分别计为 100%，未记载的来源显示为未知。",
                "First generation. Each recorded origin counts as 100%. Missing information stays unknown."):
                L("双亲各占一半。点选来源可追溯祖先。灰色为未知，浅棕色为其他已知来源。",
                "Each parent contributes half. Select a source to trace it. Grey is unknown, tan shows more sources.");
            Label(body,hint,345,127,925,37,17,Dim,TextAnchor.MiddleRight);
            DrawChart(true,t.Ethnicities,pageA,40);
            DrawChart(false,t.Houses,pageB,671);
            Paint(Area(body,"BookBinding",652,185,16,520),Color.white,false,Page.SpriteBookSpine,Image.Type.Sliced);
        }

        void DrawChart(bool ethnicity,List<LineageShare> values,int section,float x)
        {
            string id=ethnicity?"Ethnicity":"House";
            var area=Box(body,id+"Sources",x,180,609,536,Page.ColBookPaperWarm);
            Grain(area,.53f,ethnicity);
            Frame(area,0,0,609,536);
            string title=ethnicity?L("民族血脉","Ethnic origins"):L("家族血脉","Family origins");
            Label(area,title,24,15,310,49,25,ethnicity?Green:Red,TextAnchor.MiddleLeft,true);
            double unknown=0;
            int known=0;
            foreach(var share in values)
                if(share.Source==null)unknown+=share.Fraction;else known++;
            string summary=L(known+" 个来源    /    已知 ",known+" sources    /    Known ")+Percent(1-unknown);
            Label(area,summary,254,19,329,41,18,Ink,TextAnchor.MiddleRight,true);
            Box(area,"Rule",24,72,561,1,Bronze);
            var pie=Area(area,id+"Pie",27,150,226,226).gameObject.AddComponent<CK3KinPie>();
            pie.color=Color.white;
            var page=new LineagePage(values,section);
            double total=0;
            for(int off=0;off<page.Count;off++)
            {
                int j=page.Index(off);
                var entry=values[j];
                var color=entry.Source==null?UnknownInk:(Color)Swatches[off];
                double mid=total+entry.Fraction*.5;
                total+=entry.Fraction;
                long target=entry.Witness;
                Action trace=target<0?null:(Action)(()=>Focus(target));
                pie.Segments.Add(new CK3KinPie.Slice{End=total,Fill=color,Pick=trace});
                string share=Percent(entry.Fraction);
                if(entry.Fraction>=.12)
                {
                    var xy=entry.Fraction>=.999?Vector2.zero:
                        new Vector2((float)Math.Sin(2*Math.PI*mid),-(float)Math.Cos(2*Math.PI*mid))*75;
                    Label(area,share,140+xy.x-30,263+xy.y-13,60,26,16,Color.white,TextAnchor.MiddleCenter,true);
                }
                string source=entry.Source==null?L("未知","Unknown"):
                    ethnicity?entry.Source:Query.Get(target).SourceHouse;
                float y=95+off*53;
                var row=Box(area,id+"Source_"+j,268,y,315,48,entry.Source==null?Page.ColBookPaperCard:Milk,true);
                if(trace!=null)Tap(row,()=>trace());
                Box(row,"Key",8,14,18,20,color);
                Label(row,source,35,0,178,48,17,Ink,TextAnchor.MiddleLeft,true);
                Label(row,share,212,0,94,48,17,Ink,TextAnchor.MiddleRight,true);
            }
            int pages=page.Pages;
            if(pages>1)
            {
                void Turn(int delta)
                {
                    if(ethnicity)pageA=(section+delta+pages)%pages;else pageB=(section+delta+pages)%pages;
                    Show(true);
                }
                pie.Segments.Add(new CK3KinPie.Slice{End=1,Fill=OtherInk,Pick=()=>Turn(1)});
                var more=Box(area,id+"Others",27,395,226,45,Milk,true);
                Box(more,"Key",8,13,18,20,OtherInk);
                Label(more,L("其他已知 ","More ")+Percent(page.Others),32,0,187,45,16,Ink,TextAnchor.MiddleCenter,true);
                Tap(more,()=>Turn(1));
                ButtonAt(area,id+"Prev","<",268,418,63,42,()=>Turn(-1));
                Label(area,(section+1)+" / "+pages,332,417,185,44,17,Dim,TextAnchor.MiddleCenter);
                ButtonAt(area,id+"Next",">",519,418,64,42,()=>Turn(1));
            }
            else
            {
                Label(area,unknown>0?L("缺失记录占 ","Missing ")+Percent(unknown):L("已找到全部来源","All sources recorded"),
                    21,418,566,37,17,Dim,TextAnchor.MiddleCenter);
            }
            Box(area,"FootRule",24,474,561,1,Bronze);
            string note=ethnicity?L("按初代最早记录的族名推算，后续改籍不改变来源。","Ethnicity follows the ancestral culture."):
                L("优先取初代原属氏族，其次取原生家庭。","Clan first, then birth or registered family.");
            Label(area,note,22,483,565,36,17,Dim,TextAnchor.MiddleCenter);
        }
    }
}
