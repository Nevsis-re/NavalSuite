using System;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 给仍然用 IMGUI 的复杂工具面板（飞机模型导入 F7、挂载编辑器 F8）套一层「原版配色」：
    /// 深色圆角面板底、深灰按钮、橙色悬停/按下、白色文字、原版字体。
    /// 简单面板已经改用 VanillaUi 的原版组件，不需要这里。
    /// </summary>
    internal static class VanillaSkin
    {
        private static GUISkin _skin;
        private static Texture2D _texWindow;
        private static Texture2D _texButton;
        private static Texture2D _texHover;
        private static Texture2D _texActive;
        private static Texture2D _texField;

        /// <summary>懒加载的原版风格 GUISkin。</summary>
        internal static GUISkin Skin
        {
            get
            {
                if (_skin != null) return _skin;
                try
                {
                    _texWindow = Solid(new Color(0.075f, 0.085f, 0.10f, 0.98f));
                    _texButton = Solid(new Color(0.16f, 0.18f, 0.21f, 1f));
                    _texHover = Solid(new Color(0.24f, 0.27f, 0.31f, 1f));
                    _texActive = Solid(new Color(0.85f, 0.55f, 0.12f, 1f));
                    _texField = Solid(new Color(0.11f, 0.12f, 0.14f, 1f));

                    GUISkin s = (GUISkin)UnityEngine.Object.Instantiate(GUI.skin);
                    Font f = FindFont();
                    if (f != null) s.font = f;

                    s.window.normal.background = _texWindow;
                    s.window.normal.textColor = new Color(0.95f, 0.95f, 0.95f);
                    s.window.onNormal.background = _texWindow;
                    s.window.border = new RectOffset(0, 0, 0, 0);
                    s.window.padding = new RectOffset(10, 10, 24, 10);

                    Style(s.box, _texWindow, Color.white);
                    Style(s.button, _texButton, new Color(0.93f, 0.94f, 0.96f));
                    s.button.hover.background = _texHover;
                    s.button.hover.textColor = new Color(0.98f, 0.98f, 0.98f);
                    s.button.active.background = _texActive;
                    s.button.active.textColor = new Color(0.08f, 0.08f, 0.08f);
                    s.button.border = new RectOffset(0, 0, 0, 0);

                    Style(s.textField, _texField, new Color(0.95f, 0.95f, 0.95f));
                    s.textField.border = new RectOffset(0, 0, 0, 0);
                    Style(s.label, null, new Color(0.90f, 0.91f, 0.93f));
                    Style(s.toggle, null, new Color(0.90f, 0.91f, 0.93f));

                    _skin = s;
                }
                catch (Exception) { }
                return _skin != null ? _skin : GUI.skin;
            }
        }

        private static Font FindFont()
        {
            try
            {
                if (UI_ModifyPanel.Instance != null && UI_ModifyPanel.Instance.Image_text != null)
                {
                    UnityEngine.UI.Text t = UI_ModifyPanel.Instance.Image_text.GetComponent<UnityEngine.UI.Text>();
                    if (t != null && t.font != null) return t.font;
                }
                UnityEngine.UI.Text any = UnityEngine.Object.FindObjectOfType<UnityEngine.UI.Text>();
                if (any != null) return any.font;
            }
            catch (Exception) { }
            return null;
        }

        private static void Style(GUIStyle st, Texture2D bg, Color text)
        {
            if (st == null) return;
            if (bg != null) st.normal.background = bg;
            st.normal.textColor = text;
        }

        private static Texture2D Solid(Color c)
        {
            Texture2D t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }
    }
}
