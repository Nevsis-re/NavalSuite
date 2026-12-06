using System.Collections;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>按配置改写防空扫描循环的间隔。</summary>
    [HarmonyPatch(typeof(OtherWeapon_Manager), "CororAntiFlyObject")]
    internal static class AntiFlyObjectFrequencyPatch
    {
        [HarmonyPrefix]
        static bool Prefix(OtherWeapon_Manager __instance, ref IEnumerator __result)
        {
            // 配置等于 1.0 → 保持原版，不动
            if (Mathf.Approximately(Plugin.AntiFlyObjectInterval.Value, 1.0f))
                return true;

            __result = FastLoop(__instance);
            return false;
        }

        private static IEnumerator FastLoop(OtherWeapon_Manager mgr)
        {
            var interval = Mathf.Max(0.05f, Plugin.AntiFlyObjectInterval.Value);
            var wait = new WaitForSeconds(interval);
            var updateMethod = AccessTools.Method(
                typeof(OtherWeapon_Manager), "AntiFlyObjectUpdate");

            while (mgr.shipManager != null && mgr.shipManager.isAlive)
            {
                yield return wait;
                if (mgr.shipManager == null || !mgr.shipManager.isAlive) yield break;
                updateMethod.Invoke(mgr, null);
            }
        }
    }
}