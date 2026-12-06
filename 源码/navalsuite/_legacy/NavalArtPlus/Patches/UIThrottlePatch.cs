using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// 节流 LayoutRebuilder.ForceRebuildLayoutImmediate。
    /// 这个方法会立即重建整个布局，代价极高。
    /// 多个 UI 每帧调用 → 每帧 5%+ CPU。
    /// 节流到每 4 帧一次，视觉上无感知。
    /// </summary>
    [HarmonyPatch(typeof(LayoutRebuilder), nameof(LayoutRebuilder.ForceRebuildLayoutImmediate))]
    internal static class LayoutRebuilder_ForceRebuild_Throttle
    {
        private const int Interval = 4;
        private static int _counter;

        [HarmonyPrefix]
        static bool Prefix()
        {
            _counter++;
            if (_counter >= Interval)
            {
                _counter = 0;
                return true;
            }
            return false;
        }
    }
}