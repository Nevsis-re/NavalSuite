using HarmonyLib;
using UnityEngine;
using ZigRTS;

namespace NavalSuite.Modules.Tactics
{
    /// <summary>
    /// 战术视角下 F1/F2 在原版里会直接退出 RTS（Camera_Cenimatic.KeyUpdate 处理 BattleNormalView / BattleBypassView），
    /// 这里在 RTS 开启时整段拦掉，把 F1~F4 让给 TacticalControl 选舰；按 T 仍可正常退出战术视角。
    /// </summary>
    [HarmonyPatch(typeof(Camera_Cenimatic), "KeyUpdate")]
    internal static class TacticalViewKeyPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            Camera_Tactics camera = Camera_Tactics.Instance;
            return camera == null || !camera.rtsEnabled;
        }
    }

    /// <summary>
    /// 原版只把“玩家自己的舰机”当作可指挥单位（RtsUnit.OwnedByPlayer），
    /// 框选、左键选中、直接攻击/自动瞄准的输入门禁全部看这个属性。
    /// 这里把“同阵营友舰的中队”也视作可指挥：只放宽 RtsUnit_Squadron，绝不改 RtsUnit_Ship 的语义，
    /// 否则友舰会被当成自己的舰、接管/降落等原版 UI 会错乱。
    /// </summary>
    [HarmonyPatch(typeof(RtsUnit_Squadron), "get_OwnedByPlayer")]
    internal static class SquadronOwnedByPlayerPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(RtsUnit_Squadron __instance, ref bool __result)
        {
            if (__instance == null) return true;
            Squadron squadron = __instance.Squadron;
            if (squadron == null) return true;

            Ship_Manager owner = squadron.owner as Ship_Manager;
            if (owner == null || owner.gameObject == null) return true;

            int playerTeam = TacticalControl.PlayerTeamSafe();
            if (playerTeam < 0 || owner.team != playerTeam) return true;

            __result = true;
            return false;
        }
    }

    /// <summary>
    /// 原版左键只允许选中玩家自己的舰；这里让同阵营友舰也能左键选中并接管（F1~F4 的前置操作）。
    /// 右键友舰：让选中集合里属于这艘舰的中队返航降落（原版右键分支要求 OwnedByPlayer，友舰永远不满足）。
    /// </summary>
    [HarmonyPatch(typeof(RtsCommandManager), "OnClickUnit")]
    internal static class TacticalClickAllyPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(RtsUnit clickingUnit, MouseButton button)
        {
            if (clickingUnit == null || clickingUnit.OwnedByPlayer) return true;
            if (button != MouseButton.Left && button != MouseButton.Right) return true;
            if (clickingUnit.Type != UnitType.Ship) return true;

            RtsUnit_Ship shipUnit = clickingUnit as RtsUnit_Ship;
            Ship_Manager ship = shipUnit != null ? shipUnit.Ship : null;
            if (!TacticalControl.IsAllyShipPublic(ship)) return true;

            if (button == MouseButton.Left)
            {
                TacticalControl.SelectAllyShip(ship);
            }
            else
            {
                TacticalControl.ReturnSelectedSquadronsTo(ship);
            }
            return false;
        }
    }
}
