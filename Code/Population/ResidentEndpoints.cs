using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using EpPathFinding.cs;

namespace CK3TabletopMod
{
    // The two coordinates are passed directly to setGrid. It reads the
    // integer components synchronously and retains only graph nodes.
    [HarmonyPatch(typeof(MapBox),"calcPath")]
    internal static class ResidentEndpoints
    {
        [ThreadStatic] static GridPos start, finish;
        internal static int Reuses { get; private set; }

        static bool? direct;
        internal static int Resets { get; private set; }
        internal static void Reset() { direct=null; Resets=0; }

        static bool SupportsReset()
        {
            var step=typeof(EpPathFinding.cs.Node);
            if(step.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Length!=9)return false;
            foreach(var t in new[]{typeof(BaseGrid),typeof(StaticGrid),step})
                foreach(var method in AccessTools.GetDeclaredMethods(t))
                    if(method.Name=="Reset" && Harmony.GetPatchInfo(method)?.Owners.Count>0)return false;
            var reset=AccessTools.DeclaredMethod(step,"Reset",new[]{typeof(bool?)});
            if(reset?.GetMethodBody()?.GetILAsByteArray()?.Length!=56)return false;
            var ops=PatchProcessor.GetOriginalInstructions(reset);
            string[] expected={"heuristicStartToEndLen","startToCurNodeLen","heuristicCurNodeToEndLen",
                "isOpened","isClosed","parent"};
            if(ops.Count!=19 || ops[18].opcode!=OpCodes.Ret)return false;
            for(int i=0;i<6;i++)
            {
                int k=i*3;
                if(ops[k].opcode!=OpCodes.Ldarg_0)return false;
                var field=AccessTools.Field(step,expected[i]);
                if(i==2)
                {
                    if(ops[k+1].opcode!=OpCodes.Ldflda || !Equals(ops[k+1].operand,field) ||
                        ops[k+2].opcode!=OpCodes.Initobj || !Equals(ops[k+2].operand,typeof(float?)))return false;
                }
                else if(ops[k+2].opcode!=OpCodes.Stfld || !Equals(ops[k+2].operand,field) ||
                    (i<2 ? ops[k+1].opcode!=OpCodes.Ldc_R4 || !Equals(ops[k+1].operand,0f) :
                    ops[k+1].opcode!=(i==5?OpCodes.Ldnull:OpCodes.Ldc_I4_0)))return false;
            }
            return true;
        }

        internal static void BeginPath(BaseGrid grid)
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                Bench.bench_enabled || grid.GetType()!=typeof(StaticGrid))
            {
                grid.Reset();
                return;
            }
            if(!direct.HasValue)
            {
                try { direct=SupportsReset(); }
                catch(Exception) { direct=false; }
            }
            if(!direct.Value) {grid.Reset();return;}
            ResidentClosedNodes.Clear(grid.closedList);
            grid.closed_list_count=0;
            Resets++;
        }

        static GridPos From(int x,int y)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return new GridPos(x,y);
            if (start is null) start=new GridPos();
            start.x=x; start.y=y;
            return start;
        }

        static GridPos To(int x,int y)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return new GridPos(x,y);
            if (finish is null) finish=new GridPos();
            finish.x=x; finish.y=y;
            Reuses++;
            return finish;
        }

        static int Slot(CodeInstruction op)
        {
            if (op.operand is LocalVariableInfo local) return local.LocalIndex;
            if (op.operand is int value) return value;
            if (op.operand is byte n) return n;
            return -1;
        }

        [HarmonyPriority(Priority.Last)]
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body=new List<CodeInstruction>(instructions);
            var make=AccessTools.Constructor(typeof(GridPos),new[]{typeof(int),typeof(int)});
            var use=AccessTools.Method(typeof(ParamBase),"setGrid");
            var node=AccessTools.Method(typeof(StaticGrid),"GetNodeAt",new[]{typeof(int),typeof(int)});
            if (make==null || use==null || node==null || !ResidentGrid.Unmodified(typeof(MapBox),"calcPath") ||
                !ResidentGrid.Unmodified(typeof(ParamBase),"setGrid") ||
                Harmony.GetPatchInfo(node)?.Owners.Count>0 ||
                Harmony.GetPatchInfo(make)?.Owners.Count>0) return body;
            var sites=body.FindAll(op=>op.opcode==OpCodes.Newobj && Equals(op.operand,make));
            if (sites.Count!=2 || body.FindAll(op=>op.Calls(use)).Count!=1) return body;
            int a=body.IndexOf(sites[0]),b=body.IndexOf(sites[1]),c=body.FindIndex(op=>op.Calls(use));
            if (a+1>=b || b+4>=c || Slot(body[a+1])<4 || Slot(body[b+1])<4 || !body[a+1].IsStloc() || !body[b+1].IsStloc() ||
                !body[c-2].IsLdloc() || !body[c-1].IsLdloc() ||
                Slot(body[a+1])!=Slot(body[c-2]) || Slot(body[b+1])!=Slot(body[c-1]))
                return body;
            for (int i=0;i<body.Count;i++)
            {
                if (i==c-2 || i==c-1 || (!body[i].IsLdloc() && body[i].opcode!=OpCodes.Ldloca &&
                    body[i].opcode!=OpCodes.Ldloca_S)) continue;
                int slot=Slot(body[i]);
                if (slot==Slot(body[a+1]) || slot==Slot(body[b+1])) return body;
            }
            var reset=AccessTools.DeclaredMethod(typeof(BaseGrid),nameof(BaseGrid.Reset),Type.EmptyTypes);
            var at=body.FindIndex(op=>op.Calls(reset));
            if(at>0 && at<a && body[at-1].opcode==OpCodes.Ldloc_0 &&
                body.FindLastIndex(op=>op.Calls(reset))==at)
            {
                body[at].opcode=OpCodes.Call;
                body[at].operand=AccessTools.Method(typeof(ResidentEndpoints),nameof(BeginPath));
            }
            sites[0].opcode=sites[1].opcode=OpCodes.Call;
            sites[0].operand=AccessTools.Method(typeof(ResidentEndpoints),nameof(From));
            sites[1].operand=AccessTools.Method(typeof(ResidentEndpoints),nameof(To));
            return body;
        }
    }
}
