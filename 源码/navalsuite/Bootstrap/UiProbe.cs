using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// UI 探针（测试用）：Ctrl+F12 开关。
    /// 打开时：① 把所有 Button 的窗口坐标写进游戏根目录的 ui_positions.txt；
    /// ② 屏幕上跟随鼠标显示当前指到的 UI 元素（名字、路径、类型、窗口坐标），
    /// ③ 鼠标指到的元素变化时往日志打一行（方便自动点击脚本按名字查坐标）。
    /// 坐标为「窗口坐标」（左上原点），可直接给 automation 用鼠标点，不用再自己换算。
    /// </summary>
    internal static class UiProbe
    {
        private const string LogTag = "[UI探针] ";

        /// <summary>探针是否开启。</summary>
        internal static bool On { get; private set; }

        private static string _lastKey = "";
        private static float _lastLogTime;
        private static string _info = "";
        private static int _mouseX;
        private static int _mouseY;
        private static GUIStyle _style;
        private static Texture2D _bg;

        /// <summary>处理探针热键。</summary>
        internal static void Tick()
        {
            // 测试便捷键：Ctrl+F11 开关原版编队/机库面板
            if ((Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.F11)) || InjectedKeys.Tap(KeyCode.F11))
            {
                try { UI_SquadronPanel.Instance.ToggleSquadronPanel(); }
                catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogError(LogTag + "打开编队面板失败: " + ex); }
                return;
            }

            // 测试便捷键：Ctrl+F9 把当前场景的整个 UI 层级写进 ui_tree.txt（带文字与窗口坐标）
            if ((Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.F9)) || InjectedKeys.Tap(KeyCode.F9))
            {
                try { WriteTree(); }
                catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "写 UI 层级失败: " + ex.Message); }
                return;
            }

            bool injectedToggle = InjectedKeys.Tap(KeyCode.F10) || InjectedKeys.Tap(KeyCode.F12);
            if (!injectedToggle)
            {
                if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
                if (!Input.GetKeyDown(KeyCode.F10) && !Input.GetKeyDown(KeyCode.F12)) return;
            }

            On = !On;
            _lastKey = "";
            if (On)
            {
                try { WritePositions(); }
                catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "写按钮位置失败: " + ex.Message); }
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + "已开启：鼠标指到的元素会显示名字/路径/窗口坐标，全部 Button 已写入 ui_positions.txt；再按一次 Ctrl+F10（或 Ctrl+F12）关闭。");
            }
            else if (Suite.Log != null)
            {
                Suite.Log.LogInfo(LogTag + "已关闭。");
            }
        }

        /// <summary>自动测试用：直接导出 UI 层级 + 按钮位置（m20878）。</summary>
        internal static void ForceDump()
        {
            try { WriteTree(); }
            catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "写 UI 层级失败: " + ex.Message); }
            try { WritePositions(); }
            catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "写按钮位置失败: " + ex.Message); }
        }

        /// <summary>绘制探针覆盖层。</summary>
        internal static void DrawGui()
        {
            if (!On) return;
            try
            {
                if (_style == null)
                {
                    _style = new GUIStyle(GUI.skin.label);
                    _style.fontSize = 12;
                    _style.richText = false;
                    _style.wordWrap = false;
                }
                if (_bg == null) _bg = Texture2D.whiteTexture;

                _mouseX = Mathf.RoundToInt(Input.mousePosition.x);
                _mouseY = Screen.height - Mathf.RoundToInt(Input.mousePosition.y);
                Probe();

                float w = 460f, h = 86f;
                float x = Mathf.Min(_mouseX + 22f, Screen.width - w - 4f);
                float y = Mathf.Min(_mouseY + 22f, Screen.height - h - 4f);
                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.78f);
                GUI.DrawTexture(new Rect(x, y, w, h), _bg);
                GUI.color = old;
                GUI.Label(new Rect(x + 8f, y + 6f, w - 16f, h - 12f), _info, _style);
            }
            catch (Exception) { }
        }

        private static void Probe()
        {
            try
            {
                EventSystem es = EventSystem.current;
                if (es == null) { SetInfo("（没有 EventSystem）"); return; }
                PointerEventData ped = new PointerEventData(es);
                ped.position = new Vector2(_mouseX, Screen.height - _mouseY);
                List<RaycastResult> hits = new List<RaycastResult>();
                es.RaycastAll(ped, hits);
                if (hits.Count == 0)
                {
                    _lastKey = "";
                    SetInfo("窗口坐标 (" + _mouseX + ", " + _mouseY + ")\n鼠标下没有 UI 元素");
                    return;
                }
                GameObject go = hits[0].gameObject;
                if (go == null) return;

                RectTransform rt = go.GetComponentInParent<RectTransform>();
                string path = PathOf(go.transform);
                string rect = "";
                if (rt != null)
                {
                    Vector3[] c = new Vector3[4];
                    rt.GetWorldCorners(c);
                    Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, c[0]);
                    Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, c[2]);
                    int wx = Mathf.RoundToInt(bl.x);
                    int wy = Screen.height - Mathf.RoundToInt(bl.y);
                    rect = string.Format("窗口 x{0} y{1} w{2} h{3}  点这里({4}, {5})", wx, wy, Mathf.Abs(Mathf.RoundToInt(tr.x - bl.x)), Mathf.Abs(Mathf.RoundToInt(tr.y - bl.y)), wx + Mathf.Abs(Mathf.RoundToInt(tr.x - bl.x)) / 2, wy + Mathf.Abs(Mathf.RoundToInt(tr.y - bl.y)) / 2);
                }

                var types = new List<string>();
                Component[] cs = go.GetComponents<Component>();
                for (int i = 0; i < cs.Length; i++)
                {
                    if (cs[i] == null) continue;
                    string n = cs[i].GetType().Name;
                    if (n == "RectTransform" || n == "Transform") continue;
                    types.Add(n);
                }
                Text txt = go.GetComponentInParent<Text>();
                string label = txt != null && !string.IsNullOrEmpty(txt.text) ? "  文字「" + txt.text.Replace("\n", " ") + "」" : "";

                string key = path;
                if (key != _lastKey && Time.unscaledTime - _lastLogTime > 0.5f)
                {
                    _lastKey = key;
                    _lastLogTime = Time.unscaledTime;
                    if (Suite.Log != null) Suite.Log.LogInfo(LogTag + go.name + "  " + rect + "  [" + string.Join(",", types.ToArray()) + "]" + label + "  path=" + path);
                }

                SetInfo("鼠标 (" + _mouseX + ", " + _mouseY + ")\n" + go.name + label + "\n" + rect + "\n" + path);
            }
            catch (Exception ex)
            {
                SetInfo("探针异常: " + ex.Message);
            }
        }

        private static void SetInfo(string s)
        {
            _info = s;
        }

        private static string PathOf(Transform t)
        {
            if (t == null) return "";
            StringBuilder sb = new StringBuilder(t.name);
            Transform p = t.parent;
            int guard = 0;
            while (p != null && guard < 12)
            {
                sb.Insert(0, p.name + "/");
                p = p.parent;
                guard++;
            }
            return sb.ToString();
        }

        /// <summary>把当前场景所有 Canvas 根下面的 UI 层级（名字、组件、文字、窗口坐标）写进 ui_tree.txt。</summary>
        private static void WriteTree()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# UI 层级快照（窗口坐标，左上原点）  分辨率 " + Screen.width + "x" + Screen.height);
            UnityEngine.SceneManagement.Scene sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            GameObject[] roots = sc.GetRootGameObjects();
            int count = 0;
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null || root.GetComponent<Canvas>() == null) continue;
                sb.AppendLine("== " + root.name + "  canvas");
                DumpNode(root.transform, 1, sb, ref count);
            }
            string path = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "ui_tree.txt");
            System.IO.File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + "UI 层级已写入 " + path + "（" + count + " 个节点）");
        }

        private static void DumpNode(Transform t, int depth, StringBuilder sb, ref int count)
        {
            if (t == null || depth > 10) return;
            if (!t.gameObject.activeInHierarchy) return;
            RectTransform rt = t as RectTransform;
            string rect = "";
            if (rt != null)
            {
                Vector3[] corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                int w = Mathf.Abs(Mathf.RoundToInt(tr.x - bl.x));
                int h = Mathf.Abs(Mathf.RoundToInt(tr.y - bl.y));
                if (w > 0 && h > 0)
                {
                    int wx = Mathf.RoundToInt(bl.x);
                    int wy = Screen.height - Mathf.RoundToInt(bl.y + h);
                    rect = "  x" + wx + " y" + wy + " w" + w + " h" + h;
                }
            }
            var types = new List<string>();
            Component[] cs = t.GetComponents<Component>();
            for (int i = 0; i < cs.Length; i++)
            {
                if (cs[i] == null) continue;
                string n = cs[i].GetType().Name;
                if (n == "RectTransform" || n == "Transform") continue;
                types.Add(n);
            }
            Text txt = t.GetComponent<Text>();
            string label = txt != null && !string.IsNullOrEmpty(txt.text) ? "  文字「" + txt.text.Replace("\n", " ") + "」" : "";
            sb.Append(' ', depth * 2).Append(t.name).Append(rect);
            if (types.Count > 0) sb.Append("  [").Append(string.Join(",", types.ToArray())).Append(']');
            sb.Append(label).AppendLine();
            count++;
            for (int i = 0; i < t.childCount; i++) DumpNode(t.GetChild(i), depth + 1, sb, ref count);
        }

        private static void WritePositions()
        {            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# name\twinX\twinY\twinW\twinH\tscreenX\tscreenY");
            Button[] buttons = Resources.FindObjectsOfTypeAll<Button>();
            int n = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (b == null || b.gameObject == null) continue;
                if (!b.gameObject.activeInHierarchy) continue;
                RectTransform rt = b.transform as RectTransform;
                if (rt == null) continue;
                Vector3[] corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                float w = tr.x - bl.x;
                float h = tr.y - bl.y;
                if (w <= 0f || h <= 0f) continue;
                int winY = Screen.height - Mathf.RoundToInt(bl.y + h);
                sb.Append(b.gameObject.name).Append('\t')
                  .Append(Mathf.RoundToInt(bl.x)).Append('\t').Append(winY).Append('\t')
                  .Append(Mathf.RoundToInt(w)).Append('\t').Append(Mathf.RoundToInt(h)).Append('\t')
                  .Append(Mathf.RoundToInt(bl.x)).Append('\t').Append(Mathf.RoundToInt(bl.y)).AppendLine();
                n++;
            }
            string path = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "ui_positions.txt");
            System.IO.File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + "按钮位置已写入 " + path + "（" + n + " 个）");
        }
    }
}
