using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalWingmanCommander.Patches
{
    /// <summary>
    /// 每帧检查面板：若某僚机发射器还没有按钮，则补充。
    /// 同时把每个发射架的多个按钮合并为一个（保持之前的设计）。
    /// </summary>
    [HarmonyPatch(typeof(UI_MissilePanel), "Update")]
    internal static class WingmanMissilePanelPatch
    {
        // 已经加过按钮的发射器，避免重复添加
        private static readonly HashSet<Weapon_ASMLauncher> _knownLaunchers =
            new HashSet<Weapon_ASMLauncher>();

        [HarmonyPostfix]
        static void Postfix(UI_MissilePanel __instance)
        {
            var tr = Traverse.Create(__instance);
            var missileBtnList = tr.Field("missileBtnList").GetValue<List<UI_MissileButton>>();
            var content = tr.Field("content").GetValue<Transform>();
            var resource = tr.Field("resource").GetValue<GameObject>();
            if (missileBtnList == null || content == null || resource == null) return;

            int added = 0;

            foreach (var w in WingmanManager.Wingmen)
            {
                var wShip = w.Ship;
                if (wShip == null || !wShip.isAlive) continue;
                if (wShip.missileLaunchers == null) continue;

                foreach (var launcher in wShip.missileLaunchers)
                {
                    if (launcher == null) continue;
                    if (launcher.warheadType == Weapon_ASMLauncher.WarheadType.AA) continue;
                    if (_knownLaunchers.Contains(launcher)) continue;
                    if (launcher.tubes == null) continue;

                    // 为该发射器建一个按钮（用一个槽位代表）
                    LauncherTube firstTube = null;
                    for (int t = 0; t < launcher.tubes.Length; t++)
                    {
                        if (launcher.tubes[t] != null &&
                            launcher.tubes[t].singleMissileList != null &&
                            launcher.tubes[t].singleMissileList.Count > 0)
                        {
                            firstTube = launcher.tubes[t];
                            break;
                        }
                    }
                    if (firstTube == null) continue;

                    var go = Object.Instantiate(resource, content);
                    go.SetActive(true);
                    var btn = go.GetComponent<UI_MissileButton>();
                    if (btn == null) { Object.Destroy(go); continue; }

                    string label = wShip.name + " · " + launcher.name;
                    btn.InitializeMissileButton(
                        label, 0, firstTube, launcher, launcher.warheadType);
                    missileBtnList.Add(btn);

                    // 所有槽位重定向到该按钮
                    foreach (var t in launcher.tubes)
                    {
                        if (t?.singleMissileList == null) continue;
                        for (int i = 0; i < t.singleMissileList.Count; i++)
                            t.singleMissileList[i].button = btn;
                    }

                    _knownLaunchers.Add(launcher);
                    added++;
                }
            }

            if (added > 0)
            {
                Plugin.Log.LogInfo(
                    $"[Wingman-UI] added {added} wingman launcher buttons " +
                    $"(total known = {_knownLaunchers.Count})");
            }

            // 清理已销毁的发射器记录
            _knownLaunchers.RemoveWhere(l => l == null);
        }
    }
}