using HarmonyLib;

namespace NavalWingmanCommander.Patches
{
    /// <summary>僚机航母只保留战斗机拦截逻辑。</summary>
    [HarmonyPatch(typeof(SquadronCommandAI), nameof(SquadronCommandAI.Tick), typeof(float))]
    internal static class WingmanSquadronCommandPatch
    {
        [HarmonyPrefix]
        static bool Prefix(SquadronCommandAI __instance)
        {
            var owner = Traverse.Create(__instance).Field("squadronOwner").GetValue<ISquadronOwner>();
            var ship = owner as Ship_Manager;
            if (ship == null || !WingmanManager.IsWingman(ship)) return true;

            // 放行战斗机的拦截逻辑（确保僚机航母也有制空权）
            AccessTools.Method(typeof(SquadronCommandAI), "TickFighters").Invoke(__instance, null);

            // 拦截其他逻辑（阻止自主起飞、阻止攻击机自主找目标）
            return false;
        }
    }
}