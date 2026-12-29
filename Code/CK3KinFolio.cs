using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    internal sealed partial class CK3KinPanel
    {
        // Store view coordinates and identifiers only. A previous view must not
        // keep an entire family query, Unity hierarchy or live Actor alive.
        enum Leaf { Tree, Origins, Record, Archive }
        struct Bookmark
        {
            internal Leaf Page;
            internal long Root, Person, Life;
            internal int Children, Ethnic, Houses, Index, Entries;
            internal Vector2 Position;
            internal float Scale;
            internal bool Map;
        }
        readonly List<Bookmark> history=new List<Bookmark>();
        bool browsing,restoring;
        int recordPage,archiveEntries;
        Bookmark? restoreTree;

        void Remember()
        {
            if(restoring || Query==null)return;
            if(history.Count>=64)history.RemoveAt(0);
            history.Add(new Bookmark {
                Page=LifeOpen?(browsing?Leaf.Archive:Leaf.Record):Origins?Leaf.Origins:Leaf.Tree,
                Root=Query.Root,Person=Selected,Life=LifeId,Children=Query.ChildPage,
                Ethnic=pageA,Houses=pageB,Index=recordPage,Entries=archiveEntries,
                Position=origin,Scale=scale,Map=overview!=null
            });
        }

        void Previous()
        {
            if(history.Count==0){Close();return;}
            var b=history[history.Count-1];
            history.RemoveAt(history.Count-1);
            restoring=true;
            try
            {
                if(Query.Root!=b.Root)
                {
                    var q=new CK3KinQuery(b.Root);
                    if(!q.Tree.People.ContainsKey(b.Root)){Show(false);return;}
                    Query=q;
                }
                if(Query.ChildPage!=b.Children)Query.ReadChildren(b.Children);
                Selected=b.Person;
                pageA=b.Ethnic;
                pageB=b.Houses;
                switch(b.Page)
                {
                    case Leaf.Archive: BrowseLives(b.Index,b.Entries);break;
                    case Leaf.Record:
                        if(CK3KinRegister.Lookup(b.Life,out _)==CK3KinRegister.Source.Unknown)Show(false);
                        else ShowLife(b.Life,b.Index);
                        break;
                    case Leaf.Origins: Show(true);break;
                    default: restoreTree=b;Show(false);break;
                }
            }
            finally { restoring=false;restoreTree=null; }
        }

        void ReturnToTree()
        {
            if(!LifeOpen && !Origins)return;
            while(history.Count!=0 && history[history.Count-1].Page!=Leaf.Tree)
                history.RemoveAt(history.Count-1);
            if(history.Count!=0)Previous();else Show(false);
        }

        void OpenOrigins()
        {
            if(Origins)return;
            Remember();
            Show(true);
        }

        void BookControls()
        {
            // Draw the glyphs from strokes so a partial CJK font cannot
            // substitute an empty square. The whole button is clickable.
            var previous=ButtonAt(body,"FamilyBack","",1101,40,119,47,Previous,3);
            var close=ButtonAt(body,"CloseFamily","",1230,40,47,47,Close,1);
            void Stroke(Transform parent,float x,float y,float length,float angle)
            {
                var r=Box(parent,"Stroke",x,y,length,3,Milk);
                r.pivot=Middle;
                r.localRotation=Quaternion.Euler(0,0,angle);
            }
            Stroke(previous.transform,23,19,14,45);
            Stroke(previous.transform,23,28,14,-45);
            Label(previous.transform,L("返回","Back"),35,1,74,45,19,Milk,TextAnchor.MiddleCenter,true);
            Stroke(close.transform,23.5f,23.5f,24,45);
            Stroke(close.transform,23.5f,23.5f,24,-45);
        }
    }
}
