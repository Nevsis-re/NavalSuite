using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Suilt.RgbLight
{
    /// <summary>
    /// 独立插件：灯射线光效 + RGB 灯块（零件 2991）。
    /// 不依赖 suilt.NavalSuite，也不往 NavalSuite 的配置表里写任何东西。
    /// RGB 块的 2991 会注册进原版零件缓存（vanillaPartMap），所以存船时由原版
    /// SaveSinglePart 当成普通原版零件写进 .sav（&lt;part id="2991"&gt;），读档也走原版路径。
    /// </summary>
    [BepInPlugin(Guid, "suilt.RgbLight", Version)]
    public sealed class RgbLightPlugin : BaseUnityPlugin
    {
        public const string Guid = "suilt.rgblight";
        public const string Version = "1.0.0";

        internal static RgbLightPlugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> BeamEnabled;
        internal static ConfigEntry<float> BeamIntensity;
        internal static ConfigEntry<float> BeamLengthScale;
        internal static ConfigEntry<int> MaxBeams;
        internal static ConfigEntry<bool> RgbBlockEnabled;
        internal static ConfigEntry<string> RgbBlockId;

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Enabled = Config.Bind("general", "enabled", true,
                "总开关：关掉后本插件不添加任何光效/灯块（已存在的部件仍然能正常读档）。");
            BeamEnabled = Config.Bind("beams", "enabled", true,
                "给船上所有灯零件（Light 组件 / isLight 零件）加射线光柱。");
            BeamIntensity = Config.Bind("beams", "intensity", 0.6f,
                new ConfigDescription("光柱亮度（0~2，越高越亮越粗）", new AcceptableValueRange<float>(0f, 2f)));
            BeamLengthScale = Config.Bind("beams", "lengthScale", 1f,
                new ConfigDescription("光柱长度倍率（按灯的 range 自动推算）", new AcceptableValueRange<float>(0.2f, 5f)));
            MaxBeams = Config.Bind("beams", "maxBeams", 240,
                new ConfigDescription("最多同时画多少根光柱（防卡）", new AcceptableValueRange<int>(8, 1000)));
            RgbBlockEnabled = Config.Bind("rgbblock", "enabled", true,
                "注册 RGB 灯块（零件 2991）：摆进船坞后自己发亮，颜色跟着涂装颜色走，原版存档照原样保存。");
            RgbBlockId = Config.Bind("rgbblock", "partId", "2991",
                "RGB 灯块的零件 ID（默认 2991，即 299x 里 2992 往前一个）。改了要一起改旧存档，不建议动。");

            try
            {
                _harmony = new Harmony(Guid);
                _harmony.PatchAll(typeof(RgbLightPlugin).Assembly);
                Log.LogInfo("[灯效] 补丁完成。");
            }
            catch (Exception ex)
            {
                Log.LogError("[灯效] 补丁失败: " + ex);
            }

            Log.LogInfo("[灯效] suilt.RgbLight " + Version + " 已加载："
                + (Enabled.Value ? "光效开" : "光效关")
                + "、" + (BeamEnabled.Value ? "射线光效开" : "射线光效关")
                + "、" + (RgbBlockEnabled.Value ? "RGB 灯块 " + RgbBlockId.Value : "RGB 灯块关"));
        }

        private void Update()
        {
            try
            {
                if (!Enabled.Value) return;
                RgbBlock.Tick();
                LightBeams.Tick();
            }
            catch (Exception ex)
            {
                Log.LogWarning("[灯效] Update 异常（已忽略）: " + ex.Message);
            }
        }

        private void OnDestroy()
        {
            try
            {
                if (_harmony != null) _harmony.UnpatchSelf();
            }
            catch (Exception)
            {
            }
        }
    }
}
