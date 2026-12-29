using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>Shared typography and selectors for the five folios in the native stone windows.</summary>
    internal static class CK3FolioUI
    {
        internal static readonly Color Script = new Color32(239, 195, 113, 255);
        internal static readonly Color Language = new Color32(137, 207, 236, 255);
        internal static readonly Color Culture = new Color32(129, 219, 177, 255);
        internal static readonly Color Faith = new Color32(211, 179, 245, 255);
        internal static readonly Color Court = new Color32(252, 164, 132, 255);

        internal static void Toast(string message)
        {
            if (!string.IsNullOrEmpty(message) && TabletopControlUI.Instance != null)
                TabletopControlUI.Instance.ShowToast(message);
        }

        // Short labels also appear in the native rich-text controls. A player can rename any meta.
        internal static string Short(string text, int limit = 12)
        {
            if (string.IsNullOrEmpty(text) || limit < 1) return "—";
            text = text.Replace('<', '〈').Replace('>', '〉').Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (text.Length == 0) return "—";
            if (text.Length <= limit) return text;
            int end = limit - 1;
            if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end) + "…";
        }

        internal static Text Body(Transform parent, string text, Color? color = null, int size = 8)
        {
            Text line = CK3DeJureNativeWindow.CreateText(parent, text, size,
                color ?? CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            line.raycastTarget = false;
            line.supportRichText = false;
            return line;
        }

        internal static RectTransform Panel(Transform parent, Color accent, string title, string subtitle = null)
        {
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(parent, 7, 4f);
            if (!string.IsNullOrEmpty(title))
            {
                RectTransform row = CK3DeJureNativeWindow.CreateHRow(box, 5f);
                RectTransform mark = new GameObject("TitleRule", typeof(RectTransform), typeof(Image),
                    typeof(LayoutElement)).GetComponent<RectTransform>();
                mark.SetParent(row, false);
                Image ink = mark.GetComponent<Image>();
                ink.color = accent;
                ink.raycastTarget = false;
                LayoutElement rule = mark.GetComponent<LayoutElement>();
                rule.minWidth = rule.preferredWidth = 2f;
                rule.minHeight = rule.preferredHeight = 10f;
                Body(row, title, accent, 10).fontStyle = FontStyle.Bold;
            }
            if (!string.IsNullOrEmpty(subtitle))
                Body(box, subtitle, CK3WanguoTheme.ColMuted);
            return box;
        }

        /// <summary>Text and ornament are anchored, so translated labels cannot push other choices off the row.</summary>
        internal static Button Choice(Transform parent, string label, Color accent,
            UnityAction click, bool selected = false, bool enabled = true)
        {
            GameObject go = new GameObject("FolioChoice", typeof(RectTransform), typeof(Image),
                typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            LayoutElement layout = go.GetComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = 0f;
            layout.flexibleWidth = 1f;
            layout.minHeight = layout.preferredHeight = 20f;

            Button button = go.GetComponent<Button>();
            Image ground = go.GetComponent<Image>();
            button.targetGraphic = ground;
            ColorBlock colors = button.colors;
            Color normal = Color.Lerp(CK3WanguoTheme.ColBgDeep, accent, selected ? 0.26f : 0.10f);
            colors.normalColor = normal;
            colors.highlightedColor = Color.Lerp(normal, accent, 0.13f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = CK3WanguoTheme.ColBgDeep;
            colors.disabledColor = CK3WanguoTheme.ColPanel;
            colors.fadeDuration = 0.10f;
            button.colors = colors;
            button.interactable = enabled;
            if (enabled && click != null) button.onClick.AddListener(click);

            Text caption = CK3DeJureNativeWindow.CreateText(go.transform, label, 8,
                !enabled ? CK3WanguoTheme.ColMuted : selected ? Color.white : accent,
                TextAnchor.MiddleCenter, FontStyle.Bold);
            caption.raycastTarget = false;
            caption.supportRichText = false;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 6;
            caption.resizeTextMaxSize = 8;
            caption.verticalOverflow = VerticalWrapMode.Truncate;
            RectTransform tr = caption.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(2f, 2f);
            tr.offsetMax = new Vector2(-2f, -1f);
            if (selected)
            {
                GameObject line = new GameObject("Selected", typeof(RectTransform), typeof(Image));
                RectTransform band = line.GetComponent<RectTransform>();
                band.SetParent(go.transform, false);
                band.anchorMin = Vector2.zero;
                band.anchorMax = new Vector2(1f, 0f);
                band.offsetMin = Vector2.zero;
                band.offsetMax = new Vector2(0f, 2f);
                Image ink = line.GetComponent<Image>();
                ink.raycastTarget = false;
                ink.color = accent;
            }
            return button;
        }
    }
}
