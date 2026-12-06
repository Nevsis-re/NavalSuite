using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using System.Xml;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 船坞「导入彩模（带材质的 OBJ）」工具（F11 开关）。
    ///
    /// 需求（m13719）：白模导出（<see cref="WhiteModelExport"/>）→ 建模软件里画材质 → 把画好的彩模导回游戏显示，
    /// 并且「导入的材质」要跟着舰船存进额外存档（连同 OBJ/MTL/贴图一起打包）。
    ///
    /// 做法：
    ///   1) 解析 OBJ（v / vt / vn / f / o / g / usemtl）+ MTL（newmtl / Kd / Ks / Ns / d / map_Kd / map_Bump）；
    ///   2) 按材质分组生成网格（一个材质一个子物体），法线缺失时自动重新计算；
    ///   3) 坐标系与白模导出一致（船体局部坐标；勾「按米导出」的模型要勾「按米导入」÷ Game.DISTANCE_RATIO）；
    ///      Blender 直接回导会换轴（Y-up），所以默认勾「Blender 坐标轴」做 (x, y, z) → (x, z, -y)；
    ///   4) 挂在场景根上（不放进 bc.parent，避免影响原版存船/物理），每帧跟随船体根节点的位置/旋转/缩放；
    ///   5) 可一键隐藏原船体渲染，只显示彩模；卸载时恢复。
    ///
    /// 额外存档：
    ///   <c>&lt;coloredModel file="舰名.navalsuite_files/colormodel/model.obj" meters="1" axis="blender" .../&gt;</c>
    ///   保存时把 OBJ/MTL/用到的贴图复制到 <c>&lt;舰名&gt;.navalsuite_files/colormodel/</c>；
    ///   读档时由 <see cref="ExtraSave"/> 调 <see cref="ReadExtra"/> 重新导入并显示。
    /// </summary>
    internal static class ColoredModel
    {
        private const int WindowId = 19530;
        private const int BrowserId = 19531;
        private const string LogTag = "[彩模导入] ";
        private const KeyCode Hotkey = KeyCode.F11;
        private const string ModelRootName = "NavalSuite 彩模";
        private const string FilesSuffix = ".navalsuite_files";
        /// <summary>彩模数据在存档中的文件夹名。</summary>
        internal const string FolderName = "colormodel";
        /// <summary>彩模导出的 OBJ 文件名。</summary>
        internal const string FileName = "model.obj";
        private const int MaxVertices = 4000000;

        // ---------------- 面板状态 ----------------
        private static bool _enabled;
        private static bool _collapsed;
        private static bool _rectInit;
        private static Rect _rect = new Rect(510f, 110f, 500f, 400f);
        private static Font _font;
        private static bool _fontTried;

        private static string _objPath = "";
        private static bool _meters = true;
        private static bool _blenderAxis = true;
        private static bool _flipNormals;
        private static bool _hideShip = true;
        private static string _status = "选一个带材质的 OBJ（MTL/贴图放在同一目录），点「导入并显示」。";

        // 原版风格控件（VanillaUi）
        private static NavalSuite.VanillaUi.Panel _panel;
        private static UnityEngine.UI.InputField _objInput;
        private static UnityEngine.UI.Text _statusText;
        private static UnityEngine.UI.Text _infoText;

        private static bool _pendingImport;
        private static bool _pendingUnload;
        private static bool _pendingBrowse;
        private static bool _hotkeyWarned;

        // ---------------- 浏览器状态 ----------------
        private static string _browseDir;
        private static Vector2 _browseScroll;
        private static readonly List<string> _browseDirs = new List<string>();
        private static readonly List<string> _browseFiles = new List<string>();

        // ---------------- 运行时状态 ----------------
        private static GameObject _root;
        private static string _sourceObj;
        private static string _movedFilesDir;   // 额外存档里复制出来的资产目录（卸载时不动它）
        private static bool _shipHidden;
        private static readonly List<MeshRenderer> _hidden = new List<MeshRenderer>();
        private static readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
        private static Transform _follow;
        private static int _subMeshCount;
        private static int _vertCount;
        private static int _triCount;

        /// <summary>注册存档扩展并输出加载提示。</summary>
        internal static void Init()
        {
            // 彩模属于「船坞」dll，额外存档写在「航空」dll —— 两个 dll 不能互相引用，
            // 所以通过 Core 的扩展槽注册，ExtraSave 写档时会回调本模块。
            NavalSuite.ExtraSaveExtensions.Register(new ExtraSaveHook());
            LogInfo("彩模导入工具已加载：船坞里按 " + Hotkey + " 打开面板，把建模软件里画好材质的 OBJ 导回游戏。");
        }

        /// <summary>额外存档扩展：把彩模的 OBJ/MTL/贴图与 &lt;coloredModel&gt; 节点写进存档、读档时恢复。</summary>
        private sealed class ExtraSaveHook : NavalSuite.IExtraSaveExtension
        {
            void NavalSuite.IExtraSaveExtension.WriteExtra(XmlDocument doc, XmlElement root, string extraPath)
            {
                WriteExtra(doc, root, extraPath);
            }

            void NavalSuite.IExtraSaveExtension.ReadExtra(Builder_Camera bc, string extraPath, XmlNode root)
            {
                ReadExtra(bc, extraPath, root);
            }
        }

        /// <summary>当前是否已导入彩模。</summary>
        internal static bool HasModel { get { return _root != null && !string.IsNullOrEmpty(_sourceObj); } }
        /// <summary>彩模来源 OBJ 路径。</summary>
        internal static string SourceObj { get { return _sourceObj; } }

        // ------------------------------------------------------------------ 每帧

        /// <summary>船坞工具面板用：打开/展开面板（与 F11 等价）。</summary>
        internal static void OpenWindow()
        {
            _enabled = true;
            _collapsed = false;
            _rectInit = false;
        }

        /// <summary>处理热键并开关彩模面板。</summary>
        internal static void Tick()
        {
            if (!_hotkeyWarned)
            {
                _hotkeyWarned = true;
                if (Hotkey == KeyCode.None) LogWarn("热键未设置，只能从代码调用。");
            }

            Builder_Camera bc = Builder_Camera.instance;
            bool inDock = bc != null && bc.parent != null;

            try
            {
                if (inDock && Input.GetKeyDown(Hotkey))
                {
                    _enabled = !_enabled;
                    if (_enabled) _collapsed = false;
                }
            }
            catch (Exception ex)
            {
                LogWarn("热键检测异常: " + ex.Message);
            }

            if (_pendingBrowse)
            {
                _pendingBrowse = false;
                try { OpenBrowser(); }
                catch (Exception ex) { _status = "打开文件浏览器失败：" + ex.Message; LogWarn(_status); }
            }

            if (_pendingImport)
            {
                _pendingImport = false;
                try { ImportFromPath(_objPath, true); }
                catch (Exception ex) { _status = "导入失败：" + ex.Message; LogWarn("导入失败: " + ex); }
            }

            if (_pendingUnload)
            {
                _pendingUnload = false;
                try { Unload(true); }
                catch (Exception ex) { LogWarn("卸载彩模失败: " + ex.Message); }
            }

            // 模型跟随船体根节点（离开船坞/换船时自动卸载）
            try
            {
                if (_root != null)
                {
                    if (!inDock || _follow == null)
                    {
                        Unload(false);
                    }
                    else
                    {
                        if (bc.parent != _follow) { Unload(false); return; }
                        _root.transform.position = _follow.position;
                        _root.transform.rotation = _follow.rotation;
                        _root.transform.localScale = _follow.lossyScale;
                    }
                }
            }
            catch (Exception ex)
            {
                LogWarn("彩模跟随船体异常: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 面板

        /// <summary>绘制彩模导入面板。</summary>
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

            if (_browseDir != null) DrawBrowser();
        }

        private static void CloseUi()
        {
            if (_panel != null) { NavalSuite.VanillaUi.Close(_panel); _panel = null; }
        }

        private static void BuildUi()
        {
            try
            {
                _panel = NavalSuite.VanillaUi.CreatePanel("导入彩模", 910f, 110f, 540f, 470f, delegate { _enabled = false; _panel = null; });
                if (_panel == null) return;
                Color dim = new Color(0.68f, 0.72f, 0.78f);

                NavalSuite.VanillaUi.Label(_panel, 16f, 46f, 508f, 30f, "把白模导出 → 建模软件画材质 → 导出 OBJ → 这里导回游戏。", 15);
                NavalSuite.VanillaUi.Label(_panel, 16f, 78f, 508f, 30f, "OBJ / MTL / 贴图放同一目录，会一起存进本舰额外存档。", 15);

                NavalSuite.VanillaUi.Label(_panel, 16f, 112f, 80f, 30f, "OBJ 文件", 15);
                _objInput = NavalSuite.VanillaUi.Input(_panel, 100f, 112f, 340f, 30f, _objPath ?? "", delegate (string v) { _objPath = v; });
                NavalSuite.VanillaUi.Button(_panel, 448f, 109f, 92f, 37f, "浏览…", delegate { _pendingBrowse = true; });

                NavalSuite.VanillaUi.Toggle(_panel, 16f, 156f, 220f, 37f, "按米（白模×2，导入÷2）", _meters, delegate (bool on) { _meters = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 244f, 156f, 180f, 37f, "Blender 坐标轴", _blenderAxis, delegate (bool on) { _blenderAxis = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 16f, 198f, 150f, 37f, "翻转法线", _flipNormals, delegate (bool on) { _flipNormals = on; });
                NavalSuite.VanillaUi.Toggle(_panel, 174f, 198f, 246f, 37f, "隐藏原船体（只看彩模）", _hideShip, delegate (bool on) { _hideShip = on; });

                NavalSuite.VanillaUi.Button(_panel, 16f, 240f, 132f, 37f, "导入并显示", delegate
                {
                    if (HasModel) _pendingUnload = true;
                    _pendingImport = true;
                });
                NavalSuite.VanillaUi.Button(_panel, 156f, 240f, 112f, 37f, "卸载彩模", delegate { _pendingUnload = true; });
                NavalSuite.VanillaUi.Button(_panel, 276f, 240f, 132f, 37f, "显示原船体", delegate
                {
                    try { RestoreShip(); _status = "已恢复原船体渲染。"; }
                    catch (Exception ex) { _status = "恢复原船体失败：" + ex.Message; }
                });
                NavalSuite.VanillaUi.Button(_panel, 416f, 240f, 92f, 37f, "收起", delegate { _enabled = false; CloseUi(); });

                _statusText = NavalSuite.VanillaUi.Label(_panel, 16f, 288f, 508f, 30f, "", 15);
                _infoText = NavalSuite.VanillaUi.Label(_panel, 16f, 318f, 508f, 30f, "", 15);
                NavalSuite.VanillaUi.Label(_panel, 16f, 352f, 508f, 100f,
                    "提示：彩模只用于外观显示，不影响零件结构与原版存档。\n保存时彩模文件会复制到「舰名.navalsuite_files」并随档加载。\nBlender 回导会换轴（Y-up）；若模型上下颠倒/左右反了，把「Blender 坐标轴」关掉再导。",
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
            if (_infoText != null)
            {
                _infoText.text = HasModel
                    ? ("当前彩模：" + Path.GetFileName(_sourceObj) + " · 材质 " + _subMeshCount + " / 顶点 " + _vertCount + " / 三角形 " + _triCount + (_shipHidden ? " · 原船体已隐藏" : ""))
                    : "当前没有彩模。";
            }
        }

        // ------------------------------------------------------------------ 文件浏览器

        private static void OpenBrowser()
        {
            string dir = null;
            if (!string.IsNullOrEmpty(_objPath))
            {
                try { dir = Path.GetDirectoryName(_objPath); } catch (Exception) { }
            }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = @"<项目根>\数据";
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            _browseDir = dir;
            RefreshBrowser();
        }

        private static void RefreshBrowser()
        {
            _browseDirs.Clear();
            _browseFiles.Clear();
            _browseScroll = Vector2.zero;
            if (string.IsNullOrEmpty(_browseDir) || !Directory.Exists(_browseDir)) return;
            try
            {
                foreach (string d in Directory.GetDirectories(_browseDir)) _browseDirs.Add(d);
                foreach (string f in Directory.GetFiles(_browseDir, "*.obj")) _browseFiles.Add(f);
                foreach (string f in Directory.GetFiles(_browseDir, "*" + ModelCrypto.Extension)) { if (!_browseFiles.Contains(f)) _browseFiles.Add(f); }
                _browseDirs.Sort(StringComparer.OrdinalIgnoreCase);
                _browseFiles.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                LogWarn("读取目录失败: " + ex.Message);
            }
        }

        private static void DrawBrowser()
        {
            Rect r = new Rect(520f, 120f, 620f, 520f);
            GUI.Window(BrowserId, r, DrawBrowserWindow, "选择 OBJ 文件");
        }

        private static void DrawBrowserWindow(int id)
        {
            GUI.Label(new Rect(10f, 22f, 590f, 20f), _browseDir ?? "");
            if (GUI.Button(new Rect(10f, 44f, 80f, 22f), "上一级"))
            {
                try
                {
                    DirectoryInfo parent = Directory.GetParent(_browseDir);
                    if (parent != null) { _browseDir = parent.FullName; RefreshBrowser(); }
                }
                catch (Exception ex) { LogWarn(ex.Message); }
            }
            if (GUI.Button(new Rect(96f, 44f, 80f, 22f), "刷新"))
                RefreshBrowser();
            if (GUI.Button(new Rect(182f, 44f, 80f, 22f), "取消"))
                _browseDir = null;

            _browseScroll = GUI.BeginScrollView(new Rect(10f, 72f, 600f, 410f), _browseScroll,
                new Rect(0f, 0f, 580f, Mathf.Max(430f, (_browseDirs.Count + _browseFiles.Count) * 24f + 10f)));
            float y = 0f;
            for (int i = 0; i < _browseDirs.Count; i++)
            {
                string full = _browseDirs[i];
                if (GUI.Button(new Rect(0f, y, 560f, 22f), "[目录] " + Path.GetFileName(full)))
                {
                    _browseDir = full;
                    RefreshBrowser();
                }
                y += 24f;
            }
            for (int i = 0; i < _browseFiles.Count; i++)
            {
                string full = _browseFiles[i];
                if (GUI.Button(new Rect(0f, y, 560f, 22f), Path.GetFileName(full)))
                {
                    _objPath = full;
                    _browseDir = null;
                    _pendingImport = true;
                    _status = "已选择 " + Path.GetFileName(full) + "，正在导入…";
                }
                y += 24f;
            }
            if (_browseDirs.Count == 0 && _browseFiles.Count == 0)
                GUI.Label(new Rect(0f, 0f, 460f, 20f), "（这个目录里没有子目录，也没有 .obj / .nsobj 文件）");
            GUI.EndScrollView();

            GUI.Label(new Rect(10f, 486f, 600f, 20f), "选中 .obj 会自动导入；.nsobj 是本插件的加密白模，也能直接导入。MTL/贴图需与 OBJ 同目录。");
            GUI.DragWindow(new Rect(0f, 0f, 620f, 20f));
        }

        // ------------------------------------------------------------------ 导入

        private sealed class MtlDef
        {
            /// <summary>材质名。</summary>
            internal string Name;
            /// <summary>漫反射颜色。</summary>
            internal Color Kd = new Color(0.8f, 0.8f, 0.8f, 1f);
            /// <summary>高光颜色。</summary>
            internal Color Ks = new Color(0.05f, 0.05f, 0.05f, 1f);
            /// <summary>高光锐度。</summary>
            internal float Ns = 20f;
            /// <summary>透明度。</summary>
            internal float Alpha = 1f;
            /// <summary>漫反射贴图路径。</summary>
            internal string MapKd;
            /// <summary>凹凸贴图路径。</summary>
            internal string MapBump;
            /// <summary>高光贴图路径。</summary>
            internal string MapKs;
        }

        private sealed class SubMesh
        {
            /// <summary>子网格使用的材质名。</summary>
            internal string Material;
            /// <summary>顶点列表。</summary>
            internal readonly List<Vector3> Verts = new List<Vector3>();
            /// <summary>法线列表。</summary>
            internal readonly List<Vector3> Normals = new List<Vector3>();
            /// <summary>UV 列表。</summary>
            internal readonly List<Vector2> Uvs = new List<Vector2>();
            /// <summary>三角形索引。</summary>
            internal readonly List<int> Tris = new List<int>();
            /// <summary>是否带法线数据。</summary>
            internal bool HasNormals = true;
            /// <summary>是否带 UV 数据。</summary>
            internal bool HasUvs = true;
        }

        private static void ImportFromPath(string path, bool show)
        {
            if (string.IsNullOrEmpty(path)) { _status = "OBJ 路径为空。"; return; }
            path = path.Trim();
            if (!path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(ModelCrypto.Extension, StringComparison.OrdinalIgnoreCase)) path += ".obj";
            if (!File.Exists(path)) { _status = "文件不存在：" + path; return; }

            Unload(false);

            List<SubMesh> subs;
            Dictionary<string, MtlDef> mtls;
            string mtlDir;
            LoadObj(path, out subs, out mtls, out mtlDir);
            if (subs == null || subs.Count == 0) { _status = "OBJ 里没有可导入的面。"; return; }

            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) { _status = "不在船坞里，无法显示彩模。"; return; }

            GameObject root = new GameObject(ModelRootName);
            _owned.Add(root);
            root.transform.position = bc.parent.position;
            root.transform.rotation = bc.parent.rotation;
            root.transform.localScale = bc.parent.lossyScale;
            _follow = bc.parent;

            float scale = _meters ? 1f / Mathf.Max(0.0001f, Game.DISTANCE_RATIO) : 1f;
            _subMeshCount = 0; _vertCount = 0; _triCount = 0;
            int texLoaded = 0, texMissing = 0;

            for (int s = 0; s < subs.Count; s++)
            {
                SubMesh sub = subs[s];
                if (sub.Verts.Count == 0 || sub.Tris.Count == 0) continue;
                if (_vertCount + sub.Verts.Count > MaxVertices)
                {
                    LogWarn("顶点数超过上限（" + MaxVertices + "），后续材质已跳过。");
                    break;
                }

                Mesh mesh = new Mesh();
                mesh.name = "colormodel_" + s;
                if (_vertCount + sub.Verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                Vector3[] vs = new Vector3[sub.Verts.Count];
                Vector2[] uvs = sub.HasUvs ? new Vector2[sub.Verts.Count] : null;
                Vector3[] ns = sub.HasNormals && _flipNormals ? new Vector3[sub.Verts.Count] : (sub.HasNormals ? new Vector3[sub.Verts.Count] : null);
                for (int i = 0; i < vs.Length; i++)
                {
                    Vector3 v = sub.Verts[i];
                    if (_blenderAxis) v = new Vector3(v.x, v.z, -v.y);
                    vs[i] = v * scale;
                    if (uvs != null) uvs[i] = sub.Uvs[i];
                    if (ns != null)
                    {
                        Vector3 n = sub.Normals[i];
                        if (_blenderAxis) n = new Vector3(n.x, n.z, -n.y);
                        ns[i] = _flipNormals ? -n.normalized : n.normalized;
                    }
                }
                mesh.vertices = vs;
                if (uvs != null) mesh.uv = uvs;
                if (ns != null) mesh.normals = ns;
                mesh.triangles = sub.Tris.ToArray();
                if (ns == null) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                _owned.Add(mesh);

                Material mat = BuildMaterial(mtls, sub.Material, mtlDir, ref texLoaded, ref texMissing);
                GameObject go = new GameObject("mat_" + Sanitize(sub.Material));
                go.transform.SetParent(root.transform, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                mr.receiveShadows = true;

                _subMeshCount++;
                _vertCount += vs.Length;
                _triCount += sub.Tris.Count / 3;
            }

            if (_subMeshCount == 0)
            {
                Cleanup(root);
                _status = "没有生成任何网格（可能是面索引非法）。";
                return;
            }

            _root = root;
            _sourceObj = path;
            if (_hideShip && show) HideShip(bc);

            _status = string.Format(CultureInfo.InvariantCulture,
                "已导入 {0}：材质 {1} / 顶点 {2} / 三角形 {3}，贴图 {4} 张{5}",
                Path.GetFileName(path), _subMeshCount, _vertCount, _triCount, texLoaded,
                texMissing > 0 ? ("（" + texMissing + " 张找不到）") : "");
            LogInfo(_status);
            Report(_status);
        }

        private static Material BuildMaterial(Dictionary<string, MtlDef> mtls, string name, string mtlDir,
            ref int texLoaded, ref int texMissing)
        {
            MtlDef def = null;
            if (!string.IsNullOrEmpty(name) && mtls != null) mtls.TryGetValue(name, out def);

            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            Material mat = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
            mat.name = "colormodel_" + (string.IsNullOrEmpty(name) ? "default" : name);
            _owned.Add(mat);

            if (def != null)
            {
                mat.color = new Color(def.Kd.r, def.Kd.g, def.Kd.b, Mathf.Clamp01(def.Alpha) * def.Kd.a);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", Mathf.Clamp01(Mathf.Sqrt(def.Ns / 1000f)));
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                if (mat.HasProperty("_Color"))
                    mat.SetColor("_Color", new Color(def.Kd.r, def.Kd.g, def.Kd.b, Mathf.Clamp01(def.Alpha)));
            }

            string texPath = null;
            if (def != null && !string.IsNullOrEmpty(def.MapKd))
            {
                texPath = ResolveTexture(def.MapKd, mtlDir);
                if (texPath == null) texMissing++;
            }
            if (texPath != null)
            {
                Texture2D tex = LoadTexture(texPath);
                if (tex != null)
                {
                    mat.mainTexture = tex;
                    texLoaded++;
                }
                else texMissing++;
            }
            return mat;
        }

        private static string ResolveTexture(string name, string dir)
        {
            if (string.IsNullOrEmpty(name)) return null;
            name = name.Trim().Trim('"');
            try
            {
                if (Path.IsPathRooted(name) && File.Exists(name)) return name;
                if (!string.IsNullOrEmpty(dir))
                {
                    string p = Path.Combine(dir, name);
                    if (File.Exists(p)) return p;
                    // MTL 里可能写的是 Windows 反斜杠路径
                    p = Path.Combine(dir, name.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(p)) return p;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static Texture2D LoadTexture(string path)
        {
            try
            {
                byte[] data = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.name = Path.GetFileName(path);
                if (!tex.LoadImage(data))
                {
                    LogWarn("贴图格式不支持（" + Path.GetExtension(path) + "）：" + Path.GetFileName(path));
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Bilinear;
                tex.Apply(false, true);
                _owned.Add(tex);
                return tex;
            }
            catch (Exception ex)
            {
                LogWarn("读贴图失败 " + Path.GetFileName(path) + "：" + ex.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ OBJ / MTL 解析

        private static void LoadObj(string path, out List<SubMesh> subs, out Dictionary<string, MtlDef> mtls, out string mtlDir)
        {
            subs = new List<SubMesh>();
            mtls = new Dictionary<string, MtlDef>(StringComparer.OrdinalIgnoreCase);
            mtlDir = Path.GetDirectoryName(path) ?? ".";

            List<Vector3> v = new List<Vector3>();
            List<Vector3> vn = new List<Vector3>();
            List<Vector2> vt = new List<Vector2>();
            Dictionary<string, SubMesh> map = new Dictionary<string, SubMesh>(StringComparer.OrdinalIgnoreCase);
            SubMesh cur = null;
            string curName = "";
            string mtlFile = null;

            string readError;
            string[] lines = ReadLines(path, out readError);
            if (readError != null) LogWarn("读取模型失败（" + Path.GetFileName(path) + "）：" + readError);
            char[] sep = new char[] { ' ', '\t' };
            for (int ln = 0; ln < lines.Length; ln++)
            {
                string line = lines[ln].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] p = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                switch (p[0])
                {
                    case "v":
                        if (p.Length >= 4) v.Add(new Vector3(PF(p[1]), PF(p[2]), PF(p[3])));
                        break;
                    case "vn":
                        if (p.Length >= 4) vn.Add(new Vector3(PF(p[1]), PF(p[2]), PF(p[3])));
                        break;
                    case "vt":
                        if (p.Length >= 3) vt.Add(new Vector2(PF(p[1]), PF(p[2])));
                        break;
                    case "usemtl":
                        curName = p.Length >= 2 ? p[1] : "";
                        if (!map.TryGetValue(curName, out cur)) { cur = new SubMesh(); cur.Material = curName; map[curName] = cur; subs.Add(cur); }
                        break;
                    case "mtllib":
                        if (p.Length >= 2 && mtlFile == null) mtlFile = line.Substring(line.IndexOf(' ') + 1).Trim();
                        break;
                    case "f":
                        if (p.Length < 4) break;
                        if (cur == null) { curName = ""; if (!map.TryGetValue(curName, out cur)) { cur = new SubMesh(); cur.Material = curName; map[curName] = cur; subs.Add(cur); } }
                        AppendFace(p, v, vn, vt, cur);
                        break;
                }
            }

            if (mtlFile != null)
            {
                string mtlPath = Path.Combine(mtlDir, mtlFile);
                if (!File.Exists(mtlPath)) mtlPath = Path.Combine(mtlDir, Path.GetFileName(mtlFile));
                if (mtlFile.IndexOf('/') >= 0 || mtlFile.IndexOf('\\') >= 0)
                {
                    string dir = Path.GetDirectoryName(mtlFile);
                    string file = Path.GetFileName(mtlFile);
                    if (!string.IsNullOrEmpty(dir)) mtlPath = Path.Combine(mtlDir, dir, file);
                }
                if (File.Exists(mtlPath)) LoadMtl(mtlPath, mtls);
                else LogWarn("MTL 文件不存在：" + mtlFile);
            }
        }

        private static void AppendFace(string[] p, List<Vector3> v, List<Vector3> vn, List<Vector2> vt, SubMesh sub)
        {
            int n = p.Length - 1;
            if (n < 3) return;
            for (int k = 1; k + 2 <= n; k++)
            {
                // 扇形三角化（多边形）
                AddVertex(p[1], v, vn, vt, sub);
                AddVertex(p[k + 1], v, vn, vt, sub);
                AddVertex(p[k + 2], v, vn, vt, sub);
            }
        }

        private static void AddVertex(string token, List<Vector3> v, List<Vector3> vn, List<Vector2> vt, SubMesh sub)
        {
            string[] parts = token.Split('/');
            int vi = ParseIndex(parts.Length > 0 ? parts[0] : "0", v.Count);
            int ti = parts.Length > 1 ? ParseIndex(parts[1], vt.Count) : -1;
            int ni = parts.Length > 2 ? ParseIndex(parts[2], vn.Count) : -1;

            Vector3 pos = vi >= 0 && vi < v.Count ? v[vi] : Vector3.zero;
            sub.Verts.Add(pos);
            if (ti >= 0 && ti < vt.Count) sub.Uvs.Add(vt[ti]); else { sub.Uvs.Add(Vector2.zero); sub.HasUvs = false; }
            if (ni >= 0 && ni < vn.Count) sub.Normals.Add(vn[ni]); else { sub.Normals.Add(Vector3.up); sub.HasNormals = false; }
            sub.Tris.Add(sub.Verts.Count - 1);
        }

        private static int ParseIndex(string s, int count)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            int idx;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) return -1;
            if (idx > 0) return idx - 1;
            if (idx < 0) return count + idx;
            return -1;
        }

        private static void LoadMtl(string path, Dictionary<string, MtlDef> mtls)
        {
            MtlDef cur = null;
            char[] sep = new char[] { ' ', '\t' };
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] p = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                switch (p[0])
                {
                    case "newmtl":
                        cur = new MtlDef();
                        cur.Name = p.Length >= 2 ? p[1] : "";
                        mtls[cur.Name] = cur;
                        break;
                    case "Kd":
                        if (cur != null && p.Length >= 4) cur.Kd = new Color(PF(p[1]), PF(p[2]), PF(p[3]), 1f);
                        break;
                    case "Ks":
                        if (cur != null && p.Length >= 4) cur.Ks = new Color(PF(p[1]), PF(p[2]), PF(p[3]), 1f);
                        break;
                    case "Ns":
                        if (cur != null && p.Length >= 2) cur.Ns = PF(p[1]);
                        break;
                    case "d":
                        if (cur != null && p.Length >= 2) cur.Alpha = PF(p[1]);
                        break;
                    case "Tr":
                        if (cur != null && p.Length >= 2) cur.Alpha = 1f - PF(p[1]);
                        break;
                    case "map_Kd":
                        if (cur != null) cur.MapKd = TailName(line, "map_Kd");
                        break;
                    case "map_Ks":
                        if (cur != null) cur.MapKs = TailName(line, "map_Ks");
                        break;
                    case "map_Bump":
                    case "bump":
                    case "map_bump":
                        if (cur != null) cur.MapBump = TailName(line, "map_Bump");
                        break;
                }
            }
        }

        private static string TailName(string line, string key)
        {
            string rest = line.Substring(key.Length).Trim();
            if (rest.Length == 0) return null;
            // 去掉 -bm 0.1 之类的选项
            string[] p = rest.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < p.Length; i++)
            {
                if (p[i].StartsWith("-")) { i++; continue; }
                return p[i];
            }
            return null;
        }

        private static float PF(string s)
        {
            float f;
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : 0f;
        }

        // ------------------------------------------------------------------ 显示 / 卸载

        private static void HideShip(Builder_Camera bc)
        {
            if (_shipHidden || bc == null || bc.parent == null) return;
            _hidden.Clear();
            MeshRenderer[] all = bc.parent.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer mr = all[i];
                if (mr == null || !mr.enabled) continue;
                _hidden.Add(mr);
                mr.enabled = false;
            }
            _shipHidden = true;
            LogInfo("已隐藏原船体渲染 " + _hidden.Count + " 个");
        }

        private static void RestoreShip()
        {
            for (int i = 0; i < _hidden.Count; i++)
            {
                if (_hidden[i] != null) _hidden[i].enabled = true;
            }
            _hidden.Clear();
            _shipHidden = false;
        }

        private static void Unload(bool restoreShip)
        {
            if (_shipHidden) RestoreShip();
            if (_root != null) DestroyObject(_root);
            for (int i = 0; i < _owned.Count; i++)
            {
                if (_owned[i] != null) DestroyObject(_owned[i]);
            }
            _owned.Clear();
            _root = null;
            _follow = null;
            _sourceObj = null;
            _subMeshCount = 0; _vertCount = 0; _triCount = 0;
            _shipHidden = false;
            if (restoreShip) _status = "彩模已卸载，原船体已恢复。";
        }

        private static void Cleanup(GameObject root)
        {
            if (root != null) DestroyObject(root);
            for (int i = 0; i < _owned.Count; i++)
            {
                if (_owned[i] != null) DestroyObject(_owned[i]);
            }
            _owned.Clear();
        }

        private static void DestroyObject(UnityEngine.Object o)
        {
            try
            {
                if (o == null) return;
                if (o is GameObject) UnityEngine.Object.Destroy((GameObject)o);
                else UnityEngine.Object.Destroy(o);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ 额外存档

        /// <summary>保存舰船时调用：把彩模资产复制到额外存档目录，并写入 &lt;coloredModel&gt; 元素。</summary>
        internal static void WriteExtra(XmlDocument doc, XmlElement root, string extraPath)
        {
            if (!HasModel || doc == null || root == null || string.IsNullOrEmpty(extraPath)) return;
            try
            {
                string extraDir = Path.GetDirectoryName(extraPath) ?? ".";
                string shipName = Path.GetFileNameWithoutExtension(extraPath);
                string targetDir = Path.Combine(extraDir, shipName + FilesSuffix, FolderName);
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                string relModel = CopyModelAssets(_sourceObj, targetDir);

                XmlElement e = doc.CreateElement("coloredModel");
                e.SetAttribute("file", (shipName + FilesSuffix + "\\" + FolderName + "\\" + (relModel ?? FileName)).Replace('/', '\\'));
                e.SetAttribute("source", Path.GetFileName(_sourceObj));
                e.SetAttribute("meters", _meters ? "1" : "0");
                e.SetAttribute("axis", _blenderAxis ? "blender" : "direct");
                e.SetAttribute("flip", _flipNormals ? "1" : "0");
                e.SetAttribute("hideShip", _hideShip ? "1" : "0");
                e.SetAttribute("submeshes", _subMeshCount.ToString(CultureInfo.InvariantCulture));
                e.SetAttribute("verts", _vertCount.ToString(CultureInfo.InvariantCulture));
                e.SetAttribute("tris", _triCount.ToString(CultureInfo.InvariantCulture));
                root.AppendChild(e);
                LogInfo("彩模已写入额外存档：" + targetDir);
            }
            catch (Exception ex)
            {
                LogWarn("写入彩模额外存档失败: " + ex.Message);
            }
        }

        /// <summary>读取舰船后调用：按额外存档恢复彩模。</summary>
        internal static void ReadExtra(Builder_Camera bc, string extraPath, XmlNode root)
        {
            if (bc == null || string.IsNullOrEmpty(extraPath) || root == null) return;
            try
            {
                XmlElement e = null;
                foreach (XmlNode n in root.ChildNodes)
                {
                    XmlElement x = n as XmlElement;
                    if (x != null && x.Name == "coloredModel") { e = x; break; }
                }
                if (e == null) return;

                string rel = e.GetAttribute("file");
                if (string.IsNullOrEmpty(rel)) return;
                string extraDir = Path.GetDirectoryName(extraPath) ?? ".";
                string objPath = Path.Combine(extraDir, rel.Replace('\\', Path.DirectorySeparatorChar));
                if (!File.Exists(objPath))
                {
                    // 兼容只记了文件名的情况
                    objPath = Path.Combine(extraDir, Path.GetFileName(rel));
                }
                if (!File.Exists(objPath))
                {
                    LogWarn("额外存档里有彩模记录，但找不到文件：" + rel);
                    _status = "额外存档里有彩模记录，但找不到 " + rel;
                    return;
                }

                _meters = e.GetAttribute("meters") != "0";
                _blenderAxis = e.GetAttribute("axis") != "direct";
                _flipNormals = e.GetAttribute("flip") == "1";
                _hideShip = e.GetAttribute("hideShip") != "0";
                _objPath = objPath;
                _movedFilesDir = Path.GetDirectoryName(objPath);
                ImportFromPath(objPath, true);
                LogInfo("已按额外存档加载彩模：" + Path.GetFileName(objPath));
            }
            catch (Exception ex)
            {
                LogWarn("读取彩模额外存档失败: " + ex.Message);
            }
        }

        /// <summary>复制 OBJ、MTL、MTL 里引用到的贴图到目标目录，返回 OBJ 文件名。</summary>
        private static string CopyModelAssets(string objPath, string targetDir)
        {
            bool encSrc = ModelCrypto.IsEncryptedFile(objPath);
            string objName = encSrc ? (Path.GetFileNameWithoutExtension(FileName) + ModelCrypto.Extension) : FileName;
            CopyFile(objPath, Path.Combine(targetDir, objName));

            string srcDir = Path.GetDirectoryName(objPath) ?? ".";
            string mtlName = null;
            List<string> texs = new List<string>();
            try
            {
                string err;
                string[] lines = ReadLines(objPath, out err);
                if (err != null) LogWarn("解析额外存档里的模型失败：" + err);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("mtllib ", StringComparison.OrdinalIgnoreCase)) { mtlName = line.Substring(7).Trim(); break; }
                }
            }
            catch (Exception) { }

            if (!string.IsNullOrEmpty(mtlName))
            {
                string mtlSrc = Path.Combine(srcDir, mtlName);
                if (!File.Exists(mtlSrc)) mtlSrc = Path.Combine(srcDir, Path.GetFileName(mtlName));
                if (File.Exists(mtlSrc))
                {
                    CopyFile(mtlSrc, Path.Combine(targetDir, Path.GetFileName(mtlName)));
                    try
                    {
                        string[] ml = File.ReadAllLines(mtlSrc);
                        for (int i = 0; i < ml.Length; i++)
                        {
                            string line = ml[i].Trim();
                            string lower = line.ToLowerInvariant();
                            if (!lower.StartsWith("map_") && !lower.StartsWith("bump ") && !lower.StartsWith("bump\t")) continue;
                            string name = TailName(line, line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0]);
                            if (string.IsNullOrEmpty(name)) continue;
                            string full = ResolveTexture(name, srcDir);
                            if (full != null) texs.Add(full);
                        }
                    }
                    catch (Exception) { }
                }
            }

            for (int i = 0; i < texs.Count; i++)
            {
                try
                {
                    string name = Path.GetFileName(texs[i]);
                    if (string.IsNullOrEmpty(name)) continue;
                    string dst = Path.Combine(targetDir, name);
                    if (!File.Exists(dst)) CopyFile(texs[i], dst);
                }
                catch (Exception ex) { LogWarn("复制贴图失败: " + ex.Message); }
            }
            return objName;
        }

        /// <summary>读文本（自动识别 .nsobj 加密模型，加密文件解密后再按行返回）。</summary>
        private static string[] ReadLines(string path, out string error)
        {
            error = null;
            try
            {
                if (ModelCrypto.IsEncryptedFile(path)) return ModelCrypto.ReadAllLines(path, out error);
                return File.ReadAllLines(path);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return new string[0];
            }
        }
        private static void CopyFile(string src, string dst)
        {
            try
            {
                if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) return;
                File.Copy(src, dst, true);
            }
            catch (Exception ex) { LogWarn("复制失败 " + Path.GetFileName(src) + "：" + ex.Message); }
        }

        // ------------------------------------------------------------------ 工具

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "default";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "default";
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