using System.Collections.Generic;
using Mirror;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Missiles
{
    /// <summary>
    /// 齐射轮次账本：按舰船记录“正在飞行的齐射轮次”，每轮持有该轮导弹的 netId。
    /// 轮次什么时候算结束？不依赖 Mirror 的 RPC 方法名（那些是织入生成的，改版就没了），
    /// 而是看 spawn 表里那颗导弹还在不在 —— 更稳，且不用 patch 私有方法。
    /// </summary>
    public static class SalvoTracker
    {
        /// <summary>一轮齐射，记录在飞导弹的网络 ID。</summary>
        internal sealed class Round
        {
            /// <summary>本轮在飞导弹的网络 ID 集合。</summary>
            public readonly HashSet<uint> NetIds = new HashSet<uint>();
            /// <summary>本轮开始时间。</summary>
            public float Born;
        }

        private static readonly Dictionary<Ship_Manager, List<Round>> Rounds = new Dictionary<Ship_Manager, List<Round>>();
        private static readonly Dictionary<Ship_Manager, Round> Current = new Dictionary<Ship_Manager, Round>();

        // 由 MissilesModule 从 missiles.txt 灌入
        /// <summary>火控雷达的零件 ID 列表。</summary>
        public static string[] FireControlIds = new string[0];
        /// <summary>是否必须有火控雷达才能发射。</summary>
        public static bool RequireFireControl = true;
        /// <summary>单轮齐射的超时时间（秒）。</summary>
        public static float RoundTimeout = 90f;

        // ---------------- 对外 ----------------

        /// <summary>计算舰船可同时进行的齐射轮数。</summary>
        public static int MaxRounds(Ship_Manager ship)
        {
            if (FireControlIds == null || FireControlIds.Length == 0) return int.MaxValue;
            // 轮数 = 火控雷达「零件个数」（不是型号数）：同型雷达装 4 个就能同时打 4 轮
            int n = PartIndex.CountAliveAll(ship, FireControlIds);
            if (n > 0) return n;
            return RequireFireControl ? 0 : 1;
        }

        /// <summary>计算舰船当前进行中的齐射轮数。</summary>
        public static int ActiveCount(Ship_Manager ship)
        {
            if (ship == null) return 0;
            List<Round> list;
            if (!Rounds.TryGetValue(ship, out list)) return 0;
            Cleanup(ship, list);
            return list.Count;
        }

        /// <summary>判断发射器当前是否允许开火。</summary>
        public static bool CanLaunch(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return false;
            var ship = launcher.moduleOwner;
            int max = MaxRounds(ship);
            if (max == int.MaxValue) return true;
            return ActiveCount(ship) < max;
        }

        /// <summary>开始新一轮齐射。</summary>
        public static void BeginSalvo(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return;
            var ship = launcher.moduleOwner;
            var list = GetList(ship);

            Round old;
            if (Current.TryGetValue(ship, out old) && old.NetIds.Count == 0) list.Remove(old);

            var r = new Round { Born = Time.time };
            list.Add(r);
            Current[ship] = r;
        }

        /// <summary>一轮齐射一发都没发出去时，把这轮丢掉，别占着名额。</summary>
        public static void DiscardEmptyRound(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return;
            var ship = launcher.moduleOwner;
            List<Round> list;
            if (!Rounds.TryGetValue(ship, out list) || list.Count == 0) return;

            Round last = list[list.Count - 1];
            if (last.NetIds.Count != 0) return;

            list.RemoveAt(list.Count - 1);
            Round cur;
            if (Current.TryGetValue(ship, out cur) && cur == last) Current.Remove(ship);
        }

        /// <summary>记录已发射导弹到当前轮次。</summary>
        public static void RecordLaunch(LauncherTube tube, Weapon_GenericMissile missile)
        {
            if (tube == null || tube.launcher == null) return;
            var ship = tube.launcher.moduleOwner;
            if (ship == null) return;
            if (missile == null || missile.netId == 0) return;

            Round r;
            if (!Current.TryGetValue(ship, out r))
            {
                // 网络乱序/外部调用导致没有当前轮次 → 自建一个兜底轮次
                r = new Round { Born = Time.time };
                GetList(ship).Add(r);
                Current[ship] = r;
            }
            r.NetIds.Add(missile.netId);
        }

        /// <summary>导弹结束时从轮次中移除。</summary>
        public static void NotifyResolved(Weapon_GenericMissile missile)
        {
            if (missile == null || missile.netId == 0) return;
            uint id = missile.netId;

            foreach (var kv in Rounds)
            {
                var list = kv.Value;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].NetIds.Remove(id) && list[i].NetIds.Count == 0) list.RemoveAt(i);
                }
            }
        }

        /// <summary>清空全部齐射记录。</summary>
        public static void Reload()
        {
            Rounds.Clear();
            Current.Clear();
        }

        // ---------------- 内部 ----------------

        private static List<Round> GetList(Ship_Manager ship)
        {
            List<Round> list;
            if (!Rounds.TryGetValue(ship, out list))
            {
                list = new List<Round>();
                Rounds[ship] = list;
            }
            return list;
        }

        private static void Cleanup(Ship_Manager ship, List<Round> list)
        {
            float now = Time.time;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var r = list[i];
                if (now - r.Born > RoundTimeout) { list.RemoveAt(i); continue; }
                if (now - r.Born < 2f) continue;      // 刚发射：spawn 表可能还没登记，先别判死

                if (r.NetIds.Count == 0) { list.RemoveAt(i); continue; }

                var dead = new List<uint>();
                foreach (var id in r.NetIds) if (!IsSpawned(id)) dead.Add(id);
                for (int k = 0; k < dead.Count; k++) r.NetIds.Remove(dead[k]);

                if (r.NetIds.Count == 0) list.RemoveAt(i);
            }
        }

        /// <summary>判断网络 ID 是否已生成实体。</summary>
        internal static bool IsSpawned(uint netId)
        {
            try
            {
                NetworkIdentity id;
                if (NetworkClient.spawned != null && NetworkClient.spawned.TryGetValue(netId, out id) && id != null) return true;
                if (NetworkServer.spawned != null && NetworkServer.spawned.TryGetValue(netId, out id) && id != null) return true;
            }
            catch { }
            return false;
        }

        /// <summary>按网络 ID 取已生成的物体。</summary>
        internal static GameObject SpawnedObject(uint netId)
        {
            try
            {
                NetworkIdentity id;
                if (NetworkClient.spawned != null && NetworkClient.spawned.TryGetValue(netId, out id) && id != null) return id.gameObject;
                if (NetworkServer.spawned != null && NetworkServer.spawned.TryGetValue(netId, out id) && id != null) return id.gameObject;
            }
            catch { }
            return null;
        }
    }
}
