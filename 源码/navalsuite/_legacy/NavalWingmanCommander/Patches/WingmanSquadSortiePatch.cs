using HarmonyLib;

namespace NavalWingmanCommander.Patches
{
    /// <summary>拦截僚机自主起飞，并同步玩家中队起飞。</summary>
    [HarmonyPatch(typeof(Ship_Manager), nameof(Ship_Manager.SquadSortie))]
    internal static class WingmanSquadSortiePatch
    {
        /// <summary>是否处于同步起飞流程。</summary>
        public static bool IsSyncLaunch = false;

        [HarmonyPrefix]
        static bool Prefix(Ship_Manager __instance, ref bool __result)
        {
            // 如果是僚机，且不是我们下达的同步指令，拒绝起飞
            if (WingmanManager.IsWingman(__instance) && !IsSyncLaunch)
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPostfix]
        static void Postfix(Ship_Manager __instance, int squadId, bool __result)
        {
            // 如果是玩家起飞了某个中队，僚机立即起飞对应编号的中队
            if (!__result || __instance != WingmanManager.PlayerShip) return;

            foreach (var w in WingmanManager.Wingmen)
            {
                if (w.Ship != null && w.Ship.isAlive)
                {
                    IsSyncLaunch = true;
                    w.Ship.SquadSortie(squadId);
                    IsSyncLaunch = false;
                }
            }
        }
    }
}