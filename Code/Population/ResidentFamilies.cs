using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal static int FamilyMembers(long id) { return CountOf(families,id); }
    }

    // In a developed world there can be many more families than active
    // actors. Only a dirty family has its member list and preserve flag reset.
    // Retain all native Family objects, callbacks and removal procedures.
    internal static class ResidentFamilies
    {
        static readonly List<Family> changed = new List<Family>();
        static bool rebuilding, check = true;
        static int version;
        internal static int Passes { get; private set; }
        internal static int Skipped { get; private set; }

        internal static void Clear()
        {
            rebuilding = false;
            check = true;
            changed.Clear();
            Passes = Skipped = 0;
        }

        static bool Active(FamilyManager manager)
        {
            return ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                manager.Count >= 512 && manager.GetType() == typeof(FamilyManager) &&
                manager == World.world.families;
        }

        // Both serial and parallel callers join here. Observe the real
        // dirty flags, including requests from other mods, in one list pass.
        internal static void Refresh(FamilyManager manager)
        {
            if (!manager.isUnitsDirty()) return;
            if (rebuilding || !Active(manager) || manager._dirty_list || manager.list.Count != manager.Count)
            {
                manager.beginChecksUnits();
                return;
            }
            Passes++;
            rebuilding = true;
            try
            {
                var list = manager.list;
                for (int i = 0; i < list.Count; i++)
                {
                    var family = list[i];
                    if (!family.isDirtyUnits()) continue;
                    changed.Add(family);
                    family.clearListUnits();
                }
                manager.updateDirtyUnits();
                manager._dirty_units = false;
                // This pass inspected every dirty object, including those
                // created by a new family, and will flag any candidates below.
                version = manager.version;
                for (int i = 0; i < changed.Count; i++)
                {
                    var family = changed[i];
                    family.unDirty();
                    if (family.isReadyForRemoval()) check = true;
                }
            }
            catch
            {
                check = true;
                throw;
            }
            finally
            {
                changed.Clear();
                rebuilding = false;
            }
        }

        internal static void Preserve()
        {
            if (!rebuilding)
            {
                check = true;
                ResidentWorld.KeepFamilies();
                return;
            }
            for (int i = 0; i < changed.Count; i++)
                if (ResidentWorld.FamilyMembers(changed[i].id) > 0) changed[i].preserveAlive();
        }

        // A family becomes removable only after a membership rebuild. Force
        // the original scan on structural changes and after external passes.
        internal static bool NeedsCheck(FamilyManager manager)
        {
            return check || manager.version != version || manager.isUnitsDirty();
        }

        static void Cleanup(BaseSystemManager system)
        {
            var manager = system as FamilyManager;
            if (manager == null || !Active(manager))
            {
                if (manager != null) check = true;
                system.checkDeadObjects();
                return;
            }
            if (!NeedsCheck(manager))
            {
                Skipped++;
                return;
            }
            manager.checkDeadObjects();
            version = manager.version;
            check = false;
        }

        [HarmonyPatch(typeof(MapBox),"checkMetaObjectsDestroy")]
        internal static class Deaths
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var before = AccessTools.Method(typeof(BaseSystemManager),nameof(BaseSystemManager.checkDeadObjects));
                var after = AccessTools.Method(typeof(ResidentFamilies),nameof(Cleanup));
                foreach (var op in instructions)
                {
                    if (op.Calls(before))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = after;
                    }
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(Family),nameof(Family.isFull))]
        internal static class Capacity
        {
            static void Postfix(Family __instance, ref bool __result)
            {
                if (__result || !ResidentWorld.Enabled || __instance.data == null) return;
                int n = ResidentWorld.FamilyMembers(__instance.id);
                if (n > 0) __result = n + __instance.units.Count > __instance.getActorAsset().family_limit;
            }
        }
    }
}
