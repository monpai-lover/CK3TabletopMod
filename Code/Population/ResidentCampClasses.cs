using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Without a kingdom, vanilla metadata uses the traits written into
        // the save, then the asset's civilization flag. A missing asset adds
        // to units, but neither the civilian count nor the creature count.
        internal sealed class CampClasses
        {
            readonly HashSet<long> sapient=new HashSet<long>();
            readonly Dictionary<Identity,int> kinds=new Dictionary<Identity,int>();

            internal CampClasses(SavedMap map)
            {
                if(map.subspecies!=null)
                    foreach(var type in map.subspecies)
                        if(type.saved_traits.Contains("prefrontal_cortex")) sapient.Add(type.id);
            }

            internal int Kind(Identity group)
            {
                if(kinds.TryGetValue(group,out int kind)) return kind;
                var assets=AssetManager.actor_library;
                if(!assets.has(group.Asset)) kind=-1;
                else if(sapient.Contains(group.Subspecies)) kind=1;
                else
                {
                    var asset=assets.get(group.Asset);
                    kind=asset==null ? -1 : asset.civ ? 1 : 0;
                }
                kinds.Add(group,kind);
                return kind;
            }
        }
    }
}
