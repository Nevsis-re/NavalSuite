using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 船坞「画线填充」工具：手动输入起点/终点坐标与间隔，沿两点直线等距复制指定零件。
    /// - 模板：优先用「零件ID」文本框；留空时用船坞里当前选中的零件（复制它的 ID、旋转、缩放、材质、颜色、装甲等）。
    /// - 飞机（Aircraft_Rts）不能直接复制已放置的实例（会带上运行时组件/机库状态），
    ///   改为走原版放置路径：Mod_Manager.LoadPart + CustomInstantiate 从预制体建件，再拷外观与折叠状态。
    /// - 坐标 = 舰体局部坐标（与零件 Inspector 里的 Position 同一套数值）。
    /// - 生成动作延迟到 Tick 执行（不在 IMGUI 回调里做 Instantiate/撤销/刷新），避免原生崩溃。
    /// - 整批生成只产生一条撤销记录（Ctrl+Z 一次全撤）。
    /// </summary>
    internal static class LineFillTool
    {
        private const int MaxParts = 400;
        private const int WindowId = 19526;
        private const string LogTag = "[画线填充] ";

        private static bool _visible; // m17848：默认收起，由船坞「工具」面板按需打开
        private static bool _collapsed;
        private static bool _rectInit;
        private static Rect _rect = new Rect(-1f, -1f, 396f, 322f);

        // 原版风格控件（VanillaUi）
        private static NavalSuite.VanillaUi.Panel _panel;
        private static UnityEngine.UI.Text _templateText;
        private static UnityEngine.UI.InputField _partIdInput;
        private static UnityEngine.UI.Toggle _includeEndToggle;
        private static UnityEngine.UI.Text _previewText;
        private static UnityEngine.UI.Button _generateButton;

        private static Font _font;
        private static bool _fontTried;

        private static string _partId = "";
        private static string _startX = "";
        private static string _startY = "";
        private static string _startZ = "";
        private static string _endX = "";
        private static string _endY = "";
        private static string _endZ = "";
        private static string _spacing = "5";
        private static bool _includeEnd = true;

        private static GameObject _lastAutoFillGo;
        private static bool _pendingGenerate;
        private static bool _warnedNullBc;

        /// <summary>输出画线填充工具的加载提示。</summary>
        internal static void Init()
        {
            LogInfo("画线填充工具已加载：选中零件或填写零件 ID，填起点/终点/间隔，点「生成」。");
        }

        // ------------------------------------------------------------------ 延迟生成

        /// <summary>由 Suite.Update 每帧调用：面板上的「生成」只排一个标记，真正的实例化在帧末（逻辑帧）执行。</summary>
        /// <summary>船坞工具面板用：打开画线填充面板。</summary>
        internal static void OpenWindow()
        {
            _visible = true;
            _collapsed = false;
            _rectInit = false;
        }

        /// <summary>执行待处理的生成请求。</summary>
        internal static void Tick()
        {
            if (!_pendingGenerate) return;
            _pendingGenerate = false;

            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null)
            {
                LogWarn("收到生成请求，但当前不在船坞（Builder_Camera/parent 为空），已丢弃。");
                return;
            }

            try
            {
                DoGenerate(bc);
            }
            catch (Exception ex)
            {
                LogWarn("生成过程中抛出异常: " + ex);
                Report("生成失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 绘制

        /// <summary>绘制画线填充面板。</summary>
        internal static void DrawGui()
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) { CloseUi(); return; }
            if (!_visible) { CloseUi(); return; }
            if (NavalSuite.DockModal.Open()) { if (_panel != null) _panel.SetVisible(false); return; }
            if (_panel == null) BuildUi(bc);
            if (_panel == null) return;
            _panel.SetVisible(true);
            RefreshUi(bc);
        }

        private static void CloseUi()
        {
            if (_panel != null) { NavalSuite.VanillaUi.Close(_panel); _panel = null; }
        }

        private static void BuildUi(Builder_Camera bc)
        {
            try
            {
                _panel = NavalSuite.VanillaUi.CreatePanel("画线填充", 300f, 110f, 460f, 470f, delegate { _visible = false; _panel = null; });
                if (_panel == null) return;

                _templateText = NavalSuite.VanillaUi.Label(_panel, 14f, 44f, 432f, 30f, "", 15);
                NavalSuite.VanillaUi.Label(_panel, 14f, 78f, 56f, 30f, "模板ID", 15);
                _partIdInput = NavalSuite.VanillaUi.Input(_panel, 74f, 78f, 120f, 30f, _partId, delegate (string v) { _partId = v; });
                NavalSuite.VanillaUi.Label(_panel, 204f, 78f, 242f, 30f, "留空 = 用选中的零件", 14, TextAnchor.MiddleLeft, new Color(0.72f, 0.76f, 0.82f));

                NavalSuite.VanillaUi.Button(_panel, 14f, 116f, 206f, 37f, "选中件坐标 → 起点", delegate { FillFromSelection(toStart: true); });
                NavalSuite.VanillaUi.Button(_panel, 228f, 116f, 206f, 37f, "选中件坐标 → 终点", delegate { FillFromSelection(toStart: false); });

                BuildAxisRow("起点", 163f, delegate { return _startX; }, delegate (string v) { _startX = v; }, delegate { return _startY; }, delegate (string v) { _startY = v; }, delegate { return _startZ; }, delegate (string v) { _startZ = v; });
                BuildAxisRow("终点", 201f, delegate { return _endX; }, delegate (string v) { _endX = v; }, delegate { return _endY; }, delegate (string v) { _endY = v; }, delegate { return _endZ; }, delegate (string v) { _endZ = v; });

                NavalSuite.VanillaUi.Label(_panel, 14f, 239f, 40f, 30f, "间隔", 15);
                NavalSuite.VanillaUi.Input(_panel, 58f, 239f, 90f, 30f, _spacing, delegate (string v) { _spacing = v; });
                _includeEndToggle = NavalSuite.VanillaUi.Toggle(_panel, 158f, 235f, 150f, 37f, "包含终点", _includeEnd, delegate (bool on) { _includeEnd = on; });

                _previewText = NavalSuite.VanillaUi.Label(_panel, 14f, 284f, 432f, 30f, "", 15);
                _generateButton = NavalSuite.VanillaUi.Button(_panel, 14f, 322f, 140f, 37f, "生成", delegate { _pendingGenerate = true; });
                NavalSuite.VanillaUi.Button(_panel, 162f, 322f, 100f, 37f, "收起", delegate { _visible = false; CloseUi(); });

                NavalSuite.VanillaUi.Label(_panel, 14f, 369f, 432f, 46f, "坐标＝舰体局部坐标（同零件 Position）。间隔与前两点同单位。\n一次生成可撤销（Ctrl+Z）；镜像模式下不会自动补镜像件。", 14, TextAnchor.UpperLeft, new Color(0.66f, 0.70f, 0.76f));
                NavalSuite.VanillaUi.Label(_panel, 14f, 419f, 432f, 40f, "飞机按原版放置流程生成（不复制已放置实例），落舰后可用中队面板指派。", 14, TextAnchor.UpperLeft, new Color(0.66f, 0.70f, 0.76f));
            }
            catch (Exception ex)
            {
                if (!_warnedNullBc) { _warnedNullBc = true; LogWarn("面板创建失败: " + ex.Message); }
                CloseUi();
            }
        }

        private static void BuildAxisRow(string label, float top, Func<string> getX, Action<string> setX, Func<string> getY, Action<string> setY, Func<string> getZ, Action<string> setZ)
        {
            NavalSuite.VanillaUi.Label(_panel, 14f, top, 40f, 30f, label, 15);
            NavalSuite.VanillaUi.Label(_panel, 56f, top, 16f, 30f, "X", 14);
            NavalSuite.VanillaUi.Input(_panel, 72f, top, 86f, 30f, getX(), delegate (string v) { setX(v); });
            NavalSuite.VanillaUi.Label(_panel, 166f, top, 16f, 30f, "Y", 14);
            NavalSuite.VanillaUi.Input(_panel, 182f, top, 86f, 30f, getY(), delegate (string v) { setY(v); });
            NavalSuite.VanillaUi.Label(_panel, 276f, top, 16f, 30f, "Z", 14);
            NavalSuite.VanillaUi.Input(_panel, 292f, top, 86f, 30f, getZ(), delegate (string v) { setZ(v); });
        }

        private static void RefreshUi(Builder_Camera bc)
        {
            try
            {
                SyncIdFromSelection(bc);
                PartAttribute selected = FindSelectionPart(bc);
                if (_templateText != null)
                {
                    _templateText.text = selected != null
                        ? ("当前选中：" + DisplayName(selected) + (IsAircraft(selected) ? "（飞机）" : ""))
                        : "当前未选中零件（可直接填零件 ID）";
                }
                if (_previewText != null) _previewText.text = PreviewText();
                if (_generateButton != null)
                {
                    UnityEngine.UI.Text t = _generateButton.GetComponentInChildren<UnityEngine.UI.Text>(true);
                    if (t != null) t.text = _pendingGenerate ? "生成中…" : "生成";
                    bool hasTemplate = selected != null || !string.IsNullOrEmpty(TrimId());
                    _generateButton.interactable = hasTemplate;
                }
            }
            catch (Exception) { }
        }

        private static string PreviewText()
        {
            Vector3 start, end;
            float spacing;
            if (!TryReadPoints(out start, out end, out spacing)) return "预计：坐标/间隔未填好";
            float len = Vector3.Distance(start, end);
            int count = CountOf(len, spacing);
            return string.Format(CultureInfo.InvariantCulture,
                "预计：{0} 个（长度 {1:0.##}，间隔 {2:0.###}）", count, len, spacing);
        }

        // ------------------------------------------------------------------ 交互

        private static void SyncIdFromSelection(Builder_Camera bc)
        {
            GameObject sel = bc != null ? bc.selectedObject : null;
            if (sel == _lastAutoFillGo) return;
            _lastAutoFillGo = sel;
            if (sel == null) return;
            PartAttribute pa = FindPart(sel);
            if (pa != null && !string.IsNullOrEmpty(pa.Id)) _partId = pa.Id;
        }

        private static void FillFromSelection(bool toStart)
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.selectedObject == null)
            {
                Report("没有选中零件：先在船坞里点选一个零件");
                return;
            }
            Vector3 local = bc.parent.InverseTransformPoint(bc.selectedObject.transform.position);
            if (toStart)
            {
                _startX = Fmt(local.x);
                _startY = Fmt(local.y);
                _startZ = Fmt(local.z);
            }
            else
            {
                _endX = Fmt(local.x);
                _endY = Fmt(local.y);
                _endZ = Fmt(local.z);
            }
        }

        // ------------------------------------------------------------------ 生成

        /// <summary>模板描述：可能来自选中的已放置零件（Go != null），也可能只有 ID（Go == null）。</summary>
        private sealed class TemplateInfo
        {
            /// <summary>模板零件。</summary>
            internal PartAttribute Part;
            /// <summary>模板物体。</summary>
            internal GameObject Go;
            /// <summary>模板零件 ID。</summary>
            internal string Id;
            /// <summary>是否来自 MOD。</summary>
            internal bool IsMod;
            /// <summary>MOD 名称。</summary>
            internal string ModName;
            /// <summary>飞机模板组件。</summary>
            internal Aircraft_Rts Aircraft;

            /// <summary>返回模板来源描述。</summary>
            internal string Describe()
            {
                return "ID=" + Id
                    + " mod=" + IsMod + (IsMod ? "(" + ModName + ")" : "")
                    + " 飞机=" + (Aircraft != null)
                    + " 来源=" + (Go != null ? "选中件" : "零件ID");
            }
        }

        private static void DoGenerate(Builder_Camera bc)
        {
            Vector3 start, end;
            float spacing;
            if (!TryReadPoints(out start, out end, out spacing))
            {
                LogWarn("起点/终点/间隔不合法（间隔必须大于 0），已取消。");
                Report("起点/终点/间隔填写不合法（间隔必须大于 0）");
                return;
            }

            float len = Vector3.Distance(start, end);
            if (len < 0.001f)
            {
                LogWarn("起点和终点重合，已取消。");
                Report("起点和终点重合，无法画线");
                return;
            }

            List<Vector3> points = BuildPoints(start, end, spacing, _includeEnd);
            if (points.Count == 0)
            {
                LogWarn("间隔太大，线路上放不下任何零件，已取消。");
                Report("间隔太大，线路上放不下任何零件");
                return;
            }

            if (points.Count > MaxParts)
            {
                LogInfo("预计 " + points.Count + " 个，超过上限 " + MaxParts + "，已截断。");
                points.RemoveRange(MaxParts, points.Count - MaxParts);
            }

            TemplateInfo tpl;
            string why;
            if (!ResolveTemplate(bc, out tpl, out why))
            {
                LogWarn("模板无效：" + why);
                Report("模板无效：" + why);
                return;
            }

            // 飞机一律走预制体路径；只有「选中了已放置零件且不是飞机」时才克隆实例。
            bool prefabMode = tpl.Aircraft != null || tpl.Go == null;
            LogInfo("开始生成：" + tpl.Describe() + " 模式=" + (prefabMode ? "预制体" : "克隆实例")
                + " 数量=" + points.Count + " 间隔=" + Fmt(spacing)
                + " 起点=" + FmtVec(start) + " 终点=" + FmtVec(end));

            if (prefabMode)
            {
                GenerateFromPrefab(bc, tpl, points, start, end, spacing);
            }
            else
            {
                GenerateByClone(bc, tpl, points, start, end, spacing);
            }
        }

        private static bool ResolveTemplate(Builder_Camera bc, out TemplateInfo tpl, out string why)
        {
            tpl = null;
            why = null;

            string typedId = TrimId();
            if (!string.IsNullOrEmpty(typedId))
            {
                bool isMod = false;
                string modName = "";
                if (Resources.Load<GameObject>("Parts/" + typedId) == null)
                {
                    if (!TryFindModPart(typedId, out modName))
                    {
                        why = "零件 ID " + typedId + " 既不是原版零件，也不在任何已装模组里";
                        return false;
                    }
                    isMod = true;
                }

                TemplateInfo info = new TemplateInfo();
                info.Id = typedId;
                info.IsMod = isMod;
                info.ModName = modName;

                // 若选中的恰好是同一个零件，还能从它身上拷外观/折叠状态。
                PartAttribute selected = FindSelectionPart(bc);
                if (selected != null && selected.Id == typedId)
                {
                    info.Go = selected.gameObject;
                    info.Part = selected;
                    info.Aircraft = FindAircraft(selected.gameObject);
                }
                tpl = info;
                return true;
            }

            PartAttribute sel = FindSelectionPart(bc);
            if (sel == null || string.IsNullOrEmpty(sel.Id))
            {
                why = "没有选中零件，也没有填零件 ID";
                return false;
            }

            TemplateInfo t2 = new TemplateInfo();
            t2.Id = sel.Id;
            t2.IsMod = sel.isModPart;
            t2.ModName = sel.modName ?? "";
            t2.Part = sel;
            t2.Go = sel.gameObject;
            t2.Aircraft = FindAircraft(sel.gameObject);
            tpl = t2;
            return true;
        }

        private static bool TryFindModPart(string id, out string modName)
        {
            modName = "";
            Mod_Manager mm = Mod_Manager.instance;
            if (mm == null || mm.modPartDictionary == null) return false;
            for (int i = 0; i < mm.modPartDictionary.Count; i++)
            {
                ModPart part = mm.modPartDictionary[i];
                if (part.id == id)
                {
                    modName = part.abName ?? "";
                    return true;
                }
            }
            return false;
        }

        /// <summary>从预制体创建（飞机 / 只有 ID 的情况）：走原版 LoadPart + CustomInstantiate。</summary>
        private static void GenerateFromPrefab(Builder_Camera bc, TemplateInfo tpl,
            List<Vector3> points, Vector3 start, Vector3 end, float spacing)
        {
            Mod_Manager mm = Mod_Manager.instance;
            if (mm == null)
            {
                LogWarn("Mod_Manager.instance 为空，无法从预制体加载零件。");
                Report("Mod_Manager 未就绪，无法加载零件");
                return;
            }

            GameObject prefab = mm.LoadPart(tpl.IsMod, tpl.Id, tpl.ModName ?? "");
            if (prefab == null)
            {
                LogWarn("加载预制体失败：ID=" + tpl.Id + " mod=" + tpl.IsMod + " modName=" + (tpl.ModName ?? ""));
                Report("加载零件预制体失败（ID " + tpl.Id + "），详见日志");
                return;
            }

            Vector3 scale = tpl.Go != null ? tpl.Go.transform.localScale : Vector3.one;
            Quaternion rot = tpl.Go != null ? tpl.Go.transform.rotation : Quaternion.identity;

            List<IBuildCommand> commands = new List<IBuildCommand>(points.Count);
            List<GameObject> created = new List<GameObject>(points.Count);
            int aircraftCount = 0;

            try
            {
                for (int i = 0; i < points.Count; i++)
                {
                    GameObject go = Mod_Manager.CustomInstantiate(prefab, tpl.IsMod);
                    if (go == null) throw new Exception("CustomInstantiate 返回 null");
                    go.name = prefab.name;
                    go.SetActive(false);
                    go.transform.SetParent(bc.parent, false);
                    go.transform.localPosition = points[i];
                    go.transform.rotation = rot;
                    go.transform.localScale = scale;

                    PartAttribute pa = go.GetComponent<PartAttribute>();
                    if (pa != null) CopyAppearance(pa, tpl, bc, go);

                    Aircraft_Rts ac = go.GetComponent<Aircraft_Rts>();
                    if (ac != null)
                    {
                        // 未指派到任何中队、也不是机库里的备机：落舰即为一架可指派的甲板飞机。
                        ac.inHangar = false;
                        ac.assignedDockSquadron = null;
                        ac.inSquadron = false;
                        if (tpl.Aircraft != null)
                        {
                            try { ac.CopyFoldStatus(tpl.Aircraft); } catch (Exception ex) { LogWarn("拷贝折叠状态失败: " + ex.Message); }
                            try
                            {
                                if (!string.IsNullOrEmpty(tpl.Aircraft.trailColorString)) ac.SetTrailColor(tpl.Aircraft.trailColorString);
                            }
                            catch (Exception ex) { LogWarn("拷贝尾迹颜色失败: " + ex.Message); }
                        }
                        aircraftCount++;
                    }

                    if (pa != null)
                    {
                        pa.InstanceId = -1;
                        bc.RegisterPartInstance(pa);
                    }

                    created.Add(go);
                    commands.Add(new AddPartCommand(go));
                }

                if (UndoRedoManager.instance != null) UndoRedoManager.instance.ExecuteCommands(commands, canUndo: true);
                else for (int i = 0; i < commands.Count; i++) commands[i].Do();
            }
            catch (Exception ex)
            {
                for (int i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
                }
                LogWarn("从预制体生成失败: " + ex);
                Report("生成失败：" + ex.Message);
                return;
            }

            AfterGenerate(bc, aircraftCount, points.Count, tpl.Id, spacing);
        }

        /// <summary>克隆已放置的实例（非飞机）：沿用原版复制方式，材质/颜色/装甲/顶点数据都会一起带过去。</summary>
        private static void GenerateByClone(Builder_Camera bc, TemplateInfo tpl,
            List<Vector3> points, Vector3 start, Vector3 end, float spacing)
        {
            GameObject templateGo = tpl.Go;
            if (templateGo == null)
            {
                LogWarn("克隆模式下模板实例为空，已取消。");
                Report("模板实例为空");
                return;
            }

            List<IBuildCommand> commands = new List<IBuildCommand>(points.Count);
            List<GameObject> created = new List<GameObject>(points.Count);
            Transform templateTransform = templateGo.transform;
            Vector3 scale = templateTransform.localScale;
            Quaternion worldRotation = templateTransform.rotation;

            // 原版选中零件时会把材质换成 Materials/preview 高亮材质，直接克隆会把高亮材质一起复制走；
            // 所以先把选择取消（恢复真实材质），克隆完再把模板选回去。
            bool restoreSelection = bc.selectedObject == templateGo;
            if (restoreSelection)
            {
                try
                {
                    bc.DeselectPart();
                }
                catch (Exception ex)
                {
                    LogWarn("取消选中模板失败（填充件可能带上预览高亮材质）: " + ex.Message);
                    restoreSelection = false;
                }
            }

            try
            {
                for (int i = 0; i < points.Count; i++)
                {
                    GameObject clone = UnityEngine.Object.Instantiate(templateGo);
                    clone.name = templateGo.name;
                    clone.SetActive(false);
                    clone.transform.SetParent(bc.parent, false);
                    clone.transform.localPosition = points[i];
                    clone.transform.rotation = worldRotation;
                    clone.transform.localScale = scale;

                    PartAttribute clonePart = clone.GetComponent<PartAttribute>();
                    if (clonePart != null)
                    {
                        clonePart.InstanceId = -1;
                        bc.RegisterPartInstance(clonePart);
                    }
                    created.Add(clone);
                    commands.Add(new AddPartCommand(clone));
                }

                if (UndoRedoManager.instance != null)
                {
                    UndoRedoManager.instance.ExecuteCommands(commands, canUndo: true);
                }
                else
                {
                    for (int i = 0; i < commands.Count; i++) commands[i].Do();
                }
            }
            catch (Exception ex)
            {
                for (int i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
                }
                LogWarn("生成失败: " + ex);
                Report("生成失败：" + ex.Message);
                return;
            }
            finally
            {
                if (restoreSelection && templateGo != null)
                {
                    try { bc.SelectPart(templateGo); }
                    catch (Exception ex) { LogWarn("恢复模板选中失败: " + ex.Message); }
                }
            }

            AfterGenerate(bc, 0, points.Count, tpl.Id, spacing);
        }

        private static void CopyAppearance(PartAttribute pa, TemplateInfo tpl, Builder_Camera bc, GameObject go)
        {
            try
            {
                Material dock = bc != null ? bc.dockMat : null;
                GameCompat.ApplyAppearance(pa, tpl.Part, dock);
            }
            catch (Exception ex) { LogWarn("套用外观失败: " + ex.Message); }

            PartAttribute src = tpl.Part;
            if (src == null) return;

            pa.armor = src.armor;
            pa.deckType = src.deckType;
            pa.isLight = src.isLight;
            pa.specularLevel = src.specularLevel;

            // 顶点编辑船体 / 可调节船体：从预制体建件时要把形状数据拷过去，否则是一个默认方块。
            try
            {
                VertexEditHull dstHull = go.GetComponent<VertexEditHull>();
                VertexEditHull srcHull = src.GetComponent<VertexEditHull>();
                if (dstHull != null && srcHull != null)
                {
                    dstHull.CopyHull(srcHull);
                    dstHull.RebuildMesh();
                }
                AdjustableHull dstAdj = go.GetComponent<AdjustableHull>();
                AdjustableHull srcAdj = src.GetComponent<AdjustableHull>();
                if (dstAdj != null && srcAdj != null)
                {
                    dstAdj.Clone(srcAdj);
                    dstAdj.RebuildMesh();
                }
            }
            catch (Exception ex) { LogWarn("拷贝船体形状失败: " + ex.Message); }
        }

        private static void AfterGenerate(Builder_Camera bc, int aircraftCount, int count, string id, float spacing)
        {
            try
            {
                bc.RefreshShipInfo();
                GameCompat.ResetDockBatcher();
                AudioSource audio = bc.GetComponent<AudioSource>();
                if (audio != null) audio.PlayOneShot(Resources.Load<AudioClip>("Audios/Place"), 0.7f);
            }
            catch (Exception ex) { LogWarn("生成后刷新失败: " + ex.Message); }

            if (aircraftCount > 0)
            {
                try
                {
                    if (UI_SquadronPanel.Instance != null) UI_SquadronPanel.Instance.UpdateAircraftIndex();
                }
                catch (Exception ex) { LogWarn("重排飞机序号失败: " + ex.Message); }
            }

            string msg = "沿直线填充 " + count + " 个（" + id + "，间隔 " + Fmt(spacing) +
                         (aircraftCount > 0 ? "，含飞机 " + aircraftCount + " 架" : "") + "）";
            LogInfo(msg);
            Report(msg);
        }

        // ------------------------------------------------------------------ 计算

        private static List<Vector3> BuildPoints(Vector3 start, Vector3 end, float spacing, bool includeEnd)
        {
            List<Vector3> points = new List<Vector3>();
            Vector3 dir = end - start;
            float len = dir.magnitude;
            if (len < 0.001f || spacing < 0.0001f) return points;
            dir /= len;

            int steps = Mathf.FloorToInt(len / spacing);
            for (int i = 0; i <= steps; i++)
            {
                float d = spacing * i;
                if (d > len + 0.0001f) break;
                points.Add(start + dir * d);
            }

            if (includeEnd)
            {
                Vector3 last = points.Count > 0 ? points[points.Count - 1] : start;
                if ((end - last).sqrMagnitude > 1e-6f) points.Add(end);
            }
            return points;
        }

        private static int CountOf(float len, float spacing)
        {
            if (spacing < 0.0001f) return 0;
            int count = Mathf.FloorToInt(len / spacing) + 1;
            if (_includeEnd)
            {
                float last = spacing * (count - 1);
                if (len - last > 0.001f) count++;
            }
            return Mathf.Clamp(count, 0, MaxParts);
        }

        private static bool TryReadPoints(out Vector3 start, out Vector3 end, out float spacing)
        {
            start = Vector3.zero;
            end = Vector3.zero;
            spacing = 0f;
            float sx, sy, sz, ex, ey, ez;
            if (!TryParse(_startX, out sx) || !TryParse(_startY, out sy) || !TryParse(_startZ, out sz)) return false;
            if (!TryParse(_endX, out ex) || !TryParse(_endY, out ey) || !TryParse(_endZ, out ez)) return false;
            if (!TryParse(_spacing, out spacing) || spacing <= 0.0001f) return false;
            start = new Vector3(sx, sy, sz);
            end = new Vector3(ex, ey, ez);
            return true;
        }

        private static bool TryParse(string text, out float value)
        {
            if (string.IsNullOrEmpty(text))
            {
                value = 0f;
                return false;
            }
            text = text.Trim().Replace(',', '.');
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }

        private static string Fmt(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string FmtVec(Vector3 v)
        {
            return "(" + Fmt(v.x) + "," + Fmt(v.y) + "," + Fmt(v.z) + ")";
        }

        private static string TrimId()
        {
            return _partId == null ? "" : _partId.Trim();
        }

        private static PartAttribute FindSelectionPart(Builder_Camera bc)
        {
            if (bc == null || bc.selectedObject == null) return null;
            return FindPart(bc.selectedObject);
        }

        private static PartAttribute FindPart(GameObject go)
        {
            if (go == null) return null;
            PartAttribute pa = go.GetComponent<PartAttribute>();
            if (pa == null) pa = go.GetComponentInParent<PartAttribute>();
            if (pa == null) pa = go.GetComponentInChildren<PartAttribute>(true);
            return pa;
        }

        private static Aircraft_Rts FindAircraft(GameObject go)
        {
            if (go == null) return null;
            Aircraft_Rts ac = go.GetComponent<Aircraft_Rts>();
            if (ac == null) ac = go.GetComponentInParent<Aircraft_Rts>();
            if (ac == null) ac = go.GetComponentInChildren<Aircraft_Rts>(true);
            return ac;
        }

        private static bool IsAircraft(PartAttribute part)
        {
            return part != null && FindAircraft(part.gameObject) != null;
        }

        private static string DisplayName(PartAttribute part)
        {
            string name = null;
            try
            {
                TranslationEngine trans = TranslationEngine.Instance;
                if (trans != null) name = trans.Trans["n" + part.Id];
            }
            catch { }
            if (string.IsNullOrEmpty(name) || name == "n" + part.Id) name = part.name;
            return name + "  (ID " + part.Id + ")";
        }

        // ------------------------------------------------------------------ 工具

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
                {
                    UI_MessageBroadcast.instance.BroadcastConsoleMessage(LogTag + message, false);
                }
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
