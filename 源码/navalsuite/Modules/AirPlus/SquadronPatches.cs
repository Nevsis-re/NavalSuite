using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 远程轰炸机：693 / 1477 不再飞到 100 米内才投弹，而是在攻击半径边缘就投放。
    /// 目标 ID 来自 aircraft 表的 global.remoteBomberIds，不再靠“伤害等于 500 且是 SAP”猜。
    /// </summary>
    [HarmonyPatch(typeof(Squadron), "TickAttackDeploying")]
    internal static class SquadronRemoteBomberPatch
    {
        private static readonly MethodInfo DelayReturningMethod = AccessTools.Method(typeof(Squadron), "DelayReturning");

        [HarmonyPostfix]
        private static void Postfix(Squadron __instance)
        {
            try
            {
                if (__instance == null) return;
                if (AirPlusSettings.RemoteBomberIds.Count == 0) return;
                if (__instance.squadronType != Aircraft_Rts.AircraftType.Bomber) return;
                if (__instance.deployDelayed || __instance.weaponFired) return;
                if (!__instance.IsAttacking()) return;

                var planes = __instance.planeList;
                if (planes == null || planes.Count == 0) return;

                var first = planes[0];
                if (first == null) return;
                var part = first.GetComponent<PartAttribute>();
                if (part == null) return;
                if (!AirPlusSettings.IsRemoteBomber(part)) return;

                var target = __instance.attackShipTarget != null
                    ? __instance.attackShipTarget.GetWorldCubeCenter()
                    : __instance.manualAttackPosition;
                target.y = 0f;

                var self = __instance.transform.position;
                self.y = 0f;

                var radius = __instance.BuffedStats.AttackRadius;

                // aircraft.<ID>.releaseDistance 优先：按零件 ID 指定投放距离（米）
                float releaseMeters = AirPlusSettings.ReleaseDistanceOf(part);
                if (releaseMeters > 0f)
                {
                    radius = releaseMeters / Mathf.Max(0.0001f, Game.DISTANCE_RATIO);
                }

                var sqrDistance = (self - target).sqrMagnitude;
                if (sqrDistance > radius * radius) return;

                __instance.deployDelayed = true;
                if (!__instance.weaponFired) __instance.ReleaseWeapon();

                if (DelayReturningMethod != null)
                {
                    var routine = DelayReturningMethod.Invoke(__instance, null) as IEnumerator;
                    if (routine != null) __instance.StartCoroutine(routine);
                }
                else
                {
                    Suite.Log.LogWarning("[AirPlus] 找不到 Squadron.DelayReturning，远程轰炸机投放后不会自动返航");
                }

                Suite.Log.LogInfo("[AirPlus] 远程轰炸机 " + part.Id + "：距离²=" + sqrDistance + "，半径²=" + (radius * radius));
            }
            catch (Exception e)
            {
                Suite.Log.LogError("[AirPlus] 远程轰炸机补丁异常（已忽略）: " + e);
            }
        }
    }

    /// <summary>
    /// 编队容量：原版会按队形可用槽位数做上限，这里改成
    /// “机种基础容量 + perk 修正”，和旧插件一致。开关在 world.global.squadronCapacityUnclamp。
    /// </summary>
    [HarmonyPatch(typeof(Squadron), nameof(Squadron.GetCapacity))]
    internal static class SquadronCapacityPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft_Rts.AircraftType squadronType, int modifier, ref int __result)
        {
            if (!AirPlusSettings.SquadronCapacityUnclamp) return;
            __result = Math.Max(1, Squadron.GetTypeCapacity(squadronType) + modifier);
        }
    }

    /// <summary>
    /// 队形槽位溢出：原版 GetPosition 越界会返回零向量导致飞机全部挤到原点，
    /// 这里按旧插件公式往后排（每排 X 方向 ±间距，Z 方向后退）。
    /// 间距在 world 表：global.formationSpacingX / global.formationSpacingZ。
    /// </summary>
    [HarmonyPatch(typeof(SquadronFormation), nameof(SquadronFormation.GetPosition))]
    internal static class SquadronFormationOverflowPatch
    {
        // GetPosition 是编队每帧、每架飞机都要调一次的热点方法。
        // 原来每次调用都做一遍反射（GetField + GetValue），四倍速下 FixedUpdate 次数翻四倍，
        // 光这里就能吃掉可观的主线程时间 —— 所以把队形槽位表缓存下来。
        private static readonly Dictionary<SquadronFormation.Type, Vector3[]> SlotCache =
            new Dictionary<SquadronFormation.Type, Vector3[]>();

        private static Vector3[] SlotsOf(SquadronFormation.Type type)
        {
            Vector3[] cached;
            if (SlotCache.TryGetValue(type, out cached)) return cached;

            var field = FieldRef.Find(typeof(SquadronFormation), "formationMap");
            var map = field == null ? null : field.GetValue(null) as IDictionary;
            if (map == null) return null;   // 队形表还没初始化 → 不缓存，下次再试

            Vector3[] slots = null;
            if (map.Contains(type))
            {
                var data = map[type];
                var slotsField = data == null
                    ? null
                    : data.GetType().GetField("Slots", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                slots = slotsField == null ? null : slotsField.GetValue(data) as Vector3[];
            }

            if (slots == null) slots = new Vector3[0];   // 该队形没有槽位 → 缓存空数组，避免反复反射
            SlotCache[type] = slots;
            return slots;
        }

        [HarmonyPrefix]
        private static bool Prefix(SquadronFormation.Type type, int index, ref Vector3 __result)
        {
            try
            {
                Vector3[] slots = SlotsOf(type);
                if (slots == null) return true;   // 读不到队形表 → 交回原版，绝不把飞机全堆到原点
                if (slots.Length == 0 || index < 0)
                {
                    __result = Vector3.zero;
                    return false;
                }

                if (index < slots.Length)
                {
                    __result = slots[index];
                    return false;
                }

                var last = slots[slots.Length - 1];
                var overflow = index - slots.Length + 1;
                var row = (overflow + 1) / 2;
                var side = (overflow % 2 == 1) ? -1f : 1f;

                __result = new Vector3(
                    side * (Mathf.Abs(last.x) + AirPlusSettings.FormationSpacingX * row),
                    last.y,
                    last.z - AirPlusSettings.FormationSpacingZ * row);
                return false;
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 队形溢出计算失败，回退零向量: " + e.Message);
                __result = Vector3.zero;
                return false;
            }
        }
    }
}
