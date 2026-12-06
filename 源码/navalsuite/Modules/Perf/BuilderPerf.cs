using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 船坞（Dock）卡顿的量化与节流。
    ///
    /// 已有事实（反编译源码）：
    /// · `Data_Manager.CalculateShipData()` 是 O(零件数) 的全量重算，而且每次开头都调
    ///   `ShipConfig.LoadFromResources()` → `Game.LoadConfig&lt;ShipConfig&gt;("ShipConfig")`，
    ///   也就是**每次都 Resources.Load + 解析一遍配置**；
    /// · `UI_InfoPanel.RefreshInfo()` 每次都调一次 `CalculateShipData()`，而放置/删除/改颜色
    ///   的每个入口都会调 `RefreshInfo()`，一次放置动作可能触发好几次；
    /// · `Builder_Camera.AutoSaveUpdate()` 每帧都拼字符串写 `autoSaveText.text`
    ///   （`trans["AutoSave"] + " " + timer.ToString("0") + " s"`），每帧 2 次字符串分配。
    ///
    /// 这里做三件事，全部可关：
    /// ① 计时：把这些方法的耗时累计起来，F12 打印——先看清是谁在吃单核，再决定怎么改；
    /// ② 缓存 `ShipConfig`：一次 Resources.Load 之后复用；
    /// ③ `RefreshInfo` 合帧：0.1 秒内多次调用只算一次，剩余请求在帧末补一次。
    /// </summary>
    internal static class BuilderPerf
    {
        /// <summary>是否启用船坞性能计时。</summary>
        internal static bool Enabled = true;
        /// <summary>是否合并同一帧内的信息面板刷新。</summary>
        internal static bool CoalesceRefresh = true;
        /// <summary>是否缓存 ShipConfig。</summary>
        internal static bool CacheShipConfig = true;
        /// <summary>是否缓存舰船数据。</summary>
        internal static bool CacheShipData = true;

        /// <summary>船坞里 CalculateShipData 的结果在这种时间内可以被复用（秒）。
        /// 12418 个零件一次要 240ms，放一个零件往往会连带触发好几次，
        /// 这个窗口把"连发放置"合并成一次重算。</summary>
        internal const float ShipDataCacheSeconds = 0.35f;

        private struct Stat
        {
            /// <summary>调用次数。</summary>
            internal long Calls;
            /// <summary>累计耗时（毫秒）。</summary>
            internal double TotalMs;
            /// <summary>单次最大耗时（毫秒）。</summary>
            internal double MaxMs;
        }

        private static readonly Dictionary<string, Stat> _stats = new Dictionary<string, Stat>();
        private static ShipConfig _shipConfig;
        private static float _lastRefreshAt = -10f;
        private static bool _pendingRefresh;
        private static bool _inRefresh;
        private static ShipData _cachedData;
        private static Data_Manager _cachedOwner;
        private static float _cachedAt = -10f;
        private static long _cacheHits;

        /// <summary>清空计时与缓存状态。</summary>
        internal static void Reset()
        {
            _stats.Clear();
            _shipConfig = null;
            _pendingRefresh = false;
            _lastRefreshAt = -10f;
            _cachedData = null;
            _cachedOwner = null;
            _cachedAt = -10f;
            _cacheHits = 0L;
        }

        private static void Record(string name, long ticks)
        {
            double ms = ticks * 1000.0 / Stopwatch.Frequency;
            Stat s;
            if (!_stats.TryGetValue(name, out s)) s = default(Stat);
            s.Calls++;
            s.TotalMs += ms;
            if (ms > s.MaxMs) s.MaxMs = ms;
            _stats[name] = s;
        }

        /// <summary>输出按累计耗时排序的船坞计时。</summary>
        internal static void Dump()
        {
            if (_stats.Count == 0)
            {
                Suite.Log.LogInfo("[Perf] 还没有计时数据（要先在船坞里操作一下）");
                return;
            }

            var list = new List<KeyValuePair<string, Stat>>(_stats);
            list.Sort(delegate (KeyValuePair<string, Stat> a, KeyValuePair<string, Stat> b)
            {
                return b.Value.TotalMs.CompareTo(a.Value.TotalMs);
            });

            Suite.Log.LogInfo("[Perf] === 船坞计时（按累计耗时排序）===");
            for (int i = 0; i < list.Count; i++)
            {
                Stat s = list[i].Value;
                double avg = s.Calls > 0 ? s.TotalMs / s.Calls : 0;
                var sb = new StringBuilder();
                sb.Append("[Perf] ").Append(list[i].Key.PadRight(34));
                sb.Append(" 次数=").Append(s.Calls);
                sb.Append(" 累计=").Append(s.TotalMs.ToString("F1")).Append("ms");
                sb.Append(" 平均=").Append(avg.ToString("F2")).Append("ms");
                sb.Append(" 峰值=").Append(s.MaxMs.ToString("F2")).Append("ms");
                Suite.Log.LogInfo(sb.ToString());
            }
            Suite.Log.LogInfo("[Perf] 提示：若“累计”很大而“峰值”很小，说明是高频小调用（合帧能解决）；"
                              + "峰值很大说明是单次重活（要缓存或分帧）");
            Suite.Log.LogInfo("[Perf] CalculateShipData 结果缓存命中 " + _cacheHits
                              + " 次（同一艘船 " + ShipDataCacheSeconds.ToString("F2") + " 秒内的重算被直接复用）");
            try
            {
                var dmType = HarmonyLib.AccessTools.TypeByName("Data_Manager");
                if (dmType != null)
                {
                    var f = HarmonyLib.AccessTools.Field(dmType, "LastPerfBreakdown");
                    string line = f == null ? null : f.GetValue(null) as string;
                    if (!string.IsNullOrEmpty(line))
                    {
                        Suite.Log.LogInfo("[Perf] 上次分段: " + line);
                    }
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[Perf] 读取分段耗时失败: " + ex.Message); }
        }

        private static bool InDock()
        {
            try { return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Dock"; }
            catch { return false; }
        }

        // ── ① 计时 ────────────────────────────────────────────────────────────

        /// <summary>统计舰船数据计算的耗时。</summary>
        [HarmonyPatch(typeof(Data_Manager), "CalculateShipData")]
        internal static class CalculateShipDataPatch
        {
            private static void Prefix(out long __state)
            {
                __state = Enabled ? Stopwatch.GetTimestamp() : 0L;
            }

            private static void Postfix(long __state)
            {
                if (__state != 0L) Record("Data_Manager.CalculateShipData", Stopwatch.GetTimestamp() - __state);
            }
        }

        /// <summary>船坞里把 CalculateShipData 的结果按 0.35 秒窗口缓存。
        /// 12418 个零件一次 240ms，而放置一个零件会连带触发好几次重算。</summary>
        [HarmonyPatch(typeof(Data_Manager), "CalculateShipData")]
        internal static class CalculateShipDataCachePatch
        {
            private static bool Prefix(Data_Manager __instance, ref ShipData __result)
            {
                if (!Enabled || !CacheShipData) return true;
                if (!InDock()) return true;
                if (_cachedData == null || _cachedOwner != __instance) return true;
                if (Time.unscaledTime - _cachedAt > ShipDataCacheSeconds) return true;

                __result = _cachedData;
                _cacheHits++;
                return false;
            }

            private static void Postfix(Data_Manager __instance, ShipData __result)
            {
                if (!Enabled || !CacheShipData) return;
                if (!InDock() || __result == null) return;
                _cachedData = __result;
                _cachedOwner = __instance;
                _cachedAt = Time.unscaledTime;
            }
        }

        /// <summary>统计信息面板刷新的耗时。</summary>
        [HarmonyPatch(typeof(UI_InfoPanel), "RefreshInfo")]
        internal static class RefreshInfoPatch
        {
            private static void Prefix(out long __state)
            {
                __state = Enabled && !_inRefresh ? Stopwatch.GetTimestamp() : 0L;
            }

            private static void Postfix(long __state)
            {
                if (__state != 0L) Record("UI_InfoPanel.RefreshInfo", Stopwatch.GetTimestamp() - __state);
            }
        }

        /// <summary>统计船坞自动保存的耗时。</summary>
        [HarmonyPatch(typeof(Builder_Camera), "AutoSaveUpdate")]
        internal static class AutoSavePatch
        {
            private static void Prefix(out long __state)
            {
                __state = Enabled ? Stopwatch.GetTimestamp() : 0L;
            }

            private static void Postfix(long __state)
            {
                if (__state != 0L) Record("Builder_Camera.AutoSaveUpdate(每帧)", Stopwatch.GetTimestamp() - __state);
            }
        }

        /// <summary>统计船坞主循环的耗时。</summary>
        [HarmonyPatch(typeof(Builder_Camera), "BuilderUpdate")]
        internal static class BuilderUpdatePatch
        {
            private static void Prefix(out long __state)
            {
                __state = Enabled ? Stopwatch.GetTimestamp() : 0L;
            }

            private static void Postfix(long __state)
            {
                if (__state != 0L) Record("Builder_Camera.BuilderUpdate(每帧)", Stopwatch.GetTimestamp() - __state);
            }
        }

        /// <summary>统计舰船初始化的耗时。</summary>
        [HarmonyPatch(typeof(Ship_Manager), "InitializeShip")]
        internal static class InitializeShipPatch
        {
            private static void Prefix(out long __state)
            {
                __state = Enabled ? Stopwatch.GetTimestamp() : 0L;
            }

            private static void Postfix(long __state)
            {
                if (__state != 0L) Record("Ship_Manager.InitializeShip", Stopwatch.GetTimestamp() - __state);
            }
        }

        // ── ② 缓存 ShipConfig ─────────────────────────────────────────────────

        /// <summary>缓存 ShipConfig 避免重复加载。</summary>
        [HarmonyPatch(typeof(ShipConfig), "LoadFromResources")]
        internal static class ShipConfigCachePatch
        {
            private static bool Prefix(ref ShipConfig __result)
            {
                if (!Enabled || !CacheShipConfig) return true;
                if (_shipConfig == null)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    _shipConfig = Game.LoadConfig<ShipConfig>("ShipConfig");
                    Record("ShipConfig.Load(首次)", Stopwatch.GetTimestamp() - t0);
                    __result = _shipConfig;
                    return false;
                }
                __result = _shipConfig;
                return false;
            }
        }

        // ── ③ RefreshInfo 合帧 ────────────────────────────────────────────────

        /// <summary>合并船坞内高频的信息面板刷新。</summary>
        [HarmonyPatch(typeof(UI_InfoPanel), "RefreshInfo")]
        internal static class RefreshInfoCoalescePatch
        {
            private static bool Prefix()
            {
                if (!Enabled || !CoalesceRefresh) return true;
                if (!InDock()) return true;
                if (_inRefresh) return true;

                float now = Time.unscaledTime;
                if (now - _lastRefreshAt < 0.1f)
                {
                    // 这一帧附近已经算过一次了，先记下"待补"，真正的重算留到帧末
                    _pendingRefresh = true;
                    Record("UI_InfoPanel.RefreshInfo(被合帧)", 0L);
                    return false;
                }
                _lastRefreshAt = now;
                _pendingRefresh = false;
                return true;
            }
        }

        /// <summary>由 Suite.Update 在帧末调用：把被合掉的刷新补一次。</summary>
        internal static void Tick()
        {
            if (!Enabled || !CoalesceRefresh) return;
            if (!_pendingRefresh) return;
            if (!InDock()) { _pendingRefresh = false; return; }
            if (Time.unscaledTime - _lastRefreshAt < 0.1f) return;

            _pendingRefresh = false;
            _lastRefreshAt = Time.unscaledTime;
            UI_InfoPanel panel = UI_InfoPanel.Instance;
            if (panel == null) return;
            try
            {
                _inRefresh = true;
                panel.RefreshInfo();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Perf] 补刷新失败: " + ex.Message);
            }
            finally
            {
                _inRefresh = false;
            }
        }
    }
}
