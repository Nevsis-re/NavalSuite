using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// Core 侧的 fa18 桥（m15181）：Radar 程序集不能引用 Air 程序集，所以用静态委托中转。
    /// AirPlus 的 Fa18VisionBridge 每次 Tick 把 fa18 是否可用、三波段判定函数塞进来，
    /// Vision 判定舰船接触时顺手问一句「fa18 中波段雷达看到没有」。
    /// </summary>
    internal static class Fa18Bridge
    {
        /// <summary>远程雷达波段编号。</summary>
        internal const int BandLong = 0;
        /// <summary>中程雷达波段编号。</summary>
        internal const int BandMedium = 1;
        /// <summary>近程雷达波段编号。</summary>
        internal const int BandShort = 2;

        /// <summary>F/A-18 模组桥接是否可用。</summary>
        internal static bool Available;

        /// <summary>按波段查询是否被发现的回调。</summary>
        internal static System.Func<Ship_Manager, int, bool> Spotted;

        /// <summary>由 AirPlus 模块注册桥接回调。</summary>
        internal static void Set(bool available, System.Func<Ship_Manager, int, bool> spotted)
        {
            Available = available;
            Spotted = spotted;
        }

        /// <summary>查询舰船在指定波段是否被发现。</summary>
        internal static bool SpottedByBand(Ship_Manager ship, int band)
        {
            var fn = Spotted;
            if (!Available || fn == null || ship == null) return false;
            try { return fn(ship, band); }
            catch (System.Exception) { return false; }
        }
    }
}