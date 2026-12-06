using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>ASM 发射器 Awake 后输出对象路径。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "Awake")]
    internal static class DiagnoseASMAwake
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance)
        {
            DumpHelper.Dump("ASM.Awake", __instance.gameObject);
        }
    }

    /// <summary>ASM 初始化后输出对象路径。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "InitializeMissileLauncher")]
    internal static class DiagnoseASMInit
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance)
        {
            DumpHelper.Dump("ASM.InitLauncher", __instance.gameObject);
        }
    }

    /// <summary>炮塔 Awake 后输出对象路径。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "Awake")]
    internal static class DiagnoseTurretAwake
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance)
        {
            DumpHelper.Dump("Turret.Awake", __instance.gameObject);
        }
    }

    /// <summary>炮塔初始化后输出对象路径。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "InitializeTurret")]
    internal static class DiagnoseTurretInit
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance)
        {
            DumpHelper.Dump("Turret.Init", __instance.gameObject);
        }
    }

    /// <summary>诊断日志工具。</summary>
    internal static class DumpHelper
    {
        /// <summary>输出对象名称与最多八层父级路径。</summary>
        public static void Dump(string tag, GameObject go)
        {
            if (go == null) return;

            string path = go.name;
            var t = go.transform.parent;
            int depth = 0;
            while (t != null && depth < 8)
            {
                path = t.name + "/" + path;
                t = t.parent;
                depth++;
            }

            Plugin.Log.LogInfo($"[Diag] {tag}: name='{go.name}' path='{path}'");
        }
    }
}