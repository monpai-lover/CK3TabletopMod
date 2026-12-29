using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ai.behaviours;

namespace CK3TabletopMod
{
    // Use a stack local only for the one native affordability loop.
    // Candidate order, prerequisites, dock searches, costs, random draws
    // and the eventual payment still belong to the game.
    [HarmonyPatch(typeof(CityBehBuild),nameof(CityBehBuild.calcPossibleBuildings))]
    internal static class ResidentBuildingCosts
    {
        static bool? supported;
        internal static int Requests;
        internal static void Clear() { supported=null;Requests=0; }

        static bool Plain()
        {
            foreach(var name in new[]{"getStorageVersion","getResourcesAmount","hasEnoughResourcesFor",
                "get_amount_wood","get_amount_gold","get_amount_stone","get_amount_common_metals"})
                if(!ResidentGrid.Unmodified(typeof(City),name))return false;
            return ResidentGrid.Unmodified(typeof(CityBehBuild),nameof(CityBehBuild.calcPossibleBuildings)) &&
                ResidentGrid.Unmodified(typeof(CityBehBuild),nameof(CityBehBuild.hasResourcesForBuildAsset)) &&
                ResidentGrid.Unmodified(typeof(CityBehBuild),nameof(CityBehBuild.canUseBuildAsset)) &&
                ResidentGrid.Unmodified(typeof(CityBehBuild),nameof(CityBehBuild.getDockTile)) &&
                ResidentGrid.Unmodified(typeof(BuildOrder),nameof(BuildOrder.getBuildingAsset)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.getResourcesAmount)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.isUsable)) &&
                ResidentGrid.Unmodified(typeof(CityResources),nameof(CityResources.get));
        }

        static bool Check(BuildOrder order,City city,ref ResidentMaterials stock)
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                ResidentWorld.Registered<90000 || Config.time_scale_asset?.multiplier!=5)
                return CityBehBuild.hasResourcesForBuildAsset(order,city);
            if(!supported.HasValue)supported=Plain();
            if(!supported.Value)return CityBehBuild.hasResourcesForBuildAsset(order,city);
            Requests++;
            var price=order.getBuildingAsset(city).cost;
            return DebugConfig.isOn(DebugOption.CityInfiniteResources) || stock.Enough(city,price);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var src=AccessTools.Method(typeof(CityBehBuild),nameof(CityBehBuild.hasResourcesForBuildAsset));
            var ops=new List<CodeInstruction>(instructions);
            int site=-1;
            for(int i=0;i<ops.Count;i++)
                if(ops[i].opcode==OpCodes.Call && ops[i].Calls(src))
                {
                    if(site>=0 || ops[i].blocks.Count!=0)return ops;
                    site=i;
                }
            if(site<0)return ops;
            var local=generator.DeclareLocal(typeof(ResidentMaterials));
            var call=ops[site];
            call.operand=AccessTools.Method(typeof(ResidentBuildingCosts),nameof(Check));
            ops.Insert(site,new CodeInstruction(OpCodes.Ldloca,local).MoveLabelsFrom(call));
            ops.Insert(0,new CodeInstruction(OpCodes.Initobj,typeof(ResidentMaterials)));
            ops.Insert(0,new CodeInstruction(OpCodes.Ldloca,local));
            return ops;
        }
    }
}
