using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// TMP_Text.set_text 的内容缓存。
    /// 覆盖 TextMeshProUGUI / TextMeshPro 等所有 TMP 派生类。
    /// 逻辑与 TextCachePatch 相同。
    /// </summary>
    [HarmonyPatch(typeof(TMP_Text), "set_text")]
    internal static class TMPText_SetText_Cache_Patch
    {
        private static readonly ConditionalWeakTable<TMP_Text, string> _cache
            = new ConditionalWeakTable<TMP_Text, string>();

        [HarmonyPrefix]
        static bool Prefix(TMP_Text __instance, string value)
        {
            string cached;
            if (_cache.TryGetValue(__instance, out cached) && cached == value)
            {
                return false;
            }

            _cache.Remove(__instance);
            _cache.Add(__instance, value);
            return true;
        }
    }
}