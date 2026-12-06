using System;
using System.Reflection;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 物理开销调参（m24730，实测 FixedUpdate 占整帧 ~8.6ms，是最大单项）。
    ///
    /// 帧分解实测（1080p，Nanchang vs CVN-81）：
    ///   25ms 帧 = Fixed 8.6 + Update 8.0 + Late 1.5 + 渲染 6.9
    /// 物理占三分之一，而游戏本身没有显式设置 fixedDeltaTime / 求解器迭代次数，
    /// 全是 Unity 默认值（0.02s 固定步长、6 次位置迭代、1 次速度迭代）。
    ///
    /// 这里只在「战斗场景且已生成舰船」时改，回船坞/主菜单自动还原，避免影响建造手感：
    ///   physics.fixedHz                 固定步长频率，默认 50（原版）；40 = 每步 25ms；30 = 33.3ms
    ///   physics.fixedHzInBattleOnly     1 = 只在战斗里改（默认），0 = 全局
    ///   physics.solverIterations        位置迭代次数，0 = 不改（原版 6）；建议 4
    ///   physics.solverVelocityIterations 速度迭代次数，0 = 不改（原版 1）
    ///   physics.reportBuoyancy          1 = 每 5 秒打一行浮力耗时（默认 1）
    ///
    /// 数值来源：world.txt 的 physics.* 字段。改完 F5 热重载即可，无需重进战斗。
    /// </summary>
    internal static class PhysicsTuning
    {
        /// <summary>日志前缀。</summary>
        internal const string LogTag = "[物理] ";
        /// <summary>是否启用物理调优。</summary>
        internal static bool Enabled = true;

        private static bool _loaded;
        private static int _fixedHz = 50;
        private static bool _battleOnly = true;
        private static int _solverIterations;
        private static int _solverVelocityIterations;
        private static bool _reportBuoyancy = true;

        private static bool _snapTaken;
        private static float _snapFixedDelta = 0.02f;
        private static int _snapSolver = -1;
        private static int _snapVelocity = -1;
        private static int _snapMaxDelta = -1;

        private static bool _applied;
        private static float _nextCheck;
        private static float _nextReport;

        private static FieldInfo _buoyancyTotalField;
        private static FieldInfo _buoyancyOwnField;
        private static bool _fieldTried;
        private static float _buoySum;
        private static float _buoyPeak;
        private static int _buoySamples;

        /// <summary>F5 热重载：重新读表，并强制下一 Tick 重新套用（求解器迭代次数要重设一次）。</summary>
        internal static void Reload()
        {
            _loaded = false;
            _applied = false;
            _fieldTried = false;
            _buoySum = 0f;
            _buoyPeak = 0f;
            _buoySamples = 0;
        }

        /// <summary>每秒检查并应用物理参数。</summary>
        internal static void Tick()
        {
            if (!Enabled) return;
            try
            {
                if (!_loaded) Load();
                if (Time.unscaledTime < _nextCheck) return;
                _nextCheck = Time.unscaledTime + 1f;

                bool battle = NightDimmer.InBattle();
                bool want = !_battleOnly || battle;

                if (want && NeedsApply()) Apply(battle);
                else if (!want && _applied) Restore();

                if (_reportBuoyancy && _applied && Time.unscaledTime >= _nextReport) ReportBuoyancy();
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "调参失败：" + ex.Message);
                Enabled = false;
            }
        }

        private static void Load()
        {
            _loaded = true;
            try
            {
                CfgTable t = Tables.Get(Tables.World);
                _fixedHz = t.GetInt("physics", "fixedHz", 50);
                _battleOnly = t.GetBool("physics", "fixedHzInBattleOnly", true);
                _solverIterations = t.GetInt("physics", "solverIterations", 0);
                _solverVelocityIterations = t.GetInt("physics", "solverVelocityIterations", 0);
                _reportBuoyancy = t.GetBool("physics", "reportBuoyancy", true);
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "读 world.txt 失败，用默认值：" + ex.Message);
            }
            _fixedHz = Mathf.Clamp(_fixedHz, 20, 120);
            _solverIterations = Mathf.Clamp(_solverIterations, 0, 20);
            _solverVelocityIterations = Mathf.Clamp(_solverVelocityIterations, 0, 10);
        }

        private static bool NeedsApply()
        {
            if (!_applied) return true;
            float hz = _fixedHz;
            return Mathf.Abs(Time.fixedDeltaTime - 1f / hz) > 0.0005f;
        }

        private static void Apply(bool battle)
        {
            if (!_snapTaken)
            {
                _snapTaken = true;
                _snapFixedDelta = Time.fixedDeltaTime;
                _snapSolver = Physics.defaultSolverIterations;
                _snapVelocity = Physics.defaultSolverVelocityIterations;
                _snapMaxDelta = (int)Time.maximumDeltaTime;
            }

            Time.fixedDeltaTime = 1f / (float)_fixedHz;
            if (_solverIterations > 0) Physics.defaultSolverIterations = _solverIterations;
            if (_solverVelocityIterations > 0) Physics.defaultSolverVelocityIterations = _solverVelocityIterations;

            _applied = true;
            _nextReport = Time.unscaledTime + 5f;
            if (Suite.Log != null)
            {
                int solver = _solverIterations > 0 ? _solverIterations : Physics.defaultSolverIterations;
                int vel = _solverVelocityIterations > 0 ? _solverVelocityIterations : Physics.defaultSolverVelocityIterations;
                Suite.Log.LogInfo(LogTag + "固定步长 " + (1000f / _fixedHz).ToString("0.0") + "ms(" + _fixedHz + "Hz)"
                    + " 求解 " + solver + "/" + vel
                    + "（原 " + (_snapFixedDelta * 1000f).ToString("0.0") + "ms / " + _snapSolver + "/" + _snapVelocity + "）"
                    + (battle ? " · 战斗中" : " · 全局"));
            }
        }

        private static void Restore()
        {
            if (!_snapTaken) { _applied = false; return; }
            Time.fixedDeltaTime = _snapFixedDelta;
            if (_solverIterations > 0 && _snapSolver > 0) Physics.defaultSolverIterations = _snapSolver;
            if (_solverVelocityIterations > 0 && _snapVelocity > 0) Physics.defaultSolverVelocityIterations = _snapVelocity;
            _applied = false;
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + "已还原原版物理设置。");
        }

        /// <summary>
        /// 游戏自己在 Ship_Manager 上维护浮力帧时间统计（buoyancyAllShipsFrameMs），
        /// 直接读它就能把「物理 8.6ms」再拆成「浮力计算」与「刚体求解」两部分。
        /// 字段在 Assembly-CSharp 里，反射缓存一次。
        /// </summary>
        private static void ReportBuoyancy()
        {
            _nextReport = Time.unscaledTime + 5f;
            if (!_fieldTried) ResolveFields();
            if (_buoyancyTotalField == null) return;

            try
            {
                var ships = RunTime_Manager.instance != null ? RunTime_Manager.instance.ships : null;
                if (ships == null || ships.Count == 0) return;
                float total = 0f;
                for (int i = 0; i < ships.Count; i++)
                {
                    var s = ships[i];
                    if (s == null) continue;
                    object own = _buoyancyOwnField != null ? _buoyancyOwnField.GetValue(s) : null;
                    object all = _buoyancyTotalField.GetValue(s);
                    float v = total;
                    if (own is float) v = (float)own;
                    else if (all is float) v = (float)all;
                    total += v;
                }
                _buoySum += total;
                if (total > _buoyPeak) _buoyPeak = total;
                _buoySamples++;
                if (_buoySamples < 5) return;
                if (Suite.Log != null)
                {
                    Suite.Log.LogInfo(LogTag + "浮力计算 " + (_buoySum / _buoySamples).ToString("0.00")
                        + " ms/帧（峰值 " + _buoyPeak.ToString("0.00") + "，船 " + ships.Count + "）");
                }
                _buoySum = 0f;
                _buoyPeak = 0f;
                _buoySamples = 0;
            }
            catch (Exception) { _buoyancyTotalField = null; }
        }

        private static void ResolveFields()
        {
            _fieldTried = true;
            try
            {
                Type t = typeof(Ship_Manager);
                _buoyancyTotalField = t.GetField("buoyancyAllShipsFrameMs", BindingFlags.Public | BindingFlags.Instance);
                _buoyancyOwnField = t.GetField("buoyancyFrameMs", BindingFlags.Public | BindingFlags.Instance);
            }
            catch { _buoyancyTotalField = null; }
        }
    }
}
