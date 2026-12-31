using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using ai;
using EpPathFinding.cs;
using HarmonyLib;
using UnityEngine;
using P=CK3TabletopMod.Fortifications.CitadelPlan;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        // The loader enumerates patch classes at startup. Keep all hot
        // movement, occupancy, firing and drawing hooks dormant until the
        // first town actually accepts a plan or restores one from a save.
        static bool installing,installed,failed;
        static bool Arm()
        {
            if(installed)return true;
            if(failed || installing)return false;
            installing=true;
            try
            {
                var harmony=new Harmony(Main.ModGuid);
                Type[] types={typeof(Search),typeof(Diagonal),typeof(Straight),typeof(LocalWalk),typeof(Step),
                    typeof(Transit),typeof(Street),typeof(Reservation),typeof(Control),typeof(Cover),typeof(Volley),
                    typeof(StationRender),typeof(BuilderLease),typeof(GuardOrder),typeof(Lots),typeof(ContactGuard),typeof(Blast)};
                foreach(var t in types)
                {
                    var affected=harmony.CreateClassProcessor(t).Patch();
                    if(affected==null || affected.Count==0)throw new MissingMethodException(t.Name);
                }
                installed=true;
                return true;
            }
            catch(Exception ex)
            {
                failed=true;
                Debug.LogWarning("[CK3 Four Gates] Incompatible runtime, walls disabled: "+ex);
                return false;
            }
            finally{installing=false;}
        }
        // A siege order may stop a melee pursuer between native AI passes.
        // The target can be pooled before the next calibration. Only defer
        // that optional calibration while its inputs no longer exist.
        [HarmonyPatch(typeof(Actor),"checkCalibrateTargetPosition")]
        internal static class ContactGuard
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static bool Prefix(Actor __instance)
            {
                if(walls==null || __instance.beh_actor_target==null)return true;
                return __instance.tile_target!=null && __instance.beh_actor_target.current_tile!=null &&
                    (!__instance.beh_actor_target.isActor() || __instance.beh_actor_target.a!=null);
            }
        }
        static bool CrossesDeck(WorldTile a,WorldTile b)
        {
            return CitadelTrace.Hit(walls,width,a.x,a.y,b.x,b.y,3);
        }
        static bool Crosses(WorldTile a,WorldTile b)
        {
            if(walls==null || a==null || b==null || a==b || (uint)a.tile_id>=walls.Length ||
               (uint)b.tile_id>=walls.Length)return false;
            return CitadelTrace.Hit(walls,width,a.x,a.y,b.x,b.y);
        }
        // City works are independent of mountains. Test the tile address
        // before visiting its A* node, leaving TileTypeBase and the native
        // walk-on-rock flag completely untouched. Boats use the waterway.
        static TileTypeBase WalkingSurface(WorldTile tile,AStarParam who)
        {
            if(!who.boat && who.ground && Deck(tile))return TopTileLibrary.road;
            return tile.Type;
        }
        static bool Barrier(WorldTile t,AStarParam p)
        {
            return walls!=null && Blocked(t) && (!p.boat || Denied(sailor,t.tile_id));
        }
        [HarmonyPatch(typeof(AStarFinder),nameof(AStarFinder.FindPath))]
        internal static class Search
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> body)
            {
                var code=new List<CodeInstruction>(body);
                var get=AccessTools.PropertyGetter(typeof(WorldTile),"Type");
                for(int i=3;i<code.Count;i++)if(code[i].Calls(get) &&
                    (code[i-2].opcode==OpCodes.Brtrue || code[i-2].opcode==OpCodes.Brtrue_S) &&
                    code[i-2].operand is Label skip && code[i-3].LoadsField(AccessTools.Field(typeof(Node),"isClosed")))
                {
                    var tile=code[i-1];
                    code[i].opcode=OpCodes.Call;
                    code[i].operand=AccessTools.Method(typeof(Citadels),nameof(WalkingSurface));
                    code.Insert(i,new CodeInstruction(OpCodes.Ldarg_0));
                    code.InsertRange(i-1,new[]{
                        new CodeInstruction(tile.opcode,tile.operand),
                        new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Citadels),nameof(Barrier))),
                        new CodeInstruction(OpCodes.Brtrue,skip)
                    });
                    return code;
                }
                throw new InvalidOperationException("WorldBox path node check changed");
            }
        }
        [HarmonyPatch(typeof(AStarFinder),"isObstaclesAround")]
        internal static class Diagonal
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(WorldTile __0,ref bool __result)
            {
                if(walls==null || __result)return;
                var next=__0.neighbours;
                for(int i=0;i<next.Length;i++)if(Blocked(next[i]) && (sailor==null || Denied(sailor,next[i].tile_id))){__result=true;return;}
            }
        }
        [HarmonyPatch(typeof(PathfinderTools),nameof(PathfinderTools.tryToGetSimplePath))]
        internal static class Straight
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(WorldTile __0,WorldTile __1,AStarParam __4,ref bool __result)
            {
                if(walls!=null && __result && (__4.boat?NavalRay(sailor,__0,__1):Crosses(__0,__1)))__result=false;
            }
        }
        [HarmonyPatch(typeof(ActorMove),nameof(ActorMove.goTo))]
        internal static class LocalWalk
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static bool Prefix(Actor __0,WorldTile __1,bool __2,bool __3,bool __4,int __5,ref ExecuteEvent __result,out Actor __state)
            {
                __state=sailor;
                sailor=bars.Count!=0 && __0?.asset?.is_boat==true?__0:null;
                if(walls==null || __2 || __4 || __5!=0 || __1==null || __0?.current_tile==null ||
                    __0.asset==null || __0.asset.is_boat || __0.isFlying() || __0.isInLiquid() ||
                    __0.isWaterCreature())return true;
                var city=__0.current_tile.zone?.city;
                if(city==null || !byCity.TryGetValue(city.id,out var f))
                {
                    city=__1.zone?.city;
                    if(city==null || !byCity.TryGetValue(city.id,out f))return true;
                }
                var p=f.Plan;
                int start=Local(p,__0.current_tile),end=Local(p,__1);
                if(p.Bridges!=0 && p.Inside(start) && p.Inside(end) &&
                   (CrossesDeck(__0.current_tile,__1) || !__0.current_tile.isSameIsland(__1)))
                {
                    if(p.BridgeRoute(start,end,path)<0 || path.Count==0)return true;
                    for(int j=0;j<path.Count;j++)
                    {
                        var tile=Tile(p,path[j]);
                        if((Sample(tile,city)&P.Walk)==0 || Blocked(tile))
                        {
                            p.Land[path[j]]=Sample(tile,city);p.Dirty();return true;
                        }
                    }
                    __0.clearOldPath();
                    foreach(int k in path)__0.current_path.Add(Tile(p,k));
                    __0.setTileTarget(__1);__result=ExecuteEvent.True;
                    return false;
                }
                if(!p.Finalized || p.Destroyed!=0 || p.Inside(start)==p.Inside(end))return true;
                if(p.Closed[0] && p.Closed[1] && p.Closed[2] && p.Closed[3])
                {
                    __0.clearOldPath();__result=ExecuteEvent.False;
                    return false;
                }
                if(start<0 || end<0 || !Crosses(__0.current_tile,__1))return true;
                if(p.Route(start,end,path)<0 || path.Count==0)return true;
                // Validate the live route before handing it to the native
                // mover. A new obstruction invalidates only this town's cache.
                for(int j=0;j<path.Count;j++)
                {
                    int k=path[j];var tile=Tile(p,k);
                    if((Sample(tile,city)&P.Walk)==0 || Blocked(tile))
                    {
                        p.Land[k]=Sample(tile,city);p.Dirty();return true;
                    }
                }
                __0.clearOldPath();
                for(int j=0;j<path.Count;j++)__0.current_path.Add(Tile(p,path[j]));
                __0.setTileTarget(__1);__result=ExecuteEvent.True;
                return false;
            }
            static void Finalizer(Actor __state){sailor=__state;}
            // WorldBox can short-circuit to a direct segment for two points
            // in the same native region, even after the ray rejected it.
            static void Postfix(Actor __0,bool __3,ref ExecuteEvent __result)
            {
                if(walls!=null && __result==ExecuteEvent.True && sailor!=null && __0==sailor && __0.current_tile!=null)
                {
                    var a=__0;var list=a.current_path;
                    if(list.Count==1 && NavalRay(a,a.current_tile,list[0]))
                    {
                        var target=list[0];var args=World.world.pathfinding_param;
                        bool priorLock=args.use_global_path_lock;
                        try
                        {
                            args.use_global_path_lock=false;a.clearOldPath();
                            World.world.calcPath(a.current_tile,target,list);
                            if(list.Count==0 || list.Count==1 && NavalRay(a,a.current_tile,list[0]))
                            {a.clearOldPath();__result=ExecuteEvent.False;}
                        }
                        finally{args.use_global_path_lock=priorLock;}
                    }
                    else if(list.Count==0 && !a.isUsingPath() && a.tile_target!=null && NavalRay(a,a.current_tile,a.tile_target))
                        __result=ExecuteEvent.False;
                    return;
                }
                if(walls==null || __result!=ExecuteEvent.True || __0?.current_path==null ||
                   __0.current_path.Count!=1 || !Crosses(__0.current_tile,__0.current_path[0]) ||
                   __0.isFlying() || __0.asset.is_boat)return;
                var goal=__0.current_path[0];
                var w=World.world;
                bool prior=w.pathfinding_param.use_global_path_lock;
                try
                {
                    w.pathfinding_param.use_global_path_lock=false;
                    __0.clearOldPath();
                    w.calcPath(__0.current_tile,goal,__0.current_path);
                    if(__0.current_path.Count==0 || (__0.current_path.Count==1 &&
                        Crosses(__0.current_tile,__0.current_path[0])))
                    {
                        __0.clearOldPath();__result=ExecuteEvent.False;
                    }
                }
                finally{w.pathfinding_param.use_global_path_lock=prior;}
            }
        }
        // A door can close after path creation. Do not trust an old direct
        // segment, even if its destination is beyond the city altogether.
        [HarmonyPatch(typeof(Actor),nameof(Actor.moveTo))]
        internal static class Step
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static bool Prefix(Actor __instance,ref WorldTile __0)
            {
                if(walls==null || __instance.isFlying())return true;
                if(__instance.asset.is_boat)
                {
                    if(NavalRay(__instance,__instance.current_tile,__0)){__instance.stopMovement();return false;}
                    ApproachLock(__instance,__instance.current_tile,World.world.getCurWorldTime());
                    return true;
                }
                // Let the stock mover interpolate one span from bank to bank.
                // The ocean tile stays available to boats at the same time.
                if(Deck(__0) && !__instance.isWaterCreature())
                {
                    var list=__instance.current_path;
                    int k=__instance.current_path_index;
                    while(k<list.Count && Deck(list[k]))k++;
                    if(k>=list.Count || !list[k].Type.ground || list[k].Type.block || list[k].isOnFire())
                    {__instance.stopMovement();return false;}
                    __0=list[k];__instance.current_path_index=k+1;
                }
                if(!Crosses(__instance.current_tile,__0))return true;
                __instance.stopMovement();return false;
            }
        }
        static WorldTile BridgeBank(WorldTile span,WorldTile previous)
        {
            if(previous!=null && previous.Type.ground && !Blocked(previous) &&
                Math.Abs(previous.x-span.x)+Math.Abs(previous.y-span.y)<=5)return previous;
            var w=World.world;
            for(int radius=1;radius<=4;radius++)
            for(int d=0;d<4;d++)
            {
                var next=w.GetTile(span.x+radius*P.DX[d],span.y+radius*P.DY[d]);
                if(next==null || !next.Type.ground || next.Type.block || Blocked(next))continue;
                bool joined=true;
                for(int j=1;j<radius;j++)
                    if(!Deck(w.GetTile(span.x+j*P.DX[d],span.y+j*P.DY[d]))){joined=false;break;}
                if(joined)return next;
            }
            return null;
        }
        [HarmonyPatch(typeof(Actor),"findCurrentTile")]
        internal static class Transit
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Prefix(Actor __instance,out WorldTile __state)
            {
                __state=walls!=null?__instance.current_tile:null;
            }
            static void Postfix(Actor __instance,WorldTile __state)
            {
                if(__state!=null && bars.Count!=0 && __state!=__instance.current_tile && __instance.asset?.is_boat==true)
                {
                    if(!__instance.under_forces && NavalRay(__instance,__state,__instance.current_tile))
                    {__instance.stopMovement();__instance.setCurrentTilePosition(__state);return;}
                    ApproachLock(__instance,__instance.current_tile,World.world.getCurWorldTime());
                    return;
                }
                if(__state!=null && Deck(__instance.current_tile) && __instance.asset!=null &&
                    !__instance.isFlying() && !__instance.asset.is_boat && !__instance.isWaterCreature() && !__instance.under_forces)
                {
                    // A pause or idle order midway across the deck must not
                    // turn an on-foot traveller into a swimmer.
                    var bank=BridgeBank(__instance.current_tile,__state);
                    if(bank!=null)__instance.setCurrentTile(bank);
                    return;
                }
                if(!__instance.is_moving || __state==null || __instance.current_tile==__state || !Crosses(__state,__instance.current_tile) ||
                   __instance.isFlying() || __instance.asset.is_boat || __instance.under_forces)return;
                __instance.stopMovement();__instance.setCurrentTilePosition(__state);
            }
        }
        [HarmonyPatch(typeof(ResidentWorld),"Walkable")]
        internal static class Street
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(WorldTile __0,City __1,ref bool __result)
            {
                if(walls!=null && __result && Blocked(__0))__result=false;
                else if(!__result && Deck(__0) && (__0.zone?.city==null || __0.zone.city==__1))__result=true;
            }
        }
        [HarmonyPatch(typeof(WorldTile),nameof(WorldTile.canBuildOn))]
        internal static class Reservation
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(WorldTile __instance,ref bool __result)
            {
                if(walls==null || !__result || (uint)__instance.tile_id>=walls.Length)return;
                if(walls[__instance.tile_id]!=0){__result=false;return;}
                var c=__instance.zone?.city;
                if(c!=null && byCity.TryGetValue(c.id,out var f))
                {
                    int k=Local(f.Plan,__instance);
                    if(f.Plan.OnStreet(k) || (f.Outer!=null && f.Outer.Plan.OnStreet(Local(f.Outer.Plan,__instance))))__result=false;
                }
            }
        }

        // Keep the existing conquest method unpatched. The population
        // extension checks that method to decide if occupancy can overlap.
        static void Conquest(City c,Actor unit)
        {
            if(walls!=null && c!=null && byCity.TryGetValue(c.id,out var fort) && fort.City==c)
            {
                var outside=fort.Outer;
                if(outside!=null && unit.kingdom!=outside.Owner)outside.Notice(unit,World.world.getCurWorldTime());
                if(!fort.Plan.Inside(Local(fort.Plan,unit.current_tile)))
                {
                    if(unit.kingdom!=fort.Owner)fort.Notice(unit,World.world.getCurWorldTime());
                    if(fort.Plan.Finalized)return;
                }
            }
            c.updateConquest(unit);
        }
        [HarmonyPatch(typeof(SimObjectsZones),"addUnit")]
        internal static class Control
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            [HarmonyPriority(Priority.Last)]
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> body)
            {
                MethodInfo original=AccessTools.Method(typeof(City),"updateConquest");
                MethodInfo next=AccessTools.Method(typeof(Citadels),nameof(Conquest));
                foreach(var x in body)
                {
                    if(x.Calls(original)){x.opcode=OpCodes.Call;x.operand=next;}
                    yield return x;
                }
            }
        }

        static WorldTile Parapet(WorldTile at,WorldTile other,int d)
        {
            if(at==null || other==null)return at;
            int dx=P.DX[d],dy=P.DY[d];
            if((other.x-at.x)*dx+(other.y-at.y)*dy<=0)return at;
            // Skip only the merlon occupied by this guard, never the opposite
            // curtain or a second city's perimeter along the rest of the ray.
            return World.world.GetTile(at.x+2*dx,at.y+2*dy)??at;
        }
        [HarmonyPatch(typeof(Actor),"tryToAttack")]
        internal static class Cover
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static bool Prefix(Actor __instance,BaseSimObject __0)
            {
                if(walls==null || __0==null || __instance.isFlying() || __0.isFlying())return true;
                var from=__instance.current_tile;var to=__0.current_tile;
                if(OnDeck(__instance,out var origin) && origin.Height>1.5f)
                {
                    if(!__instance.hasRangeAttack())return false;
                    from=Parapet(from,to,origin.Side);
                }
                if(__0.isActor() && OnDeck(__0.a,out var target) && target.Height>1)
                {
                    if(!__instance.hasRangeAttack())return false;
                    to=Parapet(to,from,target.Side);
                }
                return !Crosses(from,to);
            }
        }
        [HarmonyPatch(typeof(ProjectileManager),nameof(ProjectileManager.spawn))]
        internal static class Volley
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Prefix(BaseSimObject __0,BaseSimObject __1,ref Vector3 __3,ref Vector3 __4,ref float __5,ref float __6)
            {
                if(deck.Count==0)return;
                if(__0!=null && __0.isActor() && OnDeck(__0.a,out var shot))
                {
                    __3.x+=shot.Offset.x;__3.y+=shot.Offset.y;__6+=shot.Height;
                }
                if(__1!=null && __1.isActor() && OnDeck(__1.a,out var mark))
                {
                    __4.x+=mark.Offset.x;__4.y+=mark.Offset.y;__5+=mark.Height;
                }
            }
        }
        // A native follow-leader job otherwise replaces the stair destination
        // while the guard is still on the ramp. Keep movement native and yield
        // to forced movement, possession, injury or contact on the inner side.
        [HarmonyPatch(typeof(Actor),nameof(Actor.b1_checkUnderForce))]
        internal static class GuardOrder
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(Actor __instance)
            {
                if(workers.Count!=0 && workers.TryGetValue(__instance,out var worker))
                {
                    if(!worker.Valid || !Free(__instance) || __instance.has_attack_target || __instance.isHungry() ||
                        __instance.isWarrior() || __instance.isUnderDamageCooldown() || __instance.city==null ||
                        __instance.city.isInDanger() || __instance.city.isGettingCaptured())
                    {worker.Clear();return;}
                    if(!__instance._update_done && !__instance._beh_skip)
                    {
                        if(!__instance.is_moving && __instance.isUsingPath())__instance.updatePathMovement();
                        __instance.skipBehaviour();
                    }
                    return;
                }
                if(posted.Count==0 || !posted.TryGetValue(__instance,out var d))return;
                var a=__instance;
                if(!d.Valid || !Free(a) || a.isHungry() || a.isUnderDamageCooldown() || !a.isWarrior() ||
                    (a.has_attack_target && a.attack_target!=null && !Crosses(a.current_tile,a.attack_target.current_tile)))
                {d.Clear();return;}
                if(a._update_done || a._beh_skip)return;
                if(a.has_attack_target)a.clearAttackTarget();
                if(!a.is_moving && a.isUsingPath())a.updatePathMovement();
                a.skipBehaviour();
            }
        }

        [HarmonyPatch(typeof(ActorManager),"precalculateRenderDataParallel")]
        internal static class StationRender
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            [HarmonyPriority(Priority.Last)]
            static void Postfix(ActorManager __instance)
            {
                ResetHigh();
                if(deck.Count==0)return;
                var vis=__instance.visible_units;
                var rd=__instance.render_data;
                bool top=Perspective();
                int bodyIndex=-1,weaponIndex=-1;
                for(int i=0;i<vis.count;i++)
                {
                    if(rd.has_normal_render[i])bodyIndex++;
                    if(rd.has_item[i])weaponIndex++;
                    if(!rd.has_normal_render[i] || !OnDeck(vis.array[i],out var d))continue;
                    // Native pools compact bodies and weapons separately.
                    // Lift only the currently assigned guard's own two slots.
                    if(!top)
                    {
                        highBodies.Add(bodyIndex);
                        if(rd.has_item[i])highWeapons.Add(weaponIndex);
                    }
                    // The stock orthographic camera is at z = -0.5. Native
                    // sprites gain height on Y. Only the tabletop has 3D depth.
                    float lift=d.Height/1.79f;
                    float inward=top?1:1/.69f;
                    var shift=new Vector3(d.Offset.x*inward,d.Offset.y*inward+(top?0:lift),-.12f);
                    var body=rd.positions[i];
                    if(top)
                    {
                        // Align feet with the same height sample as the battlement.
                        // Keep the hand pivot and the body on the same camera plane.
                        var controller=TabletopCameraController.Instance;
                        var tilt=Quaternion.Euler(-controller.CurrentPitch,0,controller.CurrentYaw);
                        var land=CK3Terrain3DRenderer.Instance;
                        float ground=land==null?TabletopStageManager.MapPlaneZ:land.SampleEntityZ(body.x+shift.x,body.y+shift.y);
                        shift.y-=.26f*lift;
                        shift.z=ground-d.Height-.08f-body.z;
                        var rotation=rd.rotations[i];
                        rd.rotations[i]=(tilt*Quaternion.Euler(rotation)).eulerAngles;
                        if(rd.has_item[i])
                        {
                            var delta=rd.item_pos[i]-body;delta.z=-.018f;
                            rd.item_pos[i]=body+shift+tilt*delta;
                        }
                    }
                    else if(rd.has_item[i])
                    {
                        var hand=rd.item_pos[i]+shift;hand.z=body.z+shift.z-.015f;
                        rd.item_pos[i]=hand;
                    }
                    rd.positions[i]=body+shift;
                    rd.shadows[i]=false;
                }
            }
        }
    }
}
