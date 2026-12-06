using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 船坞「合并外表面 + 导出白模」工具（F10 开关）。
    ///
    /// 需求（m12903）：把整艘船的外表面合并成一份网格，导出成白模（不带贴图/材质），
    /// 方便拿到 Blender 等外部编辑器里重新上材质。
    ///
    /// 做法：
    ///   1) 收集船根节点下所有可见 MeshRenderer（跳过隐藏、无网格、不可读网格）；
    ///   2) 顶点/法线/UV 全部变换到「船体局部坐标」，按需焊接重复顶点（同一位置只留一个，
    ///      白模导出时焊接能显著减小文件，也方便外部编辑器选边）；
    ///   3) 输出标准 OBJ（v / vn / vt / o / usemtl / f），并按需附一份纯白 MTL。
    ///
    /// 说明：
    ///   - 只导出，不改场景（不会像 F9 网格合并那样隐藏原渲染器）；
    ///   - 导出动作延迟到 Tick 执行，不在 IMGUI 回调里做重活；
    ///   - OBJ 顶点坐标=船体局部坐标；勾选「按米导出」会乘 Game.DISTANCE_RATIO（1 引擎单位=2 米）。
    /// </summary>
    internal static class WhiteModelExport
    {
        private const int WindowId = 19529;
        private const string LogTag = "[白模导出] ";
        private const KeyCode Hotkey = KeyCode.F10;
        private const int MaxVertices = 4000000;

        // ---------------- 面板状态 ----------------
        private static bool _enabled;
        private static bool _collapsed;
        private static bool _rectInit;
        private static Rect _rect = new Rect(-1f, -1f, 470f, 510f);
        private static Font _font;
        private static bool _fontTried;

        private static string _path = DefaultPath();
        private static bool _weld = true;
        private static bool _mergeFaces = true;
        private static bool _flipFaces;
        private static bool _writeMtl = true;
        private static bool _includeInactive;
        private static bool _dropEnclosed;
        private static bool _meters = true;
        private static bool _perPart = true;
        private static bool _hullOnly = true;      // 只导出船体（m14572）
        private static float _minVolume = 1f;      // 排除体积小于该值的船体（m14572）
        private static bool _limitVolume = true;   // 是否启用体积下限（m14572）
        private static bool _encrypt = true;       // 模型加密 .nsobj（m14572）
        private static string _status = "未导出。点「预检」看零件数，再点「导出白模」。";
        private static string _lastDir;

        // 原版风格控件（VanillaUi）
        private static NavalSuite.VanillaUi.Panel _panel;
        private static UnityEngine.UI.InputField _pathInput;
        private static UnityEngine.UI.InputField _volumeInput;
        private static UnityEngine.UI.Text _statusText;
        private static UnityEngine.UI.Button _exportButton;

        /// <summary>默认导出到系统「下载」目录（m14572）。</summary>
        private static string DefaultPath()
        {
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string dl = Path.Combine(home, "Downloads");
                if (!Directory.Exists(dl)) Directory.CreateDirectory(dl);
                return Path.Combine(dl, "ship_whitemodel.obj");
            }
            catch (Exception)
            {
                return Path.Combine(Path.GetTempPath(), "ship_whitemodel.obj");
            }
        }

        private static bool _pendingExport;
        private static bool _pendingProbe;
        private static bool _pendingOpenFolder;
        private static bool _hotkeyWarned;

        /// <summary>输出白模导出工具的加载提示。</summary>
        internal static void Init()
        {
            LogInfo("白模导出工具已加载：船坞里按 " + Hotkey + " 打开面板；默认只导出船体、排除体积<1、导出到「下载」并加密成 .nsobj。");
        }

        // ------------------------------------------------------------------ 每帧

        /// <summary>船坞工具面板用：打开/展开面板（与 F10 等价）。</summary>
        internal static void OpenWindow()
        {
            _enabled = true;
            _collapsed = false;
            _rectInit = false;
        }

        /// <summary>处理船坞内的导出热键。</summary>
        internal static void Tick()
        {
            // 热键：只在船坞里生效，避免战斗/菜单里误触
            if (!_hotkeyWarned)
            {
                _hotkeyWarned = true;
                if (Hotkey == KeyCode.None) LogWarn("热键未设置，只能从代码调用。");
            }

            try
            {
                Builder_Camera bc = Builder_Camera.instance;
                bool inDock = bc != null && bc.parent != null;
                if (!inDock) return;

                if (Input.GetKeyDown(Hotkey))
                {
                    _enabled = !_enabled;
                    if (_enabled) _collapsed = false;
                }
            }
            catch (Exception ex)
            {
                LogWarn("热键检测异常: " + ex.Message);
            }

            if (_pendingProbe)
            {
                _pendingProbe = false;
                try { DoProbe(); }
                catch (Exception ex) { _status = "预检失败：" + ex.Message; LogWarn("预检失败: " + ex); }
            }

            if (_pendingExport)
            {
                _pendingExport = false;
                try { DoExport(); }
                catch (Exception ex) { _status = "导出失败：" + ex.Message; LogWarn("导出失败: " + ex); }
            }
        }

        // ------------------------------------------------------------------ 面板

        /// <summary>绘制白模导出面板。</summary>
        internal static void DrawGui()
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) { CloseUi(); return; }
            if (!_enabled) { CloseUi(); return; }
            if (NavalSuite.DockModal.Open()) { if (_panel != null) _panel.SetVisible(false); return; }
            if (_panel == null) BuildUi();
            if (_panel == null) return;
            _panel.SetVisible(true);
            RefreshUi();

            if (_pendingOpenFolder)
            {
                _pendingOpenFolder = false;
                try { OpenFolder(); }
                catch (Exception ex) { _status = "打开文件夹失败：" + ex.Message; }
            }
        }

        private static void CloseUi()
        {
            if (_panel != null) { NavalSuite.VanillaUi.Close(_panel); _panel = null; }
        }

        private static void BuildUi()
        {
            try
            {
                _panel = NavalSuite.VanillaUi.CreatePanel("白模导出", 300f, 110f, 590f, 620f, delegate { _enabled = false; _panel = null; });
                if (_panel == null) return;
                Color dim = new Color(0.68f, 0.72f, 0.78f);

                NavalSuite.VanillaUi.Label(_panel, 16f, 46f, 558f, 30f, "只合并船体零件的外表面，导出为白模（不带贴图/材质）；可加密成 .nsobj。", 15);
                NavalSuite.VanillaUi.Label(_panel, 16f, 78f, 558f, 30f, "坐标 = 船体局部坐标；输入 .obj 时自动附同名 .mtl，输入 .nsobj 则整体加密。", 15);

                NavalSuite.VanillaUi.Label(_panel, 16f, 112f, 72f, 30f, "输出文件", 15);
                _pathInput = NavalSuite.VanillaUi.Input(_panel, 92f, 112f, 346f, 30f, _path ?? "", delegate (string v) { _path = v; });
                NavalSuite.VanillaUi.Button(_panel, 446f, 109f, 96f, 37f, "默认路径", delegate { _path = DefaultPath(); if (_pathInput != null) _pathInput.SetTextWithoutNotify(_path); });
                NavalSuite.VanillaUi.Label(_panel, 16f, 156f, 558f, 28f, "默认：我的文档\\Downloads\\ship_whitemodel.obj（加密时自动改成 .nsobj）", 14, TextAnchor.MiddleLeft, dim);

                NavalSuite.VanillaUi.Toggle(_panel, 16f, 190f, 264f, 37f, "只导出船体（本地化里的 Hull 类）", _hullOnly, delegate (bool on) { _hullOnly = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 288f, 190f, 180f, 37f, "排除体积小于", _limitVolume, delegate (bool on) { _limitVolume = on; });
                _volumeInput = NavalSuite.VanillaUi.Input(_panel, 474f, 193f, 70f, 30f, _minVolume.ToString("0.##", CultureInfo.InvariantCulture), delegate (string v) {
                    float parsed;
                    if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && _limitVolume) _minVolume = Mathf.Max(0f, parsed);
                });

                NavalSuite.VanillaUi.Toggle(_panel, 16f, 232f, 140f, 37f, "焊接重复顶点", _weld, delegate (bool on) { _weld = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 164f, 232f, 130f, 37f, "翻转面朝向", _flipFaces, delegate (bool on) { _flipFaces = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 302f, 232f, 146f, 37f, "附带白色 MTL", _writeMtl, delegate (bool on) { _writeMtl = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 456f, 232f, 110f, 37f, "模型加密", _encrypt, delegate (bool on) { _encrypt = on; });

                NavalSuite.VanillaUi.Toggle(_panel, 16f, 274f, 400f, 37f, "合并共面三角面（体积更小，仅用于上材质）", _mergeFaces, delegate (bool on) { _mergeFaces = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 424f, 274f, 150f, 37f, "在 Blender 打开", BlenderBridge.Enabled, delegate (bool on) { BlenderBridge.Enabled = on; });

                NavalSuite.VanillaUi.Label(_panel, 16f, 316f, 558f, 48f, "模型加密 = .nsobj（本插件专用格式，普通建模软件/网盘预览打不开 → 禁止直接上传、禁止被第三方打包）", 14, TextAnchor.UpperLeft, dim);

                NavalSuite.VanillaUi.Toggle(_panel, 16f, 368f, 216f, 37f, "按米导出（×2，1 单位=2m）", _meters, delegate (bool on) { _meters = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 240f, 368f, 200f, 37f, "按零件分组（o 命名）", _perPart, delegate (bool on) { _perPart = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 16f, 410f, 260f, 37f, "包含未激活零件（默认只导可见）", _includeInactive, delegate (bool on) { _includeInactive = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 284f, 410f, 274f, 37f, "近似去掉内部零件（被包围盒包住）", _dropEnclosed, delegate (bool on) { _dropEnclosed = on; });

                NavalSuite.VanillaUi.Button(_panel, 16f, 456f, 132f, 37f, "预检（不写文件）", delegate { _pendingProbe = true; });
                _exportButton = NavalSuite.VanillaUi.Button(_panel, 156f, 456f, 162f, 37f, "导出白模（加密）", delegate { _pendingExport = true; });
                NavalSuite.VanillaUi.Button(_panel, 326f, 456f, 146f, 37f, "打开所在文件夹", delegate { _pendingOpenFolder = true; });
                NavalSuite.VanillaUi.Button(_panel, 480f, 456f, 94f, 37f, "收起", delegate { _enabled = false; CloseUi(); });

                _statusText = NavalSuite.VanillaUi.Label(_panel, 16f, 504f, 558f, 30f, "", 15);
                NavalSuite.VanillaUi.Label(_panel, 16f, 542f, 558f, 70f,
                    "提示：导出只读网格，不改场景。Blender 里法线朝内就勾「翻转面朝向」重导，或 Recalculate Outside。\n加密的 .nsobj 只能在游戏里用 F11 彩模导入读回；不要把它传网盘/发给别人。",
                    14, TextAnchor.UpperLeft, dim);


            }
            catch (Exception ex)
            {
                LogWarn("面板创建失败: " + ex.Message);
                CloseUi();
            }
        }

        private static void RefreshUi()
        {
            if (_statusText != null) _statusText.text = "状态：" + _status;
            if (_exportButton != null)
            {
                UnityEngine.UI.Text t = _exportButton.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (t != null) t.text = _encrypt ? "导出白模（加密）" : "导出白模";
            }
        }

        /// <summary>临时改 GUI.color（C# 没有 using 简写，包一层保证恢复）。</summary>
        private sealed class GUIColorScope : IDisposable
        {
            private readonly Color _old;
            /// <summary>临时设置 GUI 颜色。</summary>
            internal GUIColorScope(Color c) { _old = GUI.color; GUI.color = c; }
            /// <summary>恢复原来的 GUI 颜色。</summary>
            public void Dispose() { GUI.color = _old; }
        }

        // ------------------------------------------------------------------ 预检

        private static void DoProbe()
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) { _status = "不在船坞里，无法导出。"; return; }

            Transform root = bc.parent;
            MeshRenderer[] all = root.GetComponentsInChildren<MeshRenderer>(true);
            int parts = 0, verts = 0, tris = 0, skipped = 0, notHull = 0, tooSmall = 0;
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer mr = all[i];
                if (!Usable(mr)) { skipped++; continue; }
                int why = FilterReason(mr);
                if (why == 1) { notHull++; continue; }
                if (why == 2) { tooSmall++; continue; }
                Mesh m = mr.GetComponent<MeshFilter>().sharedMesh;
                try
                {
                    parts++;
                    verts += m.vertexCount;
                    tris += (int)(m.GetIndexCount(0));
                }
                catch { skipped++; }
            }

            _status = string.Format(CultureInfo.InvariantCulture,
                "预检：可导出零件 {0}（非船体跳过 {1}，体积<{2} 跳过 {3}），顶点约 {4}，索引约 {5}，无效跳过 {6}；预计 OBJ {7} MB{8}。",
                parts, notHull, _minVolume.ToString("0.##", CultureInfo.InvariantCulture), tooSmall,
                verts, tris, skipped, Mathf.Max(1, verts * 60 / 1024 / 1024),
                _encrypt ? "（将加密为 .nsobj）" : "");
            LogInfo(_status);
        }

        /// <summary>0=通过，1=不是船体，2=体积太小（m14572）。</summary>
        private static int FilterReason(MeshRenderer mr)
        {
            PartAttribute pa = null;
            try { pa = mr.GetComponentInParent<PartAttribute>(); }
            catch (Exception) { }
            if (_hullOnly)
            {
                if (pa == null || pa.cubeClass != PartClass.Hull) return 1;
            }
            if (_limitVolume && pa != null && pa.volume < _minVolume) return 2;
            return 0;
        }

        // ------------------------------------------------------------------ 导出

        /// <summary>导出用的三角面（m15181 合并共面三角时用）。</summary>
        private struct Face
        {
            /// <summary>三角形的三个顶点索引。</summary>
            public int v0, v1, v2;
            /// <summary>三角形的三个 UV 索引。</summary>
            public int t0, t1, t2;
            /// <summary>三角形的三个法线索引。</summary>
            public int n0, n1, n2;
        }
        private static void DoExport()
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) { _status = "不在船坞里，无法导出。"; return; }

            Transform root = bc.parent;
            string path = (_path ?? "").Trim();
            if (path.Length == 0) { _status = "输出路径为空。"; return; }
            bool enc = _encrypt;
            if (enc)
            {
                if (path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
                    path = path.Substring(0, path.Length - 4) + ModelCrypto.Extension;
                else if (!path.EndsWith(ModelCrypto.Extension, StringComparison.OrdinalIgnoreCase))
                    path += ModelCrypto.Extension;
            }
            else
            {
                if (path.EndsWith(ModelCrypto.Extension, StringComparison.OrdinalIgnoreCase))
                    path = path.Substring(0, path.Length - ModelCrypto.Extension.Length) + ".obj";
                if (!path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) path += ".obj";
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            MeshRenderer[] all = root.GetComponentsInChildren<MeshRenderer>(true);

            int notHull = 0, tooSmall = 0;
            List<MeshRenderer> list = new List<MeshRenderer>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (!Usable(all[i])) continue;
                int why = FilterReason(all[i]);
                if (why == 1) { notHull++; continue; }
                if (why == 2) { tooSmall++; continue; }
                list.Add(all[i]);
            }

            int dropped = 0;
            if (_dropEnclosed && list.Count > 1)
            {
                int before = list.Count;
                list = DropEnclosed(list, out dropped);
                if (before - dropped != list.Count) dropped = before - list.Count;
            }

            Matrix4x4 toRoot = root.worldToLocalMatrix;
            float scale = _meters ? Game.DISTANCE_RATIO : 1f;

            var vSb = new StringBuilder(1 << 20);
            var nSb = new StringBuilder(1 << 20);
            var tSb = new StringBuilder(1 << 18);
            var fSb = new StringBuilder(1 << 20);

            // m15181：位置 / 法线 / UV 三张表分别量化去重，面写 v/vt/vn 三段各自索引（以前是每个零件内部焊接、
            // v/vt/vn 同号），再可选把同一零件内共面且共享一条边的两个三角合并成四边形 → 文件小很多。
            bool weld = _weld || _mergeFaces;
            var vMap = weld ? new Dictionary<QKey, int>(1 << 18) : null;
            var nMap = weld ? new Dictionary<QKey, int>(1 << 18) : null;
            var tMap = weld ? new Dictionary<QKey, int>(1 << 18) : null;
            var normals = new List<Vector3>(1 << 18);
            int vCount = 0;
            int nCount = 0;
            int tCount = 0;
            long triInput = 0;
            int degenerate = 0;
            int mergedQuads = 0;
            int skippedUnreadable = 0;
            int shipIndex = 0;
            var ids = new List<string>();
            var partFaces = _mergeFaces ? new List<Face>(4096) : null;

            int NewV(Vector3 p)
            {
                string line = "v " + F(p.x) + " " + F(p.y) + " " + F(p.z) + "\n";
                if (weld)
                {
                    QKey k = new QKey(p);
                    int idx;
                    if (vMap.TryGetValue(k, out idx)) return idx;
                    idx = vCount++;
                    vMap[k] = idx;
                    vSb.Append(line);
                    return idx;
                }
                int nv = vCount++;
                vSb.Append(line);
                return nv;
            }

            int NewN(Vector3 nn)
            {
                string line = "vn " + F(nn.x) + " " + F(nn.y) + " " + F(nn.z) + "\n";
                if (weld)
                {
                    QKey k = new QKey(nn);
                    int idx;
                    if (nMap.TryGetValue(k, out idx)) return idx;
                    idx = nCount++;
                    nMap[k] = idx;
                    normals.Add(nn);
                    nSb.Append(line);
                    return idx;
                }
                int ni = nCount++;
                normals.Add(nn);
                nSb.Append(line);
                return ni;
            }

            int NewT(Vector2 uv)
            {
                string line = "vt " + F(uv.x) + " " + F(uv.y) + "\n";
                if (weld)
                {
                    QKey k = new QKey(uv.x, uv.y);
                    int idx;
                    if (tMap.TryGetValue(k, out idx)) return idx;
                    idx = tCount++;
                    tMap[k] = idx;
                    tSb.Append(line);
                    return idx;
                }
                int ti = tCount++;
                tSb.Append(line);
                return ti;
            }

            void EmitFace(int v0, int v1, int v2, int t0, int t1, int t2, int n0, int n1, int n2)
            {
                fSb.Append("f ")
                   .Append(v0 + 1).Append('/').Append(t0 + 1).Append('/').Append(n0 + 1).Append(' ')
                   .Append(v1 + 1).Append('/').Append(t1 + 1).Append('/').Append(n1 + 1).Append(' ')
                   .Append(v2 + 1).Append('/').Append(t2 + 1).Append('/').Append(n2 + 1).Append('\n');
            }

            void AppendCorner(Face f, int k, ref bool first)
            {
                int v, t, n;
                if (k == 0) { v = f.v0; t = f.t0; n = f.n0; }
                else if (k == 1) { v = f.v1; t = f.t1; n = f.n1; }
                else { v = f.v2; t = f.t2; n = f.n2; }
                if (first) { fSb.Append("f "); first = false; }
                else fSb.Append(' ');
                fSb.Append(v + 1).Append('/').Append(t + 1).Append('/').Append(n + 1);
            }

            bool Coplanar(Face f, Face g)
            {
                Vector3 a = normals[f.n0];
                Vector3 b = normals[g.n0];
                if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) return false;
                return Vector3.Dot(a.normalized, b.normalized) > 0.9999f;
            }

            int MergePartFaces(List<Face> src)
            {
                int cnt = src.Count;
                if (cnt < 2)
                {
                    for (int i = 0; i < cnt; i++)
                    {
                        Face f = src[i];
                        EmitFace(f.v0, f.v1, f.v2, f.t0, f.t1, f.t2, f.n0, f.n1, f.n2);
                    }
                    return 0;
                }
                bool[] used = new bool[cnt];
                var dirSeen = new Dictionary<long, int>(cnt * 3);
                int quads = 0;
                for (int fi = 0; fi < cnt; fi++)
                {
                    Face f = src[fi];
                    int[] vv = new int[] { f.v0, f.v1, f.v2 };
                    for (int e = 0; e < 3; e++)
                    {
                        int x = vv[e];
                        int y = vv[(e + 1) % 3];
                        long rev = ((long)y << 32) | (uint)x;
                        int prev;
                        if (dirSeen.TryGetValue(rev, out prev) && !used[prev >> 2])
                        {
                            int fj = prev >> 2;
                            Face g = src[fj];
                            if (Coplanar(f, g))
                            {
                                used[fi] = true;
                                used[fj] = true;
                                int e2 = prev & 3;
                                bool first = true;
                                AppendCorner(f, e, ref first);              // x
                                AppendCorner(f, (e + 2) % 3, ref first);   // z（同一三角的第三个角）
                                AppendCorner(f, (e + 1) % 3, ref first);   // y（公共边另一角）
                                AppendCorner(g, (e2 + 2) % 3, ref first);  // w（另一个三角的第三角）
                                fSb.Append('\n');
                                quads++;
                                break;
                            }
                        }
                        dirSeen[((long)x << 32) | (uint)y] = (fi << 2) | e;
                    }
                }
                for (int i = 0; i < cnt; i++)
                {
                    if (used[i]) continue;
                    Face f = src[i];
                    EmitFace(f.v0, f.v1, f.v2, f.t0, f.t1, f.t2, f.n0, f.n1, f.n2);
                }
                return quads;
            }

            for (int i = 0; i < list.Count; i++)
            {
                MeshRenderer mr = list[i];
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;

                if (vCount > MaxVertices)
                {
                    _status = "顶点数超过上限（" + MaxVertices + "），已中止导出。";
                    LogWarn(_status);
                    return;
                }

                Vector3[] vs; Vector3[] ns; Vector2[] uvs; int[][] tri;
                try
                {
                    vs = mesh.vertices;
                    ns = mesh.normals;
                    uvs = mesh.uv;
                    int sub = Mathf.Max(1, mesh.subMeshCount);
                    tri = new int[sub][];
                    for (int s = 0; s < sub; s++) tri[s] = mesh.GetTriangles(s);

                }
                catch (Exception ex)
                {
                    skippedUnreadable++;
                    if (skippedUnreadable <= 3) LogWarn("网格不可读，跳过 " + SafeName(mr) + "：" + ex.Message);
                    continue;
                }

                Matrix4x4 m4 = toRoot * mr.transform.localToWorldMatrix;
                Matrix4x4 n4 = Matrix4x4.Transpose(Matrix4x4.Inverse(m4));

                string partId = null;
                var pa = mr.GetComponentInParent<PartAttribute>();
                if (pa != null) partId = pa.Id;
                if (string.IsNullOrEmpty(partId)) partId = SafeName(mr);
                string groupName = "part_" + Sanitize(partId) + "_" + (shipIndex++);
                ids.Add(groupName);

                if (_perPart)
                {
                    fSb.Append("o ").Append(groupName).Append('\n');
                    if (_writeMtl) fSb.Append("usemtl white\n");
                }

                for (int s = 0; s < tri.Length; s++)
                {
                    int[] t = tri[s];
                    for (int k = 0; k + 2 < t.Length; k += 3)
                    {
                        int a = t[k], b = t[k + 1], c = t[k + 2];
                        if (a < 0 || b < 0 || c < 0 || a >= vs.Length || b >= vs.Length || c >= vs.Length) continue;

                        Vector3 pa3 = m4.MultiplyPoint3x4(vs[a]) * scale;
                        Vector3 pb3 = m4.MultiplyPoint3x4(vs[b]) * scale;
                        Vector3 pc3 = m4.MultiplyPoint3x4(vs[c]) * scale;

                        Vector3 na = n4.MultiplyVector(ns != null && ns.Length > a ? ns[a] : Vector3.up);
                        if (na.sqrMagnitude < 1e-8f) na = Vector3.up;
                        na = na.normalized;
                        Vector3 nb = n4.MultiplyVector(ns != null && ns.Length > b ? ns[b] : Vector3.up);
                        if (nb.sqrMagnitude < 1e-8f) nb = Vector3.up;
                        nb = nb.normalized;
                        Vector3 nc = n4.MultiplyVector(ns != null && ns.Length > c ? ns[c] : Vector3.up);
                        if (nc.sqrMagnitude < 1e-8f) nc = Vector3.up;
                        nc = nc.normalized;
                        if (_flipFaces) { na = -na; nb = -nb; nc = -nc; }

                        int ia = NewV(pa3), ib = NewV(pb3), ic = NewV(pc3);
                        if (ia == ib || ib == ic || ia == ic) { degenerate++; continue; }

                        Vector2 ta = uvs != null && uvs.Length > a ? uvs[a] : Vector2.zero;
                        Vector2 tb = uvs != null && uvs.Length > b ? uvs[b] : Vector2.zero;
                        Vector2 tc = uvs != null && uvs.Length > c ? uvs[c] : Vector2.zero;
                        int ita = NewT(ta), itb = NewT(tb), itc = NewT(tc);
                        int ina = NewN(na), inb = NewN(nb), inc = NewN(nc);

                        if (_flipFaces)
                        {
                            int tmp = ib; ib = ic; ic = tmp;
                            tmp = itb; itb = itc; itc = tmp;
                            tmp = inb; inb = inc; inc = tmp;
                        }

                        triInput++;
                        if (_mergeFaces)
                        {
                            partFaces.Add(new Face { v0 = ia, v1 = ib, v2 = ic, t0 = ita, t1 = itb, t2 = itc, n0 = ina, n1 = inb, n2 = inc });
                        }
                        else
                        {
                            EmitFace(ia, ib, ic, ita, itb, itc, ina, inb, inc);
                        }
                    }
                }

                if (_mergeFaces && partFaces.Count > 0)
                {
                    mergedQuads += MergePartFaces(partFaces);
                    partFaces.Clear();
                }
            }

            if (vCount == 0)
            {
                _status = "没有可导出的网格（零件数 " + list.Count + "，可能都不在可见状态）。";
                LogWarn(_status);
                return;
            }

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string mtlName = Path.GetFileNameWithoutExtension(path) + ".mtl";
            bool writeMtl = _writeMtl && !enc;

            var head = new StringBuilder(512);
            head.Append("# NavalSuite white model export\n");
            head.Append("# ship local coordinates").Append(_meters ? " (meters, x2)" : " (engine units)").Append('\n');
            head.Append("# parts=").Append(ids.Count)
                .Append(" verts=").Append(vCount)
                .Append(" norms=").Append(nCount)
                .Append(" uvs=").Append(tCount)
                .Append(" weld=").Append(_weld ? 1 : 0)
                .Append(" merge=").Append(_mergeFaces ? 1 : 0)
                .Append(" quads=").Append(mergedQuads)
                .Append(" flip=").Append(_flipFaces ? 1 : 0)
                .Append(" hullOnly=").Append(_hullOnly ? 1 : 0)
                .Append(" minVolume=").Append(_minVolume.ToString("0.##", CultureInfo.InvariantCulture))
                .Append('\n');
            head.Append("# 本文件由 suilt.NavalSuite 从游戏中导出，仅供本人在建模软件里上材质；\n");
            head.Append("# 请勿上传到网络、请勿随插件/存档包二次分发。\n");
            if (writeMtl) head.Append("mtllib ").Append(mtlName).Append('\n');
            if (!_perPart && writeMtl) head.Append("usemtl white\n");
            head.Append("o ship\n");

            if (enc)
            {
                // 加密导出：先拼成内存字节，再整体加密写盘（.nsobj 没有可读的 OBJ 文本）
                byte[] plain;
                using (var mem = new MemoryStream())
                {
                    using (var sw = new StreamWriter(mem, new UTF8Encoding(false), 1 << 16, true))
                    {
                        sw.Write(head.ToString());
                        sw.Write(vSb);
                        sw.Write(nSb);
                        sw.Write(tSb);
                        sw.Write(fSb);
                        sw.Flush();
                    }
                    plain = mem.ToArray();
                }
                ModelCrypto.WriteEncrypted(path, plain);
            }
            else
            {
                // 分块写盘：航行体动辄几十万顶点，避免整份字符串再复制一份导致内存峰值翻倍
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.Write(head.ToString());
                    sw.Write(vSb);
                    sw.Write(nSb);
                    sw.Write(tSb);
                    sw.Write(fSb);
                    sw.Flush();
                }
            }

            if (writeMtl)
            {
                var mtl = new StringBuilder();
                mtl.Append("# NavalSuite white model\n");
                mtl.Append("newmtl white\n");
                mtl.Append("Ka 0.000 0.000 0.000\n");
                mtl.Append("Kd 0.800 0.800 0.800\n");
                mtl.Append("Ks 0.050 0.050 0.050\n");
                mtl.Append("Ns 16.0\n");
                mtl.Append("d 1.0\n");
                mtl.Append("illum 2\n");
                File.WriteAllText(Path.Combine(dir ?? ".", mtlName), mtl.ToString(), new UTF8Encoding(false));
            }

            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _lastDir = string.IsNullOrEmpty(dir) ? "." : dir;
            long bytes = new FileInfo(path).Length;
            int faces = CountOccurrences(fSb, "f ");
            _status = string.Format(CultureInfo.InvariantCulture,
                "已导出 {0} 个零件 / 顶点 {1}（法线 {2}、UV {3}）/ 面 {4}（输入三角 {5}，合并成四边形 {6}，退化丢弃 {7}），{8:0.0} MB，耗时 {9:0}ms，跳过不可读 {10} 个；非船体 {11}、体积<{12} {13}{14}",
                ids.Count, vCount, nCount, tCount, faces, triInput, mergedQuads, degenerate,
                bytes / 1024.0 / 1024.0, ms, skippedUnreadable,
                notHull, _minVolume.ToString("0.##", CultureInfo.InvariantCulture), tooSmall,
                enc ? "；已加密为 .nsobj（仅本插件能读）" : "");
            LogInfo(_status + " → " + path);
            if (!enc) { try { BlenderBridge.LastExport = path; if (BlenderBridge.Enabled) BlenderBridge.TryOpen(path); } catch (Exception) { } }
            Report(_status);
        }

        // ------------------------------------------------------------------ 工具

        private static bool Usable(MeshRenderer mr)
        {
            if (mr == null) return false;
            if (!_includeInactive && !mr.gameObject.activeInHierarchy) return false;
            if (!mr.enabled) return false;
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return false;
            return true;
        }

        /// <summary>近似「去掉内部零件」：包围盒被另一个更大零件的包围盒完全包含就丢弃（O(n²)，零件多时自动放弃）。</summary>
        private static List<MeshRenderer> DropEnclosed(List<MeshRenderer> list, out int dropped)
        {
            dropped = 0;
            if (list.Count > 3000)
            {
                LogWarn("零件数 " + list.Count + " 超过 3000，跳过「近似去掉内部零件」以免卡顿。");
                return list;
            }

            Bounds[] bs = new Bounds[list.Count];
            for (int i = 0; i < list.Count; i++) bs[i] = list[i].bounds;

            // m22294：这是 O(n²) 的纯 Bounds 运算（3000 件 = 900 万次比较），交给线程池；
            // Unity 对象只在循环外取一次 bounds，循环内部不碰任何 Unity API。
            bool[] insideFlags = new bool[bs.Length];
            ParallelWork.ForPairs(bs.Length, delegate (int i)
            {
                Bounds bi = bs[i];
                Vector3 aMin = bi.min, aMax = bi.max;
                float aiSize = bi.size.sqrMagnitude;
                const float eps = 0.001f;
                for (int j = 0; j < bs.Length; j++)
                {
                    if (i == j) continue;
                    Bounds bj = bs[j];
                    Vector3 min = bj.min, max = bj.max;
                    if (aMin.x >= min.x - eps && aMin.y >= min.y - eps && aMin.z >= min.z - eps &&
                        aMax.x <= max.x + eps && aMax.y <= max.y + eps && aMax.z <= max.z + eps)
                    {
                        // 只丢「比容器小」的零件，避免两个一样大的互相判定
                        if (aiSize < bj.size.sqrMagnitude * 0.999f) { insideFlags[i] = true; return; }
                    }
                }
            }, insideFlags);

            var keep = new List<MeshRenderer>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (insideFlags[i]) dropped++;
                else keep.Add(list[i]);
            }
            return keep;
        }

        private struct QKey : IEquatable<QKey>
        {
            private readonly int _x, _y, _z;
            /// <summary>以万分之一精度生成顶点哈希键。</summary>
            internal QKey(Vector3 p)
            {
                _x = Mathf.RoundToInt(p.x * 10000f);
                _y = Mathf.RoundToInt(p.y * 10000f);
                _z = Mathf.RoundToInt(p.z * 10000f);
            }            internal QKey(float x, float y)
            {
                _x = Mathf.RoundToInt(x * 10000f);
                _y = Mathf.RoundToInt(y * 10000f);
                _z = 0;
            }
            /// <summary>比较两个顶点键是否相同。</summary>
            public bool Equals(QKey o) { return _x == o._x && _y == o._y && _z == o._z; }
            /// <summary>以 object 形式比较顶点键。</summary>
            public override bool Equals(object obj) { return obj is QKey && Equals((QKey)obj); }
            /// <summary>计算顶点键的哈希值。</summary>
            public override int GetHashCode()
            {
                unchecked { return (_x * 73856093) ^ (_y * 19349663) ^ (_z * 83492791); }
            }
        }


        private static int CountOccurrences(StringBuilder sb, string token)
        {
            int n = 0;
            for (int i = 0; i + token.Length <= sb.Length; i++)
            {
                bool ok = true;
                for (int k = 0; k < token.Length; k++)
                {
                    if (sb[i + k] != token[k]) { ok = false; break; }
                }
                if (ok) n++;
            }
            return n;
        }

        private static void OpenFolder()
        {
            string dir = _lastDir;
            if (string.IsNullOrEmpty(dir))
            {
                string p = (_path ?? "").Trim();
                dir = Path.GetDirectoryName(p);
            }
            if (string.IsNullOrEmpty(dir)) { _status = "还没有可打开的文件夹（先导出一次）。"; return; }
            if (!Directory.Exists(dir)) { _status = "文件夹不存在：" + dir; return; }
            System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            _status = "已打开 " + dir;
        }

        private static string F(float v)
        {
            // OBJ 用不变文化，去掉多余的 0
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static string SafeName(Renderer r)
        {
            try { return r != null ? r.gameObject.name : "null"; } catch { return "null"; }
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "part";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            if (sb.Length == 0) sb.Append("part");
            return sb.ToString();
        }

        private static void EnsureFont()
        {
            if (_fontTried) return;
            _fontTried = true;
            try
            {
                _font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 13);
            }
            catch (Exception ex)
            {
                LogWarn("加载中文字体失败（面板可能显示方块）: " + ex.Message);
            }
        }

        private static void Report(string message)
        {
            try
            {
                if (UI_MessageBroadcast.instance != null)
                    UI_MessageBroadcast.instance.BroadcastConsoleMessage(LogTag + message, false);
            }
            catch { }
        }

        private static void LogInfo(string message)
        {
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + message);
        }

        private static void LogWarn(string message)
        {
            if (Suite.Log != null) Suite.Log.LogWarning(LogTag + message);
        }
    }
}