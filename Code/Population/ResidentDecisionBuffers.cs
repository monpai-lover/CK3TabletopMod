using System;
namespace CK3TabletopMod
{
    internal static class ResidentDecisionBuffers
    {
        // The stock decision engine appends in priority order at used[layer].
        // After a reset all unoccupied slots remain null, including the entire
        // suffix of a layer which received fewer choices on a later call.
        internal static int Reset<T>(T[][] groups,int[] used) where T : class
        {
            if(groups==null || used==null || groups.Length!=used.Length) return -1;
            int total=0;
            for(int i=0;i<groups.Length;i++)
            {
                if(groups[i]==null || (uint)used[i]>(uint)groups[i].Length) return -1;
                total+=used[i];
            }
            for(int i=0;i<groups.Length;i++)
            {
                int n=used[i];
                if(n==0) continue;
                if(n==1) groups[i][0]=null;
                else Array.Clear(groups[i],0,n);
                used[i]=0;
            }
            return total;
        }
    }
}
