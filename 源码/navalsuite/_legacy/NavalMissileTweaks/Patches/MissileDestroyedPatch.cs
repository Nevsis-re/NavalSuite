using HarmonyLib;
using Mirror;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches
{
    /// <summary>
    /// 挂客户端接收端（InvokeUserCode_*），而不是发送端（Rpc*）。
    /// 保证单机 host 模式下客户端处理销毁逻辑时也触发清理。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_GenericMissile), "InvokeUserCode_RpcDestroyMissile")]
    internal static class MissileDestroyedPatch
    {
        [HarmonyPostfix]
        static void Postfix(NetworkBehaviour obj)
        {
            var m = obj as Weapon_GenericMissile;
            if (m == null) return;
            Plugin.Log.LogInfo($"[Salvo-Dbg] RpcDestroyMissile received netId={m.netId}");
            SalvoManager.NotifyResolved(m);
        }
    }

    /// <summary>导弹落水后通知齐射管理器结算。</summary>
    [HarmonyPatch(typeof(Weapon_GenericMissile), "InvokeUserCode_RpcHitWater")]
    internal static class MissileHitWaterPatch
    {
        [HarmonyPostfix]
        static void Postfix(NetworkBehaviour obj)
        {
            var m = obj as Weapon_GenericMissile;
            if (m == null) return;
            Plugin.Log.LogInfo($"[Salvo-Dbg] RpcHitWater received netId={m.netId}");
            SalvoManager.NotifyResolved(m);
        }
    }
}