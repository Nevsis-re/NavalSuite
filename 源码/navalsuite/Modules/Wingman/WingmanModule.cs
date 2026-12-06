using System;
using System.Collections.Generic;
using UnityEngine;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>
    /// 僚机指挥（原 NavalWingmanCommander 的全部功能）：
    ///   · 扫描全场友军，装了指配置定零件的船自动登记为僚机
    ///   · 跟随玩家编队（方位/距离可单独调）、锁定目标同步、防空模式同步、反导/反机开关同步
    ///   · 玩家起飞中队时僚机同号中队一起起飞；僚机中队跟随玩家中队攻击/返航
    ///   · 接管僚机油门（按到编队点的距离平滑减速）
    ///   · 导弹面板里给僚机发射架补按钮；僚机不自动打反舰弹；僚机航母不自主起飞
    ///
    /// 所有可调参数都在 ai.txt 的 global.* 下；按机型覆盖僚机默认编队参数时用 aircraft.txt。
    /// </summary>
    public sealed class WingmanModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "僚机指挥"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 30; } }

        /// <summary>AI 配置表。</summary>
        internal static CfgTable Ai;
        /// <summary>飞机配置表。</summary>
        internal static CfgTable Aircraft;

        // ---- ai.txt 的 global.* 读出来的运行时值 ----
        /// <summary>僚机零件 ID 列表。</summary>
        internal static string[] WingmanPartIds = new string[0];
        /// <summary>默认编队距离（米）。</summary>
        internal static float DefaultDistance = 800f;
        /// <summary>默认编队方位角（度）。</summary>
        internal static float DefaultBearing = -45f;
        /// <summary>打开指挥面板的快捷键。</summary>
        internal static KeyCode PanelKey = KeyCode.F9;
        /// <summary>是否用后台线程计算编队。</summary>
        internal static bool UseBackgroundThreading;
        /// <summary>重新扫描僚机的帧间隔。</summary>
        internal static int RescanIntervalFrames = 120;
        /// <summary>判定到达的半径（米）。</summary>
        internal static float ArrivedRadius = 200f;
        /// <summary>全速追赶的距离阈值（米）。</summary>
        internal static float ThrottleFullDistance = 1500f;
        /// <summary>巡航速度的距离阈值（米）。</summary>
        internal static float ThrottleCruiseDistance = 500f;
        /// <summary>停车的距离阈值（米）。</summary>
        internal static float ThrottleStopDistance = 150f;
        /// <summary>巡航油门比例。</summary>
        internal static float ThrottleCruise = 0.15f;
        /// <summary>油门过渡时间（秒）。</summary>
        internal static float ThrottleSlewSeconds = 1.5f;
        /// <summary>机队攻击距离（米）。</summary>
        internal static float SquadronAttackRange = 3500f;
        /// <summary>机队接敌保持距离（米）。</summary>
        internal static float SquadronApproachStandoff = 3000f;
        /// <summary>机队编队间距（米）。</summary>
        internal static float SquadronFormationSpacing = 150f;
        /// <summary>编队高度比例。</summary>
        internal static float FormationHeight = 0.5f;
        /// <summary>后台线程每轮休眠的毫秒数。</summary>
        internal static int BackgroundThreadSleepMs = 15;

        // 只是“首次生成配置表时写入的默认内容”，运行时一律以表里的值为准；
        // 想要换识别零件时直接改 ai.txt，不需要改代码。
        private const string BuiltinWingmanPartIds = "940019,940023";

        /// <summary>一组“可被玩家接管的友军”：按零件识别，并决定接管哪些行为。</summary>
        internal sealed class WingGroup
        {
            /// <summary>编组名称。</summary>
            internal string Name;
            /// <summary>编组包含的零件 ID。</summary>
            internal string[] PartIds = new string[0];
            /// <summary>是否允许该编组参与瞄准。</summary>
            internal bool TakeAim = true;
            /// <summary>是否允许该编组发射导弹。</summary>
            internal bool TakeMissile = true;
            /// <summary>是否跟随战斗机。</summary>
            internal bool FollowFighter = true;
            /// <summary>是否跟随轰炸机。</summary>
            internal bool FollowBomber = true;
            /// <summary>是否跟随鱼雷机。</summary>
            internal bool FollowTorpedo = true;
            /// <summary>是否跟随俯冲轰炸机。</summary>
            internal bool FollowDiveBomber = true;
            /// <summary>是否跟随侦察机。</summary>
            internal bool FollowRecon = true;

            /// <summary>判断编组是否跟随指定机型。</summary>
            internal bool CanFollow(Aircraft_Rts.AircraftType type)
            {
                switch (type)
                {
                    case Aircraft_Rts.AircraftType.Fighter: return FollowFighter;
                    case Aircraft_Rts.AircraftType.Bomber: return FollowBomber;
                    case Aircraft_Rts.AircraftType.TorpedoBomber: return FollowTorpedo;
                    case Aircraft_Rts.AircraftType.DiveBomber: return FollowDiveBomber;
                    case Aircraft_Rts.AircraftType.Reconnaissance: return FollowRecon;
                    default: return true;
                }
            }
        }

        /// <summary>已加载的僚机编组。</summary>
        internal static readonly List<WingGroup> Groups = new List<WingGroup>();
        private static readonly Dictionary<Ship_Manager, WingGroup> _groupCache = new Dictionary<Ship_Manager, WingGroup>();
        private static readonly HashSet<Ship_Manager> _groupMiss = new HashSet<Ship_Manager>();

        /// <summary>这艘船属于哪个接管组；没有分组时返回 null（=沿用旧行为，全部接管）。</summary>
        internal static WingGroup GroupFor(Ship_Manager ship)
        {
            if (ship == null) return null;

            WingGroup cached;
            if (_groupCache.TryGetValue(ship, out cached)) return cached;
            if (_groupMiss.Contains(ship)) return null;

            WingGroup found = null;
            List<PartAttribute> parts = ship.attributeList;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count && found == null; i++)
                {
                    PartAttribute pa = parts[i];
                    if (pa == null) continue;
                    string id = PartIndex.IdStr(pa);

                    for (int j = 0; j < Groups.Count && found == null; j++)
                    {
                        WingGroup g = Groups[j];
                        for (int k = 0; k < g.PartIds.Length; k++)
                        {
                            if (string.Equals(g.PartIds[k], id, StringComparison.OrdinalIgnoreCase) ||
                                PartIndex.Matches(pa.gameObject, g.PartIds[k]))
                            {
                                found = g;
                                break;
                            }
                        }
                    }
                }
            }

            if (found != null) _groupCache[ship] = found;
            else _groupMiss.Add(ship);
            return found;
        }

        /// <summary>判断舰船是否允许参与瞄准。</summary>
        internal static bool CanTakeAim(Ship_Manager ship)
        {
            WingGroup g = GroupFor(ship);
            return g == null || g.TakeAim;
        }

        /// <summary>判断舰船是否允许发射导弹。</summary>
        internal static bool CanTakeMissile(Ship_Manager ship)
        {
            WingGroup g = GroupFor(ship);
            return g == null || g.TakeMissile;
        }

        /// <summary>判断舰船是否跟随指定机型。</summary>
        internal static bool CanFollow(Ship_Manager ship, Aircraft_Rts.AircraftType type)
        {
            WingGroup g = GroupFor(ship);
            return g == null || g.CanFollow(type);
        }

        /// <summary>清空编组查询缓存。</summary>
        internal static void ClearGroupCache()
        {
            _groupCache.Clear();
            _groupMiss.Clear();
        }

        /// <summary>载入僚机配置并写入默认值。</summary>
        public void Initialize()
        {
            Ai = Tables.Get(Tables.Ai);
            Aircraft = Tables.Get(Tables.Aircraft);

            try
            {
                if (SeedDefaults()) Ai.Save();
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 僚机默认配置写入失败: " + ex.Message);
            }

            Read();
            WingmanManager.Install();
            FormationWorker.ApplyThreadSetting();

            if (Suite.Log != null)
            {
                Suite.Log.LogInfo("[NavalSuite] 僚机指挥已加载：识别零件=[" + string.Join(",", WingmanPartIds) +
                                  "] 默认编队=" + DefaultDistance + "m/" + DefaultBearing + "°" +
                                  " 面板键=" + PanelKey +
                                  " 后台线程=" + UseBackgroundThreading);
            }
        }

        /// <summary>重载僚机配置。</summary>
        public void OnReload()
        {
            Ai = Tables.Get(Tables.Ai);
            Aircraft = Tables.Get(Tables.Aircraft);
            SeedDefaults();      // F5 重读后只补内存里的缺省项，不改用户文件
            Read();
            FormationWorker.ApplyThreadSetting();
        }

        private static bool SeedDefaults()
        {
            if (Ai == null) return false;
            bool changed = false;

            changed |= Ai.SetDefault("global", "wingmanPartIds", BuiltinWingmanPartIds,
                "僚机识别零件 ID（逗号分隔，可写多个）；船上模块的名字或零件 ID 命中任意一个即视为僚机");
            changed |= Ai.SetDefault("global", "defaultDistance", "800",
                "新登记僚机的默认编队距离（米）；登记后可在面板里单独调");
            changed |= Ai.SetDefault("global", "defaultBearing", "-45",
                "新登记僚机的默认编队方位角（度；0=正前方，正值右舷，负值左舷）");
            changed |= Ai.SetDefault("global", "panelKey", "F9",
                "指挥面板开关按键（Unity KeyCode 名，例如 F9 / F8 / BackQuote）");
            changed |= Ai.SetDefault("global", "useBackgroundThreading", "0",
                "编队点计算方式：1=后台线程，0=主线程直接算（默认；两者结果相同）");
            changed |= Ai.SetDefault("global", "rescanIntervalFrames", "120",
                "每隔多少帧扫描一次全场舰船以发现新僚机（120≈2 秒）");
            changed |= Ai.SetDefault("global", "arrivedRadius", "200",
                "编队点水平距离小于该值视为“已就位”（米）");
            changed |= Ai.SetDefault("global", "throttleFullDistance", "1500",
                "僚机离编队点超过该距离时全速（米）");
            changed |= Ai.SetDefault("global", "throttleCruiseDistance", "500",
                "该距离到 throttleFullDistance 之间油门线性下降（米）");
            changed |= Ai.SetDefault("global", "throttleStopDistance", "150",
                "离编队点小于该距离时油门归零（米）");
            changed |= Ai.SetDefault("global", "throttleCruise", "0.15",
                "近距离巡航油门（0~1）");
            changed |= Ai.SetDefault("global", "throttleSlewSeconds", "1.5",
                "油门从 0 加到满所需时间（秒），越大越平缓");
            changed |= Ai.SetDefault("global", "squadronAttackRange", "3500",
                "僚机中队离玩家目标多近时直接进入攻击（米）");
            changed |= Ai.SetDefault("global", "squadronApproachStandoff", "3000",
                "僚机中队距离过远时，朝目标前方多远处切入（米）");
            changed |= Ai.SetDefault("global", "squadronFormationSpacing", "150",
                "僚机中队之间的散开间距（米）");
            changed |= Ai.SetDefault("global", "formationHeight", "0.5",
                "编队点的高度（米，贴海 0.5）");
            changed |= Ai.SetDefault("global", "backgroundThreadSleepMs", "15",
                "后台线程每轮休眠毫秒数（≈60Hz）");
            changed |= Ai.SetDefault("global", "syncFormationFollow", "1",
                "编队跟随总开关（1=开）；面板里的开关只影响本次运行");
            changed |= Ai.SetDefault("global", "syncAAState", "1",
                "同步玩家防空模式（1=开）");
            changed |= Ai.SetDefault("global", "syncWeaponSwitches", "1",
                "同步反导/反机开关（1=开）");

            // ---- 接管组：按零件分组，逐项决定接管哪些行为 ----
            changed |= Ai.SetDefault("group.default", "partIds", BuiltinWingmanPartIds,
                "本组识别零件 ID（逗号分隔）；船上命中任意一个即归入本组");
            changed |= Ai.SetDefault("group.default", "takeAim", "1",
                "接管瞄准：炮塔 AI 强制打玩家锁定的目标（0=让它自己找目标）");
            changed |= Ai.SetDefault("group.default", "takeMissile", "1",
                "接管导弹：锁定同步 + 禁止自主反舰发射（0=导弹完全由它自己决定）");
            changed |= Ai.SetDefault("group.default", "followFighter", "1",
                "跟随攻击：战斗机（0=不指挥，让它自己拦截）");
            changed |= Ai.SetDefault("group.default", "followBomber", "1",
                "跟随攻击：轰炸机");
            changed |= Ai.SetDefault("group.default", "followTorpedo", "1",
                "跟随攻击：鱼雷机");
            changed |= Ai.SetDefault("group.default", "followDiveBomber", "1",
                "跟随攻击：俯冲轰炸机");
            changed |= Ai.SetDefault("group.default", "followRecon", "1",
                "跟随攻击：侦察机");

            return changed;
        }

        private static void Read()
        {
            if (Ai == null) return;

            WingmanPartIds = ReadGroups();

            DefaultDistance = Ai.GetFloat("global", "defaultDistance", 800f);
            DefaultBearing = Ai.GetFloat("global", "defaultBearing", -45f);
            UseBackgroundThreading = Ai.GetBool("global", "useBackgroundThreading", false);
            RescanIntervalFrames = Mathf.Max(1, Ai.GetInt("global", "rescanIntervalFrames", 120));
            ArrivedRadius = Mathf.Max(1f, Ai.GetFloat("global", "arrivedRadius", 200f));
            ThrottleFullDistance = Ai.GetFloat("global", "throttleFullDistance", 1500f);
            ThrottleCruiseDistance = Ai.GetFloat("global", "throttleCruiseDistance", 500f);
            ThrottleStopDistance = Ai.GetFloat("global", "throttleStopDistance", 150f);
            ThrottleCruise = Mathf.Clamp01(Ai.GetFloat("global", "throttleCruise", 0.15f));
            ThrottleSlewSeconds = Mathf.Max(0.01f, Ai.GetFloat("global", "throttleSlewSeconds", 1.5f));
            SquadronAttackRange = Mathf.Max(1f, Ai.GetFloat("global", "squadronAttackRange", 3500f));
            SquadronApproachStandoff = Ai.GetFloat("global", "squadronApproachStandoff", 3000f);
            SquadronFormationSpacing = Ai.GetFloat("global", "squadronFormationSpacing", 150f);
            FormationHeight = Ai.GetFloat("global", "formationHeight", 0.5f);
            BackgroundThreadSleepMs = Mathf.Clamp(Ai.GetInt("global", "backgroundThreadSleepMs", 15), 1, 1000);

            WingmanManager.FormationFollow = Ai.GetBool("global", "syncFormationFollow", true);
            WingmanManager.SyncAAState = Ai.GetBool("global", "syncAAState", true);
            WingmanManager.SyncWeaponSwitches = Ai.GetBool("global", "syncWeaponSwitches", true);

            PanelKey = ParseKey(Ai.GetString("global", "panelKey", "F9"));

            if (WingmanPartIds.Length == 0 && Suite.Log != null)
                Suite.Log.LogWarning("[NavalSuite] ai.txt 的 global.wingmanPartIds 为空：不会识别出任何僚机");
        }

        /// <summary>
        /// 解析 group.* 接管组，并把 global.wingmanPartIds 与所有组的零件合成“僚机识别列表”。
        /// 组不存在时退化成“全局一个组”，行为和旧版完全一致。
        /// </summary>
        private static string[] ReadGroups()
        {
            ClearGroupCache();
            Groups.Clear();

            Dictionary<string, WingGroup> byName = new Dictionary<string, WingGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (CfgEntry e in Ai.Entries)
            {
                if (e == null || string.IsNullOrEmpty(e.Id)) continue;
                if (!e.Id.StartsWith("group.", StringComparison.OrdinalIgnoreCase)) continue;

                string name = e.Id.Substring("group.".Length).Trim();
                if (name.Length == 0) continue;

                WingGroup g;
                if (!byName.TryGetValue(name, out g))
                {
                    g = new WingGroup { Name = name };
                    byName[name] = g;
                    Groups.Add(g);
                }

                string prop = (e.Prop ?? "").Trim();
                if (prop.Equals("partIds", StringComparison.OrdinalIgnoreCase)) g.PartIds = PartIndex.SplitList(e.Value);
                else if (prop.Equals("takeAim", StringComparison.OrdinalIgnoreCase)) g.TakeAim = ParseOnOff(e.Value, true);
                else if (prop.Equals("takeMissile", StringComparison.OrdinalIgnoreCase)) g.TakeMissile = ParseOnOff(e.Value, true);
                else if (prop.Equals("followFighter", StringComparison.OrdinalIgnoreCase)) g.FollowFighter = ParseOnOff(e.Value, true);
                else if (prop.Equals("followBomber", StringComparison.OrdinalIgnoreCase)) g.FollowBomber = ParseOnOff(e.Value, true);
                else if (prop.Equals("followTorpedo", StringComparison.OrdinalIgnoreCase)) g.FollowTorpedo = ParseOnOff(e.Value, true);
                else if (prop.Equals("followDiveBomber", StringComparison.OrdinalIgnoreCase)) g.FollowDiveBomber = ParseOnOff(e.Value, true);
                else if (prop.Equals("followRecon", StringComparison.OrdinalIgnoreCase)) g.FollowRecon = ParseOnOff(e.Value, true);
            }

            List<string> ids = new List<string>();
            foreach (string s in PartIndex.SplitList(Ai.GetString("global", "wingmanPartIds", "")))
            {
                if (!ids.Exists(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase))) ids.Add(s);
            }
            for (int i = 0; i < Groups.Count; i++)
            {
                foreach (string s in Groups[i].PartIds)
                {
                    if (!ids.Exists(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase))) ids.Add(s);
                }
            }
            return ids.ToArray();
        }

        private static bool ParseOnOff(string text, bool fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string s = text.Trim();
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("yes", StringComparison.OrdinalIgnoreCase) || s.Equals("on", StringComparison.OrdinalIgnoreCase))
                return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("no", StringComparison.OrdinalIgnoreCase) || s.Equals("off", StringComparison.OrdinalIgnoreCase))
                return false;
            return fallback;
        }

        /// <summary>把一个 KeyCode 名字解析成枚举；写错时退回 F9 并警告一次。</summary>
        private static KeyCode ParseKey(string text)
        {
            KeyCode key;
            string s = (text ?? "").Trim();
            if (s.Length > 0 && Enum.TryParse<KeyCode>(s, true, out key)) return key;

            if (Suite.Log != null)
                Suite.Log.LogWarning("[NavalSuite] ai.txt 的 global.panelKey=\"" + text + "\" 不是有效按键，改用 F9");
            return KeyCode.F9;
        }
    }
}
