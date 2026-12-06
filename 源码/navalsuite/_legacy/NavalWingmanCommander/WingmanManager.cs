using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalWingmanCommander
{
    /// <summary>单个僚机的运行时数据。</summary>
    public class WingmanData
    {
        /// <summary>僚机舰船。</summary>
        public Ship_Manager Ship;
        /// <summary>相对玩家的方位角。</summary>
        public float BearingDeg;
        /// <summary>编队距离。</summary>
        public float Distance;
        /// <summary>是否启用该僚机。</summary>
        public bool Enabled = true;
        /// <summary>保护僚机字段的锁。</summary>
        public readonly object Lock = new object();
        /// <summary>最近一次下达的编队位置。</summary>
        public Vector3 LastCommandedPos;
        /// <summary>是否已到达编队点。</summary>
        public bool Arrived;
    }

    /// <summary>管理僚机集合、编队与状态同步。</summary>
    public static class WingmanManager
    {
        /// <summary>玩家舰船。</summary>
        public static Ship_Manager PlayerShip;
        /// <summary>当前所有僚机。</summary>
        public static readonly HashSet<WingmanData> Wingmen = new HashSet<WingmanData>();

        /// <summary>是否让僚机跟随编队点。</summary>
        public static bool FormationFollow    = true;
        /// <summary>是否同步防空状态。</summary>
        public static bool SyncAAState        = true;
        /// <summary>是否同步武器开关。</summary>
        public static bool SyncWeaponSwitches = true;

        /// <summary>判断舰船是否为僚机。</summary>
        public static bool IsWingman(Ship_Manager ship)
        {
            if (ship == null) return false;
            foreach (var w in Wingmen) if (w.Ship == ship) return true;
            return false;
        }

        /// <summary>取舰船对应的僚机数据。</summary>
        public static WingmanData GetWingman(Ship_Manager ship)
        {
            if (ship == null) return null;
            foreach (var w in Wingmen) if (w.Ship == ship) return w;
            return null;
        }

        /// <summary>每帧刷新玩家舰、重扫僚机并派发编队计算。</summary>
        public static void Tick()
        {
            if (PlayerShip == null || !PlayerShip.isAlive)
            {
                PlayerShip = FindPlayerShip();
                if (PlayerShip == null) return;
            }

            if (Time.frameCount % Mathf.Max(1, Plugin.RescanIntervalFrames.Value) == 0)
                Rescan();

            Wingmen.RemoveWhere(w => w?.Ship == null || !w.Ship.isAlive);

            if (Plugin.UseBackgroundThreading.Value && Wingmen.Count > 0)
            {
                var snapshot = new List<WingmanData>(Wingmen);
                FormationWorker.RequestCompute(
                    PlayerShip.transform.position,
                    PlayerShip.transform.eulerAngles.y,
                    snapshot);
            }
        }

        /// <summary>把玩家目标、编队点与状态同步到僚机。</summary>
        public static void Apply()
        {
            if (Wingmen.Count == 0 || PlayerShip == null) return;

            var playerLock = PlayerShip.lockShip;
            bool hasLock = playerLock != null && playerLock.isAlive;

            foreach (var w in Wingmen)
            {
                var ship = w.Ship;
                if (ship == null || !ship.isAlive) continue;
                if (!w.Enabled) continue;

                // 1) 同步锁定目标
                ship.lockShip = hasLock ? playerLock : null;

                // 2) 同步 AI 炮塔目标
                var ai = ship.GetComponent<AI_Manager>();
                if (ai != null)
                    ai.enemyTarget = hasLock ? playerLock : null;

                // 3) 编队点
                if (FormationFollow)
                {
                    Vector3 tgt;
                    lock (w.Lock) tgt = w.LastCommandedPos;
                    if (tgt != Vector3.zero)
                    {
                        ship.autoPilotTarget = tgt;
                        ship.autoPilot = true;
                        Vector3 a = new Vector3(ship.transform.position.x, 0, ship.transform.position.z);
                        Vector3 b = new Vector3(tgt.x, 0, tgt.z);
                        w.Arrived = Vector3.Distance(a, b) < 200f;
                    }
                }

                // 4) 同步防空状态
                if (SyncAAState && ship.aaMode != PlayerShip.aaMode)
                {
                    ship.aaMode = PlayerShip.aaMode;
                    ship.ToggleDpGuns(PlayerShip.aaMode == AAmode.DPGunsOn);
                }

                // 5) 同步反导/反机开关
                if (SyncWeaponSwitches)
                {
                    var owm = ship.GetComponent<OtherWeapon_Manager>();
                    var pOwm = PlayerShip.GetComponent<OtherWeapon_Manager>();
                    if (owm != null && pOwm != null)
                    {
                        owm.missileAntiMissile  = pOwm.missileAntiMissile;
                        owm.missileAntiAircraft = pOwm.missileAntiAircraft;
                    }
                }
            }

            // 6) 同步飞行中队
            SyncSquadrons(PlayerShip);
        }

        private static void SyncSquadrons(Ship_Manager playerShip)
        {
            if (playerShip == null || playerShip.squadronList == null) return;

            foreach (var pSq in playerShip.squadronList)
            {
                if (pSq == null || !pSq.IsAlive) continue;
                
                // 战斗机放养
                if (pSq.squadronType == Aircraft_Rts.AircraftType.Fighter) continue;

                int squadId = pSq.squadId;
                Ship_Manager pTarget = pSq.attackShipTarget;

                foreach (var w in Wingmen)
                {
                    var wShip = w.Ship;
                    if (wShip == null || !wShip.isAlive || wShip.squadronList == null) continue;

                    Squadron wSq = null;
                    foreach (var s in wShip.squadronList)
                    {
                        if (s != null && s.IsAlive && s.squadId == squadId) { wSq = s; break; }
                    }
                    if (wSq == null) continue;
                    
                    // 如果僚机已经投弹，确保它返航
                    if (wSq.weaponFired)
                    {
                        if (wSq.status != SquadronStatus.Returning && wSq.status != SquadronStatus.Retreating)
                            wSq.RTB();
                        continue;
                    }

                    // 如果玩家有目标（无论玩家是否返航，只要目标没死）
                    if (pTarget != null && pTarget.isAlive)
                    {
                        Vector3 pAimDir = Traverse.Create(pSq).Field("aimDir").GetValue<Vector3>();
                        if (pAimDir == Vector3.zero) pAimDir = -pTarget.transform.forward;

                        // 如果僚机还没开始攻击，或者换了目标
                        if (wSq.attackShipTarget != pTarget || !wSq.IsAttacking())
                        {
                            float dist = (pTarget.GetWorldCubeCenter() - wSq.transform.position).magnitude;
                            if (dist <= 3500f)
                            {
                                // 进入攻击距离，直接发起攻击（之后原版系统会自动管它投弹和返航）
                                wSq.StartAutoAttack(pTarget, pAimDir);
                            }
                            else if (wSq.status == SquadronStatus.Idle || wSq.status == SquadronStatus.Entering)
                            {
                                // 距离太远，先飞向玩家的切入方向
                                Vector3 offset = new Vector3(((squadId % 3) - 1) * 150f, 0, ((squadId % 5) - 2) * 150f);
                                wSq.SetMoveTarget(pTarget.GetWorldCubeCenter() + pAimDir * 3000f + offset);
                            }
                        }
                        // 注意：这里不要覆盖 wSq.NetworkattackMoveTarget，原版 TickAttackInPositioning 会自己算
                    }
                    // 玩家手动攻击水面
                    else if (pSq.isManualDroping)
                    {
                        Vector3 pAimDir = Traverse.Create(pSq).Field("aimDir").GetValue<Vector3>();
                        Vector3 pManualPos = pSq.manualAttackPosition;
                        
                        if (wSq.attackShipTarget != null || (!wSq.IsAttacking() && wSq.manualAttackPosition != pManualPos))
                        {
                            wSq.StartManualAttack(pManualPos, pAimDir);
                        }
                    }
                    // 玩家无操作，伴飞
                    else
                    {
                        if (!wSq.IsAttacking())
                        {
                            Vector3 offset = new Vector3(((squadId % 3) - 1) * 150f, 0, ((squadId % 5) - 2) * 150f);
                            if (wSq.status == SquadronStatus.Idle || wSq.status == SquadronStatus.Entering)
                            {
                                wSq.SetMoveTarget(pSq.transform.position + offset);
                            }
                        }
                        else
                        {
                            // 玩家取消了攻击，但僚机还在攻击，强行打断让它回航
                            wSq.RTB();
                        }
                    }
                }
            }
        }

        private static Ship_Manager FindPlayerShip()
        {
            var mgr = RunTime_Manager.instance;
            if (mgr == null || mgr.ships == null) return null;
            foreach (var s in mgr.ships)
                if (s != null && s.IsPlayer) return s;
            return null;
        }

        private static void Rescan()
        {
            var mgr = RunTime_Manager.instance;
            if (mgr == null || mgr.ships == null) return;
            foreach (var s in mgr.ships) TryAddAsWingman(s);
        }

        private static void TryAddAsWingman(Ship_Manager ship)
        {
            if (ship == null || ship == PlayerShip) return;
            if (IsWingman(ship)) return;
            if (!ship.isAlive) return;
            if (PlayerShip != null && ship.team != PlayerShip.team) return;
            if (!HasWingmanModule(ship)) return;

            var w = new WingmanData
            {
                Ship = ship,
                BearingDeg = Plugin.DefaultBearing.Value,
                Distance = Plugin.DefaultDistance.Value,
            };
            Wingmen.Add(w);
            Plugin.Log.LogInfo($"[Wingman] Registered: {ship.name} (team {ship.team})");
        }

        private static bool HasWingmanModule(Ship_Manager ship)
        {
            if (ship.modules == null) return false;

            var ids = Plugin.WingmanPartIds.Value
                .Split(',')
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();
            if (ids.Length == 0) return false;

            foreach (var m in ship.modules)
            {
                if (m == null || m.gameObject == null) continue;
                string n = m.gameObject.name;
                foreach (var id in ids)
                    if (n.Contains(id)) return true;
            }
            return false;
        }
    }
}