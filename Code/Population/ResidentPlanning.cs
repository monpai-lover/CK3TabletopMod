using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ai.behaviours;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // L1 still has a native Actor. Only back off repeat job searches by
        // idle off-screen commoners. The decision is retried, not discarded.
        // Targeting, damage, pathing and an existing job continue normally.
        static readonly Dictionary<long,double> nextPlan = new Dictionary<long,double>();
        internal static int DelayedPlans { get; private set; }

        internal static bool DeferPlan(Actor actor)
        {
            if (!Enabled || Config.worldLoading || actor == null || actor.data == null ||
                actor.city == null || actor.is_visible || actor.is_moving || actor.has_attack_target ||
                actor.data.profession != UnitProfession.Unit || actor.hasClan() || actor.hasArmy() ||
                actor.isHungry() || actor.city.isGettingCaptured() || actor.isEgg()) return false;
            double now = World.world.getCurWorldTime();
            if (!CanRest(actor,now)) return false;
            double dueAt;
            if (nextPlan.TryGetValue(actor.id,out dueAt) && now < dueAt)
            {
                actor.timer_action = Math.Max(actor.timer_action, (float)Math.Min(.16,dueAt-now));
                DelayedPlans++;
                return true;
            }
            nextPlan[actor.id] = now + .35 + (Mix(actor.id) & 7) * .025;
            return false;
        }

        static void ExpirePlans(double now)
        {
            expired.Clear();
            foreach (var pair in nextPlan)
                if (pair.Value <= now) expired.Add(pair.Key);
            foreach (long id in expired) nextPlan.Remove(id);
        }
    }

    [HarmonyPatch(typeof(BehMakeDecision), nameof(BehMakeDecision.execute))]
    internal static class ResidentPlanning
    {
        static bool Prefix(Actor pActor, ref BehResult __result)
        {
            if (!(pActor?.army!=null && ResidentMuster.Defer(pActor)) && !ResidentWorld.DeferPlan(pActor)) return true;
            __result = BehResult.RepeatStep;
            return false;
        }
    }

    // A short errand may end closer to home. Keep the native goTo, payment,
    // arrival and sleep steps. Never redirect combat or a requested target.
    [HarmonyPatch(typeof(BehFindTile),nameof(BehFindTile.execute))]
    internal static class ResidentErrands
    {
        internal static int Nearby,Rejected;
        static bool? enabled;
        internal static void Clear() { enabled=null; Nearby=Rejected=0; }

        static WorldTile Search(WorldTile start,TileFinderType type,Actor actor)
        {
            if(type!=TileFinderType.FreeTile || !ResidentWorld.Enabled || Config.worldLoading ||
                CK3NativeEngine.IsActive || actor?.data==null || actor.current_tile!=start ||
                actor.ai?.task==null || (actor.ai.task.id!="poop_outside" && actor.ai.task.id!="sleep_outside") ||
                actor.is_visible || actor.is_moving || actor.has_attack_target || actor.under_forces ||
                actor.city==null || !actor.city.isAlive() || actor.city.isInDanger() ||
                actor.city.isGettingCaptured() || actor.isFighting() || actor.hasArmy() || actor.isWarrior() ||
                actor.isImportantPerson() || actor.hasClan() || actor.hasPlot() ||
                actor.isFavorite() || actor.isInAir() || actor.isInsideSomething() ||
                actor.id==CK3LordPlaySystem.PlayerActorId || ControllableUnit.isControllingUnit(actor) ||
                SelectedUnit.isSelected(actor) || MoveCamera.isCameraFollowingUnit(actor))
                return Finder.findTileInChunk(start,type);
            if(!enabled.HasValue)enabled=ResidentGrid.Unmodified(typeof(BehFindTile),"execute") &&
                ResidentGrid.Unmodified(typeof(Finder),"findTileInChunk");
            if(enabled.Value)
            {
                var close=ResidentNearby.Find(World.world,start,actor.city,actor.id);
                if(close!=null)
                {
                    Nearby++;
                    return close;
                }
                Rejected++;
            }
            return Finder.findTileInChunk(start,type);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var find=AccessTools.Method(typeof(Finder),"findTileInChunk",new[]{typeof(WorldTile),typeof(TileFinderType)});
            var choose=AccessTools.Method(typeof(ResidentErrands),nameof(Search));
            foreach(var op in input)
            {
                if(find!=null && op.opcode==OpCodes.Call && op.Calls(find))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(op);
                    op.operand=choose;
                }
                yield return op;
            }
        }
    }

    // In vanilla the trait sprite is resolved only to decide whether to
    // clone an optional bubble icon. That can perform synchronous resource
    // loads even when neither participant has a visible bubble. Leave the
    // conversation, sound, target, social counter and timers to BehDoTalk.
    [HarmonyPatch(typeof(BehDoTalk), "continueTalk")]
    internal static class ResidentConversation
    {
        static Sprite VisibleTraitIcon(Actor listener, Actor speaker)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                speaker.is_forced_socialize_icon || listener.is_forced_socialize_icon ||
                (speaker.is_visible || listener.is_visible) && MapBox.isRenderGameplay() &&
                !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap && PlayerConfig.optionBoolEnabled("talk_bubbles"))
                return listener.getTopicSpriteTrait();
            // drawSocialize obtains a topic lazily if the camera moves here.
            return null;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var from = AccessTools.Method(typeof(Actor), nameof(Actor.getTopicSpriteTrait));
            var to = AccessTools.Method(typeof(ResidentConversation), nameof(VisibleTraitIcon));
            foreach (var op in instructions)
            {
                if (op.Calls(from))
                {
                    // continueTalk is an instance method. The listener is
                    // already on the stack and the speaker is argument one.
                    yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(op);
                    op.opcode = OpCodes.Call;
                    op.operand = to;
                }
                yield return op;
            }
        }
    }
}
