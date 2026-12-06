using HarmonyLib;

namespace NavalArtPlus.Patches
{
    /// <summary>改写中队容量计算，去掉原版编队容量钳制。</summary>
    [HarmonyPatch(typeof(Squadron), nameof(Squadron.GetCapacity))]
    internal static class SquadronPatch
    {
        static void Postfix(Aircraft_Rts.AircraftType squadronType,
                            SquadronFormation.Type formation,
                            int modifier,
                            ref int __result)
        {
            // 移除原版对 formation capacity 的 Clamp
            // 用 GetTypeCapacity + modifier 作为最终容量，最小 1
            int typeCapacity = Squadron.GetTypeCapacity(squadronType);
            __result = System.Math.Max(1, typeCapacity + modifier);
        }
    }
}