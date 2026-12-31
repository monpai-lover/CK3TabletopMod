using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ai.behaviours;

namespace CK3TabletopMod
{
    // These actions only consume the enumerator in a local foreach. Keep
    // Finder and any caller that could retain an enumerable unmodified.
    [HarmonyPatch]
    internal static class ResidentUnitLoop
    {
        internal static bool Available { get; private set; }
        internal static long Uses { get; private set; }

        internal static IEnumerable<MethodBase> Sites()
        {
            yield return AccessTools.DeclaredMethod(typeof(BehFindMeatSource),"getClosestMeatActor");
            yield return AccessTools.DeclaredMethod(typeof(BehTryToSocialize),"getRandomActorAround");
            yield return AccessTools.DeclaredMethod(typeof(BehTryFindTargetWithStatusNearby),"getClosestActorWithStatus");
            yield return AccessTools.DeclaredMethod(typeof(BehFindLover),"findLoverAround");
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach(var site in Sites()) if(site!=null)yield return site;
        }

        internal static void Setup()
        {
            Uses=0;
            Available=false;
            var source=AccessTools.DeclaredMethod(typeof(Finder),nameof(Finder.getUnitsFromChunk));
            var state=source?.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType;
            if(state==null || !ResidentQueries.Local(state,"MoveNext") ||
                !ResidentQueries.Local(typeof(Finder),nameof(Finder.getUnitsFromChunk)) ||
                !ResidentQueries.Local(typeof(Randy),"LoopRandom"))return;
            foreach(var site in Sites())
            {
                if(site==null || !ResidentQueries.Local(site.DeclaringType,site.Name)) return;
            }
            Available=true;
        }

        internal static IEnumerator<Actor> Open(WorldTile tile,int radius,float reach,bool random)
        {
            if(!Available || !ResidentQueries.Ready || tile==null || radius<0 || radius>4)
                return Finder.getUnitsFromChunk(tile,radius,reach,random).GetEnumerator();
            Uses++;
            return Scan.Rent(tile,radius,reach,random);
        }

        sealed class Scan : IEnumerator<Actor>
        {
            [ThreadStatic] static Scan spare;
            WorldTile origin;
            int radius, next, limit;
            float distance;
            bool random,started;
            RandomArrayEnumerator<MapChunk> chunks;
            RandomListEnumerator<Actor> shuffled;
            List<Actor> list;
            public Actor Current { get; private set; }
            object IEnumerator.Current { get { return Current; } }

            internal static Scan Rent(WorldTile tile,int r,float reach,bool random)
            {
                var s=spare ?? new Scan();
                spare=null;
                s.origin=tile;
                s.radius=r;
                s.distance=reach*reach;
                s.random=random;
                return s;
            }

            void Start()
            {
                // Do not draw random numbers until the first MoveNext.
                // Use the native scratch array so that a reentrant search
                // observes the same contents and resizing as the original.
                var center=origin.chunk;
                int side=2*radius+1;
                var buffer=Finder._chunks=Toolbox.checkArraySize(Finder._chunks,side*side);
                var manager=World.world.map_chunk_manager;
                int count=0;
                for(int x=center.x-radius;x<=center.x+radius;x++)
                    for(int y=center.y-radius;y<=center.y+radius;y++)
                    {
                        var c=manager.get(x,y);
                        if(c!=null)buffer[count++]=c;
                    }
                chunks=new RandomArrayEnumerator<MapChunk>(buffer,count);
                started=true;
            }

            public bool MoveNext()
            {
                if(!started)Start();
                for(;;)
                {
                    if(list!=null)
                    {
                        while(random ? shuffled.MoveNext() : next<limit)
                        {
                            var a=random ? shuffled.Current : list[next++];
                            if(!a.isAlive() || (distance!=0 && Toolbox.SquaredDistTile(a.current_tile,origin)>distance))continue;
                            Current=a;
                            return true;
                        }
                        if(random)shuffled.Dispose();
                        list=null;
                    }
                    if(!chunks.MoveNext())return false;
                    var c=chunks.Current;
                    if(c==null)continue;
                    list=c.objects.units_all;
                    if(random)shuffled=new RandomListEnumerator<Actor>(list);
                    else { next=0;limit=list.Count; }
                }
            }

            public void Reset() { throw new NotSupportedException(); }

            public void Dispose()
            {
                if(origin==null)return;
                if(random && list!=null)shuffled.Dispose();
                if(started)chunks.Dispose();
                started=false;
                origin=null;
                Current=null;
                list=null;
                shuffled=default;
                chunks=default;
                spare=this;
            }
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var ops=new List<CodeInstruction>(input);
            var find=AccessTools.DeclaredMethod(typeof(Finder),nameof(Finder.getUnitsFromChunk),
                new[]{typeof(WorldTile),typeof(int),typeof(float),typeof(bool)});
            var iter=AccessTools.DeclaredMethod(typeof(IEnumerable<Actor>),"GetEnumerator");
            if(find==null || find.ReturnType!=typeof(IEnumerable<Actor>) || iter==null)return ops;
            int site=-1;
            for(int i=0;i+1<ops.Count;i++)
            {
                if(!ops[i].Calls(find))continue;
                var next=ops[i+1];
                if(site>=0 || !next.Calls(iter) || next.labels.Count!=0 || next.blocks.Count!=0)return ops;
                site=i;
            }
            if(site<0)return ops;
            ops[site].opcode=OpCodes.Call;
            ops[site].operand=AccessTools.DeclaredMethod(typeof(ResidentUnitLoop),nameof(Open));
            ops[site+1].opcode=OpCodes.Nop;
            ops[site+1].operand=null;
            return ops;
        }
    }
}
