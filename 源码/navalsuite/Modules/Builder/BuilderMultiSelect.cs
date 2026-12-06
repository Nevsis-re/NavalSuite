using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 船坞「直接左键拖拽框选」（新版补丁 / 纯插件，Harmony 反射，零游戏源码修改）。
    ///
    /// 背景（2026-11 新版 Assembly-CSharp 4,980,736 字节实测）：
    ///   新版原版船坞已经内置了旧版 ACS 里 BuilderMultiTools 的大部分能力：
    ///   - Shift(或多选键) + 左键拖拽框选：BuilderBoxSelector / BuilderSelection / Builder_Camera.FinishBoxSelectGesture；
    ///   - X / Delete 批量删除：Builder_Camera.DeleteSelectedParts → DeletePartObjects，一次 Execute 一条撤销；
    ///   - T / R / U 模式下的整批 gizmo：PartTranslationRecorder 记录 builderCamera.selectedObjects，
    ///     MirrorMode 时同步镜像件，结束时 PartTranslationCommand 汇总成一条 UndoRedoManager 撤销；
    ///   - M 切换 MirrorMode。
    ///   唯一被砍掉的是旧版 ACS「不按任何修饰键、直接左键拖框」的顺手操作：新版只有
    ///   IsMultiSelectModifierHeld() 为真时才会 BeginBoxSelectGesture，平拖永远只是单击选择。
    ///
    ///   本模块补三件事，其余仍交给原版：
    ///     1) 平拖框选：不按修饰键直接左键拖出矩形（播种原版手势，矩形/命中/选区/撤销都是原版的）；
    ///     2) 悬停零件 ID：鼠标停在零件上时跟随鼠标显示「ID xxx + 零件名」（旧版 ACS 时代有，
    ///        换成运行时补丁后丢失，这里用 IMGUI 画回来，不碰原版 UI）；
    ///     3) 框选补充命中：原版 Collector 只按 BoxCollider 的世界 AABB 判相交，细长件、镂空件、
    ///        碰撞体比模型小的件会漏选；松手后再用 Renderer 的屏幕包围盒补一遍，合并进同一个选区。
    ///
    /// 实现方式：鼠标按下后记录起点；拖动距离超过原版阈值时，反射调用
    /// BuilderBoxSelector.Begin(startMouse) 把「点击手势」播种成原版的框选手势，
    /// 之后完全由原版 Builder_Camera.Update → BuilderUpdate 驱动：
    /// 矩形由原版 OnGUI 绘制、命中由原版 CollectHits 计算、松开时原版
    /// boxSelector.Finish/ApplyToSelection/UpdateEditorGizmo 落到 BuilderSelection。
    /// 插件自身不做 frustum、不改 gizmo、不碰撤销栈，所以和原版 Shift 框选、批量删除、
    /// 整批 gizmo、镜像同步天然兼容。
    ///
    /// 版本隔离：新版判定 = !GameCompat.IsNewEngine == false。旧版 ACS 为 true，
    /// 引擎侧已有 BuilderMultiTools，本模块直接整体让行。
    ///
    /// 接线要求：internal static void Tick() 必须**每帧**调用（建议接在 Suite.Update 里
    /// LineFillTool.Tick() 旁边，不要放进 0.5s 定时块）。若被接进 0.5s 块，下面的
    /// Tick 间隔检测会在约 2.5s 后自动停用并写一条警告日志。
    /// 右键菜单需要额外把 DrawGui() 接进 Suite.OnGUI()（和 LineFillTool.DrawGui() 并列）。
    /// </summary>
    internal static class BuilderMultiSelect
    {
        private const string LogTag = "[多选框选] ";

        /// <summary>Tick 间隔超过此值视为“不是每帧调用”。</summary>
        private const float SlowTickSeconds = 0.25f;
        /// <summary>连续多少次过慢调用后停用（约 2.5s @0.5s 定时块）。</summary>
        private const int SlowTickLimit = 5;
        /// <summary>旧版 BuilderMultiTools 的拖拽阈值；新版优先读 Builder_Camera.distanceThreshold。</summary>
        private const float DefaultDragThreshold = 10f;
        /// <summary>进入船坞后等多久再检查原版 PartTranslationRecorder（等场景/预制体 Start 跑完）。</summary>
        private const float RecorderCheckDelay = 2.5f;

        // ------------------------------------------------------------------ 状态
        private static bool _disabled;
        private static bool _initTried;
        private static bool _initFailed;
        private static bool _warnedNoTypes;
        private static bool _warnedSlow;
        private static bool _warnedTickException;
        private static bool _warnedSeedFailed;
        private static bool _loggedSeedOnce;
        private static bool _loggedNativeTakeover;

        private static float _lastTickTime = -1f;
        private static int _slowStreak;

        private static float _dockSince = -1f;
        private static bool _nativeRecorderChecked;

        private static bool _armed;
        private static Vector3 _startMouse;
        private static bool _additive;

        // ---- 右键菜单状态
        private static readonly string[] MenuLabels =
        {
            "复制零件（C）",
            "删除零件（X）",
            "选中同 ID 零件",
            "隐藏 / 显示这个零件"
        };
        private static GameObject _contextPart;
        private static string _contextId;
        private static Vector2 _contextGuiPos;
        private static Rect _contextRect;
        private static bool _rcArmed;
        private static Vector3 _rcStart;
        private static bool _warnedMenu;

        private static readonly List<GameObject> BaseSelection = new List<GameObject>(64);
        private static GameObject _basePrimary;

        // ---- 悬停零件 ID（旧版 ACS 的 BuilderMultiTools 有，新版运行时补丁里补回来）
        private static bool _hoverValid;
        private static string _hoverId;
        private static string _hoverName;
        private static string _hoverExtra;
        private static GUIStyle _hoverStyle;
        private static GUIStyle _countStyle;

        // ---- 框选补充命中（记录我们自己播种的那次手势，松手后补漏）
        // 面板开关（船坞工具面板可控）
        private static bool _showHoverId; // m17848：原版本身就有悬浮 ID，插件的不再默认开
        private static bool _showSelectionCount = true;

        /// <summary>悬停时显示零件 ID 浮窗（船坞工具面板可关）。</summary>
        internal static bool ShowHoverId { get { return _showHoverId; } set { _showHoverId = value; if (!value) ClearHover(); } }

        /// <summary>多选时显示「已选 N 件」提示（船坞工具面板可关）。</summary>
        internal static bool ShowSelectionCount { get { return _showSelectionCount; } set { _showSelectionCount = value; } }

        private static bool _seedStarted;
        private static bool _seedWasActive;
        private static Vector3 _seedStartMouse;
        private static Vector3 _seedEndMouse;

        // 原版自己的框选（Shift + 拖拽）也要走一遍补充命中，否则原版漏飞机的问题依旧。
        private static bool _nativeWasActive;
        private static Vector3 _nativeStartMouse;
        private static Vector3 _nativeEndMouse;
        private static bool _loggedExtraHits;

        // ------------------------------------------------------------------ 反射缓存
        private static Type _bcType;
        private static FieldInfo _bcInstanceField;
        private static FieldInfo _bcBuildModeField;
        private static FieldInfo _bcBoxSelectorField;
        private static FieldInfo _bcUsingEditorField;
        private static FieldInfo _bcSelectedObjectsField;
        private static FieldInfo _bcSelectedObjectField;
        private static FieldInfo _bcDistanceThresholdField;
        private static FieldInfo _bcParentField;
        private static PropertyInfo _bcSelectionProperty;
        private static MethodInfo _bcSelectPartMethod;
        private static MethodInfo _bcCopyPartMethod;
        private static MethodInfo _bcDeletePartMethod;
        private static MethodInfo _bcChangeBuildModeMethod;
        private static object _buildModeAddValue;

        private static Type _boxSelectorType;
        private static MethodInfo _boxBeginMethod;
        private static MethodInfo _boxTickMethod;
        private static MethodInfo _boxCancelMethod;
        private static PropertyInfo _boxIsGestureActiveProperty;
        private static PropertyInfo _boxStartMouseProperty;

        private static Type _selectionType;
        private static MethodInfo _selectionClearMethod;
        private static MethodInfo _selectionRestoreMethod;
        private static MethodInfo _selectionAddRangeMethod;
        private static MethodInfo _selectionReplaceMethod;
        private static PropertyInfo _selectionPrimaryProperty;

        private static Type _gizmoSystemType;
        private static PropertyInfo _gizmoSystemInstanceProperty;
        private static FieldInfo _gizmoSystemMouseField;

        private static Type _recorderType;

        // ==================================================================
        // 入口：Suite.Update 每帧调用
        // ==================================================================

        /// <summary>
        /// 每帧调用（必须每帧）。负责：版本判定、反射初始化、拖拽阈值检测，
        /// 以及把「平拖」手势播种给原版 BuilderBoxSelector。
        /// </summary>
        internal static void Tick()
        {
            if (_disabled) return;

            // 旧版 ACS（NativeRocketSupport=true）：引擎侧已有 BuilderMultiTools，本模块整体让行。
            try
            {
                if (!GameCompat.IsNewEngine)
                {
                    _disabled = true;
                    LogInfo("旧版 ACS：引擎侧已实现多选工具，本模块让行。");
                    return;
                }
            }
            catch (Exception)
            {
                _disabled = true;
                return;
            }

            float now = Time.unscaledTime;
            if (!CheckTickCadence(now)) return;

            try
            {
                if (!IsDockScene())
                {
                    ResetGesture();
                    _dockSince = -1f;
                    _nativeRecorderChecked = false;
                    return;
                }

                if (_dockSince < 0f) _dockSince = now;

                if (!EnsureReflection()) return;

                object bc = _bcInstanceField != null ? _bcInstanceField.GetValue(null) : null;
                if (bc == null)
                {
                    ResetGesture();
                    return;
                }

                UpdateBaseSelectionSnapshot(bc);
                CheckNativeRecorder(now);

                HandleContextMenu(bc);
                HandleCopyHotkey(bc);

                string mode = GetBuildModeName(bc);
                UpdateHover(bc, mode);
                CheckSeedFinished(bc);
                TrackNativeGesture(bc);

                if (IsBoxMode(mode) && _contextPart == null)
                {
                    HandleMarquee(bc);
                }
                else
                {
                    ResetGesture();
                }
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedTickException, "Tick 异常（后续仍会继续尝试）: " + ex.Message);
            }
        }

        // ==================================================================
        // 调用节奏检测
        // ==================================================================

        private static bool CheckTickCadence(float now)
        {
            if (_lastTickTime >= 0f)
            {
                float dt = now - _lastTickTime;
                if (dt > SlowTickSeconds)
                {
                    _slowStreak++;
                    if (_slowStreak >= SlowTickLimit)
                    {
                        _disabled = true;
                        WarnOnce(ref _warnedSlow,
                            "检测到 Tick 调用间隔约 " + dt.ToString("0.00") + "s（大于 " +
                            SlowTickSeconds.ToString("0.00") + "s），看起来被接进了 0.5s 定时块。"
                            + "本模块必须每帧调用，已自动停用；请把 BuilderMultiSelect.Tick() 改到 Suite.Update 的每帧块"
                            + "（LineFillTool.Tick() 旁边）。");
                        return false;
                    }
                }
                else
                {
                    _slowStreak = 0;
                }
            }
            _lastTickTime = now;
            return true;
        }

        // ==================================================================
        // 框选手势：arm → 越过阈值 → 播种给原版
        // ==================================================================

        private static void HandleMarquee(object bc)
        {
            object box = _bcBoxSelectorField.GetValue(bc);
            object selection = _bcSelectionProperty.GetValue(bc);
            if (box == null || selection == null) return;

            // Esc：取消正在拖的框选，并把选择恢复到「按下之前」（原版没有这一步）。
            if (Input.GetKeyDown(KeyCode.Escape) && (_armed || _seedStarted))
            {
                bool active = false;
                if (_boxIsGestureActiveProperty != null)
                {
                    object v = _boxIsGestureActiveProperty.GetValue(box);
                    active = v is bool b && b;
                }

                if (active && _boxCancelMethod != null)
                {
                    try { _boxCancelMethod.Invoke(box, null); }
                    catch (Exception) { }
                }

                try { RestoreBaseSelection(selection); }
                catch (Exception) { }

                ResetGesture();
                _seedStarted = false;
                _seedWasActive = false;
                return;
            }

            if (!_armed)
            {
                // 防御：极少数情况下原版 Finish 没跑到（例如场景/模式切换），会残留一个 selecting 手势，
                // 之后原版会一直把平拖当框选。鼠标没按住且原版手势还挂着时，主动 Cancel 掉。
                if (!Input.GetMouseButton(0) && _boxCancelMethod != null && _boxIsGestureActiveProperty != null)
                {
                    object activeStale = _boxIsGestureActiveProperty.GetValue(box);
                    if (activeStale is bool stale && stale)
                    {
                        try { _boxCancelMethod.Invoke(box, null); }
                        catch (Exception) { }
                    }
                }

                if (Input.GetMouseButtonDown(0) && CanArmGesture(bc))
                {
                    _armed = true;
                    _startMouse = Input.mousePosition;
                    _additive = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                }
                return;
            }

            // 松开时还没越界：完全交给原版点击逻辑（单击选择/取消选择）。
            if (!Input.GetMouseButton(0))
            {
                ResetGesture();
                return;
            }

            float threshold = GetDragThreshold(bc);
            float sqr = (Input.mousePosition - _startMouse).sqrMagnitude;
            if (sqr < threshold * threshold) return;

            // 原版可能已经自己开了手势（Shift/多选键位被按住，或键位被改到其它键）。
            bool nativeActive = false;
            if (_boxIsGestureActiveProperty != null)
            {
                object active = _boxIsGestureActiveProperty.GetValue(box);
                nativeActive = active is bool b && b;
            }

            bool additive = _additive;
            ResetGesture();

            if (nativeActive)
            {
                if (!_loggedNativeTakeover)
                {
                    _loggedNativeTakeover = true;
                    LogInfo("原版已自行接管框选手势（多选键被按住？），本次让行给原版。");
                }
                return;
            }

            SeedNativeGesture(box, selection, additive, threshold);
        }

        /// <summary>播种原版框选手势：按 Ctrl 追加时恢复按下前的选择，否则清空后框选（替换语义，与旧版 ACS 一致）。</summary>
        private static void SeedNativeGesture(object box, object selection, bool additive, float threshold)
        {
            try
            {
                if (additive && BaseSelection.Count > 0)
                {
                    RestoreBaseSelection(selection);
                }
                else
                {
                    if (_selectionClearMethod != null) _selectionClearMethod.Invoke(selection, null);
                }

                if (_boxBeginMethod == null) return;
                _boxBeginMethod.Invoke(box, new object[] { _startMouse });
                _seedStarted = true;
                _seedWasActive = false;
                _seedStartMouse = _startMouse;
                _seedEndMouse = Input.mousePosition;

                // 立刻跑一次原版 Tick：同一帧内松开也能被判成 Box（否则会被原版当 Click）。
                if (_boxTickMethod != null)
                {
                    _boxTickMethod.Invoke(box, new object[] { Input.mousePosition, threshold });
                }

                if (!_loggedSeedOnce)
                {
                    _loggedSeedOnce = true;
                    LogInfo("「直接左键拖拽」框选已启用：越过阈值后把手势交给原版 BuilderBoxSelector 完成（矩形/命中/选区更新都是原版逻辑）。");
                }
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedSeedFailed, "播种原版框选手势失败: " + ex.Message);
                ResetGesture();
            }
        }

        private static void RestoreBaseSelection(object selection)
        {
            if (_selectionRestoreMethod != null)
            {
                try
                {
                    _selectionRestoreMethod.Invoke(selection, new object[] { BaseSelection, _basePrimary });
                    return;
                }
                catch (Exception)
                {
                    // 落到 Clear + AddRange
                }
            }
            if (_selectionClearMethod != null) _selectionClearMethod.Invoke(selection, null);
            if (_selectionAddRangeMethod != null)
            {
                _selectionAddRangeMethod.Invoke(selection, new object[] { BaseSelection, true });
            }
        }

        private static bool CanArmGesture(object bc)
        {
            // 原版 Shift（默认多选键）框选：让原版走，避免双份逻辑。
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return false;

            // 原版“编辑器内操作”标志（ConfirmMultiSelection/usingEditor），为真时原版也在屏蔽点选。
            if (_bcUsingEditorField != null)
            {
                object ue = _bcUsingEditorField.GetValue(bc);
                if (ue is bool b && b) return false;
            }

            // 鼠标在 gizmo 上：不能抢。
            if (IsMouseOnGizmo()) return false;

            // 鼠标在 UI 上：与原版 BuilderUpdate 一致。
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return false;

            // 船体根节点还没就绪（不在船坞建造流程里）。
            if (_bcParentField != null)
            {
                object parent = _bcParentField.GetValue(bc);
                if (parent == null) return false;
            }

            return true;
        }

        private static bool IsMouseOnGizmo()
        {
            if (_gizmoSystemInstanceProperty == null || _gizmoSystemMouseField == null) return false;
            try
            {
                object sys = _gizmoSystemInstanceProperty.GetValue(null);
                if (sys == null) return false;
                object v = _gizmoSystemMouseField.GetValue(sys);
                return v is bool b && b;
            }
            catch (Exception)
            {
                // 原版单例 getter 在场景切换瞬间可能抛异常：当作鼠标不在 gizmo 上。
                return false;
            }
        }

        private static float GetDragThreshold(object bc)
        {
            if (_bcDistanceThresholdField == null) return DefaultDragThreshold;
            try
            {
                object v = _bcDistanceThresholdField.GetValue(bc);
                if (v is float f && f > 0.1f) return f;
            }
            catch (Exception)
            {
            }
            return DefaultDragThreshold;
        }

        private static string GetBuildModeName(object bc)
        {
            if (_bcBuildModeField == null) return string.Empty;
            try
            {
                object v = _bcBuildModeField.GetValue(bc);
                return v != null ? v.ToString() : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static void ResetGesture()
        {
            _armed = false;
            _additive = false;
        }

        // ==================================================================
        // 右键菜单（复制 / 删除 / 选中同 ID / 隐藏；最小集，IMGUI）
        // ==================================================================

        private static void HandleContextMenu(object bc)
        {
            if (_contextPart != null)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    CloseContextMenu();
                    return;
                }
                // 点在菜单外就关掉；点在菜单里由 OnGUI 的 GUI.Button 处理。
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
                {
                    Vector2 gui = ToGuiPoint(Input.mousePosition);
                    if (!_contextRect.Contains(gui)) CloseContextMenu();
                }
                return;
            }

            if (IsTyping())
            {
                _rcArmed = false;
                return;
            }
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                _rcArmed = false;
                return;
            }

            if (Input.GetMouseButtonDown(1))
            {
                _rcArmed = true;
                _rcStart = Input.mousePosition;
                return;
            }

            if (!_rcArmed || !Input.GetMouseButtonUp(1)) return;
            _rcArmed = false;

            // 右键拖动是相机旋转，只有“点一下不拖”才弹菜单。
            Vector3 delta = Input.mousePosition - _rcStart;
            if (new Vector2(delta.x, delta.y).magnitude > 6f) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            RaycastHit hit;
            if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out hit, 20000f)) return;
            PartAttribute part = hit.collider.GetComponentInParent<PartAttribute>();
            if (part == null) return;

            if (_bcSelectPartMethod != null)
            {
                try { _bcSelectPartMethod.Invoke(bc, new object[] { part.gameObject }); }
                catch (Exception) { }
            }

            _contextPart = part.gameObject;
            _contextId = part.Id;
            _contextGuiPos = ToGuiPoint(Input.mousePosition);
            BuildMenuRect();
        }

        private static void CloseContextMenu()
        {
            _contextPart = null;
            _contextId = null;
            _contextRect = default(Rect);
        }

        private static void BuildMenuRect()
        {
            const float width = 232f;
            const float itemHeight = 24f;
            float height = 24f + itemHeight * MenuLabels.Length + 6f;
            float x = _contextGuiPos.x;
            float y = _contextGuiPos.y;
            if (x + width > Screen.width) x = Screen.width - width;
            if (y + height > Screen.height) y = Screen.height - height;
            if (x < 0f) x = 0f;
            if (y < 0f) y = 0f;
            _contextRect = new Rect(x, y, width, height);
        }

        /// <summary>OnGUI 里调用（Suite.OnGUI，和 LineFillTool.DrawGui() 并列）。</summary>
        internal static void DrawGui()
        {
            if (!IsDockScene())
            {
                CloseContextMenu();
                ClearHover();
                return;
            }

            // 悬停 ID 与右键菜单互斥：菜单开着时不画悬停框。
            if (_contextPart == null) DrawHoverLabel();

            DrawSelectionCount();

            if (_contextPart == null) return;

            try
            {
                if (_contextRect.width <= 0f) BuildMenuRect();

                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.88f);
                GUI.DrawTexture(_contextRect, Texture2D.whiteTexture);
                GUI.color = old;

                GUI.Label(new Rect(_contextRect.x + 6f, _contextRect.y + 3f, _contextRect.width - 12f, 20f),
                    "ID " + (_contextId ?? "?"));

                for (int i = 0; i < MenuLabels.Length; i++)
                {
                    Rect buttonRect = new Rect(_contextRect.x + 4f, _contextRect.y + 24f + 24f * i,
                        _contextRect.width - 8f, 22f);
                    if (!GUI.Button(buttonRect, MenuLabels[i])) continue;

                    GameObject target = _contextPart;
                    string id = _contextId;
                    CloseContextMenu();
                    ExecuteMenuItem(i, target, id);
                    return;
                }
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedMenu, "右键菜单绘制失败: " + ex.Message);
                CloseContextMenu();
            }
        }

        private static void ExecuteMenuItem(int index, GameObject target, string id)
        {
            object bc = _bcInstanceField != null ? _bcInstanceField.GetValue(null) : null;
            try
            {
                switch (index)
                {
                    case 0:
                        MenuCopy(bc, target);
                        break;
                    case 1:
                        MenuDelete(bc, target);
                        break;
                    case 2:
                        MenuSelectSameId(bc, id);
                        break;
                    case 3:
                        if (target != null) target.SetActive(!target.activeSelf);
                        break;
                }
            }
            catch (Exception ex)
            {
                LogWarn("右键菜单动作失败: " + ex.Message);
            }
        }

        private static void MenuCopy(object bc, GameObject target)
        {
            if (bc == null || target == null || _bcCopyPartMethod == null) return;
            _bcCopyPartMethod.Invoke(bc, new object[] { target });
            if (_bcChangeBuildModeMethod != null && _buildModeAddValue != null)
            {
                _bcChangeBuildModeMethod.Invoke(bc, new object[] { _buildModeAddValue });
            }
        }

        private static void MenuDelete(object bc, GameObject target)
        {
            if (bc == null || target == null) return;
            if (_bcDeletePartMethod != null)
            {
                _bcDeletePartMethod.Invoke(bc, new object[] { target, true });
                return;
            }
            LogWarn("右键删除：Builder_Camera.DeletePart 反射不可用。");
        }

        private static void MenuSelectSameId(object bc, string id)
        {
            if (bc == null || string.IsNullOrEmpty(id) || _bcParentField == null) return;
            Transform parent = _bcParentField.GetValue(bc) as Transform;
            if (parent == null) return;

            PartAttribute[] all = parent.GetComponentsInChildren<PartAttribute>(true);
            List<GameObject> parts = new List<GameObject>();
            for (int i = 0; i < all.Length; i++)
            {
                PartAttribute pa = all[i];
                if (pa != null && pa.gameObject.activeInHierarchy && pa.Id == id) parts.Add(pa.gameObject);
            }
            if (parts.Count == 0) return;

            object selection = _bcSelectionProperty.GetValue(bc);
            if (selection == null) return;
            if (_selectionReplaceMethod != null)
            {
                _selectionReplaceMethod.Invoke(selection, new object[] { parts[0] });
            }
            else if (_selectionClearMethod != null)
            {
                _selectionClearMethod.Invoke(selection, null);
            }
            if (parts.Count > 1 && _selectionAddRangeMethod != null)
            {
                _selectionAddRangeMethod.Invoke(selection, new object[] { parts.GetRange(1, parts.Count - 1), true });
            }
            LogInfo("右键「选中同 ID」：选中 " + parts.Count + " 件（ID " + id + "）。");
        }

        private static bool IsTyping()
        {
            try
            {
                if (EventSystem.current == null) return false;
                GameObject selected = EventSystem.current.currentSelectedGameObject;
                if (selected == null) return false;
                Component[] components = selected.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    Component c = components[i];
                    if (c != null && c.GetType().Name.IndexOf("InputField", StringComparison.Ordinal) >= 0) return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static Vector2 ToGuiPoint(Vector3 mouse)
        {
            return new Vector2(mouse.x, Screen.height - mouse.y);
        }

        // ==================================================================
        // Ctrl 追加用的「按下前选择」快照
        // ==================================================================

        private static void UpdateBaseSelectionSnapshot(object bc)
        {
            if (_armed) return;
            // 鼠标按下/持有的这一帧不更新：快照必须是“按下之前”的选择，
            // 否则会被原版在按下瞬间的 DeselectPart/SelectPart 覆盖，Ctrl 追加就丢底。
            if (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0)) return;

            try
            {
                List<GameObject> src = _bcSelectedObjectsField.GetValue(bc) as List<GameObject>;
                BaseSelection.Clear();
                if (src != null)
                {
                    for (int i = 0; i < src.Count; i++)
                    {
                        GameObject go = src[i];
                        if (go != null) BaseSelection.Add(go);
                    }
                }

                _basePrimary = null;
                if (_selectionPrimaryProperty != null)
                {
                    object sel = _bcSelectionProperty.GetValue(bc);
                    if (sel != null) _basePrimary = _selectionPrimaryProperty.GetValue(sel) as GameObject;
                }
            }
            catch (Exception)
            {
                BaseSelection.Clear();
                _basePrimary = null;
            }
        }

        // ==================================================================
        // 原版整批 gizmo 记录器检测（仅日志，便于新版运行验证）
        // ==================================================================

        private static void CheckNativeRecorder(float now)
        {
            if (_nativeRecorderChecked) return;
            if (_recorderType == null)
            {
                _nativeRecorderChecked = true;
                return;
            }
            if (_dockSince < 0f || now - _dockSince < RecorderCheckDelay) return;
            _nativeRecorderChecked = true;

            try
            {
                UnityEngine.Object inst = UnityEngine.Object.FindObjectOfType(_recorderType);
                if (inst != null)
                {
                    LogInfo("检测到原版 PartTranslationRecorder（批量拖拽记录器）：T/R/U 的整批 gizmo 位移、镜像同步、"
                        + "一条撤销都由原版负责，插件不再重复实现。");
                }
                else
                {
                    LogWarn("船坞里没有找到原版 PartTranslationRecorder：T/R/U 的整批 gizmo 位移应仍可用（Gizmo 自带 "
                        + "PostGizmoTransformedObjectsAction 撤销），但“一次拖拽只产生一条 Builder 撤销 + 镜像同步”可能不生效，"
                        + "请在游戏内按 T 选中多件后拖 gizmo、再 Ctrl+Z 验证，并回报 Lead。");
                }
            }
            catch (Exception ex)
            {
                LogWarn("检测原版 PartTranslationRecorder 失败: " + ex.Message);
            }
        }

        // ==================================================================
        // 反射初始化
        // ==================================================================

        private static bool EnsureReflection()
        {
            if (_initTried) return !_initFailed;
            _initTried = true;

            try
            {
                _bcType = GameCompat.FindType("Builder_Camera");
                if (_bcType == null)
                {
                    _initFailed = true;
                    WarnOnce(ref _warnedNoTypes, "未找到 Builder_Camera 类型，新版船坞框选不可用。");
                    return false;
                }

                const BindingFlags instPub = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                _bcInstanceField = _bcType.GetField("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _bcBuildModeField = _bcType.GetField("buildMode", instPub);
                _bcBoxSelectorField = _bcType.GetField("boxSelector", BindingFlags.Instance | BindingFlags.NonPublic);
                _bcUsingEditorField = _bcType.GetField("usingEditor", BindingFlags.Instance | BindingFlags.NonPublic);
                _bcSelectedObjectsField = _bcType.GetField("selectedObjects", instPub);
                _bcSelectedObjectField = _bcType.GetField("selectedObject", instPub);
                _bcDistanceThresholdField = _bcType.GetField("distanceThreshold", instPub);
                _bcParentField = _bcType.GetField("parent", instPub);
                _bcSelectionProperty = _bcType.GetProperty("Selection", instPub);

                if (_bcBoxSelectorField == null || _bcSelectionProperty == null ||
                    _bcSelectedObjectsField == null || _bcBuildModeField == null || _bcInstanceField == null)
                {
                    _initFailed = true;
                    WarnOnce(ref _warnedNoTypes,
                        "新版 Builder_Camera 上找不到 instance/buildMode/boxSelector/Selection/selectedObjects，"
                        + "原版可能不是预期的多选版本，已停用框选。");
                    return false;
                }

                // ---- BuilderBoxSelector
                _boxSelectorType = _bcBoxSelectorField.FieldType;
                _boxBeginMethod = _boxSelectorType.GetMethod(
                    "Begin", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(Vector3) }, null);
                if (_boxBeginMethod == null)
                {
                    _boxBeginMethod = _boxSelectorType.GetMethod("Begin", BindingFlags.Instance | BindingFlags.Public);
                }
                _boxTickMethod = _boxSelectorType.GetMethod(
                    "Tick", BindingFlags.Instance | BindingFlags.Public, null,
                    new[] { typeof(Vector3), typeof(float) }, null);
                if (_boxTickMethod == null)
                {
                    _boxTickMethod = _boxSelectorType.GetMethod("Tick", BindingFlags.Instance | BindingFlags.Public);
                }
                _boxCancelMethod = _boxSelectorType.GetMethod("Cancel", BindingFlags.Instance | BindingFlags.Public);
                _boxIsGestureActiveProperty = _boxSelectorType.GetProperty("IsGestureActive", BindingFlags.Instance | BindingFlags.Public);
                _boxStartMouseProperty = _boxSelectorType.GetProperty("StartMousePosition", BindingFlags.Instance | BindingFlags.Public);

                if (_boxBeginMethod == null)
                {
                    _initFailed = true;
                    WarnOnce(ref _warnedNoTypes, "BuilderBoxSelector 上找不到 Begin(Vector3)，已停用框选。");
                    return false;
                }

                // ---- BuilderSelection
                _selectionType = _bcSelectionProperty.PropertyType;
                _selectionClearMethod = _selectionType.GetMethod(
                    "Clear", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                _selectionRestoreMethod = _selectionType.GetMethod("Restore", BindingFlags.Instance | BindingFlags.Public);
                _selectionAddRangeMethod = _selectionType.GetMethod("AddRange", BindingFlags.Instance | BindingFlags.Public);
                _selectionPrimaryProperty = _selectionType.GetProperty("Primary", BindingFlags.Instance | BindingFlags.Public);

                // ---- 右键菜单要用的 Builder_Camera 方法 / BuildMode.Add 枚举值（可选，拿不到就跳过对应菜单项）
                try
                {
                    _bcSelectPartMethod = _bcType.GetMethod(
                        "SelectPart", instPub, null, new[] { typeof(GameObject) }, null);
                    _bcCopyPartMethod = _bcType.GetMethod(
                        "CopyPart", BindingFlags.Instance | BindingFlags.NonPublic, null,
                        new[] { typeof(GameObject) }, null);
                    _bcDeletePartMethod = _bcType.GetMethod(
                        "DeletePart", instPub, null, new[] { typeof(GameObject), typeof(bool) }, null);

                    Type buildModeType = _bcType.GetNestedType("BuildMode", BindingFlags.Public | BindingFlags.NonPublic);
                    if (buildModeType != null && buildModeType.IsEnum)
                    {
                        _buildModeAddValue = Enum.Parse(buildModeType, "Add");
                        _bcChangeBuildModeMethod = _bcType.GetMethod(
                            "ChangeBuildMode", BindingFlags.Instance | BindingFlags.NonPublic, null,
                            new[] { buildModeType }, null);
                    }
                }
                catch (Exception)
                {
                    // 菜单项部分不可用：不影响框选主功能。
                }


                // ---- ZigEditor.EditorGizmoSystem（可选；拿不到就当作鼠标不在 gizmo 上）
                _gizmoSystemType = GameCompat.FindType("EditorGizmoSystem");
                if (_gizmoSystemType != null)
                {
                    Type t = _gizmoSystemType;
                    while (t != null && _gizmoSystemInstanceProperty == null)
                    {
                        _gizmoSystemInstanceProperty = t.GetProperty(
                            "Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        t = t.BaseType;
                    }
                    _gizmoSystemMouseField = _gizmoSystemType.GetField(
                        "isMouseOnGizmo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }

                // ---- 原版批量拖拽记录器（仅用于启动日志验证）
                _recorderType = GameCompat.FindType("PartTranslationRecorder");

                LogInfo("新版船坞框选已加载：不按修饰键、直接左键拖拽即可框选；"
                    + "Shift 框选 / X·Delete 批量删除 / T·R·U 整批 gizmo / M 镜像同步仍由原版处理。");
                return true;
            }
            catch (Exception ex)
            {
                _initFailed = true;
                WarnOnce(ref _warnedNoTypes, "反射初始化失败: " + ex.Message);
                return false;
            }
        }

        // ==================================================================
        // C 键复制（旧版 ACS 时代有；原版把 C 占用了就自动让行）
        // ==================================================================

        private static bool? _cKeyFree;
        private static bool _loggedCKey;

        private static void HandleCopyHotkey(object bc)
        {
            if (IsTyping()) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (!Input.GetKeyDown(KeyCode.C)) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return;
            if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
            if (!IsCKeyFree()) return;

            GameObject sel = null;
            if (_bcSelectedObjectField != null) sel = _bcSelectedObjectField.GetValue(bc) as GameObject;
            if (sel == null || _bcCopyPartMethod == null) return;

            try
            {
                _bcCopyPartMethod.Invoke(bc, new object[] { sel });
                if (_bcChangeBuildModeMethod != null && _buildModeAddValue != null)
                {
                    _bcChangeBuildModeMethod.Invoke(bc, new object[] { _buildModeAddValue });
                }

                if (!_loggedCKey)
                {
                    _loggedCKey = true;
                    PartAttribute pa = sel.GetComponent<PartAttribute>();
                    LogInfo("C 键复制已启用（选中零件后按 C 复制一个并进入放置模式）。");
                }
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedMenu, "C 键复制失败: " + ex.Message);
            }
        }

        /// <summary>原版按键绑定里 C 是否被占用（占用就让行，避免抢游戏快捷键）。</summary>
        private static bool IsCKeyFree()
        {
            if (_cKeyFree.HasValue) return _cKeyFree.Value;

            bool free = true;
            try
            {
                Type km = GameCompat.FindType("KeybindManager");
                Type act = GameCompat.FindType("NAGameAction");
                if (km != null && act != null)
                {
                    MethodInfo getPrimary = km.GetMethod("GetPrimary", BindingFlags.Public | BindingFlags.Static);
                    MethodInfo getSecondary = km.GetMethod("GetSecondary", BindingFlags.Public | BindingFlags.Static);
                    if (getPrimary != null && getSecondary != null)
                    {
                        foreach (object action in Enum.GetValues(act))
                        {
                            object primary = getPrimary.Invoke(null, new[] { action });
                            if (CombinationUsesC(primary))
                            {
                                free = false;
                                break;
                            }
                            object secondary = getSecondary.Invoke(null, new[] { action });
                            if (CombinationUsesC(secondary))
                            {
                                free = false;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                free = true;
            }

            _cKeyFree = free;
            return free;
        }

        private static bool CombinationUsesC(object combo)
        {
            if (combo == null) return false;

            Type t = combo.GetType();
            FieldInfo main = t.GetField("MainKey", BindingFlags.Public | BindingFlags.Instance);
            if (main == null) return false;

            object key = main.GetValue(combo);
            if (!(key is KeyCode code) || code != KeyCode.C) return false;

            // 带修饰键的 C 不冲突（例如 Ctrl+C 之类）。
            FieldInfo ctrl = t.GetField("Ctrl", BindingFlags.Public | BindingFlags.Instance);
            FieldInfo alt = t.GetField("Alt", BindingFlags.Public | BindingFlags.Instance);
            FieldInfo shift = t.GetField("Shift", BindingFlags.Public | BindingFlags.Instance);
            if (ctrl != null && ctrl.GetValue(combo) is bool c && c) return false;
            if (alt != null && alt.GetValue(combo) is bool a && a) return false;
            if (shift != null && shift.GetValue(combo) is bool s && s) return false;

            return true;
        }

        // ==================================================================
        // 悬停零件 ID（旧版 ACS 的 BuilderMultiTools 有，换成运行时补丁后丢了）
        // ==================================================================

        private static void ClearHover()
        {
            _hoverValid = false;
            _hoverId = null;
            _hoverName = null;
            _hoverExtra = null;
        }

        private static void UpdateHover(object bc, string mode)
        {
            ClearHover();
            if (!_showHoverId) return;

            if (string.Equals(mode, "Delete", StringComparison.Ordinal)) return;
            if (_contextPart != null) return;
            if (IsTyping()) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (IsMouseOnGizmo()) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            RaycastHit hit;
            if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out hit, 20000f)) return;

            PartAttribute part = hit.collider.GetComponentInParent<PartAttribute>();
            if (part == null) return;

            _hoverValid = true;
            _hoverId = part.Id;

            // 名称：原版件走本地化表 n<id>；模组件走 Mod_Manager 的零件名；取不到就只显示 ID。
            string name = null;
            try
            {
                if (part.isModPart)
                {
                    if (Mod_Manager.instance != null) name = Mod_Manager.instance.GetModPartName(part.Id);
                }
                else
                {
                    name = TranslationEngine.Instance.Trans["n" + part.Id];
                    if (!string.IsNullOrEmpty(name) && name.StartsWith("{", StringComparison.Ordinal)) name = null;
                }
            }
            catch (Exception)
            {
            }
            _hoverName = name;

            _hoverExtra = (part.isModPart && !string.IsNullOrEmpty(part.modName)) ? ("[MOD] " + part.modName) : null;
        }

        private static void DrawHoverLabel()
        {
            if (!_hoverValid || string.IsNullOrEmpty(_hoverId)) return;

            try
            {
                if (_hoverStyle == null)
                {
                    _hoverStyle = new GUIStyle(GUI.skin.label);
                    _hoverStyle.fontSize = 12;
                    _hoverStyle.richText = true;
                    _hoverStyle.normal.textColor = Color.white;
                }

                string text = "ID " + _hoverId;
                if (!string.IsNullOrEmpty(_hoverName)) text += "\n" + _hoverName;
                if (!string.IsNullOrEmpty(_hoverExtra)) text += "\n" + _hoverExtra;

                Vector2 point = Input.mousePosition;
                Vector2 pos = new Vector2(point.x + 20f, (float)Screen.height - point.y + 20f);
                Vector2 size = _hoverStyle.CalcSize(new GUIContent(text));

                float w = size.x + 12f;
                float h = size.y + 8f;
                if (pos.x + w > Screen.width) pos.x = Screen.width - w - 4f;
                if (pos.y + h > Screen.height) pos.y = Screen.height - h - 4f;

                Rect box = new Rect(pos.x, pos.y, w, h);
                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.72f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(box.x + 6f, box.y + 4f, size.x, size.y), text, _hoverStyle);
            }
            catch (Exception)
            {
                // 悬停框只是显示，出错不打断船坞。
            }
        }

        /// <summary>左下角显示「已选 N 个零件」（旧版 ACS 的批量工具面板有这个提示）。</summary>
        private static void DrawSelectionCount()
        {
            if (!_showSelectionCount) return;

            try
            {
                if (_bcSelectedObjectsField == null || _bcInstanceField == null) return;

                object bc = _bcInstanceField.GetValue(null);
                if (bc == null) return;

                List<GameObject> list = _bcSelectedObjectsField.GetValue(bc) as List<GameObject>;
                if (list == null || list.Count <= 1) return;

                if (_countStyle == null)
                {
                    _countStyle = new GUIStyle(GUI.skin.label);
                    _countStyle.fontSize = 13;
                    _countStyle.fontStyle = FontStyle.Bold;
                    _countStyle.normal.textColor = new Color(0.55f, 0.92f, 1f);
                }

                string text = "已选 " + list.Count + " 个零件（X / Delete 批量删除，T / R / U 整批 gizmo）";
                Vector2 size = _countStyle.CalcSize(new GUIContent(text));
                Rect box = new Rect(12f, Screen.height - 34f, size.x + 14f, size.y + 8f);

                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(box.x + 7f, box.y + 4f, size.x, size.y), text, _countStyle);
            }
            catch (Exception)
            {
            }
        }

        // ==================================================================
        // 框选补充命中（原版只按 BoxCollider 的 AABB，容易漏细长/镂空件）
        // ==================================================================

        private static bool IsBoxMode(string mode)
        {
            return string.Equals(mode, "Select", StringComparison.Ordinal)
                || string.Equals(mode, "Move", StringComparison.Ordinal)
                || string.Equals(mode, "Rotate", StringComparison.Ordinal)
                || string.Equals(mode, "Scale", StringComparison.Ordinal);
        }

        private static void CheckSeedFinished(object bc)
        {
            if (!_seedStarted) return;

            bool active = false;
            if (_bcBoxSelectorField != null)
            {
                object box = _bcBoxSelectorField.GetValue(bc);
                if (box != null && _boxIsGestureActiveProperty != null)
                {
                    object v = _boxIsGestureActiveProperty.GetValue(box);
                    active = v is bool b && b;
                }
            }

            if (active)
            {
                _seedWasActive = true;
                _seedEndMouse = Input.mousePosition;
                return;
            }

            _seedStarted = false;
            if (!_seedWasActive) return;
            _seedWasActive = false;

            try
            {
                MergeExtraHits(bc, _seedStartMouse, _seedEndMouse);
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedSeedFailed, "框选补充命中失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 原版自己的框选（Shift + 拖拽）结束时也补一遍：原版 CollectHits 只看直接子物体 +
        /// 自带 BoxCollider，飞机在更深层、碰撞体在子模型上，必然漏选。
        /// </summary>
        private static void TrackNativeGesture(object bc)
        {
            if (_seedStarted) return; // 平拖路径由 CheckSeedFinished 负责，避免重复补

            object box = _bcBoxSelectorField != null ? _bcBoxSelectorField.GetValue(bc) : null;
            if (box == null) return;

            bool active = false;
            if (_boxIsGestureActiveProperty != null)
            {
                object v = _boxIsGestureActiveProperty.GetValue(box);
                active = v is bool b && b;
            }

            if (active)
            {
                _nativeWasActive = true;
                if (_boxStartMouseProperty != null)
                {
                    object s = _boxStartMouseProperty.GetValue(box);
                    if (s is Vector3 sv) _nativeStartMouse = sv;
                }
                _nativeEndMouse = Input.mousePosition;
                return;
            }

            if (!_nativeWasActive) return;
            _nativeWasActive = false;

            float threshold = GetDragThreshold(bc);
            if ((_nativeEndMouse - _nativeStartMouse).sqrMagnitude < threshold * threshold) return;

            try
            {
                MergeExtraHits(bc, _nativeStartMouse, _nativeEndMouse);
            }
            catch (Exception ex)
            {
                WarnOnce(ref _warnedSeedFailed, "框选补充命中失败: " + ex.Message);
            }
        }

        private static void MergeExtraHits(object bc, Vector3 startMouse, Vector3 endMouse)
        {
            if (_bcParentField == null || _bcSelectedObjectsField == null || _selectionAddRangeMethod == null) return;

            Transform parent = _bcParentField.GetValue(bc) as Transform;
            if (parent == null) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            float minX = Mathf.Min(startMouse.x, endMouse.x) - 2f;
            float maxX = Mathf.Max(startMouse.x, endMouse.x) + 2f;
            float minY = Mathf.Min(startMouse.y, endMouse.y) - 2f;
            float maxY = Mathf.Max(startMouse.y, endMouse.y) + 2f;
            if (maxX - minX < 4f || maxY - minY < 4f) return;

            List<GameObject> selected = _bcSelectedObjectsField.GetValue(bc) as List<GameObject>;
            if (selected == null) return;

            object selection = _bcSelectionProperty.GetValue(bc);
            if (selection == null) return;

            List<GameObject> extra = new List<GameObject>(16);
            HashSet<GameObject> seen = new HashSet<GameObject>(16);
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                GameObject go = child.gameObject;
                if (!go.activeInHierarchy) continue;
                if (go.GetComponent<PartAttribute>() == null && go.GetComponent<Aircraft_Rts>() == null) continue;
                if (selected.Contains(go) || !seen.Add(go)) continue;

                if (!ScreenBoundsOverlap(cam, go, minX, maxX, minY, maxY)) continue;
                extra.Add(go);
            }

            // 飞机有时不在 shipRoot 的直接子物体里（挂在挂架/机库节点下，Aircraft_Rts 在更深层），
            // 原版 CollectHits 只看直接子物体与自身的 BoxCollider，所以框选经常选不到飞机。
            Aircraft_Rts[] planes = parent.GetComponentsInChildren<Aircraft_Rts>(true);
            for (int i = 0; i < planes.Length; i++)
            {
                Aircraft_Rts ac = planes[i];
                if (ac == null) continue;

                PartAttribute pa = ac.GetComponent<PartAttribute>();
                GameObject go = pa != null ? pa.gameObject : ac.gameObject;
                if (!go.activeInHierarchy) continue;
                if (selected.Contains(go) || !seen.Add(go)) continue;

                if (!ScreenBoundsOverlap(cam, go, minX, maxX, minY, maxY)) continue;
                extra.Add(go);
            }

            if (extra.Count == 0) return;

            int aircraftHits = 0;
            for (int i = 0; i < extra.Count; i++)
            {
                if (extra[i].GetComponent<Aircraft_Rts>() != null) aircraftHits++;
            }

            _selectionAddRangeMethod.Invoke(selection, new object[] { extra, true });

            if (!_loggedExtraHits)
            {
                _loggedExtraHits = true;
                LogInfo("框选补充命中：原版按 BoxCollider 判定漏掉的 " + extra.Count + " 个零件/飞机也已加入选区（其中飞机 " + aircraftHits + " 架）"
                    + "（细长/镂空/无碰撞体的件）。");
            }
        }

        /// <summary>用零件 Renderer 的世界包围盒 8 个角投屏，判断屏幕矩形是否和框选矩形相交。</summary>
        private static bool ScreenBoundsOverlap(Camera cam, GameObject go, float minX, float maxX, float minY, float maxY)
        {
            Renderer renderer = go.GetComponentInChildren<Renderer>(true);
            Vector3 center;
            Vector3 extents;

            if (renderer != null)
            {
                Bounds b = renderer.bounds;
                center = b.center;
                extents = b.extents;
            }
            else
            {
                center = go.transform.position;
                extents = Vector3.zero;
            }

            float sxMin = float.MaxValue;
            float syMin = float.MaxValue;
            float sxMax = float.MinValue;
            float syMax = float.MinValue;

            for (int c = 0; c < 8; c++)
            {
                Vector3 world = new Vector3(
                    center.x + (((c & 1) == 0) ? -extents.x : extents.x),
                    center.y + (((c & 2) == 0) ? -extents.y : extents.y),
                    center.z + (((c & 4) == 0) ? -extents.z : extents.z));

                Vector3 sp = cam.WorldToScreenPoint(world);
                if (sp.z <= 0f) return false;
                if (sp.x < sxMin) sxMin = sp.x;
                if (sp.x > sxMax) sxMax = sp.x;
                if (sp.y < syMin) syMin = sp.y;
                if (sp.y > syMax) syMax = sp.y;
            }

            return sxMax >= minX && sxMin <= maxX && syMax >= minY && syMin <= maxY;
        }

        // ==================================================================
        // 工具
        // ==================================================================

        private static bool IsDockScene()
        {
            try
            {
                return SceneManager.GetActiveScene().name == "Dock";
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void WarnOnce(ref bool flag, string message)
        {
            if (flag) return;
            flag = true;
            LogWarn(message);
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
