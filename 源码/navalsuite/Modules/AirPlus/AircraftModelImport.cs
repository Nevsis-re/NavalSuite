using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 飞机机身 / 弹药模型拆分导入（纯插件侧，零游戏源码修改）。
    ///
    /// 功能：
    ///   1) 机身模型：把用户选中的 OBJ（+MTL+贴图）复制进
    ///      `&lt;TableDir&gt;\models\&lt;飞机零件ID&gt;\`，规范化成 airframe.obj / airframe.mtl；
    ///      运行时在 Aircraft_Rts 下挂子物体「NavalSuite 机身模型」，并隐藏原机身的 MeshRenderer
    ///      （挂点武器子物体保留，不影响原版弹药外观逻辑）。
    ///   2) 弹药模型：把武器 OBJ 复制进 `&lt;TableDir&gt;\models\weapons\weapon_&lt;弹药ID&gt;\`，
    ///      按 ExtraSave.LoadoutOf(ac) 的挂载表给每个 airWeapons[i] 的 GameObject 挂
    ///      子物体「NavalSuite 弹药模型」，并隐藏该挂点原来的 MeshRenderer。
    ///   3) 配置 `&lt;TableDir&gt;\models.txt`（UTF-8）：
    ///        aircraft.&lt;飞机零件ID&gt;.airframe = &lt;目录，绝对或相对 TableDir&gt;
    ///        aircraft.&lt;飞机零件ID&gt; = &lt;目录&gt;          # 简写，等同 airframe
    ///        weapon.&lt;弹药ID&gt; = &lt;目录&gt;                # 全局弹药模型（同弹药多机共用）
    ///        aircraft.&lt;飞机零件ID&gt;.weapon.&lt;弹药ID&gt; = &lt;目录&gt;   # 兼容写法，等价 weapon.&lt;弹药ID&gt;
    ///        aircraft.&lt;飞机零件ID&gt;.axis = direct|blender     # 默认 direct（OBJ 坐标原样用）
    ///        aircraft.&lt;飞机零件ID&gt;.flip = 0|1                # 默认 0，渲染朝内时改 1
    ///        aircraft.&lt;飞机零件ID&gt;.yaw = &lt;度&gt;               # 默认 0
    ///        aircraft.&lt;飞机零件ID&gt;.scale = &lt;倍数&gt;            # 默认 0 = 按原机包围盒自动拟合
    ///        weapon.&lt;弹药ID&gt;.axis / .flip / .yaw / .scale    # 同上（弹药）
    ///      导入时会把源模型复制到 models 目录并把配置值改写成相对 TableDir 的路径。
    ///   4) 自动应用：Aircraft_Rts.Awake 的 Harmony Postfix 入队，Tick 每帧最多处理 2 架；
    ///      另提供 Apply / ApplyAll / RefreshAll 供面板与其它模块调用。
    ///
    /// 说明：
    ///   - 不支持 FBX / GLTF，只支持 OBJ + MTL + 贴图（jpg/png/tga 等 Unity 能 LoadImage 的格式）。
    ///   - 解析失败只警告、不抛异常；单个模型 > 200 万顶点直接跳过。
    ///   - 模型网格/材质/贴图按 ModelAsset 引用计数共享，最后一架飞机销毁时释放。
    ///
    /// 接线（Lead 负责，本文件不修改任何已有文件）：
    ///   Bootstrap\Plugin.cs Awake 的 Safe(...) 列表里加 AircraftModelImport.Init()；
    ///   Update 的 Safe(...) 列表里加 AircraftModelImport.Tick()；
    ///   OnGUI 的 Safe(...) 列表里加 AircraftModelImport.DrawGui()。
    /// </summary>
    internal static class AircraftModelImport
    {
        /// <summary>日志前缀。</summary>
        internal const string LogTag = "[飞机模型] ";
        private const string AirframeChildName = "NavalSuite 机身模型";
        private const string WeaponChildName = "NavalSuite 弹药模型";

        private const int WindowId = 19532;
        private const int BrowserId = 19533;

        // ------------------------------------------------------------------ 配置模型

        /// <summary>models.txt 里的一条映射（机身或某个弹药的模型目录 + 可选朝向/缩放参数）。</summary>
        private sealed class ModelEntry
        {
            /// <summary>模型目录或 OBJ 文件路径。</summary>
            internal string Dir;          // 配置值：目录（绝对或相对 TableDir），也允许直接写 .obj 文件
            /// <summary>是否按 Blender 坐标轴转换。</summary>
            internal bool BlenderAxis;    // 坐标转换：v -> (x, z, -y)
            /// <summary>是否翻转三角形绕序。</summary>
            internal bool FlipWinding;    // 三角形换向（模型朝内时用）
            /// <summary>绕 Y 轴旋转角度。</summary>
            internal float Yaw;           // 绕 Y 轴旋转（度）
            /// <summary>固定缩放，小于等于 0 时自动拟合。</summary>
            internal float Scale;         // > 0 时固定缩放；<= 0 时自动拟合
        }

        private static readonly Dictionary<string, ModelEntry> Airframes =
            new Dictionary<string, ModelEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ModelEntry> Weapons =
            new Dictionary<string, ModelEntry>(StringComparer.OrdinalIgnoreCase);

        private static string _configPath;
        private static bool _initialized;

        // ------------------------------------------------------------------ 运行时状态

        private sealed class HiddenRenderer
        {
            /// <summary>被隐藏的渲染器。</summary>
            internal Renderer Renderer;
            /// <summary>隐藏前的启用状态。</summary>
            internal bool WasEnabled;
        }

        private sealed class AppliedState
        {
            /// <summary>飞机组件。</summary>
            internal Aircraft_Rts Aircraft;
            /// <summary>机身零件 ID。</summary>
            internal string AirframeId;
            /// <summary>机身物体。</summary>
            internal GameObject AirframeGo;
            /// <summary>机身被隐藏的渲染器。</summary>
            internal readonly List<HiddenRenderer> AirframeHidden = new List<HiddenRenderer>();
            /// <summary>挂点武器物体。</summary>
            internal readonly Dictionary<int, GameObject> WeaponGos = new Dictionary<int, GameObject>();
            /// <summary>挂点被隐藏的渲染器。</summary>
            internal readonly Dictionary<int, List<HiddenRenderer>> WeaponHidden =
                new Dictionary<int, List<HiddenRenderer>>();
            /// <summary>已加载的模型资源。</summary>
            internal readonly List<ModelAsset> Assets = new List<ModelAsset>();
            /// <summary>当前挂载签名。</summary>
            internal string Signature;
        }

        private sealed class PendingPlane
        {
            /// <summary>等待处理的飞机。</summary>
            internal Aircraft_Rts Aircraft;
            /// <summary>首次发现时间。</summary>
            internal float FirstSeen;
            /// <summary>重试次数。</summary>
            internal int Retries;
        }

        private static readonly Dictionary<Aircraft_Rts, AppliedState> States =
            new Dictionary<Aircraft_Rts, AppliedState>();
        private static readonly List<PendingPlane> Queue = new List<PendingPlane>();
        private static readonly HashSet<Aircraft_Rts> QueuedSet = new HashSet<Aircraft_Rts>();
        private static int _frame;

        // ------------------------------------------------------------------ 面板状态

        private static bool _open;
        private static Rect _rect = new Rect(300f, 30f, 860f, 780f);
        private static Font _font;
        private static bool _fontTried;
        private static string _status = "";
        private static readonly HashSet<string> LoggedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private sealed class PlaneInfo
        {
            /// <summary>机型 ID。</summary>
            internal string Id;
            /// <summary>机型名称。</summary>
            internal string Name;
        }

        private sealed class AmmoInfo
        {
            /// <summary>弹药 ID。</summary>
            internal string Id;
            /// <summary>弹药显示名。</summary>
            internal string Label;
        }

        private static List<PlaneInfo> _planes;
        private static float _planesTime;
        private static List<AmmoInfo> _ammos;
        private static float _ammosTime;

        private static string _planeSearch = "";
        private static string _ammoSearch = "";
        private static string _selectedPlane = "";
        private static string _selectedAmmo = "";
        private static string _airframeSource = "";
        private static string _weaponSource = "";
        private static Vector2 _planeScroll;
        private static Vector2 _ammoScroll;

        private static bool _browserOpen;
        private static int _browserTarget; // 0 = 机身, 1 = 弹药
        private static string _browseDir = "";
        private static Vector2 _browseScroll;
        private static List<string> _browseDirs = new List<string>();
        private static List<string> _browseFiles = new List<string>();

        private const int OpNone = 0;
        private const int OpImportAirframe = 1;
        private const int OpImportWeapon = 2;
        private const int OpClearAirframe = 3;
        private const int OpClearWeapon = 4;
        private const int OpApplyAll = 5;
        private const int OpReloadConfig = 6;
        private static int _pendingOp = OpNone;
        private static string _pendingArg1;
        private static string _pendingArg2;

        // ================================================================== 生命周期

        /// <summary>初始化：确保目录、读取 models.txt（插件 Awake 时调用一次即可）。</summary>
        internal static void Init()
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                string tableDir = Suite.TableDir;
                if (!string.IsNullOrEmpty(tableDir))
                {
                    Directory.CreateDirectory(tableDir);
                    Directory.CreateDirectory(Path.Combine(tableDir, "models"));
                    _configPath = Path.Combine(tableDir, "models.txt");
                }
                else
                {
                    _configPath = Path.Combine(".", "models.txt");
                }
                LoadConfig();
                Info("初始化完成：机身模型 " + Airframes.Count + " 条，弹药模型 " + Weapons.Count + " 条");
            }
            catch (Exception ex)
            {
                Warn("初始化失败：" + ex.Message);
            }
        }

        /// <summary>每帧调用：处理待应用队列、补隐藏被游戏重新打开的渲染器、检测挂载变化。</summary>
        /// <summary>船坞工具面板用：打开模型导入面板（与 F7 等价）。</summary>
        internal static void OpenWindow()
        {
            _open = true;
        }

        /// <summary>每帧处理待办操作与队列。</summary>
        internal static void Tick()
        {
            try
            {
                if (!_initialized) Init();
                _frame++;
                RunPendingOp();
                ProcessQueue();
                if (_frame % 20 == 0) EnforceHidden();
                if (_frame % 30 == 0) CheckLoadoutChanges();
            }
            catch (Exception ex)
            {
                Warn("Tick 异常：" + ex.Message);
            }
        }

        /// <summary>F12 面板（只在船坞里显示）。由 Bootstrap\Plugin.cs 的 OnGUI Safe 列表调用。</summary>
        internal static void DrawGui()
        {
            try
            {
                Builder_Camera bc = Builder_Camera.instance;
                if (bc == null || bc.parent == null)
                {
                    if (_open) _open = false;
                    if (_browserOpen) _browserOpen = false;
                    return;
                }

                Event e = Event.current;
                if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F7
                    && !e.control && !e.alt)
                {
                    _open = !_open;
                    if (!_open) _browserOpen = false;
                    e.Use();
                }
                if (!_open) return;
            if (NavalSuite.DockModal.Open()) return;

                EnsureFont();
                GUISkin oldSkin = GUI.skin;
                GUI.skin = NavalSuite.VanillaSkin.Skin;
                try
                {
                    EnsureLists();
                    _rect = GUI.Window(WindowId, _rect, DrawMainWindow, "飞机模型导入（机身 / 弹药拆分 · F7）");
                    if (_browserOpen) DrawBrowserWindow();
                }
                finally
                {
                    GUI.skin = oldSkin;
                }
            }
            catch (Exception ex)
            {
                Warn("面板绘制异常：" + ex.Message);
            }
        }

        // ================================================================== 自动应用队列

        /// <summary>Aircraft_Rts.Awake Postfix 调用：新飞机入队，等模型/挂载就绪后应用。</summary>
        internal static void OnPlaneAwake(Aircraft_Rts ac)
        {
            try
            {
                if (ac == null) return;
                if (!_initialized) Init();
                QueueReapply(ac);
            }
            catch (Exception ex)
            {
                Warn("排队应用模型失败：" + ex.Message);
            }
        }

        /// <summary>Aircraft_Rts.OnDestroy Postfix 调用：释放模型资产，避免泄漏。</summary>
        internal static void OnPlaneDestroyed(Aircraft_Rts ac)
        {
            try
            {
                if (ac == null) return;
                ClearState(ac);
            }
            catch (Exception ex)
            {
                Warn("销毁时清理模型失败：" + ex.Message);
            }
        }

        private static void QueueReapply(Aircraft_Rts ac)
        {
            if (ac == null) return;
            if (!QueuedSet.Add(ac)) return;
            Queue.Add(new PendingPlane { Aircraft = ac, FirstSeen = Time.time });
        }

        private static void ProcessQueue()
        {
            int processed = 0;
            while (processed < 2 && Queue.Count > 0)
            {
                PendingPlane p = Queue[0];
                Queue.RemoveAt(0);
                processed++;

                Aircraft_Rts ac = p.Aircraft;
                if (ac == null)
                {
                    QueuedSet.Remove(ac);
                    continue;
                }
                if (!QueuedSet.Remove(ac)) continue;

                // Awake 时 airWeapons 可能还没初始化：等最多 3 秒再强行应用（无挂载的飞机直接应用）
                bool ready = ac.airWeapons != null;
                if (!ready && p.Retries < 240 && Time.time - p.FirstSeen < 3f)
                {
                    p.Retries++;
                    Queue.Add(p);
                    QueuedSet.Add(ac);
                    continue;
                }
                Apply(ac);
            }
        }

        // ================================================================== 应用 / 清理

        /// <summary>对单架飞机应用机身与弹药模型（幂等：先清掉上一次挂的东西）。</summary>
        internal static void Apply(Aircraft_Rts ac)
        {
            if (ac == null) return;
            QueuedSet.Remove(ac);
            AppliedState st = null;
            try
            {
                ClearState(ac);

                st = new AppliedState();
                st.Aircraft = ac;
                st.AirframeId = ResolveAircraftId(ac);
                States[ac] = st;

                ModelEntry airEntry = FindAirframe(st.AirframeId);
                if (airEntry != null) ApplyAirframe(ac, st, airEntry);

                Dictionary<int, string> loadout = null;
                try
                {
                    loadout = ExtraSave.LoadoutOf(ac);
                }
                catch (Exception ex)
                {
                    Warn("读取挂载表失败：" + ex.Message);
                }
                if (loadout != null) ApplyWeapons(ac, st, loadout);
                st.Signature = BuildSignature(loadout);
            }
            catch (Exception ex)
            {
                Warn("应用模型失败（" + SafePlaneName(ac) + "）：" + ex.Message);
                ClearState(ac);
            }
        }

        /// <summary>对当前船（或当前场景）所有飞机应用模型。</summary>
        internal static void ApplyAll()
        {
            try
            {
                List<Aircraft_Rts> planes = AllPlanes();
                int applied = 0;
                for (int i = 0; i < planes.Count; i++)
                {
                    Aircraft_Rts ac = planes[i];
                    if (ac == null) continue;
                    Apply(ac);
                    applied++;
                }
                SetStatus("已对 " + applied + " 架飞机应用模型");
                Info("已对 " + applied + " 架飞机应用模型");
            }
            catch (Exception ex)
            {
                Warn("ApplyAll 失败：" + ex.Message);
            }
        }

        /// <summary>清掉所有已应用模型，清空模型缓存，重新读 models.txt，再重新应用。</summary>
        internal static void RefreshAll()
        {
            try
            {
                List<Aircraft_Rts> keys = new List<Aircraft_Rts>(States.Keys);
                for (int i = 0; i < keys.Count; i++) ClearState(keys[i]);
                ObjMiniLoader.ResetCache();
                LoadConfig();
                ApplyAll();
                SetStatus("已重载全部模型（机身 " + Airframes.Count + " 条 / 弹药 " + Weapons.Count + " 条）");
                Info("已重载全部模型");
            }
            catch (Exception ex)
            {
                Warn("RefreshAll 失败：" + ex.Message);
            }
        }

        private static void ClearState(Aircraft_Rts ac)
        {
            if (ac == null)
            {
                // 飞机已被 Unity 销毁（fake null）：按引用遍历清掉对应状态，释放共享资产
                try
                {
                    List<Aircraft_Rts> keys = new List<Aircraft_Rts>(States.Keys);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        Aircraft_Rts k = keys[i];
                        if (k == null)
                        {
                            AppliedState dead;
                            if (States.TryGetValue(k, out dead))
                            {
                                States.Remove(k);
                                ReleaseState(dead);
                            }
                        }
                    }
                }
                catch (Exception) { }
                return;
            }

            AppliedState st;
            if (!States.TryGetValue(ac, out st) || st == null) return;
            States.Remove(ac);
            QueuedSet.Remove(ac);
            ReleaseState(st);
        }

        private static void ReleaseState(AppliedState st)
        {
            if (st == null) return;
            try
            {
                RestoreRenderers(st.AirframeHidden);
                foreach (KeyValuePair<int, List<HiddenRenderer>> kv in st.WeaponHidden)
                    RestoreRenderers(kv.Value);
            }
            catch (Exception) { }

            DestroyGo(st.AirframeGo);
            foreach (KeyValuePair<int, GameObject> kv in st.WeaponGos) DestroyGo(kv.Value);

            for (int i = 0; i < st.Assets.Count; i++)
            {
                try { ObjMiniLoader.Release(st.Assets[i]); }
                catch (Exception) { }
            }
        }

        private static void ApplyAirframe(Aircraft_Rts ac, AppliedState st, ModelEntry entry)
        {
            string dir = ResolveDir(entry.Dir);
            string obj = FindModelObj(dir, "airframe.obj");
            if (obj == null)
            {
                Warn("飞机 " + st.AirframeId + " 配置了机身模型，但目录里找不到 OBJ：" + (dir ?? "(空)"));
                return;
            }

            ModelAsset asset = ObjMiniLoader.Acquire(obj, entry.BlenderAxis, entry.FlipWinding);
            if (asset == null)
            {
                Warn("加载机身模型失败：" + ObjMiniLoader.LastError);
                return;
            }
            st.Assets.Add(asset);

            Bounds orig;
            List<Renderer> originals = CollectRenderers(ac.gameObject, true, out orig);
            HideRenderers(originals, st.AirframeHidden);

            float scale;
            st.AirframeGo = CreateModelObject(ac.transform, AirframeChildName, asset, orig, entry, out scale);
            if (LoggedIds.Add(st.AirframeId ?? ""))
            {
                Info("飞机 " + st.AirframeId + " 机身模型已应用（缩放 "
                     + scale.ToString("0.###", CultureInfo.InvariantCulture)
                     + "，隐藏原渲染器 " + originals.Count + " 个）");
            }
        }

        private static void ApplyWeapons(Aircraft_Rts ac, AppliedState st, Dictionary<int, string> loadout)
        {
            AirWeapon[] weapons = ac.airWeapons;
            if (weapons == null || loadout == null) return;

            for (int i = 0; i < weapons.Length; i++)
            {
                AirWeapon aw = weapons[i];
                if (aw == null) continue;
                string ammoId;
                if (!loadout.TryGetValue(i, out ammoId) || string.IsNullOrEmpty(ammoId)) continue;

                ModelEntry entry = FindWeapon(ammoId);
                if (entry == null) continue;

                string dir = ResolveDir(entry.Dir);
                string baseName = "weapon_" + SanitizeName(ammoId);
                string obj = FindModelObj(dir, baseName + ".obj");
                if (obj == null)
                {
                    Warn("弹药 " + ammoId + " 配置了模型，但目录里找不到 OBJ：" + (dir ?? "(空)"));
                    continue;
                }

                ModelAsset asset = ObjMiniLoader.Acquire(obj, entry.BlenderAxis, entry.FlipWinding);
                if (asset == null)
                {
                    Warn("加载弹药模型失败（" + ammoId + "）：" + ObjMiniLoader.LastError);
                    continue;
                }
                st.Assets.Add(asset);

                Bounds orig;
                List<Renderer> originals = CollectRenderers(aw.gameObject, false, out orig);
                st.WeaponHidden[i] = new List<HiddenRenderer>();
                HideRenderers(originals, st.WeaponHidden[i]);

                float scale;
                st.WeaponGos[i] = CreateModelObject(aw.transform, WeaponChildName, asset, orig, entry, out scale);
            }
        }

        // ================================================================== 模型子物体

        /// <summary>在 parent 下创建模型子物体并按原视觉包围盒自动拟合位置/缩放。</summary>
        private static GameObject CreateModelObject(Transform parent, string name, ModelAsset asset,
            Bounds worldOrig, ModelEntry entry, out float scale)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);

            float parentScale = AvgScale(parent.lossyScale);
            float modelMax = MaxDim(asset.Bounds.size);
            bool origValid = worldOrig.size.sqrMagnitude > 1e-10f;

            if (entry.Scale > 0f) scale = entry.Scale;
            else if (origValid && modelMax > 1e-6f)
                scale = MaxDim(worldOrig.size) / modelMax / parentScale;
            else
                scale = 1f;

            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f) scale = 1f;

            Quaternion rot = Quaternion.Euler(0f, entry.Yaw, 0f);
            go.transform.localRotation = rot;
            go.transform.localScale = new Vector3(scale, scale, scale);

            Vector3 localCenter = origValid ? parent.InverseTransformPoint(worldOrig.center) : Vector3.zero;
            go.transform.localPosition = localCenter - rot * (asset.Bounds.center * scale);

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = asset.Mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = asset.Materials;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = false;
            return go;
        }

        /// <summary>收集物体（不含本插件的子物体、可选排除挂点武器子树）的渲染器与合并后的世界包围盒。</summary>
        private static List<Renderer> CollectRenderers(GameObject root, bool excludeWeapons, out Bounds bounds)
        {
            bounds = new Bounds(Vector3.zero, Vector3.zero);
            List<Renderer> list = new List<Renderer>();
            if (root == null) return list;

            Renderer[] all = root.GetComponentsInChildren<Renderer>(true);
            bool first = true;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null) continue;
                if (IsOurChild(r.transform)) continue;
                if (excludeWeapons && r.GetComponentInParent<AirWeapon>() != null) continue;

                Bounds b;
                if (!TryGetBounds(r, out b)) continue;
                if (b.size.sqrMagnitude <= 1e-12f) continue;
                if (first) { bounds = b; first = false; }
                else bounds.Encapsulate(b);
                list.Add(r);
            }
            return list;
        }

        private static bool IsOurChild(Transform t)
        {
            Transform cur = t;
            for (int guard = 0; cur != null && guard < 64; guard++)
            {
                if (cur.name == AirframeChildName || cur.name == WeaponChildName) return true;
                cur = cur.parent;
            }
            return false;
        }

        private static bool TryGetBounds(Renderer r, out Bounds b)
        {
            try
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    b = TransformBounds(mf.sharedMesh.bounds, mf.transform);
                    return true;
                }
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                if (smr != null && smr.sharedMesh != null)
                {
                    b = TransformBounds(smr.sharedMesh.bounds, smr.transform);
                    return true;
                }
                b = r.bounds;
                return b.size.sqrMagnitude > 1e-12f;
            }
            catch (Exception)
            {
                b = new Bounds(Vector3.zero, Vector3.zero);
                return false;
            }
        }

        private static Bounds TransformBounds(Bounds local, Transform t)
        {
            Vector3 c = local.center;
            Vector3 e = local.extents;
            Vector3 p0 = t.TransformPoint(c + new Vector3(-e.x, -e.y, -e.z));
            Bounds b = new Bounds(p0, Vector3.zero);
            b.Encapsulate(t.TransformPoint(c + new Vector3(-e.x, -e.y, e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(-e.x, e.y, -e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(-e.x, e.y, e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(e.x, -e.y, -e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(e.x, -e.y, e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(e.x, e.y, -e.z)));
            b.Encapsulate(t.TransformPoint(c + new Vector3(e.x, e.y, e.z)));
            return b;
        }

        private static void HideRenderers(List<Renderer> list, List<HiddenRenderer> hidden)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                Renderer r = list[i];
                if (r == null) continue;
                hidden.Add(new HiddenRenderer { Renderer = r, WasEnabled = r.enabled });
                r.enabled = false;
            }
        }

        private static void RestoreRenderers(List<HiddenRenderer> hidden)
        {
            if (hidden == null) return;
            for (int i = 0; i < hidden.Count; i++)
            {
                HiddenRenderer h = hidden[i];
                if (h == null || h.Renderer == null) continue;
                try { h.Renderer.enabled = h.WasEnabled; }
                catch (Exception) { }
            }
        }

        /// <summary>游戏会通过 SetVisibleByPlayer 等重新打开渲染器：定期再压回去，保证模型显示逻辑稳定。</summary>
        private static void EnforceHidden()
        {
            if (States.Count == 0) return;
            List<Aircraft_Rts> dead = new List<Aircraft_Rts>();
            List<Aircraft_Rts> reapply = new List<Aircraft_Rts>();

            foreach (KeyValuePair<Aircraft_Rts, AppliedState> kv in States)
            {
                Aircraft_Rts ac = kv.Key;
                AppliedState st = kv.Value;
                if (ac == null || st == null) { dead.Add(ac); continue; }

                Enforce(st.AirframeHidden);
                foreach (KeyValuePair<int, List<HiddenRenderer>> w in st.WeaponHidden) Enforce(w.Value);

                // 子物体被外部销毁（例如换机/回收）时重新应用
                if (st.AirframeGo == null && st.AirframeId != null && Airframes.ContainsKey(st.AirframeId))
                    reapply.Add(ac);
            }

            for (int i = 0; i < dead.Count; i++) ClearState(dead[i]);
            for (int i = 0; i < reapply.Count; i++) QueueReapply(reapply[i]);
        }

        private static void Enforce(List<HiddenRenderer> hidden)
        {
            if (hidden == null) return;
            for (int i = 0; i < hidden.Count; i++)
            {
                HiddenRenderer h = hidden[i];
                if (h == null || h.Renderer == null) continue;
                if (h.Renderer.enabled) h.Renderer.enabled = false;
            }
        }

        /// <summary>挂载表变化（DockLoadoutEditor 改弹药）时自动重挂模型。</summary>
        private static void CheckLoadoutChanges()
        {
            if (States.Count == 0) return;
            List<Aircraft_Rts> changed = new List<Aircraft_Rts>();
            foreach (KeyValuePair<Aircraft_Rts, AppliedState> kv in States)
            {
                Aircraft_Rts ac = kv.Key;
                AppliedState st = kv.Value;
                if (ac == null || st == null) continue;
                Dictionary<int, string> loadout = null;
                try { loadout = ExtraSave.LoadoutOf(ac); }
                catch (Exception) { continue; }
                string sig = BuildSignature(loadout);
                if (sig != st.Signature)
                {
                    st.Signature = sig;
                    changed.Add(ac);
                }
            }
            for (int i = 0; i < changed.Count; i++) QueueReapply(changed[i]);
        }

        private static string BuildSignature(Dictionary<int, string> loadout)
        {
            if (loadout == null || loadout.Count == 0) return "";
            List<int> slots = new List<int>(loadout.Keys);
            slots.Sort();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < slots.Count; i++)
            {
                sb.Append(slots[i]).Append(':').Append(loadout[slots[i]] ?? "").Append(';');
            }
            return sb.ToString();
        }

        // ================================================================== 导入 / 复制 / 规范化

        private static void DoImportAirframe(string aircraftId, string source)
        {
            if (string.IsNullOrEmpty(aircraftId)) { SetStatus("先选一架飞机"); return; }
            string safe = SanitizeName(aircraftId);
            string targetDir = Path.Combine(Suite.TableDir ?? ".", "models", safe);
            string error;
            if (!CopyModelToStore(source, targetDir, "airframe", out error))
            {
                SetStatus("导入机身失败：" + error);
                Warn("导入机身模型失败（" + aircraftId + "）：" + error);
                return;
            }
            ModelEntry entry = GetOrCreate(Airframes, aircraftId);
            entry.Dir = ToStoreRelative(targetDir);
            SaveConfig();
            SetStatus("已导入机身模型：" + aircraftId + " → " + entry.Dir);
            Info("已导入机身模型：" + aircraftId + " → " + targetDir);
            ApplyToPlanesOfAircraft(aircraftId);
        }

        private static void DoImportWeapon(string ammoId, string source)
        {
            if (string.IsNullOrEmpty(ammoId)) { SetStatus("先选一个弹药"); return; }
            string safe = SanitizeName(ammoId);
            string baseName = "weapon_" + safe;
            string targetDir = Path.Combine(Suite.TableDir ?? ".", "models", "weapons", baseName);
            string error;
            if (!CopyModelToStore(source, targetDir, baseName, out error))
            {
                SetStatus("导入弹药失败：" + error);
                Warn("导入弹药模型失败（" + ammoId + "）：" + error);
                return;
            }
            ModelEntry entry = GetOrCreate(Weapons, ammoId);
            entry.Dir = ToStoreRelative(targetDir);
            SaveConfig();
            SetStatus("已导入弹药模型：" + ammoId + " → " + entry.Dir);
            Info("已导入弹药模型：" + ammoId + " → " + targetDir);
            ApplyToPlanesWithAmmo(ammoId);
        }

        /// <summary>
        /// 把 source（OBJ 文件或其所在目录）规范化复制到 targetDir：
        ///   - OBJ 改名为 &lt;baseName&gt;.obj，mtllib 指向 &lt;baseName&gt;.mtl；
        ///   - MTL 复制为 &lt;baseName&gt;.mtl，map_* 引用的贴图复制到同目录并改成纯文件名；
        ///   - 目标目录会先被清空（该目录由插件独占）。
        /// </summary>
        private static bool CopyModelToStore(string source, string targetDir, string baseName, out string error)
        {
            error = null;
            string srcObj = ResolveSourceObj(source);
            if (srcObj == null) { error = "找不到 OBJ：" + (source ?? "(空)"); return false; }

            string[] objLines;
            try { objLines = File.ReadAllLines(srcObj); }
            catch (Exception ex) { error = "读取 OBJ 失败：" + ex.Message; return false; }
            if (objLines.Length == 0) { error = "OBJ 为空"; return false; }

            string srcDir = Path.GetDirectoryName(srcObj) ?? ".";
            string mtlName = null;
            for (int i = 0; i < objLines.Length; i++)
            {
                string line = objLines[i].Trim();
                if (line.StartsWith("mtllib", StringComparison.OrdinalIgnoreCase))
                {
                    mtlName = line.Substring(6).Trim().Trim('"');
                    break;
                }
            }

            string srcMtl = null;
            if (!string.IsNullOrEmpty(mtlName))
            {
                srcMtl = Path.Combine(srcDir, mtlName.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(srcMtl)) srcMtl = Path.Combine(srcDir, Path.GetFileName(mtlName));
                if (!File.Exists(srcMtl)) srcMtl = ObjMiniLoader.FindFileIgnoreCase(srcDir, mtlName);
            }

            try
            {
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.CreateDirectory(targetDir);
            }
            catch (Exception ex)
            {
                error = "无法创建目标目录（可能被占用）：" + ex.Message;
                return false;
            }

            // ---- MTL ----
            List<string> mtlOut = new List<string>();
            if (srcMtl != null && File.Exists(srcMtl))
            {
                string[] mtlLines;
                try { mtlLines = File.ReadAllLines(srcMtl); }
                catch (Exception ex) { error = "读取 MTL 失败：" + ex.Message; return false; }

                string mtlDir = Path.GetDirectoryName(srcMtl) ?? srcDir;
                for (int i = 0; i < mtlLines.Length; i++)
                {
                    string line = mtlLines[i];
                    string trimmed = line.Trim();
                    string key = FirstToken(trimmed);
                    if (!IsTextureKey(key))
                    {
                        mtlOut.Add(line);
                        continue;
                    }

                    string texName = TailName(trimmed, key);
                    string texPath = ObjMiniLoader.ResolveTexture(texName, mtlDir);
                    if (texPath == null)
                    {
                        Warn("MTL 引用的贴图找不到：" + texName);
                        mtlOut.Add(line);
                        continue;
                    }
                    string dstName = SanitizeFileName(Path.GetFileName(texPath));
                    string dst = Path.Combine(targetDir, dstName);
                    try
                    {
                        File.Copy(texPath, dst, true);
                    }
                    catch (Exception ex)
                    {
                        Warn("复制贴图失败 " + Path.GetFileName(texPath) + "：" + ex.Message);
                        mtlOut.Add(line);
                        continue;
                    }
                    mtlOut.Add(key + " " + dstName);
                }
            }

            // ---- OBJ ----
            bool wroteMtlLib = false;
            List<string> objOut = new List<string>(objLines.Length + 2);
            if (srcMtl == null) objOut.Add("# 注意：源目录里没找到 MTL，材质会退化成默认色");
            for (int i = 0; i < objLines.Length; i++)
            {
                string line = objLines[i];
                if (!wroteMtlLib && line.Trim().StartsWith("mtllib", StringComparison.OrdinalIgnoreCase))
                {
                    if (srcMtl != null)
                    {
                        objOut.Add("mtllib " + baseName + ".mtl");
                        wroteMtlLib = true;
                    }
                    else
                    {
                        objOut.Add(line);
                        wroteMtlLib = true;
                    }
                    continue;
                }
                objOut.Add(line);
            }
            if (!wroteMtlLib && srcMtl != null) objOut.Insert(0, "mtllib " + baseName + ".mtl");

            try
            {
                File.WriteAllText(Path.Combine(targetDir, baseName + ".obj"), string.Join("\n", objOut.ToArray()) + "\n", ObjMiniLoader.TextEncoding);
                if (srcMtl != null)
                {
                    File.WriteAllText(Path.Combine(targetDir, baseName + ".mtl"), string.Join("\n", mtlOut.ToArray()) + "\n", ObjMiniLoader.TextEncoding);
                }
            }
            catch (Exception ex)
            {
                error = "写入目标文件失败：" + ex.Message;
                return false;
            }

            Info("模型已复制到 " + targetDir + "（源：" + Path.GetFileName(srcObj) + "）");
            return true;
        }

        private static void DoClearAirframe(string aircraftId)
        {
            ModelEntry entry;
            if (!Airframes.TryGetValue(aircraftId, out entry))
            {
                SetStatus("当前飞机没有机身模型");
                return;
            }
            Airframes.Remove(aircraftId);
            DeleteOwnedDir(entry.Dir);
            SaveConfig();
            SetStatus("已清除机身模型：" + aircraftId);
            Info("已清除机身模型：" + aircraftId);
            ApplyToPlanesOfAircraft(aircraftId);
        }

        private static void DoClearWeapon(string ammoId)
        {
            ModelEntry entry;
            if (!Weapons.TryGetValue(ammoId, out entry))
            {
                SetStatus("当前弹药没有模型");
                return;
            }
            Weapons.Remove(ammoId);
            DeleteOwnedDir(entry.Dir);
            SaveConfig();
            SetStatus("已清除弹药模型：" + ammoId);
            Info("已清除弹药模型：" + ammoId);
            ApplyToPlanesWithAmmo(ammoId);
        }

        private static void DeleteOwnedDir(string dirValue)
        {
            try
            {
                string dir = ResolveDir(dirValue);
                if (dir == null) return;
                string modelsRoot = Path.GetFullPath(Path.Combine(Suite.TableDir ?? ".", "models"));
                string full = Path.GetFullPath(dir);
                if (!full.StartsWith(modelsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
                if (Directory.Exists(full)) Directory.Delete(full, true);
            }
            catch (Exception ex)
            {
                Warn("删除模型目录失败：" + ex.Message);
            }
        }

        // ================================================================== 配置读写

        private static void LoadConfig()
        {
            Airframes.Clear();
            Weapons.Clear();
            if (string.IsNullOrEmpty(_configPath) || !File.Exists(_configPath))
            {
                Info("models.txt 不存在（" + (_configPath ?? "(空)") + "），等待导入");
                return;
            }
            try
            {
                string[] lines = File.ReadAllLines(_configPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '#' || line[0] == ';' || line.StartsWith("//", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (value.Length == 0) continue;
                    try { ParseConfigLine(key, value); }
                    catch (Exception ex) { Warn("models.txt 第 " + (i + 1) + " 行解析失败：" + ex.Message); }
                }
                Info("已读取 models.txt：机身 " + Airframes.Count + " 条 / 弹药 " + Weapons.Count + " 条");
            }
            catch (Exception ex)
            {
                Warn("读取 models.txt 失败：" + ex.Message);
            }
        }

        private static void ParseConfigLine(string key, string value)
        {
            string lower = key.ToLowerInvariant();
            if (lower.StartsWith("aircraft.", StringComparison.Ordinal))
            {
                string body = key.Substring(9);
                if (body.Length == 0) return;

                string head;
                if (TrySplitSuffix(body, ".airframe", out head))
                {
                    GetOrCreate(Airframes, head).Dir = value;
                    return;
                }
                int wi = body.IndexOf(".weapon.", StringComparison.OrdinalIgnoreCase);
                if (wi > 0)
                {
                    // aircraft.<飞机ID>.weapon.<弹药ID> = <目录>：等价于全局 weapon.<弹药ID>
                    string ammoId = body.Substring(wi + 8);
                    if (ammoId.Length > 0) GetOrCreate(Weapons, ammoId).Dir = value;
                    return;
                }
                if (TrySplitSuffix(body, ".axis", out head)) { GetOrCreate(Airframes, head).BlenderAxis = ParseAxis(value); return; }
                if (TrySplitSuffix(body, ".flip", out head)) { GetOrCreate(Airframes, head).FlipWinding = ParseBool(value); return; }
                if (TrySplitSuffix(body, ".yaw", out head)) { GetOrCreate(Airframes, head).Yaw = ParseFloat(value); return; }
                if (TrySplitSuffix(body, ".scale", out head)) { GetOrCreate(Airframes, head).Scale = ParseFloat(value); return; }

                // 简写：aircraft.<飞机ID> = <目录> 视为机身
                GetOrCreate(Airframes, body).Dir = value;
                return;
            }

            if (lower.StartsWith("weapon.", StringComparison.Ordinal))
            {
                string body = key.Substring(7);
                if (body.Length == 0) return;
                string head;
                if (TrySplitSuffix(body, ".axis", out head)) { GetOrCreate(Weapons, head).BlenderAxis = ParseAxis(value); return; }
                if (TrySplitSuffix(body, ".flip", out head)) { GetOrCreate(Weapons, head).FlipWinding = ParseBool(value); return; }
                if (TrySplitSuffix(body, ".yaw", out head)) { GetOrCreate(Weapons, head).Yaw = ParseFloat(value); return; }
                if (TrySplitSuffix(body, ".scale", out head)) { GetOrCreate(Weapons, head).Scale = ParseFloat(value); return; }
                GetOrCreate(Weapons, body).Dir = value;
                return;
            }

            // 兼容最简写法：<飞机零件ID> = <目录>（键里不能含 '='，值即机身目录）
            GetOrCreate(Airframes, key).Dir = value;
        }

        private static void SaveConfig()
        {
            try
            {
                if (string.IsNullOrEmpty(_configPath)) return;
                string dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# NavalSuite 飞机模型导入配置（自动生成，可手工编辑）。");
                sb.AppendLine("# 目录可写绝对路径，也可写相对 <TableDir> 的路径；导入时会自动复制到 models 目录并改写这里。");
                sb.AppendLine("# aircraft.<飞机零件ID>.airframe = <目录>    机身模型（简写 aircraft.<ID> = <目录> 亦可）");
                sb.AppendLine("# weapon.<弹药ID> = <目录>                  弹药模型（同一弹药多架飞机共用）");
                sb.AppendLine("# 可选：.axis = direct|blender；.flip = 0|1；.yaw = <度>；.scale = <倍数，0=自动拟合>");
                sb.AppendLine();

                List<string> ids = new List<string>(Airframes.Keys);
                ids.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < ids.Count; i++)
                {
                    ModelEntry e = Airframes[ids[i]];
                    if (string.IsNullOrEmpty(e.Dir)) continue;
                    sb.AppendLine("aircraft." + ids[i] + ".airframe = " + e.Dir);
                    if (e.BlenderAxis) sb.AppendLine("aircraft." + ids[i] + ".axis = blender");
                    if (e.FlipWinding) sb.AppendLine("aircraft." + ids[i] + ".flip = 1");
                    if (e.Yaw != 0f) sb.AppendLine("aircraft." + ids[i] + ".yaw = " + e.Yaw.ToString("0.###", CultureInfo.InvariantCulture));
                    if (e.Scale > 0f) sb.AppendLine("aircraft." + ids[i] + ".scale = " + e.Scale.ToString("0.######", CultureInfo.InvariantCulture));
                }

                List<string> wids = new List<string>(Weapons.Keys);
                wids.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < wids.Count; i++)
                {
                    ModelEntry e = Weapons[wids[i]];
                    if (string.IsNullOrEmpty(e.Dir)) continue;
                    sb.AppendLine("weapon." + wids[i] + " = " + e.Dir);
                    if (e.BlenderAxis) sb.AppendLine("weapon." + wids[i] + ".axis = blender");
                    if (e.FlipWinding) sb.AppendLine("weapon." + wids[i] + ".flip = 1");
                    if (e.Yaw != 0f) sb.AppendLine("weapon." + wids[i] + ".yaw = " + e.Yaw.ToString("0.###", CultureInfo.InvariantCulture));
                    if (e.Scale > 0f) sb.AppendLine("weapon." + wids[i] + ".scale = " + e.Scale.ToString("0.######", CultureInfo.InvariantCulture));
                }

                File.WriteAllText(_configPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Warn("保存 models.txt 失败：" + ex.Message);
            }
        }

        // ================================================================== 查询辅助

        private static ModelEntry FindAirframe(string aircraftId)
        {
            ModelEntry e;
            if (!string.IsNullOrEmpty(aircraftId) && Airframes.TryGetValue(aircraftId, out e)
                && !string.IsNullOrEmpty(e.Dir)) return e;
            return null;
        }

        private static ModelEntry FindWeapon(string ammoId)
        {
            ModelEntry e;
            if (!string.IsNullOrEmpty(ammoId) && Weapons.TryGetValue(ammoId, out e)
                && !string.IsNullOrEmpty(e.Dir)) return e;
            return null;
        }

        private static string ResolveAircraftId(Aircraft_Rts ac)
        {
            try
            {
                string id = AircraftTypeConfig.IdOf(ac);
                if (!string.IsNullOrEmpty(id)) return id;
            }
            catch (Exception) { }
            try
            {
                PartAttribute pa = ac.GetComponent<PartAttribute>();
                if (pa != null)
                {
                    string id = pa.Id;
                    if (!string.IsNullOrEmpty(id)) return id.Replace("(Clone)", "").Trim();
                }
            }
            catch (Exception) { }
            try { return ac.name; }
            catch (Exception) { return null; }
        }

        private static string ResolveDir(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            try
            {
                string v = value.Trim().Trim('"');
                string p;
                if (Path.IsPathRooted(v)) p = v;
                else
                {
                    string tableDir = string.IsNullOrEmpty(Suite.TableDir) ? "." : Suite.TableDir;
                    p = Path.Combine(tableDir, v.Replace('\\', Path.DirectorySeparatorChar)
                                                .Replace('/', Path.DirectorySeparatorChar));
                }
                if (File.Exists(p)) return Path.GetDirectoryName(p);   // 配置里直接写 obj 文件也兼容
                return p;
            }
            catch (Exception) { return null; }
        }

        private static string ToStoreRelative(string dir)
        {
            try
            {
                string tableDir = string.IsNullOrEmpty(Suite.TableDir) ? "." : Suite.TableDir;
                string baseFull = Path.GetFullPath(tableDir);
                string full = Path.GetFullPath(dir);
                if (full.StartsWith(baseFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return full.Substring(baseFull.Length + 1);
                return full;
            }
            catch (Exception) { return dir; }
        }

        private static string FindModelObj(string dir, string preferredName)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                string p = Path.Combine(dir, preferredName);
                if (File.Exists(p)) return p;
                if (!Directory.Exists(dir)) return null;
                string[] files = Directory.GetFiles(dir, "*.obj");
                if (files.Length == 0) return null;
                Array.Sort(files, delegate(string a, string b)
                {
                    long la = 0, lb = 0;
                    try { la = new FileInfo(a).Length; } catch (Exception) { }
                    try { lb = new FileInfo(b).Length; } catch (Exception) { }
                    return lb.CompareTo(la);
                });
                return files[0];
            }
            catch (Exception) { return null; }
        }

        private static List<Aircraft_Rts> AllPlanes()
        {
            List<Aircraft_Rts> list = new List<Aircraft_Rts>();
            try
            {
                Builder_Camera bc = Builder_Camera.instance;
                if (bc != null && bc.parent != null)
                {
                    List<Aircraft_Rts> dock = ExtraSave.PlanesOf(bc);
                    if (dock != null)
                    {
                        for (int i = 0; i < dock.Count; i++)
                        {
                            Aircraft_Rts ac = dock[i];
                            if (ac != null) list.Add(ac);
                        }
                    }
                }
            }
            catch (Exception) { }
            try
            {
                Aircraft_Rts[] all = UnityEngine.Object.FindObjectsOfType<Aircraft_Rts>();
                for (int i = 0; i < all.Length; i++)
                {
                    Aircraft_Rts ac = all[i];
                    if (ac == null || list.Contains(ac)) continue;
                    list.Add(ac);
                }
            }
            catch (Exception) { }
            return list;
        }

        private static void ApplyToPlanesOfAircraft(string aircraftId)
        {
            try
            {
                List<Aircraft_Rts> planes = AllPlanes();
                for (int i = 0; i < planes.Count; i++)
                {
                    Aircraft_Rts ac = planes[i];
                    if (ac == null) continue;
                    if (string.Equals(ResolveAircraftId(ac), aircraftId, StringComparison.OrdinalIgnoreCase)) Apply(ac);
                }
            }
            catch (Exception ex)
            {
                Warn("重新应用飞机模型失败：" + ex.Message);
            }
        }

        private static void ApplyToPlanesWithAmmo(string ammoId)
        {
            try
            {
                List<Aircraft_Rts> planes = AllPlanes();
                for (int i = 0; i < planes.Count; i++)
                {
                    Aircraft_Rts ac = planes[i];
                    if (ac == null) continue;
                    Dictionary<int, string> loadout = null;
                    try { loadout = ExtraSave.LoadoutOf(ac); }
                    catch (Exception) { continue; }
                    if (loadout == null) continue;
                    bool hit = false;
                    foreach (KeyValuePair<int, string> kv in loadout)
                    {
                        if (string.Equals(kv.Value, ammoId, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
                    }
                    if (hit) Apply(ac);
                }
            }
            catch (Exception ex)
            {
                Warn("重新应用弹药模型失败：" + ex.Message);
            }
        }

        // ================================================================== 面板

        private static void DrawMainWindow(int id)
        {
            try
            {
                GUILayout.BeginVertical();
                GUILayout.Label("状态：" + (_status ?? ""));
                GUILayout.Label("模型库：机身 " + Airframes.Count + " 条 / 弹药 " + Weapons.Count + " 条"
                                + "；已应用 " + States.Count + " 架；OBJ 缓存 " + ObjMiniLoader.LoadedCount + " 个");

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("重载全部模型", GUILayout.Width(110f))) RequestOp(OpReloadConfig);
                if (GUILayout.Button("应用到当前船所有飞机", GUILayout.Width(170f))) RequestOp(OpApplyAll);
                if (GUILayout.Button("重载 models.txt", GUILayout.Width(130f))) RequestOp(OpReloadConfig);
                if (GUILayout.Button("关闭", GUILayout.Width(60f))) _open = false;
                GUILayout.EndHorizontal();

                GUILayout.Space(4f);
                if (DrawPlaneSection())
                {
                    GUILayout.Space(4f);
                    DrawAirframeSection();
                }
                GUILayout.Space(4f);
                DrawWeaponSection();
                GUILayout.Space(4f);
                GUILayout.Label("不支持 FBX/GLTF，只支持 OBJ + MTL + 贴图；导入会复制到 <TableDir>\\models 并改写 models.txt。", GUILayout.Width(760f));

                GUILayout.EndVertical();
                GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
            }
            catch (Exception ex)
            {
                Warn("主窗口绘制异常：" + ex.Message);
            }
        }

        /// <summary>绘制飞机选择列表；返回是否已选中飞机。</summary>
        private static bool DrawPlaneSection()
        {
            GUILayout.Label("飞机列表（选择要绑定机身模型的飞机）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("搜索", GUILayout.Width(36f));
            _planeSearch = GUILayout.TextField(_planeSearch ?? "", GUILayout.Width(300f));
            GUILayout.Label(_selectedPlane == null ? "未选中" : ("当前：" + _selectedPlane + " · " + PlaneNameOf(_selectedPlane)));
            GUILayout.EndHorizontal();

            _planeScroll = GUILayout.BeginScrollView(_planeScroll, GUILayout.Height(150f));
            int shown = 0;
            for (int i = 0; i < _planes.Count; i++)
            {
                PlaneInfo p = _planes[i];
                if (!MatchesSearch(p.Id, _planeSearch) && !MatchesSearch(p.Name, _planeSearch)) continue;
                bool selected = string.Equals(p.Id, _selectedPlane, StringComparison.OrdinalIgnoreCase);
                Color old = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(0.4f, 0.8f, 1f);
                if (GUILayout.Button(p.Id + " · " + p.Name))
                {
                    SelectPlane(p.Id);
                }
                GUI.backgroundColor = old;
                shown++;
            }
            if (shown == 0) GUILayout.Label("（没有匹配的飞机）");
            GUILayout.EndScrollView();
            return !string.IsNullOrEmpty(_selectedPlane);
        }

        private static void DrawAirframeSection()
        {
            string id = _selectedPlane;
            ModelEntry entry = FindAirframe(id);
            GUILayout.Label("机身模型（" + id + "）");
            GUILayout.Label(entry != null ? ("已导入：" + entry.Dir) : "尚未导入（原版机身外观）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("OBJ/目录", GUILayout.Width(64f));
            _airframeSource = GUILayout.TextField(_airframeSource ?? "", GUILayout.Width(560f));
            if (GUILayout.Button("浏览…", GUILayout.Width(64f))) OpenBrowser(0);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("导入机身", GUILayout.Width(100f)))
            {
                if (string.IsNullOrEmpty(_airframeSource)) SetStatus("先选择 OBJ 文件或目录");
                else RequestOp(OpImportAirframe, id, _airframeSource);
            }
            if (GUILayout.Button("清除机身", GUILayout.Width(100f)))
            {
                if (entry == null) SetStatus("当前飞机没有机身模型");
                else RequestOp(OpClearAirframe, id);
            }
            GUILayout.Label("同时支持机型简写配置；路径也可手填（绝对路径或相对 TableDir）");
            GUILayout.EndHorizontal();
        }

        private static void DrawWeaponSection()
        {
            GUILayout.Label("弹药模型（导入后按当前挂载自动挂到每个挂点）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("搜索", GUILayout.Width(36f));
            _ammoSearch = GUILayout.TextField(_ammoSearch ?? "", GUILayout.Width(300f));
            GUILayout.Label(_selectedAmmo == null ? "未选中" : ("当前：" + _selectedAmmo));
            GUILayout.EndHorizontal();

            _ammoScroll = GUILayout.BeginScrollView(_ammoScroll, GUILayout.Height(150f));
            int shown = 0;
            for (int i = 0; i < _ammos.Count; i++)
            {
                AmmoInfo a = _ammos[i];
                if (!MatchesSearch(a.Id, _ammoSearch) && !MatchesSearch(a.Label, _ammoSearch)) continue;
                bool selected = string.Equals(a.Id, _selectedAmmo, StringComparison.OrdinalIgnoreCase);
                Color old = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(0.4f, 0.8f, 1f);
                if (GUILayout.Button(a.Label))
                {
                    _selectedAmmo = a.Id;
                    ModelEntry we = FindWeapon(a.Id);
                    _weaponSource = we != null ? (ResolveDir(we.Dir) ?? "") : "";
                }
                GUI.backgroundColor = old;
                shown++;
            }
            if (shown == 0) GUILayout.Label("（没有匹配的弹药）");
            GUILayout.EndScrollView();

            ModelEntry entry = FindWeapon(_selectedAmmo);
            GUILayout.Label(entry != null ? ("已导入：" + entry.Dir) : "尚未导入（原版弹药外观）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("OBJ/目录", GUILayout.Width(64f));
            _weaponSource = GUILayout.TextField(_weaponSource ?? "", GUILayout.Width(560f));
            if (GUILayout.Button("浏览…", GUILayout.Width(64f))) OpenBrowser(1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("导入弹药模型", GUILayout.Width(120f)))
            {
                if (string.IsNullOrEmpty(_weaponSource)) SetStatus("先选择武器 OBJ 文件或目录");
                else if (string.IsNullOrEmpty(_selectedAmmo)) SetStatus("先选一个弹药");
                else RequestOp(OpImportWeapon, _selectedAmmo, _weaponSource);
            }
            if (GUILayout.Button("清除弹药模型", GUILayout.Width(120f)))
            {
                if (_selectedAmmo == null || entry == null) SetStatus("当前弹药没有模型");
                else RequestOp(OpClearWeapon, _selectedAmmo);
            }
            GUILayout.Label("可选：weapon.<弹药ID>.axis / .flip / .yaw / .scale（在 models.txt 手写）");
            GUILayout.EndHorizontal();
        }

        private static void DrawBrowserWindow()
        {
            Rect r = new Rect(_rect.x + 40f, _rect.y + 80f, 620f, 520f);
            r = GUI.Window(BrowserId, r, DrawBrowserContents, "选择 OBJ 文件（点击 .obj 即选用，点击文件夹进入）");
        }

        private static void DrawBrowserContents(int id)
        {
            try
            {
                GUILayout.BeginVertical();
                GUILayout.Label("当前目录：" + (_browseDir ?? ""));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("◀ 上级", GUILayout.Width(70f)))
                {
                    try
                    {
                        DirectoryInfo parent = Directory.GetParent(_browseDir);
                        if (parent != null) { _browseDir = parent.FullName; RefreshBrowse(); }
                    }
                    catch (Exception ex) { SetStatus("打开上级目录失败：" + ex.Message); }
                }
                if (GUILayout.Button("刷新", GUILayout.Width(60f))) RefreshBrowse();
                if (GUILayout.Button("关闭", GUILayout.Width(60f))) _browserOpen = false;
                GUILayout.EndHorizontal();

                _browseScroll = GUILayout.BeginScrollView(_browseScroll, GUILayout.Height(400f));
                for (int i = 0; i < _browseDirs.Count; i++)
                {
                    if (GUILayout.Button("[目录] " + Path.GetFileName(_browseDirs[i])))
                    {
                        _browseDir = _browseDirs[i];
                        _browseScroll = Vector2.zero;
                        RefreshBrowse();
                    }
                }
                for (int i = 0; i < _browseFiles.Count; i++)
                {
                    if (GUILayout.Button(Path.GetFileName(_browseFiles[i])))
                    {
                        if (_browserTarget == 0) _airframeSource = _browseFiles[i];
                        else _weaponSource = _browseFiles[i];
                        _browserOpen = false;
                        SetStatus("已选择：" + _browseFiles[i]);
                    }
                }
                if (_browseDirs.Count == 0 && _browseFiles.Count == 0) GUILayout.Label("（目录里没有子目录或 .obj）");
                GUILayout.EndScrollView();

                GUILayout.EndVertical();
                GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
            }
            catch (Exception ex)
            {
                Warn("浏览器绘制异常：" + ex.Message);
            }
        }

        private static void OpenBrowser(int target)
        {
            _browserTarget = target;
            _browserOpen = true;
            string start = target == 0 ? _airframeSource : _weaponSource;
            try
            {
                if (!string.IsNullOrEmpty(start))
                {
                    if (File.Exists(start)) _browseDir = Path.GetDirectoryName(start);
                    else if (Directory.Exists(start)) _browseDir = start;
                }
                if (string.IsNullOrEmpty(_browseDir) || !Directory.Exists(_browseDir))
                {
                    string last = LastSourceDir;
                    _browseDir = (!string.IsNullOrEmpty(last) && Directory.Exists(last)) ? last : (Suite.TableDir ?? ".");
                }
            }
            catch (Exception) { _browseDir = Suite.TableDir ?? "."; }
            RefreshBrowse();
        }

        private static string LastSourceDir
        {
            get
            {
                try
                {
                    if (!string.IsNullOrEmpty(_airframeSource))
                    {
                        string d = File.Exists(_airframeSource) ? Path.GetDirectoryName(_airframeSource) : _airframeSource;
                        if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
                    }
                }
                catch (Exception) { }
                return null;
            }
        }

        private static void RefreshBrowse()
        {
            _browseDirs = new List<string>();
            _browseFiles = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(_browseDir) || !Directory.Exists(_browseDir))
                {
                    SetStatus("目录不存在：" + (_browseDir ?? ""));
                    return;
                }
                string[] dirs = Directory.GetDirectories(_browseDir);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                _browseDirs.AddRange(dirs);
                string[] files = Directory.GetFiles(_browseDir, "*.obj");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                _browseFiles.AddRange(files);
            }
            catch (Exception ex)
            {
                SetStatus("读取目录失败：" + ex.Message);
            }
        }

        private static void SelectPlane(string id)
        {
            _selectedPlane = id;
            ModelEntry entry = FindAirframe(id);
            _airframeSource = entry != null ? (ResolveDir(entry.Dir) ?? "") : "";
        }

        private static string PlaneNameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            try
            {
                string s = TranslationEngine.Instance.Trans["n" + id];
                if (!string.IsNullOrEmpty(s) && s != ("n" + id)) return s;
            }
            catch (Exception) { }
            return id;
        }

        private static bool MatchesSearch(string text, string search)
        {
            if (string.IsNullOrEmpty(search)) return true;
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void EnsureLists()
        {
            float now = Time.realtimeSinceStartup;
            if (_planes == null || now - _planesTime > 2f)
            {
                _planesTime = now;
                RefreshPlanes();
            }
            if (_ammos == null || now - _ammosTime > 2f)
            {
                _ammosTime = now;
                RefreshAmmos();
            }
            if (string.IsNullOrEmpty(_selectedPlane) && _planes.Count > 0) SelectPlane(_planes[0].Id);
            if (string.IsNullOrEmpty(_selectedAmmo) && _ammos.Count > 0) _selectedAmmo = _ammos[0].Id;
        }

        private static void RefreshPlanes()
        {
            List<PlaneInfo> list = new List<PlaneInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                Mod_Manager mm = Mod_Manager.instance;
                IDictionary map = null;
                try { map = AircraftCloneService.VanillaPartMap(mm); }
                catch (Exception) { }
                if (map != null)
                {
                    foreach (DictionaryEntry kv in map)
                    {
                        PartAttribute pa = kv.Value as PartAttribute;
                        if (pa == null || pa.cubeClass != PartClass.Aircraft) continue;
                        string pid = kv.Key as string;
                        if (string.IsNullOrEmpty(pid)) pid = TrimClone(PartIndex.IdStr(pa));
                        if (string.IsNullOrEmpty(pid) || !seen.Add(pid)) continue;
                        string name = PlaneNameOf(pid);
                        list.Add(new PlaneInfo { Id = pid, Name = name });
                    }
                }
            }
            catch (Exception ex)
            {
                Warn("读取原版飞机列表失败：" + ex.Message);
            }

            try
            {
                CfgTable table = AirPlusModule.Aircraft;
                if (table != null)
                {
                    List<CfgEntry> entries = table.Entries;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        string pid = entries[i] != null ? entries[i].Id : null;
                        if (string.IsNullOrEmpty(pid) || !seen.Add(pid)) continue;
                        list.Add(new PlaneInfo { Id = pid, Name = PlaneNameOf(pid) });
                    }
                }
            }
            catch (Exception ex)
            {
                Warn("读取 aircraft.txt 飞机列表失败：" + ex.Message);
            }

            // 配置里出现过但列表里没有的 ID 也显示出来，方便清除
            foreach (string pid in Airframes.Keys)
            {
                if (string.IsNullOrEmpty(pid) || !seen.Add(pid)) continue;
                list.Add(new PlaneInfo { Id = pid, Name = PlaneNameOf(pid) });
            }
            // 任务要求：始终列出演示机 fa18final
            if (seen.Add("fa18final")) list.Add(new PlaneInfo { Id = "fa18final", Name = "F/A-18 (demo mod)" });

            list.Sort(delegate(PlaneInfo a, PlaneInfo b)
            {
                return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
            _planes = list;
        }

        private static void RefreshAmmos()
        {
            List<AmmoInfo> list = new List<AmmoInfo>();
            try
            {
                foreach (AmmoDef def in AmmoCatalog.AllDefs)
                {
                    if (def == null) continue;
                    if (!ShowAmmoKind(def.Kind)) continue;
                    string label = def.Id + " · " + def.KindLabel + " · " + (def.DisplayName ?? def.Id);
                    list.Add(new AmmoInfo { Id = def.Id, Label = label });
                }
            }
            catch (Exception ex)
            {
                Warn("读取弹药列表失败：" + ex.Message);
            }
            list.Sort(delegate(AmmoInfo a, AmmoInfo b)
            {
                return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
            _ammos = list;
        }

        private static bool ShowAmmoKind(AmmoKind kind)
        {
            // 用户已把 ASM / AAM 拆成 Missile / Aam 两种；Bomb / Rocket / Torpedo 也要能挂模型
            return kind == AmmoKind.Missile
                   || kind == AmmoKind.Aam
                   || kind == AmmoKind.Bomb
                   || kind == AmmoKind.Rocket
                   || kind == AmmoKind.Torpedo;
        }

        private static void RequestOp(int op, string arg1 = null, string arg2 = null)
        {
            _pendingOp = op;
            _pendingArg1 = arg1;
            _pendingArg2 = arg2;
            if (op == OpReloadConfig) SetStatus("正在重载配置…");
            else if (op == OpApplyAll) SetStatus("正在应用到飞机…");
            else SetStatus("处理中…");
        }

        private static void RunPendingOp()
        {
            if (_pendingOp == OpNone) return;
            int op = _pendingOp;
            string a1 = _pendingArg1;
            string a2 = _pendingArg2;
            _pendingOp = OpNone;
            _pendingArg1 = null;
            _pendingArg2 = null;

            try
            {
                switch (op)
                {
                    case OpImportAirframe: DoImportAirframe(a1, a2); break;
                    case OpImportWeapon: DoImportWeapon(a1, a2); break;
                    case OpClearAirframe: DoClearAirframe(a1); break;
                    case OpClearWeapon: DoClearWeapon(a1); break;
                    case OpApplyAll: ApplyAll(); break;
                    case OpReloadConfig:
                        LoadConfig();
                        SetStatus("已重载 models.txt：机身 " + Airframes.Count + " 条 / 弹药 " + Weapons.Count + " 条");
                        break;
                }
            }
            catch (Exception ex)
            {
                SetStatus("操作失败：" + ex.Message);
                Warn("操作失败：" + ex.Message);
            }
        }

        // ================================================================== 小工具

        private static ModelEntry GetOrCreate(Dictionary<string, ModelEntry> dict, string id)
        {
            ModelEntry e;
            if (dict.TryGetValue(id, out e) && e != null) return e;
            e = new ModelEntry();
            dict[id] = e;
            return e;
        }

        private static bool TrySplitSuffix(string body, string suffix, out string head)
        {
            if (body.Length > suffix.Length
                && body.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                head = body.Substring(0, body.Length - suffix.Length);
                return head.Length > 0;
            }
            head = null;
            return false;
        }

        private static string FirstToken(string line)
        {
            if (string.IsNullOrEmpty(line)) return "";
            int i = line.IndexOfAny(new char[] { ' ', '\t' });
            return i < 0 ? line : line.Substring(0, i);
        }

        private static bool IsTextureKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string lower = key.ToLowerInvariant();
            return lower.StartsWith("map_", StringComparison.Ordinal) || lower == "bump";
        }

        private static string TailName(string line, string key)
        {
            if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(key)) return null;
            string rest = line.Substring(key.Length).Trim();
            if (rest.Length == 0) return null;
            string[] parts = rest.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].StartsWith("-", StringComparison.Ordinal)) { i++; continue; }
                return parts[i].Trim('"');
            }
            return null;
        }

        private static string ResolveSourceObj(string source)
        {
            if (string.IsNullOrEmpty(source)) return null;
            try
            {
                string p = source.Trim().Trim('"');
                if (File.Exists(p))
                    return p.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) ? p : null;
                if (Directory.Exists(p)) return FindModelObj(p, "airframe.obj");
            }
            catch (Exception) { }
            return null;
        }

        private static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "default";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            string r = sb.ToString();
            return r.Length > 0 ? r : "default";
        }

        private static string SanitizeFileName(string s)
        {
            return SanitizeName(s);
        }

        private static string TrimClone(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace("(Clone)", "").Trim();
        }

        private static float ParseFloat(string s)
        {
            float f;
            return float.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : 0f;
        }

        private static bool ParseBool(string s)
        {
            return CfgTable.ParseBool(s, false);
        }

        private static bool ParseAxis(string s)
        {
            return !string.IsNullOrEmpty(s) && s.Trim().Equals("blender", StringComparison.OrdinalIgnoreCase);
        }

        private static float AvgScale(Vector3 v)
        {
            float s = (Mathf.Abs(v.x) + Mathf.Abs(v.y) + Mathf.Abs(v.z)) / 3f;
            return s > 1e-5f ? s : 1f;
        }

        private static float MaxDim(Vector3 v)
        {
            return Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));
        }

        private static void DestroyGo(GameObject go)
        {
            try
            {
                if (go != null) UnityEngine.Object.Destroy(go);
            }
            catch (Exception) { }
        }

        private static string SafePlaneName(Aircraft_Rts ac)
        {
            try { return ac != null ? ac.name : "(null)"; }
            catch (Exception) { return "(?)"; }
        }

        private static void SetStatus(string message)
        {
            _status = message;
        }

        private static void EnsureFont()
        {
            if (_fontTried) return;
            _fontTried = true;
            try
            {
                _font = Font.CreateDynamicFontFromOSFont(
                    new string[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 13);
            }
            catch (Exception ex)
            {
                Warn("加载中文字体失败（面板可能显示方块）：" + ex.Message);
            }
        }

        private static void Info(string message)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + message);
            }
            catch (Exception) { }
        }

        private static void Warn(string message)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + message);
            }
            catch (Exception) { }
        }
    }

    // ====================================================================== Harmony 补丁

    /// <summary>新飞机实例化时入队，等 Tick 分帧应用（避免 Awake 时 airWeapons 还没初始化）。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "Awake")]
    internal static class AircraftModelAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft_Rts __instance)
        {
            AircraftModelImport.OnPlaneAwake(__instance);
        }
    }

    /// <summary>飞机销毁时释放共享的网格/材质/贴图（ModelAsset 引用计数 -1）。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "OnDestroy")]
    internal static class AircraftModelDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft_Rts __instance)
        {
            AircraftModelImport.OnPlaneDestroyed(__instance);
        }
    }
}
