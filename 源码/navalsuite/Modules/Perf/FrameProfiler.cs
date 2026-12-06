using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.LowLevel;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 游戏侧帧时间分解（m24730：先量再改）。
    ///
    /// 插件自己的 PerfGuard 只能看到「插件占了主线程多少」，看不到引擎把剩下的 20 多毫秒
    /// 花在哪。这里用 Unity 的 PlayerLoop API 在引擎主循环的三个脚本阶段前后插标记：
    ///
    ///   帧开始 → FixedUpdate → Update（脚本 Update/协程）→ PreLateUpdate（LateUpdate /
    ///   动画 / 相机跟随）→ 渲染（引擎内部，用整帧减脚本时间估算）→ 帧结束
    ///
    /// 每 5 秒打一行：
    ///   [帧分解] 41.2 fps 24.3ms = Fixed 0.2 + Update 3.1 + Late 1.4 + 渲染/其它 19.6ms
    ///
    /// 用途：判断是「脚本 CPU 瓶颈」还是「GPU / 渲染线程瓶颈」。
    /// 渲染/其它占大头 → 降画质有收益；Update/Late 占大头 → 应从游戏逻辑下手。
    /// 开销：每帧约 8 次 Stopwatch 读取（0.01ms 级），可用 perf.frameProfile 关掉。
    /// </summary>
    internal static class FrameProfiler
    {
        /// <summary>是否启用帧分解采样。</summary>
        internal static bool Enabled = true;
        private const float ReportInterval = 5f;

        private const int IdxFrame = 0;
        private const int IdxFixed = 1;
        private const int IdxUpdate = 2;
        private const int IdxLate = 3;
        private const int IdxRender = 4;
        private const int PhaseCount = 3;

        private static readonly string[] _names = { "帧", "Fixed", "Update", "Late", "渲染/其它" };
        private static readonly double[] _sum = new double[5];
        private static readonly double[] _max = new double[5];
        private static readonly int[] _count = new int[5];
        private static readonly long[] _phaseStart = new long[PhaseCount];

        private static int _installed;
        private static long _frameStart;
        private static int _frames;
        private static float _nextReport;
        private static bool _inFrame;

        /// <summary>是否已接入 PlayerLoop。</summary>
        internal static bool Installed { get { return _installed != 0; } }

        /// <summary>把分段计时接入 PlayerLoop。</summary>
        internal static void Install()
        {
            if (_installed != 0) return;
            try
            {
                PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
                loop.subSystemList = BuildRoot(loop.subSystemList);
                PlayerLoop.SetPlayerLoop(loop);
                _installed = 1;
                if (Suite.Log != null)
                {
                    Suite.Log.LogInfo("[帧分解] 已接入 PlayerLoop 采样（Fixed / Update / LateUpdate / 渲染 分段计时）。");
                }
            }
            catch (Exception ex)
            {
                _installed = 0;
                if (Suite.Log != null) Suite.Log.LogWarning("[帧分解] PlayerLoop 不可用，跳过：" + ex.Message);
            }
        }

        private static PlayerLoopSystem[] BuildRoot(PlayerLoopSystem[] list)
        {
            var result = new List<PlayerLoopSystem>(list == null ? 2 : list.Length + 2);
            result.Add(Marker(FrameBegin));
            if (list != null)
            {
                for (int i = 0; i < list.Length; i++)
                {
                    PlayerLoopSystem sys = list[i];
                    string n = sys.type != null ? sys.type.Name : string.Empty;
                    if (n == "FixedUpdate") sys.subSystemList = Wrap(sys.subSystemList, 0);
                    else if (n == "Update") sys.subSystemList = Wrap(sys.subSystemList, 1);
                    else if (n == "PreLateUpdate") sys.subSystemList = Wrap(sys.subSystemList, 2);
                    result.Add(sys);
                }
            }
            result.Add(Marker(FrameEnd));
            return result.ToArray();
        }

        private static PlayerLoopSystem[] Wrap(PlayerLoopSystem[] subs, int phase)
        {
            var list = new List<PlayerLoopSystem>(subs != null ? subs.Length + 2 : 2);
            switch (phase)
            {
                case 0:
                    list.Add(Marker(FixedBegin));
                    break;
                case 1:
                    list.Add(Marker(UpdateBegin));
                    break;
                default:
                    list.Add(Marker(LateBegin));
                    break;
            }
            if (subs != null) list.AddRange(subs);
            switch (phase)
            {
                case 0:
                    list.Add(Marker(FixedEnd));
                    break;
                case 1:
                    list.Add(Marker(UpdateEnd));
                    break;
                default:
                    list.Add(Marker(LateEnd));
                    break;
            }
            return list.ToArray();
        }

        private static PlayerLoopSystem Marker(PlayerLoopSystem.UpdateFunction fn)
        {
            return new PlayerLoopSystem
            {
                type = typeof(FrameProfiler),
                updateDelegate = fn,
            };
        }

        private static void FrameBegin()
        {
            _inFrame = true;
            if (!Enabled) return;
            _frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        private static void FrameEnd()
        {
            if (!Enabled || !_inFrame) return;
            _inFrame = false;
            double ms = Elapsed(_frameStart);
            Add(IdxFrame, ms);
            double scripted = Avg(IdxFixed) + Avg(IdxUpdate) + Avg(IdxLate);
            double render = ms - scripted;
            Add(IdxRender, render > 0.0 ? render : 0.0);
            _frames++;
            if (UnityEngine.Time.unscaledTime >= _nextReport) Report();
        }

        private static void FixedBegin() { if (Enabled) _phaseStart[0] = System.Diagnostics.Stopwatch.GetTimestamp(); }
        private static void FixedEnd() { if (Enabled) Close(0, IdxFixed); }
        private static void UpdateBegin() { if (Enabled) _phaseStart[1] = System.Diagnostics.Stopwatch.GetTimestamp(); }
        private static void UpdateEnd() { if (Enabled) Close(1, IdxUpdate); }
        private static void LateBegin() { if (Enabled) _phaseStart[2] = System.Diagnostics.Stopwatch.GetTimestamp(); }
        private static void LateEnd() { if (Enabled) Close(2, IdxLate); }

        private static void Close(int phase, int idx)
        {
            long start = _phaseStart[phase];
            if (start == 0L) return;
            _phaseStart[phase] = 0L;
            Add(idx, Elapsed(start));
        }

        private static decimal _unused;
        private static void Add(int idx, double ms)
        {
            _sum[idx] += ms;
            if (ms > _max[idx]) _max[idx] = ms;
            _count[idx]++;
        }

        private static double Avg(int idx)
        {
            return _count[idx] > 0 ? _sum[idx] / _count[idx] : 0.0;
        }

        private static double Elapsed(long start)
        {
            return (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        private static void Report()
        {
            _nextReport = UnityEngine.Time.unscaledTime + ReportInterval;
            if (_count[IdxFrame] < 30) return;
            double frame = Avg(IdxFrame);
            double fps = frame > 0.001 ? 1000.0 / frame : 0.0;
            StringBuilder sb = new StringBuilder(180);
            sb.Append("[帧分解] ").Append(fps.ToString("0.0")).Append(" fps ").Append(frame.ToString("0.0")).Append("ms = ");
            sb.Append("Fixed ").Append(Avg(IdxFixed).ToString("0.0"));
            sb.Append(" + Update ").Append(Avg(IdxUpdate).ToString("0.0"));
            sb.Append(" + Late ").Append(Avg(IdxLate).ToString("0.0"));
            sb.Append(" + 渲染/其它 ").Append(Avg(IdxRender).ToString("0.0"));
            sb.Append("（峰值 Update ").Append(_max[IdxUpdate].ToString("0.0"))
              .Append(" / Late ").Append(_max[IdxLate].ToString("0.0")).Append("）");
            if (Suite.Log != null) Suite.Log.LogInfo(sb.ToString());
            for (int i = 0; i < 5; i++)
            {
                _sum[i] = 0.0;
                _max[i] = 0.0;
                _count[i] = 0;
            }
            _frames = 0;
        }
    }
}
