using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace NavalSuite.Modules.Radar
{
    /// <summary>
    /// demo（FA18_Demo_For_Friends）数据链桥：
    ///   对方插件把"数据链共享到的目标"放在 PartFleetDatalink 的静态方法里，
    ///   把"雷达锁定的目标"放在 PartMissileLockSystem.RadarTargets 静态表里。
    ///   这里全部用反射，双向桥接：
    ///     · demo → 本插件：共享到的舰船/机群算作我方"雷达接触"（可锁定、显示 UI、僚机可用）；
    ///     · 本插件 → demo：把我们雷达看到的敌舰塞回 RadarTargets，让它的锁定 HUD 也认得。
    ///   没装 demo / 装了旧版没有这些类型时全部静默跳过。
    /// </summary>
    internal static class DatalinkBridge
    {
        private const float RefreshInterval = 0.25f;
        private const int MaxPushedTargets = 64;
        private const float LogInterval = 30f;

        private static bool _resolved;
        private static bool _present;
        private static bool _loggedMissing;
        private static bool _loggedError;

        private static Type _fleetType;
        private static Type _lockType;

        private static MethodInfo _chooseShipTarget;
        private static MethodInfo _chooseAirTarget;
        private static MethodInfo _findSharedRadarShip;
        private static MethodInfo _getLockedTarget;
        private static PropertyInfo _online;
        private static PropertyInfo _sharedContacts;
        private static FieldInfo _radarTargetsField;
        private static FieldInfo _radarContactsField;
        private static FieldInfo _contactTargetField;

        private static readonly HashSet<Ship_Manager> _sharedShips = new HashSet<Ship_Manager>();
        private static readonly HashSet<Squadron> _sharedAir = new HashSet<Squadron>();
        private static readonly List<Component> _pushed = new List<Component>();
        private static readonly List<Component> _tmpTargets = new List<Component>();

        private static float _lastRefresh = -10f;
        private static float _lastLog = -10f;

        /// <summary>原版数据链是否可用。</summary>
        internal static bool Available
        {
            get { return Resolve() && _present; }
        }

        /// <summary>数据链共享是否启用（需要火控雷达）。</summary>
        internal static bool Enabled
        {
            // 信息链的前置条件：玩家舰上要有火控雷达（m15817，判定见 Core\FireControlRadar.cs）
            get { return Available && RadarModule.DatalinkCompat && Vision.Enabled && NavalSuite.FireControlRadar.PlayerReady; }
        }

        private static bool Resolve()
        {
            if (_resolved) return _present;
            try
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    Assembly asm = asms[i];
                    if (asm == null) continue;
                    if (_fleetType == null) _fleetType = asm.GetType("PartFleetDatalink", false);
                    if (_lockType == null) _lockType = asm.GetType("PartMissileLockSystem", false);
                    if (_fleetType != null && _lockType != null) break;
                }

                _present = _fleetType != null;
                _resolved = true;   // 结果只解析一次：没装 demo 就永久跳过（装了 demo 需重启游戏才能接上）
                if (!_present)
                {
                    if (!_loggedMissing)
                    {
                        _loggedMissing = true;
                        if (Suite.Log != null)
                            Suite.Log.LogInfo("[数据链] 没有发现 demo 的 PartFleetDatalink（未安装 FA18 demo），数据链兼容静默跳过");
                    }
                    return false;
                }

                const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                if (_fleetType != null)
                {
                    _chooseShipTarget = _fleetType.GetMethod("ChooseShipTarget", S, null, new Type[] { typeof(Vector3) }, null);
                    _chooseAirTarget = _fleetType.GetMethod("ChooseAirTarget", S, null, new Type[] { typeof(Vector3) }, null);
                    _online = _fleetType.GetProperty("Online", S);
                    _sharedContacts = _fleetType.GetProperty("SharedContacts", S);
                }
                if (_lockType != null)
                {
                    _findSharedRadarShip = _lockType.GetMethod("FindSharedRadarShip", S, null, Type.EmptyTypes, null);
                    _getLockedTarget = _lockType.GetMethod("GetLockedTarget", S, null, Type.EmptyTypes, null);
                    _radarTargetsField = _lockType.GetField("RadarTargets", S);
                    _radarContactsField = _lockType.GetField("RadarContacts", S);
                }

                _resolved = true;
                if (Suite.Log != null)
                {
                    Suite.Log.LogInfo("[数据链] 已接上 demo：数据链类型=" + (_fleetType != null) +
                                      " 雷达锁定类型=" + (_lockType != null) +
                                      " 目标表=" + (_radarTargetsField != null));
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_loggedError && Suite.Log != null)
                {
                    _loggedError = true;
                    Suite.Log.LogWarning("[数据链] 解析 demo 类型失败: " + ex.Message);
                }
                return false;
            }
        }

        /// <summary>清空共享缓存（视野关闭 / 退出战斗）。</summary>
        internal static void Clear()
        {
            _sharedShips.Clear();
            _sharedAir.Clear();
            _lastRefresh = -10f;
        }

        /// <summary>每 0.25 秒刷新一次共享目标（由 Vision.Tick 驱动）。</summary>
        internal static void Tick(RunTime_Manager rt)
        {
            if (rt == null)
            {
                Clear();
                return;
            }
            if (!Enabled)
            {
                Clear();
                return;
            }

            float now = Time.unscaledTime;
            if (now - _lastRefresh < RefreshInterval) return;
            _lastRefresh = now;

            try
            {
                _sharedShips.Clear();
                _sharedAir.Clear();

                int playerTeam = rt.GetPlayerTeam();
                Vector3 origin = PlayerOrigin(rt);

                // demo 雷达目标表里已有的对象（它扫描/共享到的东西）
                ReadRadarTargets();
                ReadRadarContacts();

                AddComponent(InvokeComponent(_chooseShipTarget, origin));
                AddComponent(InvokeComponent(_chooseAirTarget, origin));
                AddComponent(InvokeComponent(_findSharedRadarShip, null));
                AddComponent(InvokeComponent(_getLockedTarget, null));

                if (RadarModule.DatalinkPushContacts)
                {
                    PushOurContacts(rt, playerTeam);
                }

                if (now - _lastLog >= LogInterval && Suite.Log != null)
                {
                    _lastLog = now;
                    Suite.Log.LogInfo("[数据链] demo 在线=" + BoolText(ReadBool(_online)) +
                                      " 共享舰 " + _sharedShips.Count +
                                      " / 共享空中 " + _sharedAir.Count +
                                      " / 反向推送 " + _pushed.Count);
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError && Suite.Log != null)
                {
                    _loggedError = true;
                    Suite.Log.LogWarning("[数据链] 刷新共享目标失败: " + ex.Message);
                }
            }
        }

        private static Vector3 PlayerOrigin(RunTime_Manager rt)
        {
            if (rt.ships != null)
            {
                for (int i = 0; i < rt.ships.Count; i++)
                {
                    Ship_Manager s = rt.ships[i];
                    if (s != null && s.IsPlayer && s.isAlive) return s.transform.position;
                }
            }
            return Vector3.zero;
        }
        /// <summary>demo 的 Medium 波段舰船只进 RadarContacts（不进 RadarTargets），单独读一遍（m14572）。</summary>
        private static void ReadRadarContacts()
        {
            if (_radarContactsField == null) return;
            object raw = _radarContactsField.GetValue(null);
            IEnumerable list = raw as IEnumerable;
            if (list == null) return;
            foreach (object item in list)
            {
                if (item == null) continue;
                if (_contactTargetField == null)
                {
                    Type ct = item.GetType();
                    _contactTargetField = ct.GetField("target", BindingFlags.Public | BindingFlags.Instance)
                                       ?? ct.GetField("target", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
                if (_contactTargetField == null) return;
                AddComponent(_contactTargetField.GetValue(item) as Component);
            }
        }


        private static void ReadRadarTargets()
        {
            if (_radarTargetsField == null) return;
            object raw = _radarTargetsField.GetValue(null);
            IEnumerable list = raw as IEnumerable;
            if (list == null) return;
            foreach (object item in list)
            {
                AddComponent(item as Component);
            }
        }

        private static Component InvokeComponent(MethodInfo method, Vector3? arg)
        {
            if (method == null) return null;
            object result = arg.HasValue
                ? method.Invoke(null, new object[] { arg.Value })
                : method.Invoke(null, null);
            return result as Component;
        }

        private static void AddComponent(Component c)
        {
            if (c == null) return;

            Ship_Manager ship = c as Ship_Manager;
            if (ship == null) ship = c.GetComponentInParent<Ship_Manager>();
            if (ship != null && ship.isAlive)
            {
                _sharedShips.Add(ship);
            }

            Squadron sq = c as Squadron;
            if (sq == null) sq = c.GetComponentInParent<Squadron>();
            if (sq != null && sq.IsAlive)
            {
                _sharedAir.Add(sq);
            }
        }

        /// <summary>把本插件算出的雷达接触反向写回 demo 的 RadarTargets。</summary>
        private static void PushOurContacts(RunTime_Manager rt, int playerTeam)
        {
            if (_radarTargetsField == null) return;
            IList list = _radarTargetsField.GetValue(null) as IList;
            if (list == null) return;

            _tmpTargets.Clear();
            if (rt.ships != null)
            {
                for (int i = 0; i < rt.ships.Count; i++)
                {
                    Ship_Manager ship = rt.ships[i];
                    if (ship == null || !ship.isAlive) continue;
                    if (ship.team == playerTeam) continue;
                    if (!GameCompat.RadarContact(ship) && !Vision.IsSpotted(playerTeam, ship)) continue;
                    _tmpTargets.Add(ship);
                    if (_tmpTargets.Count >= MaxPushedTargets) break;
                }
            }

            // 去掉不再可见的旧推送，避免 demo 的 HUD 留着幽灵目标
            for (int i = _pushed.Count - 1; i >= 0; i--)
            {
                Component c = _pushed[i];
                if (c == null || !_tmpTargets.Contains(c))
                {
                    try { list.Remove(c); } catch (Exception) { }
                    _pushed.RemoveAt(i);
                }
            }

            for (int i = 0; i < _tmpTargets.Count; i++)
            {
                Component c = _tmpTargets[i];
                // demo 每 5~6 秒会自己清空 RadarTargets，所以不能只看 _pushed：
                // 只要表里没有它就重新塞回去（m14572）
                if (_pushed.Contains(c) && list.Contains(c)) continue;
                try
                {
                    list.Add(c);
                    _pushed.Add(c);
                }
                catch (Exception)
                {
                    // 目标表结构变化时忽略，不影响主流程
                }
            }
        }

        /// <summary>判断舰船是否由数据链共享。</summary>
        internal static bool IsSharedShip(int team, Ship_Manager ship)
        {
            if (ship == null || !Enabled) return false;
            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || team != rt.GetPlayerTeam()) return false;
            if (ship.team == team) return false;
            return _sharedShips.Contains(ship);
        }

        /// <summary>判断机队是否由数据链共享。</summary>
        internal static bool IsSharedAir(Squadron squadron)
        {
            if (squadron == null || !Enabled) return false;
            return _sharedAir.Contains(squadron);
        }

        /// <summary>给僚机用：玩家没锁定目标时，从数据链共享目标里挑一个最近的敌舰。</summary>
        internal static Ship_Manager WingmanTarget(int team, Vector3 origin)
        {
            if (!RadarModule.WingmanUseDatalink || !Available) return null;

            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || team != rt.GetPlayerTeam()) return null;

            Ship_Manager best = null;
            float bestSqr = float.MaxValue;
            foreach (Ship_Manager ship in _sharedShips)
            {
                if (ship == null || !ship.isAlive || ship.team == team) continue;
                float sqr = (ship.transform.position - origin).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = ship;
                }
            }
            if (best != null) return best;

            // 缓存为空时直接问一次 demo（例如刚上线、缓存还没刷新）
            return InvokeComponent(_chooseShipTarget, origin) as Ship_Manager;
        }

        private static bool ReadBool(PropertyInfo prop)
        {
            if (prop == null) return false;
            try
            {
                object value = prop.GetValue(null, null);
                return value is bool && (bool)value;
            }
            catch (Exception) { return false; }
        }

        private static string BoolText(bool value)
        {
            return value ? "是" : "否";
        }
    }
}
