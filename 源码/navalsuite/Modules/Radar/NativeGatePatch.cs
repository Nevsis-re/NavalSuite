using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Radar
{
    /// <summary>
    /// 新版游戏的「原生门控」补丁。
    ///
    /// 旧版（<旧项目根>）是我们重建过的 Assembly-CSharp，里面直接加了
    /// Ship_Manager.playerRadarContact / playerVisualContact + 原生门控代码，
    /// 所以旧版不需要这里的任何补丁。
    /// 新版（<游戏目录> 0.20.4）是原版编译，玩家要求「不改 ACS、尽量插件化」，
    /// 因此这里用 Harmony 把插件侧算出的接触状态（GameCompat.RadarContact）
    /// 打到原版 UI / 锁定 / AI 的入口上。
    ///
    /// 所有补丁在旧版（GameCompat.HasNativeContacts == true）里都直接放行，
    /// 保证同一份插件在新旧版本行为一致。
    /// </summary>
    internal static class NativeGate
    {
        /// <summary>旧版有原生接触字段（= 不需要 Harmony 门控）。</summary>
        internal static bool UseNativeFields
        {
            get { return GameCompat.HasNativeContacts; }
        }

        /// <summary>取玩家阵营编号，失败时返回 -1。</summary>
        internal static int PlayerTeam()
        {
            try
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                if (rt != null) return rt.GetPlayerTeam();
            }
            catch (Exception) { }
            return -1;
        }

        /// <summary>这条船现在该不该显示 UI（血条/名字/距离/雷达点/攻击指示器）。</summary>
        internal static bool UiVisible(Ship_Manager ship)
        {
            if (ship == null) return false;
            if (UseNativeFields) return GameCompat.RadarContact(ship);
            return GameCompat.RadarContact(ship);
        }
    }

    // ---------------- 头顶信息板（血量/名称/距离） ----------------

    /// <summary>头顶信息板（血量、名称、距离）的原版字段补丁。</summary>
    [HarmonyPatch(typeof(UI_OthershipInfo), "LateUpdate")]
    internal static class OthershipInfoGatePatch
    {
        private static readonly FieldInfo ShipField = AccessTools.Field(typeof(UI_OthershipInfo), "shipManager");
        private static readonly FieldInfo CanvasField = AccessTools.Field(typeof(UI_OthershipInfo), "canvasGroup");

        private static void Postfix(UI_OthershipInfo __instance)
        {
            if (NativeGate.UseNativeFields) return;
            if (__instance == null) return;
            try
            {
                CspApi.Init();
                Ship_Manager ship = CspApi.GetShipManager != null
                    ? CspApi.GetShipManager(__instance)
                    : (ShipField != null ? ShipField.GetValue(__instance) as Ship_Manager : null);
                if (ship == null) return;
                if (ship.team == NativeGate.PlayerTeam()) return;
                if (!GameCompat.RadarContact(ship))
                {
                    CanvasGroup canvas = CspApi.GetCanvasGroup != null
                        ? CspApi.GetCanvasGroup(__instance)
                        : (CanvasField != null ? CanvasField.GetValue(__instance) as CanvasGroup : null);
                    if (canvas != null) canvas.alpha = 0f;
                }
            }
            catch (Exception) { }
        }
    }

    // ---------------- 零件血条 ----------------

    /// <summary>零件血条的原版字段补丁。</summary>
    [HarmonyPatch(typeof(UI_PartHPVisualizer), "LateUpdate")]
    internal static class PartHpGatePatch
    {
        private static readonly FieldInfo MapField =
            AccessTools.Field(typeof(UI_PartHPVisualizer), "partHPLabelMap");

        private static void Postfix(UI_PartHPVisualizer __instance)
        {
            if (NativeGate.UseNativeFields) return;
            if (__instance == null) return;
            try
            {
                CspApi.Init();
                IDictionary map = CspApi.GetPartHpMap != null
                    ? CspApi.GetPartHpMap(__instance)
                    : (MapField != null ? MapField.GetValue(__instance) as IDictionary : null);
                if (map == null) return;
                foreach (DictionaryEntry entry in map)
                {
                    PartAttribute pa = entry.Key as PartAttribute;
                    Component label = entry.Value as Component;
                    if (pa == null || label == null) continue;
                    Ship_Manager ship = pa.owner;
                    bool show = ship == null || ship.team == NativeGate.PlayerTeam() || GameCompat.RadarContact(ship);
                    if (label.gameObject.activeSelf != show) label.gameObject.SetActive(show);
                }
            }
            catch (Exception) { }
        }
    }

    // ---------------- 雷达小点 ----------------

    /// <summary>雷达小点的原版字段补丁。</summary>
    [HarmonyPatch(typeof(UI_Radar), "UpdateRadar")]
    internal static class RadarDotGatePatch
    {
        // radarDotMap 是 private 字典，只能反射读；但 UI_Radar.RadarDot 本身是 public 嵌套类，
        // 拿到值以后直接用 dot.uiDot，不再是两层 FieldInfo（m21622）。
        private static readonly FieldInfo MapField =
            AccessTools.Field(typeof(UI_Radar), "radarDotMap");

        private static void Postfix(UI_Radar __instance)
        {
            if (NativeGate.UseNativeFields) return;
            if (__instance == null) return;
            try
            {
                CspApi.Init();
                IDictionary map = CspApi.GetRadarDotMap != null
                    ? CspApi.GetRadarDotMap(__instance)
                    : (MapField != null ? MapField.GetValue(__instance) as IDictionary : null);
                if (map == null) return;
                int playerTeam = NativeGate.PlayerTeam();
                foreach (DictionaryEntry entry in map)
                {
                    Ship_Manager ship = entry.Key as Ship_Manager;
                    UI_Radar.RadarDot dot = entry.Value as UI_Radar.RadarDot;
                    if (ship == null || dot == null) continue;
                    if (ship.team == playerTeam || GameCompat.RadarContact(ship)) continue;
                    GameObject uiDot = dot.uiDot;
                    if (uiDot != null && uiDot.activeSelf) uiDot.SetActive(false);
                }
            }
            catch (Exception) { }
        }
    }

    // ---------------- 锁定 ----------------

    /// <summary>锁定舰船时按视野拦截。</summary>
    [HarmonyPatch(typeof(Weapon_Camera), "LockShip")]
    internal static class LockShipGatePatch
    {
        private static bool Prefix(Ship_Manager __0)
        {
            if (NativeGate.UseNativeFields) return true;
            try
            {
                if (!Vision.AffectsLock) return true;
                Ship_Manager ship = __0;
                if (ship == null) return true;
                if (ship.team == NativeGate.PlayerTeam()) return true;
                if (!GameCompat.RadarContact(ship)) return false;
                // m24256：只有 X 波段/可见光（BandOf==0）能锁定；S 波段只显示 UI、米波只显示尺寸。
                if (Vision.BandLockNeedsX && Vision.BandOf(ship) != 0)
                {
                    Vision.NoteBandLockBlocked(ship);
                    return false;
                }
                return true;
            }
            catch (Exception) { }
            return false;
        }
    }

    /// <summary>锁定机队时按视野拦截。</summary>
    [HarmonyPatch(typeof(Weapon_Camera), "LockSquadron")]
    internal static class LockSquadronGatePatch
    {
        private static bool Prefix(Squadron __0)
        {
            if (NativeGate.UseNativeFields) return true;
            try
            {
                if (!Vision.AffectsLock) return true;
                Squadron sq = __0;
                if (sq == null) return true;
                ISquadronOwner owner = sq.owner;
                int playerTeam = NativeGate.PlayerTeam();
                if (owner != null && owner.Team == playerTeam) return true;
                if (owner != null && Vision.IsPosSpotted(playerTeam, owner.Position, true)) return true;
            }
            catch (Exception) { }
            return false;
        }
    }

    /// <summary>每帧检查锁定目标是否仍然可见。</summary>
    [HarmonyPatch(typeof(Weapon_Camera), "TickLockTarget")]
    internal static class TickLockGatePatch
    {
        private static void Postfix(Weapon_Camera __instance)
        {
            if (NativeGate.UseNativeFields) return;
            if (__instance == null) return;
            try
            {
                // m21622：lockShip 在原版里是 public 字段，直接读，不再反射
                Ship_Manager locked = __instance.lockShip;
                if (locked == null) return;
                if (locked.team == NativeGate.PlayerTeam()) return;
                if (!GameCompat.RadarContact(locked)) { __instance.UnlockShip(); return; }
                // m24256：目标已经飘出 X 波段（只剩 S/米波可见）时自动解锁。
                if (Vision.BandLockNeedsX && Vision.BandOf(locked) != 0) __instance.UnlockShip();
            }
            catch (Exception) { }
        }
    }

    // ---------------- AI 选目标 ----------------

    /// <summary>AI 选目标时过滤不可见目标。</summary>
    [HarmonyPatch(typeof(Enemy_Manager), "BestTargetFrom")]
    internal static class AiTargetGatePatch
    {
        private static void Postfix(Enemy_Manager __instance, ref Ship_Manager __result)
        {
            if (NativeGate.UseNativeFields) return;
            try
            {
                if (!Vision.AffectsAI) return;
                if (__result == null) return;
                int team = NativeGate.PlayerTeam();
                if (__result.team == team) return;
                if (!GameCompat.RadarContact(__result)) __result = null;
            }
            catch (Exception) { }
        }
    }
}
