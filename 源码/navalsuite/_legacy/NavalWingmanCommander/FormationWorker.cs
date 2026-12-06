using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace NavalWingmanCommander
{
    /// <summary>
    /// 后台线程：只做纯数学（方位角→世界坐标），不触碰任何 Unity 对象。
    /// 主线程通过 volatile 快照传入玩家位置和朝向，工作线程写回目标点。
    /// </summary>
    public static class FormationWorker
    {
        private struct Task
        {
            /// <summary>待计算僚机。</summary>
            public WingmanData Wingman;
            /// <summary>玩家位置。</summary>
            public Vector3 PlayerPos;
            /// <summary>玩家朝向。</summary>
            public float PlayerYaw;
        }

        private static Thread _worker;
        private static volatile bool _running;

        private static readonly object _inLock = new object();
        private static readonly List<Task> _pending = new List<Task>();

        /// <summary>启动后台编队计算线程。</summary>
        public static void Start()
        {
            if (_worker != null) return;
            _running = true;
            _worker = new Thread(Loop)
            {
                IsBackground = true,
                Name = "WingmanFormationWorker",
                Priority = System.Threading.ThreadPriority.BelowNormal,
            };
            _worker.Start();
            Plugin.Log.LogInfo("[FormationWorker] Background thread started.");
        }

        /// <summary>停止并等待后台线程退出。</summary>
        public static void Stop()
        {
            if (_worker == null) return;
            _running = false;
            _worker.Join(500);
            _worker = null;
            Plugin.Log.LogInfo("[FormationWorker] Background thread stopped.");
        }

        /// <summary>提交一批僚机的编队计算请求。</summary>
        public static void RequestCompute(Vector3 playerPos, float playerYaw,
                                          List<WingmanData> wingmen)
        {
            lock (_inLock)
            {
                _pending.Clear();
                for (int i = 0; i < wingmen.Count; i++)
                {
                    var w = wingmen[i];
                    if (w == null || !w.Enabled) continue;
                    _pending.Add(new Task
                    {
                        Wingman   = w,
                        PlayerPos = playerPos,
                        PlayerYaw = playerYaw,
                    });
                }
            }
        }

        private static void Loop()
        {
            while (_running)
            {
                Task[] batch = null;
                lock (_inLock)
                {
                    if (_pending.Count > 0)
                    {
                        batch = _pending.ToArray();
                        _pending.Clear();
                    }
                }

                if (batch != null)
                {
                    for (int i = 0; i < batch.Length; i++)
                    {
                        ComputeOne(batch[i]);
                    }
                }

                Thread.Sleep(15); // ~60Hz
            }
        }

        private static void ComputeOne(Task t)
        {
            var w = t.Wingman;
            if (w == null) return;

            // 玩家 yaw + 僚机方位角 → 世界方向
            float yawDeg = t.PlayerYaw + w.BearingDeg;
            float rad = yawDeg * Mathf.Deg2Rad;
            float sin = (float)System.Math.Sin(rad);
            float cos = (float)System.Math.Cos(rad);

            // Unity: yaw 0 = +Z 方向，右手系绕 Y
            Vector3 dir = new Vector3(sin, 0f, cos);

            Vector3 point = t.PlayerPos + dir * w.Distance;
            point.y = 0.5f;

            lock (w.Lock) { w.LastCommandedPos = point; }
        }
    }
}