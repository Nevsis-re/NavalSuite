using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace NavalMissileTweaks
{
    /// <summary>Naval Missile Tweaks 插件入口，注册配置与 Harmony 补丁。</summary>
    [BepInPlugin("yourname.navalmissiletweaks", "Naval Missile Tweaks", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>插件日志。</summary>
        public static ManualLogSource Log;

        // ── 动态拦截率 ──
        /// <summary>是否启用动态拦截率。</summary>
        public static ConfigEntry<bool>  EnableDynamicInterception;
        /// <summary>速度惩罚基数配置。</summary>
        public static ConfigEntry<float> SpeedPenaltyBase;
        /// <summary>拦截率下限。</summary>
        public static ConfigEntry<float> MinInterceptionRate;

        // ── 防空扫描频率 ──
        /// <summary>防空扫描间隔秒数。</summary>
        public static ConfigEntry<float> AntiFlyObjectInterval;

        // ── 齐射与轮次限制 ──
        /// <summary>是否启用齐射。</summary>
        public static ConfigEntry<bool> EnableSalvoFire;
        /// <summary>是否限制同时齐射轮次。</summary>
        public static ConfigEntry<bool> EnforceSalvoRateLimit;
        /// <summary>已废弃的轮次上限配置，仅为兼容保留。</summary>
        public static ConfigEntry<int>  MaxRoundsBeforeHitCheck; // 已废弃（为了兼容性保留）
        /// <summary>火控雷达部件 ID 列表，逗号分隔。</summary>
        public static ConfigEntry<string> FireControlRadarIds;

        // ── 防空通道（当前未启用） ──
        /// <summary>额外防空通道数，当前未启用。</summary>
        public static ConfigEntry<int> ExtraAAChannels;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            // ── Interception ──
            EnableDynamicInterception = Config.Bind("Interception", "Enabled", true,
                "启用动态拦截率：目标速度越快，拦截率越低（三阶衰减）。");

            SpeedPenaltyBase = Config.Bind("Interception", "SpeedPenaltyBase", 340f,
                "基准速度（m/s），即 1 马赫。目标速度超过此值后拦截率按 (base/v)^3 衰减。");

            MinInterceptionRate = Config.Bind("Interception", "MinInterceptionRate", 0.5f,
                "动态衰减后的拦截率下限（%）。");

            AntiFlyObjectInterval = Config.Bind("Interception", "AntiFlyObjectInterval", 0.25f,
                "防空导弹拦截扫描间隔（秒）。原版 1.0。越小扫描越频繁，" +
                "来袭目标被发现越快。建议 0.1~0.5，不要低于 0.05（会明显耗性能）。");

            // ── Salvo ──
            EnableSalvoFire = Config.Bind("Salvo", "EnableSalvoFire", true,
                "反舰齐射：玩家点击或 AI 自动开火时，一整根发射器所有管一起发射。");

            EnforceSalvoRateLimit = Config.Bind("Salvo", "EnforceRateLimit", true,
                "启用发射频率限制（同一艘船最多 N 个齐射轮次同时飞行）。");

            MaxRoundsBeforeHitCheck = Config.Bind("Salvo", "MaxRoundsBeforeHitCheck", 10,
                "（已废弃）同时处于飞行中的最大齐射轮次数。现在由 FireControlRadarIds 的存活数量决定。");

            FireControlRadarIds = Config.Bind("Salvo", "FireControlRadarIds", "940019,940023",
                "火控雷达的零件 ID（逗号分隔）。飞船的齐射轮次上限 = 存活火控雷达的数量。");

            // ── AA ──
            ExtraAAChannels = Config.Bind("AA", "ExtraChannels", 4,
                "在玩家 UI 选择值基础上额外增加的防空拦截通道数（当前未启用）。");

            _harmony = new Harmony("yourname.navalmissiletweaks");
            _harmony.PatchAll();
            Log.LogInfo("Naval Missile Tweaks loaded.");
        }

        private void OnDestroy() => _harmony?.UnpatchSelf();
    }
}