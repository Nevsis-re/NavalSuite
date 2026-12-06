using System;
using System.Collections.Generic;

namespace NavalSuite
{
    /// <summary>
    /// 全局功能开关（features.txt，m15734）。
    /// 键格式：&lt;功能名&gt;.enabled = 1/0。缺省一律为 1（开）。
    /// 层级：子功能关闭时父模块也视为关闭（例：whiteModel 关闭 → module.builder 下少一个功能，但 module.builder 本身仍开）。
    /// 注意：补丁类是否挂钩在启动时决定（F5 只重读配置，不会补挂/摘掉已经打上的补丁）。
    /// </summary>
    internal static class FeatureGate
    {
        /// <summary>功能开关使用的字段名。</summary>
        internal const string Prop = "enabled";

        /// <summary>单个功能开关的定义。</summary>
        internal sealed class Def
        {
            /// <summary>开关键。</summary>
            internal readonly string Key;
            /// <summary>开关说明。</summary>
            internal readonly string Desc;
            /// <summary>默认是否开启。</summary>
            internal readonly bool DefaultOn;
            /// <summary>创建开关定义。</summary>
            internal Def(string key, string desc, bool defaultOn = true)
            {
                Key = key;
                Desc = desc;
                DefaultOn = defaultOn;
            }
        }

        /// <summary>所有可开关的功能（顺序即 features.txt 里的顺序，也是编辑器里的顺序）。</summary>
        internal static readonly Def[] Defs =
        {
            // ---- 模块级：关掉等于整个模块不初始化、不挂钩补丁、不跑 Tick ----
            new Def("module.weapons",      "武器数值覆盖模块（weapons.txt：射程/伤害/装填等）"),
            new Def("module.missiles",     "导弹机制模块（missiles.txt：齐射/轮次/拦截）"),
            new Def("module.radar",        "雷达与视野模块（radars.txt：探测距离/对空对海）"),
            new Def("module.wingman",      "僚机指挥与 AI 模块（ai.txt：接管组/油门/阵位）"),
            new Def("module.airplus",      "空中增强模块（弹药、挂载、克隆机、fa18 适配、模型导入）"),
            new Def("module.builder",      "船坞工具模块（倒角、画线填充、框选、白模、彩模）"),
            new Def("module.tactics",      "战术视角模块（F1~F4 接管友舰、20 中队、A 中队）"),
            new Def("module.perf",         "性能工具模块（渲染优化、船体合批、帧统计）"),
            new Def("module.ui",           "界面增强模块（主菜单版本号显示等）"),

            // ---- 细分功能 ----
            new Def("vision",              "雷达视野与接触门控（剪影距离、锁定门限、AI 目标过滤）"),
            new Def("datalink",            "fa18 数据链桥（三波段视野、雷达表推送；没装 fa18 时不生效）"),
            new Def("aamSalvo",            "AAM 多目标齐射（同一波次向多个不同目标各发射一枚，替代 fa18 的一波一枚轮询）"),
            new Def("ammo",                "弹药目录与换装（ammo.txt / loadouts.txt）"),
            new Def("loadoutEditor",       "船坞挂载编辑器（F8：按当前舰的飞机刷挂载）"),
            new Def("modelImport",         "飞机 / 弹药模型导入（F7：机身与武器模型分离）"),
            new Def("whiteModel",          "白模导出（F10：合并外表面、只导船体、加密 .nsobj）"),
            new Def("coloredModel",        "彩模导入（F11：带材质的 OBJ / .nsobj 导回船坞）"),
            new Def("cavity",              "倒角模具 2992（体积缩放、存档 vertexData、修改面板）"),
            new Def("lineFill",            "画线填充工具"),
            new Def("multiSelect",         "框选与批量操作（平拖框选、右键菜单）"),
            new Def("shipCombine",         "船体合批"),
            new Def("perf.render",         "渲染优化（RenderPerf：阴影/碰撞体/渲染器）"),
        new Def("render.boost",        "画质增强（高/极高档提高阴影距离与分辨率、像素灯、MSAA、各向异性、LOD、海洋与天空精度）"),
            new Def("perf.builder",        "船坞性能统计（BuilderPerf）"),
            new Def("aircraftClone",       "配置表克隆机与克隆件数值"),
            new Def("ammoExtract",         "原版飞机挂点提取（VanillaAmmo：写入 ammo.txt / loadouts.txt）"),
            new Def("supply",              "补给与维修件（2993~3000）"),
            new Def("squadron20",          "20 中队底栏（~ + 1~0 选第二排）"),
            new Def("attackSquadron",      "A 中队（B/TB/DB 可混编）"),
            new Def("rtsControl",          "战术视角接管友舰（F1~F4）"),
            new Def("partData",            "原版零件数值扫描（_part_defaults.txt）"),
            new Def("versionTag",          "主菜单版本号显示"),
            new Def("fa18.chaff",          "fa18 干扰弹（容量 = 深弹备弹 x8，默认 B 键）"),

            // ---- 拦截型优化 / 诊断（默认关：不挂钩，最接近原版；需要时再开）----
            new Def("perf.uiCache",        "UI 值缓存拦截（UGUI/TMP 的 set_text/颜色/滑条/布局节流；关掉就完全不挂钩）", false),
            new Def("diag.aircraft",       "飞机起降与存档诊断日志（跑道/出击/回收/存读档流程；关掉就完全不挂钩）", false),

            // ---- 引擎接口：多线程 / GPU（m22294；不挂钩任何游戏方法，只调 Unity 原生 API）----
            new Def("perf.mt",             "多线程加速（顶点焊接、批量包围盒/距离等纯 CPU 大循环交给线程池；Unity 对象仍在主线程访问）"),
            new Def("perf.gpuInstancing",  "GPU 实例化（给共用材质的零件材质打开 Material.enableInstancing，减少绘制提交）"),
        };

        /// <summary>子功能 → 父模块。父模块关掉时子功能一并视为关闭。</summary>
        private static readonly Dictionary<string, string> Parents =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "vision", "module.radar" },
            { "datalink", "module.airplus" },
            { "ammo", "module.airplus" },
            { "loadoutEditor", "module.airplus" },
            { "modelImport", "module.airplus" },
            { "aircraftClone", "module.airplus" },
            { "ammoExtract", "module.airplus" },
            { "supply", "module.airplus" },
            { "whiteModel", "module.builder" },
            { "coloredModel", "module.builder" },
            { "cavity", "module.builder" },
            { "lineFill", "module.builder" },
            { "multiSelect", "module.builder" },
            { "squadron20", "module.tactics" },
            { "attackSquadron", "module.tactics" },
            { "rtsControl", "module.tactics" },
            { "shipCombine", "module.perf" },
            { "perf.render", "module.perf" },
            { "perf.builder", "module.perf" },
            { "fa18.chaff", "module.airplus" },
            { "versionTag", "module.ui" },
            { "perf.uiCache", "module.perf" },
            { "perf.mt", "module.perf" },
            { "perf.gpuInstancing", "module.perf" },
            { "diag.aircraft", "module.airplus" },
        };

        private static CfgTable _t;
        private static readonly Dictionary<string, bool> _cache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>已启用的开关数量。</summary>
        internal static int EnabledCount { get; private set; }
        /// <summary>已禁用的开关数量。</summary>
        internal static int DisabledCount { get; private set; }

        /// <summary>载入功能开关表并补齐默认项。</summary>
        internal static void Init()
        {
            _t = Tables.Get(Tables.Features);
            bool added = SeedDefaults();
            if (added)
            {
                try { _t.Save(); }
                catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning("[功能开关] 写 features.txt 失败: " + ex.Message); }
            }
            Reload();
        }

        /// <summary>F5 时重读：只清缓存，tick/GUI 立刻按新值工作。</summary>
        internal static void Reload()
        {
            _cache.Clear();
            EnabledCount = 0;
            DisabledCount = 0;
            for (int i = 0; i < Defs.Length; i++)
            {
                if (On(Defs[i].Key)) EnabledCount++; else DisabledCount++;
            }
        }

        /// <summary>查询功能开关，子开关会继承父开关状态。</summary>
        internal static bool On(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;

            bool v;
            if (_cache.TryGetValue(key, out v)) return v;

            v = ReadSelf(key);
            if (v)
            {
                string parent;
                if (Parents.TryGetValue(key, out parent) && !string.IsNullOrEmpty(parent)) v = On(parent);
            }

            _cache[key] = v;
            return v;
        }

        /// <summary>修改并保存功能开关。</summary>
        internal static void Set(string key, bool on)
        {
            if (string.IsNullOrEmpty(key) || _t == null) return;
            _t.Set(key, Prop, on ? "1" : "0");
            try { _t.Save(); }
            catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning("[功能开关] 保存失败: " + ex.Message); }
            _cache.Clear();
            if (Suite.Log != null) Suite.Log.LogInfo("[功能开关] " + key + " -> " + (on ? "开" : "关"));
        }

        /// <summary>
        /// 把一个补丁类 / 模块类映射到功能键；返回 null 表示不受开关控制（核心功能）。
        /// 关键词优先，其次按命名空间。
        /// </summary>
        internal static string FeatureOf(Type t)
        {
            if (t == null) return null;
            string full;
            try { full = t.FullName ?? t.Name; }
            catch (Exception) { full = t.Name; }

            // [SuiteGate("key")] 优先（明确的开关标注，不再靠类名猜）
            try
            {
                var gate = Attribute.GetCustomAttribute(t, typeof(SuiteGateAttribute), true) as SuiteGateAttribute;
                if (gate != null) return gate.Key;
            }
            catch (Exception) { }

            // 再按具体功能（越具体越靠前）
            if (full.Contains("Cavity2992") || full.Contains("CavityCut")) return "cavity";
            if (full.Contains("LineFill")) return "lineFill";
            if (full.Contains("BuilderMultiSelect")) return "multiSelect";
            if (full.Contains("WhiteModel")) return "whiteModel";
            if (full.Contains("ColoredModel")) return "coloredModel";
            if (full.Contains("AircraftModelImport") || full.Contains("ObjMiniLoader")) return "modelImport";
            if (full.Contains("DockLoadoutEditor")) return "loadoutEditor";
            if (full.Contains("RtsSquadronUi")) return "squadron20";
            if (full.Contains("AttackSquadron")) return "attackSquadron";
            if (full.Contains("VersionTag")) return "versionTag";
            if (full.Contains("ShipCombiner")) return "shipCombine";
            if (full.Contains("RenderPerf")) return "perf.render";
            if (full.Contains("BuilderPerf")) return "perf.builder";
            if (full.Contains("PartDefaults")) return "partData";
            if (full.Contains("SupplyAura")) return "supply";
            if (full.Contains("VanillaAmmo")) return "ammoExtract";
            if (full.Contains("AircraftClone") || full.Contains("CloneIcon")) return "aircraftClone";
            if (full.Contains("Fa18")) return "datalink";
            if (full.Contains("DatalinkBridge")) return "vision";
            if (full.Contains("NativeGate") || full.Contains("Vision")) return "vision";
            if (full.Contains("TacticalControl")) return "rtsControl";
            if (full.Contains("Wingman")) return "module.wingman";
            if (full.Contains("Ammo")) return "ammo";

            // 再按模块命名空间
            if (full.Contains("NavalSuite.Modules.Radar")) return "module.radar";
            if (full.Contains("NavalSuite.Modules.Weapons")) return "module.weapons";
            if (full.Contains("NavalSuite.Modules.Missiles")) return "module.missiles";
            if (full.Contains("NavalSuite.Modules.AirPlus")) return "module.airplus";
            if (full.Contains("NavalSuite.Modules.Builder")) return "module.builder";
            if (full.Contains("NavalSuite.Modules.Tactics")) return "module.tactics";
            if (full.Contains("NavalSuite.Modules.Perf")) return "module.perf";
            if (full.Contains("NavalSuite.Modules.Data") || full.Contains("NavalSuite.Modules.Ui")) return "module.ui";
            return null;
        }

        private static bool ReadSelf(string key)
        {
            if (_t == null) return true;
            try { return _t.GetBool(key, Prop, true); }
            catch (Exception) { return true; }
        }

        private static bool SeedDefaults()
        {
            bool added = false;
            for (int i = 0; i < Defs.Length; i++)
            {
                try
                {
                    if (string.IsNullOrEmpty(_t.GetString(Defs[i].Key, Prop, "")))
                    {
                        _t.SetDefault(Defs[i].Key, Prop, Defs[i].DefaultOn ? "1" : "0", Defs[i].Desc + "（1=开 0=关）");
                        added = true;
                    }
                }
                catch (Exception) { }
            }
            return added;
        }

        /// <summary>供 /dump 之类诊断用的一行文本。</summary>
        internal static string Summary()
        {
            return "功能开关：开 " + EnabledCount + " 项 / 关 " + DisabledCount + " 项（features.txt，F5 重读）";
        }
    }
}
