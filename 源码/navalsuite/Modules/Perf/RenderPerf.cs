using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 船坞（Builder）渲染开销的两件事：
    ///
    /// ① 让几千个零件共用材质。原版每个零件都会走 PartAttribute.ChangeColor() 里的
    ///    Renderer.material.color = col —— Renderer.material 会克隆一份材质实例，
    ///    于是 5000 个零件 = 5000 份材质 = 5000 次 Draw Call，而且材质不同就拿不到
    ///    引擎的动态批处理/实例化（不同材质必然是不同批次）。
    ///    这里按「基础材质 + 颜色」缓存共享材质，同色零件重新指回同一份材质，
    ///    再打开 enableInstancing，剩下的交给 GPU。
    ///
    /// ② 把合批结果量化出来：F12 打印零件数 / 渲染器数 / 独立材质数 / 独立网格数 /
    ///    按 (材质,网格) 分组后的理论批次，用来判断还有多少优化空间。
    ///
    /// 默认只在船坞里生效（战斗里替换材质会影响受击闪白一类逻辑）。
    /// </summary>
    internal static class RenderPerf
    {
        /// <summary>是否让同色零件共用材质。</summary>
        internal static bool ShareMaterials;
        /// <summary>是否给共享材质开启 GPU Instancing。</summary>
        internal static bool EnableInstancing = true;
        /// <summary>是否只在船坞内替换材质。</summary>
        internal static bool OnlyInBuilder = true;

        private static readonly Dictionary<long, Material> _cache = new Dictionary<long, Material>();
        private static int _lastPartCount = -1;
        private static float _lastTick = -10f;
        private static int _applyCount;

        /// <summary>清空渲染优化缓存。</summary>
        internal static void Clear()
        {
            _cache.Clear();
            _lastPartCount = -1;
            _lastTick = -10f;
            _applyCount = 0;
        }

        private static float _nextBuilderCheck;
        private static bool _builderCached;

        /// <summary>判断当前是否在船坞场景，结果缓存一秒。</summary>
        internal static bool InBuilder()
        {
            // 船厂就在 Dock 场景里，先看场景名（零分配）；场景名读不到时才退回全场景查找
            if (Time.unscaledTime < _nextBuilderCheck) return _builderCached;
            _nextBuilderCheck = Time.unscaledTime + 1f;
            try
            {
                string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                if (!string.IsNullOrEmpty(scene))
                {
                    _builderCached = scene == "Dock";
                    return _builderCached;
                }
            }
            catch { }
            try { _builderCached = UnityEngine.Object.FindObjectOfType<Builder_Camera>() != null; }
            catch { _builderCached = false; }
            return _builderCached;
        }

        /// <summary>纯统计，不改任何东西。用来回答“还有多少 Draw Call 可以省”。</summary>
        // ── 逐项排查：把 12k 零件的渲染/物理/阴影分别关掉，看帧时间掉多少 ──────────
        // 用法：在船坞里依次按 F7 / F6 / F4，每次等 2~3 秒再按 F12 看帧时间。
        // 哪个开关一关帧时间立刻暴跌，瓶颈就在那一项上。

        /// <summary>零件渲染器是否已全部关闭。</summary>
        internal static bool RenderersOff;
        /// <summary>零件碰撞体是否已全部关闭。</summary>
        internal static bool CollidersOff;

        private static void CollectPartComponents<T>(List<T> outList) where T : Component
        {
            PartAttribute[] parts = UnityEngine.Object.FindObjectsOfType<PartAttribute>();
            var seen = new HashSet<int>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                T[] comps = parts[i].GetComponentsInChildren<T>(true);
                for (int c = 0; c < comps.Length; c++)
                {
                    if (comps[c] == null) continue;
                    if (seen.Add(comps[c].GetInstanceID())) outList.Add(comps[c]);
                }
            }
        }

        /// <summary>切换全部零件渲染器的开关。</summary>
        internal static void ToggleRenderers()
        {
            RenderersOff = !RenderersOff;
            var list = new List<MeshRenderer>(16000);
            CollectPartComponents<MeshRenderer>(list);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) list[i].enabled = !RenderersOff;
            }
            Suite.ResetFrameStats();
            Suite.Log.LogInfo("[Perf] 零件渲染器 " + (RenderersOff ? "已全部关闭" : "已恢复")
                              + "（" + list.Count + " 个）；等 2 秒后按 F12 看帧时间变化");
        }

        /// <summary>切换全部零件碰撞体的开关。</summary>
        internal static void ToggleColliders()
        {
            CollidersOff = !CollidersOff;
            var list = new List<Collider>(16000);
            CollectPartComponents<Collider>(list);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) list[i].enabled = !CollidersOff;
            }
            Suite.ResetFrameStats();
            Suite.Log.LogInfo("[Perf] 零件碰撞体 " + (CollidersOff ? "已全部关闭（物理宽相不再处理它们）" : "已恢复")
                              + "（" + list.Count + " 个）；等 2 秒后按 F12 看帧时间变化");
        }

        /// <summary>切换实时阴影开关。</summary>
        internal static void ToggleShadows()
        {
            bool nowOff = QualitySettings.shadows == ShadowQuality.Disable;
            QualitySettings.shadows = nowOff ? ShadowQuality.All : ShadowQuality.Disable;
            Suite.ResetFrameStats();
            Suite.Log.LogInfo("[Perf] 实时阴影 " + (nowOff ? "已恢复" : "已关闭")
                              + "（当前=QualitySettings.shadows " + QualitySettings.shadows + "）；等 2 秒后按 F12 看帧时间变化");
        }

        // ── 船坞模式：进船坞自动关实时阴影 ────────────────────────────────────
        // F4 实测：12418 个零件的船，开阴影 141ms/帧，关阴影 74.5ms/帧，
        // 也就是说光阴影一项就吃掉 67ms。影子在船坞里只是观感，不影响任何数据，
        // 进船坞自动关掉、离开自动恢复。

        /// <summary>进船坞是否自动关闭实时阴影。</summary>
        internal static bool DockShadowOff = true;

        private static bool _dockModeApplied;
        private static ShadowQuality _savedShadows;

        /// <summary>进出船坞时自动切换阴影设置。</summary>
        internal static void TickDockMode()
        {
            bool inDock;
            try { inDock = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Dock"; }
            catch { return; }

            if (inDock && !_dockModeApplied)
            {
                _dockModeApplied = true;
                _savedShadows = QualitySettings.shadows;
                if (DockShadowOff)
                {
                    QualitySettings.shadows = ShadowQuality.Disable;
                    Suite.ResetFrameStats();
                    Suite.Log.LogInfo("[Perf] 进入船坞：已自动关闭实时阴影（实测省 67ms/帧）；"
                                      + "离开船坞自动恢复，可用 world.txt 的 global.perfDockShadowOff=0 关掉这个行为");
                }
            }
            else if (!inDock && _dockModeApplied)
            {
                _dockModeApplied = false;
                QualitySettings.shadows = _savedShadows;
                Suite.Log.LogInfo("[Perf] 离开船坞：实时阴影已恢复为 " + _savedShadows);
            }
        }

        /// <summary>输出渲染统计与合批建议。</summary>
        internal static void Dump()

        {
            PartAttribute[] parts = UnityEngine.Object.FindObjectsOfType<PartAttribute>();
            var materials = new HashSet<int>();
            var meshes = new HashSet<int>();
            var pairs = new HashSet<long>();
            int renderers = 0;
            int enabledRenderers = 0;
            int emptyRenderers = 0;
            int smallEnough = 0;      // 顶点数 <= 300，动态合批的体型门槛
            long totalVerts = 0;
            var byMesh = new Dictionary<int, int>();
            var vertsByMesh = new Dictionary<int, int>();

            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                Renderer[] rs = parts[i].GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < rs.Length; r++)
                {
                    Renderer rr = rs[r];
                    if (rr == null) continue;
                    renderers++;
                    if (rr.enabled) enabledRenderers++;

                    Material m = rr.sharedMaterial;
                    Mesh mesh = null;
                    MeshFilter mf = rr.GetComponent<MeshFilter>();
                    if (mf != null) mesh = mf.sharedMesh;

                    int mid = m != null ? m.GetInstanceID() : 0;
                    int gid = mesh != null ? mesh.GetInstanceID() : 0;
                    materials.Add(mid);
                    if (gid != 0) meshes.Add(gid);
                    pairs.Add(((long)mid << 32) ^ (uint)gid);
                    if (gid != 0)
                    {
                        int c;
                        byMesh.TryGetValue(gid, out c);
                        byMesh[gid] = c + 1;

                        int vc = mesh != null ? mesh.vertexCount : 0;
                        if (vc == 0) emptyRenderers++;
                        else
                        {
                            totalVerts += vc;
                            if (vc <= 300) smallEnough++;
                        }
                        int vPrev;
                        vertsByMesh.TryGetValue(gid, out vPrev);
                        vertsByMesh[gid] = vPrev + vc;
                    }
                }
            }

            var sb = new StringBuilder();
            sb.Append("[Perf] 场景=").Append(InBuilder() ? "船坞" : "其它");
            sb.Append(" 零件=").Append(parts.Length);
            sb.Append(" 渲染器=").Append(renderers).Append("(启用 ").Append(enabledRenderers).Append(')');
            sb.Append(" 独立材质=").Append(materials.Count);
            sb.Append(" 独立网格=").Append(meshes.Count);
            sb.Append(" 理论批次=").Append(pairs.Count).Append("(按材质+网格分组)");
            Suite.Log.LogInfo(sb.ToString());

            Suite.Log.LogInfo("[Perf] 空网格渲染器=" + emptyRenderers
                              + " 有几何的渲染器=" + (renderers - emptyRenderers)
                              + " 顶点总数=" + totalVerts
                              + " 其中<=300顶点的=" + smallEnough
                              + " 去重网格=" + meshes.Count);

            // 合并之后零件渲染器全被关掉，上面那行统计就不代表实际绘制量了，
            // 这里再报一次「场景里真正在画的网格渲染器」，用来验证合批效果。
            int sceneAll = 0, sceneOn = 0;
            MeshRenderer[] allMr = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
            for (int i = 0; i < allMr.Length; i++)
            {
                if (allMr[i] == null) continue;
                sceneAll++;
                if (allMr[i].enabled && allMr[i].gameObject.activeInHierarchy) sceneOn++;
            }
            Suite.Log.LogInfo("[Perf] 场景总网格渲染器=" + sceneAll + "（正在绘制 " + sceneOn + " 个）"
                              + (ShipCombiner.Active ? "  ← 已处于合并视图" : "  ← 未合并（F9 可合并）"));

            // 帧时间 + 场景里的脚本/碰撞体数量：判断「卡」是帧率低、还是被单次重活堵住。
            // 12448 个渲染器就算 Draw Call 很低，也仍然要参与视锥剔除、每帧遍历 Transform。
            int behaviours = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>().Length;
            int colliders = UnityEngine.Object.FindObjectsOfType<Collider>().Length;
            float avgMs = Suite.FrameAvgDt * 1000f;
            float maxMs = Suite.FrameMaxDt * 1000f;
            float lastMs = Suite.FrameLastDt * 1000f;
            Suite.Log.LogInfo("[Perf] 帧时间 平均=" + avgMs.ToString("F2") + "ms 峰值=" + maxMs.ToString("F2")
                              + "ms 最近=" + lastMs.ToString("F2") + "ms（采样 " + Suite.FrameSamples + " 帧）");
            Suite.Log.LogInfo("[Perf] 场景 MonoBehaviour=" + behaviours + " 个，Collider=" + colliders + " 个"
                              + "（每个零件至少各一个，是「鼠标不动也吃满单核」的主要嫌疑）");

            int topMesh = 0, topCount = 0;
            foreach (KeyValuePair<int, int> kv in byMesh)
            {
                if (kv.Value > topCount) { topCount = kv.Value; topMesh = kv.Key; }
            }
            if (topCount > 0)
                Suite.Log.LogInfo("[Perf] 复用最多的网格 instanceId=" + topMesh + " 用了 " + topCount + " 次（这一组最适合实例化）");
        }

        /// <summary>装甲视图 / 模块视图 / 顶点编辑等特殊视图：这时候零件的材质归 TechView_Manager 管。</summary>
        private static bool InTechView()
        {
            try
            {
                TechView_Manager tv = TechView_Manager.Instance;
                return tv != null && tv.techViewMode != TechView_Manager.TechViewMode.Normal;
            }
            catch { return false; }
        }

        /// <summary>把同色零件指回共享材质，并打开 GPU 实例化。</summary>
        internal static int ApplyAll(bool force)
        {
            if (!ShareMaterials) return 0;
            if (OnlyInBuilder && !InBuilder()) return 0;
            // 特殊视图下别动材质：TechView 给每个零件单独 new 了装甲色/模块色材质，
            // 这里一改 sharedMaterial 就把视图颜色冲掉了（用户看到的"视图异常"）。
            if (InTechView()) return 0;

            PartAttribute[] parts = UnityEngine.Object.FindObjectsOfType<PartAttribute>();
            int changed = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                PartAttribute part = parts[i];
                if (part == null) continue;
                Color color = part.color;

                Renderer[] rs = part.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < rs.Length; r++)
                {
                    Renderer rr = rs[r];
                    if (rr == null) continue;
                    // 带色罩的部件自己管颜色，不要动
                    if (rr.GetComponent<Part_ColorMask>() != null) continue;

                    Material baseMat = rr.sharedMaterial;
                    if (baseMat == null) continue;

                    Material shared = Shared(baseMat, color);
                    if (shared == null) continue;
                    if (!ReferenceEquals(rr.sharedMaterial, shared))
                    {
                        rr.sharedMaterial = shared;
                        changed++;
                    }
                }
            }

            _applyCount++;
            _lastPartCount = parts.Length;
            if (changed > 0 || force)
                Suite.Log.LogInfo("[Perf] 材质共享完成：零件 " + parts.Length + " 个，改写渲染器 " + changed
                                  + " 个，缓存材质 " + _cache.Count + " 份（第 " + _applyCount + " 次）");
            return changed;
        }

        private static Material Shared(Material baseMat, Color color)
        {
            Color32 c = color;
            long key = ((long)baseMat.GetInstanceID() << 32)
                       ^ (uint)((c.r << 24) | (c.g << 16) | (c.b << 8) | c.a);

            Material cached;
            if (_cache.TryGetValue(key, out cached))
            {
                if (cached != null) return cached;
            }

            try
            {
                Material mat = new Material(baseMat);
                mat.color = c;
                if (EnableInstancing) mat.enableInstancing = true;
                mat.name = baseMat.name + "#" + ColorUtility.ToHtmlStringRGBA(c);
                _cache[key] = mat;
                return mat;
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[Perf] 共享材质创建失败: " + ex.Message);
                _cache[key] = null;
                return null;
            }
        }

        /// <summary>由 Suite.Update 调用：船坞里零件数量变化后自动重跑一次（节流 1 秒）。</summary>
        internal static void Tick()
        {
            if (!ShareMaterials) return;
            if (OnlyInBuilder && !InBuilder()) return;
            if (InTechView()) return;
            if (Time.unscaledTime - _lastTick < 4f) return;
            _lastTick = Time.unscaledTime;

            int count;
            try { count = UnityEngine.Object.FindObjectsOfType<PartAttribute>().Length; }
            catch { return; }

            if (count == _lastPartCount) return;
            ApplyAll(false);
        }
    }

    /// <summary>渲染优化模块。</summary>
    internal sealed class PerfModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "渲染优化"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 70; } }

        /// <summary>读取性能开关配置并初始化。</summary>
        public void Initialize()
        {
            try
            {
                CfgTable world = Tables.Get(Tables.World);
                world.SetDefault("global", "perfShareMaterials", "0",
                    "1=船坞里让同色零件共用材质（原版每个零件都自带一份材质克隆，几千零件就是几千次 Draw Call）");
                world.SetDefault("global", "perfInstancing", "1",
                    "1=给共享材质打开 GPU Instancing（着色器支持时由 GPU 合批）");
                world.SetDefault("global", "perfOnlyInBuilder", "1",
                    "1=只在船坞里替换材质（战斗里替换会影响受击闪白等逻辑）");
                world.SetDefault("global", "perfDockShadowOff", "1",
                    "1=进船坞自动关实时阴影、离开自动恢复（实测 141ms/帧 → 74.5ms/帧）");
                world.SetDefault("global", "dockMergeMinParts", "4000",
                    "船坞合批（8m 格 × 材质合成大网格）的触发门槛：零件数低于这个值不合批，因为小船合批更慢；0=永远合");
                world.SetDefault("global", "wikiDefaults", "1",
                    "1=启动时读取 _wiki_defaults.txt（百度百科众数统计，由 tools 目录脚本生成）");
                world.SetDefault("global", "wikiAutoFill", "0",
                    "1=对没在 weapons.txt 里单独配置射程的武器，套用百科众数射程（会明显改变平衡，默认关）");
                world.SetDefault("global", "vanillaDefaults", "1",
                    "1=进游戏自动把每个原版零件的原始数值导出到 _part_defaults.txt（配置表编辑器用它显示「原版值」列）");
                world.SetDefault("global", "vanillaDefaultsAutoScan", "1",
                    "1=文件缺失时进游戏自动分帧扫一遍；0=只在你按 F3 时导出");
                world.Save();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Perf] 写入默认值失败: " + ex.Message);
            }

            Read();
            Suite.Log.LogInfo("[Perf] 渲染优化: 材质共享=" + (RenderPerf.ShareMaterials ? "开" : "关")
                              + " GPU实例化=" + (RenderPerf.EnableInstancing ? "开" : "关")
                              + " 仅船坞=" + (RenderPerf.OnlyInBuilder ? "是" : "否")
                              + "（F12 统计，F8 立即重建）");
        }

        /// <summary>重载性能开关配置。</summary>
        public void OnReload()
        {
            RenderPerf.Clear();
            Read();
        }

        private static void Read()
        {
            CfgTable world = Tables.Get(Tables.World);
            RenderPerf.ShareMaterials = world.GetBool("global", "perfShareMaterials", false);
            RenderPerf.EnableInstancing = world.GetBool("global", "perfInstancing", true);
            RenderPerf.OnlyInBuilder = world.GetBool("global", "perfOnlyInBuilder", true);
            RenderPerf.DockShadowOff = world.GetBool("global", "perfDockShadowOff", true);
            // 船坞合批的触发门槛（零件数）。小船合批是纯亏：遍历 + 建网格 + 还原，
            // 比省下来的提交开销更贵，所以默认 4000 零件以上才合。
            try
            {
                int minParts = world.GetInt("global", "dockMergeMinParts", 4000);
                if (minParts < 0) minParts = 0;
                GameCompat.SetDockBatchMinParts(minParts);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[Perf] 设置合批阈值失败: " + e.Message);
            }
        }
    }
}
