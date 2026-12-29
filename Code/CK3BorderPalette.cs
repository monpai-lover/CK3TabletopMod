using System.Collections.Generic;
using UnityEngine;
using Inst = CK3TabletopMod.CK3InstitutionSystem;
using Theme = CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    public sealed partial class CK3GodPowers
    {
        private const int WindowId = 73316112;
        private const float PanelWidth = 342f, PanelHeight = 326f;
        private static readonly string[] Tools = { "选取", "扩界", "划出", "新建", "合并", "抹除" };
        private static readonly string[] Brushes = { "单格", "半径一", "半径二", "半径三", "半径五" };
        private static readonly int[] Radii = { 0, 1, 2, 3, 5 };
        private static readonly Color SeaGlass = new Color32(129, 219, 189, 255);
        private static readonly Color Vermilion = new Color32(251, 147, 113, 255);
        private Rect panel;
        private bool folded;
        private GUIStyle label, small, heading, center, button, panelStyle;
        private Material previewInk;
        private CK3BorderPlan drawnPlan;
        private readonly HashSet<int> mask = new HashSet<int>();

        internal static bool OverEditor()
        {
            if (instance == null || !instance.editing || ScrollWindow.isWindowActive()) return false;
            Vector3 p = Input.mousePosition;
            return instance.panel.Contains(new Vector2(p.x, Screen.height - p.y));
        }

        internal static bool Editing { get { return instance != null && instance.editing; } }

        private static GUIStyle FontStyleFor(int size, bool bold, TextAnchor align)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = align, richText = false, padding = new RectOffset(), wordWrap = true,
                clipping = TextClipping.Clip
            };
            style.normal.textColor = Color.white;
            return style;
        }

        private static void Block(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void Text(Rect rect, string text, GUIStyle style, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.Label(rect, text, style);
            GUI.color = old;
        }

        private bool Tab(float x, float y, float width, float height, string caption, bool current = false,
            bool allowed = true, bool warning = false)
        {
            Rect r = new Rect(x, y, width, height);
            bool hover = allowed && r.Contains(Event.current.mousePosition);
            Color accent = warning ? Vermilion : current ? Theme.ColGold : SeaGlass;
            Color bg = current ? Color.Lerp(Theme.ColPanel2, accent, .26f) :
                hover ? Theme.ColPanel3 : Theme.ColPanel2;
            Block(r, allowed ? bg : Theme.ColPanel);
            if (current || hover) Block(new Rect(x, y + height - 2f, width, 2f), accent);
            Text(r, caption, center, !allowed ? Theme.ColDim : current || hover || warning ? accent : Theme.ColFg);
            if (!allowed || !GUI.Button(r, GUIContent.none, button)) return false;
            suppressThrough = Time.frameCount + 1;
            return true;
        }

        private static string NameOf(int t, int id)
        {
            var title = Inst.GetDeJureTitle(t, id);
            return title == null ? "无主地" : CK3FolioUI.Short(
                string.IsNullOrEmpty(title.Display) ? title.Name : title.Display, 14);
        }

        private string Instruction()
        {
            string child = tier == 0 ? "地块" : Inst.TierLabel(tier - 1);
            switch (tool)
            {
                case BorderTool.Extend: return "点相邻" + child + "并入所选法理。其他领地须保留至少一块地。";
                case BorderTool.Trim: return tier == 0 ? "点所选伯国内部，将地块划为无法理的空地。" :
                    "点境内的" + child + "，移交给与其接壤最长的邻界。";
                case BorderTool.Found: return tier == 0 ? "点陆地建立新伯国。可拆分原有伯国或为无主地设界。" :
                    "点一个" + child + "，以其为起点新建" + Inst.TierLabel(tier) + "。";
                case BorderTool.Merge: return "点相邻的同级法理，它的全部领地将并入所选法理。";
                case BorderTool.Erase: return "点所选法理内部。将抹去本级及其下属法理，城镇和人口保留。";
                default: return "点地图选取法理。切换层级后可按下属领地整块调整。";
            }
        }

        private void OnGUI()
        {
            if (!editing || !CanEdit() || ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return;
            if (label == null)
            {
                label = FontStyleFor(14, false, TextAnchor.MiddleLeft);
                small = FontStyleFor(12, false, TextAnchor.MiddleLeft);
                heading = FontStyleFor(16, true, TextAnchor.MiddleLeft);
                center = FontStyleFor(13, true, TextAnchor.MiddleCenter);
                button = new GUIStyle(GUIStyle.none);
                panelStyle = new GUIStyle(GUIStyle.none);
            }
            int previousDepth = GUI.depth;
            GUI.depth = -1050;
            if (Event.current.type == EventType.Repaint) DrawProjection();
            if (panel.width <= 0) panel = new Rect(Screen.width - PanelWidth - 22, 76, PanelWidth, PanelHeight);
            panel.height = folded ? 38 : PanelHeight;
            panel.x = Mathf.Clamp(panel.x, 0, Mathf.Max(0, Screen.width - panel.width));
            float available = VanillaTabToggleController.GetVanillaBottomBarTopGuiY();
            if (available < panel.height + 12) available = Screen.height;
            panel.y = Mathf.Clamp(panel.y, 0, Mathf.Max(0, available - panel.height - 4));
            panel = GUI.Window(WindowId, panel, DrawPalette, GUIContent.none, panelStyle);
            GUI.depth = previousDepth;
        }

        private void DrawPalette(int id)
        {
            Block(new Rect(0, 0, panel.width, panel.height), Theme.ColBrass);
            Block(new Rect(1, 1, panel.width - 2, panel.height - 2), Theme.ColBgDeep);
            if (icons != null)
                GUI.DrawTextureWithTexCoords(new Rect(9, 5, 28, 28), icons, new Rect(0, 0, .5f, 1));
            Text(new Rect(43, 3, 210, 32), "修订法理  ·  " + Inst.TierLabel(tier), heading, Theme.ColGold);
            if (Tab(265, 7, 31, 24, folded ? "＋" : "－")) folded = !folded;
            if (Tab(300, 7, 32, 24, "×")) { Deselect(); return; }
            GUI.DragWindow(new Rect(1, 1, 257, 35));
            if (folded) return;

            for (int i = 0; i < 6; i++)
            {
                if (!Tab(10 + 54 * i, 40, 51, 25, Inst.TierLabel(i), tier == i)) continue;
                Begin(i, -1);
            }
            DeJureTitle current = Inst.GetDeJureTitle(tier, selected);
            bool valid = current != null && current.ZoneCount > 0;
            string detail = valid ? NameOf(tier, selected) + "  ·  " + current.ZoneCount + " 格" : "尚未选取法理";
            Text(new Rect(13, 68, 313, 25), detail, label, valid ? SeaGlass : Theme.ColMuted);
            for (int i = 0; i < Tools.Length; i++)
            {
                var nextTool = (BorderTool)i;
                bool enabled = valid || nextTool == BorderTool.Inspect || nextTool == BorderTool.Found;
                if (!Tab(10 + 108 * (i % 3), 96 + 29 * (i / 3), 105, 26, Tools[i], tool == nextTool,
                    enabled, nextTool == BorderTool.Erase)) continue;
                tool = nextTool;
                feedback = string.Empty;
                plan = null;
            }
            if (tier == 0 && tool != BorderTool.Erase && tool != BorderTool.Merge)
            {
                for (int i = 0; i < Radii.Length; i++)
                {
                    if (!Tab(10 + 65 * i, 158, 61, 24, Brushes[i], radius == Radii[i])) continue;
                    radius = Radii[i];
                    plan = null;
                    feedback = string.Empty;
                }
            }
            else
            {
                string scope = tool == BorderTool.Erase || tool == BorderTool.Merge ?
                    "范围  ·  整块法理及其下属领地" : "每次调整一个" + Inst.TierLabel(tier - 1) + "，保留内部边界。";
                Text(new Rect(14, 154, 311, 28), scope, small, Theme.ColMuted);
            }

            Block(new Rect(10, 188, 321, 66), Theme.ColPanel);
            if (plan == null)
            {
                Text(new Rect(17, 190, 308, 37), Instruction(), small, Theme.ColFg);
                Text(new Rect(17, 227, 308, 23), string.IsNullOrEmpty(feedback) ?
                    "预览确认后生效  ·  不改变城市与人口归属" : feedback, small, Theme.ColGold);
                if (Tab(10, 262, 159, 32, "撤回上次修订", false, Inst.CanUndoBorder)) Undo();
                if (Tab(173, 262, 158, 32, "查看法理", false, valid))
                {
                    int target = selected;
                    Deselect();
                    CK3DeJureNativeWindow.Open(tier, target);
                }
            }
            else
            {
                Color accent = plan.Retired > 0 ? Vermilion : SeaGlass;
                string note = plan.Recipient >= 0 ? "交给 " + NameOf(tier, plan.Recipient) :
                    tool == BorderTool.Merge ? "并入 " + NameOf(tier, plan.Clicked) + " 的领地" :
                    tool == BorderTool.Erase ? "清空全部下属法理" : "涉及 " + plan.Cells.Count + " 格";
                Text(new Rect(17, 191, 308, 28), Tools[(int)tool] + "  " + plan.AreaBefore + " → " +
                    plan.AreaAfter + " 格   " + note, label, accent);
                Text(new Rect(17, 219, 308, 29), "新增 " + plan.Created + " 项法理   ·   移除 " + plan.Retired +
                    " 项法理   ·   城市保留", small, Theme.ColFg);
                if (Tab(10, 262, 159, 32, plan.Retired > 0 ? "确认移除并修界" : "确认修界",
                    true, true, plan.Retired > 0)) Apply();
                if (Tab(173, 262, 158, 32, "取消预览")) { plan = null; feedback = string.Empty; }
            }
            Text(new Rect(13, 296, 317, 25), "拖动标题可移位  ·  本年可撤回一步  ·  右键退出", small, Theme.ColMuted);
        }

        // Project the actual eight-tile zone corners, including the tabletop camera's
        // tilt and orbit. A single GL batch avoids a GUI control per square on large maps.
        private void DrawProjection()
        {
            if (plan == null)
            {
                drawnPlan = null;
                mask.Clear();
                return;
            }
            Camera camera = World.world.camera;
            if (camera == null) return;
            if (previewInk == null)
            {
                Shader shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null) return;
                previewInk = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                previewInk.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                previewInk.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                previewInk.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                previewInk.SetInt("_ZWrite", 0);
                previewInk.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            if (!ReferenceEquals(drawnPlan, plan))
            {
                drawnPlan = plan;
                mask.Clear();
                foreach (int z in plan.Cells) mask.Add(z);
            }
            if (!previewInk.SetPass(0)) return;
            int width = plan.After.Width;
            Color edge = plan.Retired > 0 || plan.Tool == BorderTool.Trim ? Vermilion : SeaGlass;
            Color fill = new Color(edge.r, edge.g, edge.b, .3f);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, 0, Screen.height);
            GL.Begin(GL.QUADS);
            foreach (int cell in plan.Cells)
            {
                int x = cell % width * 8, y = cell / width * 8;
                Vector3 a = camera.WorldToScreenPoint(new Vector3(x, y, -.15f));
                Vector3 b = camera.WorldToScreenPoint(new Vector3(x + 8, y, -.15f));
                Vector3 c = camera.WorldToScreenPoint(new Vector3(x + 8, y + 8, -.15f));
                Vector3 d = camera.WorldToScreenPoint(new Vector3(x, y + 8, -.15f));
                if (a.z <= 0 || b.z <= 0 || c.z <= 0 || d.z <= 0) continue;
                a.z = b.z = c.z = d.z = 0f;
                GL.Color(fill);
                GL.Vertex(a); GL.Vertex(b); GL.Vertex(c); GL.Vertex(d);
                GL.Color(edge);
                if (!mask.Contains(cell - width)) Stroke(a, b);
                if (cell % width == width - 1 || !mask.Contains(cell + 1)) Stroke(b, c);
                if (!mask.Contains(cell + width)) Stroke(c, d);
                if (cell % width == 0 || !mask.Contains(cell - 1)) Stroke(d, a);
            }
            GL.End();
            GL.PopMatrix();
        }

        private static void Stroke(Vector3 a, Vector3 b)
        {
            Vector3 offset = new Vector3(a.y - b.y, b.x - a.x, 0f).normalized * 1.25f;
            GL.Vertex(a + offset); GL.Vertex(a - offset); GL.Vertex(b - offset); GL.Vertex(b + offset);
        }
    }
}
