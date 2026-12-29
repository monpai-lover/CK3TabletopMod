using System;
using UnityEngine;
using UnityEngine.UI;
using Armament = CK3TabletopMod.CK3CavalryRules.Armament;
using Entry = CK3TabletopMod.CK3Cavalry.StableEntry;
using Folio = CK3TabletopMod.CK3FolioUI;

namespace CK3TabletopMod
{
    /// <summary>One live saddle beside a painted camp. Both sprite layers
    /// are borrowed from combat, in the same pose with the same pivot.</summary>
    internal sealed class CK3StableYard : MaskableGraphic
    {
        private Image mount, equipment;
        private Text status, strength;
        private Actor rider, horse;
        private long riderId, horseId;
        private Kingdom realm;
        private Func<bool> current;
        private float nextSample;
        private int lastHealth = -1, lastMaximum, lastState = -1, lastValue;

        private static readonly Color Amber = new Color32(251, 193, 105, 255);
        private static readonly Color Ink = new Color32(20, 34, 36, 255);
        private static readonly Color Reed = new Color32(159, 119, 87, 255);

        internal static void Place(Transform parent, Entry entry, Func<bool> current)
        {
            var host = new GameObject("StableYard", typeof(RectTransform), typeof(CanvasRenderer),
                typeof(CK3StableYard), typeof(LayoutElement));
            host.transform.SetParent(parent, false);
            LayoutElement size = host.GetComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = 72f;
            size.flexibleWidth = 1f;
            CK3StableYard yard = host.GetComponent<CK3StableYard>();
            yard.raycastTarget = false;
            yard.current = current;
            yard.realm = entry.Rider.kingdom;
            yard.rider = entry.Rider;
            yard.riderId = entry.Rider.id;
            yard.horse = entry.Horse;
            yard.horseId = entry.Horse.id;
            yard.mount = yard.Layer("Horse");
            yard.equipment = yard.Layer("Bow");
            yard.Line("骑手   " + Folio.Short(entry.Rider.getName(), 13), 3, Amber, 10);
            yard.Line("战马   " + Folio.Short(entry.Horse.getName(), 13), 20, Color.white, 9);
            yard.strength = yard.Line("", 37, Folio.Culture, 8);
            yard.status = yard.Line("", 53, Folio.Language, 8);
            yard.Paint(entry);
        }

        private Image Layer(string label)
        {
            var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(transform, false);
            image.preserveAspect = true;
            image.raycastTarget = false;
            RectTransform rect = image.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(.35f, 1);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return image;
        }

        private Text Line(string label, int top, Color ink, int size)
        {
            Text text = Folio.Body(transform, label, ink, size);
            text.rectTransform.anchorMin = new Vector2(.37f, 1);
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(0, -top - 16);
            text.rectTransform.offsetMax = new Vector2(-3, -top);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 6;
            text.resizeTextMaxSize = size;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            if (size == 10) text.fontStyle = FontStyle.Bold;
            return text;
        }

        private void Paint(Entry entry)
        {
            if (mount.sprite != entry.Body) mount.sprite = entry.Body;
            if (equipment.sprite != entry.Overlay) equipment.sprite = entry.Overlay;
            mount.enabled = entry.Body != null;
            equipment.enabled = entry.Body != null && entry.Overlay != null;
            int health = horse.getHealth(), maximum = horse.getMaxHealth();
            if (health != lastHealth || maximum != lastMaximum)
            {
                lastHealth = health;
                lastMaximum = maximum;
                strength.text = "战马生命   " + health + " / " + maximum;
            }
            // Update text only when a visible number or the combat state changes.
            int state = !entry.Mounted ? 0 :
                entry.Weapon == Armament.Bow ? entry.Releasing ? 1 : entry.Drawing ? 2 : 3 :
                entry.Weapon == Armament.OtherRanged ? 4 :
                entry.Charging ? 5 : entry.Recovery > 0 ? 6 : entry.Preparing ? 7 : 8;
            int value = state == 6 ? (int)Math.Ceiling(entry.Recovery * 10) :
                state >= 7 ? (int)(Mathf.Clamp(entry.RunUp, 0, CK3CavalryRules.RunUp) * 10) : 0;
            if (lastState == state && lastValue == value) return;
            lastState = state;
            lastValue = value;
            switch (state)
            {
                case 0: status.text = "步行  ·  战马随行"; break;
                case 1: status.text = "弓骑  ·  放箭"; break;
                case 2: status.text = "弓骑  ·  引弓"; break;
                case 3: status.text = "弓骑  ·  待射"; break;
                case 4: status.text = "骑乘远射  ·  无冲锋"; break;
                case 5: status.text = "冲锋  ·  正面命中可击飞步兵"; break;
                case 6: status.text = "回气  ·  还需 " + Tenths(value) + " 秒"; break;
                default:
                    status.text = (state == 7 ? "伏枪" : "助跑") + "  ·  " + Tenths(value) + " / " +
                        CK3CavalryRules.RunUp + " 格";
                    break;
            }
        }

        private static string Tenths(int value) { return value / 10 + "." + value % 10; }

        private void LateUpdate()
        {
            if (current == null || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .04f;
            Entry live;
            if (!current() || !CK3Cavalry.TryStableEntry(rider, out live) ||
                rider.id != riderId || rider.kingdom != realm || live.Horse != horse || horse.id != horseId)
            {
                mount.enabled = equipment.enabled = false;
                strength.text = "";
                status.text = "骑手或战马已变，请刷新名册。";
                current = null;
                return;
            }
            Paint(live);
        }

        // Dusk behind the paddock. Local drawing area is 320 by 72.
        private struct Yard
        {
            internal VertexHelper Mesh;
            internal Rect Area;

            private void Point(float x, float y, Color color)
            {
                Mesh.AddVert(new Vector2(Area.x + Area.width * x / 320,
                    Area.y + Area.height * y / 72), color, Vector2.zero);
            }

            internal void Band(float x, float y, float w, float h, Color color, float taper = 0)
            {
                int n = Mesh.currentVertCount;
                Point(x, y, color);
                Point(x + taper, y + h, color);
                Point(x + w - taper, y + h, color);
                Point(x + w, y, color);
                Mesh.AddTriangle(n, n + 1, n + 2);
                Mesh.AddTriangle(n, n + 2, n + 3);
            }

            internal void Pavilion(int x, int y, int w)
            {
                Band(x, y + 4, 1, 17, Ink);
                Band(x + 1, y + 17, 8, 4, Amber);
                Band(x + 9, y + 16, 3, 4, Amber);
                Band(x - w + 2, y, 2 * w - 4, 6, Reed);
                Band(x - w, y + 6, w * 2, 8, Ink, w - 1);
                Band(x - 2, y, 4, 8, Ink, 1);
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var p = new Yard { Area = GetPixelAdjustedRect(), Mesh = mesh };
            p.Band(0, 0, 320, 72, Ink);
            p.Band(0, 0, 112, 72, new Color32(140, 95, 93, 255));
            p.Band(0, 17, 112, 35, new Color32(225, 147, 102, 255));
            p.Band(70, 49, 18, 8, Amber);
            p.Band(70, 57, 18, 5, Amber, 5);
            p.Band(75, 44, 8, 5, Amber, -5);
            p.Band(53, 55, 29, 1, new Color32(230, 154, 91, 255));
            p.Band(0, 20, 50, 25, Reed, 24);
            p.Band(24, 20, 66, 20, Reed, 33);
            p.Band(72, 20, 40, 27, Reed, 18);
            p.Pavilion(9, 17, 9);
            p.Pavilion(102, 17, 9);
            p.Band(0, 0, 112, 19, new Color32(203, 148, 94, 255));
            p.Band(0, 12, 112, 2, Reed);
            for (int x = 3; x < 112; x += 15) p.Band(x, 8, 2, 11, Reed);
            p.Band(0, 0, 112, 9, Reed);
            p.Band(19, 4, 74, 3, Ink, 6);
            p.Band(112, 0, 1, 72, CK3WanguoTheme.ColBrass);
        }
    }
}
