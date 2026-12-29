using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using F = CK3TabletopMod.CK3DeJureForecast;
using UI = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using SystemMap = CK3TabletopMod.CK3InstitutionSystem;

namespace CK3TabletopMod
{
    /// <summary>Compare the world survey at any title tier before replacing manual borders.</summary>
    internal sealed class CK3DeJureReview : MonoBehaviour
    {
        private const string WindowId = "ck3_dejure_survey";
        private static ScrollWindow window;
        private static RectTransform content;
        private static SystemMap.LandSurvey plan;
        private static Kingdom source;
        private static Texture2D texture;
        private static Sprite chart;
        private static int tier, mode, region, revision;
        private static readonly string[] SectorZh = { "全图", "西北", "东北", "西南", "东南" };
        private static readonly string[] SectorEn = { "All", "NW", "NE", "SW", "SE" };
        private static bool opening;
        private static readonly Color Lost = new Color32(255, 130, 101, 255);

        private static string L(string zh, string en) => SystemMap.L(zh, en);

        private static void DisposeChart()
        {
            if (chart != null) Object.Destroy(chart);
            if (texture != null) Object.Destroy(texture);
            chart = null;
            texture = null;
        }

        private static void Release()
        {
            ++revision;
            plan = null;
            source = null;
            DisposeChart();
        }

        private void OnDisable()
        {
            if (!opening && window != null && gameObject == window.gameObject) Release();
        }

        internal static void Clear()
        {
            Release();
            if (window != null && ScrollWindow.isCurrentWindow(WindowId)) window.clickHide();
            if (content != null) Native.ClearChildrenImmediate(content);
        }

        internal static bool Open(Kingdom realm)
        {
            if (realm != null && !CK3CourtAuthority.Live(realm)) return false;
            SystemMap.LandSurvey draft = SystemMap.SurveyMap(out string reason);
            if (draft == null) { UI.Toast(reason); return false; }
            if (window == null || content == null)
            {
                window = Native.CreateNativeWindowShell(WindowId, "iconZones", out content);
                if (window == null || content == null) return false;
                window.gameObject.AddComponent<CK3DeJureReview>();
                CK3MetaWideWindowPatches.WidenMetaScrollWindow(window);
            }

            opening = true;
            try
            {
                source = realm;
                plan = draft;
                tier = SystemMap.TierCounty;
                mode = F.Both;
                region = 0;
                Render();
                Native.ShowWindowReliable(window, WindowId);
                Native.EnsureScrollHierarchyActive(window, content);
                Layout();
                return true;
            }
            finally { opening = false; }
        }

        private static void Layout()
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            if (window.scrollRect == null) return;
            window.scrollRect.StopMovement();
            window.scrollRect.verticalNormalizedPosition = 1f;
        }

        private static UnityAction Bind(int token, UnityAction action)
        {
            return () =>
            {
                if (token != revision || plan == null || window == null || !window.isActiveAndEnabled ||
                    !ScrollWindow.isCurrentWindow(WindowId)) return;
                if (!plan.SameMap())
                {
                    Clear();
                    UI.Toast(L("地图或地界已更换，请重新勘测。", "The map changed. Start a new survey."));
                    return;
                }
                action();
            };
        }

        private static void Return()
        {
            Kingdom realm = source;
            Release();
            if (CK3CourtAuthority.Live(realm)) CK3GovernanceNativeWindow.Open(realm);
            else if (window != null && ScrollWindow.isCurrentWindow(WindowId)) window.clickHide();
        }

        private static void Approve()
        {
            if (SystemMap.ApproveSurvey(plan, out SystemMap.LandSurvey replacement, out string message) || replacement == null)
                Return();
            else
            {
                plan = replacement;
                Render();
                Layout();
            }
            UI.Toast(message);
        }

        private static void Scope(bool lowerOnly)
        {
            if (plan.LowerOnly == lowerOnly) return;
            var draft = SystemMap.SurveyMap(out string reason, lowerOnly);
            if (draft == null) { UI.Toast(reason); return; }
            plan = draft;
            if (lowerOnly && tier >= 2) tier = SystemMap.TierCounty;
            Render();
            Layout();
        }

        private static void Plot(Transform box, F survey)
        {
            var map = new F.Miniature(survey, tier, mode);
            texture = new Texture2D(map.Width, map.Height, TextureFormat.RGB24, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            texture.LoadRawTextureData(map.RGB);
            texture.Apply(false, true);
            Rect slice = new Rect(0, 0, map.Width, map.Height);
            if (region != 0)
            {
                int w = (map.Width + 1) / 2, h = (map.Height + 1) / 2;
                slice = new Rect(region % 2 == 0 ? map.Width - w : 0, region <= 2 ? map.Height - h : 0, w, h);
            }
            chart = Sprite.Create(texture, slice, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            GameObject go = new GameObject("SurveyChart", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(box, false);
            var image = go.GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.sprite = chart;
            var size = go.GetComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0;
            size.flexibleWidth = 1;
            size.minHeight = size.preferredHeight = Mathf.Clamp(326f * map.Height / map.Width, 80f, 185f);
        }

        private static void Render()
        {
            int token = ++revision;
            Native.ClearChildrenImmediate(content);
            DisposeChart();
            F survey = plan.Forecast;
            F.Layer layer = survey.Layers[tier];
            bool zh = SystemMap.UseHanzi;
            if (window.titleText != null) window.titleText.text = L("六级法理勘测", "De jure survey");
            bool local = plan.LowerOnly;
            var scope = Native.CreateHRow(content, 3f);
            UI.Choice(scope, L("重划六级", "All six tiers"), UI.Court, Bind(token, () => Scope(false)), !local);
            UI.Choice(scope, L("只划伯侯  ·  保留公国以上", "Keep duchies and above"), UI.Culture,
                Bind(token, () => Scope(true)), local);
            var tiers = Native.CreateHRow(content, 2f);
            for (int i = 0; i < survey.Layers.Length; i++)
            {
                int next = i;
                string name = !zh && i == 1 ? "March" : SystemMap.TierLabel(i);
                UI.Choice(tiers, name, UI.Script, Bind(token, () => { tier = next; Render(); }), tier == next);
            }

            string area = SystemMap.TierLabel(tier) + "   " + layer.Previous + "  →  " + layer.Proposed;
            var box = UI.Panel(content, UI.Script, area + L("      延续 ", "      Continued ") + layer.Retained,
                local ? L("沿现有公国边界细分伯国和侯国，保留原先未划归的区域。北向上。",
                          "Redivide existing duchies. Unclaimed land stays unclaimed. North is up.") :
                L("山脊、河道、海峡与城邑共同决定新界。北向上，每格为一个地图区。",
                  "Ridges, rivers, straits and towns shape the borders. North is up. One cell per map zone."));
            var views = Native.CreateHRow(box, 3f);
            UI.Choice(views, L("原图", "Current"), Lost, Bind(token, () => { mode = F.Before; Render(); }), mode == F.Before);
            UI.Choice(views, L("叠看", "Overlay"), UI.Script, Bind(token, () => { mode = F.Both; Render(); }), mode == F.Both);
            UI.Choice(views, L("重算后", "Proposed"), UI.Culture, Bind(token, () => { mode = F.After; Render(); }), mode == F.After);
            Plot(box, survey);
            var zoom = Native.CreateHRow(box, 2);
            for (int i = 0; i < SectorZh.Length; i++)
            {
                int next = i;
                UI.Choice(zoom, (zh ? SectorZh : SectorEn)[i], UI.Language,
                    Bind(token, () => { region = next; Render(); }), region == i);
            }
            var legend = Native.CreateHRow(box, 10);
            UI.Body(legend, L("金 · 保留 ", "Gold · kept ") + layer.UnchangedEdges, UI.Script);
            UI.Body(legend, L("红 · 撤去 ", "Red · lost ") + layer.RemovedEdges, Lost);
            UI.Body(legend, L("青 · 新增 ", "Jade · new ") + layer.AddedEdges, UI.Culture);
            UI.Body(box, L("上列为全图边界段数。叠图中赭色表示转属。", "Counts cover the whole map. Ochre marks transfers in overlay."));
            UI.Body(box, L("此层归属变化 ", "Reassigned ") + layer.ChangedArea +
                L(" 格    全图新纳 ", " cells    Joined ") + survey.AddedLand + L(" 格    划出 ", "    Left ") +
                survey.RemovedLand + L(" 格", ""));

            var notes = UI.Panel(content, UI.Court,
                (local ? L("只重算伯侯   ·   手定地名的领地 ", "Two lower tiers   ·   Named by you ") :
                         L("六级一并重算   ·   手定地名的领地 ", "All six tiers   ·   Named by you ")) +
                survey.BeforeLocks + " → " + survey.AfterLocks);
            if (survey.Changed)
            {
                UI.Body(notes, L("新旧同级领地重叠均过半，延续原名和头衔沿革。手定本名和各文化称呼按重叠面积优先迁移。",
                    "History continues where both territories overlap by more than half. Custom names take priority."));
                if (survey.AfterLocks < survey.BeforeLocks)
                    UI.Body(notes, L("注意，有手定名无法保留。", "Some custom names cannot be kept."), Lost);
                UI.Body(notes, local
                    ? L("将替换伯侯手绘边界并清空撤销记录。城邑实际归属不变。",
                        "Replaces lower borders and clears undo history. City ownership stays put.")
                    : L("将替换六级手绘边界并清空撤销记录。城邑实际归属不变。",
                        "Replaces manual borders and clears undo history. City ownership stays put."), Lost);
            }
            else UI.Body(notes, L("各级地界均无变化，不需要重算。", "All borders match. No redraw is needed."), UI.Culture);
            var actions = Native.CreateHRow(notes, 4f);
            UI.Choice(actions, L("保留原图", "Keep current map"), UI.Culture, Bind(token, Return));
            UI.Choice(actions, local ? L("确认重算伯侯", "Redraw lower tiers") :
                L("确认重算六级", "Redraw all six tiers"), Lost, Bind(token, Approve), enabled: survey.Changed);
        }
    }
}
