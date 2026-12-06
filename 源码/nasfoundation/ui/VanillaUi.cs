using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// 原版风格 UI 组件库（运行时拼装）：所有面板/按钮/开关/输入框都克隆游戏自带的
    /// UI_ModifyPanel.Image_text / Image_Button / Image_Toggle 与「建造工具」面板，
    /// 因此字体、圆角、配色、悬停高亮都与原版一致，不需要额外素材。
    /// 给插件各工具面板（白模/彩模/画线/机模/挂载）统一使用。
    /// </summary>
    internal static class VanillaUi
    {
        private const string LogTag = "[原版UI] ";
        private const string PanelProtoName = "Image_BuildTools";

        /// <summary>原版组件库是否就绪。</summary>
        internal static bool Ready { get; private set; }
        /// <summary>日志输出回调。</summary>
        internal static Action<string> LogHook;
        /// <summary>目标画布。</summary>
        internal static Transform Canvas { get; private set; }

        private static GameObject _textProto;
        private static GameObject _buttonProto;
        private static GameObject _toggleProto;
        private static GameObject _inputProto;
        private static GameObject _panelProto;
        private static Transform _closeProto;
        private static bool _warned;

        // ------------------------------------------------------------------ 初始化

        /// <summary>从原版建造界面抓取模板组件。</summary>
        internal static void Init()
        {
            Ready = false;
            Canvas = null;
            try
            {
                UI_ModifyPanel panel = UI_ModifyPanel.Instance;
                Builder_Camera bc = Builder_Camera.instance;
                if (panel == null || bc == null || bc.multiSelectWindow == null || bc.parent == null) return;

                Canvas = bc.multiSelectWindow.parent;      // HideGroup1（和原版工具栏同一层）
                _panelProto = bc.multiSelectWindow.gameObject;
                _textProto = panel.Image_text;
                _buttonProto = panel.Image_Button;
                _toggleProto = panel.Image_Toggle;
                _closeProto = FindDeep(bc.multiSelectWindow, "Button_Close");

                InputField inputTpl = bc.multiSelectWindow.GetComponentInChildren<InputField>(true);
                if (inputTpl != null) _inputProto = inputTpl.gameObject;

                Ready = _panelProto != null && _textProto != null && _buttonProto != null && Canvas != null;
                if (Ready)
                    Info("原版 UI 组件库就绪：面板=" + _panelProto.name + " 按钮=" + _buttonProto.name +
                         " 文本=" + _textProto.name + " 开关=" + (_toggleProto != null ? _toggleProto.name : "无") +
                         " 输入框=" + (_inputProto != null ? _inputProto.name : "无"));
            }
            catch (Exception ex)
            {
                Warn("初始化失败: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 面板

        /// <summary>用原版组件拼出的浮动面板。</summary>
        internal sealed class Panel
        {
            /// <summary>面板根物体。</summary>
            internal GameObject Root;
            /// <summary>面板矩形。</summary>
            internal RectTransform Rect;
            /// <summary>控件容器。</summary>
            internal Transform Body;
            /// <summary>标题文本。</summary>
            internal Text Title;
            /// <summary>关闭回调。</summary>
            internal Action OnClosed;
            /// <summary>已创建的控件。</summary>
            internal readonly List<GameObject> Widgets = new List<GameObject>();

            /// <summary>显示或隐藏面板。</summary>
            internal void SetVisible(bool on)
            {
                if (Root != null && Root.activeSelf != on) Root.SetActive(on);
            }

            /// <summary>面板是否可见。</summary>
            internal bool Visible { get { return Root != null && Root.activeSelf; } }
        }

        /// <summary>创建一个原版「建造工具」同款面板。pos/size 用 1920x1080 设计坐标（左上原点）。</summary>
        internal static Panel CreatePanel(string title, float x, float y, float w, float h, Action onClosed)
        {
            if (!Ready && !TryInit()) return null;
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(_panelProto);
                go.name = "NaSUi_" + title;
                go.transform.SetParent(Canvas, false);
                go.SetActive(true);
                DestroyAutoTranslation(go);

                // 只保留标题 / Logo / 关闭按钮，其余内容全删（各工具自己填）
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                {
                    Transform c = go.transform.GetChild(i);
                    string n = c.name;
                    if (n == "Text_Title" || n == "Image_Logo" || n == "Button_Close") continue;
                    UnityEngine.Object.Destroy(c.gameObject);
                }

                Panel p = new Panel();
                p.Root = go;
                p.Rect = go.GetComponent<RectTransform>();
                p.Body = go.transform;
                p.OnClosed = onClosed;
                p.Title = SetTitle(go.transform, title);

                Place(p.Rect, x, y, w, h);

                Transform close = FindDeep(go.transform, "Button_Close");
                if (close != null)
                {
                    Button b = close.GetComponent<Button>();
                    if (b != null)
                    {
                        b.onClick.RemoveAllListeners();
                        b.onClick.AddListener(delegate { Close(p); });
                    }
                }
                return p;
            }
            catch (Exception ex)
            {
                Warn("创建面板失败: " + ex.Message);
                return null;
            }
        }

        /// <summary>销毁面板并触发关闭回调。</summary>
        internal static void Close(Panel p)
        {
            if (p == null) return;
            if (p.Root != null) UnityEngine.Object.Destroy(p.Root);
            p.Root = null;
            if (p.OnClosed != null) p.OnClosed();
        }

        // ------------------------------------------------------------------ 控件

        /// <summary>用原版文本模板创建标签。</summary>
        internal static Text Label(Panel p, float x, float y, float w, float h, string text, int size = 13, TextAnchor anchor = TextAnchor.MiddleLeft, Color? color = null)
        {
            if (p == null || _textProto == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(_textProto);
            go.name = "L_" + Short(text);
            go.transform.SetParent(p.Body, false);
            go.SetActive(true);
            DestroyAutoTranslation(go);
            Text t = go.GetComponent<Text>();
            if (t != null)
            {
                t.text = text;
                t.fontSize = size;
                t.alignment = anchor;
                t.raycastTarget = false;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                if (color.HasValue) t.color = color.Value;
            }
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            p.Widgets.Add(go);
            return t;
        }

        /// <summary>用原版按钮模板创建按钮。</summary>
        internal static Button Button(Panel p, float x, float y, float w, float h, string label, Action onClick)
        {
            if (p == null || _buttonProto == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(_buttonProto);
            go.name = "B_" + Short(label);
            go.transform.SetParent(p.Body, false);
            go.SetActive(true);
            DestroyAutoTranslation(go);
            Text t = go.GetComponentInChildren<Text>(true);
            if (t != null)
            {
                t.text = label;
                t.fontSize = 13;
                t.alignment = TextAnchor.MiddleCenter;
            }
            Button b = go.GetComponent<Button>();
            if (b != null)
            {
                b.onClick.RemoveAllListeners();
                if (onClick != null) b.onClick.AddListener(delegate { try { onClick(); } catch (Exception ex) { Warn("按钮回调异常: " + ex.Message); } });
            }
            SetTip(go, label);
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            p.Widgets.Add(go);
            return b;
        }

        /// <summary>用原版开关模板创建开关。</summary>
        internal static Toggle Toggle(Panel p, float x, float y, float w, float h, string label, bool value, Action<bool> onChange)
        {
            if (p == null || _toggleProto == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(_toggleProto);
            go.name = "T_" + Short(label);
            go.transform.SetParent(p.Body, false);
            go.SetActive(true);
            DestroyAutoTranslation(go);
            Text t = go.GetComponentInChildren<Text>(true);
            if (t != null) { t.text = label; t.fontSize = 12; }
            Toggle tg = go.GetComponentInChildren<Toggle>(true);
            if (tg != null)
            {
                tg.onValueChanged.RemoveAllListeners();
                tg.SetIsOnWithoutNotify(value);
                if (onChange != null) tg.onValueChanged.AddListener(delegate (bool on) { try { onChange(on); } catch (Exception ex) { Warn("开关回调异常: " + ex.Message); } });
            }
            SetTip(go, label);
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            p.Widgets.Add(go);
            return tg;
        }

        /// <summary>用原版输入框模板创建输入框。</summary>
        internal static InputField Input(Panel p, float x, float y, float w, float h, string value, Action<string> onChange)
        {
            if (p == null || _inputProto == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(_inputProto);
            go.name = "I_" + value;
            go.transform.SetParent(p.Body, false);
            go.SetActive(true);
            DestroyAutoTranslation(go);
            InputField f = go.GetComponentInChildren<InputField>(true);
            if (f != null)
            {
                f.onValueChanged.RemoveAllListeners();
                f.SetTextWithoutNotify(value ?? "");
                if (onChange != null) f.onValueChanged.AddListener(delegate (string v) { try { onChange(v); } catch (Exception ex) { Warn("输入回调异常: " + ex.Message); } });
            }
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            p.Widgets.Add(go);
            return f;
        }

        /// <summary>把控件按「面板左上角为原点、y 向下」摆放。</summary>
        internal static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        // ------------------------------------------------------------------ 工具

        /// <summary>按名称递归查找子物体。</summary>
        internal static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        private static bool TryInit()
        {
            Init();
            return Ready;
        }

        private static Text SetTitle(Transform root, string title)
        {
            Transform t = FindDeep(root, "Text_Title");
            Text txt = t != null ? t.GetComponent<Text>() : null;
            if (txt != null) txt.text = title;
            return txt;
        }

        private static void DestroyAutoTranslation(GameObject go)
        {
            MonoBehaviour[] comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] == null) continue;
                string n = comps[i].GetType().Name;
                if (n == "UguiAutoTranslation" || n == "TranslationInfo")
                {
                    comps[i].enabled = false;
                    UnityEngine.Object.Destroy(comps[i]);
                }
            }
        }

        private static void SetTip(GameObject go, string text)
        {
            try
            {
                UI_ZigButton zig = go.GetComponent<UI_ZigButton>();
                if (zig == null) zig = go.GetComponentInChildren<UI_ZigButton>(true);
                if (zig != null) { zig.tip = text; zig.needTranslation = false; }
            }
            catch (Exception) { }
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "x";
            s = s.Replace("\n", " ");
            return s.Length > 12 ? s.Substring(0, 12) : s;
        }

        private static void Info(string msg)
        {
            if (LogHook != null) { LogHook(msg); return; }
            Debug.Log(LogTag + msg);
        }

        private static void Warn(string msg)
        {
            if (LogHook != null) { LogHook(msg); return; }
            Debug.LogWarning(LogTag + msg);
        }
    }
}
