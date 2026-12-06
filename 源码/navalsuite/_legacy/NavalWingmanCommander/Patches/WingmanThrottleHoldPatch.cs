using HarmonyLib;
using UnityEngine;

namespace NavalWingmanCommander.Patches
{
    /// <summary>
    /// 完全接管僚机油门：按到编队点的距离计算目标油门，平滑过渡。
    /// 距离 > 1500m → 全速
    /// 500~1500m    → 线性下降
    /// 150~500m     → 低速 15%
    /// < 150m       → 停
    /// 玩家自己的船不受影响。
    /// </summary>
    [HarmonyPatch(typeof(Ship_Manager), "UpdateThruster")]
    internal static class WingmanThrottleHoldPatch
    {
        [HarmonyPrefix]
        static bool Prefix(Ship_Manager __instance)
        {
            var w = WingmanManager.GetWingman(__instance);
            if (w == null) return true;             // 非僚机 → 原逻辑
            if (!w.Enabled) return true;

            // 玩家没给编队点 → 用原逻辑
            Vector3 target = __instance.autoPilotTarget;
            if (target == Vector3.zero) return true;

            Vector3 a = new Vector3(__instance.transform.position.x, 0f, __instance.transform.position.z);
            Vector3 b = new Vector3(target.x, 0f, target.z);
            float dist = Vector3.Distance(a, b);

            float desiredThrottle;
            if (dist > 1500f)       desiredThrottle = 1.00f;
            else if (dist > 500f)   desiredThrottle = Mathf.Lerp(0.15f, 1.00f, (dist - 500f) / 1000f);
            else if (dist > 150f)   desiredThrottle = 0.15f;
            else                    desiredThrottle = 0f;

            // 平滑过渡到目标油门
            float cur = __instance.gearIndex;
            float step = 1.5f / Mathf.Max(0.1f, __instance.shipEngineFullTime) * Time.fixedDeltaTime;
            float next = Mathf.MoveTowards(cur, desiredThrottle, step);

            __instance.Thruster(next);

            // 靠得足够近就标记 Arrived（UI 显示用）
            w.Arrived = dist < 150f;

            return false;   // 跳过原 UpdateThruster
        }
    }
}