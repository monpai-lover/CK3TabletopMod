using System;
using System.Collections.Generic;
using HarmonyLib;
using ai.behaviours;

namespace CK3TabletopMod
{
    // A common actor search visits the eight neighbors even when nearly
    // every chunk is empty. Iterate the very same random sequences directly.
    // Keep the last match on a different island as the native fallback.
    internal static class ResidentSearch
    {
        static bool? ready;
        internal static long Applied { get; private set; }
        internal static long EarlySkips { get; private set; }
        static AccessTools.FieldRef<List<Building>,int> revision;
        struct Neighborhood
        {
            internal ResidentForageDemand Activity;
            internal Patch Positions;
            internal void Changed()
            {
                Activity=default;
                Positions?.Reset();
            }
            internal ResidentForageList Read(MapChunk chunk,List<Building> source)
            {
                int version=revision(source);
                if(!Activity.Repeated(source,version))return null;
                if(Positions==null)Positions=new Patch();
                return Positions.Read(chunk,source,version);
            }
        }
        static Neighborhood[] grid;

        // BuildingAsset.type is public. Check the distinct templates on each
        // hit as well as the chunk's list stamp. Never freeze a target object.
        sealed class Patch
        {
            struct Entry
            {
                internal BuildingAsset Asset;
                internal string Type;
            }
            readonly List<Entry> templates = new List<Entry>();
            readonly ResidentForageList index = new ResidentForageList();

            internal void Reset()
            {
                templates.Clear();
                index.Reset();
            }

            bool Matches(List<Building> source,int version)
            {
                if (!index.Matches(source,version)) return false;
                for (int i=0;i<templates.Count;i++)
                {
                    var t=templates[i];
                    if (!ReferenceEquals(t.Type,t.Asset.type)) return false;
                }
                return true;
            }

            internal ResidentForageList Read(MapChunk chunk,List<Building> source,int version)
            {
                if (Matches(source,version)) return index;
                Reset();
                for (int i=0;i<source.Count;i++)
                {
                    var b=source[i];
                    var asset=b?.asset;
                    // After disposal an old chunk can still hold a pooled
                    // handle. It belongs to no valid index until rebuilt.
                    if (asset==null || b.current_tile?.chunk!=chunk) { Reset(); return null; }
                    int t=templates.Count-1;
                    while(t>=0 && !ReferenceEquals(templates[t].Asset,asset)) t--;
                    if (t<0) templates.Add(new Entry { Asset=asset, Type=asset.type });
                    int kind=Kind(asset.type);
                    if (kind!=0) index.Add(kind,i);
                }
                if (version!=revision(source)) { Reset(); return null; }
                index.Stamp(source,version);
                return index;
            }
        }

        internal static void Clear()
        {
            ready=null;
            Applied=EarlySkips=0;
            revision=null;
            grid=null;
        }

        internal static void Setup()
        {
            var chunks=World.world.map_chunk_manager?.chunks;
            grid=null;
            if (chunks==null || chunks.Length==0 ||
                !ResidentGrid.Unmodified(typeof(Building),"setTemplate") ||
                !ResidentGrid.Unmodified(typeof(Building),"setBuilding") ||
                !ResidentGrid.Unmodified(typeof(Building),"Dispose")) return;
            var field=typeof(List<Building>).GetField("_version",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            if (field?.FieldType!=typeof(int)) return;
            try
            {
                revision=AccessTools.FieldRefAccess<List<Building>,int>(field);
                grid=new Neighborhood[chunks.Length];
            }
            catch (ArgumentException) { }
            catch (MemberAccessException) { }
            catch (NotSupportedException) { }
        }

        internal static void Invalidate(Building b)
        {
            if (grid==null) return;
            var chunk=b?.current_tile?.chunk;
            if (chunk!=null && (uint)chunk.id<(uint)grid.Length) grid[chunk.id].Changed();
        }

        [HarmonyPatch(typeof(Building),"setTemplate")]
        internal static class ChangedTemplate
        {
            static void Prefix(Building __instance) { Invalidate(__instance); }
        }

        static int Kind(string type)
        {
            return type=="type_fruits" ? 1 : type=="type_vegetation" ? 2 : 0;
        }

        // Draw the same starting slot before calling this method. A full
        // miss must preserve the last eligible choice on another island.
        internal static Building FromChunk(MapChunk chunk,int start,string type,BehFindBuilding task,
            WorldTile origin,bool indexed,out Building other,out int skipped)
        {
            other=null;
            var list=chunk.objects.buildings_all;
            int n=list.Count;
            skipped=0;
            int kind=indexed && n>=12 && grid!=null && (uint)chunk.id<(uint)grid.Length ? Kind(type) : 0;
            if (kind!=0)
            {
                var index=grid[chunk.id].Read(chunk,list);
                if (index!=null)
                {
                    var row=index.Read(kind,start);
                    int k;
                    skipped=n;
                    while ((k=row.Next())>=0)
                    {
                        var b=list[k];
                        skipped--;
                        if (!b.isAlive() || (task._only_with_resources && !b.hasResourcesToCollect()) ||
                            !b.isUsable() || (task._only_non_targeted && b.current_tile.isTargeted())) continue;
                        if (b.current_tile.isSameIsland(origin))
                        {
                            skipped-=n-1-(k>=start ? k-start : n-start+k);
                            return b;
                        }
                        other=b;
                    }
                    return null;
                }
            }
            for (int left=n;left>0;left--)
            {
                var b=list[start];
                if (++start==n) start=0;
                if (!b.isAlive()) continue;
                if (b.asset.type!=type) {skipped++;continue;}
                if ((task._only_with_resources && !b.hasResourcesToCollect()) ||
                    !b.isUsable() || (task._only_non_targeted && b.current_tile.isTargeted())) continue;
                if (b.current_tile.isSameIsland(origin)) return b;
                other=b;
            }
            return null;
        }

        static bool Compatible()
        {
            if (!ResidentGrid.Unmodified(typeof(BehFindBuilding),"findBuildingType") ||
                !ResidentGrid.Unmodified(typeof(City),"getBuildingOfType") ||
                !ResidentGrid.Unmodified(typeof(Toolbox),"getBuildingsTypeFromChunk") ||
                !ResidentGrid.Unmodified(typeof(Finder),"getBuildingsFromChunk") ||
                !ResidentGrid.Unmodified(typeof(Building),"hasResourcesToCollect") ||
                !ResidentGrid.Unmodified(typeof(Building),"isUsable") ||
                !ResidentGrid.Unmodified(typeof(WorldTile),"isTargeted")) return false;
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Randy)))
                if (m.Name=="LoopRandom" && Harmony.GetPatchInfo(m)!=null) return false;
            return true;
        }

        static bool Enabled()
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return false;
            if (!ready.HasValue) ready=Compatible();
            return ready.Value;
        }

        [HarmonyPatch(typeof(BehFindBuilding),"findBuildingType")]
        internal static class Nearby
        {
            static bool Prefix(BehFindBuilding __instance,Actor pActor,string pType,ref Building __result)
            {
                if (!Enabled()) return true;
                Applied++;
                var around = Toolbox.getAllChunksFromTile(pActor.current_tile);
                var chunks = new RandomArrayEnumerator<MapChunk>(around.Item1,around.Item2);
                var map = World.world.map_chunk_manager;
                int skipped=0;
                Building fallback = null;
                while (chunks.MoveNext())
                {
                    var home = chunks.Current.tiles[0].chunk;
                    var chunk = map.get(home.x,home.y);
                    // A radius-zero Finder still chooses an index in the
                    // singleton list. Preserve that draw even for an empty map.
                    Randy.randomInt(0,chunk==null ? 0 : 1);
                    if (chunk==null) continue;
                    // The stock enumerator chooses exactly one start, even
                    // for an empty list, then wraps once. A type mismatch
                    // cannot be eligible, regardless of its tile or stores.
                    var items=chunk.objects.buildings_all;
                    int n=items.Count;
                    int cursor=Randy.randomInt(0,n);
                    var found=FromChunk(chunk,cursor,pType,__instance,pActor.current_tile,true,
                        out var other,out var missed);
                    skipped+=missed;
                    if (found!=null)
                    {
                        EarlySkips+=skipped;
                        __result=found;
                        return false;
                    }
                    if (other!=null) fallback=other;
                }
                EarlySkips+=skipped;
                __result = fallback;
                return false;
            }
        }

        [HarmonyPatch(typeof(City),"getBuildingOfType")]
        internal static class InTown
        {
            static bool Matches(Building b,bool complete,bool free,TileIsland island)
            {
                return (!complete || (!b.isUnderConstruction() && b.isUsable())) &&
                    (!free || !b.current_tile.isTargeted()) && (island==null || b.current_island==island);
            }

            static bool Prefix(City __instance,string pBuildingTypeID,bool pCountOnlyFinished,
                bool pRandom,bool pOnlyFreeTile,TileIsland pLimitIsland,ref Building __result)
            {
                if (!Enabled()) return true;
                Applied++;
                __result = null;
                var rows = __instance.getBuildingListOfType(pBuildingTypeID);
                if (rows==null || rows.Count==0) return false;
                if (pRandom)
                {
                    var random = new RandomListEnumerator<Building>(rows);
                    while (random.MoveNext())
                    {
                        var b = random.Current;
                        if (!Matches(b,pCountOnlyFinished,pOnlyFreeTile,pLimitIsland)) continue;
                        __result = b;
                        break;
                    }
                }
                else
                {
                    foreach (var b in rows)
                    {
                        if (!Matches(b,pCountOnlyFinished,pOnlyFreeTile,pLimitIsland)) continue;
                        __result = b;
                        break;
                    }
                }
                return false;
            }
        }
    }
}
