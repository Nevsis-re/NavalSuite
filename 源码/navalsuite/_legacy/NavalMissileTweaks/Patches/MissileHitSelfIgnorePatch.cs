using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>
    /// 保留原版 detectCollisionDelay（≈0.5s），
    /// 只在 Hit 命中"发射者自身"时直接返回，不结算伤害也不销毁导弹。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_GenericMissile), "Hit")]
    internal static class MissileHitSelfIgnorePatch
    {
        [HarmonyPrefix]
        static bool Prefix(Weapon_GenericMissile __instance, RaycastHit hit)
        {
            if (__instance == null) return true;
            if (__instance.warhead == Weapon_ASMLauncher.WarheadType.AA) return true;
            if (__instance.producer == null) return true;
            if (hit.transform == null) return true;

            // 命中自己（发射平台）→ 跳过原方法，导弹继续飞
            var hitShip = hit.transform.GetComponentInParent<Ship_Manager>();
            if (hitShip != null && hitShip == __instance.producer)
            {
                return false;
            }
            return true;
        }
    }
}