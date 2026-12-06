using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UIText = UnityEngine.UI.Text;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 值缓存：同一个对象、同一个值再次赋值时直接跳过 setter，
    /// 省掉 UGUI/TMP 的网格重建（旧插件的 TextCache/TMPTextCache/UGUISetterCache）。
    /// 各开关在 world 表：global.textCache / tmpTextCache / uguiCache。
    /// </summary>
    internal static class UiValueCache
    {
        private static readonly ConditionalWeakTable<object, object> Cache = new ConditionalWeakTable<object, object>();
        private static readonly object NullSentinel = new object();

        /// <summary>返回 true 表示“和上次一样，可以跳过 setter”。</summary>
        internal static bool ShouldSkip(object owner, object value)
        {
            if (owner == null) return false;
            var boxed = value ?? NullSentinel;

            object previous;
            if (Cache.TryGetValue(owner, out previous))
            {
                if (Equals(previous, boxed)) return true;
                Cache.Remove(owner);
            }
            Cache.Add(owner, boxed);
            return false;
        }
    }

    /// <summary>跳过重复的 UIText.text 赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(UIText), "set_text")]
    internal static class TextSetTextPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UIText __instance, string value)
        {
            if (!AirPlusSettings.TextCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    // set_text 只在基类 TMPro.TMP_Text 上声明（TextMeshPro / TextMeshProUGUI 都没有自己的
    // override）；Harmony 的 AccessTools 只在该类型已声明的成员里找，patch 派生类型会找不到目标。
    // 因此统一 patch 基类这一处，即可覆盖全部 TMP 文本控件。
    /// <summary>跳过重复的 TMP 文本赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(TMPro.TMP_Text), "set_text")]
    internal static class TmpTextSetTextPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(TMPro.TMP_Text __instance, string value)
        {
            if (!AirPlusSettings.TmpTextCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Slider 值赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Slider), "set_value")]
    internal static class SliderSetValuePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Slider __instance, float value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Scrollbar 值赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Scrollbar), "set_value")]
    internal static class ScrollbarSetValuePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Scrollbar __instance, float value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Image.fillAmount 赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Image), "set_fillAmount")]
    internal static class ImageSetFillAmountPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Image __instance, float value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Image.sprite 赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Image), "set_sprite")]
    internal static class ImageSetSpritePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Image __instance, Sprite value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Graphic.color 赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Graphic), "set_color")]
    internal static class GraphicSetColorPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Graphic __instance, Color value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>跳过重复的 Toggle.isOn 赋值。</summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(Toggle), "set_isOn")]
    internal static class ToggleSetIsOnPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Toggle __instance, bool value)
        {
            if (!AirPlusSettings.UguiCache) return true;
            return !UiValueCache.ShouldSkip(__instance, value);
        }
    }

    /// <summary>
    /// 布局重建节流：每 N 次 ForceRebuildLayoutImmediate 只真正执行 1 次。
    /// N 在 world 表 global.layoutRebuildInterval（1 = 不节流）。
    /// </summary>
    [SuiteGate("perf.uiCache")]
    [HarmonyPatch(typeof(LayoutRebuilder), nameof(LayoutRebuilder.ForceRebuildLayoutImmediate))]
    internal static class LayoutRebuilderThrottlePatch
    {
        private static int _counter;

        [HarmonyPrefix]
        private static bool Prefix()
        {
            var interval = AirPlusSettings.LayoutRebuildInterval;
            if (interval <= 1) return true;
            _counter++;
            return _counter % interval == 0;
        }
    }
}
