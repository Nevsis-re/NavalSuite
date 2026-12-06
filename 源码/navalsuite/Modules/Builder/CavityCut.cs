using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 倒角模具（零件 2992）：一个和顶点编辑船体（701）一样可编辑的 8 顶点块，
    /// 玩家把它摆成要挖掉的体积，点「切下」后：
    ///   1. 对船坞里每个与之相交的船体块，做凸差集（块 - 模具）；
    ///   2. 差集结果按游戏的 8 槽位拓扑精确分解成若干原生顶点编辑块（六面体 / 三棱柱 / 四面体，
    ///      用重复顶点表示退化面，所以不需要新零件类型，存档直接走 <vertexData>）；
    ///   3. 一段 Undo 里删掉旧块、加进新块、删掉模具。
    /// 所有几何都在 ConvexGeom 里，这里只负责注册零件、收集目标块、建块和命令。
    /// </summary>
    internal static class CavityCut
    {
        /// <summary>模具零件 ID。</summary>
        internal const string MoldId = "2992";
        /// <summary>被切船体的零件 ID。</summary>
        internal const string HullId = "701";
        /// <summary>切出的块沿用原版 701 名称。</summary>
        internal const string BlockName = "701"; // 切出来的块沿用原生 701，存档/读档/编辑器全部原生支持
        private const int MaxBlocks = 600;
        private const int MaxTargets = 400;

        private static float _nextEnsure;
        private static bool _registeredOnce;

        /// <summary>注册模具模块并执行几何自检。</summary>
        internal static void Init()
        {
            try { SelfTest(); } catch (Exception ex) { Suite.Log.LogWarning("[倒角] 自检异常: " + ex.Message); }
            try { NavalSuite.PartSourceRegistry.Note(MoldId, HullId); }
            catch (Exception ex) { Suite.Log.LogWarning("[倒角] 记录图标映射失败（已忽略）: " + ex.Message); }
            Suite.Log.LogInfo("[倒角] 模具模块已加载：零件 " + MoldId + "（源 " + HullId
                + "），在船坞里摆好模具后点「切下」把相交船体切掉，结果会拆成原生顶点编辑块");
        }

        /// <summary>每 0.5 秒一次（Suite.Update 调用），保证读档前零件已在 vanillaPartMap 里。</summary>
        internal static void Tick()
        {
            try { EnsureRegistered(false); }
            catch (Exception ex) { Suite.Log.LogWarning("[倒角] 注册模具失败（已忽略）: " + ex.Message); }
        }

        /// <summary>
        /// Mod_Manager.EnsureVanillaPartsCached 之后补一次注册（读档前就位）。
        /// 注意：这个 Postfix 每次打开/刷新零件仓库都会跑一次（UI_InventoryPanel.InitVanillaParts 会调用它），
        /// 所以这里绝不能强制重注册——否则会「注册 → 标记刷新 → 仓库重建 → 再注册」无限循环，
        /// 玩家在零件仓库里的操作就被一直刷回。只有 map 里确实没有这个零件时才注册。
        /// </summary>
        internal static void OnPartsCached()
        {
            try
            {
                _nextEnsure = 0f;      // 只放开 5 秒节流，不强制
                EnsureRegistered(false);
            }
            catch (Exception ex) { Suite.Log.LogWarning("[倒角] 缓存后注册模具失败（已忽略）: " + ex.Message); }
        }

        private static void EnsureRegistered(bool force)
        {
            if (!force && Time.unscaledTime < _nextEnsure) return;
            _nextEnsure = Time.unscaledTime + 5f;

            var mm = Mod_Manager.instance;
            if (mm == null) return;
            IDictionary map = NavalSuite.VanillaPartCache.Map(mm);
            IList list = NavalSuite.VanillaPartCache.List(mm);
            if (map == null || list == null) return;

            // 已经注册过、对象还活着、list 里也有它 → 直接返回，绝不重建。
            // 以前这里只判 map.Contains 并在缓存后强制重建，结果每打开一次零件仓库就重建一次，
            // NeedInventoryRefresh 反复置位 → 仓库无限刷新，玩家操作一直被刷回。
            var existing = map.Contains(MoldId) ? map[MoldId] as PartAttribute : null;
            if (existing != null && existing.gameObject != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list[i], existing)) return;
                }
                list.Add(existing);
                return;
            }

            var source = map[HullId] as PartAttribute;
            if (source == null)
            {
                if (!_registeredOnce) Suite.Log.LogWarning("[倒角] 找不到原版顶点编辑船体 " + HullId + "，模具暂时无法注册（稍后重试）");
                return;
            }

            // 有残留就先清掉（重进场景时 map 会重建，但 list 里可能还留着旧引用）
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var old = list[i] as PartAttribute;
                if (old == null) continue;
                if (old.Id != MoldId) continue;
                list.RemoveAt(i);
                if (!ReferenceEquals(old, source) && old.gameObject != null) UnityEngine.Object.Destroy(old.gameObject);
            }

            var clone = UnityEngine.Object.Instantiate(source.gameObject, mm.transform);
            clone.name = MoldId;
            clone.SetActive(false);
            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null)
            {
                Suite.Log.LogWarning("[倒角] 克隆模具缺少 PartAttribute，已销毁");
                UnityEngine.Object.Destroy(clone);
                return;
            }

            pa.isModPart = false;
            pa.InstanceId = -1;
            pa.basePartId = "";
            pa.cubeClass = PartClass.Hull;
            pa.inventoryVersion = 0;
            pa.price = 0;
            map[MoldId] = pa;
            list.Add(pa);
            NavalSuite.VanillaPartCache.RefreshRequested = true;
            bool firstTime = !_registeredOnce;
            _registeredOnce = true;
            if (firstTime) Suite.Log.LogInfo("[倒角] 已注册模具零件 " + MoldId + "（源 " + HullId + "，船体类，可顶点编辑）");
        }

        // ------------------------------------------------------------------
        // 几何自检（启动时跑一次，只算数不碰场景；失败会写警告日志）
        // ------------------------------------------------------------------
        /// <summary>运行几何自检并输出报告。</summary>
        internal static void SelfTest()
        {
            try
            {
                var report = new System.Text.StringBuilder();
                int fail = 0;

                // 1) 大立方体里挖一个内部小立方体（无盖盒/空腔的典型情形）
                var outer = Box(new Vector3(0f, 0f, 0f), new Vector3(10f, 10f, 10f));
                var inner = Box(new Vector3(4f, 4f, 4f), new Vector3(6f, 6f, 6f));
                bool whole1;
                var p1 = ConvexGeom.SubtractBlocks(outer, inner, out whole1);
                bool ok1 = p1 != null && p1.Count == 6 && Mathf.Abs(SumVolume(p1) - 992f) < 1f;
                report.Append("内部空腔: 块 " + (p1 == null ? -1 : p1.Count) + "（期望 6），体积和 " + SumVolume(p1) + "/期望 992 " + (ok1 ? "✓" : "✗") + "  ");
                if (!ok1) fail++;

                // 2) 切掉一角的小立方体（应得 3 个六面体：500 + 250 + 125）
                var corner = Box(new Vector3(5f, 5f, 5f), new Vector3(11f, 11f, 11f));
                bool whole2;
                var p2 = ConvexGeom.SubtractBlocks(outer, corner, out whole2);
                bool ok2 = p2 != null && p2.Count == 3 && Mathf.Abs(SumVolume(p2) - 875f) < 1f;
                report.Append("切角(立方体): 块 " + (p2 == null ? -1 : p2.Count) + "（期望 3），体积和 " + SumVolume(p2) + "/期望 875 " + (ok2 ? "✓" : "✗") + "  ");
                if (!ok2) fail++;

                // 3) 斜切一角（四面体）：检验退化面/四面体映射
                var tetra = new Vector3[8];
                tetra[0] = new Vector3(10f, 10f, 0f);   // A
                tetra[1] = new Vector3(10f, 0f, 10f);   // B
                tetra[2] = new Vector3(0f, 10f, 10f);   // D
                tetra[3] = tetra[2];                     // C = D
                tetra[4] = new Vector3(10f, 10f, 10f);  // I
                tetra[5] = tetra[4];                     // II = I
                tetra[6] = tetra[4];                     // III = I
                tetra[7] = tetra[4];                     // IV = I
                bool whole3;
                var p3 = ConvexGeom.SubtractBlocks(Box(new Vector3(0f, 0f, 0f), new Vector3(10f, 10f, 10f)), tetra, out whole3);
                bool ok3 = p3 != null && p3.Count >= 1 && Mathf.Abs(SumVolume(p3) - 833.333f) < 1f;
                report.Append("斜切一角: 块 " + (p3 == null ? -1 : p3.Count) + "，体积和 " + SumVolume(p3) + "/期望 833.33 " + (ok3 ? "✓" : "✗") + "  ");
                if (!ok3) fail++;

                // 4) 完全不相交时原样返回一块（调用方据此跳过）
                bool whole4;
                var p4 = ConvexGeom.SubtractBlocks(Box(new Vector3(0f, 0f, 0f), new Vector3(4f, 4f, 4f)), Box(new Vector3(20f, 20f, 20f), new Vector3(22f, 22f, 22f)), out whole4);
                bool ok4 = p4 != null && p4.Count == 1 && Mathf.Abs(SumVolume(p4) - 64f) < 0.5f;
                report.Append("不相交: 块 " + (p4 == null ? -1 : p4.Count) + "（期望原样 1 块）" + (ok4 ? "✓" : "✗") + "  ");
                if (!ok4) fail++;

                if (fail == 0) Suite.Log.LogInfo("[倒角] 几何自检通过：" + report.ToString().Replace('\n', ' '));
                else Suite.Log.LogWarning("[倒角] 几何自检有 " + fail + " 项失败：" + report.ToString().Replace('\n', ' '));
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[倒角] 几何自检异常（已忽略）: " + ex.Message);
            }
        }

        private static float SumVolume(List<Vector3[]> pieces)
        {
            if (pieces == null) return 0f;
            float v = 0f;
            for (int i = 0; i < pieces.Count; i++) v += Mathf.Abs(ConvexGeom.Volume(pieces[i]));
            return v;
        }

        private static Vector3[] Box(Vector3 mn, Vector3 mx)
        {
            // 槽位顺序 A,B,C,D,I,II,III,IV。A..D 在 z = mx 一侧，I..IV 在 z = mn 一侧；
            // 竖棱 A-I、B-II、D-IV、C-III（和 VertexEditHull 的网格三角形绕向一致，有向体积为正）。
            return new[]
            {
                new Vector3(mn.x, mn.y, mx.z), // A
                new Vector3(mx.x, mn.y, mx.z), // B
                new Vector3(mn.x, mx.y, mx.z), // C
                new Vector3(mx.x, mx.y, mx.z), // D
                new Vector3(mn.x, mn.y, mn.z), // I
                new Vector3(mx.x, mn.y, mn.z), // II
                new Vector3(mn.x, mx.y, mn.z), // III
                new Vector3(mx.x, mx.y, mn.z)  // IV
            };
        }

        // ------------------------------------------------------------------
        // 切下
        // ------------------------------------------------------------------
        private static bool Cut(Builder_Camera bc, VertexEditHull mold)
        {
            if (bc == null || mold == null) return false;
            GameObject moldGo = mold.gameObject;
            var moldPa = moldGo.GetComponent<PartAttribute>();
            if (moldPa == null || moldPa.Id != MoldId)
            {
                Suite.Log.LogWarning("[倒角] 当前编辑的不是模具：" + (moldPa == null ? "无 PartAttribute" : "零件 ID = " + moldPa.Id));
                Message("[倒角] 当前编辑的是零件 " + (moldPa == null ? "?" : moldPa.Id) + "，不是倒角模具（" + MoldId + "）");
                return false;
            }

            // 模具的 8 个角点（世界空间）
            var moldWorld = new Vector3[8];
            moldWorld[0] = mold.transform.TransformPoint(mold.A);
            moldWorld[1] = mold.transform.TransformPoint(mold.B);
            moldWorld[2] = mold.transform.TransformPoint(mold.C);
            moldWorld[3] = mold.transform.TransformPoint(mold.D);
            moldWorld[4] = mold.transform.TransformPoint(mold.I);
            moldWorld[5] = mold.transform.TransformPoint(mold.II);
            moldWorld[6] = mold.transform.TransformPoint(mold.III);
            moldWorld[7] = mold.transform.TransformPoint(mold.IV);

            var targets = new List<VertexEditHull>();
            var all = bc.parent.GetComponentsInChildren<VertexEditHull>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (t == null) continue;
                if (ReferenceEquals(t, mold)) continue;
                if (!t.gameObject.activeInHierarchy) continue;
                var tpa = t.GetComponent<PartAttribute>();
                if (tpa == null) continue;
                if (tpa.Id == MoldId) continue;
                // 组合件（CustomPart）里的子零件不要拆，否则会把组合件结构弄坏
                if (t.GetComponentInParent<CustomPart>() != null) continue;
                targets.Add(t);
                if (targets.Count >= MaxTargets)
                {
                    Suite.Log.LogWarning("[倒角] 相交检查的候选块超过 " + MaxTargets + " 个，只处理前 " + MaxTargets + " 个");
                    break;
                }
            }
            if (targets.Count == 0)
            {
                string overview = SummarizeParts(bc);
                Suite.Log.LogWarning("[倒角] 没找到可切的目标（需要同父节点下、激活的 701 顶点编辑块）：" + overview);
                Message("船坞里没有别的顶点编辑船体块（只有一个模具），切不了；（普通 Hull 0 号块请先转成顶点编辑船体）");
                return false;
            }
            Suite.Log.LogInfo("[倒角] 模具中心 " + ((moldWorld[0] + moldWorld[1] + moldWorld[2] + moldWorld[3] + moldWorld[4] + moldWorld[5] + moldWorld[6] + moldWorld[7]) / 8f)
                + "，候选顶点编辑块 " + targets.Count + " 个；" + SummarizeParts(bc));

            var removed = new List<VertexEditHull>();
            var created = new List<VertexEditHull>();
            int affected = 0;
            int newBlocks = 0;
            var failures = new List<string>();
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    var t = targets[i];
                    var tpa = t.GetComponent<PartAttribute>();
                    var local = new Vector3[8];
                    for (int k = 0; k < 8; k++) local[k] = t.transform.InverseTransformPoint(moldWorld[k]);

                    var a = CornersOf(t);
                    bool removedWhole;
                    List<Vector3[]> pieces = ConvexGeom.SubtractBlocks(a, local, out removedWhole);

                    if (removedWhole)
                    {
                        removed.Add(t);
                        affected++;
                        continue;
                    }
                    if (pieces == null || pieces.Count == 0) continue;

                    float volA = Mathf.Abs(ConvexGeom.Volume(a));
                    if (pieces.Count == 1 && Mathf.Abs(Mathf.Abs(ConvexGeom.Volume(pieces[0])) - volA) <= volA * 0.001f + 0.0001f)
                    {
                        continue; // 完全没被切到
                    }
                    if (pieces.Count > 64)
                    {
                        failures.Add(tpa.Id + "#" + t.GetInstanceID() + "（碎成 " + pieces.Count + " 块，跳过）");
                        continue;
                    }

                    affected++;
                    removed.Add(t);
                    if (affected <= 10)
                    {
                        Suite.Log.LogInfo("[倒角] 目标 " + tpa.Id + "#" + t.GetInstanceID() + "：切成 " + pieces.Count + " 块，原体积 " + volA.ToString("F2"));
                    }
                    for (int p = 0; p < pieces.Count; p++)
                    {
                        try
                        {
                            var block = CreateBlock(bc, t, pieces[p]);
                            created.Add(block);
                            newBlocks++;
                        }
                        catch (Exception ex)
                        {
                            failures.Add(tpa.Id + "#" + t.GetInstanceID() + "（建块失败: " + ex.Message + "）");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogError("[倒角] 切割过程异常，正在回滚已新建的块: " + ex);
                for (int i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i].gameObject);
                }
                Message("[倒角] 切割失败（已回滚）：" + ex.Message);
                return false;
            }

            if (affected == 0)
            {
                Message("模具没有切到任何船体块（可能只是贴面/没有真正相交）");
                return false;
            }
            if (newBlocks > MaxBlocks)
            {
                for (int i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i].gameObject);
                }
                Message("切出来的块太多（" + newBlocks + " 块），已放弃；请把模具做简单一些或分几次切");
                return false;
            }

            // 一条 Undo：删旧块 + 加新块 + 删模具
            try
            {
                bc.DeselectPart();
            }
            catch (Exception ex) { Suite.Log.LogWarning("[倒角] 取消选中失败（已忽略）: " + ex.Message); }

            var commands = new List<IBuildCommand>();
            for (int i = 0; i < removed.Count; i++)
            {
                if (removed[i] != null) commands.Add(new RemovePartCommand(removed[i].gameObject));
            }
            for (int i = 0; i < created.Count; i++)
            {
                if (created[i] != null) commands.Add(new AddPartCommand(created[i].gameObject));
            }
            if (moldGo != null) commands.Add(new RemovePartCommand(moldGo));

            try
            {
                UndoRedoExtensions.Execute((IEnumerable<IBuildCommand>)commands, true);
            }
            catch (Exception ex)
            {
                Suite.Log.LogError("[倒角] 提交撤销命令失败，正在清理新建块: " + ex);
                for (int i = 0; i < created.Count; i++)
                {
                    if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i].gameObject);
                }
                Message("[倒角] 提交失败（已清理新建块）：" + ex.Message);
                return false;
            }

            try
            {
                if (Builder_Camera.instance != null) Builder_Camera.instance.RefreshShipInfo();
                GameCompat.ResetDockBatcher();
            }
            catch (Exception ex) { Suite.Log.LogWarning("[倒角] 刷新船体信息失败（已忽略）: " + ex.Message); }

            var sb = new System.Text.StringBuilder();
            sb.Append("[倒角] 切下完成：影响 ").Append(affected).Append(" 个船体块，删掉 ")
              .Append(removed.Count).Append(" 个，生成 ").Append(newBlocks).Append(" 个原生顶点编辑块。");
            if (failures.Count > 0) sb.Append(" 跳过 ").Append(failures.Count).Append(" 个：");
            Message(sb.ToString());
            Suite.Log.LogInfo(sb.ToString());
            if (failures.Count > 0)
            {
                Suite.Log.LogWarning("[倒角] 未处理的目标块: " + string.Join(", ", failures.ToArray()));
            }
            return true;
        }

        // ------------------------------------------------------------------
        // 「切下」：只挂在游戏原生「修改」面板上（选中 2992 模具时出现）
        // ------------------------------------------------------------------

        /// <summary>从「修改」面板执行模具切割。</summary>
        internal static void CutFromPanel()
        {
            try
            {
                var bc = Builder_Camera.instance;
                if (bc == null || bc.parent == null)
                {
                    Message("[倒角] 不在船坞里，切不了");
                    return;
                }
                VertexEditHull mold = null;
                if (bc.selectedObject != null) mold = bc.selectedObject.GetComponent<VertexEditHull>();
                var moldPa = mold != null ? mold.GetComponent<PartAttribute>() : null;
                Suite.Log.LogInfo("[倒角] 点击「切下」：模具=" + (mold == null ? "无" : mold.name)
                    + " 模具ID=" + (moldPa == null ? "无" : moldPa.Id)
                    + " 主选=" + (bc.selectedObject == null ? "无" : bc.selectedObject.name));
                if (mold == null || moldPa == null || moldPa.Id != MoldId)
                {
                    Message("[倒角] 没选中倒角模具（" + MoldId + "）");
                    return;
                }
                Cut(bc, mold);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[倒角] 切下失败: " + ex.Message);
                Message("[倒角] 切下失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 原生「修改」面板（选中零件后右边那排按钮）里直接加一个「切下」，
        /// 这样不用先点「编辑」进入顶点编辑模式也能切（之前按钮藏在顶点编辑面板里，用户找不到）。
        /// </summary>
        internal static void AddModifyPanelButton(UI_ModifyPanel panel)
        {
            try
            {
                if (panel == null || panel.content == null || panel.Image_Button == null) return;
                for (int i = panel.content.childCount - 1; i >= 0; i--)
                {
                    Transform child = panel.content.GetChild(i);
                    if (child != null && child.name == ModifyButtonName) return;
                }
                var hull = panel.vertexEditHull;
                var pa = hull != null ? hull.GetComponent<PartAttribute>() : null;
                if (pa == null || pa.Id != MoldId) return;

                GameObject go = UnityEngine.Object.Instantiate(panel.Image_Button);
                go.name = ModifyButtonName;
                go.transform.SetParent(panel.content, false);
                Button btn = go.GetComponentInChildren<Button>(true);
                if (btn != null)
                {
                    btn.onClick = new Button.ButtonClickedEvent();
                    btn.onClick.AddListener(CutFromPanel);
                    btn.interactable = true;
                }
                Text text = go.GetComponentInChildren<Text>(true);
                if (text != null)
                {
                    text.text = "切下（挖掉模具）";
                    text.color = new Color(1f, 0.86f, 0.55f);
                }
                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt != null) rt.localScale = Vector3.one;
                go.SetActive(true);
                Suite.Log.LogInfo("[倒角] 已在修改面板加入「切下」按钮（零件 " + MoldId + "）");
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[倒角] 修改面板加按钮失败（已忽略）: " + ex.Message);
            }
        }

        private const string ModifyButtonName = "NavalSuiteCavityCutButton2";

        private static Vector3[] CornersOf(VertexEditHull hull)
        {
            return new[]
            {
                hull.A, hull.B, hull.C, hull.D,
                hull.I, hull.II, hull.III, hull.IV
            };
        }

        /// <summary>按原版 AddSection 的配方用 Parts/701 造一个新块，顶点用 pieces 的 8 槽位坐标（目标块局部空间）。</summary>
        private static VertexEditHull CreateBlock(Builder_Camera bc, VertexEditHull source, Vector3[] corners)
        {
            GameObject prefab = Resources.Load<GameObject>("Parts/" + HullId);
            if (prefab == null) throw new InvalidOperationException("Resources.Load(Parts/" + HullId + ") 失败");

            GameObject go = UnityEngine.Object.Instantiate(prefab);
            go.name = HullId;
            go.transform.SetParent(bc.parent, true);
            go.transform.position = source.transform.position;
            go.transform.rotation = source.transform.rotation;
            go.transform.localScale = source.transform.localScale;

            var spa = source.GetComponent<PartAttribute>();
            var npa = go.GetComponent<PartAttribute>();
            if (npa != null && spa != null)
            {
                GameCompat.ApplyAppearance(npa, spa, null);
                npa.deckType = spa.deckType;
                npa.armor = spa.armor;
            }

            var veh = go.GetComponent<VertexEditHull>();
            if (veh == null)
            {
                UnityEngine.Object.DestroyImmediate(go);
                throw new InvalidOperationException("Parts/" + HullId + " 上没有 VertexEditHull");
            }
            veh.vertexList = new List<Vector3>(corners);
            veh.ChangeSymmetryMode(VertexEditHull.SymmetryMode.None);
            veh.ReAssignListToCube();
            veh.RebuildMesh();
            veh.RePositionHullToCenter();
            return veh;
        }

        /// <summary>诊断用：统计船坞里各零件 ID 的数量（只看前 8 种，够判断目标块类型）。</summary>
        private static string SummarizeParts(Builder_Camera bc)
        {
            try
            {
                var counts = new Dictionary<string, int>();
                var pas = bc.parent.GetComponentsInChildren<PartAttribute>(true);
                for (int i = 0; i < pas.Length; i++)
                {
                    if (pas[i] == null) continue;
                    string id = pas[i].Id;
                    if (!counts.ContainsKey(id)) counts[id] = 0;
                    counts[id]++;
                }
                var sb = new System.Text.StringBuilder();
                sb.Append("船坞零件 ").Append(pas.Length).Append(" 个");
                int shown = 0;
                foreach (var kv in counts)
                {
                    if (shown >= 8) break;
                    shown++;
                    sb.Append("，").Append(kv.Key).Append("×").Append(kv.Value);
                }
                int veh = bc.parent.GetComponentsInChildren<VertexEditHull>(true).Length;
                int adj = bc.parent.GetComponentsInChildren<AdjustableHull>(true).Length;
                sb.Append("（顶点编辑块 ").Append(veh).Append(" 个，可调节块 ").Append(adj).Append(" 个）");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "零件统计失败: " + ex.Message;
            }
        }

        private static void Message(string msg)
        {
            try
            {
                if (UI_MessageBroadcast.instance != null) UI_MessageBroadcast.instance.BroadcastConsoleMessage(msg, false);
            }
            catch (Exception) { }
        }
    }

    /// <summary>原版零件缓存刚建好时立刻把模具注册进去，保证读档时 LoadPart 能拿到零件。</summary>
    [HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
    internal static class CavityPartsCachedPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            CavityCut.OnPartsCached();
        }
    }

    /// <summary>
    /// 「修改」面板（选中零件后右侧那排按钮）里给 2992 直接加「切下」。
    /// 用户反馈找不到倒角按钮：按钮原本只加在顶点编辑面板里，必须先点「编辑」进去才看得到，
    /// 这里直接挂到零件刚被选中就会刷出来的修改面板上，选中模具即见。
    /// </summary>
    [HarmonyPatch(typeof(UI_ModifyPanel), "AddInfoForVertexEditHull")]
    internal static class ModifyPanelCavityButtonPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_ModifyPanel __instance)
        {
            CavityCut.AddModifyPanelButton(__instance);
        }
    }
}
