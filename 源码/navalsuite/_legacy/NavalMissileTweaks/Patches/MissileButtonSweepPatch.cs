using System.Collections.Generic;
using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>
    /// 每帧扫描 UI_MissilePanel 的按钮列表，
    /// 打空的发射器对应按钮强制 SetActive(false)。
    /// 处理"最后一次 HideBtn 早于最后一枚发射"导致的卡死。
    /// </summary>
    [HarmonyPatch(typeof(UI_MissilePanel), "Update")]
    internal static class MissileButtonSweepPatch
    {
        [HarmonyPostfix]
        static void Postfix(UI_MissilePanel __instance)
        {
            var missileBtnList = Traverse.Create(__instance)
                .Field("missileBtnList").GetValue<List<UI_MissileButton>>();
            if (missileBtnList == null) return;

            foreach (var btn in missileBtnList)
            {
                if (btn == null || !btn.gameObject.activeSelf) continue;
                var tube = btn.tube;
                if (tube == null || tube.launcher == null) continue;

                // 检查该发射器是否彻底打空
                bool empty = true;
                foreach (var t in tube.launcher.tubes)
                {
                    if (t?.singleMissileList == null) continue;
                    for (int i = 0; i < t.singleMissileList.Count; i++)
                    {
                        if (!t.singleMissileList[i].launched) { empty = false; break; }
                    }
                    if (!empty) break;
                }

                if (empty)
                {
                    btn.gameObject.SetActive(false);
                    Plugin.Log.LogInfo(
                        $"[Salvo-UI] sweep: deactivated empty launcher button");
                }
            }
        }
    }
}