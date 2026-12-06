using HarmonyLib;
using ZigAeroSpace;

namespace NavalWingmanCommander.Patches
{
    /// <summary>
    /// 僚机禁用 AI 自主反舰导弹发射。
    /// 防空 (AntiFlyObjectUpdate) 保留 —— 僚机需要自保。
    /// 反舰发射只由玩家通过导弹面板手动触发。
    /// </summary>
    [HarmonyPatch(typeof(OtherWeapon_Manager), "AntiShipUpdate")]
    internal static class WingmanNoAutoASMPatch
    {
        [HarmonyPrefix]
        static bool Prefix(OtherWeapon_Manager __instance)
        {
            var ship = __instance.shipManager;
            if (ship == null) return true;
            if (!WingmanManager.IsWingman(ship)) return true;

            // 是僚机 → 不自动发射反舰
            return false;
        }
    }
}