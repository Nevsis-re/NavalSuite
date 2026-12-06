using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Radar
{
    /// <summary>
    /// 可见性系统（原生驱动版）：
    ///   本模块只负责"算出谁看得见谁"，然后把结果写进舰船的原生字段
    ///   Ship_Manager.playerVisualContact（剪影）/ playerRadarContact（UI），
    ///   之后船体模型、头顶信息板、零件血条、雷达小点、扩展地图的攻击指示器
    ///   全部由游戏原生代码自己读取这两个字段 —— 这里不再 Harmony 拦截任何 UI。
    ///
    /// 两套独立判定：
    ///   · 目视（visual）：只和"看不看得见船体模型"有关。半径 = radars.txt 的
    ///     global.visualRangeMeters（默认 30km），观察点是本队任意一艘舰船（舰载机不提供目视）。
    ///   · 雷达（radar）：和"UI 显不显示"有关，沿用原来的传感器表
    ///     （本队所有舰船的雷达范围 + 派出飞机的视野，两者取大，队友共享）。
    ///
    /// 规则：友军恒可见；敌军分别按上面两套算。
    /// 开关在 radars.txt：global.visionEnabled / visionAffectsUI / visionAffectsAI / visualRangeMeters。
    /// </summary>
    internal static class Vision
    {
        /// <summary>是否启用视野限制。</summary>
        internal static bool Enabled = true;
        /// <summary>是否影响 UI 显示。</summary>
        internal static bool AffectsUI = true;
        /// <summary>是否影响 AI 选目标。</summary>
        internal static bool AffectsAI = true;
        /// <summary>是否影响锁定。</summary>
        internal static bool AffectsLock = true;

        private struct Sensor
        {
            /// <summary>传感器位置。</summary>
            public Vector3 Pos;
            /// <summary>对空探测距离（米）。</summary>
            public float Air;      // 米
            /// <summary>对海探测距离（米）。</summary>
            public float Surface;  // 米
        }

        private static readonly Dictionary<int, List<Sensor>> _byTeam = new Dictionary<int, List<Sensor>>();
        // 每个阵营的"目视观察点"（只取舰船，不含飞机）
        private static readonly Dictionary<int, List<Vector3>> _eyes = new Dictionary<int, List<Vector3>>();

        private static float _builtAt = -999f;
        private static float _lastTick = -10f;
        private static float _lastBeat = -10f;

        /// <summary>清空视野缓存并恢复原版接触状态。</summary>
        internal static void Invalidate()
        {
            _builtAt = -999f;
            _lastTick = -10f;
            _byTeam.Clear();
            _eyes.Clear();
            DatalinkBridge.Clear();
            NativeContacts.Reset();
            RestoreAllContacts();
        }

        /// <summary>重建传感器表 / 目视观察点表（每 0.25 秒最多一次；F5 时强制）。</summary>
        private static void Rebuild(bool force)
        {
            float now = Time.unscaledTime;
            if (!force && now - _builtAt < 0.25f) return;
            _builtAt = now;
            _byTeam.Clear();
            _eyes.Clear();

            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || rt.ships == null) return;

            List<Ship_Manager> ships = rt.ships;
            for (int i = 0; i < ships.Count; i++)
            {
                Ship_Manager ship = ships[i];
                if (ship == null || !ship.isAlive) continue;

                float air, surface;
                RadarModule.GetRanges(ship, out air, out surface);
                if (air <= 0f) air = RadarModule.BareVision;
                if (surface <= 0f) surface = RadarModule.BareVision;

                AddSensor(ship.team, ship.transform.position, air, surface);
                AddEye(ship.team, ship.transform.position);

                // 派出去的飞机本身也是传感器（侦察机飞到远处就能给全队提供视野）
                List<Squadron> squads = ship.squadronList;
                if (squads == null) continue;
                for (int j = 0; j < squads.Count; j++)
                {
                    Squadron sq = squads[j];
                    if (sq == null) continue;
                    float vision = RadarModule.SquadronVision(sq);
                    if (vision <= 0f) continue;
                    AddSensor(ship.team, sq.transform.position, vision, vision);
                }
            }
        }

        private static void AddSensor(int team, Vector3 pos, float air, float surface)
        {
            List<Sensor> list;
            if (!_byTeam.TryGetValue(team, out list))
            {
                list = new List<Sensor>(8);
                _byTeam[team] = list;
            }
            list.Add(new Sensor { Pos = pos, Air = air, Surface = surface });
        }

        private static void AddEye(int team, Vector3 pos)
        {
            List<Vector3> list;
            if (!_eyes.TryGetValue(team, out list))
            {
                list = new List<Vector3>(8);
                _eyes[team] = list;
            }
            list.Add(pos);
        }

        /// <summary>
        /// 每 0.25 秒跑一次：重建两张表，然后把"剪影可见 / 雷达可见"写进每艘船的原生字段。
        /// UI 和渲染都由游戏自己读字段，所以这里只做一次写入，不再逐帧压制。
        /// </summary>
        internal static void Tick()
        {
            if (Time.unscaledTime - _lastTick < 0.25f) return;
            _lastTick = Time.unscaledTime;

            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null) return;

            // 关掉视野系统时，把上一帧写进去的隐藏状态全部还原成"可见"
            if (!Enabled)
            {
                DatalinkBridge.Clear();
                NativeContacts.Reset();
                RestoreAllContacts();
                return;
            }

            Rebuild(true);
            DatalinkBridge.Tick(rt);
            ApplyPlayerContacts(rt);
            NativeContacts.Publish(rt);

            // 心跳：每 10 秒一行，用来确认这套逻辑真的在跑、以及当前视野多宽。
            if (Time.unscaledTime - _lastBeat >= 10f)
            {
                _lastBeat = Time.unscaledTime;
                try
                {
                    if (Suite.Log != null)
                    {
                        int team = rt.GetPlayerTeam();
                        int groups = 0;
                        foreach (KeyValuePair<int, List<Sensor>> pair in _byTeam)
                        {
                            if (pair.Value != null && pair.Value.Count > 0) groups++;
                        }
                        Suite.Log.LogInfo("[Vision] 心跳（原生字段）：启用=" + Enabled + " 阵营传感器 " + groups + " 组，本队视野 对空 " +
                            BestRangeText(team, true) + " / 对海 " + BestRangeText(team, false) +
                            "，目视 " + (RadarModule.VisualRange / 1000f).ToString("0.#") + "km" +
                            "，剪影隐藏 " + CountHiddenSilhouettes(team) + " 艘");
                    }
                }
                catch (System.Exception)
                {
                    // 日志失败不影响视野
                }
            }
        }

        /// <summary>把视觉/雷达判定写进玩家阵营看到的每一条船的原生字段。</summary>
        private static void ApplyPlayerContacts(RunTime_Manager rt)
        {
            if (rt == null || rt.ships == null) return;
            int playerTeam = rt.GetPlayerTeam();
            List<Ship_Manager> ships = rt.ships;
            for (int i = 0; i < ships.Count; i++)
            {
                Ship_Manager ship = ships[i];
                if (ship == null) continue;

                bool friendly = ship.team == playerTeam;
                bool spotted = IsSpotted(playerTeam, ship) || DatalinkBridge.IsSharedShip(playerTeam, ship);
                // m24256：米波段（2）只给"船体长宽高"，原版的名称/血量/敌我 UI 从 S 波段（1）起才显示；
                // X 波段（0）才允许锁定与剪影（锁定门控在 NativeGatePatch）。
                if (spotted && BandOf(ship) == 2) spotted = false;
                bool radar = friendly || !AffectsUI || spotted;
                bool visual = friendly || IsVisuallySeen(playerTeam, ship);
                try
                {
                    GameCompat.SetPlayerContacts(ship, visual, radar);
                }
                catch (System.Exception)
                {
                    // 单船失败不影响其它船
                }
            }
        }

        /// <summary>把全场舰船恢复成"剪影可见 + 雷达可见"（关掉视野 / 卸载时调用）。</summary>
        private static void RestoreAllContacts()
        {
            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || rt.ships == null) return;
            List<Ship_Manager> ships = rt.ships;
            for (int i = 0; i < ships.Count; i++)
            {
                Ship_Manager ship = ships[i];
                if (ship == null) continue;
                try
                {
                    GameCompat.RestoreContacts(ship);
                }
                catch (System.Exception)
                {
                    // 忽略单船异常
                }
            }
        }

        private static int CountHiddenSilhouettes(int playerTeam)
        {
            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || rt.ships == null) return 0;
            int n = 0;
            for (int i = 0; i < rt.ships.Count; i++)
            {
                Ship_Manager ship = rt.ships[i];
                if (ship != null && ship.team != playerTeam && !GameCompat.VisualContact(ship)) n++;
            }
            return n;
        }

        /// <summary>team 这一方的雷达是否发现了这艘船（决定 UI 显不显示）。</summary>
        internal static bool IsSpotted(int team, Ship_Manager target)
        {
            if (!Enabled || target == null) return true;
            Rebuild(false);

            List<Sensor> sensors;
            if (!_byTeam.TryGetValue(team, out sensors) || sensors.Count == 0) return false;

            Vector3 tp = target.transform.position;
            for (int i = 0; i < sensors.Count; i++)
            {
                Sensor s = sensors[i];
                float limit = s.Surface;
                if (limit <= 0f) continue;                       // 0 = 这类目标看不见，跳过这台传感器
                float d = Vector3.Distance(s.Pos, tp) * Game.DISTANCE_RATIO;
                if (d <= limit) return true;
            }
            return false;
        }

        /// <summary>
        /// team 这一方是否"目视"看见了这艘船 —— 只决定船体剪影画不画。
        /// 半径来自 global.visualRangeMeters；0 = 不限制（只要雷达看到就画模型）。
        /// </summary>
        internal static bool IsVisuallySeen(int team, Ship_Manager target)
        {
            if (!Enabled || target == null) return true;
            if (RadarModule.VisualRange <= 0f) return true;      // 0 = 不限制
            Rebuild(false);

            List<Vector3> eyes;
            if (!_eyes.TryGetValue(team, out eyes) || eyes.Count == 0) return false;

            float limit = RadarModule.VisualRange;
            Vector3 tp = target.transform.position;
            for (int i = 0; i < eyes.Count; i++)
            {
                float d = Vector3.Distance(eyes[i], tp) * Game.DISTANCE_RATIO;
                if (d <= limit) return true;
            }
            return false;
        }

        /// <summary>
        /// m24256：按玩家舰的三波段距离给目标分级（信息链与锁定门控共用）。
        /// 返回 0 = X 波段/可见光（最近、可锁定、有剪影、显示航速），
        /// 1 = S 波段（舰船 UI，不可锁定、无剪影），2 = 米波（只有船体长宽高），
        /// -1 = 三波段都没探测到。距离来自 radars.txt 的 rangeMeter/rangeS/rangeX，
        /// 没配过时用对海探测距离按 1.6 / 1.0 / 0.55 估。
        /// </summary>
        internal static int BandOf(Ship_Manager target)
        {
            if (target == null) return -1;
            Ship_Manager player = PlayerShip();
            float meter, sBand, xBand;
            if (!RadarModule.PlayerBandRanges(out meter, out sBand, out xBand) || sBand <= 0f)
            {
                float surf = BestSurfaceRange();
                if (surf <= 0f) return -1;
                meter = surf * 1.6f;
                sBand = surf;
                xBand = surf * 0.55f;
            }
            Vector3 from = player != null ? player.transform.position : target.transform.position;
            float d = Vector3.Distance(from, target.transform.position) * Game.DISTANCE_RATIO;
            if (d <= xBand) return 0;
            if (d <= sBand) return 1;
            if (d <= meter) return 2;
            return -1;
        }

        /// <summary>玩家操作的那条船（缓存 2 秒，IsPlayer 在船列表里扫一遍）。</summary>
        private static Ship_Manager _playerCache;
        private static float _playerAt = -99f;

        /// <summary>取玩家舰船，结果缓存两秒。</summary>
        internal static Ship_Manager PlayerShip()
        {
            if (_playerCache != null && Time.unscaledTime - _playerAt < 2f) return _playerCache;
            _playerAt = Time.unscaledTime;
            _playerCache = null;
            try
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                if (rt != null && rt.ships != null)
                {
                    for (int i = 0; i < rt.ships.Count; i++)
                    {
                        Ship_Manager s = rt.ships[i];
                        if (s != null && s.IsPlayer) { _playerCache = s; break; }
                    }
                }
            }
            catch (System.Exception) { }
            return _playerCache;
        }

        /// <summary>本队对海最远探测距离（米）。</summary>
        internal static float BestSurfaceRange()
        {
            try
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                if (rt == null) return 0f;
                Rebuild(false);
                List<Sensor> sensors;
                if (!_byTeam.TryGetValue(rt.GetPlayerTeam(), out sensors)) return 0f;
                float best = 0f;
                for (int i = 0; i < sensors.Count; i++)
                {
                    if (sensors[i].Surface > best) best = sensors[i].Surface;
                }
                return best;
            }
            catch (System.Exception) { return 0f; }
        }

        /// <summary>m24256：只有 X 波段/可见光能锁定（radar.txt 的 global.bandLockNeedsX，默认开）。</summary>
        internal static bool BandLockNeedsX = true;

        private static float _nextBandLockLog = -99f;

        /// <summary>因为目标不在 X 波段而拒绝锁定时，最多每 10 秒提示一次。</summary>
        internal static void NoteBandLockBlocked(Ship_Manager target)
        {
            try
            {
                if (Suite.Log == null || Time.unscaledTime < _nextBandLockLog) return;
                _nextBandLockLog = Time.unscaledTime + 10f;
                int band = BandOf(target);
                string name = "目标";
                try { name = target != null ? target.networkShipName : "目标"; } catch (System.Exception) { }
                Suite.Log.LogInfo("[雷达] 锁定被拒：" + name + " 只在" +
                                  (band == 2 ? "米波" : band == 1 ? "S 波段" : "未知波段") +
                                  "范围内，需要 X 波段/可见光（近距离）才能锁定。");
            }
            catch (System.Exception) { }
        }

        /// <summary>team 这一方是否发现了 worldPos 处的目标（air = 空中目标）。</summary>
        internal static bool IsPosSpotted(int team, Vector3 worldPos, bool air)
        {
            if (!Enabled) return true;
            Rebuild(false);

            List<Sensor> sensors;
            if (!_byTeam.TryGetValue(team, out sensors) || sensors.Count == 0) return false;

            for (int i = 0; i < sensors.Count; i++)
            {
                Sensor s = sensors[i];
                float limit = air ? s.Air : s.Surface;
                if (limit <= 0f) continue;   // 0 = 这类目标看不见，跳过这台传感器
                float d = Vector3.Distance(s.Pos, worldPos) * Game.DISTANCE_RATIO;
                if (d <= limit) return true;
            }
            return false;
        }

        /// <summary>
        /// 旧版这里挂了 Camera.onPreCull 逐帧重申"该隐的继续隐"。
        /// 现在剪影由 ShipAdvancedLOD.ForceHide 管，原生 LOD 自己会维持隐藏状态，不再需要相机钩子。
        /// 保留空实现是为了兼容 Suite.Awake 里的调用。
        /// </summary>
        internal static void Install()
        {
        }

        /// <summary>旧版逐帧重申入口，现在由原生 LOD 负责，留空以兼容旧调用点。</summary>
        internal static void Reassert()
        {
        }

        /// <summary>本队这一类的最大传感器半径（km 文本），只用于诊断日志。</summary>
        internal static string BestRangeText(int team, bool air)
        {
            List<Sensor> sensors;
            if (!_byTeam.TryGetValue(team, out sensors) || sensors == null || sensors.Count == 0) return "无传感器";

            float best = 0f;
            for (int i = 0; i < sensors.Count; i++)
            {
                float v = air ? sensors[i].Air : sensors[i].Surface;
                if (v > best) best = v;
            }
            if (best <= 0f) return "0km";
            return (best / 1000f).ToString("0.0") + "km";
        }

        /// <summary>全场被隐藏剪影的船数（诊断用）。</summary>
        internal static int HiddenShips
        {
            get
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                return rt != null ? CountHiddenSilhouettes(rt.GetPlayerTeam()) : 0;
            }
        }

        // ---------------- 补丁（AI 侧已改为原生门控：Enemy_Manager / SquadronCommandAI 里读 NavalRadarContacts） ----------------

        /// <summary>
        /// F11：把“谁看得到谁”的整体状态打进日志，用来排查雷达/视野为什么不符合预期。
        /// </summary>
        internal static void DebugReport()
        {
            if (Suite.Log == null) return;

            Rebuild(true);
            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || rt.ships == null)
            {
                Suite.Log.LogWarning("[Vision] 现在不在战斗里（没有 RunTime_Manager）");
                return;
            }

            // 顺带确认“小地图”到底是哪一套 UI：雷达点（UI_Radar）还是迷雾战争贴图（FogOfWarMinimap）
            try
            {
                FoW.FogOfWarMinimap fowMap = Object.FindObjectOfType<FoW.FogOfWarMinimap>();
                if (fowMap == null)
                {
                    Suite.Log.LogInfo("[Vision] FoW 贴图小地图: 场景里没有");
                }
                else
                {
                    Suite.Log.LogInfo("[Vision] FoW 贴图小地图: 存在 team=" + fowMap.team +
                                      " 注册单位=" + FoW.FogOfWarUnit.registeredUnits.Count +
                                      " 迷雾阵营=" + FoW.FogOfWarTeam.instances.Count);
                }

                UI_Radar radar = Object.FindObjectOfType<UI_Radar>();
                if (radar == null) Suite.Log.LogInfo("[Vision] UI_Radar: 场景里没有");
                else Suite.Log.LogInfo("[Vision] UI_Radar: content 子物体 " + (radar.content == null ? -1 : radar.content.childCount) + " 个");
            }
            catch (System.Exception ex)
            {
                Suite.Log.LogWarning("[Vision] 小地图类型探测失败: " + ex.Message);
            }
            int playerTeam = rt.GetPlayerTeam();
            Suite.Log.LogInfo("[Vision] === 视野状态（原生字段驱动）：开关 " + (Enabled ? "开" : "关") +
                              " / 影响UI " + (AffectsUI ? "是" : "否") +
                              " / 影响AI " + (AffectsAI ? "是" : "否") +
                              " / 裸眼 " + (RadarModule.BareVision / 1000f).ToString("0.###") + "km" +
                              " / 目视剪影 " + (RadarModule.VisualRange / 1000f).ToString("0.###") + "km ===");

            foreach (var kv in _byTeam)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("[Vision] 阵营 ").Append(kv.Key).Append(" 传感器 ").Append(kv.Value.Count).Append(" 台:");
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    Sensor s = kv.Value[i];
                    sb.Append(" (#").Append(i).Append(" 对空 ")
                      .Append((s.Air / 1000f).ToString("0.###")).Append("km/对海 ")
                      .Append((s.Surface / 1000f).ToString("0.###")).Append("km)");
                }
                Suite.Log.LogInfo(sb.ToString());
            }

            Ship_Manager playerShip = null;
            for (int i = 0; i < rt.ships.Count; i++)
            {
                Ship_Manager s = rt.ships[i];
                if (s != null && s.IsPlayer) { playerShip = s; break; }
            }

            for (int i = 0; i < rt.ships.Count; i++)
            {
                Ship_Manager s = rt.ships[i];
                if (s == null) continue;

                float air, surface;
                RadarModule.GetRanges(s, out air, out surface);

                StringBuilder sb = new StringBuilder();
                sb.Append("[Vision] ").Append(s.name).Append(" team=").Append(s.team)
                  .Append(s.isAlive ? "" : "(沉)")
                  .Append(" 自身视野 对空 ").Append((air / 1000f).ToString("0.###"))
                  .Append("km/对海 ").Append((surface / 1000f).ToString("0.###")).Append("km");

                if (playerShip != null)
                {
                    float d = Vector3.Distance(playerShip.transform.position, s.transform.position) * Game.DISTANCE_RATIO;
                    sb.Append(" 距玩家 ").Append((d / 1000f).ToString("0.###")).Append("km");
                }

                sb.Append(" 雷达看到=").Append(IsSpotted(playerTeam, s) ? "是" : "否");
                sb.Append(" 目视看到=").Append(IsVisuallySeen(playerTeam, s) ? "是" : "否");
                sb.Append(" 字段 visual=").Append(GameCompat.VisualContact(s) ? "1" : "0")
                  .Append(" radar=").Append(GameCompat.RadarContact(s) ? "1" : "0");
                Suite.Log.LogInfo(sb.ToString());
            }
        }
    }
}
