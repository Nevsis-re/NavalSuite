using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 克隆零件的悬停信息面板补丁。
    ///
    /// 原版 ZigUI.UI_PartInfoPanel.InitializePanel 非 mod 分支一律
    /// `Resources.Load&lt;GameObject&gt;("Parts/" + id)`，而克隆件根本没有
    /// Resources/Parts/&lt;新ID&gt; 资源（读档走 vanillaPartMap 命中，不需要资源），
    /// 于是 SetPartData(null) 里 `part.GetComponent&lt;PartAttribute&gt;()` 空引用，
    /// 鼠标在零件库/船坞里悬停 0.5 秒就报一次。这里只做一件事：part 为空时跳过 SetPartData。
    /// </summary>
    [HarmonyPatch(typeof(ZigUI.UI_PartInfoPanel), "SetPartData")]
    internal static class ClonePartInfoNullSafePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(GameObject part)
        {
            try
            {
                return part != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>原版零件缓存刚建好时立刻补克隆补给件（读档前就位，避免零件被判缺失）。</summary>
    [HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
    internal static class SupplyAuraPartsCachedPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                SupplyAura.OnPartsCached();
            }
            catch (Exception)
            {
            }
        }
    }
}