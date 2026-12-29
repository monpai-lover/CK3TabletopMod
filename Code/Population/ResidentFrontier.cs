using System;
using System.Runtime.CompilerServices;
using PathStep = EpPathFinding.cs.Node;

namespace CK3TabletopMod
{
    // The native search uses a double-ended queue even though it only
    // removes the minimum. A binary min-heap would change which equally
    // ranked tile wins. Store matching low/high pairs in a flat buffer and
    // consult live scores, since the search can improve an open node.
    internal static class ResidentFrontier
    {
        static PathStep[] slots = new PathStep[128];
        internal static int Count { get; private set; }

        internal static void Clear()
        {
            if (Count != 0) Array.Clear(slots,0,Count);
            Count=0;
        }

        // Node.CompareTo uses a signed difference and treats an unordered
        // difference as negative. Match that rule for exceptional scores too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Less(PathStep a,PathStep b)
        {
            return !(a.heuristicStartToEndLen-b.heuristicStartToEndLen >= 0f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Greater(PathStep a,PathStep b)
        {
            return a.heuristicStartToEndLen>b.heuristicStartToEndLen;
        }

        internal static void Push(PathStep node)
        {
            int pos=Count;
            if (pos==slots.Length) Array.Resize(ref slots,checked(pos*2));
            var a=slots;
            Count=pos+1;
            if (pos==0) { a[0]=node; return; }
            int pair=pos>>1;
            int side=pos&1;
            if (side==1)
            {
                // Finish a pair. Only the newly introduced side can rise.
                if (Less(node,a[pos-1]))
                {
                    a[pos]=a[pos-1];
                    side=0;
                }
            }
            else
            {
                // A lone low entry may displace its parent's high entry.
                int upper=((pair-1)&~1)+1;
                if (Greater(node,a[upper]))
                {
                    a[pos]=a[upper];
                    pair=(pair-1)>>1;
                    side=1;
                }
            }
            int slot=(pair<<1)+side;
            while (pair!=0)
            {
                int next=((pair-1)&~1)+side;
                var prev=a[next];
                if (side==0 ? !Less(node,prev) : !Greater(node,prev)) break;
                a[slot]=prev;
                slot=next;
                pair=slot>>1;
            }
            a[slot]=node;
        }

        internal static PathStep Pop()
        {
            int n=Count;
            if (n==0) throw new InvalidOperationException("Empty route queue");
            var a=slots;
            var first=a[0];
            var carry=a[--n];
            a[n]=null;
            Count=n;
            if (n==0) return first;
            int hole=0;
            while (true)
            {
                int high=hole+1;
                if (high<n && Greater(carry,a[high]))
                {
                    var smaller=a[high];
                    a[high]=carry;
                    carry=smaller;
                }
                int left=hole*2+2, right=left+2;
                int pick=left<n && Less(a[left],carry) ? left : -1;
                if (right<n && Less(a[right],pick<0 ? carry : a[pick])) pick=right;
                if (pick<0) break;
                a[hole]=a[pick];
                hole=pick;
            }
            a[hole]=carry;
            return first;
        }
    }
}
