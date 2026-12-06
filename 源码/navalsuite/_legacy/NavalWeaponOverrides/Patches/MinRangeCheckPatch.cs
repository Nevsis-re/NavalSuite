using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>
    /// 发射前检查目标距离是否小于 minRange。
    /// 小于 → 拒绝发射（模拟"近距离盲区"）。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.TubeLaunchClient))]
    internal static class MinRangeCheckPatch
    {
        [HarmonyPrefix]
        static bool Prefix(Weapon_ASMLauncher __instance, out bool __result)
        {
            __result = false;
            if (__instance == null) return true;

            var e = WeaponOverrideManager.FindMatch(__instance.gameObject);
            if (e == null || !e.MinRange.HasValue) return true;
            float minRangeMeters = e.MinRange.Value;
            if (minRangeMeters <= 0f) return true;

            // 找目标位置
            Vector3 tgtPos;
            if (__instance.targetTransform != null)
                tgtPos = __instance.targetTransform.position;
            else if (__instance.targetShip != null)
                tgtPos = __instance.targetShip.GetWorldCubeCenter();
            else if (__instance.moduleOwner != null && __instance.moduleOwner.lockShip != null)
                tgtPos = __instance.moduleOwner.lockShip.GetWorldCubeCenter();
            else
                return true;   // 无目标 → 交回原方法

            float distMeters =
                Vector3.Distance(__instance.transform.position, tgtPos) * Game.DISTANCE_RATIO;

            if (distMeters < minRangeMeters)
            {
                Plugin.Log.LogInfo(
                    $"[WeaponOverride] '{__instance.gameObject.name}' minRange abort: " +
                    $"dist={distMeters:F0}m < {minRangeMeters:F0}m");
                return false;   // 拒绝发射
            }
            return true;
        }
    }
}