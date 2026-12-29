using System;
using UnityEngine;
using UnityEngine.UI;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Exercise = CK3TabletopMod.CK3RidingExercise;
using Group = CK3TabletopMod.CK3RidingExercise.Group;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    // One scene and one set of controls for the lifetime of this page. Only
    // the frame and the bounds of a handful of images change while playing.
    internal sealed class CK3RidingYard : MonoBehaviour
    {
        private static readonly string[] Groups = { "冲阵", "战马", "枪骑", "弓骑" };
        private static readonly string[] Colors =
            { "青绿", "朱红", "赤橙", "金黄", "叶绿", "翡翠", "湖青", "天蓝", "靛蓝", "紫罗", "玫红", "象牙", "玄黑" };
        private static readonly string[] Hints =
        {
            "平地示范。直线助跑一格伏枪，满三格正面命中步兵可击飞。实战受质量、障碍和地势影响，冲锋回气五秒。",
            "查看无主战马的步态和受创动作。战马没有披风，换色只影响骑手。",
            "逐格看骑手如何上马、伏枪和突刺。急转、停步或被推开会中断冲锋，需重新助跑。",
            "看马步与引弓、松弦怎样配合。箭矢仅作示意，实战采用武器本身的射速与射程，骑射不会击飞步兵。"
        };

        private readonly Exercise sheet = new Exercise();
        private Func<bool> current;
        private int dye, original;
        private float sampled;
        private bool left;
        private Image background, horse, gear, infantry, dust, mountShadow, footShadow, arrow;
        private Text status, hint, play, rate, previous, next, resetColor;
        private readonly Text[] groups = new Text[Groups.Length];
        private Exercise.Drill captionSource;
        private string[] captions;

        internal static void Place(Transform parent, int original, Func<bool> current)
        {
            Transform box = Folio.Panel(parent, Folio.Court, "校场  ·  只供观摩，不调动部队");
            Transform tabs = Native.CreateHRow(box, 2f);
            var stage = new GameObject("RidingYard", typeof(RectTransform), typeof(Image),
                typeof(CK3RidingYard), typeof(LayoutElement));
            stage.transform.SetParent(box, false);
            LayoutElement size = stage.GetComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = 126;
            size.flexibleWidth = 1f;
            var yard = stage.GetComponent<CK3RidingYard>();
            yard.current = current;
            yard.original = yard.dye = original;
            yard.background = stage.GetComponent<Image>();
            yard.background.raycastTarget = false;
            yard.background.sprite = CK3Cavalry.PracticeArt(0);
            if (yard.background.sprite == null)
            {
                stage.SetActive(false);
                tabs.gameObject.SetActive(false);
                Folio.Body(box, "校场图缺失，请检查 Data/CK3Practice.png。军马名册仍可使用。");
                return;
            }
            yard.mountShadow = yard.Layer("HorseShadow");
            yard.footShadow = yard.Layer("FootShadow");
            yard.dust = yard.Layer("Dust");
            yard.infantry = yard.Layer("Infantry");
            yard.horse = yard.Layer("Horse");
            yard.gear = yard.Layer("Bow");
            yard.arrow = yard.Layer("Arrow");
            yard.Controls(box, tabs);
            yard.Refresh();
        }

        private Image Layer(string name)
        {
            var layer = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            layer.transform.SetParent(transform, false);
            layer.raycastTarget = false;
            return layer;
        }

        private Text Key(Transform row, string label, Action click)
        {
            var button = Folio.Choice(row, label, Folio.Script, () =>
            {
                if (current == null || !current()) return;
                click();
                Refresh();
            });
            return button.GetComponentInChildren<Text>();
        }

        private void Controls(Transform box, Transform tabs)
        {
            for (int i = 0; i < Groups.Length; i++)
            {
                Group group = (Group)i;
                groups[i] = Key(tabs, Groups[i], () => sheet.Select(group));
            }
            Transform nav = Native.CreateHRow(box, 2f);
            previous = Key(nav, "上一段", () => sheet.Next(-1));
            status = Folio.Body(nav, "", Folio.Culture, 9);
            status.alignment = TextAnchor.MiddleCenter;
            status.resizeTextForBestFit = true;
            status.resizeTextMinSize = 7;
            status.resizeTextMaxSize = 9;
            status.verticalOverflow = VerticalWrapMode.Truncate;
            var width = status.gameObject.AddComponent<LayoutElement>();
            width.preferredWidth = width.minWidth = 0;
            width.flexibleWidth = 2.8f;
            width.preferredHeight = width.minHeight = 20;
            next = Key(nav, "下一段", () => sheet.Next(1));
            Transform playbar = Native.CreateHRow(box, 2f);
            Key(playbar, "重播", sheet.Restart);
            Key(playbar, "上一帧", () => sheet.Step(-1));
            play = Key(playbar, "暂停", sheet.Toggle);
            Key(playbar, "下一帧", () => sheet.Step(1));
            rate = Key(playbar, "原速", sheet.Slow);
            Transform colors = Native.CreateHRow(box, 2f);
            Key(colors, "前一色", () => dye = (dye + Colors.Length - 1) % Colors.Length);
            resetColor = Key(colors, "", () => dye = original);
            Key(colors, "后一色", () => dye = (dye + 1) % Colors.Length);
            Key(colors, "转向", () => left = !left);
            hint = Folio.Body(box, "", Folio.Language);
        }

        private void Refresh()
        {
            sampled = Time.unscaledTime;
            for (int i = 0; i < groups.Length; i++)
            {
                bool selected = (int)sheet.Tab == i;
                groups[i].text = selected ? "〔" + Groups[i] + "〕" : Groups[i];
                groups[i].color = selected ? Color.white : Folio.Script;
            }
            bool demo = sheet.Tab == Group.Charge;
            previous.text = demo ? "上一段" : "上个动作";
            next.text = demo ? "下一段" : "下个动作";
            play.text = sheet.Playing ? "暂停" : "继续";
            rate.text = sheet.Divisor == 1 ? "原速" : sheet.Divisor == 2 ? "半速" : "四分之一速";
            resetColor.text = (dye == original ? "本国" : "复原") + " · " + Colors[dye];
            hint.text = Hints[(int)sheet.Tab];
            transform.localScale = new Vector3(left ? -1 : 1, 1, 1);
            if (captionSource != sheet.Current)
            {
                captionSource = sheet.Current;
                var poses = captionSource.Samples;
                captions = new string[poses.Length];
                string name = demo ? "" : (sheet.Index + 1) + "/" + sheet.Count + "  " + captionSource.Name;
                for (int i = 0; i < poses.Length; i++)
                {
                    string verb = poses[i].Action;
                    captions[i] = name + (verb == captionSource.Name ? "" : "  " + verb) +
                        "   " + (i + 1) + " / " + poses.Length;
                }
            }
            Paint();
        }

        // Top-left coordinates match the game's pixel sheets. All layers use
        // identical normalized anchors, including mirrored lances and arrows.
        private static void Put(Image layer, Sprite sprite, float x, float y, float w, float h)
        {
            if (layer.sprite != sprite) layer.sprite = sprite;
            layer.enabled = sprite != null;
            if (sprite == null) return;
            var rect = layer.rectTransform;
            rect.anchorMin = new Vector2(x / 244, 1 - (y + h) / 96);
            rect.anchorMax = new Vector2((x + w) / 244, 1 - y / 96);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void Paint()
        {
            var p = sheet.Now;
            bool demo = sheet.Tab == Group.Charge;
            Sprite body, overlay;
            bool found = CK3Cavalry.TryPracticeFrame(p.Body, p.Column, dye,
                sheet.Tab == Group.Bow, p.Draw, p.Loose, out body, out overlay);
            status.text = found ? captions[sheet.Frame] : "图集缺失，请检查 Data";
            const float ground = 84, tile = 14;
            bool shooting = sheet.Tab == Group.Bow && sheet.Current.Samples.Length > Rules.Columns;
            float zoom = demo ? 1 : 2.75f;
            float rider = demo ? 34 + p.Travel * tile : shooting ? 89 : 122;
            float soldier = 34 + (sheet.Target + p.Flight) * tile;
            float shade = Math.Max(2, 6 - p.Height * 1.7f);
            Sprite shadow = CK3Cavalry.PracticeArt(1);
            Put(mountShadow, found ? shadow : null, rider - 14 * zoom, ground - 1, 28 * zoom, 3 * zoom);
            Put(footShadow, demo ? shadow : null, soldier - shade, ground - 1, 2 * shade, 3);
            Put(infantry, demo ? CK3Cavalry.PracticeArt(p.Soldier) : null,
                soldier - 16, ground - 28 - tile * p.Height, 32, 32);
            Put(dust, p.Dust == 0 ? null : CK3Cavalry.PracticeArt(p.Dust),
                p.Dust >= 52 ? soldier - 24 : rider - 43, ground - 28, 48, 32);
            Put(horse, body, rider - 24 * zoom, ground - 28 * zoom, 48 * zoom, 32 * zoom);
            Put(gear, overlay, rider - 24 * zoom, ground - 28 * zoom, 48 * zoom, 32 * zoom);

            // Stay level with the release pose, independent of the next hoof beat.
            if (found && shooting && p.Loose >= 0)
            {
                var origin = sheet.Current.Samples[Exercise.LooseFrame];
                int pose = Rules.RangedPose((int)origin.Body * Rules.Columns + origin.Column);
                float x = rider + (Rules.ShoulderX[pose] - 20) * zoom + (float)p.Loose * 285;
                float y = ground - (32 - Rules.ShoulderY[pose]) * zoom;
                Put(arrow, CK3Cavalry.PracticeArt(60), x, y, zoom * 16, zoom * 4);
            }
            else arrow.enabled = false;
        }

        private void LateUpdate()
        {
            if (current == null || !sheet.Playing) return;
            float now = Time.unscaledTime;
            float elapsed = now - sampled;
            sampled = now;
            if (!sheet.Advance(elapsed)) return;
            if (!current()) { current = null; return; }
            Paint();
        }
    }
}
