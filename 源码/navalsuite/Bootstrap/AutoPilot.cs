using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// 后台自动测试通道（m20878）。
    ///
    /// 为什么不发 Windows 键鼠事件：那会把焦点抢过来、影响你在前台玩别的游戏。
    /// 这里全部在游戏进程内完成：
    ///   · 鼠标 → 直接给 EventSystem 灌 PointerEventData（按下/抬起/点击/拖拽/悬停），
    ///     走的是游戏自己的 uGUI 命中逻辑，不需要窗口在前台；
    ///   · 键盘 → 交给插件自己的热键总线（F5/F6/F7/F8/F9/F10/F11/F12、干扰弹 B 等），
    ///     需要“游戏原生按键”的动作（开火、WASD）仍要真人操作，命令里会给出提示。
    ///
    /// 用法：外部脚本往
    ///   &lt;游戏根&gt;\BepInEx\config\NavalSuite\ui_auto.txt
    /// 写多行命令，游戏每 0.5 秒检查一次文件改动，按顺序执行；
    /// 执行结果写到同目录 ui_auto_out.txt，全部跑完再写 ui_auto_done.txt。
    ///
    /// 命令：
    ///   click &lt;按钮名&gt;           按名字点 uGUI 按钮（名字可只写一部分）
    ///   clickpos &lt;x&gt; &lt;y&gt;         按窗口坐标点击（左上角原点）
    ///   hover &lt;x&gt; &lt;y&gt;            悬停到窗口坐标
    ///   drag &lt;x1&gt; &lt;y1&gt; &lt;x2&gt; &lt;y2&gt; [步数]
    ///   key &lt;KeyCode&gt;            注入插件热键（F5、F6、F12、B …）
    ///   wait &lt;秒&gt;                 等一会
    ///   dump                      导出 ui_tree.txt + ui_positions.txt
    ///   shot &lt;名字&gt;               截图到 ...\NavalSuite\shots\&lt;名字&gt;.png
    ///   log &lt;文字&gt;                往日志写一行
    /// </summary>
    internal static class AutoPilot
    {
        private const string LogTag = "[自动测试] ";

        /// <summary>自动测试配置目录。</summary>
        internal static string ConfigDir
        {
            get
            {
                try
                {
                    string root = Directory.GetParent(Application.dataPath).FullName;
                    return Path.Combine(root, Path.Combine("BepInEx", Path.Combine("config", "NavalSuite")));
                }
                catch { return null; }
            }
        }

        /// <summary>自动测试命令文件路径。</summary>
        internal static string CommandFile { get { string d = ConfigDir; return d == null ? null : Path.Combine(d, "ui_auto.txt"); } }
        /// <summary>自动测试输出文件路径。</summary>
        internal static string OutputFile { get { string d = ConfigDir; return d == null ? null : Path.Combine(d, "ui_auto_out.txt"); } }
        /// <summary>自动测试完成标记文件路径。</summary>
        internal static string DoneFile { get { string d = ConfigDir; return d == null ? null : Path.Combine(d, "ui_auto_done.txt"); } }

        private static DateTime _lastWrite = DateTime.MinValue;
        private static float _nextPoll;
        private static readonly List<Step> _queue = new List<Step>();
        private static readonly StringBuilder _out = new StringBuilder();
        private static float _waitUntil;
        private static int _ok;
        private static int _fail;
        private static bool _busy;
        private static string _lastCommand = "";
        private static bool _warned;

        private sealed class Step
        {
            /// <summary>原始命令行。</summary>
            internal string Raw;
            /// <summary>命令动词。</summary>
            internal string Verb;
            /// <summary>命令参数。</summary>
            internal string[] Args;
            /// <summary>执行前的延迟（秒）。</summary>
            internal float Delay;
        }

        /// <summary>轮询命令文件并执行步骤。</summary>
        internal static void Tick()
        {
            try
            {
                if (Time.unscaledTime < _nextPoll) return;
                _nextPoll = Time.unscaledTime + 0.5f;
                Poll();
                if (_busy) Pump();
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Log("自动测试通道异常: " + ex.Message);
                }
            }
        }

        // ------------------------------------------------------------ 文件轮询

        private static void Poll()
        {
            string file = CommandFile;
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;

            DateTime wt;
            try { wt = File.GetLastWriteTimeUtc(file); }
            catch { return; }
            if (wt == _lastWrite) return;
            _lastWrite = wt;

            string[] lines;
            try { lines = File.ReadAllLines(file, Encoding.UTF8); }
            catch (Exception ex) { Log("读命令文件失败: " + ex.Message); return; }

            _queue.Clear();
            _out.Length = 0;
            _ok = 0;
            _fail = 0;
            _warned = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//")) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                Step s = new Step();
                s.Raw = line;
                s.Verb = parts[0].ToLowerInvariant();
                s.Args = new string[Mathf.Max(0, parts.Length - 1)];
                Array.Copy(parts, 1, s.Args, 0, s.Args.Length);
                _queue.Add(s);
            }

            if (_queue.Count == 0) return;
            try { if (File.Exists(DoneFile)) File.Delete(DoneFile); } catch { }
            _busy = true;
            _waitUntil = 0f;
            _out.AppendLine("# " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 收到 " + _queue.Count + " 条命令");
            Log("收到 " + _queue.Count + " 条自动测试命令");
        }

        private static void Pump()
        {
            if (Time.unscaledTime < _waitUntil) return;
            if (_queue.Count == 0)
            {
                Finish();
                return;
            }

            Step s = _queue[0];
            _queue.RemoveAt(0);
            _lastCommand = s.Raw;
            try
            {
                Run(s);
                _ok++;
                _out.AppendLine("ok   " + s.Raw);
            }
            catch (Exception ex)
            {
                _fail++;
                _out.AppendLine("fail " + s.Raw + "    " + ex.Message);
                Log("命令失败 " + s.Raw + " → " + ex.Message);
            }

            if (s.Delay > 0f) _waitUntil = Time.unscaledTime + s.Delay;
            Flush();
        }

        private static void Finish()
        {
            _busy = false;
            _out.AppendLine("done ok=" + _ok + " fail=" + _fail + " at " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Flush();
            Write(DoneFile, "ok=" + _ok + "\nfail=" + _fail + "\ncommand=" + _lastCommand + "\n");
            Log("自动测试命令执行完毕：成功 " + _ok + " / 失败 " + _fail);
        }

        private static void Flush()
        {
            string file = OutputFile;
            if (!string.IsNullOrEmpty(file))
            {
                try { File.WriteAllText(file, _out.ToString(), new UTF8Encoding(false)); } catch { }
            }
        }

        private static void Write(string file, string text)
        {
            if (string.IsNullOrEmpty(file)) return;
            try { File.WriteAllText(file, text, new UTF8Encoding(false)); } catch { }
        }

        // ------------------------------------------------------------ 命令分发

        private static void Run(Step s)
        {
            switch (s.Verb)
            {
                case "click": ClickByName(s.Raw.Substring(5).Trim()); s.Delay = 0.25f; break;
                case "clickpos": ClickAt(ArgF(s, 0), ArgF(s, 1)); s.Delay = 0.25f; break;
                case "hover": Hover(ArgF(s, 0), ArgF(s, 1)); s.Delay = 0.15f; break;
                case "drag": Drag(ArgF(s, 0), ArgF(s, 1), ArgF(s, 2), ArgF(s, 3), s.Args.Length > 4 ? (int)ArgF(s, 4) : 8); s.Delay = 0.4f; break;
                case "key": InjectKey(s.Args.Length > 0 ? s.Args[0] : ""); s.Delay = 0.15f; break;
                case "wait": s.Delay = Mathf.Max(0f, ArgF(s, 0)); break;
                case "dump": UiProbe.ForceDump(); s.Delay = 0.5f; break;
                case "shot": Shot(s.Args.Length > 0 ? s.Args[0] : "shot"); s.Delay = 1.2f; break;
                case "log": Log(s.Raw.Length > 4 ? s.Raw.Substring(4).Trim() : "(空)"); break;
                case "hour": SetHour(ArgF(s, 0)); s.Delay = 0.4f; break;
                default:
                    throw new Exception("不认识的命令: " + s.Verb);
            }
        }

        private static float ArgF(Step s, int i)
        {
            if (s.Args.Length <= i) throw new Exception("缺少第 " + (i + 1) + " 个参数");
            float v;
            if (!float.TryParse(s.Args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                throw new Exception("参数不是数字: " + s.Args[i]);
            return v;
        }

        // ------------------------------------------------------------ 鼠标注入（uGUI 事件）

        private static PointerEventData BuildPointer(Vector2 screenPos)
        {
            EventSystem es = EventSystem.current;
            if (es == null) throw new Exception("没有 EventSystem（还在加载？）");
            PointerEventData ped = new PointerEventData(es);
            ped.position = screenPos;
            ped.button = PointerEventData.InputButton.Left;
            ped.clickCount = 1;
            return ped;
        }

        private static Vector2 ToScreen(float winX, float winY)
        {
            return new Vector2(winX, Screen.height - winY);
        }

        private static GameObject Raycast(PointerEventData ped)
        {
            List<RaycastResult> hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(ped, hits);
            if (hits.Count == 0) return null;
            ped.pointerCurrentRaycast = hits[0];
            ped.pointerPressRaycast = hits[0];
            return hits[0].gameObject;
        }

        private static void ClickAt(float winX, float winY)
        {
            PointerEventData ped = BuildPointer(ToScreen(winX, winY));
            GameObject go = Raycast(ped);
            if (go == null) throw new Exception("(" + winX + "," + winY + ") 这里没有 UI");
            Press(go, ped);
            Release(go, ped);
            Click(go, ped);
            Log("点击 (" + winX + "," + winY + ") → " + go.name);
        }

        private static void Hover(float winX, float winY)
        {
            PointerEventData ped = BuildPointer(ToScreen(winX, winY));
            GameObject go = Raycast(ped);
            if (go == null) throw new Exception("(" + winX + "," + winY + ") 这里没有 UI");
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerMoveHandler);
            Log("悬停 (" + winX + "," + winY + ") → " + go.name);
        }

        private static void Drag(float x1, float y1, float x2, float y2, int steps)
        {
            PointerEventData ped = BuildPointer(ToScreen(x1, y1));
            GameObject go = Raycast(ped);
            if (go == null) throw new Exception("拖拽起点没有 UI");
            Press(go, ped);
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                Vector2 p = Vector2.Lerp(ToScreen(x1, y1), ToScreen(x2, y2), t);
                ped.position = p;
                ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.dragHandler);
            }
            ped.position = ToScreen(x2, y2);
            Release(go, ped);
            Log("拖拽 (" + x1 + "," + y1 + ") → (" + x2 + "," + y2 + ")");
        }

        private static void Press(GameObject go, PointerEventData ped)
        {
            ped.pointerPress = go;
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.beginDragHandler);
        }

        private static void Release(GameObject go, PointerEventData ped)
        {
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.endDragHandler);
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerUpHandler);
            ped.pointerPress = null;
        }

        private static void Click(GameObject go, PointerEventData ped)
        {
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerClickHandler);
        }

        /// <summary>按名字点按钮：先精确匹配，再忽略大小写，再“包含”。</summary>
        private static void ClickByName(string name)
        {
            if (string.IsNullOrEmpty(name)) throw new Exception("没写按钮名");

            Button[] buttons = Resources.FindObjectsOfTypeAll<Button>();
            GameObject best = null;
            for (int pass = 0; pass < 3 && best == null; pass++)
            {
                for (int i = 0; i < buttons.Length; i++)
                {
                    Button b = buttons[i];
                    if (b == null || b.gameObject == null) continue;
                    if (!b.gameObject.activeInHierarchy) continue;
                    string n = b.gameObject.name;
                    bool hit;
                    if (pass == 0) hit = n == name;
                    else if (pass == 1) hit = string.Equals(n, name, StringComparison.OrdinalIgnoreCase);
                    else hit = n.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                    best = b.gameObject;
                    break;
                }
            }

            if (best == null) throw new Exception("找不到按钮: " + name);

            PointerEventData ped = BuildPointer(Vector2.zero);
            ped.pointerPress = best;
            Click(best, ped);
            Log("点击按钮 " + best.name);
        }

        // ------------------------------------------------------------ 键盘注入（插件热键总线）

        private static void InjectKey(string keyName)
        {
            KeyCode key;
            if (!Enum.TryParse<KeyCode>(keyName, true, out key) || key == KeyCode.None)
                throw new Exception("不认识的按键: " + keyName);

            if (!SuitePlugin.InjectHotkey(key))
                throw new Exception("插件没有接这个键（游戏原生按键需要真人操作）: " + keyName);

            Log("注入热键 " + key);
        }

        // ------------------------------------------------------------ 其它

        /// <summary>调试用：直接把天空的时间拨到指定小时（0~24），方便看夜景/黄昏。</summary>
        private static void SetHour(float hour)
        {
            TOD_Sky sky = TOD_Sky.Instance;
            if (sky == null) throw new Exception("当前场景没有 TOD_Sky");
            hour = Mathf.Clamp(hour, 0f, 23.99f);
            sky.Cycle.Hour = hour;
            Log("时间已设为 " + hour.ToString("0.0") + " 点");
        }

        private static void Shot(string name)
        {
            string dir = Path.Combine(ConfigDir, "shots");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Log("截图 → " + file);
        }

        private static void Log(string msg)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
            }
            catch { }
        }
    }
}
