using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        // Only the vanilla captain pennant follows this path. Health bars,
        // tools, emotes and the actor itself keep the original head anchor.
        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitBanners))]
        private static class MountedPennant
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var list = new List<CodeInstruction>(instructions);
                var head = AccessTools.Method(typeof(GroupSpriteObject), nameof(GroupSpriteObject.checkRotation),
                    new[] { typeof(Vector3),typeof(BaseSimObject),typeof(float) });
                int match = -1;
                if (head == null) return list;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!list[i].Calls(head)) continue;
                    if (match >= 0) return list;
                    match = i;
                }
                if (match < 0) return list;
                // Same stack signature, preserving labels and exception blocks.
                list[match].opcode = OpCodes.Call;
                list[match].operand = AccessTools.Method(typeof(MountedPennant), nameof(PositionFlag));
                return list;
            }

            internal static void PositionFlag(GroupSpriteObject sprite, Vector3 head, BaseSimObject unit, float depth)
            {
                // WorldBox reflects the head anchor around the actor when
                // facing left. Correct the final position, never the input.
                sprite.checkRotation(head, unit, depth);
                if (Owners.Count == 0 || !(unit is Actor actor) || !IsMounted(actor) || CK3NativeEngine.IsActive ||
                    actor.army == null || actor.army.getCaptain() != actor) return;
                var result = PennantHead(actor, sprite._last_pos_v3);
                sprite.setPosOnly(ref result);
            }

            internal static Vector3 PennantHead(Actor actor, Vector3 head)
            {
                var camera = World.world.camera;
                if (camera == null) return head;
                Vector3 centre = actor.cur_transform_position;
                centre.z = head.z;
                Vector3 screen = camera.WorldToScreenPoint(centre);
                if (screen.z <= .1f) return head;
                Vector3 axis = camera.transform.right;
                axis.z = 0;
                axis.Normalize();
                float cell = Mathf.Abs(camera.WorldToScreenPoint(centre + axis).x - screen.x);
                int width = Screen.width;
                var view = RiderClearance.Project(screen.x, Screen.height - screen.y, cell, width);
                if (!view.Active) return head;
                // Keep the native flag, colour and animation. Its pole normally
                // sits opposite the realm standard. At the edge, move
                // both inwards. Interpolate to the native anchor at range.
                float dx = view.NativeOffset(screen.x, cell, width);
                return head + axis * (dx - Vector3.Dot(head - centre,axis) * view.Detail);
            }
        }
    }
}
