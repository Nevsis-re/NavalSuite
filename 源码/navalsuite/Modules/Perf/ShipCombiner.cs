using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 船坞里把几千个零件的网格合并成「按材质分批」的大网格，把 Draw Call 从零件数量级压到材质数量级。
    ///
    /// 为什么必须这么做：F12 实测一艘 12418 零件的船是
    ///   零件 12418 / 渲染器 12448 / 独立材质 88 / **独立网格 11439** / 理论批次 11462
    /// 每个零件的网格都是独立生成的（各不相同），所以引擎既不能动态批处理也不能实例化，
    /// 只能一个零件一次 Draw Call —— 这是鼠标不动时单核仍然满载的原因。
    ///
    /// 做法：按 (材质, 层, 阴影设置) 分组，用 CombineInstance 把同组零件烘成若干块
    /// （每块控制在 6 万顶点以内，避免 16 位索引溢出），新建渲染器挂到船根节点下，
    /// 关掉原来的零件渲染器。全部可逆：再按一次就把合并体删掉、原渲染器恢复。
    ///
    /// 注意：合并期间船体视为静态，摆新零件前要先取消（按键切换）。
    /// </summary>
    internal static class ShipCombiner
    {
        private const int MaxVertsPerChunk = 60000;

        private static readonly List<GameObject> _chunks = new List<GameObject>();
        private static readonly List<Renderer> _hidden = new List<Renderer>();
        private static Transform _root;
        private static bool _active;
        private static float _nextCountCheck;

        /// <summary>当前是否处于网格合并状态。</summary>
        internal static bool Active { get { return _active; } }

        private static int _countAtBuild = -1;

        /// <summary>
        /// 每 0.5 秒由 Suite 调用：发现零件数量变了（放了/删了零件）就自动取消合并，
        /// 免得用户在合并视图里摆零件、看到的却是旧几何。
        /// </summary>
        internal static void Tick()
        {
            if (!_active) return;
            if (Time.unscaledTime < _nextCountCheck) return;
            _nextCountCheck = Time.unscaledTime + 0.5f;
            int n;
            try { n = UnityEngine.Object.FindObjectsOfType<PartAttribute>().Length; }
            catch { return; }

            if (n != _countAtBuild)
            {
                Restore();
                if (Suite.Log != null)
                    Suite.Log.LogInfo("[Perf] 检测到零件数变化（" + _countAtBuild + " → " + n + "），已自动取消网格合并；"
                                      + "摆完后可按 F9 重新合并");
            }
        }

        /// <summary>切换网格合并。</summary>
        internal static void Toggle()
        {
            if (_active) Restore();
            else Build();
        }

        /// <summary>取消合并并恢复零件渲染器。</summary>
        internal static void Restore()
        {
            for (int i = 0; i < _chunks.Count; i++)
            {
                if (_chunks[i] != null) UnityEngine.Object.Destroy(_chunks[i]);
            }
            _chunks.Clear();

            for (int i = 0; i < _hidden.Count; i++)
            {
                if (_hidden[i] != null) _hidden[i].enabled = true;
            }
            _hidden.Clear();

            if (_active && Suite.Log != null) Suite.Log.LogInfo("[Perf] 已取消网格合并，零件渲染器全部恢复");
            _active = false;
            _root = null;
        }

        /// <summary>按材质与分块合批船体网格。</summary>
        internal static void Build()
        {
            Restore();

            Data_Manager dm = UnityEngine.Object.FindObjectOfType<Data_Manager>();
            _root = dm != null ? dm.ship : null;
            if (_root == null)
            {
                Suite.Log.LogWarning("[Perf] 找不到船根节点（Data_Manager.ship），可能不在船坞里");
                return;
            }

            // 先做材质共享，否则 12418 个零件就是 12418 份材质，合并没有意义。
            // 这里临时打开开关，避免用户把 perfShareMaterials 设成 0 时退化成
            // 「每个零件各建一个合并体」的最坏情况。
            bool savedShare = RenderPerf.ShareMaterials;
            try
            {
                RenderPerf.ShareMaterials = true;
                RenderPerf.ApplyAll(true);
            }
            finally
            {
                RenderPerf.ShareMaterials = savedShare;
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            MeshRenderer[] all = _root.GetComponentsInChildren<MeshRenderer>(true);

            var groups = new Dictionary<string, List<MeshRenderer>>();
            int skippedMultiSub = 0;
            int skippedNoMesh = 0;

            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer mr = all[i];
                if (mr == null || !mr.enabled) continue;
                if (!mr.gameObject.activeInHierarchy) continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) { skippedNoMesh++; continue; }
                if (mf.sharedMesh.subMeshCount != 1) { skippedMultiSub++; continue; }

                Material mat = mr.sharedMaterial;
                if (mat == null) { skippedNoMesh++; continue; }

                string key = mat.GetInstanceID() + ":" + mr.gameObject.layer + ":"
                             + (int)mr.shadowCastingMode + ":" + (mr.receiveShadows ? 1 : 0);
                List<MeshRenderer> list;
                if (!groups.TryGetValue(key, out list))
                {
                    list = new List<MeshRenderer>();
                    groups[key] = list;
                }
                list.Add(mr);
            }

            Matrix4x4 toRoot = _root.worldToLocalMatrix;
            int chunkCount = 0;
            int mergedRenderers = 0;

            // 材质共享失败时（例如零件都带 Part_ColorMask），分组数会接近渲染器数，
            // 这时候合并没有意义，反而会建出上万个合并体，直接放弃。
            if (all.Length > 2000 && groups.Count > all.Length / 10)
            {
                Suite.Log.LogWarning("[Perf] 材质分组过多（" + groups.Count + " 组 / " + all.Length
                                     + " 个渲染器），材质共享可能没生效，已放弃合并");
                return;
            }

            foreach (KeyValuePair<string, List<MeshRenderer>> kv in groups)
            {
                List<MeshRenderer> list = kv.Value;
                var instances = new List<CombineInstance>();
                int verts = 0;
                Material mat = null;
                MeshRenderer proto = null;

                for (int i = 0; i < list.Count; i++)
                {
                    MeshRenderer mr = list[i];
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    Mesh mesh = mf.sharedMesh;
                    if (mesh == null) continue;

                    if (verts + mesh.vertexCount > MaxVertsPerChunk && instances.Count > 0)
                    {
                        if (Flush(instances, mat, proto, toRoot)) chunkCount++;
                        else break;
                        instances.Clear();
                        verts = 0;
                    }

                    var ci = new CombineInstance();
                    ci.mesh = mesh;
                    ci.transform = toRoot * mr.transform.localToWorldMatrix;
                    instances.Add(ci);
                    verts += mesh.vertexCount;
                    mat = mr.sharedMaterial;
                    proto = mr;
                }

                if (instances.Count > 0 && Flush(instances, mat, proto, toRoot)) chunkCount++;
            }

            // 关掉被烘进去的原渲染器
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer mr = all[i];
                if (mr == null || !mr.enabled) continue;
                if (!mr.gameObject.activeInHierarchy) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.subMeshCount != 1) continue;
                mr.enabled = false;
                _hidden.Add(mr);
            }

            _active = chunkCount > 0;
            try { _countAtBuild = UnityEngine.Object.FindObjectsOfType<PartAttribute>().Length; }
            catch { _countAtBuild = -1; }
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            var sb = new StringBuilder();
            sb.Append("[Perf] 网格合并完成：原渲染器 ").Append(all.Length)
              .Append(" → 合并体 ").Append(chunkCount).Append(" 块");
            sb.Append("（材质组 ").Append(groups.Count)
              .Append("，多子网格跳过 ").Append(skippedMultiSub)
              .Append("，无网格跳过 ").Append(skippedNoMesh).Append(')');
            sb.Append("，耗时 ").Append(ms.ToString("F0")).Append("ms");
            Suite.Log.LogInfo(sb.ToString());
            Suite.Log.LogInfo("[Perf] 现在处于「合并视图」：摆零件/移动零件前请再按一次键取消合并");
        }

        private static bool Flush(List<CombineInstance> instances, Material mat, MeshRenderer proto, Matrix4x4 toRoot)
        {
            if (mat == null || proto == null || instances.Count == 0) return false;

            Mesh combined = null;
            try
            {
                combined = new Mesh();
                combined.name = "NavalSuiteBatch";
                combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                combined.CombineMeshes(instances.ToArray(), mergeSubMeshes: true, useMatrices: true);
            }
            catch (Exception ex)
            {
                if (combined != null) UnityEngine.Object.Destroy(combined);
                Suite.Log.LogWarning("[Perf] 合并失败（可能是网格不可读）: " + ex.Message);
                return false;
            }

            GameObject go = new GameObject("NavalSuiteBatch");
            go.layer = proto.gameObject.layer;
            go.transform.SetParent(_root, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            MeshFilter mf2 = go.AddComponent<MeshFilter>();
            mf2.sharedMesh = combined;

            MeshRenderer mr2 = go.AddComponent<MeshRenderer>();
            mr2.sharedMaterial = mat;
            mr2.shadowCastingMode = proto.shadowCastingMode;
            mr2.receiveShadows = proto.receiveShadows;
            mr2.lightProbeUsage = proto.lightProbeUsage;
            mr2.reflectionProbeUsage = proto.reflectionProbeUsage;

            _chunks.Add(go);
            return true;
        }
    }
}
