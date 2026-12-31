using HarmonyLib;
using System;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        static int impactSerial;
        // Mirror the native brush footprint. A three-tile gate takes one
        // strike per event, while two neighboring masonry cells take their
        // own hits. No terrain edits or extra building entities are needed.
        [HarmonyPatch(typeof(MapAction),nameof(MapAction.applyTileDamage))]
        internal static class Blast
        {
            [HarmonyPrepare] static bool Prepare(){return installing;}
            internal static void Postfix(WorldTile __0,float __1,TerraformOptions __2)
            {
                if(walls==null || structures.Count==0 || __0==null || __2==null ||
                   !__2.damage_buildings || __2.damage<=0)return;
                int stamp=unchecked(++impactSerial);
                var cells=Brush.get((int)__1).pos;
                for(int j=0;j<cells.Length;j++)
                {
                    int x=__0.x+cells[j].x,y=__0.y+cells[j].y;
                    if((uint)x>=MapBox.width || (uint)y>=MapBox.height)continue;
                    int id=y*width+x;
                    if(walls[id]==0 || !structures.TryGetValue(id,out var f) || !f.Alive)continue;
                    int part=f.Plan.PartOf[f.Plan.Local(x,y)]-1;
                    if(part<0 || part<4 && f.Blasts[part]==stamp)continue;
                    if(part<4)f.Blasts[part]=stamp;
                    f.Hit(part,__2.damage,null);
                }
            }
        }
    }
}
