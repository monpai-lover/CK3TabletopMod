namespace CK3TabletopMod
{
    // Only change the size of a native job. Render data indices, sort order,
    // the actor list and all actual draw calls remain under game control.
    internal static class ResidentRenderSlices
    {
        internal static int Width(int n,bool compatible)
        {
            if(!compatible || n<128 || n>8192)return 256;
            return n<240 ? 24 : 48;
        }
    }
}
