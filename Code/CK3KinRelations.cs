using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Scoped to the opened tree and this page of children. A generation on
    // the canvas is not evidence of parenthood. Only linked IDs can produce a
    // direct term. Scrolling, zooming and drawing never run the searches.
    internal sealed class KinRelations
    {
        sealed class Node
        {
            internal long Id,A,B,Mate;
            internal int Sex;
            internal List<Node> Children;
            internal int Above,Below;
            internal bool Outer,Related,InLaw;
            internal bool Parent(long id){return id>=0 && (A==id || B==id);}
        }
        static readonly string[] Up={"","","祖","曾祖","高祖","天祖","烈祖","太祖","远祖","鼻祖"};
        static readonly string[] Down={"","","孙","曾孙","玄孙","来孙","晜孙","仍孙","云孙","耳孙"};
        readonly Dictionary<long,Node> nodes=new Dictionary<long,Node>();
        readonly Queue<Node> queue=new Queue<Node>();
        bool connected;
        Node focus;

        internal void Add(long id,long first,long second,long mate,int sex)
        {
            if(id<0 || nodes.ContainsKey(id))return;
            if(connected)throw new InvalidOperationException("Closed family graph");
            nodes.Add(id,new Node{Id=id,A=first==id?-1:first,B=second==id || second==first?-1:second,
                Mate=mate==id?-1:mate,Sex=sex});
        }
        Node Get(long id){return id>=0 && nodes.TryGetValue(id,out var p)?p:null;}
        void Link(Node p,Node child)
        {
            if(p==null)return;
            if(p.Children==null)p.Children=new List<Node>(2);
            p.Children.Add(child);
        }

        internal void Select(long id)
        {
            if(focus!=null && focus.Id==id)return;
            focus=Get(id);
            foreach(var n in nodes.Values)
            {
                if(!connected){Link(Get(n.A),n);Link(Get(n.B),n);}
                n.Above=n.Below=0;
                n.Outer=n.Related=n.InLaw=false;
            }
            connected=true;
            if(focus==null)return;
            queue.Enqueue(focus);
            while(queue.Count>0)
            {
                var n=queue.Dequeue();
                Ascend(Get(n.A),n);Ascend(Get(n.B),n);
            }
            queue.Enqueue(focus);
            while(queue.Count>0)
            {
                var n=queue.Dequeue();
                if(n.Children==null)continue;
                foreach(var child in n.Children)
                {
                    if(child==focus || child.Below>0)continue;
                    child.Below=n.Below+1;
                    child.Outer=n.Outer || n!=focus && n.Sex==1;
                    queue.Enqueue(child);
                }
            }
            // The descendants of verified common ancestors form the blood
            // relatives in this view. Marriage edges never join these walks.
            foreach(var n in nodes.Values)
                if(n==focus || n.Above>0 && n.Below==0){n.Related=true;queue.Enqueue(n);}
            while(queue.Count>0)
            {
                var n=queue.Dequeue();
                var mate=Get(n.Mate);
                if(mate!=null)mate.InLaw=true;
                if(n.Children==null)continue;
                foreach(var child in n.Children)
                    if(!child.Related){child.Related=true;queue.Enqueue(child);}
            }
            foreach(var n in nodes.Values)if(n.Mate==id || focus.Mate==n.Id)
            {
                n.InLaw=true;
                var a=Get(n.A);var b=Get(n.B);
                if(a!=null)a.InLaw=true;
                if(b!=null)b.InLaw=true;
                if(n.Children!=null)foreach(var c in n.Children)c.InLaw=true;
            }
        }
        void Ascend(Node p,Node child)
        {
            if(p==null || p==focus || p.Above>0)return;
            p.Above=child.Above+1;
            p.Outer=child.Outer || child!=focus && child.Sex==1;
            queue.Enqueue(p);
        }

        static string Gender(Node n,string male,string female,string both)
        {
            return n.Sex==0?male:n.Sex==1?female:both;
        }
        static bool Siblings(Node a,Node b)
        {
            return a!=null && b!=null && a!=b && (a.Parent(b.A) || a.Parent(b.B));
        }
        static string Direct(Node n,bool up,bool zh)
        {
            int d=up?n.Above:n.Below;
            if(!zh)
            {
                if(d==1)return up?Gender(n,"Father","Mother","Parent"):Gender(n,"Son","Daughter","Child");
                if(d==2)return up?Gender(n,"Grandfather","Grandmother","Grandparent"):Gender(n,"Grandson","Granddaughter","Grandchild");
                return d+(up?" generations up":" generations down");
            }
            if(d>9)return (up?"上 ":"下 ")+d+" 代直系";
            if(d==1)return up?Gender(n,"父亲","母亲","父母"):Gender(n,"儿子","女儿","子女");
            string outer=n.Outer?"外":"";
            if(up)return outer+Up[d]+Gender(n,"父","母","辈");
            return outer+Down[d]+Gender(n,d==2?"子":"","女","辈");
        }
        internal string Caption(long id,bool zh)
        {
            var n=Get(id);
            string unknown=zh?"关系未明":"Unknown";
            if(focus==null || n==null)return unknown;
            if(n==focus)return zh?"本人":"Self";
            if(n.Above>0 && n.Below>0)return unknown;
            if(n.Above>0 || n.Below>0)return Direct(n,n.Above>0,zh);
            if(n.Mate==focus.Id || focus.Mate==id)
                return zh?Gender(n,"丈夫","妻子","配偶"):Gender(n,"Husband","Wife","Spouse");
            if(Siblings(focus,n))
                return zh?Gender(n,"兄弟","姐妹","手足"):Gender(n,"Brother","Sister","Sibling");
            for(int i=0;i<2;i++)
            {
                var p=Get(i==0?focus.A:focus.B);
                if(Siblings(p,n))
                {
                    if(!zh)return Gender(n,"Uncle","Aunt","Parent’s sibling");
                    if(p.Sex==0)return Gender(n,"伯叔","姑母","父亲的手足");
                    if(p.Sex==1)return Gender(n,"舅父","姨母","母亲的手足");
                    return "父母的手足";
                }
                var parent=Get(i==0?n.A:n.B);
                if(Siblings(focus,parent))
                {
                    if(!zh)return Gender(n,"Nephew","Niece","Sibling’s child");
                    if(parent.Sex==0)return Gender(n,"侄子","侄女","兄弟的子女");
                    if(parent.Sex==1)return Gender(n,"外甥","外甥女","姐妹的子女");
                    return "手足的子女";
                }
            }
            if(n.Related)return zh?"旁系血亲":"Blood relative";
            if(focus.Children!=null)
                foreach(var child in focus.Children)
                    if(child.Parent(id))return zh?"共同育有子女":"Co-parent";
            if(n.InLaw || Get(n.Mate)?.Related==true)return zh?"姻亲":"By marriage";
            return unknown;
        }
    }
}
