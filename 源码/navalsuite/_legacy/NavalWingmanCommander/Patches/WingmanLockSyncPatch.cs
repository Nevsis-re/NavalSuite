using HarmonyLib;
using ZigAeroSpace;

namespace NavalWingmanCommander.Patches
{
    /// <summary>
    /// 玩家点击僚机导弹按钮时（走 TubeLaunchClient），
    /// 把玩家当前的 lockShip 强制同步到僚机，绕过任何时序问题。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.TubeLaunchClient))]
    internal static class WingmanLockSyncPatch
    {
        [HarmonyPrefix]
        static void Prefix(Weapon_ASMLauncher __instance)
        {
            if (__instance == null) return;
            var owner = __instance.moduleOwner;
            if (owner == null) return;
            if (!WingmanManager.IsWingman(owner)) return;

            var player = WingmanManager.PlayerShip;
            var playerLock = player?.lockShip;

            Plugin.Log.LogInfo(
                $"[Wingman-Lock] TubeLaunchClient on wingman={owner.name}, " +
                $"player={player?.name ?? "null"}, " +
                $"playerLock={playerLock?.name ?? "null"}, " +
                $"wingmanLock={owner.lockShip?.name ?? "null"}");

            // 强制同步
            if (playerLock != null && playerLock.isAlive)
                owner.lockShip = playerLock;
            else
                owner.lockShip = null;
        }
    }
}