using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>发射管仍有备弹时阻止隐藏导弹按钮。</summary>
    [HarmonyPatch(typeof(UI_MissileButton), nameof(UI_MissileButton.HideBtn))]
    internal static class MissileButtonHidePatch
    {
        [HarmonyPrefix]
        static bool Prefix(UI_MissileButton __instance)
        {
            var tube = __instance != null ? __instance.tube : null;
            if (tube == null || tube.launcher == null) return true;

            var launcher = tube.launcher;
            bool anyRemaining = false;

            if (launcher.tubes != null)
            {
                foreach (var t in launcher.tubes)
                {
                    if (t?.singleMissileList == null) continue;
                    for (int i = 0; i < t.singleMissileList.Count; i++)
                    {
                        if (!t.singleMissileList[i].launched) { anyRemaining = true; break; }
                    }
                    if (anyRemaining) break;
                }
            }

            // 还有备弹 → 阻止原版 HideBtn
            if (anyRemaining) return false;

            // 彻底打空 → 放行原版（原版会 SetActive(false)）
            return true;
        }
    }
}