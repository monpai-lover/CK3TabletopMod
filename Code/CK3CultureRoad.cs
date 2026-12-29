using UnityEngine;
using UnityEngine.UI;
using Road = CK3TabletopMod.CK3CultureExchange.Road;

namespace CK3TabletopMod
{
    // A small illuminated itinerary. One masked UI mesh draws the landscape,
    // waystones and moving seal. No extra textures, tick handlers or child canvases.
    internal sealed class CK3CultureRoad : MaskableGraphic
    {
        internal Road Channel;
        internal int Progress;
        internal bool Halted;

        private static readonly Color Shadow = new Color32(20, 33, 35, 255);
        private static readonly Color Dusk = new Color32(36, 60, 60, 255);
        private static readonly Color Light = new Color32(255, 222, 146, 255);
        private static readonly Color Roof = new Color32(179, 89, 59, 255);
        private static readonly Color Jade = CK3FolioUI.Culture;

        // Draw in a 320 x 44 frame, with the origin at the bottom left.
        private struct Scene
        {
            internal Rect Bounds;
            internal VertexHelper Mesh;

            private void Point(float x, float y, Color color)
            {
                Mesh.AddVert(new Vector2(Bounds.x + x * Bounds.width / 320f,
                    Bounds.y + y * Bounds.height / 44f), color, Vector2.zero);
            }

            private void Band(float x, float y, float w, float h, float taper, Color color)
            {
                int i = Mesh.currentVertCount;
                Point(x, y, color);
                Point(x + taper, y + h, color);
                Point(x + w - taper, y + h, color);
                Point(x + w, y, color);
                Mesh.AddTriangle(i, i + 1, i + 2);
                Mesh.AddTriangle(i, i + 2, i + 3);
            }

            private void Bar(float x, float y, float w, float h, Color color)
            {
                Band(x, y, w, h, 0, color);
            }

            private void Peak(float x, float y, float w, float h, Color color)
            {
                int i = Mesh.currentVertCount;
                float half = h > 0 ? w : -w;
                Point(x - half, y, color);
                Point(x, y + h, color);
                Point(x + half, y, color);
                Mesh.AddTriangle(i, i + 1, i + 2);
            }

            private void Flag(int x, int y, Color color)
            {
                Bar(x, y, 1, 9, Shadow);
                Bar(x + 1, y + 5, 7, 4, color);
                Bar(x + 8, y + 4, 3, 4, color);
            }

            private void House(int x, int y, int w, Color tile)
            {
                Bar(x - w, y, w * 2, 8, Shadow);
                Bar(x - w + 1, y, w - 1, 7, Dusk);
                Band(x - w - 2, y + 7, 2 * w + 4, 4, 5, tile);
                Bar(x - w - 2, y + 6, w * 2 + 4, 1, Shadow);
                Bar(x - 2, y, 4, 5, Shadow);
                Bar(x - w + 2, y + 2, 2, 3, Light);
                Bar(x + w - 4, y + 2, 2, 3, Light);
            }

            private void Pines(int x, int h)
            {
                for (int i = 0; i < 3; i++)
                {
                    float top = h - (i == 1 ? 0 : 5);
                    Peak(x + 7 * i, 12, 7, top * 0.75f, Shadow);
                    Peak(x + 7 * i, 12 + top * 0.3f, 5, top * 0.7f, Shadow);
                }
            }

            private void Caravan(int x)
            {
                // A laden camel with an upturned neck.
                Bar(x, 18, 12, 4, Shadow);
                Band(x + 1, 22, 9, 4, 3, Shadow);
                Bar(x + 11, 21, 2, 5, Shadow);
                Bar(x + 12, 25, 4, 2, Shadow);
                Bar(x + 1, 13, 2, 6, Shadow);
                Bar(x + 9, 13, 2, 6, Shadow);
                Bar(x + 4, 19, 4, 4, Roof);
                Bar(x + 4, 22, 4, 1, Light);
            }

            internal void Landscape(Road channel)
            {
                bool silk = channel == Road.Silk;
                Color sky = silk ? new Color32(167, 102, 73, 255) : new Color32(63, 105, 107, 255);
                Color far = silk ? new Color32(200, 142, 85, 255) : new Color32(83, 132, 120, 255);
                Color near = silk ? new Color32(115, 75, 57, 255) : new Color32(44, 82, 78, 255);
                Bar(0, 0, 320, 44, sky);
                Band(210, 36, 16, 5, 5, Light);
                Bar(210, 31, 16, 5, Light);
                Band(215, 26, 6, 5, -5, Light);
                Bar(173, 34, 30, 1, far);
                Bar(192, 31, 24, 1, far);
                Bar(227, 37, 40, 1, far);
                Bar(44, 38, 21, 1, far);
                Bar(57, 36, 28, 1, far);
                float height = silk ? 0.48f : 1f;
                Bar(0, 0, 320, 20, far);
                for (int i = 0; i < 5; i++)
                {
                    Peak(32 + i * 64, 19, 32, (i % 2 == 0 ? 14 : 19) * height, far);
                    if (i > 0)
                        Peak(i * 64, 19, 40, (i == 2 ? 23 : 12) * height, far);
                }
                Bar(0, 0, 320, 16, near);
                for (int i = 0; i < 4; i++)
                    Peak(40 + i * 80, 16, 40, (i == 1 ? 15 : 9) * height, near);

                if (silk)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Peak(61 + i * 14, 13, 12, 9, Shadow);
                        Peak(61 + i * 14, 13, 3, 6, Light);
                        Caravan(145 + i * 23);
                    }
                    Flag(75, 21, Light);
                }
                else
                {
                    Pines(42, 16);
                    Pines(248, 12);
                    if (channel == Road.Capital)
                    {
                        Bar(72, 13, 176, 7, Dusk);
                        for (int i = 72; i < 248; i += 8) Bar(i, 20, 4, 2, Dusk);
                        House(96, 16, 9, Roof);
                        House(224, 16, 9, Roof);
                        House(160, 21, 9, Shadow);
                        House(160, 13, 15, Roof);
                        Flag(160, 32, Light);
                    }
                    else if (channel == Road.Residents)
                    {
                        for (int i = 0; i < 5; i++) House(104 + i * 28, 15 + i % 2 * 3, 12, i % 2 == 0 ? Dusk : Roof);
                        for (int i = 0; i < 3; i++)
                        {
                            int x = 116 + i * 32;
                            Bar(x, 13, 22, 8, Shadow);
                            for (int j = 0; j < 6; j++)
                                Bar(x - 1 + j * 4, 19, 4, 4, j % 2 == 0 ? Light : Roof);
                        }
                    }
                    else
                    {
                        Bar(88, 13, 144, 4, sky);
                        Bar(110, 14, 28, 1, Jade);
                        Bar(166, 15, 12, 1, Jade);
                        Pines(78, 11);
                        Pines(219, 18);
                        // Arch over the river crossing.
                        Band(130, 13, 60, 9, 13, Shadow);
                        Band(141, 13, 38, 6, 10, sky);
                        Band(134, 20, 52, 3, 10, Dusk);
                        Bar(143, 22, 34, 1, Light);
                    }
                }
                Bar(0, 0, 320, 13, Shadow);
                House(22, 13, 10, Roof);
                House(298, 13, 10, Dusk);
                Flag(22, 24, Light);
                Flag(298, 24, Jade);
            }

            internal void Journey(int progress, bool halted)
            {
                float x = 22f + 276f * Mathf.Clamp01(progress / 100f);
                Color filled = halted ? CK3DeJureNativeWindow.ColAmber : Jade;
                Color unfilled = Color.Lerp(Shadow, Jade, 0.32f);
                Bar(22, 5, 276, 2, unfilled);
                if (x > 22) Bar(22, 5, x - 22, 2, filled);
                for (int i = 0; i <= 4; i++)
                {
                    int stone = 22 + i * 69;
                    Bar(stone - 1, 3, 2, 6, x >= stone ? filled : unfilled);
                }
                Bar(x - 6, 3, 12, 6, Shadow);
                if (halted)
                {
                    Bar(x - 4, 2, 3, 8, filled);
                    Bar(x + 1, 2, 3, 8, filled);
                }
                else
                {
                    Peak(x, 6, 5, 5, Light);
                    Peak(x, 6, 5, -5, CK3DeJureNativeWindow.ColGold);
                }
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect bounds = GetPixelAdjustedRect();
            if (bounds.width <= 0f || bounds.height <= 0f) return;
            var scene = new Scene { Bounds = bounds, Mesh = mesh };
            scene.Landscape(Channel);
            scene.Journey(Progress, Halted);
        }
    }
}
