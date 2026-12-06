using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// 让指定轰炸机具备远距离投放能力（进入 AttackRadius 就投弹，不再需要飞到目标头顶）。
    /// </summary>
    [HarmonyPatch(typeof(Squadron), "TickAttackDeploying")]
    internal static class Squadron_TickAttackDeploying_RemoteBomber_Patch
    {
        private static readonly HashSet<string> RemoteBomberIds = new HashSet<string>
        {
            "693", "1477"
        };

        private static readonly MethodInfo _delayReturningMethod =
            AccessTools.Method(typeof(Squadron), "DelayReturning");

        [HarmonyPostfix]
        static void Postfix(Squadron __instance)
        {
            if (__instance == null) return;
            if (__instance.squadronType != Aircraft_Rts.AircraftType.Bomber) return;
            if (__instance.deployDelayed) return;
            if (!__instance.IsAttacking()) return;

            var planes = __instance.planeList;
            if (planes == null || planes.Count == 0) return;
            var first = planes[0];
            if (first == null) return;
            var pa = first.GetComponent<PartAttribute>();
            if (pa == null || !RemoteBomberIds.Contains(pa.Id)) return;

            Vector3 targetPos;
            if (__instance.attackShipTarget != null)
                targetPos = __instance.attackShipTarget.GetWorldCubeCenter();
            else
                targetPos = __instance.manualAttackPosition;
            targetPos.y = 0f;

            Vector3 myPos = __instance.transform.position;
            myPos.y = 0f;

            float radius = __instance.BuffedStats.AttackRadius;
            float distSqr = (targetPos - myPos).sqrMagnitude;
            Plugin.Log.LogInfo($"[RemoteBomber] {pa.Id} distSqr={distSqr:F0} radius²={(radius*radius):F0}");

            if (distSqr <= radius * radius)
            {
                __instance.deployDelayed = true;
                if (!__instance.weaponFired)
                    __instance.ReleaseWeapon();

                if (_delayReturningMethod != null)
                {
                    var routine = (IEnumerator)_delayReturningMethod.Invoke(__instance, null);
                    __instance.StartCoroutine(routine);
                }
            }
        }
    }
}