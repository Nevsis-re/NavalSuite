using System;
using System.Collections.Concurrent;
using System.Threading;

namespace NavalSuite
{
    /// <summary>
    /// 后台工作服务（v1.0）。
    ///
    /// 目的：把插件自己的「纯 CPU / 纯 IO」工作从 Unity 主线程挪到线程池：
    ///   · 允许在线程里做：字符串处理、数值计算、XML/字节解析、文件读写、加解密、压缩。
    ///   · 绝对禁止在线程里碰：Transform / Rigidbody / Renderer / Material / Texture /
    ///     GameObject / UnityEngine.Object 的成员，以及 Physics、SceneManager、Time 之外的
    ///     Unity 主线程 API。需要 Unity 对象的收尾一律放进 onDone 回调，由主线程 Tick 执行。
    ///
    /// 用法：
    ///   AsyncWork.Run("导出白模", () => BuildBytes(), bytes => File.WriteAllBytes(path, bytes));
    ///   或 AsyncWork.Post("写盘", () => File.WriteAllText(path, text));
    ///
    /// 开关：features.txt 的 perf.mt（与 ParallelWork 共用）。关掉时退化成同步执行，
    /// 行为和引入这个类之前完全一致；异常不会吞掉，统一进 BepInEx 日志。
    /// </summary>
    internal static class AsyncWork
    {
        private static readonly ConcurrentQueue<Action> _done = new ConcurrentQueue<Action>();

        private static int _queued;
        private static int _completed;
        private static int _failed;
        private static int _lastLogged;

        /// <summary>是否启用后台任务队列。</summary>
        internal static bool Enabled
        {
            get { return FeatureGate.On("perf.mt"); }
        }

        /// <summary>已排队的任务数。</summary>
        internal static int Queued { get { return _queued; } }
        /// <summary>已完成的任务数。</summary>
        internal static int Completed { get { return _completed; } }
        /// <summary>失败的任务数。</summary>
        internal static int Failed { get { return _failed; } }

        /// <summary>排队一段后台工作；完成后在主线程调用 onDone（可为 null）。</summary>
        internal static void Run(string tag, Func<object> work, Action<object> onDone)
        {
            if (work == null) return;

            // 关掉多线程时同步跑，保证功能不缺，只是没有线程收益
            if (!Enabled)
            {
                object result;
                try
                {
                    result = work();
                }
                catch (Exception ex)
                {
                    Fail(tag, ex);
                    return;
                }
                if (onDone != null)
                {
                    try { onDone(result); }
                    catch (Exception ex) { Fail(tag + "（回调）", ex); }
                }
                return;
            }

            Interlocked.Increment(ref _queued);
            ThreadPool.QueueUserWorkItem(delegate
            {
                object result = null;
                Exception error = null;
                try
                {
                    result = work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                if (error != null)
                {
                    Fail(tag, error);
                    return;
                }

                Interlocked.Increment(ref _completed);
                Note(tag);

                if (onDone == null) return;
                object r = result;
                _done.Enqueue(delegate
                {
                    try { onDone(r); }
                    catch (Exception ex) { Fail(tag + "（回调）", ex); }
                });
            });
        }

        /// <summary>只有后台工作、不需要回调的捷径（例如纯写盘）。</summary>
        internal static void Post(string tag, Action work)
        {
            if (work == null) return;
            Run(tag, delegate
            {
                work();
                return null;
            }, null);
        }

        /// <summary>主线程每帧调用：把已完成工作的回调搬回主线程执行（每帧最多 8 个，避免一次性长卡顿）。</summary>
        internal static void Tick()
        {
            if (_done.IsEmpty) return;
            for (int i = 0; i < 8; i++)
            {
                Action action;
                if (!_done.TryDequeue(out action)) break;
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Fail("主线程完成回调", ex);
                }
            }
        }

        /// <summary>退出/切场景时把剩余回调全部跑完，避免回调引用了已销毁的 Unity 对象。</summary>
        internal static void Drain()
        {
            Action action;
            while (_done.TryDequeue(out action))
            {
                try { action(); }
                catch (Exception ex) { Fail("收尾回调", ex); }
            }
        }

        /// <summary>返回后台队列状态文本。</summary>
        internal static string Describe()
        {
            if (_queued == 0) return "未使用";
            return "后台队列 已排队 " + _queued + " / 完成 " + _completed + " / 失败 " + _failed;
        }

        private static void Fail(string tag, Exception ex)
        {
            Interlocked.Increment(ref _failed);
            if (Suite.Log != null)
            {
                Suite.Log.LogWarning("[后台] " + (tag == null ? "匿名任务" : tag) + " 失败: " +
                                     (ex == null ? "未知" : ex.GetType().Name + ": " + ex.Message));
            }
        }

        private static void Note(string tag)
        {
            int n = _completed;
            if (n < _lastLogged + 100) return;
            _lastLogged = n;
            if (Suite.Log != null)
            {
                Suite.Log.LogInfo("[后台] 已完成 " + n + " 项后台工作（perf.mt；最近一项: " +
                                  (tag == null ? "匿名" : tag) + "）。");
            }
        }
    }
}
