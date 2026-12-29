namespace CK3TabletopMod
{
    // Adapted from VillageHomeService.NearbyGround (f558a8234).
    // 17 and 49 are coprime. One bounded pass checks each position once.
    // If it fails the original finder still owns the request.
    internal static class ResidentNearby
    {
        internal static WorldTile Find(MapBox map,WorldTile at,City city,long id)
        {
            if(at?.region?.island==null || city==null || at.zone?.city!=city || id<0)return null;
            int start=(int)(id%49);
            for(int i=0;i<49;i++)
            {
                int cell=(start+i*17)%49;
                if(cell==24)continue;
                var t=map.GetTile(at.x+cell%7-3,at.y+cell/7-3);
                if(t?.zone?.city!=city || t.region?.island!=at.region.island ||
                    t.building!=null || t.isTargeted() || t.isOnFire())continue;
                var ground=t.Type;
                if(ground!=null && ground.ground && !ground.block && !ground.damage_units &&
                    !ground.damaged_when_walked && !ground.liquid && !ground.lava)return t;
            }
            return null;
        }
    }
}
