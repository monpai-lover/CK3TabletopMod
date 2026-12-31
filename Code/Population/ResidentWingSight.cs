using HarmonyLib;

namespace CK3TabletopMod
{
    // The centre, its random roll and the native per-kingdom cache remain
    // untouched. A single outer ring is a synchronous read, so adjacent
    // cells can share two negative relations within that one call.
    [HarmonyPatch(typeof(EnemyFinderContainer),"checkRange")]
    internal static class ResidentWingSight
    {
        static bool plain;
        internal static long Walks,Reused;

        internal static void Reset() { plain=false; Walks=Reused=0; }

        internal static void Begin()
        {
            Reset();
            var get=AccessTools.DeclaredMethod(typeof(MapChunkManager),"get",new[]{typeof(int),typeof(int)});
            plain=get!=null && (Harmony.GetPatchInfo(get)?.Owners.Count??0)==0 &&
                ResidentQueries.Local(typeof(EnemyFinderContainer),"checkRange") &&
                ResidentQueries.Local(typeof(EnemyFinderContainer),"findEnemiesOfKingdomInChunk") &&
                ResidentQueries.Local(typeof(KingdomManager),"getCivOrWildViaID") &&
                ResidentQueries.Local(typeof(Kingdom),"isEnemy") &&
                ResidentQueries.Local(typeof(WorldLawAsset),"isEnabled") &&
                ResidentQueries.Local(typeof(EnemyFinderData),"addEnemyList") &&
                ResidentQueries.Local(typeof(ChunkObjectContainer),"getUnits") &&
                ResidentQueries.Local(typeof(ChunkObjectContainer),"getBuildings");
        }

        internal static bool Prefix(EnemyFinderContainer __instance,EnemyFinderData pData,
            MapChunk pChunk,int pRange,int pSkipLessThan)
        {
            if (pRange!=1 || pSkipLessThan!=1 || !plain || !ResidentQueries.Ready ||
                ResidentLookout.ThreadId!=System.Threading.Thread.CurrentThread.ManagedThreadId || pChunk==null || __instance._kingdom?.asset==null) return true;
            var own=__instance._kingdom;
            var map=World.world.map_chunk_manager;
            var realms=World.world.kingdoms;
            bool peaceful=WorldLawLibrary.world_law_peaceful_monsters.isEnabled();
            Walks++;
            if (peaceful && own.asset.mobs) return false;
            var seen=new PatrolSight<MapChunk>();
            int hits=0;
            // Preserve native x-major order, including boundaries and the
            // order of the two lists within each enemy kingdom.
            for (int x=-1;x<=1;x++)
            for (int y=-1;y<=1;y++)
            {
                if (x==0 && y==0) continue;
                var c=map.get(pChunk.x+x,pChunk.y+y);
                if (c==null) continue;
                var objects=c.objects;
                var ids=objects.kingdoms;
                for (int i=0;i<ids.Count;i++)
                {
                    long id=ids[i];
                    if (seen.Friendly(id)) { hits++; continue; }
                    var other=realms.getCivOrWildViaID(id);
                    if (other==null) continue;
                    if ((peaceful && other.asset.mobs) || !own.isEnemy(other))
                    {
                        seen.Friend(id);
                        continue;
                    }
                    pData.addEnemyList(objects.getUnits(id));
                    pData.addEnemyList(objects.getBuildings(id));
                }
            }
            Reused+=hits;
            return false;
        }
    }
}
