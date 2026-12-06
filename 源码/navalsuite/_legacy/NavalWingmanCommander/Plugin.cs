using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NavalWingmanCommander
{
    /// <summary>Naval Wingman Commander 插件入口。</summary>
    [BepInPlugin("yourname.navalwingman", "Naval Wingman Commander", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>插件日志。</summary>
        public static ManualLogSource Log;

        /// <summary>识别僚机部件的 ID 列表。</summary>
        public static ConfigEntry<string> WingmanPartIds;
        /// <summary>开关指挥面板的按键。</summary>
        public static ConfigEntry<KeyCode> PanelKey;
        /// <summary>默认编队距离，单位米。</summary>
        public static ConfigEntry<float> DefaultDistance;
        /// <summary>默认编队方位角。</summary>
        public static ConfigEntry<float> DefaultBearing;
        /// <summary>是否用后台线程计算编队。</summary>
        public static ConfigEntry<bool> UseBackgroundThreading;
        /// <summary>重扫僚机的帧间隔。</summary>
        public static ConfigEntry<int>  RescanIntervalFrames;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            WingmanPartIds = Config.Bind("General", "WingmanPartIds", "940019,940023",
                "用于识别僚机的部件 ID，逗号分隔。任何 GameObject 名称包含该 ID 的 Module 会被视为僚机部件。");

            PanelKey = Config.Bind("General", "PanelKey", KeyCode.F9,
                "打开/关闭指挥面板的按键。");

            DefaultDistance = Config.Bind("Formation", "DefaultDistance", 800f,
                "默认编队距离（米）。");

            DefaultBearing = Config.Bind("Formation", "DefaultBearing", -45f,
                "默认编队方位角（度，0 = 正前方，正值 = 右舷）。");

            UseBackgroundThreading = Config.Bind("Performance", "UseBackgroundThreading", true,
                "在后台线程计算编队位置。若遇到异常可关闭。");

            RescanIntervalFrames = Config.Bind("Performance", "RescanIntervalFrames", 120,
                "每隔多少帧扫描一次全场舰船以发现新僚机。120 ≈ 2 秒。");

            _harmony = new Harmony("yourname.navalwingman");
            _harmony.PatchAll();

            gameObject.AddComponent<WingmanTicker>();
            gameObject.AddComponent<CommandUI>();

            if (UseBackgroundThreading.Value)
                FormationWorker.Start();

            Log.LogInfo("Naval Wingman Commander loaded.");
        }

        private void OnDestroy()
        {
            FormationWorker.Stop();
            _harmony?.UnpatchSelf();
        }
    }
}