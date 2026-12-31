using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Rebuild on the native frame, after reset and before buildings. Each
    // output list has a single writer and receives actors in source order.
    // WorldTile, conquest and diplomacy checks stay on the calling thread.
    [HarmonyPatch(typeof(SimObjectsZones),"recalc")]
    internal static class ResidentGrid
    {
        static List<Actor> actors;
        static IslandsCalculator islands;
        static SimObjectsZones tiles;
        static readonly Action<int> index = Write;
        static readonly Action owner = Place;
        static readonly Action<int> separated = PlaceRange;
        static readonly Action diplomacy = CountCities;
        internal static int PlacementPasses { get; private set; }
        internal static int PartitionPasses { get; private set; }
        static readonly Action<int> distributed = Partition;
        static bool? supported;
        internal static int Passes { get; private set; }
        internal static int ClearPasses { get; private set; }
        static bool? canClear;
        internal static readonly ResidentTileLists Vacated = new ResidentTileLists();

        // addUnit enqueues a WorldTile only when it has no occupants. Each
        // list is unique and is touched by one lane. Only the caller clears
        // the source after the join. Nothing else has started rebuilding yet.
        [HarmonyPatch(typeof(SimObjectsZones),"clearTileUnits")]
        internal static class EmptyTiles
        {
            static List<WorldTile> items;
            static readonly Action<int> worker = ClearRange;
            static readonly Action caller = () => ClearRange(2);

            static void ClearRange(int lane)
            {
                var source = items;
                int start = lane*source.Count/3, end = (lane+1)*source.Count/3;
                for (int i=start; i<end; i++) source[i].clearUnits();
            }

            static bool Prefix(SimObjectsZones __instance)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                    __instance._to_clear_tiles.Count < 768 || items != null ||
                    __instance != World.world.sim_object_zones || !Compatible()) return true;
                if (!canClear.HasValue)
                    canClear = Unmodified(typeof(WorldTile),"clearUnits") &&
                        Unmodified(typeof(SimObjectsZones),"clearTileUnits") &&
                        Unmodified(typeof(WorldTile),"addUnit") && Unmodified(typeof(WorldTile),"hasUnits");
                if (!canClear.Value) return true;
                items = __instance._to_clear_tiles;
                try
                {
                    if (!ResidentDispatch.RunGrid(worker,caller)) return true;
                    Vacated.Begin(items);
                    items.Clear();
                    ClearPasses++;
                    return false;
                }
                finally { items = null; }
            }
        }

        internal static void Reset()
        {
            Vacated.Reset();
            slots=null;
            slotReady=false;
            Indexed=Invalidated=0;
            PlacementPasses=PartitionPasses=0;
            ResidentOccupancy.Reset();
            Passes = ClearPasses = 0;
            canClear = null;
            supported = null;
            compatibleBuildings = null;
            anchors = null;
            BuildingPasses = CommittedPasses = 0;
            sameSequence = null;
            committed = null;
            ready = null;
            buildings = null;
            foreach (var output in candidates) output.Clear();
        }

        internal static bool Unmodified(Type type, string name)
        {
            var method = AccessTools.Method(type,name);
            if (method == null) return false;
            var patches = Harmony.GetPatchInfo(method);
            if (patches != null)
                foreach (var id in patches.Owners)
                    if (id != Main.ModGuid) return false;
            return true;
        }

        static bool Compatible()
        {
            if (!supported.HasValue)
                supported = Unmodified(typeof(SimObjectsZones),"checkUnits") &&
                    Unmodified(typeof(SimObjectsZones),"addUnit") &&
                    Unmodified(typeof(IslandsCalculator),"recalcActors") &&
                    Unmodified(typeof(MapChunk),"clearObjects") &&
                    Unmodified(typeof(ChunkObjectContainer),"reset") &&
                    Unmodified(typeof(ChunkObjectContainer),"addActor") &&
                    Unmodified(typeof(City),"updateConquest");
            return supported.Value;
        }

        // The source list can be interleaved across zones. Gather candidates
        // concurrently with the actor rebuild, then commit in manager order.
        // The worker never changes towers, dock lists, or chunk containers.
        static readonly List<Building>[] candidates = {new List<Building>(),new List<Building>()};
        static readonly Action<int> combined = Combined;
        static SimObjectsZones ready;
        static List<Building> buildings;
        static HashSet<Building> committed;
        static bool? sameSequence;
        internal static int CommittedPasses { get; private set; }
        static bool? compatibleBuildings;
        static int expectedChunks;
        internal static int BuildingPasses { get; private set; }

        static void Combined(int operation)
        {
            switch (operation)
            {
                case 0: Write(1); break;
                case 1:
                    if(slotReady)
                    {
                        slots.Collect(anchors.Dirty,candidates[0]);
                        candidates[1].Clear();
                    }
                    else if(committed==null) Scan(0);
                    else anchors.ScanSet(committed,candidates);
                    break;
                case 2:
                    if(committed==null) Scan(1);
                    else Write(0);
                    break;
                default: Write(0); break;
            }
        }

        // The native HashSet version is checked against every membership
        // change. Other runtimes and unobserved writes retain the ordered
        // full scan. Only bind the optional Mono helpers on world entry.
        static ResidentBuildingSlots slots;
        static bool slotReady;
        internal static int Indexed { get; private set; }
        internal static int Invalidated { get; private set; }
        internal static int Changed { get { return slots?.Updates ?? 0; } }

        internal static void PrepareSlots()
        {
            var manager=World.world.buildings;
            var chunks=World.world.map_chunk_manager?.chunks;
            if(manager==null || chunks==null || manager._container.Count<1024 ||
                !Unmodified(typeof(BuildingManager),"addObject") ||
                !Unmodified(typeof(BuildingManager),"destroyObject") ||
                !Unmodified(typeof(Building),"Dispose") || !Unmodified(typeof(Building),"setBuilding"))return;
            var type=typeof(HashSet<Building>);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var method=type.GetMethod("InternalIndexOf",flags);
            var field=type.GetField("_version",flags);
            if(method==null || method.ReturnType!=typeof(int) || field?.FieldType!=typeof(int))return;
            try
            {
                var position=(ResidentBuildingSlots.Locate)Delegate.CreateDelegate(
                    typeof(ResidentBuildingSlots.Locate),method);
                var version=AccessTools.FieldRefAccess<HashSet<Building>,int>(field);
                var fresh=new ResidentBuildingSlots(position,set=>version(set));
                if(fresh.Build(manager._container._hashSet,chunks))slots=fresh;
            }
            catch(ArgumentException) { slots=null; }
            catch(MemberAccessException) { slots=null; }
            catch(NotSupportedException) { slots=null; }
        }

        [HarmonyPatch(typeof(BuildingManager),"addObject")]
        internal static class Created
        {
            static void Prefix(Building __0) { slots?.Touch(__0); }
        }

        [HarmonyPatch(typeof(BuildingManager),"destroyObject")]
        internal static class Removed
        {
            static void Prefix(Building __0) { slots?.Touch(__0); }
        }

        static ResidentAnchors anchors;
        internal static long Scanned { get { return (anchors?.Scanned ?? 0)+(slots?.Read ?? 0); } }
        internal static long Hits { get { return (anchors?.Hits ?? 0)+(slots?.Reused ?? 0); } }

        [HarmonyPatch(typeof(Building),"setBuilding")]
        internal static class Relocated
        {
            static void Prefix(Building __instance) { slots?.Touch(__instance); anchors?.Invalidate(__instance); ResidentSearch.Invalidate(__instance); }
        }

        [HarmonyPatch(typeof(Building),"Dispose")]
        internal static class Recycled
        {
            static void Prefix(Building __instance) { slots?.Touch(__instance); anchors?.Invalidate(__instance); ResidentSearch.Invalidate(__instance); }
        }

        static void Scan(int lane) { anchors.Scan(lane,buildings,candidates[lane]); }

        static bool SameOrder(List<Building> list,HashSet<Building> source)
        {
            if (list.Count!=source.Count) return false;
            int i=0;
            foreach(var item in source)
                if(!ReferenceEquals(item,list[i++]))return false;
            return true;
        }

        static bool Gather(SimObjectsZones zones)
        {
            if (!zones._buildings_dirty || zones._dirty_building_chunks.Count == 0) return false;
            if (!compatibleBuildings.HasValue)
                compatibleBuildings = Unmodified(typeof(SimObjectsZones),"checkBuildings") &&
                    Unmodified(typeof(BaseSimObject),"get_chunk") &&
                    Unmodified(typeof(MapChunk),"get_buildings_dirty") &&
                    Unmodified(typeof(Building),"setBuilding") && Unmodified(typeof(Building),"Dispose");
            if (!compatibleBuildings.Value) return false;
            var chunks = World.world.map_chunk_manager.chunks;
            if (chunks == null || chunks.Length == 0 || chunks[0] == null) return false;
            if (anchors == null) anchors = new ResidentAnchors(chunks);
            if (!anchors.Begin(chunks))
            {
                anchors = null;
                slots=null;
                return false;
            }
            expectedChunks = zones._dirty_building_chunks.Count;
            var manager=World.world.buildings;
            var container=manager._container;
            if(sameSequence==true && slots!=null)
            {
                if(slots.Refresh(container._hashSet))
                {
                    slotReady=true;
                    committed=container._hashSet;
                    return true;
                }
                Invalidated++;
                slots=null;
            }
            if (sameSequence==true && container._dirty_list)
            {
                committed=container._hashSet;
                return true;
            }
            buildings = manager.getSimpleList();
            if (!sameSequence.HasValue)
                sameSequence=Unmodified(typeof(SimSystemManager<Building,BuildingData>),"getSimpleList") &&
                    Unmodified(typeof(ObjectContainer<Building>),"getSimpleList") &&
                    Unmodified(typeof(ObjectContainer<Building>),"checkSimpleListDirty") &&
                    SameOrder(buildings,container._hashSet);
            return true;
        }

        internal static bool CommitBuildings(SimObjectsZones zones)
        {
            if (!ReferenceEquals(ready,zones)) return false;
            ready = null;
            if (expectedChunks != zones._dirty_building_chunks.Count) return false;
            foreach (var output in candidates)
            {
                for (int i=0; i<output.Count; i++)
                {
                    var b = output[i];
                    if (!b.isUsable()) continue;
                    var chunk = b.chunk;
                    if (!chunk.buildings_dirty) continue;
                    if (b.isCiv() && b.asset.docks)
                    {
                        // A dry dock can enter its removal animation inside
                        // hasOceanTiles, even while its state is still Normal.
                        var dock = b.component_docks;
                        bool wet = dock.hasOceanTiles();
                        if (!b.isUsable()) continue;
                        if (wet) dock.tiles_ocean[0].region.island.addDock(b);
                    }
                    chunk.objects.addBuilding(b);
                }
                output.Clear();
            }
            BuildingPasses++;
            return true;
        }

        static void Write(int i)
        {
            var list = actors;
            if (i != 0)
            {
                ResidentSpatialUpdates.ChangedActors.Index(list,null);
                return;
            }
            var all = islands.islands;
            for (int j = 0; j < all.Count; j++) all[j].actors.Clear();
            for (int j = 0; j < list.Count; j++)
            {
                var actor = list[j];
                if (actor.isAlive()) actor.current_tile.region.island.actors.Add(actor);
            }
        }

        static void PlaceRange(int operation)
        {
            if(operation==0)
            {
                Vacated.Fill(actors,tiles._to_clear_tiles);
                Vacated.End();
            }
            else if (buildings!=null || committed!=null) Combined(operation-1);
            else Write(operation==1 ? 1 : 0);
        }

        // Assign the two longer chunk rebuilds first. Tile occupants,
        // buildings and island rosters remain separate, single-writer jobs.
        static void Partition(int operation)
        {
            if (operation < 2) ResidentSpatialUpdates.ChangedActors.IndexPart(actors,null,operation);
            else PlaceRange(operation == 2 ? 0 : operation-1);
        }

        static void CountCities()
        {
            var list=actors;
            ResidentOccupancy.Separate=true;
            try
            {
                for(int i=0;i<list.Count;i++)
                {
                    var actor=list[i];
                    if(actor.isAlive()) tiles.addUnit(actor,actor.current_tile);
                }
            }
            finally { ResidentOccupancy.Separate=false; }
        }

        static void Place()
        {
            var list = actors;
            for (int i = 0; i < list.Count; i++)
            {
                var actor = list[i];
                if (actor.isAlive())
                {
                    Vacated.Assign(actor.current_tile);
                    tiles.addUnit(actor,actor.current_tile);
                }
            }
        }

        static bool Populate(IslandsCalculator calculator, SimObjectsZones zones)
        {
            ready = null;
            if (ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                actors == null && ResidentSpatialUpdates.ChangedActors.Ready &&
                World.world.sim_object_zones == zones && World.world.units.Count >= 512 && Compatible())
            {
                islands = calculator;
                tiles = zones;
                actors = World.world.units.getSimpleList();
                try
                {
                    bool includeBuildings = Gather(zones);
                    bool split=actors.Count>=1024 && canClear==true && tiles._to_clear_tiles.Count==0 &&
                        ResidentOccupancy.Available();
                    int jobs=includeBuildings ? (committed==null ? 4 : 3) : 2;
                    bool partition=split && actors.Count>=1536 && ResidentDispatch.WideGrid;
                    bool done=partition ? ResidentDispatch.RunBlocks(jobs+2,distributed,diplomacy) :
                        split ? ResidentDispatch.RunBlocks(jobs+1,separated,diplomacy) :
                        includeBuildings ? ResidentDispatch.RunBlocks(jobs,combined,owner) :
                        ResidentDispatch.RunGrid(index,owner);
                    if (done)
                    {
                        if(partition) PartitionPasses++;
                        if(split) PlacementPasses++;
                        if (includeBuildings) ready = zones;
                        if (committed!=null) CommittedPasses++;
                        if (slotReady) Indexed++;
                        Passes++;
                        return true;
                    }
                }
                finally { slotReady=false; Vacated.End(); actors = null; islands = null; tiles = null; buildings = null; committed = null; }
            }
            calculator.recalcActors();
            return false;
        }

        static void Finish(SimObjectsZones zones, bool populated)
        {
            if (!populated) zones.checkUnits();
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = new List<CodeInstruction>(instructions);
            var first = AccessTools.Method(typeof(IslandsCalculator),"recalcActors");
            var second = AccessTools.Method(typeof(SimObjectsZones),"checkUnits");
            int a = code.FindIndex(op => op.Calls(first));
            int b = code.FindIndex(op => op.Calls(second));
            if (a < 0 || a >= b || code.FindLastIndex(op => op.Calls(first)) != a ||
                code.FindLastIndex(op => op.Calls(second)) != b) return code;

            var paired = generator.DeclareLocal(typeof(bool));
            code[b].opcode = OpCodes.Call;
            code[b].operand = AccessTools.Method(typeof(ResidentGrid),nameof(Finish));
            code.Insert(b,new CodeInstruction(OpCodes.Ldloc,paired).MoveLabelsFrom(code[b]));
            code[a].opcode = OpCodes.Call;
            code[a].operand = AccessTools.Method(typeof(ResidentGrid),nameof(Populate));
            code.Insert(a+1,new CodeInstruction(OpCodes.Stloc,paired));
            code.Insert(a,new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[a]));
            return code;
        }
    }
}
