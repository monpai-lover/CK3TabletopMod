using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // When a town has no active free worker, wake one existing adult at
        // their true street or home position. Do not create new residents.
        internal static Actor CallFortBuilder(City city,ref int offset)
        {
            if(!Enabled || Config.worldLoading || CK3NativeEngine.IsActive)return null;
            var town=Get(city);
            if(town==null || town.Unsettled || town.Count==0)return null;
            int n=System.Math.Min(12,town.Count);
            for(int j=0;j<n;j++)
            {
                if(offset>=town.Count)offset=0;
                var r=town.Members[offset++];
                if(r.Empty || r.Child || r.Hungry || (r.Full?.lover??r.Packed.Lover)>=0)continue;
                var trip=r.Journey;
                var tile=trip?.Tile??HomeTile(r);
                if(tile==null || !Walkable(tile,city))continue;
                return Admit(r,tile,trip?.Tile==null?tile.pos:trip.Position,16);
            }
            return null;
        }
    }
}
namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        [HarmonyPatch(typeof(ResidentWorld),"CanRest")]
        internal static class BuilderLease
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            static void Postfix(Actor __0,ref bool __result)
            {
                if(__result && __0!=null && workers.TryGetValue(__0,out var job) && job.Valid)__result=false;
            }
        }
    }
}
