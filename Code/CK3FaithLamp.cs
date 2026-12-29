using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    // A single masked uGUI mesh, with one petal for every five offerings.
    // No generated textures or cached sprites survive closing the window.
    internal sealed class CK3FaithLamp : MaskableGraphic
    {
        internal int Incense;

        private static void Diamond(VertexHelper mesh, Vector2 root, Vector2 side1, Vector2 tip,
            Vector2 side2, Color inner, Color outer)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(root, inner, Vector2.zero);
            mesh.AddVert(side1, inner, Vector2.zero);
            mesh.AddVert(tip, outer, Vector2.zero);
            mesh.AddVert(side2, outer, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = GetPixelAdjustedRect();
            float radius = Mathf.Min(rect.width, rect.height) * 0.48f;
            if (radius <= 0) return;
            Vector2 center = rect.center;
            Color purple = CK3FolioUI.Faith, gold = CK3DeJureNativeWindow.ColGold;
            Color dark = CK3WanguoTheme.ColBgDeep;
            const int petals = CK3FaithSystem.Capacity / 5;
            for (int i = 0; i < petals; i++)
            {
                float theta = 2 * Mathf.PI * i / petals;
                Vector2 axis = new Vector2(Mathf.Sin(theta), Mathf.Cos(theta)) * radius;
                Vector2 side = new Vector2(axis.y, -axis.x);
                float lit = Mathf.Clamp01((Incense - 5 * i) / 5f);
                Color rim = Color.Lerp(Color.Lerp(dark, purple, 0.35f), gold, lit);
                Color mid = Color.Lerp(Color.Lerp(dark, purple, 0.18f), purple, lit);
                Vector2 basePoint = center + axis * 0.35f, middle = center + axis * 0.62f;
                Diamond(mesh, basePoint, middle - side * 0.15f, center + axis * 0.9f, middle + side * 0.15f,
                    Color.Lerp(dark, mid, 0.5f), mid);
                Diamond(mesh, middle, middle - side * 0.11f, center + axis * 0.9f, middle + side * 0.11f,
                    mid, rim);
                Vector2 crown = center + axis * 0.96f;
                Diamond(mesh, crown - axis * 0.06f, crown - side * 0.045f, crown + axis * 0.06f,
                    crown + side * 0.045f, rim, rim);
            }
        }
    }
}
