using System;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 倒角模具 2992 在新版本（<游戏目录>）缺的三处 ACS 改动，用插件补：
    ///   1) 体积缩放白名单（新版 Builder_Camera.CanVolumeScale 只放行 mod 零件与 0/701 之外的 Hull，
    ///      2992 是克隆 701 的 Hull 件 → 被挡）；
    ///   2) 存档：新版 SaveSinglePart 只对 name == "701" 写 &lt;vertexData&gt;，2992 的 8 顶点会丢；
    ///   3) 修改面板：新版 UI_ModifyPanel.InitializePanel 只对 name == "701" 挂顶点编辑 UI，
    ///      2992 不挂 → 我们的「切下」按钮（CavityCut 挂在 AddInfoForVertexEditHull 后）也不会出现。
    /// 旧版（<旧项目根>）的 ACS 已包含这三处，本文件通过 GameCompat 之外的版本判断让行。
    /// </summary>
    internal static class Cavity2992
    {
        /// <summary>模具零件 ID。</summary>
        internal const string MoldId = "2992";

        /// <summary>是否已输出缩放日志。</summary>
        internal static bool ScaleLogged;
        /// <summary>是否已输出面板日志。</summary>
        internal static bool PanelLogged;

        /// <summary>判断物体是否为 2992 模具。</summary>
        internal static bool IsMold(GameObject go)
        {
            return go != null && go.name == MoldId;
        }

        /// <summary>按旧版 ACS 的属性顺序写 &lt;vertexData&gt;。</summary>
        internal static void WriteVertexData(XmlElement parent, VertexEditHull hull)
        {
            if (parent == null || hull == null) return;
            if (parent.SelectSingleNode("vertexData") != null) return;

            XmlDocument doc = parent.OwnerDocument;
            XmlElement data = doc.CreateElement("vertexData");
            Vector3[] points = { hull.A, hull.B, hull.C, hull.D, hull.I, hull.II, hull.III, hull.IV };
            string[] prefixes = { "a", "b", "c", "d", "i", "ii", "iii", "iv" };
            for (int i = 0; i < points.Length && i < prefixes.Length; i++)
            {
                data.SetAttribute(prefixes[i] + "x", points[i].x.ToString());
                data.SetAttribute(prefixes[i] + "y", points[i].y.ToString());
                data.SetAttribute(prefixes[i] + "z", points[i].z.ToString());
            }
            try
            {
                data.SetAttribute("sym", hull.SymmetryModeToString());
            }
            catch (Exception)
            {
                data.SetAttribute("sym", "None");
            }
            parent.AppendChild(data);
        }
    }

    /// <summary>体积缩放白名单：2992 放行。</summary>
    [HarmonyPatch(typeof(Builder_Camera), "CanVolumeScale")]
    internal static class CanVolumeScale2992Patch
    {
        // 只有游戏 ACS 里已经原生放行 2992（旧版源码改造）时才跳过；当前发行策略不修改游戏源码，
        // 原版 ACS 上恒为挂载。方法不存在时 Harmony 会报「Patching exception」，Prepare 里也兜一层。
        private static bool Prepare()
        {
            if (GameCompat.NativeRocketSupport) return false;
            return AccessTools.Method(typeof(Builder_Camera), "CanVolumeScale") != null;
        }

        [HarmonyPostfix]
        private static void Postfix(PartAttribute __0, ref bool __result)
        {
            try
            {
                if (__result || __0 == null) return;
                if (__0.Id != Cavity2992.MoldId) return;
                __result = true;
                if (!Cavity2992.ScaleLogged)
                {
                    Cavity2992.ScaleLogged = true;
                    Suite.Log.LogInfo("[倒角] 2992 模具已允许体积缩放（新版插件补丁）");
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>存档：给 2992 补 &lt;vertexData&gt; 子节点（新版只认 701）。</summary>
    [HarmonyPatch(typeof(Builder_Camera), "SaveSinglePart")]
    internal static class Save2992VertexDataPatch
    {
        // 原版 ACS 只对 701 写 vertexData，2992 需要插件补；已原生支持的版本跳过。
        private static bool Prepare()
        {
            return !GameCompat.NativeRocketSupport;
        }

        [HarmonyPostfix]
        private static void Postfix(Transform __0, XmlElement __result)
        {
            try
            {
                if (__0 == null || __result == null) return;
                if (__0.name != Cavity2992.MoldId) return;
                VertexEditHull hull = __0.GetComponent<VertexEditHull>();
                if (hull == null) return;
                Cavity2992.WriteVertexData(__result, hull);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[倒角] 2992 存档补丁异常: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// 修改面板：2992 也挂顶点编辑 UI（「切下」按钮因此出现）。
    /// 这里不能 patch UI_ModifyPanel.InitializePanel —— 新版该方法的 IL 在 HarmonyX 下编译失败
    /// （IL Compile Error），所以改成每帧检查：面板正在显示 2992 且还没挂顶点编辑时补挂。
    /// </summary>
    internal static class Cavity2992Panel
    {
        private static FieldInfo _vertexField;
        private static FieldInfo _partField;
        private static PropertyInfo _instanceProp;
        private static MethodInfo _begin;
        private static MethodInfo _add;
        private static bool _resolved;
        private static bool _failed;

        private static void Resolve()
        {
            if (_resolved || _failed) return;
            try
            {
                Type t = typeof(UI_ModifyPanel);
                _vertexField = AccessTools.Field(t, "vertexEditHull");
                _partField = AccessTools.Field(t, "part");
                _instanceProp = AccessTools.Property(t, "Instance");
                _begin = AccessTools.Method(t, "BeginPartTypeGroup");
                _add = AccessTools.Method(t, "AddInfoForVertexEditHull");
                _resolved = _vertexField != null && _partField != null && _instanceProp != null
                    && _begin != null && _add != null;
                if (!_resolved)
                {
                    _failed = true;
                    Suite.Log.LogWarning("[倒角] 新版 UI_ModifyPanel 结构变化，2992 修改面板自动补挂已停用");
                }
            }
            catch (Exception ex)
            {
                _failed = true;
                Suite.Log.LogWarning("[倒角] 解析 UI_ModifyPanel 失败: " + ex.Message);
            }
        }

        /// <summary>给选中的模具补挂顶点编辑界面。</summary>
        internal static void Tick()
        {
            // 游戏 ACS 已原生给 2992 挂顶点编辑 UI 时无需插件补（当前原版 ACS 会走下面的补挂逻辑）。
            if (GameCompat.NativeRocketSupport) return;

            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null) return;
            GameObject selected = bc.selectedObject;
            if (!Cavity2992.IsMold(selected)) return;
            if (bc.selectedObjects != null && bc.selectedObjects.Count > 1) return;

            Resolve();
            if (!_resolved) return;

            try
            {
                UI_ModifyPanel panel = _instanceProp.GetValue(null, null) as UI_ModifyPanel;
                if (panel == null || !panel.gameObject.activeInHierarchy) return;

                PartAttribute part = _partField.GetValue(panel) as PartAttribute;
                if (part == null || part.Id != Cavity2992.MoldId) return;

                if (_vertexField.GetValue(panel) != null) return;

                VertexEditHull hull = selected.GetComponent<VertexEditHull>();
                if (hull == null) return;

                _vertexField.SetValue(panel, hull);
                _begin.Invoke(panel, null);
                _add.Invoke(panel, null);

                if (!Cavity2992.PanelLogged)
                {
                    Cavity2992.PanelLogged = true;
                    Suite.Log.LogInfo("[倒角] 2992 修改面板已启用（顶点编辑 + 切下）");
                }
            }
            catch (Exception ex)
            {
                _failed = true;
                Suite.Log.LogWarning("[倒角] 2992 修改面板补挂异常: " + ex.Message);
            }
        }
    }
}
