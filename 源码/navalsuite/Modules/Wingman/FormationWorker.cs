using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>
    /// 编队点计算器（原 FormationWorker）。把“玩家位置 + 僚机方位/距离 → 目标点”这段纯数学
    /// 放到后台线程，避免几十个僚机每帧算 sin/cos；也可以在主线直接算（结果完全一致）。
    /// </summary>
    internal static class FormationWorker
    {
        private struct Job
        {
            /// <summary>待计算的僚机。</summary>
            public WingmanData Wingman;
            /// <summary>玩家位置。</summary>
            public Vector3 PlayerPos;
            /// <summary>玩家朝向。</summary>
            public float PlayerYaw;
        }

        private static Thread _worker;
        private static volatile bool _running;
        private static readonly object InLock = new object();
        private static readonly List<Job> Pending = new List<Job>(64);

        /// <summary>后台线程是否在运行。</summary>
        public static bool IsRunning { get { return _worker != null; } }

        /// <summary>按配置启动或停止后台线程。</summary>
        public static void ApplyThreadSetting()
        {
            if (WingmanModule.UseBackgroundThreading) Start();
            else Stop();
        }

        /// <summary>启动编队计算线程。</summary>
        public static void Start()
        {
            if (_worker != null) return;

            _running = true;
            _worker = new Thread(Loop);
            _worker.IsBackground = true;
            _worker.Name = "WingmanFormationWorker";
            _worker.Priority = System.Threading.ThreadPriority.BelowNormal;
            _worker.Start();

            if (Suite.Log != null) Suite.Log.LogInfo("[NavalSuite] 僚机编队计算线程已启动");
        }

        /// <summary>停止编队计算线程。</summary>
        public static void Stop()
        {
            Thread t = _worker;
            if (t == null) return;

            _running = false;
            try
            {
                if (!t.Join(500))
                {
                    if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 僚机编队线程未在 500ms 内退出（已放弃，下次重开）");
                }
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 停止僚机编队线程异常: " + ex.Message);
            }
            _worker = null;
            lock (InLock) Pending.Clear();
        }

        /// <summary>主线程调用：只投递“这一帧”要算的僚机，线程下一轮取走。</summary>
        public static void RequestCompute(Vector3 playerPos, float playerYaw, List<WingmanData> wingmen)
        {
            if (wingmen == null) return;
            lock (InLock)
            {
                Pending.Clear();
                for (int i = 0; i < wingmen.Count; i++)
                {
                    WingmanData w = wingmen[i];
                    if (w == null) continue;
                    Job job = new Job();
                    job.Wingman = w;
                    job.PlayerPos = playerPos;
                    job.PlayerYaw = playerYaw;
                    Pending.Add(job);
                }
            }
        }

        /// <summary>主线程直算（ai.txt 里 useBackgroundThreading=0 时走这里）。</summary>
        public static void ComputeNow(Vector3 playerPos, float playerYaw, List<WingmanData> wingmen)
        {
            if (wingmen == null) return;
            for (int i = 0; i < wingmen.Count; i++) Compute(playerPos, playerYaw, wingmen[i]);
        }

        private static void Loop()
        {
            while (_running)
            {
                Job[] batch = null;
                lock (InLock)
                {
                    if (Pending.Count > 0)
                    {
                        batch = Pending.ToArray();
                        Pending.Clear();
                    }
                }

                if (batch != null)
                {
                    for (int i = 0; i < batch.Length; i++)
                        Compute(batch[i].PlayerPos, batch[i].PlayerYaw, batch[i].Wingman);
                }

                Thread.Sleep(Mathf.Clamp(WingmanModule.BackgroundThreadSleepMs, 1, 1000));
            }
        }

        private static void Compute(Vector3 playerPos, float playerYaw, WingmanData w)
        {
            // 只碰纯数据：不在这里访问 Unity 对象（线程安全）
            if (w == null) return;

            float yawDeg = playerYaw + w.BearingDeg;
            float rad = yawDeg * Mathf.Deg2Rad;
            Vector3 dir = new Vector3((float)Math.Sin(rad), 0f, (float)Math.Cos(rad));
            Vector3 point = playerPos + dir * w.Distance;
            point.y = WingmanModule.FormationHeight;

            lock (w.Lock) w.LastCommandedPos = point;
        }
    }
}
