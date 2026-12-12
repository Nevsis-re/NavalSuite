using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 「克隆飞机没法起飞」的根治补丁。
    ///
    /// 证据链（全部有 file:line）：
    ///   1) AircraftCloneService.cs:132  clone.SetActive(false)      —— 克隆模板必须关着
    ///   2) Mod_Manager.cs:1859-1863     非 mod 分支的 CustomInstantiate 实例化后没有再 SetActive(true)
    ///      （只有 mod 分支 :1865-1867 才有），所以克隆实例从出生起就是 inactive
    ///   3) inactive 的 GameObject 不跑 Awake → Aircraft_Rts.thisAnimator / 各缓存字段全是 null
    ///   4) Squadron.cs:750 又「先 InitializeAircraft()、后 SetActive(true)」——顺序正好反了
    ///   5) Aircraft_Rts.cs:346 animator = GetComponentInChildren<Animator>() 对 inactive 返回 null
    ///      → :347 animator.logWarnings 空引用 → 异常从 Ship_Manager.UserCode_RpcSquadSortie 里抛出
    ///   6) Player.log:1045 "Disconnecting connId=0 to prevent exploits from an Exception in MessageHandler"
    ///      → Mirror 把客户端踢了，表现就是点了出击没反应 / 掉线
    ///
    /// 修法：实例化出来的飞机如果关着，就立刻点亮（等价于原版对 mod 零件的处理）。
    /// 只碰含 Aircraft_Rts 的对象，其它零件保持原状（船坞里隐藏零件会把 activeSelf 置 false，不能乱开）。
    /// </summary>
    internal static class AircraftActivate
    {
        /// <summary>确保飞机实例处于激活状态。</summary>
        internal static void EnsureActive(GameObject go, string where)
        {
            if (go == null) return;
            if (go.activeSelf) return;
            if (go.GetComponent<Aircraft_Rts>() == null) return;

            go.SetActive(true);
            Suite.Log.LogInfo("[AirPlus] 飞机实例 " + go.name + " 出生时是关闭状态（" + where + "），已激活；"
                     + "否则 Awake 不跑，出击时 InitializeAircraft 会空引用并把客户端踢下线");
        }
    }

    /// <summary>飞机实例化后自动激活。</summary>
    [HarmonyPatch(typeof(Mod_Manager), "CustomInstantiate")]
    internal static class AircraftActivateOnInstantiatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameObject __result)
        {
            try
            {
                if (__result == null) return;
                Aircraft_Rts ac = __result.GetComponent<Aircraft_Rts>();
                if (ac == null) return;
                // 第三方插件（如航空工坊）的机型可能故意保持 inactive 当模板，原样保留不点亮
                if (!AircraftTypeConfig.IsManaged(ac)) return;
                AircraftActivate.EnsureActive(__result, "Mod_Manager.CustomInstantiate");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 激活飞机实例失败: " + e.Message);
            }
        }
    }
}
