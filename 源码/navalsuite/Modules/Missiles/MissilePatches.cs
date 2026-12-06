using System.Collections;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Missiles
{
    /// <summary>
    /// 发射入口。一个 Prefix 同时管两件事，避免原插件里两个 Prefix 抢同一个方法：
    ///   1) 最小射程盲区（weapons.txt 的 minRange）
    ///   2) 整架齐射 + 火控雷达轮次限制
    /// </summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.TubeLaunchClient))]
    internal static class TubeLaunchPrefix
    {
        private static bool _busy;

        [HarmonyPrefix]
        static bool Prefix(Weapon_ASMLauncher __instance, ref bool __result)
        {
            __result = false;
            if (__instance == null || __instance.moduleOwner == null) return true;

            if (Weapons.WeaponsModule.BlocksLaunch(__instance)) return false;

            if (_busy || !MissilesModule.SalvoFire) return true;
            if (__instance.warheadType == Weapon_ASMLauncher.WarheadType.AA) return true;
            // 没有网络会话时 ShipFireMissile 没有任何效果，交回原方法免得按了没反应
            if (!Mirror.NetworkServer.active && !Mirror.NetworkClient.active) return true;

            var tubes = __instance.tubes;
            if (tubes == null || tubes.Length == 0) return true;

            bool anyReady = false;
            for (int i = 0; i < tubes.Length; i++)
            {
                var t = tubes[i];
                if (t != null && !t.launched) { anyReady = true; break; }
            }
            if (!anyReady) return true;

            var ship = __instance.moduleOwner;

            if (MissilesModule.RateLimit && !SalvoTracker.CanLaunch(__instance))
            {
                if (Suite.Verbose != null && Suite.Verbose.Value)
                    Suite.Log.LogInfo("[NavalSuite] 齐射被拦: " + __instance.gameObject.name +
                                      " 轮次 " + SalvoTracker.ActiveCount(ship) + "/" + SalvoTracker.MaxRounds(ship));
                return false;
            }

            Ship_Manager lockShip = ship.lockShip != null ? ship.lockShip : __instance.targetShip;
            if (lockShip == null) return true;

            var mt = new MissileTarget();
            mt.mode = (lockShip.modules == null || lockShip.modules.Length == 0)
                ? MissileTarget.Mode.ShipCoord
                : MissileTarget.Mode.ShipModule;
            mt.networkIndex = lockShip.netId;

            _busy = true;
            SalvoTracker.BeginSalvo(__instance);
            int fired = 0;
            try
            {
                for (int i = 0; i < tubes.Length; i++)
                {
                    var t = tubes[i];
                    if (t == null || t.launched) continue;

                    int[] idx = __instance.FindLauncherTubeByIndex(t);
                    if (idx == null || idx.Length < 2 || idx[0] == -1 || idx[1] == -1) continue;

                    int slot = -1;
                    if (t.singleMissileList != null)
                    {
                        for (int k = 0; k < t.singleMissileList.Count; k++)
                        {
                            if (!t.singleMissileList[k].launched) { slot = k; break; }
                        }
                    }
                    if (slot == -1) continue;

                    __instance.targetShip = lockShip;
                    if (ship.networkShip != null) ship.networkShip.ShipFireMissile(idx, slot, mt);
                    t.launched = true;
                    fired++;
                }
            }
            finally
            {
                _busy = false;
            }

            if (fired == 0)
            {
                SalvoTracker.DiscardEmptyRound(__instance);
                return true;      // 一发都没发出去 → 交回原方法，别把发射按钮卡死
            }

            __result = true;
            return false;
        }
    }

    /// <summary>发射后：登记轮次 + 本管还有备弹就复位 launched（让下一发能过服务端守卫）+ 动态拦截率。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.Launch))]
    internal static class LaunchPostfix
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance, LauncherTube tube,
                            Weapon_GenericMissile weaponCompo, MissileTarget mt)
        {
            if (__instance == null || tube == null) return;

            SalvoTracker.RecordLaunch(tube, weaponCompo);

            if (MissilesModule.SalvoFire
                && __instance.warheadType != Weapon_ASMLauncher.WarheadType.AA
                && tube.singleMissileList != null)
            {
                int remaining = 0;
                for (int i = 0; i < tube.singleMissileList.Count; i++)
                    if (!tube.singleMissileList[i].launched) remaining++;

                if (remaining > 0) tube.launched = false;
            }

            if (MissilesModule.DynamicInterception) ApplyDynamicInterception(weaponCompo, mt);
        }

        private static void ApplyDynamicInterception(Weapon_GenericMissile missile, MissileTarget mt)
        {
            if (missile == null || mt == null) return;
            if (missile.warhead != Weapon_ASMLauncher.WarheadType.AA) return;
            if (mt.mode != MissileTarget.Mode.FlyObjects) return;

            var go = SalvoTracker.SpawnedObject(mt.networkIndex);
            if (go == null) return;

            var fly = go.GetComponent<FlyObjects>();
            if (fly == null) return;

            float speed = fly.GetSpeed().magnitude;
            float baseSpeed = Mathf.Max(1f, MissilesModule.SpeedPenaltyBase);
            if (speed <= baseSpeed) return;

            float ratio = baseSpeed / speed;
            float factor = ratio * ratio * ratio;

            float oldRate = missile.interceptionRate;
            float newRate = Mathf.Max(MissilesModule.MinInterceptionRate, oldRate * factor);
            missile.interceptionRate = newRate;

            if (Suite.Verbose != null && Suite.Verbose.Value)
                Suite.Log.LogInfo("[NavalSuite] 动态拦截率 " + speed.ToString("F1") + "m/s -> " +
                                  oldRate.ToString("F1") + "% => " + newRate.ToString("F2") + "%");
        }
    }

    /// <summary>导弹不打自己的发射平台（防空弹保持原样）。</summary>
    [HarmonyPatch(typeof(Weapon_GenericMissile), "Hit")]
    internal static class SelfHitIgnorePrefix
    {
        [HarmonyPrefix]
        static bool Prefix(Weapon_GenericMissile __instance, RaycastHit hit)
        {
            if (!MissilesModule.SelfHitIgnore) return true;
            if (__instance == null) return true;
            if (__instance.warhead == Weapon_ASMLauncher.WarheadType.AA) return true;
            if (__instance.producer == null) return true;
            if (hit.transform == null) return true;

            var hitShip = hit.transform.GetComponentInParent<Ship_Manager>();
            if (hitShip != null && hitShip == __instance.producer) return false;
            return true;
        }
    }

    /// <summary>防空拦截扫描间隔（原版协程里写死 1.0 秒）。</summary>
    [HarmonyPatch(typeof(OtherWeapon_Manager), "CororAntiFlyObject")]
    internal static class AntiFlyObjectIntervalPatch
    {
        [HarmonyPrefix]
        static bool Prefix(OtherWeapon_Manager __instance, ref IEnumerator __result)
        {
            float interval = MissilesModule.AntiFlyObjectInterval;
            if (Mathf.Approximately(interval, 1f)) return true;

            __result = FastLoop(__instance, Mathf.Max(0.05f, interval));
            return false;
        }

        private static IEnumerator FastLoop(OtherWeapon_Manager mgr, float interval)
        {
            var wait = new WaitForSeconds(interval);
            var update = AccessTools.Method(typeof(OtherWeapon_Manager), "AntiFlyObjectUpdate");

            while (mgr != null && mgr.shipManager != null && mgr.shipManager.isAlive)
            {
                yield return wait;
                if (mgr == null || mgr.shipManager == null || !mgr.shipManager.isAlive) yield break;
                if (update != null) update.Invoke(mgr, null);
            }
        }
    }
}
