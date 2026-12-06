using System;
using System.Reflection;

namespace NavalSuite
{
    /// <summary>
    /// 启动器注入的 NaSApi.Hooks 钩子总线的插件侧入口。
    /// 「对原游戏的修改」（IL 入口注入）全部发生在启动器里，插件这里只 Register 回调，
    /// 不再自己向游戏方法打 Harmony 补丁。
    /// </summary>
    internal static class CspHooks
    {
        /// <summary>日志前缀。</summary>
        internal const string LogTag = "[钩子] ";

        // 与启动器 CspPatcher 的 HookTargets 表一一对应，改一边必须改另一边。
        /// <summary>战斗画布钩子 ID。</summary>
        internal const int IdBattleCanvas = 1;
        /// <summary>敌舰信息钩子 ID。</summary>
        internal const int IdEnemyInfo = 2;
        /// <summary>战斗状态钩子 ID。</summary>
        internal const int IdBattleStatus = 3;

        private static MethodInfo _register;
        private static bool _tried;

        /// <summary>CSP 钩子是否已注册。</summary>
        internal static bool Ready { get { return _register != null; } }
        /// <summary>已注册的钩子数量。</summary>
        internal static int Registered;
        /// <summary>雷达钩子的调用计数。</summary>
        internal static long RadarTicks;
        /// <summary>敌舰信息钩子的调用计数。</summary>
        internal static long OthershipTicks;
        /// <summary>零件血量钩子的调用计数。</summary>
        internal static long PartHpTicks;

        /// <summary>找到 NaSApi.Hooks 并注册本插件关心的进入点回调；找不到就静默跳过（保持插件可独立运行）。</summary>
        internal static void Init()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                Type hooks = Type.GetType("NaSApi.Hooks, Assembly-CSharp", false);
                if (hooks == null)
                {
                    Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < asms.Length && hooks == null; i++)
                    {
                        Assembly a = asms[i];
                        if (a == null || a.GetName().Name != "Assembly-CSharp") continue;
                        hooks = a.GetType("NaSApi.Hooks", false);
                    }
                }
                if (hooks == null)
                {
                    Log("游戏程序集里没有 NaSApi.Hooks，说明启动器还没开放接口；插件退回自己的 Harmony 路径。");
                    return;
                }
                _register = hooks.GetMethod("Register", BindingFlags.Public | BindingFlags.Static);
                if (_register == null || _register.GetParameters().Length != 2)
                {
                    _register = null;
                    Log("NaSApi.Hooks 里没有 Register(int, Delegate)，跳过。");
                    return;
                }

                // m00189 审计：以前在这里给 1..8 注册 8 个「只计数」的空回调，
                // NaSApi.Hooks.Fire 每次都要 new object[1] + DynamicInvoke，
                // Ship_Manager.Update 每船每帧白付一次。没有真正的消费者就不要注册，
                // 等以后有补丁真的要用进入点再按需 Register。
                Log("启动器进入点钩子已就绪（不再注册空回调，避免每船每帧白付一次委托调用）；" +
                    "现有功能仍走本插件自己的 Harmony 补丁。");
            }
            catch (Exception ex)
            {
                Log("接入钩子失败：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static void Register(int id, Delegate cb)
        {
            try
            {
                _register.Invoke(null, new object[] { id, cb });
                Registered++;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Log("注册钩子 " + id + " 失败：" + inner.GetType().Name + " " + inner.Message + (inner.InnerException != null ? " / " + inner.InnerException.Message : ""));
            }
        }

        // ---- 回调：目前只做计数与首次日志，用来确认「启动器注入的钩子」确实在驱动插件 ----

        private static void OnBattleCanvasUpdate(object self)
        {
            RadarTicks++;
            if (RadarTicks == 1) Log("钩子 1 已触发（UI_BattleCanvas.Update）：战斗 HUD 刷新走启动器注入的入口。");
        }

        private static void OnEnemyInfoUpdate(object self)
        {
            OthershipTicks++;
            if (OthershipTicks == 1) Log("钩子 2 已触发（UI_EnemyInfo.Update）。");
        }

        private static void OnBattleStatusUpdate(object self)
        {
            PartHpTicks++;
            if (PartHpTicks == 1) Log("钩子 3 已触发（UI_BattleStatus.Update）。");
        }

        private static void OnAny(int id, object self)
        {
            if (_diagSeen == null) _diagSeen = new bool[17];
            if (id >= 0 && id < _diagSeen.Length && !_diagSeen[id])
            {
                _diagSeen[id] = true;
                Log("钩子 " + id + " 已触发（" + NameOf(id) + "）。");
            }
        }

        private static string NameOf(int id)
        {
            if (id == 1) return "Camera_Battle.Update";
            if (id == 2) return "UI_BattleCanvas.Update";
            if (id == 3) return "Ship_Manager.Update";
            if (id == 4) return "Camera_Follow.Update";
            return "槽位 " + id;
        }

        private static bool[] _diagSeen;

        private static void Log(string msg)
        {
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
        }
    }
}
