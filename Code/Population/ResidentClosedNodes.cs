using System.Collections.Generic;
using PathStep=EpPathFinding.cs.Node;

namespace CK3TabletopMod
{
    // Reset every visit, including repeats and any unmarked node. This
    // preserves the search trace until the next request. The only avoided
    // reference stores write null to a field that is already null.
    internal static class ResidentClosedNodes
    {
        internal static void Clear(List<PathStep> nodes)
        {
            int count=nodes.Count;
            for(int i=0;i<count;i++)
            {
                var step=nodes[i];
                step.heuristicStartToEndLen=0;
                step.startToCurNodeLen=0;
                step.heuristicCurNodeToEndLen=null;
                step.isOpened=false;
                step.isClosed=false;
                if(!ReferenceEquals(step.parent,null))step.parent=null;
            }
            nodes.Clear();
        }
    }
}
