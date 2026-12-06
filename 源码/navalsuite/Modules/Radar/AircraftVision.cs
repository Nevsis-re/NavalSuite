using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NavalSuite.Modules.Radar;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 让“飞行中队”也遵守可见性规则：
    ///   1) 中队指挥 AI（SquadronCommandAI）只把“本方看得到”的敌舰当成编队目标；
    ///   2) 攻击机拿到的目标若已经不可见，就当没有目标（回巡逻位，而不是继续扑过去）；
    ///   3) 战斗机只会去拦截“本方看得到”的敌机编队。
    /// 玩家的侦察机前出会把视野推过去，所以这套规则对玩家同样有利。
    /// </summary>
    internal static class AircraftVision
    {
        private static bool Active()
        {
            return Vision.Enabled && Vision.AffectsAI;
        }

        private static bool ShipVisible(int team, Ship_Manager ship)
        {
            if (ship == null) return false;
            if (!Active()) return true;
            try { return Vision.IsPosSpotted(team, ship.GetWorldCubeCenter(), false); }
            catch { return true; }
        }

        private static bool SquadronVisible(int team, Squadron sq)
        {
            if (sq == null) return false;
            if (!Active()) return true;
            try { return Vision.IsPosSpotted(team, sq.transform.position, true); }
            catch { return true; }
        }

        /// <summary>中队指挥 AI 选完目标后，把看不见的从候选池里剔掉（下一帧会重新挑最近的可见目标）。</summary>
        [HarmonyPatch(typeof(SquadronCommandAI), "UpdateShipTargets")]
        internal static class SquadronCommandTargetsPatch
        {
            private static void Postfix(SquadronCommandAI __instance,
                                        List<Ship_Manager> ___enemyShips,
                                        Dictionary<AircraftSpawnPoint, Ship_Manager> ___attackTargetOverSpawnPoint,
                                        ISquadronOwner ___squadronOwner,
                                        ref Ship_Manager ___nearestEnemyFromOwner)
            {
                if (!Active() || ___squadronOwner == null || ___enemyShips == null) return;

                try
                {
                    int team = ___squadronOwner.Team;

                    for (int i = ___enemyShips.Count - 1; i >= 0; i--)
                    {
                        if (!ShipVisible(team, ___enemyShips[i])) ___enemyShips.RemoveAt(i);
                    }

                    if (___attackTargetOverSpawnPoint != null && ___attackTargetOverSpawnPoint.Count > 0)
                    {
                        List<AircraftSpawnPoint> stale = null;
                        foreach (var kv in ___attackTargetOverSpawnPoint)
                        {
                            if (!ShipVisible(team, kv.Value))
                            {
                                if (stale == null) stale = new List<AircraftSpawnPoint>();
                                stale.Add(kv.Key);
                            }
                        }
                        if (stale != null)
                        {
                            for (int i = 0; i < stale.Count; i++) ___attackTargetOverSpawnPoint.Remove(stale[i]);
                        }
                    }

                    if (___nearestEnemyFromOwner != null && !ShipVisible(team, ___nearestEnemyFromOwner))
                    {
                        ___nearestEnemyFromOwner = null;
                    }
                }
                catch (Exception ex)
                {
                    if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 中队目标过滤异常: " + ex.Message);
                }
            }
        }

        /// <summary>攻击机：目标已经看不见了就当没目标。</summary>
        [HarmonyPatch(typeof(SquadronAIHelper), "TickDefaultAttackerAI",
            new Type[] { typeof(Squadron), typeof(Ship_Manager) })]
        /// <summary>飞机攻击前校验目标是否处于视野内。</summary>
        internal static class AttackerVisionPatch
        {
            private static void Prefix(Squadron squadron, ref Ship_Manager attackTarget)
            {
                if (attackTarget == null || !Active()) return;
                try
                {
                    if (!Vision.IsPosSpotted(squadron.team, attackTarget.GetWorldCubeCenter(), false)) attackTarget = null;
                }
                catch { }
            }
        }

        /// <summary>
        /// 战斗机：原版按列表顺序随手挑一个敌方编队去拦截。
        /// 这里替换成“只在看得到的敌方编队里挑”，保持原版的挑选顺序与状态判断。
        /// </summary>
        [HarmonyPatch(typeof(SquadronAIHelper), "TickDefaultFighterAI")]
        internal static class FighterVisionPatch
        {
            private static bool Prefix(IEnumerable<Squadron> fighterSquadrons, int team, Action<Squadron> defaultSquadronAction)
            {
                if (!Active()) return true;

                try
                {
                    RunTime_Manager mgr = RunTime_Manager.instance;
                    if (mgr == null || mgr.squadrons == null) return true;

                    List<Squadron> enemies = new List<Squadron>();
                    List<Squadron> all = mgr.squadrons;
                    for (int i = 0; i < all.Count; i++)
                    {
                        Squadron s = all[i];
                        if (s == null || s.team == team) continue;
                        if (!SquadronVisible(team, s)) continue;
                        enemies.Add(s);
                    }

                    List<Squadron> fighterTargets = enemies.Where(s => s.squadronType == Aircraft_Rts.AircraftType.Fighter).ToList();
                    List<Squadron> otherTargets = enemies.Where(s => s.squadronType != Aircraft_Rts.AircraftType.Fighter).ToList();
                    int fi = 0, oi = 0;

                    if (fighterSquadrons != null)
                    {
                        foreach (Squadron mine in fighterSquadrons)
                        {
                            if (mine == null) continue;
                            if (mine.status == SquadronStatus.AirCombat) continue;

                            if (mine.airCombatAmmo == 0)
                            {
                                mine.RTB();
                                continue;
                            }

                            Squadron pick = null;
                            while (fi < fighterTargets.Count)
                            {
                                Squadron cand = fighterTargets[fi++];
                                if (cand != null && cand.status != SquadronStatus.EscapingAirCombat) { pick = cand; break; }
                            }
                            if (pick == null && oi < otherTargets.Count) pick = otherTargets[oi++];

                            if (pick != null)
                            {
                                mine.InterceptAirTarget(pick);
                            }
                            else if (defaultSquadronAction != null)
                            {
                                defaultSquadronAction(mine);
                            }
                        }
                    }
                    return false;
                }
                catch (Exception ex)
                {
                    if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 战斗机目标过滤异常，交回原版: " + ex.Message);
                    return true;
                }
            }
        }
    }
}
