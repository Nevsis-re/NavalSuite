using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 原版 Aircraft_Rts 里的 thisAnimator 在部分零件上为空（尤其克隆件），
    /// 折叠/引擎矢量/减速板这些方法会直接 NRE。这里做空值保护，
    /// 并顺手修掉 Update 里音调被算成 NaN/Infinity 后永久锁死的问题。
    /// </summary>
    internal static class AircraftRtsHelper
    {
        private static Animator EnsureAnimator(Aircraft_Rts aircraft)
        {
            var field = FieldRef.Find(typeof(Aircraft_Rts), "thisAnimator");
            var animator = field == null ? null : field.GetValue(aircraft) as Animator;
            if (animator != null) return animator;

            animator = aircraft.GetComponentInChildren<Animator>(true);
            if (animator != null && field != null)
            {
                try { field.SetValue(aircraft, animator); }
                catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 写回 thisAnimator 失败: " + e.Message); }
            }
            return animator;
        }

        /// <summary>判断飞机是否有可用的 Animator。</summary>
        internal static bool HasAnimator(Aircraft_Rts aircraft)
        {
            return aircraft != null && EnsureAnimator(aircraft) != null;
        }
    }

    /// <summary>折叠动画前缀，没有 Animator 时跳过原版逻辑。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetFoldStatus")]
    internal static class AircraftRtsSetFoldStatusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            if (__instance == null) return false;
            if (!__instance.Foldable) return false;          // 原版第一行就是这个判断，直接跳过更省
            return AircraftRtsHelper.HasAnimator(__instance);
        }
    }

    /// <summary>引擎矢量动画前缀，没有 Animator 时跳过。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetEngineVector")]
    internal static class AircraftRtsSetEngineVectorPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            return AircraftRtsHelper.HasAnimator(__instance);
        }
    }

    /// <summary>减速板动画前缀，没有 Animator 时跳过。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetAirbrakeStatus")]
    internal static class AircraftRtsSetAirbrakeStatusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            return AircraftRtsHelper.HasAnimator(__instance);
        }
    }

    /// <summary>每帧修正飞机的 NaN 俯仰值。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "Update")]
    internal static class AircraftRtsUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft_Rts __instance)
        {
            if (__instance == null) return;
            var field = FieldRef.Find(typeof(Aircraft_Rts), "currentPitch");
            if (field == null) return;

            var value = Convert.ToSingle(field.GetValue(__instance));
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                field.SetValue(__instance, __instance.normalPitch);
            }
        }
    }
}
