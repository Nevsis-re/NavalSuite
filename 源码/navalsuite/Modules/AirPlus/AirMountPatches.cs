using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 新版（<游戏目录> 0.20.4）缺的三处原生行为，用插件补：
    ///   1) B/TB/DB 机种图标取消（弹药与机种解耦后图标会误导）；
    ///   2) 火箭/导弹的防区外剖面（原版 GetAttackAltitude 只区分 TB→Low、其它→High）；
    ///   3) 挂点收集门禁放宽（原版按 squadronType 只收同族武器，混挂时炸弹/鱼雷会被丢掉）。
    /// 旧版（<旧项目根>）的 ACS 已实现这些（GameCompat.NativeRocketSupport == true），本文件让行。
    /// </summary>
    internal static class AirMountPatches
    {
        /// <summary>是否已输出挂点图标日志。</summary>
        internal static bool IconLogged;
        /// <summary>是否已输出挂点收集日志。</summary>
        internal static bool CollectLogged;

        /// <summary>
        /// 只要游戏 ACS 没有原生火箭/导弹支持就启用。当前发行策略是**不修改游戏源码**，
        /// 所有行为一律走运行时补丁，所以在原版 ACS 上这里恒为 true。
        /// </summary>
        internal static bool IsNewVersion
        {
            get { return !GameCompat.NativeRocketSupport; }
        }

        /// <summary>该中队是否带火箭/导弹（有 attackRange 的挂点）。</summary>
        internal static bool HasStandoff(Squadron sq)
        {
            if (sq == null) return false;
            List<Aircraft_Rts> planes = sq.planeList;
            if (planes == null) return false;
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
                    if (info != null && info.AttackRange > 0f) return true;
                }
            }
            return false;
        }
    }

    /// <summary>取消 B / TB / DB 机种图标（把文本与底色都清掉，保留 F / DM / R）。</summary>
    [HarmonyPatch(typeof(UI_AirplaneTypeTip), "InitializeTip")]
    internal static class LegacyTypeIconPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_AirplaneTypeTip __instance, Aircraft_Rts.AircraftType type)
        {
            try
            {
                if (__instance == null || !AirMountPatches.IsNewVersion) return;

                bool hide = type == Aircraft_Rts.AircraftType.Bomber
                    || type == Aircraft_Rts.AircraftType.DiveBomber
                    || type == Aircraft_Rts.AircraftType.TorpedoBomber;

                if (!hide)
                {
                    // 同一个提示条会被复用：轮到 F / DM / R 时必须恢复显示
                    if (!__instance.gameObject.activeSelf) __instance.gameObject.SetActive(true);
                    return;
                }

                // m19680：以前只清文字和底色，图标另有子 Image / 复用时会残留；
                // 这里直接把整条提示关掉（战斗里 B/DB/TB 的机种标记由本插件自己画）。
                __instance.gameObject.SetActive(false);

                // m21622：这两个成员在原版里是 public，直接取字段，不再反射
                if (__instance.typeText != null) __instance.typeText.text = "";
                if (__instance.bg != null) __instance.bg.enabled = false;

                UI_ZigButton zig = __instance.GetComponent<UI_ZigButton>();
                if (zig != null) zig.tip = "";

                if (!AirMountPatches.IconLogged)
                {
                    AirMountPatches.IconLogged = true;
                    Suite.Log.LogInfo("[A中队] 已取消 B/TB/DB 机种图标（弹药与机种解耦）");
                }
            }
            catch (Exception)
            {
                // 图标只是观感，失败不影响游戏
            }
        }
    }

    /// <summary>火箭 / 导弹：高空接近（防区外发射）。</summary>
    [HarmonyPatch(typeof(SquadronAIHelper), "GetAttackAltitude")]
    internal static class StandoffAltitudePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Squadron __0, ref PathFindingAltitude __result)
        {
            try
            {
                if (__0 == null || !AirMountPatches.IsNewVersion) return;
                if (!AirMountPatches.HasStandoff(__0)) return;
                __result = (PathFindingAltitude)Enum.Parse(typeof(PathFindingAltitude), "High");
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// 挂点收集：原版 ReInitilizeSquadronAirWeapon 按 squadronType 严格过滤
    /// （B/DB 只收 AirWeapon_Bomb、TB 只收 AirWeapon_Torpedo、F 只收机枪），
    /// 火箭/导弹挂点混编时会被整队丢掉 → 插件侧重建为「所有非机枪挂点 + 战斗机机枪」。
    /// </summary>
    [HarmonyPatch(typeof(Squadron), "ReInitilizeSquadronAirWeapon")]
    internal static class CollectAllAirWeaponsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Squadron __instance)
        {
            try
            {
                if (__instance == null || !AirMountPatches.IsNewVersion) return;
                List<Aircraft_Rts> planes = __instance.planeList;
                if (planes == null || planes.Count == 0) return;

                List<AirWeapon> list = new List<AirWeapon>();
                HashSet<AirWeapon> seen = new HashSet<AirWeapon>();
                // 原版只看中队机种；现在单架飞机可以被改成战斗机（船坞挂载编辑器 m14572），
                // 所以任一飞机生效机种是 Fighter 时也要收机枪（m15817）。
                bool fighterSquad = __instance.squadronType == Aircraft_Rts.AircraftType.Fighter;
                for (int p = 0; p < planes.Count && !fighterSquad; p++)
                {
                    Aircraft_Rts probe = planes[p];
                    if (probe == null) continue;
                    if (ExtraSave.EffectiveType(probe) == Aircraft_Rts.AircraftType.Fighter) fighterSquad = true;
                }
                for (int p = 0; p < planes.Count; p++)
                {
                    Aircraft_Rts plane = planes[p];
                    if (plane == null) continue;
                    AirWeapon[] weapons = plane.airWeapons;
                    if (weapons == null) continue;
                    for (int i = 0; i < weapons.Length; i++)
                    {
                        AirWeapon w = weapons[i];
                        if (w == null) continue;
                        // 机枪只在战斗机（或含战斗机的混编队）里收集（攻击机不需要机炮显示/统计）
                        if (w is AirWeapon_MachineGun && !fighterSquad) continue;
                        if (seen.Add(w)) list.Add(w);
                    }
                }

                if (list.Count == 0) return;
                __instance.airWeapons = list.ToArray();  // m21622：原版 public 字段，直接赋值

                if (!AirMountPatches.CollectLogged)
                {
                    AirMountPatches.CollectLogged = true;
                    Suite.Log.LogInfo("[A中队] 挂点收集已放宽：混挂（炸弹/鱼雷/火箭/导弹）不再被机种过滤");
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[A中队] 挂点收集补丁异常: " + ex.Message);
            }
        }
    }
}
