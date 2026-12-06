using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks
{
    /// <summary>按舰船跟踪齐射轮次，限制同时进行的轮次数。</summary>
    public static class SalvoManager
    {
        /// <summary>一轮齐射，记录所属导弹与创建时间。</summary>
        public sealed class Round
        {
            /// <summary>本轮导弹的网络 ID。</summary>
            public readonly HashSet<uint> MissileNetIds = new HashSet<uint>();
            /// <summary>轮次创建时间。</summary>
            public readonly float CreateTime = Time.time;
        }

        /// <summary>单舰的齐射记录。</summary>
        public sealed class ShipRecord
        {
            /// <summary>进行中的轮次。</summary>
            public readonly List<Round> ActiveRounds = new List<Round>();
            /// <summary>累计发射轮数。</summary>
            public int TotalRoundsFired = 0;
        }

        private static readonly Dictionary<Ship_Manager, ShipRecord> Records =
            new Dictionary<Ship_Manager, ShipRecord>();

        private static readonly Dictionary<Ship_Manager, Round> CurrentRound =
            new Dictionary<Ship_Manager, Round>();

        /// <summary>返回舰船的稳定标识串。</summary>
        public static string ShipId(Ship_Manager ship)
        {
            if (ship == null) return "null";
            return $"{ship.name}#{ship.GetHashCode():X}";
        }

        /// <summary>返回发射器所属舰船的标识。</summary>
        public static string LauncherId(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return "null";
            return ShipId(launcher.moduleOwner);
        }

        private static ShipRecord GetOrCreate(Ship_Manager ship)
        {
            if (!Records.TryGetValue(ship, out var r))
            {
                r = new ShipRecord();
                Records[ship] = r;
            }
            return r;
        }

        private static void CleanupStaleRounds(Ship_Manager ship, ShipRecord record)
        {
            if (record == null) return;
            var rounds = record.ActiveRounds;
            for (int i = rounds.Count - 1; i >= 0; i--)
            {
                // 如果存活时间超过 90 秒（导弹早该飞完了或者失去追踪了）
                if (Time.time - rounds[i].CreateTime > 90f)
                {
                    rounds.RemoveAt(i);
                    Plugin.Log.LogInfo($"[Salvo] {ShipId(ship)} stale round removed (timeout)");
                }
            }
        }

        /// <summary>取发射器所属舰进行中的轮次数。</summary>
        public static int GetActiveRoundCount(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return 0;
            return Records.TryGetValue(launcher.moduleOwner, out var r)
                ? r.ActiveRounds.Count : 0;
        }

        /// <summary>按配置的火控雷达部件统计可用轮次上限。</summary>
        public static int GetFireControlCount(Ship_Manager ship)
        {
            if (ship == null || ship.modules == null) return 0;

            var ids = Plugin.FireControlRadarIds.Value
                .Split(',')
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();
            if (ids.Length == 0) return 1;

            int count = 0;
            foreach (var m in ship.modules)
            {
                if (m == null || m.gameObject == null) continue;
                if (m.status != Module.ModuleStatus.Normal) continue;

                string n = m.gameObject.name;
                foreach (var id in ids)
                {
                    if (n.Contains(id))
                    {
                        count++;
                        break;
                    }
                }
            }
            return count;
        }

        /// <summary>判断当前是否允许开始新一轮齐射。</summary>
        public static bool CanLaunch(Weapon_ASMLauncher launcher)
        {
            if (launcher == null || launcher.moduleOwner == null) return false;
            if (!Plugin.EnforceSalvoRateLimit.Value) return true;

            var ship = launcher.moduleOwner;
            var r = GetOrCreate(ship);
            
            // 每次判断时，顺手清理超时卡死的轮次
            CleanupStaleRounds(ship, r);
            
            int maxRounds = GetFireControlCount(ship);
            if (maxRounds <= 0) return false;

            return r.ActiveRounds.Count < maxRounds;
        }

        /// <summary>开始一轮齐射并清掉上一轮的空记录。</summary>
        public static void BeginSalvo(Weapon_ASMLauncher launcher)
        {
            var ship = launcher?.moduleOwner;
            if (ship == null) return;

            var record = GetOrCreate(ship);
            
            // 如果当前有一个空的轮次，说明上一批由于网络延迟/被拒根本没发出来，清理掉
            if (CurrentRound.TryGetValue(ship, out var oldRound))
            {
                if (oldRound.MissileNetIds.Count == 0)
                {
                    record.ActiveRounds.Remove(oldRound);
                }
            }

            record.TotalRoundsFired++;
            var r = new Round();
            record.ActiveRounds.Add(r);
            CurrentRound[ship] = r;

            int maxRounds = GetFireControlCount(ship);
            Plugin.Log.LogInfo(
                $"[Salvo] {ShipId(ship)} round #{record.TotalRoundsFired} started " +
                $"(active={record.ActiveRounds.Count}/{maxRounds} [FC Radars])");
        }

        /// <summary>结束齐射，当前仅作预留钩子。</summary>
        public static void EndSalvo(Weapon_ASMLauncher launcher)
        {
        }

        /// <summary>若最后一轮没有导弹则丢弃并回退计数。</summary>
        public static void RemoveEmptyLastRound(Weapon_ASMLauncher launcher)
        {
            var ship = launcher?.moduleOwner;
            if (ship == null) return;
            if (!Records.TryGetValue(ship, out var r)) return;
            var rounds = r.ActiveRounds;
            if (rounds.Count == 0) return;
            var last = rounds[rounds.Count - 1];
            if (last.MissileNetIds.Count == 0)
            {
                rounds.RemoveAt(rounds.Count - 1);
                r.TotalRoundsFired--;
                if (CurrentRound.TryGetValue(ship, out var cur) && cur == last)
                    CurrentRound.Remove(ship);
                Plugin.Log.LogInfo($"[Salvo] {ShipId(ship)} empty round discarded");
            }
        }

        /// <summary>把发射的导弹记入当前轮次，缺失时建立隐式轮次。</summary>
        public static void RecordLaunch(LauncherTube tube, Weapon_GenericMissile missile)
        {
            if (tube == null || tube.launcher == null) return;
            var ship = tube.launcher.moduleOwner;
            if (ship == null) return;

            uint id = missile != null ? missile.netId : 0;
            if (id == 0) return;

            if (!CurrentRound.TryGetValue(ship, out var r))
            {
                // 如果因为网络顺序错乱导致没有当前轮次，自建一个隐式轮次兜底
                r = new Round();
                GetOrCreate(ship).ActiveRounds.Add(r);
                CurrentRound[ship] = r;
                Plugin.Log.LogInfo($"[Salvo] {ShipId(ship)} implicit round started");
            }
            r.MissileNetIds.Add(id);
        }

        /// <summary>导弹命中或落水后从轮次移除，清空则删除轮次。</summary>
        public static void NotifyResolved(Weapon_GenericMissile missile)
        {
            if (missile == null) return;
            uint id = missile.netId;
            if (id == 0) return;

            foreach (var kv in Records)
            {
                var rounds = kv.Value.ActiveRounds;
                for (int i = rounds.Count - 1; i >= 0; i--)
                {
                    if (rounds[i].MissileNetIds.Remove(id) && rounds[i].MissileNetIds.Count == 0)
                    {
                        rounds.RemoveAt(i);
                        int maxRounds = GetFireControlCount(kv.Key);
                        Plugin.Log.LogInfo(
                            $"[Salvo] {ShipId(kv.Key)} round resolved " +
                            $"(active={rounds.Count}/{maxRounds} [FC Radars])");
                    }
                }
            }
        }
    }
}