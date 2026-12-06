using System;
using System.Reflection;
using HarmonyLib;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// fa18 demo 的「电子战 EW」面板是 IMGUI 画的（不是 uGUI Canvas），
    /// 由 PartMissileLockSystem.OnGUI 绘制。这里在它画之前拦一下，
    /// 交给本插件统一的「信息链 · FA18」面板显示（m19680）。
    /// </summary>
    [HarmonyPatch]
    internal static class Fa18EwHudPatch
    {
        private const string LogTag = "[信息链] ";
        private static bool _logged;

        /// <summary>是否隐藏原版 EW 面板。</summary>
        internal static bool Hide = true;

        private static MethodBase TargetMethod()
        {
            try
            {
                Type ty = GameCompat.FindType("PartMissileLockSystem");
                if (ty == null)
                {
                    Log("没找到 PartMissileLockSystem 类型，跳过 EW 面板接管");
                    return null;
                }
                MethodBase m = AccessTools.Method(ty, "OnGUI");
                Log(m == null ? "PartMissileLockSystem 上没有 OnGUI" : "准备接管 PartMissileLockSystem.OnGUI 的绘制");
                return m;
            }
            catch (Exception ex)
            {
                Log("解析 PartMissileLockSystem.OnGUI 失败: " + ex.Message);
                return null;
            }
        }

        private static bool Prefix()
        {
            if (!Hide) return true;
            if (!_logged)
            {
                _logged = true;
                Log("已接管 fa18 的电子战面板：改用本插件统一的「信息链 · FA18」显示（原 EW 面板不再绘制）");
            }
            return false;
        }

        private static void Log(string msg)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
            }
            catch { }
        }
    }
}
