namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 把 Fa18Adapter 的三波段雷达判定注册到 Core 的 Fa18Bridge 上（m15181）。
    /// 每帧调用，内部只在结果变化时写一次；fa18 缺席或 datalink.txt 关掉
    /// 「中波段算视野」（global.mediumBandGivesVision = 0）时，Vision 走原版路径。
    /// </summary>
    internal static class Fa18VisionBridge
    {
        private static bool _registered;
        private static bool _first = true;

        /// <summary>把中波段视野注册到统一信息链。</summary>
        internal static void Tick()
        {
            // 火控雷达是信息链的前置条件：没有火控雷达时中波段不再直接算「看见」
            bool on = Fa18Adapter.Available && Fa18Tuning.MediumBandGivesVision &&
                      NavalSuite.FireControlRadar.PlayerReady;
            if (_first || on != _registered)
            {
                _first = false;
                _registered = on;
                NavalSuite.Fa18Bridge.Set(on, on ? Fa18Adapter.SpottedByBand : null);
            }
        }
    }
}
