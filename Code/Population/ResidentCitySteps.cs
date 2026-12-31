using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal sealed partial class Town
        {
            internal ResidentCouncil Council;
        }
    }

    // Preserve the engine's own task state, timer decrements, random calls
    // and all externally forced checks. Only alter the two automatic calls
    // made directly from City.update, and only in the known native layout.
    [HarmonyPatch(typeof(City),nameof(City.update))]
    internal static class ResidentCitySteps
    {
        internal static int Deferred, Executed, Sheltered, Awakened, Urgent;
        internal static void Clear(){Deferred=Executed=Sheltered=Awakened=Urgent=0;ResidentWindmills.Reset();}

        static bool Phasing
        {
            get
            {
                return ResidentWorld.Enabled && ResidentWorld.Registered>=90000 && !Config.worldLoading &&
                    !Bench.bench_ai_enabled && Config.time_scale_asset?.multiplier==5;
            }
        }

        internal static bool Peace(City c,ResidentWorld.Town town,double now)
        {
            if(town==null || town.Unsettled || town.Council.Alerted(now) || c==SelectedMetas.selected_city ||
                c.isInDanger() || c.isGettingCaptured() || c.isCityUnderDangerFire())return false;
            var realm=c.kingdom;
            return realm!=null && !realm.isRekt() && realm.id==town.Realm && !realm.wild &&
                realm.capital!=null && !realm.hasEnemies();
        }

        static void Step(AiSystemCity system)
        {
            if(Phasing && system._scheduled_task_id==null)
            {
                var c=system.ai_object;
                var town=ResidentWorld.Get(c);
                if(town!=null)
                {
                    bool safe=Peace(c,town,World.world.getCurWorldTime());
                    if(!safe)Urgent++;
                    if(!town.Council.Run(c.id,Time.frameCount,safe)){Deferred++;return;}
                    Executed++;
                }
            }
            system.update();
        }

        static void Tick(AiSystemCity system,float elapsed)
        {
            if(ResidentWorld.Enabled && system._single_actions!=null && system._single_actions.Count>=2)
            {
                var slot=system._single_actions[1];
                if(slot!=null && slot.task.id=="check_loyalty" && slot.interval==2f && slot.interval_random==0f)
                {
                    var c=system.ai_object;
                    var town=ResidentWorld.Get(c);
                    if(town!=null && (town.Council.Held || slot.timer<=elapsed))
                    {
                        double now=World.world.getCurWorldTime();
                        bool safe=Phasing && elapsed>0 && elapsed<=.101f && c._loyalty_cached>=35 &&
                            c._loyalty_last_time>=0 && Peace(c,town,now);
                        bool held=town.Council.Held;
                        slot.timer=town.Council.Loyalty(slot.timer,elapsed,now-c._loyalty_last_time,safe);
                        if(!held && town.Council.Held)Sheltered++;
                        if(held && !safe)Awakened++;
                    }
                }
            }
            system.updateSingleTasks(elapsed);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list=new List<CodeInstruction>(instructions);
            int one=-1,two=-1;
            var ai=typeof(AiSystemCity).BaseType;
            for(int i=0;i<list.Count;i++)
            {
                if(!(list[i].operand is MethodInfo call) || call.DeclaringType!=ai ||
                    (list[i].opcode!=OpCodes.Callvirt && list[i].opcode!=OpCodes.Call))continue;
                if(call.Name=="update") { if(one!=-1)return list; one=i; }
                if(call.Name=="updateSingleTasks") { if(two!=-1)return list; two=i; }
            }
            if(one<0 || two<=one)return list;
            list[one].opcode=list[two].opcode=OpCodes.Call;
            list[one].operand=AccessTools.Method(typeof(ResidentCitySteps),nameof(Step));
            list[two].operand=AccessTools.Method(typeof(ResidentCitySteps),nameof(Tick));
            return list;
        }

        [HarmonyPatch(typeof(WorldBehaviourActionFire), nameof(WorldBehaviourActionFire.addFire))]
        internal static class FireWake
        {
            static void Postfix(WorldTile pTile)
            {
                if(!ResidentWorld.Enabled || Config.worldLoading)return;
                var town=ResidentWorld.Get(pTile?.zone?.city);
                if(town!=null)town.Council.Alert(World.world.getCurWorldTime());
            }
        }
    }
}
