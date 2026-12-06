using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NavalArtPlus.Patches
{
    /// <summary>缓存 float setter 的上次值。</summary>
    internal sealed class FloatBox { public float Value; }
    /// <summary>缓存 bool setter 的上次值。</summary>
    internal sealed class BoolBox  { public bool  Value; }
    /// <summary>缓存 Color setter 的上次值。</summary>
    internal sealed class ColorBox { public Color Value; }
    /// <summary>缓存 Sprite setter 的上次值。</summary>
    internal sealed class SpriteBox { public Sprite Value; }

    // Slider.value
    /// <summary>跳过 Slider.value 的重复赋值。</summary>
    [HarmonyPatch(typeof(Slider), "set_value")]
    internal static class Slider_SetValue_Cache
    {
        private static readonly ConditionalWeakTable<Slider, FloatBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Slider __instance, float value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new FloatBox { Value = value });
            return true;
        }
    }

    // Image.fillAmount
    /// <summary>跳过 Image.fillAmount 的重复赋值。</summary>
    [HarmonyPatch(typeof(Image), "set_fillAmount")]
    internal static class Image_SetFillAmount_Cache
    {
        private static readonly ConditionalWeakTable<Image, FloatBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Image __instance, float value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new FloatBox { Value = value });
            return true;
        }
    }

    // Graphic.color
    /// <summary>跳过 Graphic.color 的重复赋值。</summary>
    [HarmonyPatch(typeof(Graphic), "set_color")]
    internal static class Graphic_SetColor_Cache
    {
        private static readonly ConditionalWeakTable<Graphic, ColorBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Graphic __instance, Color value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new ColorBox { Value = value });
            return true;
        }
    }

    // Toggle.isOn
    /// <summary>跳过 Toggle.isOn 的重复赋值。</summary>
    [HarmonyPatch(typeof(Toggle), "set_isOn")]
    internal static class Toggle_SetIsOn_Cache
    {
        private static readonly ConditionalWeakTable<Toggle, BoolBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Toggle __instance, bool value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new BoolBox { Value = value });
            return true;
        }
    }

    // Scrollbar.value
    /// <summary>跳过 Scrollbar.value 的重复赋值。</summary>
    [HarmonyPatch(typeof(Scrollbar), "set_value")]
    internal static class Scrollbar_SetValue_Cache
    {
        private static readonly ConditionalWeakTable<Scrollbar, FloatBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Scrollbar __instance, float value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new FloatBox { Value = value });
            return true;
        }
    }

    // Image.sprite
    /// <summary>跳过 Image.sprite 的重复赋值。</summary>
    [HarmonyPatch(typeof(Image), "set_sprite")]
    internal static class Image_SetSprite_Cache
    {
        private static readonly ConditionalWeakTable<Image, SpriteBox> _cache = new();
        [HarmonyPrefix]
        static bool Prefix(Image __instance, Sprite value)
        {
            if (_cache.TryGetValue(__instance, out var b) && b.Value == value) return false;
            _cache.Remove(__instance);
            _cache.Add(__instance, new SpriteBox { Value = value });
            return true;
        }
    }
}