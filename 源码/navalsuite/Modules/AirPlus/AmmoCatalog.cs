using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>弹药类别。Demo* 是 demo 插件（NAModToolCore 的 PartAircraftProxy）的空基导弹，只能反射写字段。</summary>
    internal enum AmmoKind
    {
        None = 0,
        Bomb,
        Torpedo,
        Rocket,
        Missile,        // 反舰导弹 ASM（旧配置写 missile，仍按 ASM 处理）
        Aam,            // 空空导弹 AAM
        MachineGun,
        DemoAsm,        // 空基反舰导弹
        DemoAam,        // 空空导弹
        DemoAsw,        // 空基反潜炸弹
        DemoGTorpedo,   // 空基制导鱼雷
    }

    /// <summary>
    /// 一条弹药定义。原生弹药（bomb/torpedo/rocket/mg）来自 ammo.txt；
    /// demo 弹药的字段快照来自 PartAircraftProxy 的公开字段（运行期只读）。
    /// </summary>
    internal sealed class AmmoDef
    {
        /// <summary>规范弹药 ID。</summary>
        internal string Id = "";          // 规范 ID："ammo.ffar" / "demo.asm.58314"
        /// <summary>去掉前缀的短 ID。</summary>
        internal string ShortId = "";     // 去掉前缀的短 ID："ffar" / "asm.58314"
        /// <summary>弹药种类。</summary>
        internal AmmoKind Kind = AmmoKind.None;
        /// <summary>显示名称。</summary>
        internal string Name = "";
        /// <summary>伤害。</summary>
        internal float Damage;
        /// <summary>穿透。</summary>
        internal float Penetration;
        /// <summary>弹种。</summary>
        internal Weapon_Bullet.BulletType BulletType = Weapon_Bullet.BulletType.HE;
        /// <summary>每次挂载数量。</summary>
        internal int Count = 1;
        /// <summary>鱼雷航速或火箭初速。</summary>
        internal float Speed;         // 鱼雷航速 / 火箭初速（引擎单位）
        /// <summary>口径。</summary>
        internal float Caliber;
        /// <summary>投雷高度。</summary>
        internal float Height;        // 投雷高度
        /// <summary>鱼雷射程。</summary>
        internal float Range;         // 鱼雷射程
        /// <summary>火箭开火距离（米）。</summary>
        internal float AttackRangeMeters; // 火箭开火距离（米）
        /// <summary>火箭每次齐射发数。</summary>
        internal float Salvo = 1f;    // 火箭每次齐射发数
        /// <summary>机枪射速。</summary>
        internal float Rpm;           // 机枪射速

        /// <summary>demo 弹药：proxy 字段名 → 运行期快照值（float/int/bool/string/枚举）。</summary>
        internal readonly Dictionary<string, object> DemoValues =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>是否为 demo 弹药。</summary>
        internal bool IsDemo
        {
            get
            {
                return Kind == AmmoKind.DemoAsm || Kind == AmmoKind.DemoAam ||
                       Kind == AmmoKind.DemoAsw || Kind == AmmoKind.DemoGTorpedo;
            }
        }

        /// <summary>显示名称，缺省用 ID。</summary>
        internal string DisplayName
        {
            get { return string.IsNullOrEmpty(Name) ? Id : Name; }
        }

        /// <summary>来源标签。</summary>
        internal string SourceLabel
        {
            get { return IsDemo ? "demo" : "原生"; }
        }

        /// <summary>种类中文名。</summary>
        internal string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case AmmoKind.Bomb: return "炸弹";
                    case AmmoKind.Torpedo: return "鱼雷";
                    case AmmoKind.Rocket: return "火箭弹";
                    case AmmoKind.Missile: return "反舰导弹";
                    case AmmoKind.Aam: return "空空导弹";
                    case AmmoKind.MachineGun: return "机枪";
                    case AmmoKind.DemoAsm: return "反舰导弹";
                    case AmmoKind.DemoAam: return "空空导弹";
                    case AmmoKind.DemoAsw: return "反潜炸弹";
                    case AmmoKind.DemoGTorpedo: return "制导鱼雷";
                    default: return "未知";
                }
            }
        }

        /// <summary>菜单/提示里显示的一行数值摘要。</summary>
        internal string Summary
        {
            get
            {
                switch (Kind)
                {
                    case AmmoKind.Bomb:
                        return "伤害 " + Num(Damage) + " · 穿深 " + Num(Penetration) +
                               " · " + BulletType + " · ×" + Mathf.Max(1, Count);
                    case AmmoKind.Rocket:
                        return "伤害 " + Num(Damage) + " · 穿深 " + Num(Penetration) +
                               " · " + BulletType + " · ×" + Mathf.Max(1, Count) +
                               " · 齐射 " + Mathf.Max(1, Mathf.RoundToInt(Salvo)) +
                               (AttackRangeMeters > 0f ? " · 距离 " + Num(AttackRangeMeters) + "m" : "");
                    case AmmoKind.Torpedo:
                        return "伤害 " + Num(Damage) + " · 航速 " + Num(Speed) +
                               " · 射程 " + Num(Range) + " · 口径 " + Num(Caliber);
                    case AmmoKind.MachineGun:
                        return "射速 " + Num(Rpm <= 0f ? Speed : Rpm);
                    case AmmoKind.Missile:
                    case AmmoKind.Aam:
                        return "伤害 " + Num(Damage) + " · 穿深 " + Num(Penetration) +
                               " · 齐射 " + Mathf.Max(1, Mathf.RoundToInt(Salvo)) +
                               " · 速度 " + Num(Speed) +
                               (AttackRangeMeters > 0f ? " · 距离 " + Num(AttackRangeMeters) + "m" : "");
                    default:
                        return SummaryDemo();
                }
            }
        }

        private string SummaryDemo()
        {
            switch (Kind)
            {
                case AmmoKind.DemoAsm:
                    return "射程 " + DemoNum("missileRange") + " · 伤害 " +
                           DemoNum("missileDamage") + " · 穿深 " + DemoNum("missilePenetration") +
                           " · ×" + DemoNum("missileCount");
                case AmmoKind.DemoAam:
                    return "射程 " + DemoNum("aamRange") + " · 伤害 " + DemoNum("aamDamage") +
                           " · ×" + DemoNum("aamCount");
                case AmmoKind.DemoAsw:
                    return "伤害 " + DemoNum("aswDamage") + " · 定深 " + DemoNum("aswDepth") +
                           " · ×" + DemoNum("bombCount");
                case AmmoKind.DemoGTorpedo:
                    return "航速 " + DemoNum("torpedoSpeed") + " · 射程 " + DemoNum("torpedoRange") +
                           " · 制导 " + DemoNum("torpedoHomingRange");
                default:
                    return SourceLabel;
            }
        }

        private string DemoNum(string field)
        {
            object v;
            if (DemoValues.TryGetValue(field, out v) && v != null) return Num(Convert.ToSingle(v, CultureInfo.InvariantCulture));
            return "?";
        }

        private static string Num(float v)
        {
            if (Mathf.Abs(v - Mathf.Round(v)) < 0.001f) return ((int)Mathf.Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 弹药目录 / 挂点映射 / 应用逻辑。
    /// - ammo.txt：ammo.&lt;弹药ID&gt;.kind = bomb|torpedo|rocket|mg，以及 name/damage/...
    /// - aircraft.txt：&lt;零件ID&gt;.hardpoint.&lt;n&gt; = &lt;弹药ID&gt;（n 从 0 开始，n 对应挂点按钮序号）
    /// - loadouts.txt：玩家在二级菜单里选的挂点映射，优先级高于 aircraft.txt（同键覆盖）
    /// 未配置挂点的飞机完全不动（保证原版/旧配置行为不变）。
    /// </summary>
    internal static class AmmoCatalog
    {
        private static CfgTable _ammo;
        private static CfgTable _loadouts;
        private static CfgTable _aircraft;

        // 规范 ID -> 定义（唯一值集合，菜单直接遍历 Values）
        private static readonly Dictionary<string, AmmoDef> _defs =
            new Dictionary<string, AmmoDef>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, AmmoDef> _byShort =
            new Dictionary<string, AmmoDef>(StringComparer.OrdinalIgnoreCase);

        // 零件ID -> 挂点序号 -> 弹药ID 原始字符串
        private static readonly Dictionary<string, SortedDictionary<int, string>> _defaultMap = NewMapDict();
        private static readonly Dictionary<string, SortedDictionary<int, string>> _selectedMap = NewMapDict();
        // loadout.<预设ID>.hardpoint.<n> = <弹药ID>
        private static readonly Dictionary<string, SortedDictionary<int, string>> _presets = NewMapDict();
        // 零件ID -> 预设ID
        private static readonly Dictionary<string, string> _defaultPreset =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> _selectedPreset =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, Dictionary<int, string>> _effective =
            new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _initialized;

        /// <summary>原生弹药数量。</summary>
        internal static int NativeCount { get; private set; }
        /// <summary>demo 弹药数量。</summary>
        internal static int DemoCount { get; private set; }
        /// <summary>已映射挂点的飞机数。</summary>
        internal static int MappedPartCount { get { return _defaultMap.Count + _selectedMap.Count; } }

        // =================================================================
        // 初始化 / 重载
        // =================================================================

        /// <summary>初始化弹药与挂载表。</summary>
        internal static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            _ammo = Tables.Get(Tables.Ammo);
            _loadouts = Tables.Get(Tables.Loadouts);
            _aircraft = Tables.Get(Tables.Aircraft);

            bool seeded = SeedDefaults();
            if (seeded)
            {
                _ammo.Save();
            }

            Rebuild();
            DemoAmmoCatalog.Initialize();
            AmmoLoadoutMenu.Install();

            Suite.Log.LogInfo("[Ammo] 弹药目录已加载：" + NativeCount + " 条原生弹药，" + DemoCount +
                              " 条 demo 弹药；挂点映射 " + MappedPartCount + " 架飞机");
        }

        /// <summary>重载弹药与挂载表。</summary>
        internal static void Reload()
        {
            if (!_initialized) { Initialize(); return; }

            _ammo = Tables.Get(Tables.Ammo);
            _loadouts = Tables.Get(Tables.Loadouts);
            _aircraft = Tables.Get(Tables.Aircraft);

            if (SeedDefaults()) _ammo.Save();
            Rebuild();
            DemoAmmoCatalog.Reload();

            Suite.Log.LogInfo("[Ammo] 已重载：" + NativeCount + " 条原生弹药，" + DemoCount +
                              " 条 demo 弹药；挂点映射 " + MappedPartCount + " 架飞机");
        }

        /// <summary>首次运行时铺默认弹药（只写不存在的键，不覆盖玩家改过的值）。</summary>
        private static bool SeedDefaults()
        {
            if (_ammo == null) return false;
            bool changed = false;

            // ---- 普通航空炸弹 ----
            changed |= _ammo.SetDefault("ammo.bomb", "kind", "bomb",
                "弹药类型：bomb 炸弹 / torpedo 鱼雷 / rocket 火箭弹 / mg 机枪");
            changed |= _ammo.SetDefault("ammo.bomb", "name", "普通航空炸弹", "显示名");
            changed |= _ammo.SetDefault("ammo.bomb", "damage", "500", "伤害");
            changed |= _ammo.SetDefault("ammo.bomb", "penetration", "60", "穿甲（毫米）");
            changed |= _ammo.SetDefault("ammo.bomb", "bulletType", "HE", "弹种：HE / AP / SAP");
            changed |= _ammo.SetDefault("ammo.bomb", "count", "2", "每个挂点的挂弹数（>1 时按原版连投）");

            // ---- 航空鱼雷 ----
            changed |= _ammo.SetDefault("ammo.torpedo", "kind", "torpedo", "弹药类型：torpedo 鱼雷");
            changed |= _ammo.SetDefault("ammo.torpedo", "name", "航空鱼雷", "显示名");
            changed |= _ammo.SetDefault("ammo.torpedo", "damage", "5000", "伤害");
            changed |= _ammo.SetDefault("ammo.torpedo", "speed", "612", "航速");
            changed |= _ammo.SetDefault("ammo.torpedo", "caliber", "305", "口径");
            changed |= _ammo.SetDefault("ammo.torpedo", "range", "11000", "射程");
            changed |= _ammo.SetDefault("ammo.torpedo", "height", "1000", "投雷高度");

            // ---- FFAR 火箭弹（复用炸弹挂点；attackRange>0 时 ACS 走火箭齐射逻辑）----
            changed |= _ammo.SetDefault("ammo.ffar", "kind", "rocket",
                "弹药类型：rocket 火箭弹（挂点仍是炸弹类，attackRange>0 时走齐射）");
            changed |= _ammo.SetDefault("ammo.ffar", "name", "FFAR \"小老鼠\" (Mighty Mouse)", "显示名");
            changed |= _ammo.SetDefault("ammo.ffar", "damage", "200", "伤害");
            changed |= _ammo.SetDefault("ammo.ffar", "penetration", "16", "穿甲（毫米）");
            changed |= _ammo.SetDefault("ammo.ffar", "bulletType", "SAP", "弹种：HE / AP / SAP");
            changed |= _ammo.SetDefault("ammo.ffar", "count", "57", "每个挂点的火箭弹总数");
            changed |= _ammo.SetDefault("ammo.ffar", "attackRange", "7400",
                "开火距离（米！1 米 = 2 引擎单位；7400 米 ≈ 3700 引擎单位）");
            changed |= _ammo.SetDefault("ammo.ffar", "salvo", "4", "每次齐射发数");
            changed |= _ammo.SetDefault("ammo.ffar", "speed", "0", "火箭弹初速（引擎单位/秒，0=用 ACS 默认 250）");

            return changed;
        }

        // =================================================================
        // 解析
        // =================================================================

        private static Dictionary<string, SortedDictionary<int, string>> NewMapDict()
        {
            return new Dictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        }

        private static void Rebuild()
        {
            _defs.Clear();
            _byShort.Clear();
            _defaultMap.Clear();
            _selectedMap.Clear();
            _presets.Clear();
            _defaultPreset.Clear();
            _selectedPreset.Clear();
            _effective.Clear();
            _warned.Clear();
            NativeCount = 0;
            DemoCount = 0;

            ParseAmmoTable();
            ParseMappings(_aircraft, _defaultMap, _defaultPreset);
            ParseMappings(_loadouts, _selectedMap, _selectedPreset);
        }

        private static void ParseAmmoTable()
        {
            if (_ammo == null) return;
            for (int i = 0; i < _ammo.Entries.Count; i++)
            {
                CfgEntry e = _ammo.Entries[i];
                if (e == null || string.IsNullOrEmpty(e.Id)) continue;
                if (!e.Id.StartsWith("ammo.", StringComparison.OrdinalIgnoreCase)) continue;

                string shortId = e.Id.Substring(5).Trim();
                if (shortId.Length == 0) continue;

                AmmoDef def;
                if (!_byShort.TryGetValue(shortId, out def))
                {
                    def = new AmmoDef { Id = "ammo." + shortId, ShortId = shortId };
                    _byShort[shortId] = def;
                    _defs[def.Id] = def;
                }

                string prop = (e.Prop ?? "").Trim();
                string value = (e.Value ?? "").Trim();
                switch (prop.ToLowerInvariant())
                {
                    case "kind": def.Kind = ParseKind(value, def.Kind); break;
                    case "name": def.Name = value; break;
                    case "damage": def.Damage = ParseFloat(value, def.Damage); break;
                    case "penetration": def.Penetration = ParseFloat(value, def.Penetration); break;
                    case "bullettype": def.BulletType = AirPlusSettings.ParseBulletType(value, def.BulletType); break;
                    case "count": def.Count = Mathf.Max(1, ParseInt(value, def.Count)); break;
                    case "speed": def.Speed = ParseFloat(value, def.Speed); break;
                    case "caliber": def.Caliber = ParseFloat(value, def.Caliber); break;
                    case "height": def.Height = ParseFloat(value, def.Height); break;
                    case "range": def.Range = ParseFloat(value, def.Range); break;
                    case "attackrange": def.AttackRangeMeters = ParseFloat(value, def.AttackRangeMeters); break;
                    case "salvo": def.Salvo = ParseFloat(value, def.Salvo); break;
                    case "rpm": def.Rpm = ParseFloat(value, def.Rpm); break;
                }
            }

            // 统计 + 过滤无效条目
            var bad = new List<string>();
            foreach (var kv in _defs)
            {
                if (kv.Value.Kind == AmmoKind.None) bad.Add(kv.Key);
            }
            for (int i = 0; i < bad.Count; i++)
            {
                AmmoDef d = _defs[bad[i]];
                WarnOnce("badkind:" + bad[i], "[Ammo] 弹药 " + bad[i] + " 的 kind 为空或无法识别，已忽略");
                _defs.Remove(bad[i]);
                if (!string.IsNullOrEmpty(d.ShortId)) _byShort.Remove(d.ShortId);
            }
            NativeCount = _defs.Count;
        }

        private static void ParseMappings(CfgTable table,
            Dictionary<string, SortedDictionary<int, string>> direct,
            Dictionary<string, string> presetOf)
        {
            if (table == null) return;
            for (int i = 0; i < table.Entries.Count; i++)
            {
                CfgEntry e = table.Entries[i];
                if (e == null || string.IsNullOrEmpty(e.Id)) continue;
                string prop = (e.Prop ?? "").Trim();
                string value = (e.Value ?? "").Trim();
                if (value.Length == 0) continue;

                // loadout.<预设ID>.hardpoint = <序号>（文件里写 loadout.<预设ID>.hardpoint.<序号>，
                // CfgTable 按最后一个点拆，于是 Id="loadout.<预设>.hardpoint"、Prop="<序号>"）
                if (e.Id.StartsWith("loadout.", StringComparison.OrdinalIgnoreCase) &&
                    e.Id.EndsWith(".hardpoint", StringComparison.OrdinalIgnoreCase))
                {
                    int cut = e.Id.Length - 8 - 10;
                    if (cut > 0)
                    {
                        string preset = e.Id.Substring(8, cut).Trim();
                        int n;
                        if (preset.Length > 0 && int.TryParse(prop, NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out n) && n >= 0)
                        {
                            SortedDictionary<int, string> pm;
                            if (!_presets.TryGetValue(preset, out pm))
                            {
                                pm = new SortedDictionary<int, string>();
                                _presets[preset] = pm;
                            }
                            pm[n] = value;
                        }
                    }
                    continue;
                }

                // <零件ID>.loadout = <预设ID>
                if (string.Equals(prop, "loadout", StringComparison.OrdinalIgnoreCase))
                {
                    presetOf[e.Id.Trim()] = value;
                    continue;
                }

                // <零件ID>.hardpoint.<序号> = <弹药ID>
                if (prop.StartsWith("hardpoint.", StringComparison.OrdinalIgnoreCase))
                {
                    int n;
                    if (!int.TryParse(prop.Substring(11), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out n) || n < 0) continue;
                    SortedDictionary<int, string> map;
                    if (!direct.TryGetValue(e.Id, out map))
                    {
                        map = new SortedDictionary<int, string>();
                        direct[e.Id] = map;
                    }
                    map[n] = value;
                }
            }
        }

        // =================================================================
        // 查询
        // =================================================================

        /// <summary>按 ID、短 ID 或名称查找弹药。</summary>
        internal static AmmoDef GetAmmo(string idOrName)
        {
            if (string.IsNullOrEmpty(idOrName)) return null;
            string s = idOrName.Trim();
            if (s.Length == 0) return null;

            AmmoDef d;
            if (_defs.TryGetValue(s, out d)) return d;
            if (s.StartsWith("ammo.", StringComparison.OrdinalIgnoreCase) && _defs.TryGetValue(s, out d)) return d;
            if (!s.Contains(".") && _defs.TryGetValue("ammo." + s, out d)) return d;
            if (_byShort.TryGetValue(s, out d)) return d;

            foreach (var kv in _defs)
            {
                if (string.Equals(kv.Value.Name, s, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            }
            return null;
        }

        /// <summary>全部弹药定义。</summary>
        internal static IEnumerable<AmmoDef> AllDefs { get { return _defs.Values; } }

        /// <summary>取某个零件的有效挂点映射（预设 &lt; aircraft.txt 直写 &lt; loadouts.txt 玩家选择）。</summary>
        internal static Dictionary<int, string> GetMappings(string partId)
        {
            if (string.IsNullOrEmpty(partId)) return new Dictionary<int, string>();
            Dictionary<int, string> cached;
            if (_effective.TryGetValue(partId, out cached)) return cached;

            SortedDictionary<int, string> merged = new SortedDictionary<int, string>();
            string preset;
            if (!_selectedPreset.TryGetValue(partId, out preset)) _defaultPreset.TryGetValue(partId, out preset);

            SortedDictionary<int, string> presetMap;
            if (!string.IsNullOrEmpty(preset) && _presets.TryGetValue(preset, out presetMap))
            {
                foreach (var kv in presetMap) merged[kv.Key] = kv.Value;
            }

            SortedDictionary<int, string> dm;
            if (_defaultMap.TryGetValue(partId, out dm))
            {
                foreach (var kv in dm) merged[kv.Key] = kv.Value;
            }

            SortedDictionary<int, string> sm;
            if (_selectedMap.TryGetValue(partId, out sm))
            {
                foreach (var kv in sm) merged[kv.Key] = kv.Value;
            }

            var result = new Dictionary<int, string>();
            foreach (var kv in merged) result[kv.Key] = kv.Value;
            _effective[partId] = result;
            return result;
        }

        /// <summary>这个弹药能不能挂到这架飞机上（按机种 + 是否有 demo proxy 判断）。</summary>
        internal static bool IsKindCompatible(Aircraft_Rts ac, AmmoKind kind)
        {
            if (ac == null || kind == AmmoKind.None) return false;

            bool demoKind = kind == AmmoKind.DemoAsm || kind == AmmoKind.DemoAam ||
                            kind == AmmoKind.DemoAsw || kind == AmmoKind.DemoGTorpedo;
            if (demoKind) return DemoAmmoCatalog.HasProxy(ac.gameObject);

            // 用「本舰改过的机种」判断：战斗中 InitializeAircraft 期间原版可能临时换过 ac.aircraftType（防强转崩溃），
            // 而且玩家在船坞里改的机种不写回 prefab，只能靠 ExtraSave 的覆盖表（m15817）。
            Aircraft_Rts.AircraftType type = ExtraSave.EffectiveType(ac);
            if (type == Aircraft_Rts.AircraftType.Fighter)
                return kind == AmmoKind.MachineGun || kind == AmmoKind.Aam || kind == AmmoKind.Missile;
            if (type == Aircraft_Rts.AircraftType.Reconnaissance) return kind == AmmoKind.MachineGun;
            // B / DB / TB：ACS 侧按挂点分派，允许炸弹 / 火箭 / 鱼雷 / 机枪混挂
            return kind == AmmoKind.Bomb || kind == AmmoKind.Rocket || kind == AmmoKind.Missile ||
                   kind == AmmoKind.Torpedo || kind == AmmoKind.MachineGun;
        }

        /// <summary>当前挂点可选的弹药列表（菜单用）。</summary>
        internal static List<AmmoDef> GetCompatibleAmmo(Aircraft_Rts ac)
        {
            var list = new List<AmmoDef>();
            if (ac == null) return list;
            foreach (var d in _defs.Values)
            {
                if (d != null && IsKindCompatible(ac, d.Kind)) list.Add(d);
            }
            list.Sort(delegate(AmmoDef a, AmmoDef b)
            {
                int ka = KindSortKey(a.Kind), kb = KindSortKey(b.Kind);
                if (ka != kb) return ka.CompareTo(kb);
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static int KindSortKey(AmmoKind kind)
        {
            switch (kind)
            {
                case AmmoKind.Bomb: return 10;
                case AmmoKind.Rocket: return 20;
                case AmmoKind.Missile: return 25;
                case AmmoKind.Aam: return 26;
                case AmmoKind.Torpedo: return 30;
                case AmmoKind.MachineGun: return 40;
                case AmmoKind.DemoAsm: return 50;
                case AmmoKind.DemoAam: return 60;
                case AmmoKind.DemoAsw: return 70;
                case AmmoKind.DemoGTorpedo: return 80;
                default: return 999;
            }
        }

        /// <summary>当前挂点挂的是什么（优先配置映射，其次读实际组件）。</summary>
        internal static string DescribeCurrent(Aircraft_Rts ac, int index)
        {
            if (ac == null) return "";
            string partId = AircraftTypeConfig.IdOf(ac);
            if (!string.IsNullOrEmpty(partId))
            {
                var map = GetMappings(partId);
                string ammoId;
                if (map.TryGetValue(index, out ammoId))
                {
                    AmmoDef d = GetAmmo(ammoId);
                    if (d != null) return d.DisplayName + " · " + d.KindLabel;
                }
            }

            var weapons = ac.airWeapons;
            if (weapons != null && index >= 0 && index < weapons.Length && weapons[index] != null)
            {
                return DescribeWeapon(weapons[index]);
            }
            return "（原版挂载）";
        }

        private static string DescribeWeapon(AirWeapon aw)
        {
            if (aw == null) return "";
            AirWeapon_Bomb bomb = aw as AirWeapon_Bomb;
            if (bomb != null)
            {
                return (string.IsNullOrEmpty(bomb.bombName) ? "炸弹" : bomb.bombName) +
                       " · 伤害 " + bomb.damage.ToString("0.##", CultureInfo.InvariantCulture) +
                       " · " + bomb.bulletType + " · ×" + Mathf.Max(1, bomb.count) +
                       (GameCompat.IsRocket(bomb) ? " · 火箭" : "");
            }
            AirWeapon_Torpedo torp = aw as AirWeapon_Torpedo;
            if (torp != null)
            {
                return (string.IsNullOrEmpty(torp.torpedoName) ? "鱼雷" : torp.torpedoName) +
                       " · 伤害 " + torp.damage.ToString("0.##", CultureInfo.InvariantCulture) +
                       " · 航速 " + torp.speed.ToString("0.##", CultureInfo.InvariantCulture);
            }
            AirWeapon_MachineGun mg = aw as AirWeapon_MachineGun;
            if (mg != null)
            {
                return (string.IsNullOrEmpty(mg.gunName) ? "机枪" : mg.gunName) +
                       " · 射速 " + mg.rpm.ToString("0.##", CultureInfo.InvariantCulture);
            }
            return aw.GetType().Name;
        }

        // =================================================================
        // 应用
        // =================================================================

        /// <summary>
        /// 按配置把挂点写成目标弹药。未配置挂点的飞机直接返回（保持原版）。
        /// 跨类替换时销毁旧的 AirWeapon 子类组件，并在同一个挂点 GameObject 上 AddComponent 目标类，
        /// 挂点 GameObject / 模型 / 挂点位置都不动（视觉沿用原挂点模型，和原版混挂表现一致）。
        /// </summary>
        internal static void ApplyLoadout(Aircraft_Rts ac)
        {
            if (ac == null) return;
            string partId = AircraftTypeConfig.IdOf(ac);
            if (string.IsNullOrEmpty(partId)) return;

            Dictionary<int, string> map = GetMappings(partId);
            if (map == null || map.Count == 0) return;
            ApplyMap(ac, map);
        }

        /// <summary>
        /// 用一份「挂点序号 → 弹药 ID」映射直接改装某架飞机实例。
        /// 与 ApplyLoadout 的区别：不查 loadouts.txt，用于按舰船存档的逐架挂载（ExtraSave）。
        /// </summary>
        internal static void ApplyMap(Aircraft_Rts ac, Dictionary<int, string> map)
        {
            if (ac == null) return;
            if (map == null || map.Count == 0) return;
            string partId = AircraftTypeConfig.IdOf(ac);

            // 预置体资源（不是场景里的实例）不动，避免破坏 mod 零件的模板
            if (!ac.gameObject.scene.IsValid()) return;

            // demo 飞机：映射里的主弹药是 demo 弹药时走 proxy 字段；原生弹药走原生路径
            if (DemoAmmoCatalog.ProxyType == null) DemoAmmoCatalog.EnsureScanned();
            Component proxy = DemoAmmoCatalog.FindProxy(ac.gameObject);
            if (proxy != null)
            {
                AmmoDef primary = PickPrimary(map);
                if (primary != null && primary.IsDemo)
                {
                    DemoAmmoCatalog.ApplyMapping(proxy, partId, primary);
                    return;
                }
            }

            var weapons = ac.airWeapons;
            if (weapons == null || weapons.Length == 0) return;

            bool replaced = false;
            foreach (var kv in map)
            {
                AmmoDef def = GetAmmo(kv.Value);
                if (def == null)
                {
                    WarnOnce("missing:" + kv.Value,
                        "[Ammo] 找不到弹药 " + kv.Value + "（" + partId + " 挂点 " + kv.Key + "），已跳过");
                    continue;
                }
                if (def.IsDemo) continue; // demo 弹药只走 proxy
                if (!IsKindCompatible(ac, def.Kind))
                {
                    WarnOnce("incompat:" + partId + ":" + def.Id + ":" + ac.aircraftType,
                        "[Ammo] " + partId + "（" + ac.aircraftType + "）不能挂 " + def.Id + "（" + def.KindLabel + "），已跳过");
                    continue;
                }

                int index = kv.Key;
                if (index < 0 || index >= weapons.Length)
                {
                    WarnOnce("badindex:" + partId + ":" + index,
                        "[Ammo] " + partId + " 没有第 " + index + " 个挂点（共 " + weapons.Length + " 个），已跳过");
                    continue;
                }

                AirWeapon current = weapons[index];
                if (current == null) continue;

                AirWeapon target = current;
                if (!MatchesKind(current, def.Kind))
                {
                    target = ReplaceWeapon(current, def.Kind);
                    if (target == null) continue;
                    weapons[index] = target;
                    replaced = true;
                }
                WriteFields(target, def);
            }

            if (replaced) RefreshSquadronWeapons(ac);
            // 挂了 fa18 demo 的飞机：把整机弹药参数同步给 PartAircraftProxy（数量/射程/齐射）
            try { Fa18Adapter.ApplyLoadoutToProxy(ac); } catch (System.Exception) { }
        }

        private static AmmoDef PickPrimary(Dictionary<int, string> map)
        {
            AmmoDef best = null;
            int bestIndex = int.MaxValue;
            foreach (var kv in map)
            {
                if (kv.Key >= bestIndex) continue;
                AmmoDef d = GetAmmo(kv.Value);
                if (d == null) continue;
                best = d;
                bestIndex = kv.Key;
            }
            return best;
        }

        private static bool MatchesKind(AirWeapon aw, AmmoKind kind)
        {
            if (aw == null) return false;
            switch (kind)
            {
                case AmmoKind.Bomb:
                case AmmoKind.Rocket:
                case AmmoKind.Missile:
                case AmmoKind.Aam: return aw is AirWeapon_Bomb;
                case AmmoKind.Torpedo: return aw is AirWeapon_Torpedo;
                case AmmoKind.MachineGun: return aw is AirWeapon_MachineGun;
                default: return false;
            }
        }

        private static AirWeapon ReplaceWeapon(AirWeapon old, AmmoKind kind)
        {
            if (old == null) return null;
            GameObject go = old.gameObject;
            bool folded = old.HideOnAircraftWingFolded;
            try
            {
                UnityEngine.Object.Destroy(old);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 销毁旧挂点组件失败: " + ex.Message);
                return null;
            }

            AirWeapon added = null;
            try
            {
                switch (kind)
                {
                    case AmmoKind.Bomb:
                    case AmmoKind.Rocket:
                    case AmmoKind.Missile:
                    case AmmoKind.Aam: added = go.AddComponent<AirWeapon_Bomb>(); break;
                    case AmmoKind.Torpedo: added = go.AddComponent<AirWeapon_Torpedo>(); break;
                    case AmmoKind.MachineGun: added = go.AddComponent<AirWeapon_MachineGun>(); break;
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 添加挂点组件失败: " + ex.Message);
            }
            if (added != null) added.HideOnAircraftWingFolded = folded;
            return added;
        }

        private static void WriteFields(AirWeapon aw, AmmoDef def)
        {
            if (aw == null || def == null) return;
            switch (def.Kind)
            {
                case AmmoKind.Bomb:
                case AmmoKind.Rocket:
                case AmmoKind.Missile:
                case AmmoKind.Aam:
                {
                    AirWeapon_Bomb b = aw as AirWeapon_Bomb;
                    if (b == null) return;
                    b.bombName = string.IsNullOrEmpty(def.Name) ? def.Id : def.Name;
                    b.damage = def.Damage;
                    b.penetration = def.Penetration;
                    b.bulletType = def.BulletType;
                    b.count = Mathf.Max(1, def.Count);
                    if (def.Kind == AmmoKind.Missile || def.Kind == AmmoKind.Aam)
                    {
                        GameCompat.SetMissile(b, MetersToEngine(def.AttackRangeMeters), def.Speed > 0f ? def.Speed : 600f,
                                             Mathf.Max(1, Mathf.RoundToInt(def.Salvo)), def.Id,
                                             def.Damage, def.Penetration, (int)def.BulletType);
                    }
                    else if (def.Kind == AmmoKind.Rocket)
                    {
                        // 火箭参数存在插件侧（新版 AirWeapon_Bomb 没有这些字段），
                        // 由 Harmony 接管 ReleaseWeapon 时读 GameCompat.GetRocket 使用。
                        GameCompat.SetRocket(b, MetersToEngine(def.AttackRangeMeters), def.Speed,
                                             Mathf.Max(1, Mathf.RoundToInt(def.Salvo)), def.Id);
                    }
                    else
                    {
                        // 普通炸弹务必清零，否则会被当成火箭挂点
                        GameCompat.SetRocket(b, 0f, 0f, 1, null);
                    }
                    break;
                }
                case AmmoKind.Torpedo:
                {
                    AirWeapon_Torpedo t = aw as AirWeapon_Torpedo;
                    if (t == null) return;
                    t.torpedoName = string.IsNullOrEmpty(def.Name) ? def.Id : def.Name;
                    t.damage = def.Damage;
                    t.speed = def.Speed;
                    t.caliber = def.Caliber;
                    t.range = def.Range;
                    t.height = def.Height;
                    break;
                }
                case AmmoKind.MachineGun:
                {
                    AirWeapon_MachineGun mg = aw as AirWeapon_MachineGun;
                    if (mg == null) return;
                    mg.gunName = string.IsNullOrEmpty(def.Name) ? def.Id : def.Name;
                    float rpm = def.Rpm > 0f ? def.Rpm : def.Speed;
                    if (rpm > 0f) mg.rpm = rpm;
                    break;
                }
            }
        }

        /// <summary>米 → 引擎单位（游戏里 1 单位 = 2 米）。</summary>
        internal static float MetersToEngine(float meters)
        {
            if (meters <= 0f) return 0f;
            return meters / Mathf.Max(0.0001f, Game.DISTANCE_RATIO);
        }

        private static void RefreshSquadronWeapons(Aircraft_Rts ac)
        {
            if (ac == null) return;
            try
            {
                Squadron squadron = ac.squadron;
                if (squadron != null) squadron.ReInitilizeSquadronAirWeapon();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 重新收集中队挂点失败: " + ex.Message);
            }
        }

        // =================================================================
        // 玩家选择 / UI 刷新
        // =================================================================

        /// <summary>二级菜单里选中某挂点的弹药：写 loadouts.txt + 立即应用 + 刷新中队面板。</summary>
        internal static void Select(Aircraft_Rts ac, int hardpoint, AmmoDef def)
        {
            if (ac == null || def == null || hardpoint < 0) return;
            string partId = AircraftTypeConfig.IdOf(ac);
            if (string.IsNullOrEmpty(partId))
            {
                Suite.Log.LogWarning("[Ammo] 无法识别飞机零件 ID，挂载未保存");
                return;
            }

            if (_loadouts == null) _loadouts = Tables.Get(Tables.Loadouts);
            _loadouts.Set(partId, "hardpoint." + hardpoint, def.Id);
            try
            {
                _loadouts.Save();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 写入 loadouts.txt 失败: " + ex.Message);
            }

            SortedDictionary<int, string> sm;
            if (!_selectedMap.TryGetValue(partId, out sm))
            {
                sm = new SortedDictionary<int, string>();
                _selectedMap[partId] = sm;
            }
            sm[hardpoint] = def.Id;
            _effective.Clear();

            ApplyLoadout(ac);
            RefreshPanel(ac);

            Suite.Log.LogInfo("[Ammo] " + partId + " 挂点 " + hardpoint + " → " + def.Id + "（" + def.DisplayName + "）");
        }

        /// <summary>刷新中队面板的挂点按钮/提示（面板正在显示这架飞机时重建挂点按钮）。</summary>
        internal static void RefreshPanel(Aircraft_Rts ac)
        {
            try
            {
                UI_SquadronPanel panel = UI_SquadronPanel.Instance;
                if (panel == null) return;
                if (ac != null && panel.selectedAircraft == ac) panel.LoadAircraftInformation(ac);
                panel.RefreshSquadronPanel();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 刷新中队面板失败: " + ex.Message);
            }
        }

        // =================================================================
        // demo 弹药注册（由 DemoAmmoCatalog 调用）
        // =================================================================

        /// <summary>注册一条 demo 弹药。</summary>
        internal static void RegisterDemoDef(AmmoDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.Id) || !def.IsDemo) return;
            if (_defs.ContainsKey(def.Id)) return;
            _defs[def.Id] = def;
            if (!string.IsNullOrEmpty(def.ShortId)) _byShort[def.ShortId] = def;
            DemoCount++;
        }

        /// <summary>移除全部 demo 弹药。</summary>
        internal static void RemoveDemoDefs()
        {
            if (DemoCount <= 0) return;
            var remove = new List<string>();
            foreach (var kv in _defs) if (kv.Value != null && kv.Value.IsDemo) remove.Add(kv.Key);
            for (int i = 0; i < remove.Count; i++)
            {
                AmmoDef d;
                if (!_defs.TryGetValue(remove[i], out d)) continue;
                _defs.Remove(remove[i]);
                if (d != null && !string.IsNullOrEmpty(d.ShortId)) _byShort.Remove(d.ShortId);
            }
            DemoCount = 0;
        }

        // =================================================================
        // 原版弹药提取桥（VanillaAmmo 使用；只补缺、不覆盖玩家配置）
        // =================================================================

        /// <summary>弹药表与挂载表是否就绪。</summary>
        internal static bool Ready { get { return _ammo != null && _loadouts != null; } }

        /// <summary>写入一条弹药默认值。</summary>
        internal static bool SetAmmoDefault(string id, string prop, string value, string note)
        {
            return _ammo != null && _ammo.SetDefault(id, prop, value, note);
        }

        /// <summary>写入一条挂载默认值。</summary>
        internal static bool SetLoadoutDefault(string partId, string prop, string value, string note)
        {
            return _loadouts != null && _loadouts.SetDefault(partId, prop, value, note);
        }

        /// <summary>保存弹药与挂载表。</summary>
        internal static void SaveTables()
        {
            if (_ammo != null) _ammo.Save();
            if (_loadouts != null) _loadouts.Save();
        }

        /// <summary>提取原版弹药后重建索引。</summary>
        internal static void RebuildAfterExtract()
        {
            Rebuild();
        }
        // =================================================================
        // 小工具
        // =================================================================

        private static AmmoKind ParseKind(string text, AmmoKind fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string s = text.Trim();
            if (s.Equals("mg", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("machinegun", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("gun", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("machine_gun", StringComparison.OrdinalIgnoreCase)) return AmmoKind.MachineGun;
            if (s.Equals("asm", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("anti_ship", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("antiship", StringComparison.OrdinalIgnoreCase)) return AmmoKind.Missile;
            if (s.Equals("aam", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("anti_air", StringComparison.OrdinalIgnoreCase)) return AmmoKind.Aam;
            AmmoKind parsed;
            if (Enum.TryParse(s, true, out parsed)) return parsed;
            return fallback;
        }

        private static float ParseFloat(string text, float fallback)
        {
            float v;
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        private static int ParseInt(string text, int fallback)
        {
            int v;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        private static void WarnOnce(string key, string message)
        {
            if (!_warned.Add(key)) return;
            if (Suite.Log != null) Suite.Log.LogWarning(message);
        }
    }
}
