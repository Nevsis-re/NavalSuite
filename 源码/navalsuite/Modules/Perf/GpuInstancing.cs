using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// GPU 实例化开关（m22294）。
    /// 原版大量零件共用同一份材质（船体板、栏杆、飞机蒙皮都是），但材质的
    /// Material.enableInstancing 是关的，于是每块零件都要单独提交一次绘制。
    /// 这里只做一件事：把场景里「同一份材质被 2 个以上渲染器共用」的材质打开实例化，
    /// 剩下的合批由 Unity 的 GPU Instancing 自己完成——不挂钩、不改渲染管线。
    /// </summary>
    internal static class GpuInstancing
    {
        private const string LogTag = "[GPU实例化] ";
        private const float ScanInterval = 6f;

        private static float _nextScan;
        private static bool _loggedThisScene;
        private static int _lastScene;
        private static int _enabledMats;
        private static int _failedMats;

        /// <summary>是否启用 GPU Instancing，读取功能开关。</summary>
        internal static bool Enabled
        {
            get { return FeatureGate.On("perf.gpuInstancing"); }
        }

        /// <summary>已启用实例化的材质数。</summary>
        internal static int EnabledMaterials { get { return _enabledMats; } }

        /// <summary>定时扫描材质并开启 GPU Instancing。</summary>
        internal static void Tick()
        {
            if (!Enabled) return;
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + ScanInterval;

            int scene = 0;
            try { scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex; } catch { }
            if (scene != _lastScene) { _lastScene = scene; _loggedThisScene = false; _enabledMats = 0; _failedMats = 0; }

            Renderer[] all;
            try { all = UnityEngine.Object.FindObjectsOfType<Renderer>(); }
            catch (Exception e) { Warn("扫描渲染器失败：" + e.Message); return; }
            if (all == null || all.Length == 0) return;

            // 统计「被多个渲染器共用」的材质：只对这些开实例化，独一份的材质开了也没收益
            Dictionary<Material, int> count = new Dictionary<Material, int>(Mathf.Min(all.Length, 4096));
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m;
                try { m = r.sharedMaterial; } catch { continue; }
                if (m == null) continue;
                int n;
                count.TryGetValue(m, out n);
                count[m] = n + 1;
            }

            int on = 0, fail = 0;
            foreach (KeyValuePair<Material, int> kv in count)
            {
                if (kv.Value < 2) continue;
                Material m = kv.Key;
                if (m == null || m.enableInstancing) { on++; continue; }
                try
                {
                    m.enableInstancing = true;
                    on++;
                }
                catch (Exception) { fail++; }
            }

            bool grew = on > _enabledMats + 8 || fail > _failedMats + 8;
            _enabledMats = on;
            _failedMats = fail;

            if (!_loggedThisScene || grew)
            {
                _loggedThisScene = true;
                Log("共用材质 " + count.Count + " 份，已开启 GPU 实例化 " + on + " 份"
                    + (fail > 0 ? ("（" + fail + " 份材质的着色器不支持，已跳过）") : "")
                    + "；零件多时能明显减少绘制提交。");
            }
        }

        /// <summary>导出/调试用：当前场景里的实例化统计。</summary>
        internal static string Describe()
        {
            if (!Enabled) return "已关闭";
            return "开启（当前场景 " + _enabledMats + " 份材质）";
        }

        private static void Log(string msg)
        {
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
        }

        private static void Warn(string msg)
        {
            if (Suite.Log != null) Suite.Log.LogWarning(LogTag + msg);
        }
    }
}
