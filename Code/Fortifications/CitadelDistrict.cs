using System;
using System.Collections.Generic;
using HarmonyLib;
using ai.behaviours;
using P=CK3TabletopMod.Fortifications.CitadelPlan;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        static byte WaterSample(WorldTile tile,City c)
        {
            if(tile.Type.road)return P.Walk|P.Water|P.Bridge|P.Road;
            if(Deck(tile))return P.Walk|P.Water|P.Bridge|P.Road;
            if(!tile.Type.ocean || tile.building!=null || tile.zone==null || tile.zone.city!=null && tile.zone.city!=c ||
                walls!=null && walls[tile.tile_id]!=0)return 0;
            return P.Water|P.Site;
        }
        static bool CanGrow(Fort inner)
        {
            if(inner==null || !inner.Alive || inner.Outer!=null || inner.Inner!=null || inner.Alert ||
                inner.Manual || !inner.Plan.Finalized || inner.Plan.Destroyed!=0 || inner.City.isInDanger() ||
                inner.Owner!=inner.City.kingdom)return false;
            return inner.Plan.R-inner.Plan.L<=34 || inner.Plan.T-inner.Plan.B<=34;
        }
        static bool Crowded(Fort f)
        {
            int inCount=0,outCount=0;
            foreach(var b in f.City.buildings)
            {
                if(b?.asset?.type!="type_house" || !b.isUsable())continue;
                int k=Local(f.Plan,b.current_tile);
                if(f.Plan.Inside(k))inCount++;
                else if(k>=0)outCount++;
            }
            return inCount>=4 && outCount>=Math.Max(3,inCount/3);
        }
        static void Expand(City c)
        {
            if(!Live(c) || !byCity.TryGetValue(c.id,out var f) || !CanGrow(f))
            {Tell(L("需先建好内城、修复缺口并解除戒严。","Complete and repair the inner ring and open its gates."));return;}
            if(Request(c,true,f))Tell(L("扩城勘测中，旧墙继续守城。","Surveying expansion. Old defenses remain in service."));
        }
        static void FinishExpansion(Fort outer)
        {
            var old=outer.Inner;int at=forts.IndexOf(old);
            if(at<0)return;
            var p=outer.Plan;
            // Keep access to every original street. Retire only the former
            // perimeter once the replacement ring is completely defensible.
            foreach(var part in old.Plan.Parts)for(int j=0;j<part.Length;j++)
            {
                int k=Local(p,Tile(old.Plan,part.At(j)));
                if(k<0 || !p.Inside(k) || (p.Land[k]&P.Water)!=0 || p.OnStreet(k))continue;
                p.Land[k]|=P.Core;p.Streets.Add(k);
            }
            Drop(at,true);
            outer.Inner=null;old.Outer=null;byCity[outer.Id]=outer;
            p.Reused=null;Register(outer);
            for(int part=0;part<p.Parts.Count;part++)outer.Sync(part);
            outer.City.data.set(OutKey,string.Empty);outer.Dirty=true;
            outer.City.recalculateCityTile();
            TouchArea(outer);outer.Stale();
        }

        // Test the entire native footprint. No replacement of other buildings,
        // roads or crops and no erasure of the old building on a failed move.
        static bool Vacant(P p,City city,BuildingAsset asset,int k,bool outside,Building self=null)
        {
            int x=k%P.W,y=k/P.W;
            var size=asset.fundament;
            if(size==null || x-size.left<1 || y-size.bottom<1 || x+size.right>=P.W-1 || y+size.top>=P.W-1)return false;
            int l=x-size.left,r=x+size.right,b=y-size.bottom,t=y+size.top;
            if(outside)
            {
                if(!(l>p.R+1 || r<p.L-1 || b>p.T+1 || t<p.B-1))return false;
            }
            else if(l<=p.L+1 || r>=p.R-1 || b<=p.B+1 || t>=p.T-1)return false;
            for(int i=l;i<=r;i++)for(int j=b;j<=t;j++)
            {
                int q=j*P.W+i;
                if(!outside && (!p.Inside(q) || p.Edge(q-1) || p.Edge(q+1) || p.Edge(q-P.W) || p.Edge(q+P.W)))return false;
                if(p.PartOf[q]!=0 || p.OnStreet(q) || (p.Land[q]&P.Water)!=0)return false;
                var tile=Tile(p,q);
                if(tile==null || tile.zone?.city!=city || tile.Type.block || !tile.Type.ground ||
                    tile.isOnFire() || tile.Type.liquid || tile.Type.road || tile.hasUnits() ||
                    tile.building!=null && tile.building!=self || walls!=null && walls[Index(tile)]!=0)return false;
                if(tile.building==null && !tile.canBuildOn(asset))return false;
            }
            var door=Tile(p,(b-1)*P.W+x);
            return door!=null && door.Type.ground && !door.Type.block && !Blocked(door) &&
                (door.building==null || door.building==self);
        }

        static int Parcel(Fort f,BuildingAsset asset,Building self,int old,bool office,List<TileZone> zones=null)
        {
            var p=f.Plan;
            int winner=-1,best=self==null?int.MaxValue:CitadelStreets.LotCost(p,old,old,office)-7;
            // Frontage first. A request can only choose lots in zones already
            // accepted by WorldBox's building system.
            for(int y=p.B+2;y<p.T-1;y++)
            for(int x=p.L+2;x<p.R-1;x++)
            {
                int k=y*P.W+x;
                if(!p.Inside(k) || k==old || p.OnStreet(k) || (!p.OnStreet(k-P.W) && !p.OnStreet(k-2*P.W)))continue;
                int score=CitadelStreets.LotCost(p,k,old,office);
                if(score>=best || !Vacant(p,f.City,asset,k,false,self))continue;
                var site=Tile(p,k);
                if(self!=null && !site.isSameIsland(self.current_tile))continue;
                if(zones!=null && (!zones.Contains(site.zone) || !CityBehBuild.isGoodTileForBuilding(site,asset,f.City)))continue;
                best=score;winner=k;
            }
            return winner;
        }
        static readonly HashSet<int> movedChunks=new HashSet<int>();
        static void TouchArea(Fort f)
        {
            // A gate plan can be reloaded while the map camera is in 2D.
            // The pending dirty queue from before that load is discarded.
            // Enqueue only the affected 64x64 chunks, including the former
            // centre on the other side of a chunk boundary.
            var p=f.Plan;
            int x0=Math.Max(0,p.X+p.L-P.Radius)>>6,y0=Math.Max(0,p.Y+p.B-P.Radius)>>6;
            int x1=Math.Min(MapBox.width-1,p.X+p.R-P.Radius)>>6,y1=Math.Min(MapBox.height-1,p.Y+p.T-P.Radius)>>6;
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)movedChunks.Add((y<<16)|x);
            var fire=f.City.getBuildingOfType("type_bonfire")?.current_tile;
            if(fire!=null)movedChunks.Add(((fire.y>>6)<<16)|(fire.x>>6));
        }
        static void SyncMovedProps()
        {
            var renderer=CK3Props3DRenderer.Instance;
            if(movedChunks.Count==0 || renderer==null || !Perspective())return;
            var t=typeof(CK3Props3DRenderer);
            var chunks=AccessTools.Field(t,"_chunks")?.GetValue(renderer) as Array;
            var method=AccessTools.Method(t,"RebuildSingleChunk");
            if(chunks==null || method==null)return;
            int cols=(int)AccessTools.Field(t,"_chunkCols").GetValue(renderer);
            if(cols<=0)return;
            int key=-1;
            foreach(int value in movedChunks){key=value;break;}
            if(key<0)return;
            movedChunks.Remove(key);
            int index=(key>>16)*cols+(key&65535);
            if(index<chunks.Length && chunks.GetValue(index)!=null)method.Invoke(renderer,new[]{chunks.GetValue(index)});
        }
        static void PlaceAt(Building b,WorldTile destination)
        {
            var w=World.world;var prior=b.current_tile;
            movedChunks.Add((prior.x>>6)|((prior.y>>6)<<16));
            movedChunks.Add((destination.x>>6)|((destination.y>>6)<<16));
            var props=CK3Props3DRenderer.Instance;
            if(props!=null)props.MarkChunkDirtyAt(prior.x,prior.y);
            w.sim_object_zones.setBuildingsDirty(prior.chunk);
            b.clearTiles();b.clearZones();prior.zone.removeBuildingMain(b);
            b.current_tile=destination;b.data.mainX=destination.x;b.data.mainY=destination.y;
            b.current_position=destination.pos;
            destination.zone.addBuildingMain(b);b.fillTiles();b.setPositionDirty();b.updatePosition();
            b.checkDirtyTiles();w.sim_object_zones.setBuildingsDirty(destination.chunk);
            if(props!=null)props.MarkChunkDirtyAt(destination.x,destination.y);
        }
        static bool Relocate(Building building,WorldTile where)
        {
            if(where==null || building?.current_tile==null || building.isUnderConstruction() ||
                building.asset.transform_tiles_to_tile_type!=null || building.asset.transform_tiles_to_top_tiles!=null)return false;
            var prior=building.current_tile;
            try
            {
                PlaceAt(building,where);
                if(where.building==building && building.current_tile==where)return true;
            }
            catch(Exception ex){UnityEngine.Debug.LogWarning("[Four Gates] Block relocation: "+ex);}
            if(building.current_tile!=prior)PlaceAt(building,prior);
            return false;
        }
        static bool TownPlan(Fort f,bool loading)
        {
            var p=f.Plan;var c=f.City;
            if(p.Square<0)return loading;
            // WorldBox owns the bonfire position and the city anchor. Do
            // not move or substitute it during construction, expansion or load.
            if(!loading && p.SurveyDone && f.Inner==null)
            {
                // A single bounded pass for empty houses. Never reassign a
                // resident, replace a household ID, or relocate a lived-in lot.
                int tested=0;
                for(int i=0;i<c.buildings.Count && tested<32;i++)
                {
                    var b=c.buildings[i];
                    if(b?.asset?.type!="type_house" || !b.isUsable() || b.isUnderConstruction() ||
                        b.residents.Count!=0 || ResidentWorld.InHouse(b)>0 || b.current_tile==null)continue;
                    int old=Local(p,b.current_tile);
                    if(!p.Inside(old))continue;
                    tested++;
                    int plot=Parcel(f,b.asset,b,old,false);
                    if(plot<0)continue;
                    if(Relocate(b,Tile(p,plot)))p.Rehoused++;
                }
                if(p.Rehoused!=0 || p.FireMoved!=0)
                {
                    for(int i=0;i<P.Count;i++)
                    {
                        if(!p.Inside(i) || (p.Land[i]&P.Water)!=0)continue;
                        p.Land[i]=Sample(Tile(p,i),c);
                    }
                    CitadelStreets.Layout(p);
                }
            }
            if(f.Inner==null)c.recalculateCityTile();
            if(loading || p.FireMoved>0 || p.Rehoused>0)TouchArea(f);
            return true;
        }
        static void Pave(Fort f,ref int budget)
        {
            var p=f.Plan;
            int checkedCount=0;int prior=f.StreetWork;
            while(f.StreetWork<p.Streets.Count && budget>0 && ++checkedCount<=12)
            {
                int k=p.Streets[f.StreetWork++];
                var tile=Tile(p,k);
                if(tile==null || tile.Type.road || tile.building!=null || tile.isOnFire() ||
                    tile.Type.block || tile.Type.lava || tile.zone?.city!=null && tile.zone.city!=f.City)continue;
                if((p.Land[k]&P.Water)!=0)
                {
                    if((p.Land[k]&P.Bridge)==0 || !tile.Type.ocean || !tile.isGoodForBoat())continue;
                    // The deck is a separate pedestrian surface. Keep the
                    // native ocean layer, sea region, boat AI and physics.
                    if(walls[tile.tile_id]==0 || walls[tile.tile_id]==3)
                    {
                        walls[tile.tile_id]=3;
                        p.Land[k]|=P.Road|P.Walk;
                        p.Dirty();budget--;
                    }
                    continue;
                }
                else if(!tile.Type.ground || tile.zone?.city!=f.City)continue;
                if(Blocked(tile))continue;
                // Only dry, empty ground may receive a native road.
                MapAction.terraformTop(tile,TopTileLibrary.road,TerraformLibrary.nothing);
                if(tile.Type.road)p.Land[k]|=P.Road|P.Walk;
                var props=CK3Props3DRenderer.Instance;
                if(props!=null)props.MarkChunkDirtyAt(tile.x,tile.y);
                budget--;
            }
            if(!f.HasStreetWork || prior/60!=f.StreetWork/60)f.Rebuild=15;
        }
        [HarmonyPatch(typeof(CityBehBuild),nameof(CityBehBuild.tryToBuildInZones))]
        internal static class Lots
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static bool Prefix(List<TileZone> __0,BuildingAsset __1,City __2,ref WorldTile __result)
            {
                if(walls==null || __2==null || __1==null || !byCity.TryGetValue(__2.id,out var f) || !f.Plan.SurveyDone ||
                    __1.docks || __1.needs_farms_ground || __1.type=="type_bonfire")return true;
                if(__1.type!="type_house" && !__1.storage && !__1.build_place_center)return true;
                int k=Parcel(f,__1,null,f.Plan.Square,__1.type!="type_house",__0);
                if(k<0)return true;
                __result=Tile(f.Plan,k);return false;
            }
        }
    }
}
