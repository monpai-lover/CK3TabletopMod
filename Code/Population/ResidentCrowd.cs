using System;
namespace CK3TabletopMod
{
    // Reduce only lightweight street sprites as a world tile covers fewer
    // screen pixels. Close views always have the full budget. High resolution
    // cameras keep it for longer. No actor, itinerary or clock depends on this.
    internal static class ResidentCrowd
    {
        internal const int Close=800;
        internal static int Limit(float size,int height)
        {
            if(height<=0 || !(size>32) || float.IsInfinity(size))return Close;
            double range=32.0*Math.Max(1080,height)/1080.0;
            return size<=range ? Close : Math.Max(200,(int)Math.Ceiling(Close*range/size));
        }
    }
}
