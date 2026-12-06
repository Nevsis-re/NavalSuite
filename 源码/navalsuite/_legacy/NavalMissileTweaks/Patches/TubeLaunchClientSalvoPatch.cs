using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>客户端发射时接管齐射流程并限制轮次。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.TubeLaunchClient))]
    internal static class TubeLaunchClientSalvoPatch
    {
        private static bool _inSalvo = false;

        [HarmonyPrefix]
        static bool Prefix(Weapon_ASMLauncher __instance, LauncherTube tube, out bool __result)
        {
            __result = false;

            if (_inSalvo) return true;
            if (!Plugin.EnableSalvoFire.Value) return true;
            if (__instance == null || __instance.moduleOwner == null) return true;
            if (__instance.warheadType == Weapon_ASMLauncher.WarheadType.AA) return true;

            // 检查是否还有管能发
            bool anyReady = false;
            foreach (var t in __instance.tubes)
            {
                if (t != null && !t.launched) { anyReady = true; break; }
            }
            if (!anyReady) return true;

            if (!SalvoManager.CanLaunch(__instance))
            {
                int fcCount = SalvoManager.GetFireControlCount(__instance.moduleOwner);
                Plugin.Log.LogInfo(
                    $"[Salvo] {SalvoManager.LauncherId(__instance)} BLOCKED " +
                    $"(active={SalvoManager.GetActiveRoundCount(__instance)}/{fcCount} [FC Radars])");
                return false;
            }

            var lockShip = __instance.moduleOwner.lockShip ?? __instance.targetShip;
            if (lockShip == null) return true;

            var mt = new MissileTarget();
            mt.mode = lockShip.modules.Length == 0
                ? MissileTarget.Mode.ShipCoord
                : MissileTarget.Mode.ShipModule;
            mt.networkIndex = lockShip.netId;

            _inSalvo = true;

            // 修复点：这里只传 1 个参数
            SalvoManager.BeginSalvo(__instance);

            int fired = 0;
            try
            {
                foreach (var t in __instance.tubes)
                {
                    if (t == null || t.launched) continue;

                    int[] idx = __instance.FindLauncherTubeByIndex(t);
                    if (idx[0] == -1 || idx[1] == -1) continue;

                    int slot = -1;
                    if (t.singleMissileList != null)
                    {
                        for (int i = 0; i < t.singleMissileList.Count; i++)
                        {
                            if (!t.singleMissileList[i].launched) { slot = i; break; }
                        }
                    }
                    if (slot == -1) continue;

                    __instance.targetShip = lockShip;
                    __instance.moduleOwner.networkShip.ShipFireMissile(idx, slot, mt);
                    t.launched = true;
                    fired++;
                }
            }
            finally
            {
                SalvoManager.EndSalvo(__instance);
                _inSalvo = false;
            }

            if (fired == 0)
            {
                SalvoManager.RemoveEmptyLastRound(__instance);
            }
            else
            {
                Plugin.Log.LogInfo(
                    $"[Salvo] {SalvoManager.LauncherId(__instance)} " +
                    $"manual-salvo fired {fired} missiles");
                __result = true;
            }

            return false;
        }
    }
}