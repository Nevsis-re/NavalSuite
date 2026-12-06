using System;
using System.Collections.Generic;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// fa18 适配的可编辑参数：全部来自 BepInEx\config\NavalSuite\chaff.txt 与 datalink.txt。
    /// 表不存在时用内置默认值（与旧版硬编码一致），所以删表/留空都不会改变现有行为。
    /// </summary>
    internal static class Fa18Tuning
    {
        private const string LogTag = "[fa18配置] ";

        // ---- datalink.txt ----
        /// <summary>是否启用数据链。</summary>
        internal static bool DatalinkEnabled = true;
        /// <summary>数据链刷新间隔（秒）。</summary>
        internal static float TickInterval = 0.5f;
        /// <summary>日志输出间隔（秒）。</summary>
        internal static float LogInterval = 30f;
        /// <summary>最多推送的目标数。</summary>
        internal static int MaxPushedTargets = 64;
        /// <summary>是否推送目标。</summary>
        internal static bool PushTargets = true;
        /// <summary>是否推送接触点。</summary>
        internal static bool PushContacts = true;
        /// <summary>是否按雷达增益缩放波段。</summary>
        internal static bool UseRadarGain = true;
        /// <summary>远程波段距离（米）。</summary>
        internal static float BandLongMeters = 10000f;
        /// <summary>中程波段距离（米）。</summary>
        internal static float BandMediumMeters = 5000f;
        /// <summary>近程波段距离（米）。</summary>
        internal static float BandShortMeters = 1000f;
        /// <summary>中波段是否直接提供视野。</summary>
        internal static bool MediumBandGivesVision = true;
        /// <summary>投放键生效的最小距离（米）。</summary>
        internal static float DeployKeyLaunchMinMeters = 1500f;
        /// <summary>空空导弹最小发射距离（米）。</summary>
        internal static float AamLaunchMinMeters = 3000f;

        // ---- chaff.txt ----
        /// <summary>是否启用干扰弹。</summary>
        internal static bool ChaffEnabled = true;
        /// <summary>每次齐射的干扰弹数。</summary>
        internal static int ChaffPerRounds = 8;
        /// <summary>每个发射架的干扰弹数。</summary>
        internal static int ChaffRackPerLauncher = 8;
        /// <summary>是否显示干扰弹视觉效果。</summary>
        internal static bool ChaffVisuals = true;
        /// <summary>默认齐射轮数。</summary>
        internal static int ChaffRoundsDefault = 1;
        /// <summary>释放干扰弹的按键。</summary>
        internal static string ChaffDeployKey = "";
        /// <summary>自定义干扰弹发射器 ID 集合。</summary>
        internal static readonly HashSet<string> ChaffLauncherIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, int> _launcherRounds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> _launcherChaff = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> _launcherRack = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>数据链配置表。</summary>
        internal static CfgTable DatalinkTable { get { return Tables.Get(Tables.Datalink); } }
        /// <summary>干扰弹配置表。</summary>
        internal static CfgTable ChaffTable { get { return Tables.Get(Tables.Chaff); } }

        /// <summary>载入数据链与干扰弹配置。</summary>
        internal static void Reload()
        {
            try
            {
                // 第一次跑（或文件被删）时把默认值写进 chaff.txt / datalink.txt，
                // 这样配置表编辑器里两张表一打开就有可改的字段，不用手动抄模板。
                bool seeded = SeedDefaults(DatalinkTable, ChaffTable);
                if (seeded)
                {
                    try { DatalinkTable.Save(); } catch (Exception) { }
                    try { ChaffTable.Save(); } catch (Exception) { }
                }
                LoadDatalink(DatalinkTable);
                LoadChaff(ChaffTable);
                try { NavalSuite.FireControlRadar.Reload(); } catch (Exception) { }
                if (Suite.Log != null)
                    Suite.Log.LogInfo(LogTag + "已读取：三波段 " + (int)BandLongMeters + "/" + (int)BandMediumMeters + "/" +
                                      (int)BandShortMeters + " 米，干扰弹 每轮 ×" + ChaffPerRounds +
                                      "，自定义发射器 " + ChaffLauncherIds.Count + " 种" +
                                      (string.IsNullOrEmpty(ChaffDeployKey) ? "" : "，热键 " + ChaffDeployKey) +
                                      "，信息链前置：火控雷达" + (NavalSuite.FireControlRadar.Required ? "必需" : "不要求"));
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "读取失败，沿用默认值: " + ex.Message);
            }
        }

        /// <summary>
        /// 给 chaff.txt / datalink.txt 补默认值（只补缺，不覆盖玩家改过的行）。
        /// 返回 true 表示有新写入、调用方负责 Save。
        /// </summary>
        private static bool SeedDefaults(CfgTable dl, CfgTable ch)
        {
            bool any = false;
            any |= dl.SetDefault("global", "enabled", "1", "总开关：1 = 插件接管 fa18 数据链/雷达判定，0 = 不干预");
            any |= dl.SetDefault("global", "tickInterval", "0.5", "刷新间隔（秒）");
            any |= dl.SetDefault("global", "logInterval", "30", "统计日志间隔（秒）");
            any |= dl.SetDefault("global", "maxPushedTargets", "64", "每轮最多把几个目标写进 fa18 的 RadarTargets（0 = 不推）");
            any |= dl.SetDefault("global", "pushTargets", "1", "是否把插件看到的目标写进航空雷达表 RadarTargets");
            any |= dl.SetDefault("global", "pushContacts", "1", "是否把舰船接触写进 RadarContacts");
            any |= dl.SetDefault("global", "useRadarGain", "1", "三波段距离是否乘雷达增益（0 = 固定基准距离）");
            any |= dl.SetDefault("global", "bandLongMeters", "10000", "飞机雷达波段基准距离（米）");
            any |= dl.SetDefault("global", "bandMediumMeters", "5000", "舰船雷达波段基准距离（米）");
            any |= dl.SetDefault("global", "bandShortMeters", "1000", "导弹雷达波段基准距离（米）");
            any |= dl.SetDefault("global", "mediumBandGivesVision", "1", "中波段命中是否算「看见」（会走三波段视野）");
            any |= dl.SetDefault("global", "asmLaunchMinMeters", "1500", "反舰导弹最小发射距离（米）");
            any |= dl.SetDefault("global", "aamLaunchMinMeters", "3000", "空空导弹最小发射距离（米）");
            any |= dl.SetDefault("global", "requireFireControlRadar", "1", "信息链前置条件：玩家舰上要有火控雷达才生效（0 = 不要求）");
            any |= dl.SetDefault("global", "fireControlRadarIds", "", "火控雷达零件 ID，逗号分隔。留空 = 按零件名关键字判定（原版带“火控雷达/FCR”字样的雷达）");
            any |= dl.SetDefault("global", "fireControlKeywords", "火控,Fire Control,FCR,GFCS,射击指挥仪", "零件名里含这些词就当作火控雷达（仅在 fireControlRadarIds 留空时生效）");

            any |= ch.SetDefault("global", "enabled", "1", "总开关：1 = fa18 干扰弹可用");
            any |= ch.SetDefault("global", "perRounds", "8", "每轮干扰弹数（总容量 = 深弹备弹 × 这个系数）");
            any |= ch.SetDefault("global", "rackCount", "8", "每座发射器的外观挂点数量（只影响视觉）");
            any |= ch.SetDefault("global", "visuals", "1", "是否生成外观挂点");
            any |= ch.SetDefault("global", "roundsDefault", "1", "没单独配置时每座发射器的默认备弹轮数");
            any |= ch.SetDefault("global", "launcherIds", "", "额外算作干扰弹发射器的零件 ID，逗号分隔");
            any |= ch.SetDefault("global", "deployKey", "", "投弹热键名（B / V / G…；留空 = 用 BepInEx 配置里的热键）");
            return any;
        }

        private static void LoadDatalink(CfgTable t)
        {
            DatalinkEnabled = t.GetBool("global", "enabled", true);
            TickInterval = Clamp(t.GetFloat("global", "tickInterval", 0.5f), 0.1f, 5f);
            LogInterval = Clamp(t.GetFloat("global", "logInterval", 30f), 5f, 600f);
            MaxPushedTargets = ClampInt(t.GetInt("global", "maxPushedTargets", 64), 0, 512);
            PushTargets = t.GetBool("global", "pushTargets", true);
            PushContacts = t.GetBool("global", "pushContacts", true);
            UseRadarGain = t.GetBool("global", "useRadarGain", true);
            BandLongMeters = Clamp(t.GetFloat("global", "bandLongMeters", 10000f), 100f, 500000f);
            BandMediumMeters = Clamp(t.GetFloat("global", "bandMediumMeters", 5000f), 100f, 500000f);
            BandShortMeters = Clamp(t.GetFloat("global", "bandShortMeters", 1000f), 50f, 500000f);
            MediumBandGivesVision = t.GetBool("global", "mediumBandGivesVision", true);
            DeployKeyLaunchMinMeters = Clamp(t.GetFloat("global", "asmLaunchMinMeters", 1500f), 0f, 200000f);
            AamLaunchMinMeters = Clamp(t.GetFloat("global", "aamLaunchMinMeters", 3000f), 0f, 200000f);
        }

        private static void LoadChaff(CfgTable t)
        {
            ChaffEnabled = t.GetBool("global", "enabled", true);
            ChaffPerRounds = ClampInt(t.GetInt("global", "perRounds", 8), 1, 64);
            ChaffRackPerLauncher = ClampInt(t.GetInt("global", "rackCount", 8), 0, 64);
            ChaffVisuals = t.GetBool("global", "visuals", true);
            ChaffRoundsDefault = ClampInt(t.GetInt("global", "roundsDefault", 1), 0, 999);
            ChaffDeployKey = (t.GetString("global", "deployKey", "") ?? "").Trim();
            ChaffLauncherIds.Clear();
            string ids = t.GetString("global", "launcherIds", "");
            if (!string.IsNullOrEmpty(ids))
            {
                string[] parts = ids.Split(new char[] { ',', '，', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string s = parts[i].Trim();
                    if (s.Length > 0) ChaffLauncherIds.Add(s);
                }
            }
            _launcherRounds.Clear();
            _launcherChaff.Clear();
            _launcherRack.Clear();
            List<CfgEntry> entries = t.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                CfgEntry e = entries[i];
                if (e == null || string.IsNullOrEmpty(e.Id)) continue;
                if (!e.Id.StartsWith("launcher.", StringComparison.OrdinalIgnoreCase)) continue;
                string id = e.Id.Substring("launcher.".Length).Trim();
                if (id.Length == 0) continue;
                if (string.Equals(e.Prop, "rounds", StringComparison.OrdinalIgnoreCase))
                    _launcherRounds[id] = ClampInt(ParseInt(e.Value, ChaffRoundsDefault), 0, 999);
                else if (string.Equals(e.Prop, "chaff", StringComparison.OrdinalIgnoreCase))
                    _launcherChaff[id] = ClampInt(ParseInt(e.Value, ChaffPerRounds), 1, 64);
                else if (string.Equals(e.Prop, "rack", StringComparison.OrdinalIgnoreCase))
                    _launcherRack[id] = ClampInt(ParseInt(e.Value, ChaffRackPerLauncher), 0, 64);
            }
        }

        /// <summary>判断零件是否为自定义干扰弹发射器。</summary>
        internal static bool IsCustomLauncher(string partId)
        {
            return !string.IsNullOrEmpty(partId) && ChaffLauncherIds.Contains(partId);
        }

        /// <summary>读取发射器的齐射轮数。</summary>
        internal static int LauncherRounds(string partId)
        {
            int v;
            if (partId != null && _launcherRounds.TryGetValue(partId, out v)) return v;
            return ChaffRoundsDefault;
        }

        /// <summary>读取发射器每次释放的干扰弹数。</summary>
        internal static int LauncherChaff(string partId)
        {
            int v;
            if (partId != null && _launcherChaff.TryGetValue(partId, out v)) return v;
            return ChaffPerRounds;
        }

        /// <summary>读取发射器的干扰弹架数。</summary>
        internal static int LauncherRack(string partId)
        {
            int v;
            if (partId != null && _launcherRack.TryGetValue(partId, out v)) return v;
            return ChaffRackPerLauncher;
        }

        /// <summary>实际生效的刷新间隔。</summary>
        internal static float EffectiveTickInterval
        {
            get { return TickInterval; }
        }

        /// <summary>远程波段距离，可选按增益缩放。</summary>
        internal static float LongBand(float gain) { return UseRadarGain ? gain * BandLongMeters : BandLongMeters; }
        /// <summary>中程波段距离，可选按增益缩放。</summary>
        internal static float MediumBand(float gain) { return UseRadarGain ? gain * BandMediumMeters : BandMediumMeters; }
        /// <summary>近程波段距离，可选按增益缩放。</summary>
        internal static float ShortBand(float gain) { return UseRadarGain ? gain * BandShortMeters : BandShortMeters; }

        private static float Clamp(float v, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static int ParseInt(string s, int def)
        {
            int v;
            return int.TryParse((s ?? "").Trim(), out v) ? v : def;
        }
    }
}
