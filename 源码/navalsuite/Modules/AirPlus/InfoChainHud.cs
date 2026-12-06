using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 统一的信息链 HUD（m19680）。
    ///
    /// 背景：fa18 demo 自己画一个绿色「电子战 EW」面板，样式和本插件其它面板不一致；
    /// 而且没有火控雷达时它照样显示一排 0.0 km / No Radar，看着像坏了。
    /// 这里做两件事：
    ///   1) 用本插件统一的深色样式画一块「信息链」面板，把火控雷达状态、三波段、
    ///      数据链、舰队增益、干扰弹一次说清楚（没火控雷达时直接写明原因）；
    ///   2) 找到 fa18 自带的 EW 面板对象并隐藏它（它是 uGUI Canvas，不是 OnGUI）。
    /// </summary>
    internal static class InfoChainHud
    {
        private const string LogTag = "[信息链] ";
        private const float PanelWidth = 300f;
        private const float PanelHeight = 300f;
        private const float Margin = 18f;

        private static bool _styleReady;
        private static GUIStyle _title;
        private static GUIStyle _text;
        private static GUIStyle _warn;
        private static GUIStyle _shadow;
        private static GUIStyle _shadowTitle;
        private static GUIStyle _shadowWarn;
        private static Texture2D _bgTex;
        private static float _nextTry;
        private static bool _hiddenEw;
        private static bool _loggedCanvases;
        private static bool _loggedMissingRadar;
        private static bool _warned;
        private static string _lastNote = "";
        // fa18 的静态属性偶尔在一两帧里读到 0，缓存上一次有效值避免面板闪成 0.0
        private static float _lastGain;
        private static bool _bandFromTable;
        private static float _nextBandScan;
        private static float _cMeter, _cS, _cX;
        private static readonly Dictionary<Ship_Manager, float> _hullSeenAt = new Dictionary<Ship_Manager, float>();
        private static readonly Dictionary<Ship_Manager, string> _hullCache = new Dictionary<Ship_Manager, string>();
        private static bool _lastOnline;
        private static int _lastContacts;
        // m24256 修正：fa18 的干扰弹容量在火控还没初始化时读到 0，面板会闪成 "6/0"。
        // 记住上一次有效的容量/余量，只在读到更大值时更新。
        private static int _lastChaffCap;
        private static int _lastChaffLeft;

        // m24585 性能：HUD 文字从 IMGUI 换成 uGUI Text（系统字体 + 动态字形图集），
        // 只在文字变化时改 text，Text 内部会提前返回，不动画布。
        private static GameObject _uguiRoot;
        private static UnityEngine.UI.Text _uguiTitle;
        private static UnityEngine.UI.Text _uguiBody;
        private static string _uguiTitleText;
        private static string _uguiBodyText;
        private static float _nextUguiPush;
        private static bool _uguiFailed;

        /// <summary>定时刷新信息链 HUD 数据。</summary>
        internal static void Tick()
        {
            try
            {
                CommLinks.Tick();

                if (Time.unscaledTime < _nextTry) return;
                _nextTry = Time.unscaledTime + 2f;

                if (!_loggedCanvases && InBattle())
                {
                    _loggedCanvases = true;
                    Log("战场 Canvas：" + DescribeCanvases());
                    Log("战场 OnGUI 组件：" + DescribeGuiTypes());
                }
                // m21288：fa18 的绿色 EW 面板其实是 IMGUI（PartMissileLockSystem.OnGUI），
                // 已由 Fa18EwHudPatch 接管；这里不再按 uGUI 文字去找，避免每 2 秒刷一条「还没找到」。
            }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- 画布/组件诊断

        private static string PathOf(Transform t)
        {
            string path = t.name;
            int guard = 0;
            while (t.parent != null && guard++ < 5)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }

        private static string DescribeGuiTypes()
        {
            try
            {
                MonoBehaviour[] all = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
                HashSet<string> names = new HashSet<string>();
                for (int i = 0; i < all.Length; i++)
                {
                    MonoBehaviour mb = all[i];
                    if (mb == null) continue;
                    Type ty = mb.GetType();
                    System.Reflection.MethodInfo m = ty.GetMethod("OnGUI",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (m == null) continue;
                    string entry = ty.FullName + " (声明于 " + (m.DeclaringType != null ? m.DeclaringType.Name : "?") + ")";
                    if (names.Add(entry) && names.Count >= 30) break;
                }
                if (names.Count == 0) return "（没有 OnGUI 组件）";
                StringBuilder sb = new StringBuilder();
                foreach (string n in names) sb.Append(n).Append(" | ");
                return sb.ToString();
            }
            catch (Exception ex) { return "扫描失败: " + ex.Message; }
        }

        private static string DescribeCanvases()
        {
            try
            {
                Canvas[] all = Resources.FindObjectsOfTypeAll<Canvas>();
                HashSet<string> names = new HashSet<string>();
                for (int i = 0; i < all.Length && names.Count < 40; i++)
                {
                    Canvas c = all[i];
                    if (c == null) continue;
                    names.Add(PathOf(c.transform) + " [active=" + c.gameObject.activeInHierarchy + "]");
                }
                if (names.Count == 0) return "（没有 Canvas）";
                StringBuilder sb = new StringBuilder();
                foreach (string n in names) sb.Append(n).Append(" | ");
                return sb.ToString();
            }
            catch (Exception ex) { return "扫描失败: " + ex.Message; }
        }

        // ---------------------------------------------------------------- HUD 绘制

        /// <summary>绘制信息链 HUD。</summary>
        internal static void DrawGui()
        {
            try
            {
                if (!InBattle()) { HideUgui(); return; }
                // m24256：就算没装 fa18，雷达三波段 / 火控雷达 / 通信通道也该显示；
                // fa18 专属的行（数据链、接触、干扰弹）在没有 fa18 时省略。
                bool fa18 = Fa18Adapter.Available;

                // m24256/m24585：无面板底色、只有文字；位置在**左侧中部**，
                // 正好压在「武器系统 / 推进系统 / 侦测系统」三行状态的上方。
                float x = Margin;
                float y = Screen.height - 676f;

                float gain = fa18 ? Fa18Adapter.PlayerGain : 0f;
                if (gain > 0f) _lastGain = gain; else gain = _lastGain;
                float bMeter, bS, bX;
                // m24256：优先用玩家舰雷达在 radars.txt 里配的三波段距离（× 雷达增益）；
                // 没配过就退回 fa18 的三波段基准值。
                float rm, rs, rx;
                // 玩家舰零件可能上千个，扫一遍不便宜：2 秒缓存一次。
                if (Time.unscaledTime >= _nextBandScan)
                {
                    _nextBandScan = Time.unscaledTime + 2f;
                    if (!NavalSuite.Modules.Radar.RadarModule.PlayerBandRanges(out _cMeter, out _cS, out _cX))
                    {
                        _cMeter = _cS = _cX = 0f;
                    }
                }
                rm = _cMeter; rs = _cS; rx = _cX;
                if (rm > 0f || rs > 0f || rx > 0f)
                {
                    // 雷达表里配的是实际探测距离，不再乘增益（增益只用于 fa18 兜底值）。
                    bMeter = rm;
                    bS = rs;
                    bX = rx;
                    if (!_bandFromTable)
                    {
                        _bandFromTable = true;
                        Log("三波段距离来自 radars.txt 配置（米波 " + (rm / 1000f).ToString("0.0") +
                            " / S " + (rs / 1000f).ToString("0.0") +
                            " / X " + (rx / 1000f).ToString("0.0") + " km）。");
                    }
                }
                else
                {
                    if (fa18)
                    {
                        Fa18Adapter.BandRanges(gain, out bMeter, out bS, out bX);
                    }
                    else
                    {
                        // 没装 fa18：按本队对海探测距离估三波段（16 / 1.0 / 0.55）
                        float surf = NavalSuite.Modules.Radar.Vision.BestSurfaceRange();
                        bMeter = surf * 1.6f;
                        bS = surf;
                        bX = surf * 0.55f;
                    }
                    if (!_bandFromTable)
                    {
                        _bandFromTable = true;
                        Log("玩家舰的雷达还没在 radars.txt 里配 rangeMeter/rangeS/rangeX，三波段先用估算值（米波=对海×1.6 / S=对海 / X=对海×0.55）。");
                    }
                }
                bool ready = NavalSuite.FireControlRadar.PlayerReady;
                int fcr = NavalSuite.FireControlRadar.PlayerCount;

                // 无面板底色，只画文字；所有行拼成一整段，一次 GUI.Label 画完（省 IMGUI 布局开销）。
                _lines.Clear();
                string b = "米波 " + KmText(bMeter, ready) + " · 船体长宽高";
                b += "\nS 波段 " + KmText(bS, ready) + " · 舰船 UI，不可锁定";
                b += "\nX 波段·可见光 " + KmText(bX, ready) + " · 锁定 + 剪影";

                if (ready)
                {
                    _loggedMissingRadar = false;
                    b += "\n火控雷达：已就绪（" + fcr + " 座）";
                }
                else
                {
                    if (!_loggedMissingRadar)
                    {
                        _loggedMissingRadar = true;
                        Note("玩家舰没有火控雷达：信息链只显示「缺少火控雷达」，不再显示假的 0.0 km。");
                    }
                    b += "\n火控雷达：未安装（装一座名字带「火控 / Fire Control / FCR」的雷达后自动上线）";
                }

                bool online = fa18 && Fa18Adapter.FleetOnline;
                int contacts = fa18 ? Fa18Adapter.ContactCount : 0;
                if (online) _lastOnline = true; else online = _lastOnline;
                if (contacts > 0) _lastContacts = contacts; else contacts = _lastContacts;
                if (fa18) b += "\n数据链：" + (online ? "在线" : "离线") + "    接触 " + contacts;
                b += "\n通信通道：" + CommLinks.Used + " / " + CommLinks.Capacity +
                     "（僚机 " + CommLinks.UsedByWingmen + " · 主控 " + CommLinks.UsedByMain + "）";
                if (fa18)
                {
                    int chaffCap = Fa18Adapter.ChaffCapacitySafe();
                    int chaffLeft = Fa18Adapter.ChaffRemainingSafe();
                    if (chaffCap > 0)
                    {
                        // 火控已初始化：这是真值（余量会随发射减少，必须实时跟）
                        _lastChaffCap = chaffCap;
                        _lastChaffLeft = chaffLeft;
                    }
                    else
                    {
                        // 还没初始化：沿用上次有效值，避免 "6/0"
                        chaffCap = _lastChaffCap;
                        chaffLeft = _lastChaffLeft;
                    }
                    b += "\n舰队增益 " + gain.ToString("0.00") + "    干扰弹 [J] " + chaffLeft + "/" + chaffCap;

                    // m24256：按接触所在波段给不同信息——米波只有尺寸、S 有敌我/名称/血量、
                    // X 波段再加航速（可锁定）。
                    b += ContactLines();
                }

                PushUgui("信息链", b, x, y);
            }                        catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Log("信息链面板绘制失败: " + ex.Message);
                }
            }
        }

        private static string KmText(float meters, bool ready)
        {
            if (!ready) return "—";
            return (meters / 1000f).ToString("0.0") + " km";
        }

        private static readonly List<Ship_Manager> _contactShips = new List<Ship_Manager>();
        private static readonly List<int> _contactBands = new List<int>();
        private static readonly List<string> _lines = new List<string>();
        private static float _nextContactScan;
        private static int _contactCount;

        /// <summary>
        /// m24256：按波段列出接触。band 2=米波（只有船体长宽高，不区分敌我）、
        /// 1=S 波段（名称/血量/敌我，不能锁定、没有剪影）、0=X 波段·可见光（再加上航速，可锁定）。
        /// </summary>
        private static string ContactLines()
        {
            if (Time.unscaledTime >= _nextContactScan)
            {
                _nextContactScan = Time.unscaledTime + 0.25f;
                _contactCount = Fa18Adapter.CollectContacts(_contactShips, _contactBands, 3);
            }
            int n = _contactCount;
            if (n <= 0) return "\n接触：无";

            int playerTeam = 0;
            try
            {
                if (RunTime_Manager.instance != null) playerTeam = RunTime_Manager.instance.GetPlayerTeam();
            }
            catch (Exception) { }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                Ship_Manager s = _contactShips[i];
                if (s == null) continue;
                int native = _contactBands[i];

                // m24256 修正：fa18 的 RadarBand 是 Long=0（飞机）/Medium=1（舰船）/Short=2（导弹），
                // 本 HUD 用 2=米波 / 1=S / 0=X。旧版把两者当成同一套编号，导致米波和 X 颠倒。
                // 更可靠的做法是按玩家舰三波段距离重新判级；判不出来才退回 fa18 原始波段。
                int band = NavalSuite.Modules.Radar.Vision.BandOf(s);
                if (band < 0)
                {
                    if (native == 0) band = 2;        // Long → 米波
                    else if (native == 2) band = 0;   // Short → X
                    else band = 1;                    // Medium → S
                }

                string line;
                if (band >= 2) line = "米波接触 " + HullSize(s);                      // 只有尺寸，不分敌我
                else if (band == 1) line = "S 接触 " + TeamText(s, playerTeam) + " " + NameOf(s) + " " + HpText(s);
                else line = "X 接触 " + TeamText(s, playerTeam) + " " + NameOf(s) + " " + HpText(s) +
                            "  " + SpeedText(s);

                sb.Append('\n').Append(line);
            }
            return sb.ToString();
        }

        private static string HullSize(Ship_Manager s)
        {
            // 包围盒要遍历所有 Renderer，按船缓存 5 秒。
            string cached;
            float seen;
            if (_hullCache.TryGetValue(s, out cached) && _hullSeenAt.TryGetValue(s, out seen) &&
                Time.unscaledTime - seen < 5f)
            {
                return cached;
            }
            try
            {
                Bounds b = new Bounds();
                bool has = false;
                Renderer[] rs = s.GetComponentsInChildren<Renderer>();
                if (rs != null)
                {
                    for (int i = 0; i < rs.Length; i++)
                    {
                        Renderer r = rs[i];
                        if (r == null || !r.enabled) continue;
                        if (!has) { b = r.bounds; has = true; }
                        else b.Encapsulate(r.bounds);
                    }
                }
                if (!has) return "尺寸 —";
                string text = "长 " + b.size.z.ToString("0") + " × 宽 " + b.size.x.ToString("0") +
                              " × 高 " + b.size.y.ToString("0") + " m";
                CacheHull(s, text);
                return text;
            }
            catch (Exception) { return "尺寸 —"; }
        }

        private static void CacheHull(Ship_Manager s, string text)
        {
            _hullSeenAt[s] = Time.unscaledTime;
            _hullCache[s] = text;
        }

        private static string TeamText(Ship_Manager s, int playerTeam)
        {
            try { return s.team == playerTeam ? "友" : "敌"; }
            catch (Exception) { return "?"; }
        }

        private static string NameOf(Ship_Manager s)
        {
            try
            {
                if (!string.IsNullOrEmpty(s.networkShipName)) return s.networkShipName;
            }
            catch (Exception) { }
            try
            {
                string n = s.gameObject != null ? s.gameObject.name : null;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            return "?";
        }

        private static string HpText(Ship_Manager s)
        {
            try
            {
                if (s.maxHp <= 0) return "";
                int pct = Mathf.RoundToInt(100f * s.hp / s.maxHp);
                return "HP " + pct + "%";
            }
            catch (Exception) { return ""; }
        }

        private static string SpeedText(Ship_Manager s)
        {
            try
            {
                Rigidbody rb = s.GetComponent<Rigidbody>();
                if (rb == null) return "";
                float knots = rb.velocity.magnitude * 1.94384f;
                return "速度 " + knots.ToString("0.0") + " 节";
            }
            catch (Exception) { return ""; }
        }

        private static bool InBattle()
        {
            try
            {
                if (RunTime_Manager.instance == null) return false;
                List<Ship_Manager> ships = RunTime_Manager.instance.ships;
                if (ships == null) return false;
                for (int i = 0; i < ships.Count; i++)
                {
                    Ship_Manager s = ships[i];
                    if (s != null && s.IsPlayer && s.isAlive) return true;
                }
            }
            catch { }
            return false;
        }

        private static void EnsureStyle()
        {
            if (_styleReady) return;
            _styleReady = true;

            _bgTex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            _bgTex.SetPixel(0, 0, new Color(0.055f, 0.065f, 0.085f, 0.92f));
            _bgTex.Apply();
            _bgTex.hideFlags = HideFlags.HideAndDontSave;

            _title = new GUIStyle(GUI.skin.label);
            _title.fontSize = 15;
            _title.fontStyle = FontStyle.Bold;
            _title.alignment = TextAnchor.MiddleLeft;
            _title.normal.textColor = new Color(0.95f, 0.75f, 0.3f);

            _text = new GUIStyle(GUI.skin.label);
            _text.fontSize = 13;
            _text.alignment = TextAnchor.MiddleLeft;
            _text.normal.textColor = new Color(0.86f, 0.9f, 0.95f);
            _text.wordWrap = false;

            _warn = new GUIStyle(_text);
            _warn.normal.textColor = new Color(1f, 0.55f, 0.35f);

            // 无面板底色：给文字加一层 1px 深色投影，保证在海面/天空上都读得清。
            _shadow = new GUIStyle(_text);
            _shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            _shadowTitle = new GUIStyle(_title);
            _shadowTitle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            _shadowWarn = new GUIStyle(_warn);
            _shadowWarn.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }

        // ---------------------------------------------------------------- uGUI 文本（m24585）

        /// <summary>
        /// 把一行标题 + 一整段正文推到 uGUI Text 上；失败（老版本没有 UnityEngine.UI）回退 IMGUI。
        /// 位置与旧 IMGUI 版一致：左侧、垂直 676px 处（1080p），正文往下 30px。
        /// </summary>
        private static void PushUgui(string title, string body, float x, float y)
        {
            if (!EnsureUgui())
            {
                EnsureStyle();
                GUI.color = Color.white;
                float sy = Screen.height - 676f;
                ShadowLabel(new Rect(x, sy, PanelWidth, 24f), title, _title);
                ShadowLabel(new Rect(x, sy + 30f, PanelWidth, 190f), body, _text);
                return;
            }
            if (_uguiRoot != null && !_uguiRoot.activeSelf) _uguiRoot.SetActive(true);
            // uGUI Text 改一次文字要重建这 400+ 个中文字形的网格（约 0.5~1ms），
            // 面板数据本身也就 4Hz 更新，按 0.2s 节流，避免每帧重建。
            if (Time.unscaledTime >= _nextUguiPush)
            {
                _nextUguiPush = Time.unscaledTime + 0.2f;
                if (_uguiTitleText != title) { _uguiTitleText = title; _uguiTitle.text = title; }
                if (_uguiBodyText != body) { _uguiBodyText = body; _uguiBody.text = body; }
            }
        }

        /// <summary>隐藏 UGUI 版 HUD。</summary>
        internal static void HideUgui()
        {
            try { if (_uguiRoot != null && _uguiRoot.activeSelf) _uguiRoot.SetActive(false); }
            catch (Exception) { }
        }

        private static bool EnsureUgui()
        {
            if (_uguiBody != null) return true;
            if (_uguiFailed) return false;
            try
            {
                if (_uguiRoot != null) UnityEngine.Object.Destroy(_uguiRoot);
                _uguiRoot = new GameObject("NavalSuite.InfoChain");
                UnityEngine.Object.DontDestroyOnLoad(_uguiRoot);

                Canvas canvas = _uguiRoot.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 60;
                UnityEngine.UI.CanvasScaler scaler = _uguiRoot.AddComponent<UnityEngine.UI.CanvasScaler>();
                scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.screenMatchMode = UnityEngine.UI.CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
                Font font = Font.CreateDynamicFontFromOSFont(new string[] { "Microsoft YaHei", "微软雅黑", "SimHei", "Arial" }, 13);
                if (font == null) throw new Exception("系统里找不到可用字体（Microsoft YaHei / SimHei）");

                _uguiTitle = MakeText("Title", font, 15, new Color(0.95f, 0.78f, 0.32f), -404f);
                _uguiBody = MakeText("Body", font, 13, new Color(0.88f, 0.92f, 0.97f), -434f);
                _uguiTitleText = _uguiBodyText = null;
                Log("信息链 HUD 已切到 uGUI Text（系统字体 " + font.name + "），不再走 IMGUI。");
                return true;
            }
            catch (Exception ex)
            {
                _uguiFailed = true;
                Log("uGUI 文本初始化失败，回退 IMGUI：" + ex.Message);
                return false;
            }
        }

        private static UnityEngine.UI.Text MakeText(string name, Font font, int size, Color color, float top)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(_uguiRoot.transform, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(Margin, top);
            rt.sizeDelta = new Vector2(640f, 420f);

            UnityEngine.UI.Text t = go.AddComponent<UnityEngine.UI.Text>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = false;
            t.raycastTarget = false;
            t.lineSpacing = 1.05f;

            UnityEngine.UI.Shadow sh = go.AddComponent<UnityEngine.UI.Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.88f);
            sh.effectDistance = new Vector2(1f, -1f);
            return t;
        }

        private static void ShadowLabel(Rect r, string text, GUIStyle style)
        {
            if (style == null) style = _text;
            if (style == _title && _shadowTitle != null)
                GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, _shadowTitle);
            GUI.Label(r, text, style);
        }
        private static void Note(string msg)
        {
            if (msg == _lastNote) return;
            _lastNote = msg;
            Log(msg);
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
