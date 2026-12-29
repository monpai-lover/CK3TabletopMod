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
        internal static void Clear() { ready=null; Applied=EarlySkips=0; }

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
                    for (int left=n;left>0;left--)
                    {
                        var b=items[cursor];
                        if (++cursor==n) cursor=0;
                        if (!b.isAlive()) continue;
                        if (b.asset.type!=pType) {skipped++;continue;}
                        if ((__instance._only_with_resources && !b.hasResourcesToCollect()) ||
                            !b.isUsable() || (__instance._only_non_targeted && b.current_tile.isTargeted())) continue;
                        if (b.current_tile.isSameIsland(pActor.current_tile))
                        {
                            EarlySkips+=skipped;
                            __result = b;
                            return false;
                        }
                        fallback = b;
                    }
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
