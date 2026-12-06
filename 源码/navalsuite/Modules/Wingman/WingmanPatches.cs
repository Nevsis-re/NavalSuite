using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>
    /// 僚机炮塔目标覆盖：炮塔 AI 的 enemyTarget 每帧都会被 AI_Manager 自己重置，
    /// 所以 Prefix/Postfix 都再写一次玩家锁定的目标。
    /// 目标方法：AI_Manager.AutoTurretUpdate(bool)（反编译确认存在，无重载）。
    /// </summary>
    [HarmonyPatch(typeof(AI_Manager), nameof(AI_Manager.AutoTurretUpdate))]
    internal static class WingmanAITargetPatch
    {
        private static FieldInfo _shipField;

        [HarmonyPrefix]
        private static void Prefix(AI_Manager __instance) { ApplyTarget(__instance); }

        [HarmonyPostfix]
        private static void Postfix(AI_Manager __instance) { ApplyTarget(__instance); }

        private static void ApplyTarget(AI_Manager ai)
        {
            if (ai == null) return;

            if (_shipField == null) _shipField = FieldRef.Find(typeof(AI_Manager), "ship");
            Ship_Manager ship = _shipField != null ? _shipField.GetValue(ai) as Ship_Manager : null;
            if (ship == null || !WingmanManager.IsWingman(ship)) return;
            WingmanData wd = WingmanManager.GetWingman(ship);
            if (wd != null && wd.Detached) return;   // 被玩家接管的舰：炮塔保持自己的 AI 目标
            if (!WingmanModule.CanTakeAim(ship)) return;   // 该组不接管瞄准 → 让 AI 自己找目标

            Ship_Manager player = WingmanManager.PlayerShip;
            Ship_Manager target = player != null ? player.lockShip : null;
            ai.enemyTarget = (target != null && target.isAlive) ? target : null;
        }
    }

    /// <summary>
    /// 锁定同步：玩家从导弹面板点僚机发射架时，TubeLaunchClient 走的是僚机自己的 lockShip，
    /// 这里在发射前把玩家锁定强制写过去（旧版漏编了这个文件，所以以前其实从未生效）。
    /// 目标方法：Weapon_ASMLauncher.TubeLaunchClient(LauncherTube, int)（普通方法，非 Mirror 织入）。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), nameof(Weapon_ASMLauncher.TubeLaunchClient))]
    internal static class WingmanLockSyncPatch
    {
        [HarmonyPriority(Priority.First)]   // 必须早于 Missiles 模块改写发射逻辑的 Prefix
        [HarmonyPrefix]
        private static void Prefix(Weapon_ASMLauncher __instance)
        {
            if (__instance == null) return;

            Ship_Manager owner = __instance.moduleOwner;
            if (owner == null || !WingmanManager.IsWingman(owner)) return;
            if (!WingmanModule.CanTakeMissile(owner)) return;   // 该组不接管导弹 → 保持它自己的锁定

            Ship_Manager player = WingmanManager.PlayerShip;
            Ship_Manager playerLock = player != null ? player.lockShip : null;
            bool hasLock = playerLock != null && playerLock.isAlive;

            if (Suite.Log != null)
            {
                Suite.Log.LogInfo("[NavalSuite] 僚机发射锁定同步：wingman=" + owner.name +
                                  " player=" + (player != null ? player.name : "null") +
                                  " playerLock=" + (hasLock ? playerLock.name : "null"));
            }

            owner.lockShip = hasLock ? playerLock : null;
        }
    }

    /// <summary>
    /// 导弹面板补按钮：给每个僚机的反舰发射架补一个 UI_MissileButton。
    /// Prefix 先清掉已失效的按钮（否则面板 Update 遍历时访问已销毁的 tube 会抛异常，
    /// 而且异常后 Postfix 根本不会执行）；Postfix 再补缺的按钮。
    /// 目标方法：UI_MissilePanel.Update()（私有，非 Mirror 织入）。
    /// </summary>
    [HarmonyPatch(typeof(UI_MissilePanel), "Update")]
    internal static class WingmanMissilePanelPatch
    {
        // 僚机发射架 → 面板按钮。面板换船时会把子按钮收进 buttonPool 复用，
        // 所以这里用 missileLauncher 判断按钮当前是否仍属于我们。
        private static Dictionary<Weapon_ASMLauncher, UI_MissileButton> _buttons =
            new Dictionary<Weapon_ASMLauncher, UI_MissileButton>();
        private static bool _errorLogged;

        [HarmonyPrefix]
        private static void Prefix(UI_MissilePanel __instance)
        {
            try { Prune(__instance); }
            catch (Exception ex) { LogOnce(ex); }
        }

        [HarmonyPostfix]
        private static void Postfix(UI_MissilePanel __instance)
        {
            try { AddMissing(__instance); }
            catch (Exception ex) { LogOnce(ex); }
        }

        private static List<UI_MissileButton> GetButtonList(UI_MissilePanel panel)
        {
            FieldInfo fi = FieldRef.Find(typeof(UI_MissilePanel), "missileBtnList");
            return fi != null ? fi.GetValue(panel) as List<UI_MissileButton> : null;
        }

        /// <summary>清掉已销毁/已被面板回收的按钮，避免面板遍历到死对象。</summary>
        private static void Prune(UI_MissilePanel panel)
        {
            if (_buttons.Count == 0) return;

            List<UI_MissileButton> list = GetButtonList(panel);
            if (list == null) return;

            // 已销毁的按钮必须先摘掉：面板 Update 遍历时访问它们的 tube 会抛异常
            list.RemoveAll(b => b == null);

            Dictionary<Weapon_ASMLauncher, UI_MissileButton> next =
                new Dictionary<Weapon_ASMLauncher, UI_MissileButton>(_buttons.Count);

            foreach (KeyValuePair<Weapon_ASMLauncher, UI_MissileButton> kv in _buttons)
            {
                UI_MissileButton btn = kv.Value;
                if (btn == null) continue;

                bool usable = btn.missileLauncher != null && btn.tube != null && btn.tube.launcher != null;
                if (!usable)
                {
                    // 发射架/导弹槽没了：按钮必须从面板列表里摘掉，否则面板 Update 会访问已销毁对象
                    if (list.Contains(btn)) list.Remove(btn);
                    btn.gameObject.SetActive(false);
                    continue;
                }

                // 面板把按钮回收给了别人的船：我们的记录作废，但按钮本身是面板的，别动
                if (kv.Key == null || btn.missileLauncher != kv.Key) continue;

                if (!list.Contains(btn)) list.Add(btn);
                if (!btn.gameObject.activeSelf) btn.gameObject.SetActive(true);
                next[kv.Key] = btn;
            }

            _buttons = next;
        }

        private static void AddMissing(UI_MissilePanel panel)
        {
            List<UI_MissileButton> list = GetButtonList(panel);
            Transform content = panel.content;
            GameObject resource = panel.resource;
            if (list == null || content == null || resource == null) return;

            int added = 0;
            List<WingmanData> wingmen = WingmanManager.Wingmen;

            for (int wi = 0; wi < wingmen.Count; wi++)
            {
                WingmanData w = wingmen[wi];
                Ship_Manager ship = w != null ? w.Ship : null;
                if (ship == null || !ship.isAlive || ship.missileLaunchers == null) continue;

                Weapon_ASMLauncher[] launchers = ship.missileLaunchers;
                for (int li = 0; li < launchers.Length; li++)
                {
                    Weapon_ASMLauncher launcher = launchers[li];
                    if (launcher == null) continue;
                    if (launcher.warheadType == Weapon_ASMLauncher.WarheadType.AA) continue;
                    if (launcher.tubes == null) continue;

                    UI_MissileButton existing;
                    if (_buttons.TryGetValue(launcher, out existing) &&
                        existing != null && existing.missileLauncher == launcher)
                    {
                        if (!list.Contains(existing)) list.Add(existing);
                        if (!existing.gameObject.activeSelf) existing.gameObject.SetActive(true);
                        continue;
                    }

                    LauncherTube firstTube = FindFirstLoadedTube(launcher);
                    if (firstTube == null) continue;

                    GameObject go = UnityEngine.Object.Instantiate(resource, content);
                    go.SetActive(true);
                    UI_MissileButton btn = go.GetComponent<UI_MissileButton>();
                    if (btn == null) { UnityEngine.Object.Destroy(go); continue; }

                    btn.InitializeMissileButton(ship.name + " · " + launcher.name, 0, firstTube,
                                                launcher, launcher.warheadType);
                    list.Add(btn);
                    _buttons[launcher] = btn;

                    // 发射架的所有槽位按钮都指向这一个（发射时会用 tube 里的引用）
                    LauncherTube[] tubes = launcher.tubes;
                    for (int t = 0; t < tubes.Length; t++)
                    {
                        LauncherTube tube = tubes[t];
                        if (tube == null || tube.singleMissileList == null) continue;
                        for (int i = 0; i < tube.singleMissileList.Count; i++)
                        {
                            if (tube.singleMissileList[i] != null) tube.singleMissileList[i].button = btn;
                        }
                    }

                    added++;
                }
            }

            if (added > 0 && Suite.Log != null)
                Suite.Log.LogInfo("[NavalSuite] 导弹面板补充 " + added + " 个僚机发射架按钮（已知 " + _buttons.Count + "）");
        }

        private static LauncherTube FindFirstLoadedTube(Weapon_ASMLauncher launcher)
        {
            LauncherTube[] tubes = launcher.tubes;
            for (int t = 0; t < tubes.Length; t++)
            {
                LauncherTube tube = tubes[t];
                if (tube == null || tube.singleMissileList == null || tube.singleMissileList.Count == 0) continue;
                return tube;
            }
            return null;
        }

        private static void LogOnce(Exception ex)
        {
            if (_errorLogged) return;
            _errorLogged = true;
            if (Suite.Log != null) Suite.Log.LogError("[NavalSuite] 僚机导弹面板补丁异常（后续不再报）: " + ex);
        }
    }

    /// <summary>
    /// 禁止僚机 AI 自动打反舰导弹（否则它们会隔着半张地图乱射）。
    /// 防空（AntiFlyObjectUpdate）保持原样。
    /// 目标方法：OtherWeapon_Manager.AntiShipUpdate()（私有，非 Mirror 织入）。
    /// </summary>
    [HarmonyPatch(typeof(OtherWeapon_Manager), "AntiShipUpdate")]
    internal static class WingmanNoAutoASMPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(OtherWeapon_Manager __instance)
        {
            if (__instance == null) return true;
            Ship_Manager ship = __instance.shipManager;
            if (ship == null) return true;
            if (!WingmanManager.IsWingman(ship)) return true;
            return !WingmanModule.CanTakeMissile(ship);   // 接管导弹时才禁止它自主反舰
        }
    }

    /// <summary>
    /// 僚机航母不自主起飞/不自主攻击，但保留战斗机拦截（TickFighters）。
    /// 目标方法：SquadronCommandAI.Tick(float)（必须带 typeof(float)，另有 Tick(Ship_Manager,float)）。
    /// </summary>
    [HarmonyPatch(typeof(SquadronCommandAI), nameof(SquadronCommandAI.Tick), typeof(float))]
    internal static class WingmanSquadronCommandPatch
    {
        private static MethodInfo _tickFighters;
        private static bool _warned;

        [HarmonyPrefix]
        private static bool Prefix(SquadronCommandAI __instance)
        {
            if (__instance == null) return true;

            FieldInfo fi = FieldRef.Find(typeof(SquadronCommandAI), "squadronOwner");
            ISquadronOwner owner = fi != null ? fi.GetValue(__instance) as ISquadronOwner : null;
            Ship_Manager ship = owner as Ship_Manager;
            if (ship == null || !WingmanManager.IsWingman(ship)) return true;

            if (_tickFighters == null) _tickFighters = AccessTools.Method(typeof(SquadronCommandAI), "TickFighters");
            if (_tickFighters != null)
            {
                try { _tickFighters.Invoke(__instance, null); }
                catch (Exception ex)
                {
                    if (!_warned)
                    {
                        _warned = true;
                        if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 调用 TickFighters 失败（此后不再报）: " + ex.Message);
                    }
                }
            }
            else if (!_warned)
            {
                _warned = true;
                if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 找不到 SquadronCommandAI.TickFighters，僚机航母将不保留战斗机拦截");
            }

            return false;   // 拦掉自主起飞/自主找目标
        }
    }

    /// <summary>
    /// 玩家起飞某编号中队时，僚机同号中队跟着起飞；僚机自己的自主起飞一律拒绝。
    /// 目标方法：Ship_Manager.SquadSortie(int)（带 typeof(int)，避免和 ISquadronOwner.SquadSortie(ISquad) 混淆）。
    /// </summary>
    [HarmonyPatch(typeof(Ship_Manager), nameof(Ship_Manager.SquadSortie), typeof(int))]
    internal static class WingmanSquadSortiePatch
    {
        /// <summary>是否正在同步发射状态。</summary>
        public static bool IsSyncLaunch;

        [HarmonyPrefix]
        private static bool Prefix(Ship_Manager __instance, ref bool __result)
        {
            if (__instance != null && !IsSyncLaunch && !NavalSuite.Modules.Tactics.TacticalControl.IsPlayerControlled(__instance) && WingmanManager.IsWingman(__instance))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPostfix]
        private static void Postfix(Ship_Manager __instance, int squadId, bool __result)
        {
            if (!__result || __instance == null || __instance != WingmanManager.PlayerShip) return;

            for (int i = 0; i < WingmanManager.Wingmen.Count; i++)
            {
                WingmanData w = WingmanManager.Wingmen[i];
                if (w == null || w.Ship == null || !w.Ship.isAlive) continue;

                IsSyncLaunch = true;
                try { w.Ship.SquadSortie(squadId); }
                finally { IsSyncLaunch = false; }
            }
        }
    }

    /// <summary>
    /// 接管僚机油门：按到编队点的水平距离分档给油门并平滑过渡，玩家自己的船不受影响。
    /// 目标方法：Ship_Manager.UpdateThruster()（私有，非 Mirror 织入）。
    /// </summary>
    [HarmonyPatch(typeof(Ship_Manager), "UpdateThruster")]
    internal static class WingmanThrottleHoldPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Ship_Manager __instance)
        {
            WingmanData w = WingmanManager.GetWingman(__instance);
            if (w == null || !w.Enabled || w.Detached) return true;

            Vector3 target = __instance.autoPilotTarget;
            if (target == Vector3.zero) return true;

            float dist = WingmanManager.HorizontalDistance(__instance.transform.position, target);

            float desired;
            if (dist > WingmanModule.ThrottleFullDistance) desired = 1f;
            else if (dist > WingmanModule.ThrottleCruiseDistance)
            {
                float span = Mathf.Max(1f, WingmanModule.ThrottleFullDistance - WingmanModule.ThrottleCruiseDistance);
                desired = Mathf.Lerp(WingmanModule.ThrottleCruise, 1f,
                                     (dist - WingmanModule.ThrottleCruiseDistance) / span);
            }
            else if (dist > WingmanModule.ThrottleStopDistance) desired = WingmanModule.ThrottleCruise;
            else desired = 0f;

            float step = WingmanModule.ThrottleSlewSeconds /
                         Mathf.Max(0.1f, __instance.shipEngineFullTime) * Time.fixedDeltaTime;
            float next = Mathf.MoveTowards(__instance.gearIndex, desired, step);

            __instance.Thruster(next);
            w.Arrived = dist < WingmanModule.ThrottleStopDistance;

            return false;   // 跳过原 UpdateThruster
        }
    }
}
