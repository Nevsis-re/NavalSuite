using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// 缓存 UI.Text.set_text，内容相同时跳过原方法。
    ///
    /// 背景：
    ///   UGUI 里 Text.set_text 每次调用都会触发
    ///     Text.set_text → Graphic.SetLayoutDirty
    ///     → LayoutRebuilder.MarkLayoutForRebuild
    ///     → Component.GetComponents
    ///   整条链路。即使字符串内容完全相同也会执行。
    ///
    ///   游戏里有两处每帧写文本：
    ///     - UI_RTSUnitImage.Update    → sparePlaneText.text（每舰队一实例）
    ///     - UI_MissilePanel.Update    → missileCount.text
    ///
    ///   VS Profiler 显示 GetComponentsForListInternal 占 3.42%。
    ///
    /// 方案：
    ///   用 ConditionalWeakTable 给每个 Text 实例缓存上次写入的字符串。
    ///   相同就 return false 跳过原方法。
    ///
    /// 安全：
    ///   - ConditionalWeakTable 是弱引用表，Text 销毁后自动清理，无内存泄漏
    ///   - 只有内容完全相同时才跳过
    ///   - 游戏代码没有绕过 setter 直接改内部字段的情况
    /// </summary>
    [HarmonyPatch(typeof(Text), "set_text")]
    internal static class Text_SetText_Cache_Patch
    {
        private static readonly ConditionalWeakTable<Text, string> _cache
            = new ConditionalWeakTable<Text, string>();

        [HarmonyPrefix]
        static bool Prefix(Text __instance, string value)
        {
            string cached;
            if (_cache.TryGetValue(__instance, out cached) && cached == value)
            {
                // 内容没变，跳过 UGUI 重建链路
                return false;
            }

            // 记录新值
            _cache.Remove(__instance);
            _cache.Add(__instance, value);
            return true;
        }
    }
}