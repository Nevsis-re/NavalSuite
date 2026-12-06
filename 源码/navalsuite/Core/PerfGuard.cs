using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 每帧性能守门（m15817 第③块：战斗中 FPS 低但硬件利用率低）。
    ///
    /// Unity 的 MonoBehaviour.Update 全在主线程上跑，插件每帧 20 多个 Tick 加在一起会拉长
    /// 主线程帧时间；主线程一卡，GPU 与其它核心就在空等（利用率低、FPS 低）。
    /// 这里做两件事：
    ///
    ///   1) 给每个 Tick 计时并按 20 秒窗口统计，日志里能看到「谁是主线程大头」；
    ///   2) 每帧设一个主线程预算（默认 3.5ms）：预算用完就跳过后面的非关键 Tick，
    ///      关键 Tick（战术指令、编队 UI、框选、面板）永远不跳。被跳过的 Tick 下一帧继续，
    ///      这些模块本身都有 0.1~5 秒的内部节流，少跑几帧不影响行为。
    ///
    /// 预算设 0 = 不限（回到旧行为）；值调大 = 更跟手但更吃主线程；调小 = FPS 更稳。
    /// </summary>
    internal static class PerfGuard
    {
        /// <summary>单帧性能预算（毫秒）。</summary>
        internal static float BudgetMs = 3.5f;
        /// <summary>耗时统计的报告间隔（秒）。</summary>
        internal const float ReportInterval = 20f;

        private sealed class Cost
        {
            /// <summary>按标签累计的耗时。</summary>
            internal double Sum;
            /// <summary>单项耗时峰值。</summary>
            internal double Max;
            /// <summary>调用次数。</summary>
            internal int Count;
            /// <summary>因超预算跳过的次数。</summary>
            internal int Skipped;
            /// <summary>指数平滑后的平均耗时。</summary>
            internal double Ema;
            /// <summary>单项平均耗时。</summary>
            internal double Avg { get { return Count > 0 ? Sum / Count : 0.0; } }
        }

        private static readonly Dictionary<string, Cost> _costs = new Dictionary<string, Cost>(StringComparer.Ordinal);
        private static double _frameMs;
        private static float _nextReport;
        private static float _nextSummary;
        private static int _frames;
        private static int _skipped;
        private static bool _recording;   // 只在 Update 帧内统计，避免把 Awake 的 Init 耗时算成每帧成本

        /// <summary>当前帧累计耗时（毫秒）。</summary>
        internal static double FrameMs { get { return _frameMs; } }
        /// <summary>本秒跳过的任务数。</summary>
        internal static int SkippedThisSecond { get { return _skipped; } }

        /// <summary>开始新一帧的计时。</summary>
        internal static void BeginFrame()
        {
            _frameMs = 0.0;
            _frames++;
            _recording = true;
        }

        /// <summary>结束本帧计时。</summary>
        internal static void EndFrame()
        {
            _recording = false;
        }

        /// <summary>本帧还有没有预算跑这个 Tick（用该 Tick 的历史平均耗时作为权重）。</summary>
        internal static bool Allow(string label)
        {
            if (BudgetMs <= 0f) return true;
            Cost c;
            if (!_costs.TryGetValue(label, out c))
            {
                c = new Cost();
                _costs[label] = c;
            }
            // 用指数滑动平均当权重，并夹到预算的一半：
            // 老写法用窗口平均值，一次 15ms 尖峰会让 Avg 长期偏大，
            // 这个 Tick 于是在整个窗口里再也进不来（Report 里也看不到它）——度量本身失真（插件审计 §6）。
            double weight = c.Ema > 0.0 ? Math.Min(c.Ema, (double)BudgetMs * 0.5) : 0.25;
            bool ok = _frameMs + weight <= BudgetMs;
            if (!ok) c.Skipped++;
            return ok;
        }

        /// <summary>记录一次带标签的耗时。</summary>
        internal static void Record(string label, long startTimestamp)
        {
            if (!_recording) return;
            double ms = (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
            _frameMs += ms;
            Cost c;
            if (!_costs.TryGetValue(label, out c))
            {
                c = new Cost();
                _costs[label] = c;
            }
            c.Sum += ms;
            if (ms > c.Max) c.Max = ms;
            c.Count++;
            c.Ema = c.Count <= 1 ? ms : c.Ema * 0.8 + ms * 0.2;
        }

        /// <summary>记录一次因超预算而跳过。</summary>
        internal static void Skip()
        {
            _skipped++;
        }

        /// <summary>每 20 秒打一次「主线程占比 Top 6」，只在真的过重（平均 > 1ms）时打，避免刷日志。</summary>
        internal static void Report()
        {
            float now = Time.unscaledTime;
            if (now < _nextReport) return;
            _nextReport = now + ReportInterval;
            if (BudgetMs > 0f && _frameMs > BudgetMs * 3f)
            {
                // 偶发尖峰（读档/开面板）不当作常态
            }
            if (_costs.Count == 0 || _frames < 120) return;

            List<KeyValuePair<string, Cost>> list = new List<KeyValuePair<string, Cost>>(_costs);
            list.Sort(delegate(KeyValuePair<string, Cost> a, KeyValuePair<string, Cost> b)
            {
                return b.Value.Avg.CompareTo(a.Value.Avg);
            });

            double total = 0.0;
            for (int i = 0; i < list.Count; i++) total += list[i].Value.Avg;

            _frames = 0;
            _skipped = 0;
            if (total < 1.0) return;   // 插件整体占用很小，不刷日志

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("[性能守门] 插件主线程均值 ").Append(total.ToString("F2")).Append("ms/帧（预算 ")
              .Append(BudgetMs.ToString("F1")).Append("ms，本帧 ").Append(_frameMs.ToString("F2")).Append("ms）Top: ");
            int top = Mathf.Min(6, list.Count);
            for (int i = 0; i < top; i++)
            {
                if (i > 0) sb.Append("，");
                sb.Append(list[i].Key.Replace(".Tick", "")).Append(' ')
                  .Append(list[i].Value.Avg.ToString("F2")).Append("ms");
            }
            int starved = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].Value.Skipped > 0) starved++;
            if (starved > 0)
            {
                sb.Append(" | 预算跳过: ");
                bool first = true;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Value.Skipped <= 0) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append(list[i].Key.Replace(".Tick", "")).Append(" x").Append(list[i].Value.Skipped);
                }
            }
            if (Suite.Log != null) Suite.Log.LogInfo(sb.ToString());

            // 窗口统计清零，下一窗口重新开始
            for (int i = 0; i < list.Count; i++) list[i].Value.Sum = 0.0;
            foreach (KeyValuePair<string, Cost> kv in _costs)
            {
                kv.Value.Sum = 0.0;
                kv.Value.Max = 0.0;
                kv.Value.Count = 0;
                kv.Value.Skipped = 0;
            }
        }

        /// <summary>输出耗时最高的前几项。</summary>
        internal static void LogSummary()
        {
            if (Suite.Log == null || _costs.Count == 0) return;
            List<KeyValuePair<string, Cost>> list = new List<KeyValuePair<string, Cost>>(_costs);
            list.Sort(delegate(KeyValuePair<string, Cost> a, KeyValuePair<string, Cost> b)
            {
                return b.Value.Max.CompareTo(a.Value.Max);
            });
            int top = Mathf.Min(5, list.Count);
            for (int i = 0; i < top; i++)
            {
                Suite.Log.LogInfo("[性能守门] " + list[i].Key + " 峰值 " + list[i].Value.Max.ToString("F2") + "ms");
            }
        }
    }
}
