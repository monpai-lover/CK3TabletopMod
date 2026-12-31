using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static class ResidentItems
    {
        // The native manager visits all items after any ownership change. Newly
        // created items and all held-to-free transitions are the only native
        // sources of new candidates. Unknown manager-wide signals stay global.
        static readonly HashSet<Item> pending = new HashSet<Item>();
        static bool local, scan = true;
        internal static long Incremental { get; private set; }
        internal static long Complete { get; private set; }

        internal static void Clear()
        {
            pending.Clear();
            scan = true;
            ResidentFavorites.Clear();
            ResidentChanges.Clear();
            edits.Clear();
            natural=null;
            Shrinks=0;
            Incremental = Complete = 0;
        }

        internal static bool AnyFavorite()
        {
            return ResidentFavorites.Any(World.world.items);
        }

        static readonly ResidentRemovals<Item> edits=new ResidentRemovals<Item>();
        static bool? natural;
        internal static int Shrinks { get; private set; }

        // Delay the list edit until the exact checkLists call that would
        // have rewritten it. Do not change the live set, callbacks or pool.
        [HarmonyPatch(typeof(MapBox),nameof(MapBox.checkSimManagerLists))]
        internal static class DirtyEquipment
        {
            static void Refresh(BaseSystemManager system)
            {
                if(ResidentChanges.Refresh(system))
                {
                    if(system is ItemManager)edits.Clear();
                    return;
                }
                if(!(system is ItemManager items) || !items._dirty_list)
                {
                    system.checkLists();
                    return;
                }
                if(items.Count<4096 || !ResidentWorld.Enabled || Config.worldLoading ||
                    CK3NativeEngine.IsActive || items!=World.world.items || items.GetType()!=typeof(ItemManager))
                {
                    edits.Clear();
                    items.checkLists();
                    return;
                }
                if(!natural.HasValue)
                    natural=System.Type.GetType("Mono.Runtime")!=null &&
                        ResidentGrid.Unmodified(typeof(CoreSystemManager<Item,ItemData>),nameof(ItemManager.checkLists)) &&
                        ResidentGrid.Unmodified(typeof(ItemManager),nameof(ItemManager.removeObject)) &&
                        ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.checkSimManagerLists));
                if(!natural.Value) { items.checkLists(); return; }
                if(edits.TryApply(items.list,items._hashset,items.version))
                {
                    items._dirty_list=false;
                    Shrinks++;
                }
                else items.checkLists();
                edits.Remember(items.list,items._hashset,items.version);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from=AccessTools.DeclaredMethod(typeof(BaseSystemManager),nameof(BaseSystemManager.checkLists));
                var to=AccessTools.Method(typeof(DirtyEquipment),nameof(Refresh));
                foreach(var op in instructions)
                {
                    if(op.Calls(from)) { op.opcode=OpCodes.Call; op.operand=to; }
                    yield return op;
                }
            }
        }

        static void Signal(ItemManager items, Item item)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading)
            {
                items.setDirty();
                return;
            }
            if (item != null) pending.Add(item);
            local = true;
            try { items.setDirty(); }
            finally { local = false; }
        }

        internal static void Release(ItemManager items, IList<long> ids)
        {
            for (int i = 0; i < ids.Count; i++) Signal(items,items.get(ids[i]));
        }

        [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.setDirty))]
        internal static class Unknown
        {
            static void Prefix() { if (!local) { scan = true; ResidentFavorites.Invalidate(); } }
        }

        [HarmonyPatch]
        internal static class Creation
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(ItemManager),"newItem");
                yield return AccessTools.Method(typeof(ItemManager),"loadObject");
            }
            static void Postfix(ItemManager __instance,Item __result)
            {
                ResidentChanges.Equipment.Entries?.Added(__instance._hashset,__result);
                if (__result == null || !ResidentWorld.Enabled || Config.worldLoading) return;
                pending.Add(__result);
                ResidentFavorites.Changed(__result);
            }
        }

        [HarmonyPatch]
        internal static class Changed
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Item),"setFavorite");
                yield return AccessTools.Method(typeof(Item),"addMod",new[] { typeof(ItemModAsset) });
                yield return AccessTools.Method(typeof(Item),"removeMod");
                yield return AccessTools.Method(typeof(Item),"clearUnit");
                yield return AccessTools.Method(typeof(Item),"clearCity");
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var dirty = AccessTools.Method(typeof(ItemManager),nameof(ItemManager.setDirty));
                var signal = AccessTools.Method(typeof(ResidentItems),nameof(Signal));
                foreach (var op in instructions)
                {
                    if (op.Calls(dirty))
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                        op.opcode = OpCodes.Call;
                        op.operand = signal;
                    }
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(Item),nameof(Item.setFavorite))]
        internal static class Mark
        {
            static void Postfix(Item __instance) { ResidentFavorites.Changed(__instance); }
        }

        [HarmonyPatch(typeof(ItemManager),nameof(ItemManager.removeObject))]
        internal static class Remove
        {
            static void Prefix(ItemManager __instance,Item pObject)
            {
                ResidentChanges.Equipment.Entries?.Removing(__instance._hashset,pObject);
            }
            static void Postfix(ItemManager __instance,Item pObject)
            {
                if(ResidentWorld.Enabled && __instance==World.world.items) edits.Removed(pObject);
                ResidentFavorites.Removed(pObject);
            }
        }

        [HarmonyPatch]
        internal static class Favorites
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(SelectedNanoBase),"clickFavoriteMeta");
                yield return AccessTools.Method(typeof(SelectedPowerTabTopButtons),"clickFavoriteMeta");
            }

            // CoreSystemObject.switchFavorite writes the field directly,
            // bypassing Item.setFavorite. Keep the user's click synchronous.
            static void Toggle(ICoreObject subject)
            {
                subject.switchFavorite();
                if (subject is Item item) ResidentFavorites.Changed(item);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from = AccessTools.Method(typeof(ICoreObject),nameof(ICoreObject.switchFavorite));
                var to = AccessTools.Method(typeof(Favorites),nameof(Toggle));
                foreach (var op in instructions)
                {
                    if (op.Calls(from))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = to;
                    }
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(FavoriteItemSpriteSwitcher), "hasAny")]
        internal static class Toolbar
        {
            static bool Prefix(ref bool __result)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || ScrollWindow.isWindowActive()) return true;
                __result = AnyFavorite();
                return false;
            }
        }

        [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.checkDeadObjects))]
        internal static class Cleanup
        {
            static bool Prefix(ItemManager __instance)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive)
                {
                    scan = true;
                    return true;
                }
                if (!__instance.isDirty()) return true;
                if (scan)
                {
                    scan = false;
                    pending.Clear();
                    Complete++;
                    return true;
                }
                Incremental++;
                var remove = __instance._to_remove;
                foreach (var item in pending)
                    if (item.data != null && __instance._hashset.Contains(item) && item.isReadyForRemoval())
                        remove.Add(item);
                pending.Clear();
                foreach (var item in remove) __instance.removeObject(item);
                remove.Clear();
                __instance._dirty = false;
                return false;
            }
        }
    }
}
