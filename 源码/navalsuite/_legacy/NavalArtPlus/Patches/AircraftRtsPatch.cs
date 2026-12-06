using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches
{
    /// <summary>反射访问 Aircraft_Rts 私有动画字段的工具。</summary>
    internal static class AircraftRtsHelpers
    {
        /// <summary>thisAnimator 字段的反射句柄。</summary>
        public static readonly FieldInfo ThisAnimatorField =
            AccessTools.Field(typeof(Aircraft_Rts), "thisAnimator");

        /// <summary>取动画组件，缺失时从子物体查找并回填。</summary>
        public static Animator EnsureThisAnimator(Aircraft_Rts ac)
        {
            var current = ThisAnimatorField.GetValue(ac) as Animator;
            if (current != null) return current;
            var found = ac.GetComponentInChildren<Animator>(true);
            if (found != null)
                ThisAnimatorField.SetValue(ac, found);
            return found;
        }
    }

    /// <summary>折叠前确保动画组件存在。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), nameof(Aircraft_Rts.SetFoldStatus))]
    internal static class Aircraft_SetFoldStatus_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(Aircraft_Rts __instance)
        {
            if (!__instance.Foldable) return false;
            var anim = AircraftRtsHelpers.EnsureThisAnimator(__instance);
            return anim != null;
        }
    }

    /// <summary>设置引擎矢量前确保动画组件存在。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), nameof(Aircraft_Rts.SetEngineVector))]
    internal static class Aircraft_SetEngineVector_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(Aircraft_Rts __instance)
            => AircraftRtsHelpers.EnsureThisAnimator(__instance) != null;
    }

    /// <summary>设置减速板前确保动画组件存在。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), nameof(Aircraft_Rts.SetAirbrakeStatus))]
    internal static class Aircraft_SetAirbrakeStatus_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(Aircraft_Rts __instance)
            => AircraftRtsHelpers.EnsureThisAnimator(__instance) != null;
    }

    /// <summary>修正 Update 后出现 NaN 或 Infinity 的俯仰值。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "Update")]
    internal static class Aircraft_Update_Patch
    {
        private static readonly FieldInfo _currentPitchField =
            AccessTools.Field(typeof(Aircraft_Rts), "currentPitch");

        [HarmonyPostfix]
        static void Postfix(Aircraft_Rts __instance)
        {
            float cp = (float)_currentPitchField.GetValue(__instance);
            if (float.IsNaN(cp) || float.IsInfinity(cp))
                _currentPitchField.SetValue(__instance, __instance.normalPitch);
        }
    }
}