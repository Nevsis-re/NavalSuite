using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 新版（<游戏目录> 0.20.4）没有原生弹药体系：
    /// AirWeapon_Bomb 上没有 attackRange/rocketSpeed/salvo 字段，Squadron.ReleaseWeapon 也只会
    /// 把挂点当普通炸弹往下丢。这里在插件侧接管：
    ///
    ///   * 火箭弹：按挂点数量一次齐射（DelayFireBomb 带初速，视觉仍是原版炸弹模型）
    ///   * 导弹  ：高速直线弹（RemoteAttack，600 引擎单位/秒），可由 demo 模组接管（NavalDemoMissile）
    ///
    /// 旧版（<旧项目根>）的 ACS 自己就能打火箭（AirWeapon_Bomb.attackRange），
    /// 因此 GameCompat.NativeRocketSupport 为 true 时这里全部让行，避免重复投放。
    /// </summary>
    internal static class NewVerAirAttack
    {
        private static bool _logged;

        /// <summary>返回 true 表示「这一发已经由插件处理完，原版 ReleaseWeapon 应当跳过」。</summary>
        internal static bool TryRelease(Squadron sq)
        {
            if (GameCompat.NativeRocketSupport) return false;
            if (sq == null) return false;
            if (sq.weaponFired) return true; // 本批次已投放，原版也不用再丢炸弹

            List<Aircraft_Rts> planes = sq.planeList;
            if (planes == null || planes.Count == 0) return false;

            Ship_Manager target = null;
            try { target = sq.attackShipTarget; } catch (Exception) { }
            Vector3 aim = target != null ? target.transform.position : sq.manualAttackPosition;
            if (target == null && aim == Vector3.zero) return false;

            float dist = Vector3.Distance(sq.transform.position, aim);

            int fired = 0;
            float maxRange = 0f;
            for (int p = 0; p < planes.Count; p++)
            {
                Aircraft_Rts plane = planes[p];
                if (plane == null) continue;
                AirWeapon[] weapons = plane.airWeapons;
                if (weapons == null) continue;
                for (int i = 0; i < weapons.Length; i++)
                {
                    AirWeapon_Bomb bomb = weapons[i] as AirWeapon_Bomb;
                    if (bomb == null) continue;
                    GameCompat.RocketInfo info = GameCompat.GetRocket(bomb);
                    if (info == null || info.AttackRange <= 0f) continue;
                    if (info.AttackRange > maxRange) maxRange = info.AttackRange;
                }
            }

            if (maxRange <= 0f) return false;   // 这队没有火箭/导弹挂载
            if (dist > maxRange) return false;  // 还没进防区外射程，继续接近

            for (int p = 0; p < planes.Count; p++)
            {
                Aircraft_Rts plane = planes[p];
                if (plane == null) continue;
                AirWeapon[] weapons = plane.airWeapons;
                if (weapons == null) continue;
                for (int i = 0; i < weapons.Length; i++)
                {
                    AirWeapon_Bomb bomb = weapons[i] as AirWeapon_Bomb;
                    if (bomb == null) continue;
                    GameCompat.RocketInfo info = GameCompat.GetRocket(bomb);
                    if (info == null || info.AttackRange <= 0f) continue;

                    Vector3 start = bomb.transform.position;
                    int shots = Mathf.Max(1, info.IsMissile ? info.Salvo : bomb.count);
                    float speed = info.RocketSpeed > 0f ? info.RocketSpeed : (info.IsMissile ? 600f : 250f);
                    int bulletType = info.BulletType;

                    // 导弹优先交给 fa18 demo（它有真模型/制导）：先让它火控锁定，再用它的发射器；
                    // 没装 fa18 或它失败，才退回 DemoMissileApi / 直线弹。
                    if (info.IsMissile)
                    {
                        if (Fa18Adapter.Available && target != null)
                        {
                            try
                            {
                                Fa18Adapter.TryLock(target);
                                string how;
                                if (Fa18Adapter.FeedLaunch(plane, bomb, target, out how))
                                {
                                    fired++;
                                    continue;
                                }
                            }
                            catch (System.Exception ex)
                            {
                                Suite.Log.LogWarning("[空袭] fa18 导弹发射失败: " + ex.Message);
                            }
                        }
                        if (DemoMissileApi.TryLaunch(plane, target))
                        {
                            fired++;
                            continue;
                        }
                    }

                    for (int s = 0; s < shots; s++)
                    {
                        Vector3 end = aim;
                        if (!info.IsMissile)
                        {
                            end += new Vector3(UnityEngine.Random.Range(-18f, 18f), 0f, UnityEngine.Random.Range(-8f, 8f));
                        }
                        float delay = info.IsMissile ? 0.15f * s : 0.04f * s;
                        try
                        {
                            sq.DelayFireBomb(start, end, speed, bulletType, bomb.damage, bomb.penetration, delay);
                            fired++;
                        }
                        catch (Exception ex)
                        {
                            Suite.Log.LogWarning("[空袭] 投放失败: " + ex.Message);
                        }
                    }
                }
            }

            if (fired == 0) fired = TryMixedRelease(sq, target, aim);
            if (fired == 0) return false;

            sq.weaponFired = true;
            try { sq.CmdToggleAirWeaponDisplay(false); } catch (Exception) { }
            try
            {
                if (sq.squadronPathFinder != null) sq.squadronPathFinder.StartPath();
            }
            catch (Exception) { }

            if (!_logged)
            {
                _logged = true;
                Suite.Log.LogInfo("[空袭] 新版已启用插件侧火箭/导弹投放（原版 ACS 没有这一段）");
            }
            return true;
        }

        private static bool _mixedLogged;

        /// <summary>
        /// 混挂兜底（m15817）：原版 ReleaseWeapon 只按「中队机种 + 飞机机种」双过滤，
        /// 比如战斗机队里挂了炸弹、或轰炸机被改成别的机种，武器会被整队丢掉。
        /// 这里对「原版不会处理」的飞机直接投放炸弹/鱼雷，保证玩家在挂载编辑器里配的东西真能打出去。
        /// </summary>
        private static int TryMixedRelease(Squadron sq, Ship_Manager target, Vector3 aim)
        {
            List<Aircraft_Rts> planes = sq.planeList;
            if (planes == null || planes.Count == 0) return 0;

            Aircraft_Rts.AircraftType st = sq.squadronType;
            bool vanillaTorpedo = st == Aircraft_Rts.AircraftType.TorpedoBomber;
            bool vanillaBomb = st == Aircraft_Rts.AircraftType.DiveBomber || st == Aircraft_Rts.AircraftType.Bomber;
            // 战斗机队原版 ReleaseWeapon 什么也不丢，所以这里同样要兜底（挂了炸弹就当轻型轰炸机用）。

            bool anyMismatch = false;
            for (int p = 0; p < planes.Count && !anyMismatch; p++)
            {
                Aircraft_Rts plane = planes[p];
                if (plane == null) continue;
                Aircraft_Rts.AircraftType et = ExtraSave.EffectiveType(plane);
                bool handled = (vanillaBomb && (et == Aircraft_Rts.AircraftType.DiveBomber || et == Aircraft_Rts.AircraftType.Bomber))
                            || (vanillaTorpedo && et == Aircraft_Rts.AircraftType.TorpedoBomber);
                if (!handled) anyMismatch = true;
            }
            if (!anyMismatch) return 0;

            int fired = 0;
            for (int p = 0; p < planes.Count; p++)
            {
                Aircraft_Rts plane = planes[p];
                if (plane == null) continue;
                Aircraft_Rts.AircraftType et = ExtraSave.EffectiveType(plane);
                bool handled = (vanillaBomb && (et == Aircraft_Rts.AircraftType.DiveBomber || et == Aircraft_Rts.AircraftType.Bomber))
                            || (vanillaTorpedo && et == Aircraft_Rts.AircraftType.TorpedoBomber);
                if (handled) continue;

                AirWeapon[] weapons = plane.airWeapons;
                if (weapons == null) continue;
                for (int i = 0; i < weapons.Length; i++)
                {
                    AirWeapon w = weapons[i];
                    if (w == null) continue;

                    AirWeapon_Torpedo torp = w as AirWeapon_Torpedo;
                    if (torp != null && target != null)
                    {
                        Vector3 pos = torp.transform.position;
                        Vector3 dir = aim - pos;
                        dir.y = 0f;
                        if (dir.sqrMagnitude < 1f) continue;
                        Vector3 start = new Vector3(aim.x + UnityEngine.Random.Range(-25f, 25f), UnityEngine.Random.Range(1f, 10f),
                                                    aim.z + UnityEngine.Random.Range(-25f, 25f));
                        try
                        {
                            sq.CmdFireTorpedo(start, dir.normalized, torp.range, torp.speed, torp.height, torp.caliber, torp.damage);
                            fired++;
                        }
                        catch (Exception ex) { Suite.Log.LogWarning("[空袭] 混挂鱼雷投放失败: " + ex.Message); }
                        continue;
                    }

                    AirWeapon_Bomb bomb = w as AirWeapon_Bomb;
                    if (bomb == null) continue;
                    GameCompat.RocketInfo info = GameCompat.GetRocket(bomb);
                    if (info != null && info.AttackRange > 0f) continue;   // 火箭/导弹上面已经处理
                    int shots = Mathf.Max(1, bomb.count);
                    for (int s = 0; s < shots; s++)
                    {
                        Vector3 end = aim + new Vector3(UnityEngine.Random.Range(-18f, 18f), 0f, UnityEngine.Random.Range(-8f, 8f));
                        try
                        {
                            sq.DelayFireBomb(bomb.transform.position, end, 250f, (int)bomb.bulletType, bomb.damage, bomb.penetration, 0.25f * s);
                            fired++;
                        }
                        catch (Exception ex) { Suite.Log.LogWarning("[空袭] 混挂炸弹投放失败: " + ex.Message); }
                    }
                }
            }

            if (fired > 0 && !_mixedLogged)
            {
                _mixedLogged = true;
                Suite.Log.LogInfo("[空袭] 混挂兜底已启用：机种与中队不匹配的飞机也会按挂载投放炸弹/鱼雷");
            }
            return fired;
        }
    }

    /// <summary>接管原版投弹，按配置的投放距离提前释放。</summary>
    [HarmonyPatch(typeof(Squadron), "ReleaseWeapon")]
    internal static class ReleaseWeaponStandoffPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Squadron __instance)
        {
            try
            {
                return !NewVerAirAttack.TryRelease(__instance);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[空袭] ReleaseWeapon 接管异常，交回原版: " + ex.Message);
                return true;
            }
        }
    }

    /// <summary>
    /// 防区外发射：导弹射程（比如 60km）比原版接战半径大，原版 TickAttackDeploying
    /// 永远不会把飞机带到 ReleaseWeapon 的判定点，所以每帧再补一次「射程内就发射」。
    /// </summary>
    [HarmonyPatch(typeof(Squadron), "TickAttackDeploying")]
    internal static class TickAttackDeployingStandoffPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Squadron __instance)
        {
            try
            {
                if (__instance == null || __instance.weaponFired) return;
                NewVerAirAttack.TryRelease(__instance);
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// fa18 demo 的空基导弹：反射 <c>PartAircraftMissileRunner.Instance.TryStartAutoAttack(proxy, target)</c>。
    /// demo 没装时只解析一次就永久跳过（可选集成，不影响本体）。
    /// </summary>
    internal static class DemoMissileApi
    {
        private static bool _resolved;
        private static bool _available;
        private static Type _proxyType;
        private static Type _runnerType;
        private static PropertyInfo _instanceProp;
        private static FieldInfo _instanceField;
        private static MethodInfo _tryStart;
        private static bool _logged;

        private static bool Resolve()
        {
            if (_resolved) return _available;
            _resolved = true;
            try
            {
                Type proxy = null;
                Type runner = null;
                foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (proxy == null) proxy = asm.GetType("PartAircraftProxy", false, false);
                        if (runner == null) runner = asm.GetType("PartAircraftMissileRunner", false, false);
                    }
                    catch (Exception) { }
                    if (proxy != null && runner != null) break;
                }

                if (proxy == null || runner == null) return false;
                _proxyType = proxy;
                _runnerType = runner;
                _instanceProp = runner.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _instanceField = runner.GetField("s_instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                _tryStart = runner.GetMethod("TryStartAutoAttack", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _available = (_instanceProp != null || _instanceField != null) && _tryStart != null;
                if (_available && !_logged)
                {
                    _logged = true;
                    Suite.Log.LogInfo("[空袭] 已把导弹发射交给 fa18 demo 模组（PartAircraftMissileRunner）");
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[空袭] 解析 demo 导弹接口失败: " + ex.Message);
            }
            return _available;
        }

        /// <summary>原版空袭运行器实例。</summary>
        internal static object Instance
        {
            get
            {
                try
                {
                    if (_instanceProp != null) return _instanceProp.GetValue(null, null);
                    if (_instanceField != null) return _instanceField.GetValue(null);
                }
                catch (Exception) { }
                return null;
            }
        }

        /// <summary>让飞机对目标发射武器。</summary>
        internal static bool TryLaunch(Aircraft_Rts plane, Ship_Manager target)
        {
            if (plane == null || target == null) return false;
            if (!Resolve()) return false;
            object runner = Instance;
            if (runner == null) return false;
            object proxy = null;
            try { proxy = plane.GetComponent(_proxyType); } catch (Exception) { }
            if (proxy == null)
            {
                try { proxy = plane.GetComponentInChildren(_proxyType, true); } catch (Exception) { }
            }
            if (proxy == null) return false;
            try
            {
                _tryStart.Invoke(runner, new object[] { proxy, target });
                return true;
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[空袭] demo 导弹发射失败，回退直线弹: " + ex.Message);
                return false;
            }
        }
    }
}
