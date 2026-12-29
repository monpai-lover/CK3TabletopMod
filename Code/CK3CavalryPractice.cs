using System;
using System.IO;
using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        private static readonly Sprite[] PracticeFrames = new Sprite[61];
        private static Texture2D practiceSheet;
        private static bool practiceFailed;

        // The field, infantry and dust are only needed when the window opens.
        // Keep this sheet independent of the three in-world atlases.
        internal static Sprite PracticeArt(int index)
        {
            if (index < 0 || index >= PracticeFrames.Length || practiceFailed) return null;
            if (PracticeFrames[index] != null) return PracticeFrames[index];
            if (string.IsNullOrEmpty(Main.ModFolderPath)) return null;
            try
            {
                if (practiceSheet == null)
                {
                    string file = Path.Combine(Main.ModFolderPath, "Data", "CK3Practice.png");
                    byte[] png = File.ReadAllBytes(file);
                    practiceSheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!practiceSheet.LoadImage(png, true) || practiceSheet.width != 512 || practiceSheet.height != 256)
                        throw new InvalidDataException("Invalid CK3Practice.png");
                    practiceSheet.name = "CK3Practice";
                    practiceSheet.filterMode = FilterMode.Point;
                    practiceSheet.wrapMode = TextureWrapMode.Clamp;
                }

                // Convert the artist's top-left coordinates to Unity's bottom-left origin.
                Rect rect;
                if (index == 0) rect = new Rect(0, 256 - 96, 244, 96);
                else if (index == 1) rect = new Rect(244, 256 - 4, 32, 4);
                else if (index == 60) rect = new Rect(276, 256 - 4, 16, 4);
                else
                {
                    bool dust = index >= 44;
                    int i = index - (dust ? 44 : 2);
                    int columns = dust ? 8 : 16;
                    int width = dust ? 48 : 32;
                    int top = (dust ? 192 : 96) + i / columns * 32;
                    rect = new Rect(i % columns * width, 256 - top - 32, width, 32);
                }
                Sprite frame = Sprite.Create(practiceSheet, rect, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                PracticeFrames[index] = frame;
                frame.name = practiceSheet.name + "_" + index;
                return frame;
            }
            catch (Exception e)
            {
                practiceFailed = true;
                ReleaseSheet(ref practiceSheet, PracticeFrames);
                Debug.LogWarning("[CK3TabletopMod] Practice art unavailable. " + e.Message);
                return null;
            }
        }

        static partial void ReleasePracticeArt()
        {
            ReleaseSheet(ref practiceSheet, PracticeFrames);
            practiceFailed = false;
        }

        // The practice window borrows the live atlas on Unity's main thread.
        // It can open before any actor assets or world objects are registered.
        internal static bool TryPracticeFrame(Rules.Clip clip, int column, int dye, bool bow,
            double drawAge, double looseAge, out Sprite body, out Sprite overlay)
        {
            body = overlay = null;
            if ((int)clip < 0 || (int)clip >= Rules.Rows || column < 0 || column >= Rules.Columns ||
                dye < 0 || dye > Rules.LiveryCount || double.IsNaN(drawAge) || double.IsInfinity(drawAge) ||
                double.IsNaN(looseAge) || double.IsInfinity(looseAge)) return false;

            int index = (int)clip * Rules.Columns + column;
            int pose = bow ? Rules.RangedPose(index) : -1;
            if (bow && pose < 0) return false;
            if (!LoadAtlas() || (bow && rangedSheet == null)) return false;
            if (!bow && liverySheet == null) dye = 0;

            Sprite selected = AtlasBody(index, dye, pose);
            Sprite weapon = bow ? AtlasBow(pose, drawAge, looseAge) : null;
            if (selected == null || (bow && weapon == null)) return false;
            body = selected;
            overlay = weapon;
            return true;
        }

        internal static int PracticeLivery(Kingdom realm)
        {
            if (realm == null || !realm.isAlive() || realm.asset == null) return 0;
            if (!realm.isCiv()) return LiveryOf(realm.asset.default_kingdom_color);
            // MetaObject.getColor fills the realm's cache. A preview only reads it.
            if (realm._cached_color != null) return LiveryOf(realm._cached_color);
            if (realm.data == null) return 0;
            ColorLibrary colors = realm.getColorLibrary();
            int id = realm.data.color_id;
            return colors != null && colors.list != null && id >= 0 && id < colors.list.Count
                ? LiveryOf(colors.list[id]) : 0;
        }
    }
}
