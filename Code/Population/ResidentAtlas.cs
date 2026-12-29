using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // The native atlas re-uploads an entire page when a single new unit
    // sprite enters view. Use smaller pages, retaining original pixels, UVs,
    // filtering, mipmaps and Unity's own allocation and packing logic.
    [HarmonyPatch(typeof(UnitSpriteConstructorAtlas), "checkBounds")]
    internal static class ResidentAtlas
    {
        // A larger map changes outfits in more towns as the camera moves.
        // A 256px page uploads 1/4 of the data of a 512px page.
        const int Page = 256;

        static int Limit(int standard, UnitSpriteConstructorAtlas atlas, int width, int height)
        {
            if (standard <= Page || atlas.id != UnitTextureAtlasID.Units) return standard;
            bool small = atlas.textures.Count > 0 && atlas.texture.width == Page;
            if (width + 1 >= Page || height + 1 >= Page || !ResidentWorld.Enabled)
            {
                // A large third-party sprite or a world switch can return to
                // native pages. Do not pack it into an existing smaller page.
                if (small)
                {
                    atlas.checkDirty();
                    atlas.newTexture(standard,standard,atlas.id + "_big_atlas");
                    atlas._biggest_height = height;
                }
                return standard;
            }
            return Page;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var size = AccessTools.PropertyGetter(typeof(DynamicSpritesConfig), "texture_size");
            var limit = AccessTools.Method(typeof(ResidentAtlas), nameof(Limit));
            foreach (var op in instructions)
            {
                yield return op;
                if (!op.Calls(size)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Call,limit);
            }
        }
    }
}
