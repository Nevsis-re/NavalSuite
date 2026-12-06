using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace NavalSuite.Modules.Radar
{
    /// <summary>
    /// 把「玩家阵营掌握谁」写进游戏侧的原生接触注册表 NavalRadarContacts（ACS 新增的类）。
    ///
    /// 为什么用反射：插件必须能在「原版 ACS」（没有这个类）上正常加载并退回旧行为，
    /// 所以这里不建立编译期引用，找不到类型就整体空转（原生代码那边默认放行）。
    /// 每 0.25 秒由 Vision.Tick 调用一次。
    /// </summary>
    internal static class NativeContacts
    {
        private static bool _resolved;
        private static Type _type;
        private static MethodInfo _begin;
        private static MethodInfo _addShip;
        private static MethodInfo _addAir;
        private static MethodInfo _commit;
        private static MethodInfo _reset;
        private static bool _loggedMissing;

        private static bool Resolve()
        {
            if (_resolved) return _type != null;
            _resolved = true;
            try
            {
                // NavalRadarContacts 编译在 Assembly-CSharp 里，与 Ship_Manager 同一个程序集。
                _type = typeof(Ship_Manager).Assembly.GetType("NavalRadarContacts", false);
                if (_type == null)
                {
                    if (!_loggedMissing)
                    {
                        _loggedMissing = true;
                        if (Suite.Log != null)
                            Suite.Log.LogInfo("[Vision] 当前 Assembly-CSharp 没有原生接触注册表（NavalRadarContacts），锁定/自动防空保持原版行为");
                    }
                    return false;
                }

                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
                _begin = _type.GetMethod("Begin", F);
                _addShip = _type.GetMethod("AddShip", F);
                _addAir = _type.GetMethod("AddAir", F);
                _commit = _type.GetMethod("Commit", F);
                _reset = _type.GetMethod("Reset", F);
                if (_begin == null || _addShip == null || _addAir == null || _commit == null || _reset == null)
                {
                    Suite.Log.LogWarning("[Vision] NavalRadarContacts 方法签名不匹配，原生接触限制停用");
                    _type = null;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Vision] 解析 NavalRadarContacts 失败: " + ex.Message);
                _type = null;
                return false;
            }
        }

        /// <summary>清空/关闭原生接触限制（视野关闭、退出战斗时调用）。</summary>
        internal static void Reset()
        {
            if (!Resolve())
            {
                return;
            }
            try
            {
                _reset.Invoke(null, null);
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[Vision] 重置原生接触表失败: " + ex.Message);
            }
        }

        /// <summary>把本帧的接触表写进原生注册表。</summary>
        internal static void Publish(RunTime_Manager rt)
        {
            if (rt == null || rt.ships == null) return;
            if (!Resolve())
            {
                return;
            }
            try
            {
                int playerTeam = rt.GetPlayerTeam();
                bool restrict = Vision.AffectsLock && Vision.AffectsAI && Vision.AffectsUI;

                _begin.Invoke(null, null);

                List<Ship_Manager> ships = rt.ships;
                for (int i = 0; i < ships.Count; i++)
                {
                    Ship_Manager ship = ships[i];
                    if (ship == null || !ship.isAlive) continue;

                    bool known = !restrict
                                 || ship.team == playerTeam
                                 || DatalinkBridge.IsSharedShip(playerTeam, ship)
                                 || Vision.IsSpotted(playerTeam, ship);
                    if (known)
                    {
                        _addShip.Invoke(null, new object[] { playerTeam, ship });
                    }
                }

                List<Squadron> squads = rt.squadrons;
                if (squads != null)
                {
                    for (int i = 0; i < squads.Count; i++)
                    {
                        Squadron sq = squads[i];
                        if (sq == null || !sq.IsAlive) continue;

                        bool known = !restrict
                                     || sq.team == playerTeam
                                     || DatalinkBridge.IsSharedAir(sq)
                                     || Vision.IsPosSpotted(playerTeam, sq.transform.position, true);
                        if (known)
                        {
                            _addAir.Invoke(null, new object[] { playerTeam, sq });
                        }
                    }
                }

                _commit.Invoke(null, null);
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[Vision] 写入原生接触表失败: " + ex.Message);
            }
        }
    }
}
