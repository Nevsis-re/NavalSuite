using System;
using System.Collections.Generic;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// AAM 多目标齐射（m02059）。
    ///
    /// 现状（对比 fa18 demo 原版行为）：demo 的 <c>PartAircraftAamRunner.Update</c> 每个波次只让
    /// 一架飞机打 **一枚** 弹（<c>int num3 = 1;</c>），目标靠 <c>TargetCursor</c> 轮询；也就是
    /// 「一波一枚、逐波换目标」，从来没有「同一时刻向多个不同目标各打一枚」。
    ///
    /// 这里在插件侧补上这一段：当 demo 的计数器到点（<c>state.NextWave</c>）时，插件自己去雷达表
    /// 里挑最多 <see cref="MaxTargets"/> 个**互不相同**的目标，用 demo 自己的
    /// <c>PartAircraftAamRunner.LaunchAam(target, distance, secondary)</c> 逐目标各发
    /// <see cref="RoundsPerTarget"/> 枚（走 demo 的模型 / 制导 / 命中判定，不另造直线弹），
    /// 再把 demo 的 <c>NextWave</c> 推后，避免它同一波再补一发。
    ///
    /// 弹药计数沿用 demo 的中队状态（Primary/Secondary/Ammo），所以 HUD 与「打空返航」逻辑一致。
    /// 配置在 <c>aircraft.txt</c> 的 <c>aam.*</c>（见 <see cref="Reload"/>）。
    /// </summary>
    internal static class AamSalvo
    {
        /// <summary>是否启用空空导弹齐射。</summary>
        internal static bool Enabled = true;
        /// <summary>一波最多攻击几个目标。</summary>
        internal static int MaxTargets = 3;          // 一波最多打几个不同目标
        /// <summary>每个目标发射几枚。</summary>
        internal static int RoundsPerTarget = 1;     // 每个目标几枚
        /// <summary>最近发射距离（米）。</summary>
        internal static float MinMeters = 2000f;     // 太近不打（避免掠过目标）
        /// <summary>机头前方允许的最大角度。</summary>
        internal static float MaxAngle = 60f;        // 机头前方 ±60°
        /// <summary>齐射间隔，0 表示用原版值。</summary>
        internal static float Interval = 0f;         // 0 = 用 proxy 的 aamWaveInterval

        private static readonly List<Component> _targets = new List<Component>(16);
        private static readonly Dictionary<int, float> _lastSalvo = new Dictionary<int, float>();
        private static float _nextScan;
        private static float _lastLog = -10f;
        private static int _salvoCount;
        private static int _missileCount;

        /// <summary>读取齐射配置。</summary>
        internal static void Reload()
        {
            CfgTable t = AirPlusModule.Aircraft;
            if (t == null) return;
            Enabled = t.GetBool("aam", "salvoEnabled", true);
            MaxTargets = Mathf.Clamp(t.GetInt("aam", "salvoTargets", 3), 1, 12);
            RoundsPerTarget = Mathf.Clamp(t.GetInt("aam", "salvoRounds", 1), 1, 4);
            MinMeters = Mathf.Max(0f, t.GetFloat("aam", "salvoMinMeters", 2000f));
            MaxAngle = Mathf.Clamp(t.GetFloat("aam", "salvoMaxAngle", 60f), 5f, 180f);
            Interval = Mathf.Clamp(t.GetFloat("aam", "salvoInterval", 0f), 0f, 120f);
        }

        /// <summary>定时扫描并执行齐射。</summary>
        internal static void Tick()
        {
            if (!Enabled) return;
            if (!Fa18Adapter.AamSalvoAvailable) return;

            float now = Time.time;
            if (now < _nextScan) return;
            _nextScan = now + 0.2f;

            RunTime_Manager rt = RunTime_Manager.instance;
            if (rt == null || rt.ships == null || rt.ships.Count == 0) return;

            int playerTeam = 0;
            try { playerTeam = rt.GetPlayerTeam(); } catch (Exception) { }

            for (int si = 0; si < rt.ships.Count; si++)
            {
                Ship_Manager ship = rt.ships[si];
                if (ship == null || !ship.isAlive || ship.team != playerTeam) continue;
                List<Squadron> squadrons = ship.squadronList;
                if (squadrons == null) continue;

                for (int qi = 0; qi < squadrons.Count; qi++)
                {
                    try { TrySalvo(squadrons[qi], ship, now); }
                    catch (Exception ex) { Fa18Adapter_WarnOnce("AAM 齐射异常: " + ex.Message); }
                }
            }

            if (_salvoCount > 0 && now - _lastLog > 60f)
            {
                _lastLog = now;
                if (Suite.Log != null)
                    Suite.Log.LogInfo("[AAM] 多目标齐射累计 " + _salvoCount + " 波、" + _missileCount + " 枚（最多 "
                                      + MaxTargets + " 个目标 × " + RoundsPerTarget + " 枚）");
            }
        }

        private static bool _warned;

        private static void Fa18Adapter_WarnOnce(string msg)
        {
            if (_warned) return;
            _warned = true;
            if (Suite.Log != null) Suite.Log.LogWarning("[AAM] " + msg);
        }

        private static void TrySalvo(Squadron sq, Ship_Manager owner, float now)
        {
            if (sq == null) return;
            List<Aircraft_Rts> planes = sq.planeList;
            if (planes == null || planes.Count == 0) return;

            float launchReadyAt;
            if (!Fa18Adapter.AamReadyOf(sq, out launchReadyAt)) return;   // 没起飞 / demo 还没初始化
            if (now < launchReadyAt) return;
            if (Fa18Adapter.AamAmmoOf(sq) <= 0) return;

            float nextWave = Fa18Adapter.AamNextWaveOf(sq);
            if (nextWave > 0f && now < nextWave) return;                  // 等这一波到点

            float interval = Interval > 0f ? Interval : 2f;
            int key = sq.GetInstanceID();
            float last;
            if (_lastSalvo.TryGetValue(key, out last) && now - last < Mathf.Max(0.5f, interval * 0.5f)) return;

            Aircraft_Rts from = null;
            for (int i = 0; i < planes.Count; i++)
            {
                if (planes[i] == null) continue;
                from = planes[i];
                break;
            }
            if (from == null) return;

            float range = Fa18Adapter.AamRangeOf(from);
            if (range <= 0f) range = 60000f;

            int found = Fa18Adapter.CollectAamTargets(owner, range, MinMeters, MaxAngle, from, _targets);
            if (found <= 0) return;

            int targetCount = Mathf.Min(MaxTargets, found);
            int fired = 0;
            int planeCursor = 0;

            for (int ti = 0; ti < targetCount; ti++)
            {
                Component target = _targets[ti];
                if (target == null) continue;
                for (int r = 0; r < RoundsPerTarget; r++)
                {
                    if (Fa18Adapter.AamAmmoOf(sq) <= 0) break;

                    Aircraft_Rts plane = null;
                    for (int attempt = 0; attempt < planes.Count; attempt++)
                    {
                        Aircraft_Rts candidate = planes[planeCursor % planes.Count];
                        planeCursor++;
                        if (candidate != null && candidate.isAlive) { plane = candidate; break; }
                    }
                    if (plane == null) break;

                    string how;
                    if (!Fa18Adapter.LaunchAamAt(plane, target, false, out how)) continue;
                    Fa18Adapter.ConsumeAam(sq, 1);
                    fired++;
                }
            }

            if (fired <= 0) return;

            _lastSalvo[key] = now;
            Fa18Adapter.SetAamNextWave(sq, now + interval);

            _salvoCount++;
            _missileCount += fired;
            _lastLog = now;
            if (Suite.Log != null)
                Suite.Log.LogInfo("[AAM] 多目标齐射：向 " + targetCount + " 个目标发射 " + fired + " 枚，剩余 "
                                  + Fa18Adapter.AamAmmoOf(sq) + " 枚（" + DescribeTargets(targetCount) + "）");
        }

        private static string DescribeTargets(int count)
        {
            if (count <= 0) return "无目标";
            string text = "";
            for (int i = 0; i < _targets.Count && i < count; i++)
            {
                Component c = _targets[i];
                if (c == null) continue;
                if (text.Length > 0) text += "、";
                Ship_Manager s = c as Ship_Manager;
                if (s == null) s = c.GetComponentInParent<Ship_Manager>();
                if (s != null) text += (s.team == 0 ? "敌 " : "方 ") + SafeName(s);
                else text += c.name;
            }
            return text.Length == 0 ? "无目标" : text;
        }

        private static string SafeName(Ship_Manager s)
        {
            try
            {
                if (!string.IsNullOrEmpty(s.networkShipName)) return s.networkShipName;
            }
            catch (Exception) { }
            return s.gameObject != null ? s.gameObject.name : "?";
        }
    }
}
