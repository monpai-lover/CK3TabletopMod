using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace CK3TabletopMod
{
    // PixelFlashEffects.UpdateDirty removes only tiles that had already
    // finished last frame. Every pixel written in this pass is still in
    // pixels_to_update at the final call. Leave the native timer, writes,
    // cleanup, creation and full-layer clears unchanged.
    [HarmonyPatch(typeof(PixelFlashEffects),"UpdateDirty")]
    internal static class ResidentFlash
    {
        const int Size=ResidentFlashRegions.Size;
        static readonly Color32[] strip=new Color32[Size*Size];
        static ResidentFlashRegions plan;
        static Texture2D staging;
        static bool? supported;
        internal static int Partial,Whole;
        internal static long Regions;

        internal static void Reset()
        {
            if(staging!=null)UnityEngine.Object.Destroy(staging);
            staging=null;
            plan=null;
            supported=null;
            Partial=Whole=0;
            Regions=0;
        }

        static bool Available()
        {
            if(!supported.HasValue)
                supported=(SystemInfo.copyTextureSupport & CopyTextureSupport.Basic)!=0 &&
                    ResidentGrid.Unmodified(typeof(PixelFlashEffects),"UpdateDirty") &&
                    ResidentGrid.Unmodified(typeof(MapLayer),"updatePixels");
            return supported.Value;
        }

        internal static bool Upload(Texture2D target,Color32[] pixels,ResidentFlashRegions layout)
        {
            // CopyTexture updates both copies for two readable textures.
            // Require matching formats without mipmaps or resampling.
            if(target==null || !target.isReadable || target.mipmapCount!=1 ||
                target.format!=TextureFormat.RGBA32 || target.width!=layout.Width ||
                target.height!=layout.Height || !layout.Pack(pixels,strip))return false;
            if(staging==null)
                staging=new Texture2D(Size,Size,TextureFormat.RGBA32,false)
                    { name="CK3 flashes",filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave };
            if(staging.graphicsFormat!=target.graphicsFormat)return false;
            staging.SetPixels32(strip);
            staging.Apply(false);
            for(int i=0;i<layout.Count;i++)
            {
                var b=layout.Blocks[i];
                Graphics.CopyTexture(staging,0,0,b.U,b.V,b.Width,b.Height,target,0,0,b.X,b.Y);
            }
            return true;
        }

        static bool TryPartial(MapLayer layer)
        {
            var texture=layer.texture;
            if(texture==null || layer.pixels==null || layer.pixels.Length<512*512 ||
                layer.pixels_to_update.Count==0 || layer.pixels_to_update.Count>2048 || !Available())
                return false;
            int w=texture.width,h=texture.height;
            if(w<=0 || h<=0 || w>16384 || h>16384 || w*h!=layer.pixels.Length)return false;
            if(plan==null || plan.Width!=w || plan.Height!=h)plan=new ResidentFlashRegions(w,h);
            plan.Begin();
            foreach(var tile in layer.pixels_to_update)
                if(!plan.Add(tile.data.tile_id))return false;
            if(!Upload(texture,layer.pixels,plan))return false;
            Regions+=plan.Count;
            return true;
        }

        static void Publish(MapLayer layer)
        {
            if(ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                layer==World.world.flash_effects)
            {
                try
                {
                    if(TryPartial(layer)){Partial++;return;}
                }
                catch(Exception ex) when(ex is UnityException || ex is ArgumentException ||
                    ex is NotSupportedException)
                {
                    // A driver may reject a copy after earlier regions. The
                    // full upload below restores both copies on that frame.
                    supported=false;
                }
                Whole++;
            }
            layer.updatePixels();
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var methods=new List<CodeInstruction>(input);
            var target=AccessTools.Method(typeof(MapLayer),"updatePixels");
            CodeInstruction send=null;
            foreach(var op in methods)
                if(op.Calls(target))
                {
                    if(send!=null)return methods;
                    send=op;
                }
            if(send!=null)
            {
                send.opcode=OpCodes.Call;
                send.operand=AccessTools.Method(typeof(ResidentFlash),nameof(Publish));
            }
            return methods;
        }
    }
}
