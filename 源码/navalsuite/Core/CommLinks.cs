using System;
using System.Collections.Generic;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 通信通道（m24256）。
    ///
    /// 规则（用户定的）：
    ///   · 通道总数由「僚机零件」决定——玩家舰上每个命中 ai.txt 的 wingmanPartIds /
    ///     group.*.partIds 的零件，提供 1 条通道；
    ///   · 每个被接管的僚机舰 / 僚机中队占 1 条；
    ///   · 玩家手动接管某个中队时，这条占用从「僚机」挪到「主控」，总数不变。
    ///     谁是手动接管由 Wingman 模块每帧 <see cref="SetManual"/> 上报（Tactics 引用 Core，
    ///     所以放在 Core 里给两边共用）。
    ///
    /// 只读游戏对象、不写任何东西；每 0.5 秒统计一次。
    /// </summary>
    internal static class CommLinks
    {
        private const string LogTag = "[通信] ";

        /// <summary>通道总数（玩家舰上的僚机零件数）。</summary>
        internal static int Capacity { get; private set; }

        /// <summary>被僚机占用的通道数。</summary>
        internal static int UsedByWingmen { get; private set; }

        /// <summary>被玩家手动接管占用的通道数（由 Wingman 模块上报）。</summary>
        internal static int UsedByMain { get; private set; }

        /// <summary>已占用的数据链通道总数。</summary>
        internal static int Used { get { return UsedByWingmen + UsedByMain; } }

        /// <summary>剩余可用的数据链通道数。</summary>
        internal static int Free { get { int f = Capacity - Used; return f < 0 ? 0 : f; } }

        /// <summary>超出通道数的部分（面板会提示“通道不足”）。</summary>
        internal static int Over { get { int o = Used - Capacity; return o > 0 ? o : 0; } }

        private static float _next;
        private static int _lastLogSig = -1;
        private static int _manualReported;
        private static string[] _cachedIds;
        private static CfgTable _cachedAi;

        /// <summary>Wingman 模块上报「被玩家手动接管的中队数」。</summary>
        internal static void SetManual(int count)
        {
            _manualReported = count < 0 ? 0 : count;
        }

        /// <summary>定时统计数据链容量与占用情况。</summary>
        internal static void Tick()
        {
            try
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 0.5f;

                Ship_Manager player = FindPlayer();
                Capacity = CountWingmanParts(player);

                int wingmen = 0;
                List<Ship_Manager> ships = RunTime_Manager.instance != null ? RunTime_Manager.instance.ships : null;
                if (ships != null)
                {
                    for (int i = 0; i < ships.Count; i++)
                    {
                        Ship_Manager s = ships[i];
                        if (s == null || !s.isAlive) continue;
                        if (s.IsPlayer) continue;
                        if (player != null && s.team != player.team) continue;
                        if (HasWingmanPart(s)) wingmen++;
                    }
                }

                // m24256 修正：占用 = 被接管的僚机舰 + 编到玩家名下的中队，各占 1 条；
                // 手动接管只是把这 1 条从「僚机」挪到「主控」，不能两边都加（旧版主控额外 +1 会双计）。
                int units = wingmen;
                try
                {
                    if (player != null && player.squadronList != null) units += player.squadronList.Count;
                }
                catch (Exception) { }

                UsedByMain = _manualReported > units ? units : _manualReported;
                UsedByWingmen = units - UsedByMain;

                int sig = Capacity * 1000 + UsedByWingmen * 10 + UsedByMain;
                if (sig != _lastLogSig && Suite.Log != null)
                {
                    _lastLogSig = sig;
                    Suite.Log.LogInfo(LogTag + "通信通道 " + Used + "/" + Capacity +
                                      "（僚机 " + UsedByWingmen + "，主控 " + UsedByMain + "）" +
                                      (Over > 0 ? " 通道不足，超出 " + Over + " 条" : ""));
                }
            }
            catch (Exception) { }
        }

        private static Ship_Manager FindPlayer()
        {
            try
            {
                if (RunTime_Manager.instance == null) return null;
                List<Ship_Manager> ships = RunTime_Manager.instance.ships;
                if (ships == null) return null;
                for (int i = 0; i < ships.Count; i++)
                {
                    Ship_Manager s = ships[i];
                    if (s != null && s.IsPlayer && s.isAlive) return s;
                }
            }
            catch { }
            return null;
        }

        // m00189 审计：玩家舰零件可能上万，每 0.5s 全场扫一遍会造出几十万个临时字符串
        // （PartIndex.Matches 内部要 Substring/Trim）。按船缓存 2 秒，战斗中掉零件最多晚 2s 反映。
        private static readonly Dictionary<Ship_Manager, int> _capCache = new Dictionary<Ship_Manager, int>();
        private static readonly Dictionary<Ship_Manager, float> _capAt = new Dictionary<Ship_Manager, float>();

        /// <summary>数某艘船上命中“僚机零件”的零件个数。</summary>
        private static int CountWingmanParts(Ship_Manager ship)
        {
            if (ship == null) return 0;
            float now = Time.unscaledTime;
            float at;
            int cached;
            if (_capAt.TryGetValue(ship, out at) && _capCache.TryGetValue(ship, out cached) && now - at < 2f)
                return cached;

            string[] ids = WingmanIds();
            int count = 0;
            if (ids.Length == 0)
            {
                _capCache[ship] = 0;
                _capAt[ship] = now;
                return 0;
            }
            try
            {
                List<PartAttribute> parts = ship.attributeList;
                if (parts != null && parts.Count > 0)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        PartAttribute pa = parts[i];
                        if (pa == null) continue;
                        for (int k = 0; k < ids.Length; k++)
                        {
                            if (string.IsNullOrEmpty(ids[k])) continue;
                            if (PartIndex.Matches(pa, ids[k])) { count++; break; }
                        }
                    }
                }
                else
                {
                    Module[] modules = ship.modules;
                    if (modules != null)
                    {
                        for (int i = 0; i < modules.Length; i++)
                        {
                            Module m = modules[i];
                            if (m == null) continue;
                            for (int k = 0; k < ids.Length; k++)
                            {
                                if (string.IsNullOrEmpty(ids[k])) continue;
                                if (PartIndex.Matches(m, ids[k])) { count++; break; }
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
            _capCache[ship] = count;
            _capAt[ship] = now;
            return count;
        }

        private static bool HasWingmanPart(Ship_Manager ship)
        {
            if (ship == null) return false;
            string[] ids = WingmanIds();
            if (ids.Length == 0) return false;
            try
            {
                List<PartAttribute> parts = ship.attributeList;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        PartAttribute pa = parts[i];
                        if (pa == null) continue;
                        for (int k = 0; k < ids.Length; k++)
                        {
                            if (string.IsNullOrEmpty(ids[k])) continue;
                            if (PartIndex.Matches(pa, ids[k])) return true;
                        }
                    }
                }
                Module[] modules = ship.modules;
                if (modules != null)
                {
                    for (int i = 0; i < modules.Length; i++)
                    {
                        Module m = modules[i];
                        if (m == null) continue;
                        for (int k = 0; k < ids.Length; k++)
                        {
                            if (string.IsNullOrEmpty(ids[k])) continue;
                            if (PartIndex.Matches(m, ids[k])) return true;
                        }
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>从 ai.txt 读僚机识别零件（global.wingmanPartIds + group.*.partIds 的并集）。</summary>
        private static string[] WingmanIds()
        {
            CfgTable ai = Tables.Get(Tables.Ai);
            if (ai == _cachedAi && _cachedIds != null) return _cachedIds;

            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string raw = ai.GetString("global", "wingmanPartIds", "");
                AddIds(set, raw);
                // group.* 的 partIds：扫表里所有以 .partIds 结尾的键
                List<CfgEntry> list = ai.Entries;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        CfgEntry e = list[i];
                        if (e == null || e.Id == null) continue;
                        if (!e.Id.StartsWith("group.", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!string.Equals(e.Prop, "partIds", StringComparison.OrdinalIgnoreCase)) continue;
                        AddIds(set, e.Value);
                    }
                }
            }
            catch (Exception) { }

            _cachedAi = ai;
            _cachedIds = new string[set.Count];
            set.CopyTo(_cachedIds);
            return _cachedIds;
        }

        private static void AddIds(HashSet<string> set, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(new char[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                if (s.Length > 0) set.Add(s);
            }
        }
    }
}
