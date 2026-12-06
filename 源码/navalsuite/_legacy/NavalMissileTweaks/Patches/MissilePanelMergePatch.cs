using System.Collections.Generic;
using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>合并同一发射器的导弹按钮，隐藏重复项。</summary>
    [HarmonyPatch(typeof(UI_MissilePanel), nameof(UI_MissilePanel.InitializeMissilePanel))]
    internal static class MissilePanelMergePatch
    {
        [HarmonyPostfix]
        static void Postfix(UI_MissilePanel __instance)
        {
            var traverse = Traverse.Create(__instance);
            var missileBtnList = traverse.Field("missileBtnList")
                .GetValue<List<UI_MissileButton>>();
            if (missileBtnList == null) return;

            var keep = new Dictionary<Weapon_ASMLauncher, UI_MissileButton>();
            var toRemove = new List<UI_MissileButton>();

            foreach (var btn in missileBtnList)
            {
                if (btn == null) continue;
                var tube = btn.tube;
                if (tube == null || tube.launcher == null) continue;

                if (!keep.ContainsKey(tube.launcher))
                    keep[tube.launcher] = btn;
                else
                {
                    btn.gameObject.SetActive(false);
                    toRemove.Add(btn);
                }
            }

            // 把所有槽位的 button 引用重定向到保留按钮
            foreach (var kv in keep)
            {
                var launcher = kv.Key;
                var kept = kv.Value;
                if (launcher.tubes == null) continue;
                foreach (var t in launcher.tubes)
                {
                    if (t?.singleMissileList == null) continue;
                    for (int i = 0; i < t.singleMissileList.Count; i++)
                        t.singleMissileList[i].button = kept;
                }
            }

            foreach (var btn in toRemove)
                missileBtnList.Remove(btn);

            Plugin.Log.LogInfo(
                $"[Salvo-UI] merged: kept {missileBtnList.Count} buttons, " +
                $"removed {toRemove.Count} duplicates");
        }
    }
}