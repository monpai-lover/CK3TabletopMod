using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Only an owned autosave may use parallel terrain rows or the
        // cached names. Manual saves keep the original serialization.
        [HarmonyPatch(typeof(SavedMap),nameof(SavedMap.create))]
        internal static class PaletteScope
        {
            [ThreadStatic] static ResidentPalette current;
            internal static int Uses { get; private set; }

            static void Prefix(SavedMap __instance,out ResidentPalette __state)
            {
                __state = current;
                current = AutoScope.request && __instance.tileMap != null && __instance.tileMap.Count == 0 ?
                    new ResidentPalette(__instance.tileMap) : null;
            }

            static void Finalizer(ResidentPalette __state) { current = __state; }

            static string Label(SavedMap map, WorldTile tile)
            {
                var cache = current;
                if (cache == null) return map.getWholeTileIDForSave(tile);
                string bottom = tile.main_type.id;
                var top = tile.top_type;
                return top == null ? bottom : cache.Pair(bottom,top.id);
            }

            static int Lookup(SavedMap map,string id)
            {
                var cache = current;
                if (cache == null) return map.getTileMapID(id);
                if (map.tileMap.Count == 0) Uses++;
                return cache.ID(id);
            }

            internal static int SplitUses { get; private set; }

            internal static int OwnerSteps { get; private set; }

            // Parallel terrain workers read only terrain, immutable visual
            // properties and existing palettes. The owner can prepare the
            // actor rows in native list order while they work. Building
            // callbacks, custom preview work and publishing still run here.
            static bool CanOverlap(SavedMap map)
            {
                if(map.actors_data==null || map.actors_data.Count!=0 ||
                    ResidentDispatch.ReadyReaders<3 || World.world.units.Count<512 ||
                    !ResidentGrid.Unmodified(typeof(Actor),"prepareForSave") ||
                    !ResidentGrid.Unmodified(typeof(BaseSystemData),"save") ||
                    !ResidentGrid.Unmodified(typeof(ActorEquipment),"getDataForSave") ||
                    !ResidentGrid.Unmodified(typeof(Building),"getColorForMinimap"))return false;
                foreach(var method in Harmony.GetAllPatchedMethods())
                {
                    if(method.DeclaringType!=typeof(Actor) || !method.Name.StartsWith("save",StringComparison.Ordinal))continue;
                    var patch=Harmony.GetPatchInfo(method);
                    if(patch!=null)foreach(var id in patch.Owners)if(id!=Main.ModGuid)return false;
                }
                return true;
            }

            static bool TryRows(SavedMap map,out ResidentPrepared<Actor,ActorData> prepared)
            {
                prepared=null;
                if(current==null || !AutoScope.request)return false;
                Action actors=null;
                if(CanOverlap(map))
                {
                    var ready=new ResidentPrepared<Actor,ActorData>(World.world.units.Count);
                    prepared=ready;
                    actors=()=>
                    {
                        foreach(var unit in World.world.units)
                        {
                            if(!unit.isAlive() || unit.asset.skip_save)continue;
                            unit.prepareForSave();
                            ready.Note(unit,unit.data,unit.id);
                        }
                    };
                }
                bool split=ResidentGround.Fill(map,actors);
                // A changed tile can still request a serial terrain fallback.
                // Already completed actor rows keep their tickets either way.
                if(prepared!=null && prepared.Remaining>map.actors_data.Capacity)
                    map.actors_data.Capacity=prepared.Remaining;
                if(!split)return false;
                Uses++;
                SplitUses++;
                return true;
            }

            static void PrepareUnit(Actor unit,ResidentPrepared<Actor,ActorData> prepared)
            {
                if(prepared!=null && prepared.Take(unit,unit.data,unit.id))OwnerSteps++;
                else unit.prepareForSave();
            }

            // Intercept the one unmodified foreach after the unit callbacks.
            // Return the native iterator unchanged on any unsupported shape.
            static void BindBuildings(List<CodeInstruction> ops)
            {
                var method=AccessTools.Method(typeof(SimSystemManager<Building,BuildingData>),
                    "GetEnumerator",Type.EmptyTypes);
                if(method==null || method.ReturnType!=typeof(IEnumerator<Building>))return;
                int actor=ops.FindLastIndex(op=>op.Calls(AccessTools.Method(typeof(PaletteScope),nameof(PrepareUnit))));
                if(actor<0)return;
                int read=ops.FindIndex(op=>op.Calls(method));
                if(read<=actor || read+19>=ops.Count || ops[read].labels.Count!=0 ||
                   ops[read].blocks.Count!=0 || ops.FindLastIndex(op=>op.Calls(method))!=read ||
                   !ops[read-1].LoadsField(AccessTools.Field(typeof(MapBox),nameof(MapBox.buildings))) ||
                   !ops[read+7].LoadsField(AccessTools.Field(typeof(Building),nameof(Building.data))) ||
                   !ops[read+8].LoadsField(AccessTools.Field(typeof(BuildingData),nameof(BuildingData.state))) ||
                   !ops[read+9].LoadsConstant((long)BuildingState.Removed) ||
                   ops[read+10].opcode!=OpCodes.Beq_S && ops[read+10].opcode!=OpCodes.Beq ||
                   !ops[read+12].Calls(AccessTools.Method(typeof(Building),nameof(Building.prepareForSave))) ||
                   !ops[read+14].LoadsField(AccessTools.Field(typeof(SavedMap),nameof(SavedMap.buildings))) ||
                   !ops[read+16].LoadsField(AccessTools.Field(typeof(Building),nameof(Building.data))) ||
                   !ops[read+17].Calls(AccessTools.Method(typeof(List<BuildingData>),"Add")) ||
                   !ops[read+19].Calls(AccessTools.Method(typeof(System.Collections.IEnumerator),"MoveNext")))return;
                ops[read].opcode=OpCodes.Call;
                ops[read].operand=AccessTools.Method(typeof(PaletteScope),nameof(Buildings));
                ops.Insert(read,new CodeInstruction(OpCodes.Ldarg_0));
            }

            static IEnumerator<Building> Buildings(BuildingManager source,SavedMap map)
            {
                if(current!=null && AutoScope.request && ResidentBuildingRows.TryAppend(source,map))
                    return ((IEnumerable<Building>)Array.Empty<Building>()).GetEnumerator();
                return source.GetEnumerator();
            }

            // Both paths stay inside the existing pair of pool scopes. Never
            // branch over the metadata, actor or building save callbacks.
            static void EnableRows(List<CodeInstruction> ops,ILGenerator generator)
            {
                var blank = AccessTools.Field(typeof(string),nameof(string.Empty));
                var ids = AccessTools.Field(typeof(SavedMap),nameof(SavedMap.tileArray));
                var lengths = AccessTools.Field(typeof(SavedMap),nameof(SavedMap.tileAmounts));
                int begin = ops.FindIndex(op=>op.LoadsField(blank));
                int end = ops.FindIndex(op=>op.StoresField(lengths));
                if (begin<4 || end<=begin+12 || end+1>=ops.Count ||
                    begin!=ops.FindLastIndex(op=>op.LoadsField(blank)) ||
                    end!=ops.FindLastIndex(op=>op.StoresField(lengths)) ||
                    ops[begin-4].opcode!=OpCodes.Newobj || ops[begin-2].opcode!=OpCodes.Newobj ||
                    !(ops[begin-2].operand is System.Reflection.ConstructorInfo ctor) ||
                    ctor.DeclaringType!=typeof(ListPool<int[]>) ||
                    ops[begin+1].opcode!=OpCodes.Stloc_2 || ops[begin+2].opcode!=OpCodes.Ldc_I4_0 ||
                    !ops[end-4].StoresField(ids) || ops[end+1].blocks.Count!=0) return;
                begin+=2;
                for (int i=begin; i<=end; i++) if (ops[i].blocks.Count!=0) return;
                var prepare=AccessTools.Method(typeof(Actor),nameof(Actor.prepareForSave));
                int actor=ops.FindIndex(op=>op.Calls(prepare));
                if(actor<=end+1 || actor!=ops.FindLastIndex(op=>op.Calls(prepare)) ||
                    ops[actor].blocks.Count!=0 || ops[actor].labels.Count!=0)return;
                var local=generator.DeclareLocal(typeof(ResidentPrepared<Actor,ActorData>));
                ops[actor].opcode=OpCodes.Call;
                ops[actor].operand=AccessTools.Method(typeof(PaletteScope),nameof(PrepareUnit));
                ops.Insert(actor,new CodeInstruction(OpCodes.Ldloc,local));
                Label complete = generator.DefineLabel();
                ops[end+1].labels.Add(complete);
                ops.InsertRange(begin,new[]{
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldloca,local),
                    new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(PaletteScope),nameof(TryRows))),
                    new CodeInstruction(OpCodes.Brtrue,complete)
                });
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input,ILGenerator generator)
            {
                var ops = new List<CodeInstruction>(input);
                var id = AccessTools.Method(typeof(SavedMap),nameof(SavedMap.getTileMapID),new[]{typeof(string)});
                var name = AccessTools.Method(typeof(SavedMap),nameof(SavedMap.getWholeTileIDForSave),new[]{typeof(WorldTile)});
                if (id?.ReturnType != typeof(int) || name?.ReturnType != typeof(string) || id.IsStatic || name.IsStatic)
                    return ops;
                if (ops.FindAll(op=>op.Calls(name)).Count != 1 || ops.FindAll(op=>op.Calls(id)).Count != 2)
                    return ops;
                EnableRows(ops,generator);
                BindBuildings(ops);
                foreach (var op in ops)
                {
                    if (op.Calls(name)) op.operand = AccessTools.Method(typeof(PaletteScope),nameof(Label));
                    else if (op.Calls(id)) op.operand = AccessTools.Method(typeof(PaletteScope),nameof(Lookup));
                    else continue;
                    op.opcode = OpCodes.Call;
                }
                return ops;
            }
        }
    }
}
