using System;
using System.Threading;
using System.Threading.Tasks;

namespace NavalSuite
{
    /// <summary>
    /// 多线程开关的薄封装（m22294）。
    /// 目的：把插件自己的「纯 CPU 大循环」——顶点焊接、两两包围盒判定、批量距离/排序——
    /// 交给线程池，主线程只做最后的 Unity 对象操作（Unity 的 Transform / Renderer 等 API
    /// 仍然只能在主线程访问，这里不碰它们）。
    ///
    /// 由 features.txt 的 perf.mt 控制（默认开）；关掉就走原来的单线程 for 循环，
    /// 行为和引入这个类之前完全一致。
    /// </summary>
    internal static class ParallelWork
    {
        /// <summary>小于这个规模不值得开线程（线程调度开销大于收益）。</summary>
        private const int MinBatch = 256;

        /// <summary>两两比较这类 O(n²) 任务，低于这个规模也不开线程。</summary>
        private const int MinPairBatch = 400;

        private static int _uses;
        private static int _lastLogged;

        /// <summary>是否启用并行处理。</summary>
        internal static bool Enabled
        {
            get { return FeatureGate.On("perf.mt"); }
        }

        /// <summary>简单的并行 for：只用于「不访问 Unity 对象」的数组/数值循环。</summary>
        internal static void For(int count, Action<int> body)
        {
            if (count <= 0) return;
            if (!Enabled || count < MinBatch)
            {
                for (int i = 0; i < count; i++) body(i);
                return;
            }
            Note();
            try
            {
                Parallel.For(0, count, body);
            }
            catch (Exception)
            {
                // 线程池里抛异常会带走整批结果，退回单线程再算一遍最稳
                for (int i = 0; i < count; i++) body(i);
            }
        }

        /// <summary>O(n²) 两两判定：内部循环并行，结果写到调用方给的 bool[] 里。</summary>
        internal static void ForPairs(int count, Action<int> body, bool[] result)
        {
            if (count <= 0) return;
            if (!Enabled || count < MinPairBatch)
            {
                for (int i = 0; i < count; i++) body(i);
                return;
            }
            Note();
            try
            {
                Parallel.For(0, count, body);
            }
            catch (Exception)
            {
                for (int i = 0; i < count; i++) body(i);
            }
        }

        /// <summary>并行跑两个互不依赖的任务（例如同时焊两个网格）。</summary>
        internal static void Run(Action a, Action b)
        {
            if (a == null) { if (b != null) b(); return; }
            if (b == null) { a(); return; }
            if (!Enabled) { a(); b(); return; }
            Note();
            Task t = Task.Run(b);
            try { a(); } catch (Exception) { /* 保留 b 的结果 */ }
            try { t.Wait(); } catch (Exception) { }
        }

        /// <summary>已并行执行的次数。</summary>
        internal static int Uses { get { return _uses; } }

        /// <summary>返回并行使用情况文本。</summary>
        internal static string Describe()
        {
            int n = _uses;
            return n == 0 ? "未使用" : ("已并行 " + n + " 次");
        }

        private static void Note()
        {
            Interlocked.Increment(ref _uses);
            int n = _uses;
            if (n >= _lastLogged + 200)
            {
                _lastLogged = n;
                if (Suite.Log != null)
                    Suite.Log.LogInfo("[性能] 多线程已累计处理 " + n + " 批大循环（perf.mt；features.txt 可关）。");
            }
        }
    }
}
