using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // Never ask a worker to call a game method, touch a mutable world list,
    // advance the RNG, choose a target or write a path. The owner prepares
    // integer coordinates, waits for completion, then commits in list order.
    [HarmonyPatch(typeof(BaseSimObject),"checkObjectList")]
    internal static class ResidentLookout
    {
        internal static int Searches,Large,Rays,MaxTargets,MaxRoute;
        internal static long Skipped;
        internal static int ThreadId;
        static bool? plain;
        static bool busy;
        static readonly ResidentCandidates sight=new ResidentCandidates(),path=new ResidentCandidates();
        static readonly Action<int> distance=sight.Distances,project=path.Project;
        internal static void Reset()
        {
            ThreadId=0;
            Searches=Large=Rays=MaxTargets=MaxRoute=0;
            Skipped=0;
            plain=null;
        }
        internal static void Begin(){ThreadId=Thread.CurrentThread.ManagedThreadId;}
        static bool Owner {get{return ThreadId!=0 && Thread.CurrentThread.ManagedThreadId==ThreadId && !busy;}}

        static bool Compatible()
        {
            if(!plain.HasValue)
                plain=ResidentGrid.Unmodified(typeof(BaseSimObject),"checkObjectList") &&
                    ResidentGrid.Unmodified(typeof(BaseSimObject),"canAttackTarget") &&
                    ResidentGrid.Unmodified(typeof(BaseSimObject),"shouldIgnoreTarget") &&
                    ResidentGrid.Unmodified(typeof(Toolbox),"SquaredDistVec2");
            return plain.Value;
        }

        internal static bool Project(float x,float y,float tx,float ty,float length,WorldTile target,List<WorldTile> list)
        {
            if(!Owner)return false;
            if(length>MaxRoute)MaxRoute=(int)length;
            if(length<576 || length>65535)return false;
            path.Line(x,y,tx,ty,length);
            if(!ResidentDispatch.RunBlocks(path.Blocks,project,null))return false;
            var map=World.world;
            WorldTile last=null;
            for(int i=0;i<path.Size;i++)
            {
                var tile=map.GetTile(path.X[i],path.Y[i]);
                if(tile==null || tile==last)continue;
                list.Add(tile);
                last=tile;
            }
            if(last!=target)list.Add(target);
            Rays++;
            return true;
        }

        static bool StageDistances(List<BaseSimObject> list,Vector2Int origin)
        {
            int count=list.Count;
            if(count>MaxTargets)MaxTargets=count;
            if(count<384 || count>65535)return false;
            sight.Sight(origin.x,origin.y,count);
            for(int j=0;j<count;j++)
            {
                var t=list[j]?.current_tile;
                if(t==null)return false;
                var position=t.pos;
                sight.X[j]=position.x;
                sight.Y[j]=position.y;
            }
            if(!ResidentDispatch.RunBlocks(sight.Blocks,distance,null))return false;
            Large++;
            return true;
        }

        static bool Prefix(BaseSimObject __instance,IEnumerable<BaseSimObject> pList,bool pAttackBuildings,
            bool pFindClosest,bool pIgnoreStunned,int pMaxDist,ref BaseSimObject __result)
        {
            // Random-order and aggression enumerators stay entirely native.
            if(!pFindClosest || pIgnoreStunned || pMaxDist!=int.MaxValue ||
                !(pList is List<BaseSimObject> list) || pList.GetType()!=typeof(List<BaseSimObject>) ||
                !Owner || !ResidentQueries.Ready || !Compatible())return true;
            busy=true;
            try
            {
                __result=Nearest(__instance,list,pAttackBuildings);
                return false;
            }
            finally{busy=false;}
        }

        static BaseSimObject Nearest(BaseSimObject unit,List<BaseSimObject> list,bool buildings)
        {
            Searches++;
            var from=unit.current_tile;
            var origin=from.pos;
            bool melee=unit.isActor() && unit.a.hasMeleeAttack();
            bool projected=StageDistances(list,origin);
            int limit=int.MaxValue;
            BaseSimObject best=null;
            for(int j=0;j<list.Count;j++)
            {
                if(projected && j%ResidentCandidates.Stripe==0 &&
                   sight.Best[j/ResidentCandidates.Stripe]>=limit)
                {
                    Skipped+=Math.Min(ResidentCandidates.Stripe,list.Count-j);
                    j+=ResidentCandidates.Stripe-1;
                    continue;
                }
                var candidate=list[j];
                if(!candidate.isAlive() || candidate==unit)continue;
                var tile=candidate.current_tile;
                int d=projected?sight.D2[j]:Toolbox.SquaredDistVec2(tile.pos,origin);
                if(d>=limit || !unit.canAttackTarget(candidate,true,buildings))continue;
                if(melee && !tile.isSameIsland(from) && (tile.Type.block ||
                    !from.region.island.isConnectedWith(tile.region.island)))continue;
                if(candidate.isBuilding() && unit.isKingdomCiv() && candidate.b.asset.city_building &&
                    !candidate.b.asset.tower && candidate.kingdom.getSpecies()==unit.kingdom.getSpecies())continue;
                if(unit.shouldIgnoreTarget(candidate))continue;
                if(d<=4)return candidate;
                limit=d;
                best=candidate;
            }
            return best;
        }
    }
}
