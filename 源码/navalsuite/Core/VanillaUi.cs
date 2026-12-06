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

        /// <summary>原版 UI 原型是否已成功抓取。</summary>
        internal static bool Ready { get; private set; }
        /// <summary>外部日志回调，可为空。</summary>
        internal static Action<string> LogHook;
        /// <summary>原版工具栏所在画布。</summary>
        internal static Transform Canvas { get; private set; }

        private static GameObject _textProto;
        private static GameObject _buttonProto;
        private static GameObject _toggleProto;
        private static GameObject _inputProto;
        private static GameObject _panelProto;
        private static Transform _closeProto;
        private static bool _warned;

        // ------------------------------------------------------------------ 初始化

        /// <summary>抓取原版 UI 原型并初始化面板环境。</summary>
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
                {
                    Info("原版 UI 组件库就绪：面板=" + _panelProto.name + " 按钮=" + _buttonProto.name +
                         " 文本=" + _textProto.name + " 开关=" + (_toggleProto != null ? _toggleProto.name : "无") +
                         " 输入框=" + (_inputProto != null ? _inputProto.name : "无"));
                    Measure("面板", _panelProto);
                    Measure("标题", FindDeep(_panelProto.transform, "Text_Title") != null ? FindDeep(_panelProto.transform, "Text_Title").gameObject : null);
                    Measure("关闭", _closeProto != null ? _closeProto.gameObject : null);
                    Measure("文本", _textProto);
                    Measure("按钮", _buttonProto);
                    Measure("开关", _toggleProto);
                    if (_inputProto != null) Measure("输入框", _inputProto);
                }
            }
            catch (Exception ex)
            {
                Warn("初始化失败: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 面板

        /// <summary>基于原版控件拼出的浮动面板。</summary>
        internal sealed class Panel
        {
            /// <summary>面板根物体。</summary>
            internal GameObject Root;
            /// <summary>面板的 RectTransform。</summary>
            internal RectTransform Rect;
            /// <summary>控件挂载节点。</summary>
            internal Transform Body;
            /// <summary>面板标题文本。</summary>
            internal Text Title;
            /// <summary>面板关闭回调。</summary>
            internal Action OnClosed;
            /// <summary>面板内创建的所有控件。</summary>
            internal readonly List<GameObject> Widgets = new List<GameObject>();

            /// <summary>显示或隐藏面板。</summary>
            internal void SetVisible(bool on)
            {
                if (Root != null && Root.activeSelf != on) Root.SetActive(on);
            }

            /// <summary>面板当前是否可见。</summary>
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
                    NativeClick.ClearPersistent(b);
                    NativeClick.Attach(close.gameObject, delegate { Close(p); });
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

        /// <summary>创建原版风格文本标签。</summary>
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
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                if (color.HasValue) t.color = color.Value;
            }
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            p.Widgets.Add(go);
            return t;
        }

        /// <summary>创建原版风格按钮并绑定点击回调。</summary>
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
                t.fontSize = 14;
                t.alignment = TextAnchor.MiddleCenter;
            }
            Button b = go.GetComponent<Button>();
            if (b != null)
            {
                // m21622：清掉克隆预制体自带的持久监听，改用 EventSystem 原生派发
                NativeClick.ClearPersistent(b);
                NativeClick.Attach(go, onClick);
            }
            SetTip(go, label);
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            StretchButton(go);
            p.Widgets.Add(go);
            return b;
        }

        /// <summary>创建原版风格开关并绑定变更回调。</summary>
        internal static Toggle Toggle(Panel p, float x, float y, float w, float h, string label, bool value, Action<bool> onChange)
        {
            if (p == null || _toggleProto == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(_toggleProto);
            go.name = "T_" + Short(label);
            go.transform.SetParent(p.Body, false);
            go.SetActive(true);
            DestroyAutoTranslation(go);
            Text t = go.GetComponentInChildren<Text>(true);
            if (t != null) { t.text = label; t.fontSize = 14; }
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

        /// <summary>创建原版风格输入框并绑定变更回调。</summary>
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

        /// <summary>按钮/输入框模板上的装饰图标（只有 Image 没有 Text 的子物体）隐藏掉，避免图标挤在文案旁边。</summary>
        private static void StripIconChildren(GameObject go)
        {
            if (go == null) return;
            if (go.GetComponent<Image>() == null) return; // 底板在子物体上，别动
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                Transform c = go.transform.GetChild(i);
                if (c.GetComponentInChildren<Text>(true) != null) continue;
                if (c.GetComponentInChildren<Image>(true) == null) continue;
                RectTransform rt = c as RectTransform;
                if (rt != null && rt.rect.width > 40f && rt.rect.height > 24f) continue; // 可能是按钮/输入框自己的底板，留着
                c.gameObject.SetActive(false);
            }
        }

        /// <summary>按钮模板的底板/文字是子物体：把它们拉满整个按钮，避免缩放后只剩一排字。</summary>
        private static void StretchButton(GameObject go)
        {
            if (go == null) return;
            bool rootText = go.GetComponent<Text>() != null;
            for (int i = 0; i < go.transform.childCount; i++)
            {
                Transform c = go.transform.GetChild(i);
                RectTransform rt = c as RectTransform;
                if (rt == null) continue;
                bool hasText = c.GetComponentInChildren<Text>(true) != null;
                bool hasImage = c.GetComponent<Image>() != null;
                if (hasText)
                {
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.offsetMin = new Vector2(10f, 2f);
                    rt.offsetMax = new Vector2(-10f, -2f);
                }
                else if (hasImage)
                {
                    if (rootText) { c.gameObject.SetActive(false); continue; }
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                    rt.SetAsFirstSibling();
                }
            }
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

        /// <summary>按名称递归查找子节点。</summary>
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

        /// <summary>测试用：把原版模板的尺寸与字号打进日志，方便按原版比例设计面板。</summary>
        private static void Measure(string tag, GameObject go)
        {
            if (go == null) return;
            RectTransform rt = go.GetComponent<RectTransform>();
            Text t = go.GetComponent<Text>();
            if (t == null) t = go.GetComponentInChildren<Text>(true);
            string size = rt != null ? (Mathf.RoundToInt(rt.rect.width) + "x" + Mathf.RoundToInt(rt.rect.height)) : "?";
            string font = t != null ? ("字号" + t.fontSize + " 行距" + t.lineSpacing + " 对齐" + t.alignment) : "无文本";
            string kids = "";
            for (int i = 0; i < go.transform.childCount && i < 4; i++)
            {
                RectTransform kr = go.transform.GetChild(i) as RectTransform;
                if (kr != null) kids += " " + kr.name + "=" + Mathf.RoundToInt(kr.rect.width) + "x" + Mathf.RoundToInt(kr.rect.height);
            }
            Info("模板 " + tag + "「" + go.name + "」 " + size + "  " + font + kids);
        }

        private static void Info(string msg)        {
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
