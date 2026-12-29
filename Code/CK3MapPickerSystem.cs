using System;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Unified Click-on-Map Kingdom Picker!
    /// Replaces tedious repeated "切换国" cycling across De Jure, Diplomacy, Governance, and Lord Mode UIs.
    /// Hides the active window cleanly, shows a top banner prompt, lets the player left-click any kingdom
    /// directly on the map, and invokes the callback immediately! Right-click / ESC cancels cleanly.
    /// </summary>
    public static class CK3MapPickerSystem
    {
        private static bool _active;
        private static string _promptZh = string.Empty;
        private static Action<Kingdom> _onPicked;
        private static Action _onCancel;

        public static bool IsPicking { get { return _active; } }
        public static string PromptText { get { return _promptZh; } }

        public static void BeginPickKingdom(string promptZh, Action<Kingdom> onPicked, Action onCancel = null)
        {
            _active = true;
            _promptZh = string.IsNullOrEmpty(promptZh) ? "请选择目标王国" : promptZh;
            _onPicked = onPicked;
            _onCancel = onCancel;
            if (ScrollWindow.isWindowActive())
            {
                ScrollWindow.hideAllEvent(true);
            }
        }

        public static void CompletePick(Kingdom picked)
        {
            if (!_active) return;
            Action<Kingdom> cb = _onPicked;
            ClearState();
            if (picked != null && picked.isAlive() && cb != null)
            {
                cb(picked);
            }
        }

        public static void CancelPick()
        {
            if (!_active) return;
            Action cb = _onCancel;
            ClearState();
            if (cb != null) cb();
        }

        private static void ClearState()
        {
            _active = false;
            _promptZh = string.Empty;
            _onPicked = null;
            _onCancel = null;
        }
    }

    public class CK3MapPickerUI : MonoBehaviour
    {
        private void Update()
        {
            if (!CK3MapPickerSystem.IsPicking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            {
                CK3MapPickerSystem.CancelPick();
            }
        }

        private void Awake() { useGUILayout = false; }

        private void OnGUI()
        {
            if (!CK3MapPickerSystem.IsPicking) return;

            float w = 440f;
            float h = 38f;
            Rect r = new Rect((Screen.width - w) * 0.5f, 52f, w, h);

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.14f, 0.12f, 0.08f, 0.96f);
            GUI.Box(r, string.Empty);

            GUIStyle lbl = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            lbl.normal.textColor = new Color(1.0f, 0.85f, 0.38f, 1.0f);
            GUI.Label(new Rect(r.x + 12f, r.y + 4f, w - 92f, h - 8f),
                "🎯 " + CK3MapPickerSystem.PromptText + "（左键点地图 · 右键/ESC取消）", lbl);

            GUI.backgroundColor = new Color(0.42f, 0.22f, 0.18f, 0.98f);
            if (GUI.Button(new Rect(r.xMax - 72f, r.y + 6f, 62f, h - 12f), "取消"))
            {
                CK3MapPickerSystem.CancelPick();
            }
            GUI.backgroundColor = prevBg;
        }
    }
}
