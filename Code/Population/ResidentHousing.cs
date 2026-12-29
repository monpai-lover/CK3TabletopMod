using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    // An event can mean one citizen moved or one building changed state.
    // Still validate every home and interior at the native event, but only
    // rebuild the occupant lists whose membership may have changed.
    [HarmonyPatch(typeof(MapBox),"checkEventHouses")]
    internal static class ResidentHousing
    {
        static readonly HashSet<Building> changed = new HashSet<Building>();
        static bool initialized, scanning, retry;
        static Building first, second;
        static int resetIn;
        internal static void Clear()
        {
            changed.Clear();
            initialized = scanning = retry = false;
            first = second = null;
            resetIn = 0;
            safe=null;
            Checked=Deferred=0;
        }

        static void Mark(Building home)
        {
            if (!initialized || home == null) return;
            if (scanning) retry = true;
            if (!changed.Add(home)) return;
            if (changed.Count == 1) first = home;
            else if (changed.Count == 2) second = home;
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.setHomeBuilding))]
        static class MovingIn
        {
            static void Prefix(Building pBuilding) { Mark(pBuilding); }
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.clearHomeBuilding))]
        static class MovingOut
        {
            static void Prefix(Actor __instance) { Mark(__instance.home_building); }
        }

        [HarmonyPatch(typeof(ActorManager),"destroyObject")]
        static class Removed
        {
            static void Prefix(Actor pActor) { Mark(pActor.home_building); }
        }

        [HarmonyPatch(typeof(Building),"setTemplate")]
        static class Converted
        {
            static void Postfix(Building __instance)
            {
                if (initialized && __instance.asset.canBeOccupied()) Mark(__instance);
            }
        }

        static void Prepare(BuildingManager buildings)
        {
            foreach (var home in changed)
            {
                if (!buildings.occupied_buildings.Contains(home)) continue;
                home.residents.Clear();
                if (home.asset.docks) home.component_docks.clearBoatCounter();
            }
        }

        static void Include(Actor actor, Building home, int count)
        {
            // A move changes the old and new home. Avoid a hash lookup
            // for every other home on this common path.
            if (home == null || (count <= 2 ? home != first && home != second : !changed.Contains(home))) return;
            if (home.asset.docks) home.component_docks.increaseBoatCounter(actor);
            else home.residents.Add(actor.data.id);
        }

        static readonly ResidentTenants tenants=new ResidentTenants();
        static bool? safe;
        internal static long Checked, Deferred;

        static bool Available()
        {
            if(safe.HasValue)return safe.Value;
            safe=ResidentGrid.Unmodified(typeof(Actor),"checkHomeBuilding") &&
                ResidentGrid.Unmodified(typeof(Actor),"get_home_building") &&
                ResidentGrid.Unmodified(typeof(NanoObject),"isAlive") &&
                ResidentGrid.Unmodified(typeof(NanoObject),"GetHashCode") &&
                ResidentGrid.Unmodified(typeof(Building),"isUsable") &&
                ResidentGrid.Unmodified(typeof(Building),"isRuin") &&
                ResidentGrid.Unmodified(typeof(Building),"isRemoved") &&
                ResidentGrid.Unmodified(typeof(Building),"isOnRemove") &&
                ResidentGrid.Unmodified(typeof(Building),"isAbandoned") &&
                ResidentGrid.Unmodified(typeof(Building),"get_city") &&
                ResidentGrid.Unmodified(typeof(Docks),"increaseBoatCounter") &&
                ResidentGrid.Unmodified(typeof(Docks),"countBoatTypes") &&
                (Harmony.GetPatchInfo(AccessTools.Method(typeof(Building),"Equals",new[]{typeof(Building)}))?.Owners.Count??0)==0;
            return safe.Value;
        }

        static int CheckPrefix(List<Actor> actors,int count)
        {
            if(actors.Count<1536 || !Available())return 0;
            int through=actors.Count;
            tenants.Begin(actors,changed,first,second);
            try
            {
                if(!ResidentDispatch.RunBlocks(ResidentTenants.Parts,tenants.Work,null))return 0;
                for(int lane=0;lane<ResidentTenants.Parts;lane++)
                {
                    var row=tenants.Rows[lane];
                    for(int j=0;j<row.Count;j++)
                    {
                        var a=actors[row.Positions[j]];
                        Include(a,a.home_building,count);
                    }
                    if(row.Next<through){through=row.Next;break;}
                }
            }
            finally { tenants.End(); }
            Checked+=through;
            Deferred+=actors.Count-through;
            return through;
        }

        static bool Prefix(MapBox __instance)
        {
            var buildings = __instance.buildings;
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive)
            {
                if (initialized) Clear();
                return true;
            }
            if (!buildings.event_houses) return false;
            // A full refresh initializes the cache. Periodic reconciliation
            // also covers tools that write the resident set directly.
            if (!initialized || --resetIn <= 0 || changed.Count > 128)
            {
                initialized = true;
                resetIn = 128;
                changed.Clear();
                first = second = null;
                return true;
            }

            // The usual move is known up front. Refill those homes while
            // validating occupants, in the same order as the native loop.
            // A forced move during validation can also affect an earlier
            // occupant. Rebuild the complete changed set in that case.
            var actors = __instance.units.getSimpleList();
            int count = changed.Count;
            if (count != 0) Prepare(buildings);
            retry = false;
            scanning = true;
            try
            {
                for (int i = CheckPrefix(actors,count); i < actors.Count; i++)
                {
                    var actor = actors[i];
                    if (actor.home_building != null)
                    {
                        actor.checkHomeBuilding();
                        if (count != 0 && !retry) Include(actor, actor.home_building, count);
                    }
                    var inside = actor.inside_building;
                    if (inside != null && (!inside.isUsable() || inside.isAbandoned()))
                    {
                        actor.exitBuilding();
                        actor.cancelAllBeh();
                    }
                }
            }
            finally { scanning = false; }
            if (retry)
            {
                Prepare(buildings);
                count = changed.Count;
                for (int i = CheckPrefix(actors,count); i < actors.Count; i++)
                {
                    var actor = actors[i];
                    Include(actor, actor.home_building, count);
                }
            }
            changed.Clear();
            first = second = null;
            buildings.event_houses = false;
            return false;
        }
    }
}
