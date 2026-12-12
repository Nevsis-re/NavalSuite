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
        private static float _lastWarn;
        private static int _suppressed;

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

        /// <summary>补齐 Animator 后放行原版逻辑；缺 Animator 时由 Finalizer 抑制空引用。</summary>
        internal static void RepairAnimator(Aircraft_Rts aircraft)
        {
            if (aircraft == null) return;
            EnsureAnimator(aircraft);
        }

        /// <summary>统计并限频记录被抑制的空引用。</summary>
        internal static void NoteSuppressed()
        {
            _suppressed++;
            var now = Time.unscaledTime;
            if (now - _lastWarn < 60f) return;
            _lastWarn = now;
            Suite.Log.LogWarning("[AirPlus] 飞机缺少 Animator：已放行原版逻辑并抑制空引用 " + _suppressed + " 次（该次其它插件的后缀会随异常一起跳过）");
            _suppressed = 0;
        }
    }

    /// <summary>
    /// 折叠动画：只补 Animator、不再拦截原方法。
    /// 原版第一行 `if (!Foldable) return;` 本身安全，放行后其它插件挂在同一方法上的后缀也能执行；
    /// 真缺 Animator 时原版会空引用，由 Finalizer 抑制，不会打断其它后缀。
    /// </summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetFoldStatus")]
    internal static class AircraftRtsSetFoldStatusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            if (__instance == null) return false;
            AircraftRtsHelper.RepairAnimator(__instance);
            return true;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (!(__exception is NullReferenceException)) return __exception;
            AircraftRtsHelper.NoteSuppressed();
            return null;
        }
    }

    /// <summary>引擎矢量动画：只补 Animator、不再拦截原方法。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetEngineVector")]
    internal static class AircraftRtsSetEngineVectorPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            AircraftRtsHelper.RepairAnimator(__instance);
            return true;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (!(__exception is NullReferenceException)) return __exception;
            AircraftRtsHelper.NoteSuppressed();
            return null;
        }
    }

    /// <summary>减速板动画：只补 Animator、不再拦截原方法。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "SetAirbrakeStatus")]
    internal static class AircraftRtsSetAirbrakeStatusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft_Rts __instance)
        {
            AircraftRtsHelper.RepairAnimator(__instance);
            return true;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (!(__exception is NullReferenceException)) return __exception;
            AircraftRtsHelper.NoteSuppressed();
            return null;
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
