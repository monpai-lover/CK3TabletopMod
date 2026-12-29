using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;

namespace CK3TabletopMod
{
    internal static partial class CK3ScriptWorkshop
    {
        // Data/Script/Readings.png is shaped text, not a font. Legacy uGUI Text
        // cannot reliably join Arabic letters or place Indic/Khmer vowel signs.
        // Each row stores a whole sentence, then three word groups in spoken order.
        private const int TraditionalHan = CK3LanguageExamples.StyleCount;
        private const int Mongolian = 5;
        private const int LineWidth = 496;
        private const int WordWidth = 176;
        private const int RowHeight = 60;
        private const int VerticalHeight = 188;
        // Split the strip after the first tall Mongolian row. Both texture
        // dimensions stay within 2048 without reducing the size of any glyph.
        private const int Topics = ScriptEdition.Count;
        private const int StripWidth = LineWidth + 3 * WordWidth;
        private const int FirstHeight = Mongolian * Topics * RowHeight + VerticalHeight;
        private const int SecondHeight = (TraditionalHan - Mongolian) * Topics * RowHeight + (Topics - 1) * VerticalHeight;
        private const int AtlasWidth = 2 * StripWidth;
        private const int AtlasHeight = FirstHeight > SecondHeight ? FirstHeight : SecondHeight;
        private static readonly Sprite[] Readings = new Sprite[(TraditionalHan + 1) * Topics * 4];
        private static Texture2D atlas;
        private static bool missingAtlas;

        private static void ReleaseAtlas()
        {
            for (int i = 0; i < Readings.Length; i++)
            {
                if (Readings[i] != null) UnityEngine.Object.Destroy(Readings[i]);
                Readings[i] = null;
            }
            if (atlas != null) UnityEngine.Object.Destroy(atlas);
            atlas = null;
            missingAtlas = false;
        }

        private static bool LoadAtlas()
        {
            if (atlas != null) return true;
            if (missingAtlas || string.IsNullOrEmpty(Main.ModFolderPath)) return false;
            missingAtlas = true;
            Texture2D sheet = null;
            try
            {
                string path = Path.Combine(Main.ModFolderPath, "Data", "Script", "Readings.png");
                if (!File.Exists(path)) return false;
                sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!sheet.LoadImage(File.ReadAllBytes(path), true) ||
                    sheet.width != AtlasWidth || sheet.height != AtlasHeight) return false;
                sheet.name = "CK3_Script_Readings";
                sheet.wrapMode = TextureWrapMode.Clamp;
                sheet.filterMode = FilterMode.Bilinear;
                atlas = sheet;
                missingAtlas = false;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Using script transcriptions: " + ex.Message);
                return false;
            }
            finally
            {
                if (sheet != null && atlas != sheet) UnityEngine.Object.Destroy(sheet);
            }
        }

        private static Sprite Glyphs(int style, int topic, int word)
        {
            if (!LoadAtlas()) return null;
            int row = style * Topics + topic;
            int index = row * 4 + word + 1;
            if (Readings[index] == null)
            {
                int tallRows = Math.Min(Topics, Math.Max(0, row - Mongolian * Topics));
                int height = style == Mongolian ? VerticalHeight : RowHeight;
                int top = row * RowHeight + tallRows * (VerticalHeight - RowHeight);
                int x = word == -1 ? 0 : LineWidth + word * WordWidth;
                if (top >= FirstHeight)
                {
                    top -= FirstHeight;
                    x += StripWidth;
                }
                int y = AtlasHeight - top - height;
                int width = word == -1 ? LineWidth : WordWidth;
                Readings[index] = Sprite.Create(atlas, new Rect(x, y, width, height),
                    new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            }
            return Readings[index];
        }

        // Word -1 displays the entire inscription. The language lesson shares
        // these readings but always uses the spoken language's own model.
        internal static void Inscription(Transform parent, int style, int topic, int word, Color ink, float height)
        {
            if (parent == null) return;
            if (style < 0 || style > TraditionalHan) style = 0;
            if (topic < 0 || topic >= ScriptEdition.Count) topic = 0;
            if (word < 0 || word > 2) word = -1;
            Sprite sprite = Glyphs(style, topic, word);
            GameObject go;
            if (sprite != null)
            {
                go = new GameObject("Inscription", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                Image image = go.GetComponent<Image>();
                image.sprite = sprite;
                image.color = ink;
                image.preserveAspect = true;
                image.raycastTarget = false;
            }
            else
            {
                CK3LanguageExamples.Phrase phrase = CK3LanguageExamples.Get(style, topic);
                string roman = word == -1 ? phrase.Roman : phrase.Readings[word];
                Text text = PaperText(parent, roman, ink, 10);
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 6;
                text.resizeTextMaxSize = 10;
                text.verticalOverflow = VerticalWrapMode.Truncate;
                go = text.gameObject;
            }
            LayoutElement size = go.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0f;
            size.flexibleWidth = 1f;
            size.minHeight = size.preferredHeight = height;
        }
    }
}
