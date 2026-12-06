using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// 启动器可以往 Assembly-CSharp 里注入一个公开门面 <c>NaSApi.Api</c>（见启动器「程序集接口」页）。
    /// 门面里每个成员都是一对 static 方法：<c>Get_类型_字段(self)</c> / <c>Set_类型_字段(self, value)</c>，
    /// 用同程序集内的 IL 直接读写私有字段，所以插件只绑一次委托就能像原生 API 一样用，不用每帧反射。
    /// 没打补丁的游戏里门面不存在，这里全部返回 null，调用方自动退回原来的 FieldRef 反射路径。
    /// </summary>
    internal static class CspApi
    {
        /// <summary>获取舰船管理器的委托。</summary>
        internal delegate Ship_Manager GetShipManagerDel(UI_OthershipInfo self);
        /// <summary>获取画布组的委托。</summary>
        internal delegate CanvasGroup GetCanvasGroupDel(UI_OthershipInfo self);
        /// <summary>获取零件血量文本表的委托。</summary>
        internal delegate Dictionary<PartAttribute, Text> GetPartHpMapDel(UI_PartHPVisualizer self);
        /// <summary>获取雷达点表的委托。</summary>
        internal delegate Dictionary<Ship_Manager, UI_Radar.RadarDot> GetRadarDotMapDel(UI_Radar self);
        /// <summary>获取原版零件映射的委托。</summary>
        internal delegate Dictionary<string, PartAttribute> GetVanillaPartMapDel(Mod_Manager self);
        /// <summary>获取原版零件列表的委托。</summary>
        internal delegate List<PartAttribute> GetVanillaPartListDel(Mod_Manager self);

        /// <summary>CSP API 是否已成功绑定。</summary>
        internal static bool Ready { get; private set; }

        /// <summary>已绑定的舰船管理器取值方法。</summary>
        internal static GetShipManagerDel GetShipManager;
        /// <summary>已绑定的画布组取值方法。</summary>
        internal static GetCanvasGroupDel GetCanvasGroup;
        /// <summary>已绑定的零件血量表取值方法。</summary>
        internal static GetPartHpMapDel GetPartHpMap;
        /// <summary>已绑定的雷达点表取值方法。</summary>
        internal static GetRadarDotMapDel GetRadarDotMap;
        /// <summary>已绑定的原版零件映射取值方法。</summary>
        internal static GetVanillaPartMapDel GetVanillaPartMap;
        /// <summary>已绑定的原版零件列表取值方法。</summary>
        internal static GetVanillaPartListDel GetVanillaPartList;

        private static bool _tried;
        private static Type _api;
        private static int _bound;

        /// <summary>从 Assembly-CSharp 反射查找并绑定 NaSApi。</summary>
        internal static void Init()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                _api = Type.GetType("NaSApi.Api, Assembly-CSharp", false);
                if (_api == null)
                {
                    Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < all.Length && _api == null; i++)
                    {
                        Assembly a = all[i];
                        if (a == null) continue;
                        if (a.GetName().Name != "Assembly-CSharp") continue;
                        _api = a.GetType("NaSApi.Api", false);
                    }
                }

                if (_api == null) return;

                GetShipManager = Bind<GetShipManagerDel>("Get_UI_OthershipInfo_shipManager");
                GetCanvasGroup = Bind<GetCanvasGroupDel>("Get_UI_OthershipInfo_canvasGroup");
                GetPartHpMap = Bind<GetPartHpMapDel>("Get_UI_PartHPVisualizer_partHPLabelMap");
                GetRadarDotMap = Bind<GetRadarDotMapDel>("Get_UI_Radar_radarDotMap");
                GetVanillaPartMap = Bind<GetVanillaPartMapDel>("Get_Mod_Manager_vanillaPartMap");
                GetVanillaPartList = Bind<GetVanillaPartListDel>("Get_Mod_Manager_vanillaPartList");

                _bound = (GetShipManager != null ? 1 : 0) + (GetCanvasGroup != null ? 1 : 0)
                       + (GetPartHpMap != null ? 1 : 0) + (GetRadarDotMap != null ? 1 : 0)
                       + (GetVanillaPartMap != null ? 1 : 0) + (GetVanillaPartList != null ? 1 : 0);
                Ready = _bound > 0;

                if (Suite.Log != null)
                {
                    if (Ready)
                        Suite.Log.LogInfo("[接口] 已接入启动器注入的 NaSApi 门面：" + _bound + " 个访问器改为直连（不再每帧反射）。");
                    else
                        Suite.Log.LogInfo("[接口] 找到 NaSApi 门面但没有可用的访问器（可能是旧版补丁）。");
                }
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[接口] 接入门面失败，继续走反射：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static T Bind<T>(string name) where T : class
        {
            try
            {
                MethodInfo mi = _api.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
                if (mi == null) return null;
                return Delegate.CreateDelegate(typeof(T), mi) as T;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
