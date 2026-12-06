using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Radar
{
    /// <summary>
    /// 雷达探测距离（原版没有这个机制：Part_RangeFinder 是空壳，Ship_Manager.spotRange 只声明不使用）。
    /// 本模块给“装了雷达零件的舰船”设置对空 / 对海探测距离，并把舰船的有效交战距离
    /// （maxAARange / maxTurretRange / maxTorpedoRange）夹到这个范围内 —— 装什么雷达就能打多远。
    ///
    /// 表：radars.txt
    ///   零件ID.role     = AA / AS / BOTH   （这台雷达负责找什么）
    ///   零件ID.rangeAA  = 30000            （对空探测距离，米）
    ///   零件ID.rangeAS  = 45000            （对海探测距离，米）
    ///   global.*        = 没装雷达时的兜底值，0 = 不限制（保持原版行为）
    ///
    /// 飞机（中队级）：
    ///   squadron.侦察机种.attackRadiusMul    = 3      （交战半径倍率，1 = 原版）
    ///   squadron.侦察机种.attackRadiusMeters = 24000  （交战半径绝对值，米；写了就覆盖原值）
    ///   机种名就是 Aircraft_Rts.AircraftType 的枚举名：Fighter / Bomber / DiveBomber /
    ///   TorpedoBomber / Reconnaissance …（大小写不敏感）
    /// </summary>
    public sealed class RadarModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "雷达探测距离"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 60; } }

        /// <summary>雷达配置表。</summary>
        internal static CfgTable Cfg;

        private struct RadarSpec
        {
            /// <summary>对空探测距离（米，0 表示不限）。</summary>
            public float RangeAA;   // 米，0 = 不限
            /// <summary>对海探测距离（米）。</summary>
            public float RangeAS;
            // m24256：三波段探测距离（米，0 = 跟随 rangeAS）
            /// <summary>米波距离：只测船体长宽高。</summary>
            public float RangeMeter;   // 米波：只测船体长宽高
            /// <summary>S 波段距离：显示舰船 UI 与敌我，但不可锁定。</summary>
            public float RangeS;       // S 波段：舰船 UI、敌我，不可锁定
            /// <summary>X 波段与可见光距离：UI、剪影、锁定与对方速度。</summary>
            public float RangeX;       // X 波段 / 可见光：UI + 剪影 + 锁定 + 对方速度
        }

        private static readonly Dictionary<string, RadarSpec> _specs = new Dictionary<string, RadarSpec>();

        // 零件 ID → 雷达规格的解析缓存：GetRanges 每 0.25 秒对每艘船的每个零件调一次，
        // 未命中时还要遍历全部雷达条目做 IndexOf 兜底匹配，船大时单次 15ms（插件审计 §8）。
        // 同一个零件的 ID 在战斗里不会变，缓存命中/未命中都记住。
        private static readonly Dictionary<string, RadarSpec> _idCache = new Dictionary<string, RadarSpec>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _idMiss = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static RadarSpec _fallback;

        /// <summary>m24256：取某雷达零件的三波段距离；没配就让三波段跟随对海距离。</summary>
        internal static bool BandRanges(string partId, out float meter, out float sBand, out float xBand)
        {
            meter = 0f; sBand = 0f; xBand = 0f;
            RadarSpec spec;
            if (partId == null || !_specs.TryGetValue(partId, out spec))
            {
                spec = _fallback;
                if (spec.RangeAS <= 0f) return false;
            }
            float baseRange = spec.RangeAS;
            // m24256：没配三波段的雷达按「米波最远、S 中等、X 最近」给经验比例，
            // 免得三行显示一模一样的数字。
            meter = spec.RangeMeter > 0f ? spec.RangeMeter : baseRange * 1.6f;
            sBand = spec.RangeS > 0f ? spec.RangeS : baseRange;
            xBand = spec.RangeX > 0f ? spec.RangeX : baseRange * 0.55f;
            return true;
        }

        // 中队级（飞机）交战半径：key = Aircraft_Rts.AircraftType 的枚举名
        private static readonly Dictionary<string, float> _sqMul = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> _sqMeters = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        // 机种视野：飞机也能像雷达一样给所在舰船提供视野（米）
        private static readonly Dictionary<string, float> _sqVision = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        // 直升机视野：同一机种里的直升机（预警/反潜直升机）看得更远，key 同上
        private static readonly Dictionary<string, float> _sqVisionHeli = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        // 直升机零件 ID 集合（global.heliAircraftIds）+ 名称兜底判定的缓存
        private static readonly HashSet<string> _heliIds = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, bool> _heliMemo = new Dictionary<string, bool>(System.StringComparer.OrdinalIgnoreCase);
        // 飞机提供的视野上限（米）：超过就按这个值收口
        /// <summary>飞机提供的视野上限（米）。</summary>
        internal static float AircraftVisionCap = 20000f;
        // 裸眼视野（米）：没配雷达、也没带飞机的船按这个范围看（0 = 不限制 = 全图可见）
        /// <summary>无雷达也无飞机时的裸眼视野（米，0 表示不限）。</summary>
        internal static float BareVision = 10000f;
        // 目视（舰船剪影）可见距离（米）：只决定"看不看得见船体模型"，与雷达 UI 无关；0 = 不限制
        /// <summary>舰船剪影的目视可见距离（米，0 表示不限）。</summary>
        internal static float VisualRange = 30000f;
        // 数据链兼容（demo 的 PartFleetDatalink / PartMissileLockSystem）
        /// <summary>是否兼容原版数据链部件。</summary>
        internal static bool DatalinkCompat = true;
        /// <summary>是否向数据链推送接触目标。</summary>
        internal static bool DatalinkPushContacts = true;
        /// <summary>僚机是否使用数据链信息。</summary>
        internal static bool WingmanUseDatalink = true;
        // 是否把视野再当成武器射程上限（默认关：能看到 ≠ 能打到）
        /// <summary>是否把视野同时当作武器射程上限。</summary>
        internal static bool LimitWeaponRange;
        // 武器原始射程（按组件记），避免 F5 反复夹取越夹越小
        private static readonly Dictionary<Component, float> _orig = new Dictionary<Component, float>();
        private static readonly HashSet<int> _logged = new HashSet<int>();
        private static readonly HashSet<int> _noSpec = new HashSet<int>();

        /// <summary>载入雷达配置并输出统计。</summary>
        public void Initialize()
        {
            Cfg = Tables.Get(Tables.Radars);
            SeedDefaults();
            Read();
            Suite.Log.LogInfo("[NavalSuite] 雷达探测: 雷达条目 " + _specs.Count + " 个，机种视野 " +
                              _sqVision.Count + " 条（直升机 " + _sqVisionHeli.Count + " 条），飞机视野上限 " + (AircraftVisionCap / 1000f).ToString("0.#") + "km" +
                              "，目视剪影距离 " + (VisualRange / 1000f).ToString("0.#") + "km");
        }

        /// <summary>重载配置并重新应用雷达参数。</summary>
        public void OnReload()
        {
            Cfg = Tables.Get(Tables.Radars);
            Read();
            RestoreOriginals();
            ReapplyAll();
            Vision.Invalidate();
        }

        private static void SeedDefaults()
        {
            if (Cfg == null) return;
            // 兜底：不装雷达的船保持原版（0 = 不限制）
            Cfg.SetDefault("global", "role", "BOTH", "没装雷达时的兜底角色");
            Cfg.SetDefault("global", "rangeAA", "0", "没装雷达时的兜底对空探测距离（米，0=不限制）");
            Cfg.SetDefault("global", "rangeAS", "0", "没装雷达时的兜底对海探测距离（米，0=不限制）");
            // 飞机：按机种改交战半径（1 = 原版行为，改这个值就能让侦察机看得更远）
            Cfg.SetDefault("squadron", "Reconnaissance.attackRadiusMul", "1", "侦察机交战半径倍率（1=原版；3=三倍）");
            Cfg.SetDefault("squadron", "Reconnaissance.attackRadiusMeters", "0", "侦察机交战半径绝对值（米，0=用原值）");
            // 飞机提供的视野（和雷达一样，用于限制这艘船的交战距离）
            Cfg.SetDefault("global", "aircraftVisionCapMeters", "20000",
                "飞机提供视野的上限（米）：表里写超过这个数的机种视野按此收口，默认 20km");
            Cfg.SetDefault("squadron", "Reconnaissance.visionMeters", "32000",
                "侦察机（非直升机）给所在舰船提供的视野（米，0=不提供；超过 global.aircraftVisionCapMeters 会收口）");
            Cfg.SetDefault("squadron", "Reconnaissance.heliVisionMeters", "185000",
                "侦察直升机（名称含「直升」，或 ID 在 global.heliAircraftIds 里）给所在舰船提供的视野（米，0=用普通侦察机视野）");
            Cfg.SetDefault("global", "heliAircraftIds", "217,690,692,879,1005,1323",
                "直升机零件 ID（逗号分隔）：判断「直升机侦察视野」用，名称里带「直升」的也会自动算");
            Cfg.SetDefault("squadron", "Fighter.visionMeters", "0", "战斗机视野（米，0=不提供）");
            Cfg.SetDefault("squadron", "Bomber.visionMeters", "0", "轰炸机视野（米，0=不提供）");
            Cfg.SetDefault("squadron", "TorpedoBomber.visionMeters", "0", "鱼雷机视野（米，0=不提供）");
            Cfg.SetDefault("squadron", "DiveBomber.visionMeters", "0", "俯冲轰炸机视野（米，0=不提供）");
            // 可见性系统（雷达 = 能不能看到，不是能不能打到）
            Cfg.SetDefault("global", "visionEnabled", "1",
                "可见性系统总开关：1=雷达范围决定能不能看到（敌船不出小地图、敌方 AI 看不见就不打），0=原版全图可见");
            Cfg.SetDefault("global", "visionAffectsUI", "1", "1=没被发现的敌船不显示在雷达小地图上");
            Cfg.SetDefault("global", "visionAffectsAI", "1", "1=AI 只能把己方看得到的船当目标");
            Cfg.SetDefault("global", "visionAffectsLock", "1", "1=没被发现的敌舰/机群不能被锁定（看到才能锁）");
            Cfg.SetDefault("global", "bandLockNeedsX", "1",
                "米波/S/X 三波段门控：1=只有 X 波段/可见光（近距离）能锁定，S 波段只看 UI，米波只看尺寸；0=回到老行为");
            Cfg.SetDefault("global", "bareVisionMeters", "10000",
                "裸眼视野（米）：没配雷达也没带侦察机的船按这个范围看；0=不限制");
            Cfg.SetDefault("global", "visualRangeMeters", "30000",
                "目视（舰船剪影）可见距离（米）：只和'看不看得见船体模型'有关；超过这个距离的敌舰只显示雷达 UI（血条/名称/距离/攻击指示器），不画船体。0=不限制");
            Cfg.SetDefault("global", "limitWeaponRange", "0",
                "1=把视野同时当成武器射程上限（能看到就能打到）；默认 0=只管看不只管打");
            Cfg.SetDefault("global", "datalinkCompat", "1",
                "demo（FA18_Demo_For_Friends 的数据链/雷达锁定）兼容：1=把它的共享接触当成我方雷达接触（可锁定/显示 UI）");
            Cfg.SetDefault("global", "datalinkPushContacts", "1",
                "1=把本插件算出的雷达接触也写回 demo 的雷达目标表（让它的锁定 HUD 看得到我们看到的）");
            Cfg.SetDefault("global", "wingmanUseDatalink", "1",
                "1=玩家没有锁定目标时，僚机可以使用 demo 数据链共享的目标");
        }

        private static void Read()
        {
            _specs.Clear();
            _idCache.Clear();
            _idMiss.Clear();
            _sqMul.Clear();
            _sqMeters.Clear();
            _sqVision.Clear();
            _sqVisionHeli.Clear();
            _heliIds.Clear();
            _heliMemo.Clear();
            AircraftVisionCap = 20000f;
            BareVision = 10000f;
            VisualRange = 30000f;
            DatalinkCompat = true;
            DatalinkPushContacts = true;
            WingmanUseDatalink = true;
            LimitWeaponRange = false;
            Vision.Enabled = true;
            Vision.AffectsUI = true;
            Vision.AffectsAI = true;
            Vision.AffectsLock = true;
            Vision.BandLockNeedsX = true;
            _fallback = new RadarSpec();
            if (Cfg == null) return;

            List<CfgEntry> entries = Cfg.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                CfgEntry e = entries[i];
                if (e == null) continue;

                // 中队（飞机）级条目：squadron.<机种>.<键> = 值
                // 注意：CfgEntry 的 ID 是按“最后一个点”切分的，所以 squadron.Reconnaissance.visionMeters
                // 解析出来是 Id="squadron.Reconnaissance"、Prop="visionMeters"。
                if (e.Id.Equals("squadron", System.StringComparison.OrdinalIgnoreCase) ||
                    e.Id.StartsWith("squadron.", System.StringComparison.OrdinalIgnoreCase))
                {
                    ReadSquadronEntry(e);
                    continue;
                }

                // 可见性系统的全局开关
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase))
                {
                    string prop = e.Prop;
                    if (prop.Equals("visionEnabled", System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vision.Enabled = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("visionAffectsUI", System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vision.AffectsUI = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("visionAffectsAI", System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vision.AffectsAI = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("visionAffectsLock", System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vision.AffectsLock = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("bandLockNeedsX", System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vision.BandLockNeedsX = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("limitWeaponRange", System.StringComparison.OrdinalIgnoreCase))
                    {
                        LimitWeaponRange = ParseOnOff(e.Value, false);
                        continue;
                    }
                    if (prop.Equals("bareVisionMeters", System.StringComparison.OrdinalIgnoreCase))
                    {
                        float bare;
                        if (float.TryParse(e.Value.Trim(), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out bare) && bare >= 0f)
                        {
                            BareVision = bare;
                        }
                        continue;
                    }
                    if (prop.Equals("visualRangeMeters", System.StringComparison.OrdinalIgnoreCase))
                    {
                        float vis;
                        if (float.TryParse(e.Value.Trim(), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out vis) && vis >= 0f)
                        {
                            VisualRange = vis;
                        }
                        continue;
                    }
                    if (prop.Equals("datalinkCompat", System.StringComparison.OrdinalIgnoreCase))
                    {
                        DatalinkCompat = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("datalinkPushContacts", System.StringComparison.OrdinalIgnoreCase))
                    {
                        DatalinkPushContacts = ParseOnOff(e.Value, true);
                        continue;
                    }
                    if (prop.Equals("wingmanUseDatalink", System.StringComparison.OrdinalIgnoreCase))
                    {
                        WingmanUseDatalink = ParseOnOff(e.Value, true);
                        continue;
                    }
                }
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase) &&
                    e.Prop.Equals("heliAircraftIds", System.StringComparison.OrdinalIgnoreCase))
                {
                    _heliIds.Clear();
                    string rawIds = e.Value;
                    if (!string.IsNullOrEmpty(rawIds))
                    {
                        string[] parts = rawIds.Split(new char[] { ',', ';', ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                        for (int p = 0; p < parts.Length; p++)
                        {
                            _heliIds.Add(parts[p].Trim());
                        }
                    }
                    continue;
                }

                // 飞机视野上限
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase) &&
                    e.Prop.Equals("aircraftVisionCapMeters", System.StringComparison.OrdinalIgnoreCase))
                {
                    float cap;
                    if (float.TryParse(e.Value.Trim(), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out cap) && cap > 0f)
                    {
                        AircraftVisionCap = cap;
                    }
                    continue;
                }

                float aa = Cfg.GetFloat(e.Id, "rangeAA", 0f);
                float asw = Cfg.GetFloat(e.Id, "rangeAS", 0f);
                float bandMeter = Cfg.GetFloat(e.Id, "rangeMeter", 0f);
                float bandS = Cfg.GetFloat(e.Id, "rangeS", 0f);
                float bandX = Cfg.GetFloat(e.Id, "rangeX", 0f);
                string role = Cfg.GetString(e.Id, "role", "BOTH").Trim().ToUpperInvariant();

                if (role == "AA") asw = 0f;
                else if (role == "AS") aa = 0f;

                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase))
                {
                    _fallback.RangeAA = aa;
                    _fallback.RangeAS = asw;
                    _fallback.RangeMeter = bandMeter;
                    _fallback.RangeS = bandS;
                    _fallback.RangeX = bandX;
                    continue;
                }

                RadarSpec spec;
                if (_specs.TryGetValue(e.Id, out spec))
                {
                    if (aa > spec.RangeAA) spec.RangeAA = aa;
                    if (asw > spec.RangeAS) spec.RangeAS = asw;
                    if (bandMeter > spec.RangeMeter) spec.RangeMeter = bandMeter;
                    if (bandS > spec.RangeS) spec.RangeS = bandS;
                    if (bandX > spec.RangeX) spec.RangeX = bandX;
                    _specs[e.Id] = spec;
                }
                else
                {
                    _specs[e.Id] = new RadarSpec { RangeAA = aa, RangeAS = asw, RangeMeter = bandMeter, RangeS = bandS, RangeX = bandX };
                }
            }

            if (Suite.Log != null)
            {
                foreach (var kv in _specs)
                {
                    Suite.Log.LogInfo("[Radar] 条目 " + kv.Key + ": 对空 " +
                                      (kv.Value.RangeAA / 1000f).ToString("0.###") + "km / 对海 " +
                                      (kv.Value.RangeAS / 1000f).ToString("0.###") + "km");
                }
                if (_fallback.RangeAA > 0f || _fallback.RangeAS > 0f)
                {
                    Suite.Log.LogInfo("[Radar] 兜底 global: 对空 " + (_fallback.RangeAA / 1000f).ToString("0.###") +
                                      "km / 对海 " + (_fallback.RangeAS / 1000f).ToString("0.###") + "km");
                }
            }
        }

        private static void ReadSquadronEntry(CfgEntry e)
        {
            // 两种写法都支持：
            //   squadron.Reconnaissance.visionMeters = 30000   -> Id="squadron.Reconnaissance", Prop="visionMeters"
            //   squadron.Reconnaissance.visionMeters 的旧解析形式（Id="squadron", Prop="Reconnaissance.visionMeters"）
            string type;
            string key;

            if (e.Id.Length > "squadron.".Length &&
                e.Id.StartsWith("squadron.", System.StringComparison.OrdinalIgnoreCase))
            {
                type = e.Id.Substring("squadron.".Length).Trim();
                key = e.Prop == null ? "" : e.Prop.Trim();
            }
            else
            {
                string prop0 = e.Prop;
                if (string.IsNullOrEmpty(prop0)) return;
                int d0 = prop0.LastIndexOf('.');
                if (d0 <= 0 || d0 >= prop0.Length - 1) return;
                type = prop0.Substring(0, d0).Trim();
                key = prop0.Substring(d0 + 1).Trim();
            }

            if (type.Length == 0 || key.Length == 0 || string.IsNullOrEmpty(e.Value)) return;

            float v;
            if (!float.TryParse(e.Value.Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[Radar] 无法解析数值: " + e.Id + "." + key + " = " + e.Value);
                return;
            }

            if (key.Equals("attackRadiusMul", System.StringComparison.OrdinalIgnoreCase)) _sqMul[type] = v;
            else if (key.Equals("attackRadiusMeters", System.StringComparison.OrdinalIgnoreCase)) _sqMeters[type] = v;
            else if (key.Equals("heliVisionMeters", System.StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("heliVision", System.StringComparison.OrdinalIgnoreCase)) _sqVisionHeli[type] = v;
            else if (key.Equals("visionMeters", System.StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("vision", System.StringComparison.OrdinalIgnoreCase)) _sqVision[type] = v;
            else if (Suite.Log != null) Suite.Log.LogWarning("[Radar] 未知的机种键: " + e.Id + "." + key + "（可用 visionMeters / heliVisionMeters / attackRadiusMeters / attackRadiusMul）");
        }

        /// <summary>
        /// m24256：玩家舰上三波段雷达的最大探测距离（米），来自 radars.txt 的
        /// rangeMeter / rangeS / rangeX（没配就跟随 rangeAS）。
        /// 返回 false 表示玩家舰上没有配过的雷达（调用方可以退回 fa18 基准值）。
        /// </summary>
        public static bool PlayerBandRanges(out float meter, out float sBand, out float xBand)
        {
            meter = 0f; sBand = 0f; xBand = 0f;
            if (_specs.Count == 0) return false;

            Ship_Manager player = null;
            try
            {
                if (RunTime_Manager.instance != null && RunTime_Manager.instance.ships != null)
                {
                    List<Ship_Manager> ships = RunTime_Manager.instance.ships;
                    for (int i = 0; i < ships.Count; i++)
                    {
                        Ship_Manager s = ships[i];
                        if (s != null && s.IsPlayer && s.isAlive) { player = s; break; }
                    }
                }
            }
            catch { }
            if (player == null) return false;

            try
            {
                List<PartAttribute> parts = player.attributeList;
                if (parts == null) return false;
                for (int i = 0; i < parts.Count; i++)
                {
                    PartAttribute pa = parts[i];
                    if (pa == null) continue;
                    float m, sb, xb;
                    if (!BandRanges(pa.Id.ToString(), out m, out sb, out xb)) continue;
                    if (m > meter) meter = m;
                    if (sb > sBand) sBand = sb;
                    if (xb > xBand) xBand = xb;
                }
            }
            catch { }
            return meter > 0f || sBand > 0f || xBand > 0f;
        }

        /// <summary>单个中队（飞机）作为传感器能提供的视野（米，0 = 不提供）。</summary>
        public static bool TryGetSpec(string id, out float air, out float surface)
        {
            air = 0f;
            surface = 0f;
            if (string.IsNullOrEmpty(id) || _specs.Count == 0) return false;

            RadarSpec spec;
            if (_specs.TryGetValue(id, out spec)) { air = spec.RangeAA; surface = spec.RangeAS; return true; }
            foreach (var kv in _specs)
            {
                if (kv.Key.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    air = kv.Value.RangeAA;
                    surface = kv.Value.RangeAS;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 按机种名查配置的视野（米，0 = 没配置）。给信息面板显示用：
        /// 侦察机在 radars.txt 里配的是 squadron.Reconnaissance.visionMeters / heliVisionMeters。
        /// </summary>
        public static float ConfiguredVision(string squadronTypeName, bool helicopter)
        {
            if (string.IsNullOrEmpty(squadronTypeName)) return 0f;
            float v;
            if (helicopter && _sqVisionHeli.TryGetValue(squadronTypeName, out v) && v > 0f) return v;
            if (_sqVision.TryGetValue(squadronTypeName, out v) && v > 0f) return v;
            return 0f;
        }

        /// <summary>取机队的侦察视野，直升机使用单独配置。</summary>
        public static float SquadronVision(Squadron sq)
        {
            if (sq == null) return 0f;
            string key = sq.squadronType.ToString();
            if (string.IsNullOrEmpty(key)) return 0f;

            // 直升机侦察机（预警/反潜直升机）用单独一套更大的视野
            float v;
            if (_sqVisionHeli.Count > 0 && _sqVisionHeli.TryGetValue(key, out v) && v > 0f && HasHelicopter(sq))
            {
                if (AircraftVisionCap > 0f && v > AircraftVisionCap) v = AircraftVisionCap;
                return v;
            }

            if (_sqVision.Count == 0) return 0f;
            if (!_sqVision.TryGetValue(key, out v) || v <= 0f) return 0f;
            if (AircraftVisionCap > 0f && v > AircraftVisionCap) v = AircraftVisionCap;
            return v;
        }

        /// <summary>这个中队里有没有直升机（先按 ID 集合，再按名称/翻译兜底）。</summary>
        public static bool HasHelicopter(Squadron sq)
        {
            if (sq == null) return false;
            List<Aircraft_Rts> list = sq.planeList;
            if (list == null || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                Aircraft_Rts ac = list[i];
                if (ac == null) continue;
                if (IsHelicopterId(ac.gameObject.name)) return true;
            }
            return false;
        }

        /// <summary>按零件 ID（GameObject 名）判断是不是直升机。</summary>
        public static bool IsHelicopterId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool cached;
            if (_heliMemo.TryGetValue(id, out cached)) return cached;

            bool result = _heliIds.Contains(id);
            if (!result) result = LooksLikeHelicopter(TranslatedName(id));
            _heliMemo[id] = result;
            return result;
        }

        private static bool LooksLikeHelicopter(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOf("\u76f4\u5347", System.StringComparison.Ordinal) >= 0) return true;   // 直升
            if (name.IndexOf("helicopter", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>取零件本地化名（取不到返回空串）。</summary>
        private static string TranslatedName(string id)
        {
            try
            {
                if (TranslationEngine.Instance == null) return "";
                string s = TranslationEngine.Instance.Trans["n" + id];
                return s ?? "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>这艘船带的飞机里，能提供的最大视野（米）。超过上限的按上限收口。</summary>
        public static float AircraftVision(Ship_Manager ship)
        {
            if (ship == null || ship.squadronList == null || _sqVision.Count == 0) return 0f;
            float best = 0f;
            List<Squadron> list = ship.squadronList;
            for (int i = 0; i < list.Count; i++)
            {
                float v = SquadronVision(list[i]);
                if (v > best) best = v;
            }
            return best;
        }

        /// <summary>解析 1/0、true/false、yes/no、on/off。</summary>
        private static bool ParseOnOff(string raw, bool dflt)
        {
            if (string.IsNullOrEmpty(raw)) return dflt;
            string s = raw.Trim();
            if (s.Equals("1", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("true", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("yes", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("on", System.StringComparison.OrdinalIgnoreCase)) return true;
            if (s.Equals("0", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("false", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("no", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("off", System.StringComparison.OrdinalIgnoreCase)) return false;
            return dflt;
        }

        /// <summary>
        /// 按机种改写中队的交战半径（RecalculateStats 之后调用）。
        /// 注意：一律从 OriginalStats 起算，不要在已经乘过的 BuffedStats 上反复乘 ——
        /// 热重载/重复调用时旧的写法会让半径复利（mul=0.5 调两次就只剩 1/4，最后变成 0）。
        /// </summary>
        public static void ApplySquadron(Squadron sq)
        {
            if (sq == null) return;
            string key = sq.squadronType.ToString();
            if (string.IsNullOrEmpty(key)) return;

            float baseRadius = sq.OriginalStats.AttackRadius;
            float radius = baseRadius;
            bool overridden = false;

            float meters;
            if (_sqMeters.TryGetValue(key, out meters) && meters > 0f)
            {
                radius = meters / Mathf.Max(0.0001f, Game.AA_DISTANCE_RATIO);
                overridden = true;
            }

            float mul;
            if (_sqMul.TryGetValue(key, out mul) && mul > 0f && !Mathf.Approximately(mul, 1f))
            {
                radius *= mul;
                overridden = true;
            }

            if (!overridden) return;

            // attackRadius 是引擎单位：下限 25（50 m）避免被压成 0 之后整队不能攻击，
            // 上限 12000（24 km）避免配置写大之后整队攻击范围失控。
            sq.BuffedStats.AttackRadius = Mathf.Clamp(radius, 25f, 12000f);
        }

        /// <summary>按当前装的零件算这艘船的对空 / 对海探测距离（米，0 = 不限制）。</summary>
        /// <summary>把一个零件 ID 解析成雷达规格：先精确匹配，再按名字包含 ID 兜底；未命中返回 false（由调用方缓存）。</summary>
        private static bool ResolveSpec(string id, out RadarSpec spec)
        {
            if (_specs.TryGetValue(id, out spec)) return true;
            foreach (var kv in _specs)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                if (id.IndexOf(kv.Key, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    kv.Key.IndexOf(id, System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    spec = kv.Value;
                    return true;
                }
            }
            spec = _fallback;
            return false;
        }

        /// <summary>计算舰船的对空与对海探测距离。</summary>
        public static void GetRanges(Ship_Manager ship, out float air, out float surface)
        {
            air = _fallback.RangeAA;
            surface = _fallback.RangeAS;
            if (ship == null || _specs.Count == 0) return;

            List<PartAttribute> parts = ship.attributeList;
            if (parts == null) return;

            for (int i = 0; i < parts.Count; i++)
            {
                PartAttribute pa = parts[i];
                if (pa == null) continue;
                string id = PartIndex.IdStr(pa);
                if (string.IsNullOrEmpty(id)) continue;

                RadarSpec spec;
                if (!_idCache.TryGetValue(id, out spec))
                {
                    if (_idMiss.Contains(id)) continue;
                    if (!ResolveSpec(id, out spec)) { _idMiss.Add(id); continue; }
                    _idCache[id] = spec;
                }
                if (spec.RangeAA > air) air = spec.RangeAA;
                if (spec.RangeAS > surface) surface = spec.RangeAS;
            }

            // 飞机（侦察机等）也能扩大视野
            float vision = AircraftVision(ship);
            if (vision > 0f)
            {
                if (vision > air) air = vision;
                if (vision > surface) surface = vision;
            }
        }

        /// <summary>这艘船能不能在 worldPos 处看到目标（domain 为 true 表示空中目标）。</summary>
        public static bool CanSee(Ship_Manager ship, Vector3 worldPos, bool isAir)
        {
            if (ship == null) return true;
            float air, surface;
            GetRanges(ship, out air, out surface);
            float limit = isAir ? air : surface;
            if (limit <= 0f) return true;
            float dist = Vector3.Distance(ship.transform.position, worldPos) * Game.DISTANCE_RATIO;
            return dist <= limit;
        }

        /// <summary>把视野夹到舰船的交战距离上（InitializeShip 结束后调用）。</summary>
        public static void Apply(Ship_Manager ship)
        {
            if (ship == null) return;
            // 默认不夹武器射程：雷达范围只决定"能不能看到"（见 Vision.cs）。
            // 想恢复"看到就能打到"就在 radars.txt 里写 global.limitWeaponRange = 1。
            if (!LimitWeaponRange) return;
            float air, surface;
            GetRanges(ship, out air, out surface);
            if (air <= 0f && surface <= 0f)
            {
                if (Suite.Log != null && _noSpec.Add(ship.GetInstanceID()))
                    Suite.Log.LogInfo("[Radar] " + ship.name + ": 没有匹配到任何雷达配置，保持原版射程");
                return;
            }

            int touched = 0;

            if (surface > 0f)
            {
                // maxTurretRange / maxTorpedoRange 和炮塔的 maxRange 同一单位（米）
                if (ship.maxTurretRange > surface) ship.maxTurretRange = surface;
                if (ship.maxTorpedoRange > surface) ship.maxTorpedoRange = surface;

                Weapon_Turrent[] turrets = ship.GetComponentsInChildren<Weapon_Turrent>(true);
                for (int i = 0; i < turrets.Length; i++)
                {
                    Weapon_Turrent t = turrets[i];
                    if (t == null) continue;
                    float orig = OrigRange(t, GameCompat.GetTurretMaxRange(t));
                    float v = orig < surface ? orig : surface;
                    if (!Mathf.Approximately(GameCompat.GetTurretMaxRange(t), v)) { GameCompat.SetTurretMaxRange(t, v); touched++; }
                }

                Weapon_Torpedo[] torps = ship.GetComponentsInChildren<Weapon_Torpedo>(true);
                for (int i = 0; i < torps.Length; i++)
                {
                    Weapon_Torpedo tp = torps[i];
                    if (tp == null) continue;
                    float orig = OrigRange(tp, tp.maxRange);
                    float v = orig < surface ? orig : surface;
                    if (!Mathf.Approximately(tp.maxRange, v)) { tp.maxRange = v; touched++; }
                }
            }

            if (air > 0f)
            {
                // maxAARange（舰船上的那个）是世界单位，要除 AA_DISTANCE_RATIO；炮本身的 maxAARange 是米
                float capWorld = air / Mathf.Max(0.0001f, Game.AA_DISTANCE_RATIO);
                if (ship.maxAARange > capWorld) ship.maxAARange = capWorld;

                Weapon_AntiAirGun[] aas = ship.GetComponentsInChildren<Weapon_AntiAirGun>(true);
                for (int i = 0; i < aas.Length; i++)
                {
                    Weapon_AntiAirGun g = aas[i];
                    if (g == null) continue;
                    float orig = OrigRange(g, g.maxAARange);
                    float v = orig < air ? orig : air;
                    if (!Mathf.Approximately(g.maxAARange, v)) { g.maxAARange = v; touched++; }
                }
            }

            if (touched > 0 && _logged.Add(ship.GetInstanceID()))
            {
                Suite.Log.LogInfo("[Radar] " + ship.name + ": 对空视野 " + (air / 1000f).ToString("0.#") +
                                  "km / 对海视野 " + (surface / 1000f).ToString("0.#") +
                                  "km，按视野收紧了 " + touched + " 门武器射程");
            }
        }

        /// <summary>记住武器原始射程，F5 改大视野时能恢复回去。</summary>
        private static float OrigRange(Component c, float current)
        {
            float v;
            if (_orig.TryGetValue(c, out v)) return v;
            _orig[c] = current;
            return current;
        }

        /// <summary>F5 前先把武器射程还原成原始值，避免越夹越小。</summary>
        private static void RestoreOriginals()
        {
            foreach (var kv in _orig)
            {
                Component c = kv.Key;
                if (c == null) continue;
                var t = c as Weapon_Turrent;
                if (t != null) { GameCompat.SetTurretMaxRange(t, kv.Value); continue; }
                var tp = c as Weapon_Torpedo;
                if (tp != null) { tp.maxRange = kv.Value; continue; }
                var g = c as Weapon_AntiAirGun;
                if (g != null) { g.maxAARange = kv.Value; continue; }
            }
            _orig.Clear();
            _logged.Clear();
        }

        private static void ReapplyAll()
        {
            Ship_Manager[] ships = UnityEngine.Object.FindObjectsOfType<Ship_Manager>();
            if (ships != null)
            {
                for (int i = 0; i < ships.Length; i++) Apply(ships[i]);
            }

            Squadron[] squadrons = UnityEngine.Object.FindObjectsOfType<Squadron>();
            if (squadrons != null)
            {
                for (int i = 0; i < squadrons.Length; i++) ApplySquadron(squadrons[i]);
            }
        }
    }

    /// <summary>InitializeShip 算完 maxAARange / maxTurretRange 之后再夹探测距离。</summary>
    [HarmonyPatch(typeof(Ship_Manager), "InitializeShip")]
    internal static class ShipManagerRadarPatch
    {
        private static void Postfix(Ship_Manager __instance)
        {
            try
            {
                RadarModule.Apply(__instance);
            }
            catch (System.Exception ex)
            {
                Suite.Log.LogWarning("[Radar] 应用探测距离失败: " + ex.Message);
            }
        }
    }

    /// <summary>中队数值重算之后按机种改写交战半径（侦察机看得更远）。</summary>
    [HarmonyPatch(typeof(Squadron), "RecalculateStats")]
    internal static class SquadronRecalculateStatsPatch
    {
        private static void Postfix(Squadron __instance)
        {
            try
            {
                RadarModule.ApplySquadron(__instance);
            }
            catch (System.Exception ex)
            {
                Suite.Log.LogWarning("[Radar] 应用中队交战半径失败: " + ex.Message);
            }
        }
    }
}
