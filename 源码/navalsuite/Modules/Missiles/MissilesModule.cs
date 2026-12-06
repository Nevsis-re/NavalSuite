using System.Collections.Generic;
using UnityEngine;

namespace NavalSuite.Modules.Missiles
{
    /// <summary>
    /// 导弹机制（原 NavalMissileTweaks 的全部能力，合并到 missiles.txt）：
    ///   · 整架齐射（非防空弹）
    ///   · 火控雷达数量限制同时飞行的齐射轮次
    ///   · 拦截率随目标速度动态衰减（三阶）
    ///   · 防空扫描间隔
    ///   · 导弹不打自己（发射平台）
    /// </summary>
    public sealed class MissilesModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "导弹机制"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 20; } }

        /// <summary>导弹配置表。</summary>
        internal static CfgTable Cfg;

        /// <summary>是否启用齐射限制。</summary>
        internal static bool SalvoFire = true;
        /// <summary>是否启用发射速率限制。</summary>
        internal static bool RateLimit = true;
        /// <summary>是否启用动态拦截。</summary>
        internal static bool DynamicInterception = true;
        /// <summary>速度惩罚基准值。</summary>
        internal static float SpeedPenaltyBase = 340f;
        /// <summary>最低拦截概率。</summary>
        internal static float MinInterceptionRate = 0.5f;
        /// <summary>反舰扫描间隔（秒）。</summary>
        internal static float AntiFlyObjectInterval = 0.25f;
        /// <summary>是否忽略命中自身。</summary>
        internal static bool SelfHitIgnore = true;

        /// <summary>载入导弹配置并输出机制摘要。</summary>
        public void Initialize()
        {
            Cfg = Tables.Get(Tables.Missiles);
            SeedDefaults();
            Read();
            Suite.Log.LogInfo("[NavalSuite] 导弹机制: 齐射=" + (SalvoFire ? "开" : "关")
                + " 限速=" + (RateLimit ? "开" : "关")
                + " 火控雷达=" + (SalvoTracker.FireControlIds == null ? 0 : SalvoTracker.FireControlIds.Length) + " 个"
                + " 动态拦截=" + (DynamicInterception ? "开" : "关")
                + " 反舰扫描间隔=" + AntiFlyObjectInterval + "s");
        }

        /// <summary>重载导弹配置。</summary>
        public void OnReload()
        {
            Cfg = Tables.Get(Tables.Missiles);
            Read();
            SalvoTracker.Reload();
        }

        private static void SeedDefaults()
        {
            if (Cfg == null) return;
            Cfg.SetDefault("global", "salvoFire", "1", "整架齐射：一次发射整根发射架的所有管（防空弹除外）");
            Cfg.SetDefault("global", "rateLimit", "1", "限制同时飞行的齐射轮次");
            Cfg.SetDefault("global", "requireFireControl", "1", "没有火控雷达时禁止齐射（0=允许，最少 1 轮）");
            Cfg.SetDefault("global", "fireControlRadarIds", "", "火控雷达零件ID（逗号分隔）。留空 = 不限制轮次");
            Cfg.SetDefault("global", "roundTimeout", "90", "一轮齐射最多算多久（秒）");
            Cfg.SetDefault("global", "dynamicInterception", "1", "拦截率随目标速度衰减");
            Cfg.SetDefault("global", "speedPenaltyBase", "340", "速度基准（m/s，1 马赫）");
            Cfg.SetDefault("global", "minInterceptionRate", "0.5", "衰减后的拦截率下限（%）");
            Cfg.SetDefault("global", "antiFlyObjectInterval", "0.25", "防空拦截扫描间隔（秒），原版 1.0");
            Cfg.SetDefault("global", "selfHitIgnore", "1", "导弹不打自己（发射平台）");
        }

        private static void Read()
        {
            if (Cfg == null) return;
            SalvoFire = Cfg.GetBool("global", "salvoFire", true);
            RateLimit = Cfg.GetBool("global", "rateLimit", true);
            DynamicInterception = Cfg.GetBool("global", "dynamicInterception", true);
            SpeedPenaltyBase = Cfg.GetFloat("global", "speedPenaltyBase", 340f);
            MinInterceptionRate = Cfg.GetFloat("global", "minInterceptionRate", 0.5f);
            AntiFlyObjectInterval = Cfg.GetFloat("global", "antiFlyObjectInterval", 0.25f);
            SelfHitIgnore = Cfg.GetBool("global", "selfHitIgnore", true);

            SalvoTracker.FireControlIds = PartIndex.SplitList(Cfg.GetString("global", "fireControlRadarIds", ""));
            SalvoTracker.RequireFireControl = Cfg.GetBool("global", "requireFireControl", true);
            SalvoTracker.RoundTimeout = Mathf.Max(5f, Cfg.GetFloat("global", "roundTimeout", 90f));

            if (Suite.Verbose != null && Suite.Verbose.Value)
            {
                Suite.Log.LogInfo("[NavalSuite] 导弹机制: salvo=" + SalvoFire + " rateLimit=" + RateLimit +
                                  " fc=[" + string.Join(",", SalvoTracker.FireControlIds) + "] " +
                                  "requireFC=" + SalvoTracker.RequireFireControl +
                                  " dynamicIntercept=" + DynamicInterception);
            }
        }
    }
}
