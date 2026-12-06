using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>一个被接管僚机的运行时数据（方位/距离可在面板里单独调）。</summary>
    public sealed class WingmanData
    {
        /// <summary>僚机舰船。</summary>
        public Ship_Manager Ship;
        /// <summary>编队方位角（度）。</summary>
        public float BearingDeg;
        /// <summary>编队距离（米）。</summary>
        public float Distance;
        /// <summary>该僚机是否启用。</summary>
        public bool Enabled = true;
        /// <summary>后台线程与主线程共享 LastCommandedPos 时的锁。</summary>
        public readonly object Lock = new object();
        /// <summary>最近一次下发的目标位置。</summary>
        public Vector3 LastCommandedPos;
        /// <summary>是否已到达编队位置。</summary>
        public bool Arrived;
        /// <summary>被玩家在战术视角接管（F1~F4）后为 true：暂停编队/中队同步，交给玩家指挥。</summary>
        public bool Detached;
    }

    /// <summary>
    /// 僚机注册表与每帧同步逻辑（原 WingmanManager + WingmanTicker 的合并）。
    /// Tick() 负责发现/维护僚机并算编队点，Apply() 负责把玩家状态同步给僚机。
    /// </summary>
    public static class WingmanManager
    {
        /// <summary>玩家舰船。</summary>
        public static Ship_Manager PlayerShip;

        /// <summary>全部僚机数据。</summary>
        public static readonly List<WingmanData> Wingmen = new List<WingmanData>();
        private static readonly Dictionary<Ship_Manager, WingmanData> ByShip = new Dictionary<Ship_Manager, WingmanData>();

        /// <summary>编队跟随总开关（面板里可以临时关掉，F5 后回到 ai.txt 的值）。</summary>
        public static bool FormationFollow = true;
        /// <summary>是否同步防空状态。</summary>
        public static bool SyncAAState = true;
        /// <summary>是否同步武器开关。</summary>
        public static bool SyncWeaponSwitches = true;

        private static int _lastRescanFrame = int.MinValue / 2;
        private static readonly HashSet<int> _diagLogged = new HashSet<int>();
        private static bool _datalinkLogged;

        /// <summary>把 Ticker 和指挥面板挂到插件宿主物体上（只挂一次）。</summary>
        public static void Install()
        {
            if (Suite.Instance == null) return;
            GameObject host = Suite.Instance.gameObject;

            if (host.GetComponent<WingmanTicker>() == null) host.AddComponent<WingmanTicker>();
            if (host.GetComponent<WingmanCommandUI>() == null) host.AddComponent<WingmanCommandUI>();
        }

        /// <summary>判断舰船是否为僚机。</summary>
        public static bool IsWingman(Ship_Manager ship)
        {
            if (ship == null) return false;
            return ByShip.ContainsKey(ship);
        }

        /// <summary>取舰船对应的僚机数据。</summary>
        public static WingmanData GetWingman(Ship_Manager ship)
        {
            if (ship == null) return null;
            WingmanData w;
            return ByShip.TryGetValue(ship, out w) ? w : null;
        }

        /// <summary>当前是否有僚机。</summary>
        public static bool HasWingmen { get { return Wingmen.Count > 0; } }

        /// <summary>每帧：维护玩家/僚机列表，并给每个启用的僚机算一个新的编队点。</summary>
        public static void Tick()
        {
            if (PlayerShip == null || !PlayerShip.isAlive)
            {
                PlayerShip = FindPlayerShip();
                if (PlayerShip == null) return;
            }

            // m24256：把「被玩家手动接管的中队数」上报给通信通道统计（主控占用）。
            int manual = 0;
            for (int mi = 0; mi < Wingmen.Count; mi++)
            {
                WingmanData mw = Wingmen[mi];
                if (mw != null && mw.Enabled && mw.Detached) manual++;
            }
            NavalSuite.CommLinks.SetManual(manual);

            if (Time.frameCount - _lastRescanFrame >= WingmanModule.RescanIntervalFrames)
            {
                _lastRescanFrame = Time.frameCount;
                Rescan();
            }

            PruneDead();
            if (Wingmen.Count == 0) return;

            List<WingmanData> snapshot = null;
            for (int i = 0; i < Wingmen.Count; i++)
            {
                WingmanData w = Wingmen[i];
                if (w == null || !w.Enabled) continue;
                if (snapshot == null) snapshot = new List<WingmanData>(Wingmen.Count);
                snapshot.Add(w);
            }
            if (snapshot == null) return;

            Vector3 playerPos = PlayerShip.transform.position;
            float playerYaw = PlayerShip.transform.eulerAngles.y;

            if (WingmanModule.UseBackgroundThreading) FormationWorker.RequestCompute(playerPos, playerYaw, snapshot);
            else FormationWorker.ComputeNow(playerPos, playerYaw, snapshot);
        }

        /// <summary>每帧：锁定目标、编队点、防空模式、反导/反机开关、舰载机中队，全部跟随玩家。</summary>
        public static void Apply()
        {
            if (Wingmen.Count == 0) return;
            if (PlayerShip == null || !PlayerShip.isAlive) return;

            Ship_Manager playerLock = PlayerShip.lockShip;
            bool hasLock = playerLock != null && playerLock.isAlive;

            // 玩家没有锁定任何目标时，允许用 demo 数据链共享到的目标（队友/预警机共享过来的接触）。
            if (!hasLock && NavalSuite.Modules.Radar.RadarModule.WingmanUseDatalink)
            {
                Ship_Manager sharedTarget = NavalSuite.Modules.Radar.DatalinkBridge.WingmanTarget(
                    PlayerShip.team, PlayerShip.transform.position);
                if (sharedTarget != null && sharedTarget.isAlive)
                {
                    playerLock = sharedTarget;
                    hasLock = true;
                    if (!_datalinkLogged && Suite.Log != null)
                    {
                        _datalinkLogged = true;
                        Suite.Log.LogInfo("[僚机] 玩家未锁定，改用 demo 数据链共享目标：" + sharedTarget.name);
                    }
                }
            }

            OtherWeapon_Manager playerWeapons = PlayerShip.GetComponent<OtherWeapon_Manager>();

            for (int i = 0; i < Wingmen.Count; i++)
            {
                WingmanData w = Wingmen[i];
                if (w == null || w.Ship == null || !w.Ship.isAlive || !w.Enabled || w.Detached) continue;
                Ship_Manager ship = w.Ship;

                // 1) 锁定目标同步：玩家锁谁，僚机锁谁；玩家没锁就清空（避免僚机自己乱打）
                ship.lockShip = hasLock ? playerLock : null;

                // 2) 炮塔 AI 的目标也同步（否则炮塔仍按自己的 enemyTarget 开火）
                AI_Manager ai = ship.GetComponent<AI_Manager>();
                if (ai != null) ai.enemyTarget = hasLock ? playerLock : null;

                // 3) 编队跟随：把后台线程算好的点写进自动驾驶目标
                if (FormationFollow)
                {
                    Vector3 target;
                    lock (w.Lock) target = w.LastCommandedPos;
                    if (target != Vector3.zero)
                    {
                        ship.autoPilotTarget = target;
                        ship.autoPilot = true;
                        w.Arrived = HorizontalDistance(ship.transform.position, target) < WingmanModule.ArrivedRadius;
                    }
                }

                // 4) 防空模式同步（高炮/深弹）
                if (SyncAAState && ship.aaMode != PlayerShip.aaMode)
                {
                    ship.aaMode = PlayerShip.aaMode;
                    ship.ToggleDpGuns(ship.aaMode == AAmode.DPGunsOn);
                }

                // 5) 反导/反机开关同步
                if (SyncWeaponSwitches)
                {
                    OtherWeapon_Manager weapons = ship.GetComponent<OtherWeapon_Manager>();
                    if (weapons != null && playerWeapons != null)
                    {
                        weapons.missileAntiMissile = playerWeapons.missileAntiMissile;
                        weapons.missileAntiAircraft = playerWeapons.missileAntiAircraft;
                    }
                }
            }

            SyncSquadrons(PlayerShip);
        }

        /// <summary>把玩家的舰载机中队指令复制到僚机同号中队上。</summary>
        private static void SyncSquadrons(Ship_Manager playerShip)
        {
            if (playerShip == null || playerShip.squadronList == null) return;

            List<Squadron> playerSquads = playerShip.squadronList;
            for (int i = 0; i < playerSquads.Count; i++)
            {
                Squadron playerSquad = playerSquads[i];
                if (playerSquad == null || !playerSquad.IsAlive) continue;
                // 战斗机走自己的拦截 AI，不在这里指挥
                if (playerSquad.squadronType == Aircraft_Rts.AircraftType.Fighter) continue;

                int squadId = playerSquad.squadId;
                Ship_Manager pTarget = playerSquad.attackShipTarget;
                Vector3 pAimDir = FieldRef.GetVec(playerSquad, "aimDir", Vector3.zero);

                for (int j = 0; j < Wingmen.Count; j++)
                {
                    WingmanData w = Wingmen[j];
                    if (w == null || w.Ship == null || !w.Ship.isAlive || w.Detached) continue;

                    Squadron wSquad = FindSquadron(w.Ship, squadId);
                    if (wSquad == null || !wSquad.IsAlive) continue;
                    if (!WingmanModule.CanFollow(w.Ship, wSquad.squadronType)) continue;   // 该组不接管这个机种

                    // 已经投过弹：先返航装弹，别在空中空转
                    if (wSquad.weaponFired)
                    {
                        if (wSquad.status != SquadronStatus.Returning && wSquad.status != SquadronStatus.Retreating)
                            wSquad.RTB();
                        continue;
                    }

                    if (pTarget != null && pTarget.isAlive)
                    {
                        Vector3 aimDir = pAimDir;
                        if (aimDir == Vector3.zero) aimDir = -pTarget.transform.forward;

                        if (wSquad.attackShipTarget != pTarget || !wSquad.IsAttacking())
                        {
                            Vector3 targetPos = pTarget.GetWorldCubeCenter();
                            float dist = (targetPos - wSquad.transform.position).magnitude;
                            if (dist <= WingmanModule.SquadronAttackRange)
                            {
                                wSquad.StartAutoAttack(pTarget, aimDir);
                            }
                            else if (wSquad.status == SquadronStatus.Idle || wSquad.status == SquadronStatus.Entering)
                            {
                                wSquad.SetMoveTarget(targetPos + aimDir * WingmanModule.SquadronApproachStandoff + SquadOffset(squadId));
                            }
                        }
                    }
                    else if (playerSquad.isManualDroping)
                    {
                        // 玩家手动投弹：跟着玩家的手动投弹位置走
                        if (wSquad.attackShipTarget != null ||
                            (!wSquad.IsAttacking() && wSquad.manualAttackPosition != playerSquad.manualAttackPosition))
                        {
                            wSquad.StartManualAttack(playerSquad.manualAttackPosition, pAimDir);
                        }
                    }
                    else
                    {
                        // 玩家没下攻击指令：回玩家身边待命
                        if (!wSquad.IsAttacking() &&
                            (wSquad.status == SquadronStatus.Idle || wSquad.status == SquadronStatus.Entering))
                        {
                            wSquad.SetMoveTarget(playerSquad.transform.position + SquadOffset(squadId));
                        }
                        else if (wSquad.IsAttacking())
                        {
                            wSquad.RTB();
                        }
                    }
                }
            }
        }

        private static Vector3 SquadOffset(int squadId)
        {
            float s = WingmanModule.SquadronFormationSpacing;
            return new Vector3(((squadId % 3) - 1) * s, 0f, ((squadId % 5) - 2) * s);
        }

        private static Squadron FindSquadron(Ship_Manager ship, int squadId)
        {
            if (ship == null || ship.squadronList == null) return null;
            List<Squadron> list = ship.squadronList;
            for (int i = 0; i < list.Count; i++)
            {
                Squadron sq = list[i];
                if (sq != null && sq.squadId == squadId) return sq;
            }
            return null;
        }

        /// <summary>重新扫描全场，发现新的僚机。</summary>
        private static void Rescan()
        {
            RunTime_Manager mgr = RunTime_Manager.instance;
            if (mgr == null || mgr.ships == null) return;

            int before = Wingmen.Count;
            int sameTeam = 0;
            List<Ship_Manager> ships = mgr.ships;
            for (int i = 0; i < ships.Count; i++)
            {
                if (IsSameTeamCandidate(ships[i])) sameTeam++;
                TryAddAsWingman(ships[i]);
            }

            if (Suite.Log != null && before != Wingmen.Count)
            {
                Suite.Log.LogInfo("[NavalSuite] 僚机扫描: 全场 " + ships.Count + " 艘，同队 " + sameTeam +
                                  " 艘，本次新增 " + (Wingmen.Count - before) + " 艘，合计 " + Wingmen.Count + " 艘");
            }
        }

        private static bool IsSameTeamCandidate(Ship_Manager ship)
        {
            if (ship == null || !ship.isAlive) return false;
            if (ship == PlayerShip || ship.IsPlayer) return false;
            return PlayerShip == null || ship.team == PlayerShip.team;
        }

        /// <summary>第一次见到这艘船时把它的零件 ID 打出来，方便核对“识别零件”有没有写对。</summary>
        private static void DiagShip(Ship_Manager ship, string reason)
        {
            if (Suite.Log == null || ship == null) return;
            if (!_diagLogged.Add(ship.GetInstanceID())) return;

            StringBuilder sb = new StringBuilder();
            // 注意：装饰件（Decoration）没有 Module 组件，只在 attributeList 里，
            // 所以这里必须按 attributeList 统计，否则用户把装饰件当识别零件时会永远对不上。
            List<PartAttribute> parts = ship.attributeList;
            int totalParts = 0;
            if (parts != null && parts.Count > 0)
            {
                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                var order = new List<string>();
                var hits = new List<string>();     // 命中了配置零件的种类，优先展示
                for (int i = 0; i < parts.Count; i++)
                {
                    PartAttribute pa = parts[i];
                    if (pa == null) continue;
                    totalParts++;

                    bool isModule = pa.module != null;
                    string sig = PartIndex.IdStr(pa) + " id=" + pa.id + " mod=" + pa.modPartId +
                                 " base=" + (pa.basePartId ?? "") + " name=" + pa.name +
                                 (isModule ? "" : " [非模块]");

                    int c;
                    if (seen.TryGetValue(sig, out c)) seen[sig] = c + 1;
                    else
                    {
                        seen[sig] = 1;
                        order.Add(sig);
                        if (MatchesAnyToken(pa)) hits.Add(sig);
                    }
                }

                // 命中的先列，再补其它种类，最多 16 种；这样“最后加的那个零件”不会被截掉
                var printed = new HashSet<string>(StringComparer.Ordinal);
                int shown = 0;
                for (int i = 0; i < hits.Count && shown < 16; i++)
                {
                    if (!printed.Add(hits[i])) continue;
                    if (shown > 0) sb.Append(" | ");
                    sb.Append(hits[i]).Append(" x").Append(seen[hits[i]]);
                    shown++;
                }
                for (int i = 0; i < order.Count && shown < 16; i++)
                {
                    if (!printed.Add(order[i])) continue;
                    if (shown > 0) sb.Append(" | ");
                    sb.Append(order[i]).Append(" x").Append(seen[order[i]]);
                    shown++;
                }
                if (order.Count > shown) sb.Append(" …（共 ").Append(order.Count).Append(" 种）");
                sb.Insert(0, "零件 " + totalParts + " 个 / 种类 " + order.Count + " 种: ");
            }

            string[] ids = WingmanModule.WingmanPartIds;
            string idList = ids == null ? "" : string.Join(",", ids);
            Suite.Log.LogInfo("[NavalSuite] 未识别为僚机（" + reason + "）：" + ship.name +
                              " team=" + ship.team + " 识别零件=[" + idList + "] 船上零件: " + sb);
        }

        private static void TryAddAsWingman(Ship_Manager ship)
        {
            if (ship == null || !ship.isAlive) return;
            if (ship == PlayerShip || ship.IsPlayer) return;
            if (ByShip.ContainsKey(ship)) return;
            if (PlayerShip != null && ship.team != PlayerShip.team) return;

            string token;
            if (!FindWingmanToken(ship, out token))
            {
                DiagShip(ship, "零件不匹配");
                return;
            }

            WingmanData w = new WingmanData();
            w.Ship = ship;
            w.Distance = WingmanModule.DefaultDistance;
            w.BearingDeg = WingmanModule.DefaultBearing;
            ApplyAircraftDefaults(token, w);

            Wingmen.Add(w);
            ByShip[ship] = w;

            if (Suite.Log != null)
                Suite.Log.LogInfo("[NavalSuite] 发现僚机：" + ship.name + "（零件 " + token + "，" +
                                  w.Distance + "m / " + w.BearingDeg + "°）");
        }

        /// <summary>aircraft.txt 里可以给具体机型配 followDistance / followBearing，缺省用 ai.txt 的默认值。</summary>
        private static void ApplyAircraftDefaults(string token, WingmanData w)
        {
            CfgTable ac = WingmanModule.Aircraft;
            if (ac == null || string.IsNullOrEmpty(token)) return;

            w.Distance = ac.GetFloat(token, "followDistance", w.Distance);
            w.BearingDeg = ac.GetFloat(token, "followBearing", w.BearingDeg);
        }

        /// <summary>这个零件是否命中任意一个“僚机零件”配置（用于诊断时优先展示）。</summary>
        private static bool MatchesAnyToken(PartAttribute pa)
        {
            string[] ids = WingmanModule.WingmanPartIds;
            if (pa == null || ids == null || ids.Length == 0) return false;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                if (string.IsNullOrEmpty(id)) continue;
                if (PartIndex.Matches(pa, id)) return true;
            }
            return false;
        }

        /// <summary>
        /// 检查这艘船上有没有配置的“僚机零件”，返回命中的 token。
        /// 按 attributeList 全量匹配 —— 装饰件（Decoration）没有 Module 组件，
        /// 只看 ship.modules 永远匹配不到它们。
        /// </summary>
        private static bool FindWingmanToken(Ship_Manager ship, out string token)
        {
            token = null;
            string[] ids = WingmanModule.WingmanPartIds;
            if (ids == null || ids.Length == 0) return false;

            List<PartAttribute> parts = ship.attributeList;
            if (parts != null && parts.Count > 0)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    PartAttribute pa = parts[i];
                    if (pa == null) continue;
                    for (int k = 0; k < ids.Length; k++)
                    {
                        string id = ids[k];
                        if (string.IsNullOrEmpty(id)) continue;
                        if (PartIndex.Matches(pa, id))
                        {
                            token = id;
                            return true;
                        }
                    }
                }
                return false;
            }

            Module[] modules = ship.modules;
            if (modules == null) return false;
            for (int i = 0; i < modules.Length; i++)
            {
                Module m = modules[i];
                if (m == null) continue;
                for (int k = 0; k < ids.Length; k++)
                {
                    string id = ids[k];
                    if (string.IsNullOrEmpty(id)) continue;
                    if (PartIndex.Matches(m, id))
                    {
                        token = id;
                        return true;
                    }
                }
            }
            return false;
        }

        private static Ship_Manager FindPlayerShip()
        {
            RunTime_Manager mgr = RunTime_Manager.instance;
            if (mgr == null || mgr.ships == null) return null;

            List<Ship_Manager> ships = mgr.ships;
            for (int i = 0; i < ships.Count; i++)
            {
                Ship_Manager s = ships[i];
                if (s != null && s.isAlive && s.IsPlayer) return s;
            }
            return null;
        }

        private static void PruneDead()
        {
            for (int i = Wingmen.Count - 1; i >= 0; i--)
            {
                WingmanData w = Wingmen[i];
                if (w != null && w.Ship != null && w.Ship.isAlive) continue;

                if (w != null && w.Ship != null) ByShip.Remove(w.Ship);
                Wingmen.RemoveAt(i);

                if (w != null && Suite.Log != null)
                    Suite.Log.LogInfo("[NavalSuite] 僚机已损失/移除：" + (w.Ship != null ? w.Ship.name : "?"));
            }

            if (PlayerShip != null && !PlayerShip.isAlive) PlayerShip = null;
        }

        /// <summary>忽略高度的水平距离。</summary>
        public static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
