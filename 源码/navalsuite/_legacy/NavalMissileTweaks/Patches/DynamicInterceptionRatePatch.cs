using HarmonyLib;
using Mirror;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>按目标速度动态降低导弹拦截率。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.Launch))]
    internal static class DynamicInterceptionRatePatch
    {
        private const float Mach1 = 340f;

        [HarmonyPostfix]
        static void Postfix(Weapon_GenericMissile weaponCompo, MissileTarget mt)
        {
            if (!Plugin.EnableDynamicInterception.Value) return;
            if (weaponCompo == null) return;
            if (weaponCompo.warhead != Weapon_ASMLauncher.WarheadType.AA) return;
            if (mt.mode != MissileTarget.Mode.FlyObjects) return;

            float targetSpeed = GetFlyObjectSpeed(mt.networkIndex);
            if (targetSpeed <= Mach1) return;

            // factor = (Mach1 / v)^3
            // 1.5M→0.30  2M→0.125  3M→0.037  5M→0.008  10M→0.001
            float ratio = Mach1 / targetSpeed;
            float factor = ratio * ratio * ratio;

            float oldRate = weaponCompo.interceptionRate;
            float newRate = Mathf.Max(Plugin.MinInterceptionRate.Value, oldRate * factor);

            Plugin.Log.LogInfo(
                $"[DynamicIntercept] speed={targetSpeed:F1}m/s " +
                $"({targetSpeed / Mach1:F2}Ma) " +
                $"{oldRate:F1}% → {newRate:F2}% (x{factor:F4})");

            weaponCompo.interceptionRate = newRate;
        }

        private static float GetFlyObjectSpeed(uint netId)
        {
            var go = TryGetSpawned(netId);
            if (go == null) return 0f;
            var fly = go.GetComponent<FlyObjects>();
            return fly != null ? fly.GetSpeed().magnitude : 0f;
        }

        private static GameObject TryGetSpawned(uint netId)
        {
            if (NetworkClient.spawned != null &&
                NetworkClient.spawned.TryGetValue(netId, out var id1) && id1 != null)
                return id1.gameObject;
            if (NetworkServer.spawned != null &&
                NetworkServer.spawned.TryGetValue(netId, out var id2) && id2 != null)
                return id2.gameObject;
            return null;
        }
    }
}