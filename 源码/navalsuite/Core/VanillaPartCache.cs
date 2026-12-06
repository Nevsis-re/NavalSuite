using System.Collections;

namespace NavalSuite
{
    /// <summary>
    /// 原版零件缓存（Mod_Manager.vanillaPartMap / vanillaPartList）的统一访问点。
    ///
    /// 这两个字段是私有的，只能反射取；原先放在航空模块（AircraftCloneService）里，
    /// 但船坞模块（CavityCut）也需要它 —— 为了让「航空」和「船坞」两个 dll 互不依赖，
    /// 把反射访问下沉到 Core，双方都只依赖 Core。
    /// </summary>
    internal static class VanillaPartCache
    {
        /// <summary>有人往缓存里加了零件，需要刷新码头零件库列表（由主循环统一处理一次）。</summary>
        internal static bool RefreshRequested;

        /// <summary>反射取 Mod_Manager 的原版零件映射。</summary>
        internal static IDictionary Map(Mod_Manager mm)
        {
            if (mm == null) return null;
            var field = FieldRef.Find(typeof(Mod_Manager), "vanillaPartMap");
            return field?.GetValue(mm) as IDictionary;
        }

        /// <summary>反射取 Mod_Manager 的原版零件列表。</summary>
        internal static IList List(Mod_Manager mm)
        {
            if (mm == null) return null;
            var field = FieldRef.Find(typeof(Mod_Manager), "vanillaPartList");
            return field?.GetValue(mm) as IList;
        }

        /// <summary>把「需要刷新零件库」的请求取走（取走即清零，避免每帧重复刷新）。</summary>
        internal static bool TakeRefreshRequest()
        {
            if (!RefreshRequested) return false;
            RefreshRequested = false;
            return true;
        }
    }
}
