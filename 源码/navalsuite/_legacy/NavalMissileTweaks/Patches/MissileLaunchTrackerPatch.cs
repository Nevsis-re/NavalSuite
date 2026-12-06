using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>记录发射并处理齐射级联。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.Launch))]
    internal static class MissileLaunchTrackerPatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance, LauncherTube tube,
                            Weapon_GenericMissile weaponCompo)
        {
            // 1) 记录轮次（SalvoManager 用 2 秒窗口聚成一轮）
            SalvoManager.RecordLaunch(tube, weaponCompo);

            // 2) 齐射级联：只要本管还有未发射的备弹，
            //    就把 tube.launched 归零，让下一发能通过服务端守卫。
            if (!Plugin.EnableSalvoFire.Value) return;
            if (__instance.warheadType == Weapon_ASMLauncher.WarheadType.AA) return;
            if (tube == null || tube.singleMissileList == null) return;

            int remaining = 0;
            for (int i = 0; i < tube.singleMissileList.Count; i++)
                if (!tube.singleMissileList[i].launched) remaining++;

            if (remaining > 0)
            {
                // 归零后：
                //   - 客户端 AntiShipUpdate 里启动的协程能发下一发
                //   - 服务端 ShipFireMissile 处理器也不再拒绝
                tube.launched = false;
            }
            // remaining == 0 时保持 true，让 Loading 正常走装填
        }
    }
}