using HarmonyLib;

namespace NavalWingmanCommander.Patches
{
    /// <summary>让僚机炮塔跟随玩家锁定的目标。</summary>
    [HarmonyPatch(typeof(AI_Manager), "AutoTurretUpdate")]
    internal static class WingmanAITargetOverridePatch
    {
        [HarmonyPrefix]
        static void Prefix(AI_Manager __instance)
        {
            ApplyTarget(__instance);
        }

        [HarmonyPostfix]
        static void Postfix(AI_Manager __instance)
        {
            ApplyTarget(__instance);
        }

        static void ApplyTarget(AI_Manager ai)
        {
            if (ai == null) return;
            var ship = Traverse.Create(ai).Field("ship").GetValue<Ship_Manager>();
            if (ship == null) return;
            if (!WingmanManager.IsWingman(ship)) return;

            var playerTarget = WingmanManager.PlayerShip?.lockShip;
            ai.enemyTarget = (playerTarget != null && playerTarget.isAlive)
                ? playerTarget
                : null;
        }
    }
}