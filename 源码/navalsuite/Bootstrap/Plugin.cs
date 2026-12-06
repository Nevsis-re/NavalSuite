using System;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NavalSuite.Modules.AirPlus;
using NavalSuite.Modules.Builder;
using NavalSuite.Modules.Data;
using NavalSuite.Modules.Perf;
using NavalSuite.Modules.Radar;
using NavalSuite.Modules.Tactics;
using NavalSuite.Modules.Weapons;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 主插件入口（只有这一个 BepInPlugin）。功能实现分散在多个程序集：
    ///   suilt.NavalSuite.Core.dll     —— 公共设施（配置表、兼容层、宿主 Suite）
    ///   suilt.NavalSuite.Radar.dll    —— 雷达 / 视野 / 数据链
    ///   suilt.NavalSuite.Weapons.dll  —— 舰炮 / 导弹 / 弹药量
    ///   suilt.NavalSuite.Air.dll      —— 飞机 / 挂载 / 补给
    ///   suilt.NavalSuite.Builder.dll  —— 船坞建模（倒角、画线、白模、彩模、框选）
    ///   suilt.NavalSuite.Tactics.dll  —— 战术视角 / 僚机 / 20 中队
    ///   suilt.NavalSuite.Perf.dll     —— 性能与合批
    /// 全部功能都通过 Harmony 在运行时补进原版 Assembly-CSharp，**不修改、不打包游戏程序集**。
    /// </summary>
    [BepInPlugin(Suite.Guid, "suilt.NavalSuite", Suite.Version)]
    public class SuitePlugin : BaseUnityPlugin
    {
        private ConfigEntry<KeyCode> _keyReload;
        private ConfigEntry<KeyCode> _keyDump;
        private ConfigEntry<KeyCode> _keyRenderers;
        private ConfigEntry<KeyCode> _keyColliders;
        private ConfigEntry<KeyCode> _keyShadows;
        private ConfigEntry<KeyCode> _keyCombine;        // 船体合批
        private ConfigEntry<KeyCode> _keyChaff;          // fa18 干扰弹（m15181）
        private ConfigEntry<float> _frameBudget;         // 每帧主线程预算（m15817）
        private ConfigEntry<float> _nightLight;         // 夜间月光直射系数
        private ConfigEntry<float> _nightShadow;        // 夜间月光阴影强度
        private ConfigEntry<float> _nightReflect;       // 夜间环境反射系数

        private bool _warnedKeyClash;

        private void Awake()
        {
            Suite.Instance = this;
            Suite.Log = Logger;

            try
            {
                Suite.TableDir = Path.Combine(Paths.ConfigPath, "NavalSuite");
                if (!Directory.Exists(Suite.TableDir)) Directory.CreateDirectory(Suite.TableDir);

                Suite.Verbose = Config.Bind("general", "verbose", false,
                    "详细日志：把模块初始化与热重载过程都写进 BepInEx 日志（排查问题用）");

                _keyReload = Config.Bind("hotkeys", "reload", KeyCode.F5,
                    "重新读取配置表（BepInEx\\config\\NavalSuite\\*.txt）");
                _keyDump = Config.Bind("hotkeys", "dump", KeyCode.F9,
                    "把当前性能 / 视野 / 弹药诊断打印到日志");
                _keyRenderers = Config.Bind("hotkeys", "toggleRenderers", KeyCode.None,
                    "切换船坞渲染优化（None = 不绑定）");
                _keyColliders = Config.Bind("hotkeys", "toggleColliders", KeyCode.None,
                    "切换船坞碰撞体优化（None = 不绑定）");
                _keyShadows = Config.Bind("hotkeys", "toggleShadows", KeyCode.None,
                    "切换船坞阴影优化（None = 不绑定）");
                _keyCombine = Config.Bind("hotkeys", "combine", KeyCode.None,
                    "切换船体合批（None = 不绑定）");
                _keyChaff = Config.Bind("hotkeys", "deployChaff", KeyCode.B,
                    "放一轮 fa18 干扰弹：容量 = 深弹备弹 x8，fa18 内部做雷达静默与诱骗（None = 不绑定）");
                _frameBudget = Config.Bind("general", "frameBudgetMs", 3.5f,
                    "插件每帧允许占用的主线程预算（毫秒）。超出后本帧跳过非关键 Tick（关键 UI/操作不跳）。0 = 不限。调小 = FPS 更稳，调大 = 更跟手。");

                try { PerfGuard.BudgetMs = Mathf.Max(0f, _frameBudget.Value); } catch (Exception) { }

                // 夜晚环境光压暗是写死在 NightDimmer.Factor 里的（用户要求：环境光不做成配置项），
                // 这里只留月光/阴影/反射三个可选系数。
                _nightLight = Config.Bind("general", "nightLightScale", 0.60f,
                    "战斗里夜晚的月光直射强度系数（乘在 TOD_Sky Night.LightIntensity 原值上）：1 = 原版，0.6 = 月亮更弱、船体阴影不刺眼。");
                _nightShadow = Config.Bind("general", "nightShadowStrength", 0.55f,
                    "战斗里夜晚的月光阴影强度：1 = 原版硬阴影，0.55 = 夜里更柔（配合更暗的环境光）。");
                _nightReflect = Config.Bind("general", "nightReflection", 0.35f,
                    "战斗里夜晚的环境反射系数：1 = 原版，0.35 = 水面与船壳反光更暗。");
                ApplyNightConfig();

                Suite.Harmony = new Harmony(Suite.Guid);

                // 授权与来源声明（m00727 后续）：随包分发的 fa18 演示 mod 与游戏本体版权都写清楚，
                // 免得用户/第三方误以为本套件主张那部分著作权。
                try
                {
                    Logger.LogInfo("[声明] fa18 演示 mod（fa18final.namod / fa18finalconfig.xml 及配套 Fa18Lock 隔离加载器）"
                        + "经原作者授权在本套件中集成、改造并随包分发；原始作品版权仍归原作者。");
                    Logger.LogInfo("[声明] NavalArt 游戏本体及其资源版权归 RZEntertainment / 原作者所有；本套件不含、不分发游戏程序集，"
                        + "所有对游戏的修改都在运行时通过 Harmony 完成。ReShade 安装器由启动器从官网下载，不再随包分发。");
                }
                catch (Exception) { }

                // 先把同目录的 suilt.NavalSuite.*.dll 全部加载进来，否则只在 Update/OnGUI 里用到的
                // 模块（性能、战术）此刻还没进 AppDomain，模块与补丁都会被漏掉。
                Suite.EnsureAssembliesLoaded();

                Tables.Init(Suite.TableDir);
                FeatureGate.Init();
                NavalSuite.Modules.AirPlus.Fa18Tuning.Reload();
                NavalSuite.Modules.Perf.RenderCadence.Reload();
                WikiDefaults.Init(Suite.TableDir);
                InitIf("partData", () => PartDefaults.Init(Suite.TableDir), "PartDefaults.Init");

                InitIf("ammo", AmmoMagazine.Init, "AmmoMagazine.Init");
                InitIf("supply", SupplyAura.Init, "SupplyAura.Init");
                InitIf("cavity", CavityCut.Init, "CavityCut.Init");
                InitIf("loadoutEditor", DockLoadoutEditor.Init, "DockLoadoutEditor.Init");
                InitIf("lineFill", LineFillTool.Init, "LineFillTool.Init");
                InitIf("whiteModel", WhiteModelExport.Init, "WhiteModelExport.Init");
                InitIf("coloredModel", ColoredModel.Init, "ColoredModel.Init");
                InitIf("modelImport", AircraftModelImport.Init, "AircraftModelImport.Init");

                Suite.DiscoverModules();
                Suite.InitializeModules();
                if (FeatureGate.On("vision")) Safe(Vision.Install, "Vision.Install");
                if (FeatureGate.On("perf")) Safe(NavalSuite.Modules.Perf.FrameProfiler.Install, "FrameProfiler.Install");
                Suite.PatchEverything();
                CspApi.Init();
                CspHooks.Init();
                ApplyChaffKeyFromTable();
                Suite.LogSummary();

                Logger.LogInfo("[NavalSuite] suilt.NavalSuite " + Suite.Version
                               + " 已加载：功能全部通过 Harmony 运行时注入原版 Assembly-CSharp（不修改游戏文件）。");
            }
            catch (Exception ex)
            {
                Logger.LogError("[NavalSuite] 初始化失败: " + ex);
            }
        }

        private void Update()
        {
            PerfGuard.BeginFrame();
            Safe(Suite.SampleFrameTime, "SampleFrameTime");

            try
            {
                if (_keyReload != null && Pressed(_keyReload.Value))
                {
                    Suite.ReloadAll();
                    FeatureGate.Reload();
                    NavalSuite.Modules.AirPlus.Fa18Tuning.Reload();
                    NavalSuite.Modules.Perf.PhysicsTuning.Reload();
                    NavalSuite.Modules.Perf.RenderCadence.Reload();
                    ApplyChaffKeyFromTable();
                    try { PerfGuard.BudgetMs = Mathf.Max(0f, _frameBudget.Value); } catch (Exception) { }
                    ApplyNightConfig();
                }
                if (_keyDump != null && Pressed(_keyDump.Value)) DumpAll();
                if (_keyRenderers != null && _keyRenderers.Value != KeyCode.None && Pressed(_keyRenderers.Value)) RenderPerf.ToggleRenderers();
                if (_keyColliders != null && _keyColliders.Value != KeyCode.None && Pressed(_keyColliders.Value)) RenderPerf.ToggleColliders();
                if (_keyShadows != null && _keyShadows.Value != KeyCode.None && Pressed(_keyShadows.Value)) RenderPerf.ToggleShadows();
                if (_keyCombine != null && _keyCombine.Value != KeyCode.None && Pressed(_keyCombine.Value)) ShipCombiner.Toggle();
                if (_keyChaff != null && _keyChaff.Value != KeyCode.None && Pressed(_keyChaff.Value)) DeployChaff();
            }
            catch (Exception ex)
            {
                Logger.LogWarning("[NavalSuite] 热键处理失败: " + ex.Message);
            }

            TickIf("datalink", Fa18VisionBridge.Tick, "Fa18VisionBridge.Tick");
            TickIf("datalink", Fa18Adapter.Tick, "Fa18Adapter.Tick");
            TickIf("aamSalvo", NavalSuite.Modules.AirPlus.AamSalvo.Tick, "AamSalvo.Tick");
            TickIf("datalink", NavalSuite.Modules.AirPlus.InfoChainHud.Tick, "InfoChainHud.Tick");
            TickAlways("rtsControl", TacticalControl.Tick, "TacticalControl.Tick");
            TickAlways("squadron20", RtsSquadronUi.Tick, "RtsSquadronUi.Tick");
            TickIf("vision", Vision.Tick, "Vision.Tick");
            if (FeatureGate.On("vision"))
            {
                Safe(() =>
                {
                    var rt = RunTime_Manager.instance;
                    if (rt != null) DatalinkBridge.Tick(rt);
                }, "DatalinkBridge.Tick");
            }
            TickAlways("multiSelect", NightDimmer.Tick, "NightDimmer.Tick");
            TickIf("perf.render", RenderPerf.Tick, "RenderPerf.Tick");
            TickIf("render.boost", NavalSuite.Modules.Perf.RenderQualityBoost.Tick, "RenderQualityBoost.Tick");
            TickIf("perf", NavalSuite.Modules.Perf.PhysicsTuning.Tick, "PhysicsTuning.Tick");
            TickIf("perf.gpuInstancing", NavalSuite.Modules.Perf.GpuInstancing.Tick, "GpuInstancing.Tick");
            TickIf("perf.builder", BuilderPerf.Tick, "BuilderPerf.Tick");
            if (FeatureGate.On("perf.render"))
            {
                TickIf("perf.render", NavalSuite.Modules.Perf.RenderCadence.Tick, "RenderCadence.Tick");
            }
            TickAlways("perf.mt", NavalSuite.AsyncWork.Tick, "AsyncWork.Tick");
            TickIf("shipCombine", ShipCombiner.Tick, "ShipCombiner.Tick");
            TickIf("partData", PartDefaults.Tick, "PartDefaults.Tick");
            TickIf("ammoExtract", VanillaAmmo.Tick, "VanillaAmmo.Tick");
            TickIf("ammo", DemoAmmoCatalog.Tick, "DemoAmmoCatalog.Tick");
            TickIf("supply", SupplyAura.Tick, "SupplyAura.Tick");
            TickIf("cavity", CavityCut.Tick, "CavityCut.Tick");
            TickIf("aircraftClone", AircraftCloneService.TickRefresh, "AircraftCloneService.TickRefresh");
            TickAlways("lineFill", LineFillTool.Tick, "LineFillTool.Tick");
            TickIf("whiteModel", WhiteModelExport.Tick, "WhiteModelExport.Tick");
            TickIf("coloredModel", ColoredModel.Tick, "ColoredModel.Tick");
            TickIf("modelImport", AircraftModelImport.Tick, "AircraftModelImport.Tick");
            TickAlways("multiSelect", BuilderMultiSelect.Tick, "BuilderMultiSelect.Tick");
            TickAlways("multiSelect", DockToolPanel.Tick, "DockToolPanel.Tick");
            TickAlways("multiSelect", UiProbe.Tick, "UiProbe.Tick");
            TickAlways("multiSelect", AutoPilot.Tick, "AutoPilot.Tick");
            TickAlways("cavity", Cavity2992Panel.Tick, "Cavity2992Panel.Tick");

            PerfGuard.Report();
            PerfGuard.EndFrame();
        }

        /// <summary>
        /// 战斗夜景的系数（m19680 / m00727）：月光直射、月光阴影、环境反射。
        /// 环境光压暗写死在 NightDimmer.Factor（用户要求不做成配置项）。
        /// 只在夜间战斗里生效；配置项写在 BepInEx 的 [general] 段，F5 重读。
        /// </summary>
        private void ApplyNightConfig()
        {
            try
            {
                NightDimmer.LightScale = Mathf.Clamp(_nightLight != null ? _nightLight.Value : 0.60f, 0.1f, 2f);
                NightDimmer.ShadowStrength = Mathf.Clamp(_nightShadow != null ? _nightShadow.Value : 0.55f, 0f, 1f);
                NightDimmer.ReflectionScale = Mathf.Clamp(_nightReflect != null ? _nightReflect.Value : 0.35f, 0.05f, 1f);
                // 环境光系数固定 <1，Enabled 恒为真；写在这里只是留一个开关入口。
                NightDimmer.Enabled = true;
            }
            catch (Exception) { }
        }

        /// <summary>fa18 干扰弹热键（m15181）：容量 = 深弹备弹 ×8，调用 fa18 的 FireDecoy。</summary>
        /// <summary>
        /// chaff.txt 的 global.deployKey 写了键名时，覆盖 BepInEx 配置文件里的热键。
        /// 这样改配置表就能改键，不用去改 cfg；留空则保持 ConfigEntry 的值。
        /// </summary>
        private void ApplyChaffKeyFromTable()
        {
            try
            {
                string name = NavalSuite.Modules.AirPlus.Fa18Tuning.ChaffDeployKey;
                if (string.IsNullOrEmpty(name) || _keyChaff == null) return;
                KeyCode key;
                if (!Enum.TryParse<KeyCode>(name, true, out key) || key == KeyCode.None)
                {
                    Logger.LogWarning("[NavalSuite] chaff.txt 的 global.deployKey 无法识别: " + name);
                    return;
                }
                if (_keyChaff.Value != key)
                {
                    _keyChaff.Value = key;
                    Logger.LogInfo("[NavalSuite] 干扰弹热键按配置表改为 " + key);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning("[NavalSuite] 应用干扰弹热键失败: " + ex.Message);
            }
        }

        private void DeployChaff()
        {
            try
            {
                if (!Fa18Adapter.Available)
                {
                    Logger.LogInfo("[fa18适配] 没装 fa18 demo，干扰弹不可用。");
                    return;
                }
                Ship_Manager ship = null;
                Ship_Manager[] all = UnityEngine.Object.FindObjectsOfType<Ship_Manager>();
                int team = RunTime_Manager.instance != null ? RunTime_Manager.instance.GetPlayerTeam() : -1;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].IsPlayer && all[i].team == team) { ship = all[i]; break; }
                }
                if (ship == null)
                {
                    Logger.LogInfo("[fa18适配] 没找到玩家舰，无法放干扰弹。");
                    return;
                }
                string how;
                bool ok = Fa18Adapter.TryDeployChaff(ship, out how);
                Logger.LogInfo("[fa18适配] 干扰弹" + (ok ? "已发射" : "未发射") + "：" + (how ?? "") +
                               "（剩余 " + Fa18Adapter.ChaffRemaining(ship) + " / 容量 " + Fa18Adapter.ChaffCapacity(ship) + "）");
            }
            catch (Exception ex)
            {
                Logger.LogWarning("[fa18适配] 干扰弹热键失败: " + ex.Message);
            }
        }
        private void LateUpdate()
        {
            Safe(Vision.Reassert, "Vision.Reassert");
        }

        private void OnGUI()
        {
            GuiIf("multiSelect", BuilderMultiSelect.DrawGui, "BuilderMultiSelect.DrawGui");
            GuiIf("loadoutEditor", DockLoadoutEditor.DrawGui, "DockLoadoutEditor.DrawGui");
            GuiIf("lineFill", LineFillTool.DrawGui, "LineFillTool.DrawGui");
            GuiIf("whiteModel", WhiteModelExport.DrawGui, "WhiteModelExport.DrawGui");
            GuiIf("coloredModel", ColoredModel.DrawGui, "ColoredModel.DrawGui");
            GuiIf("modelImport", AircraftModelImport.DrawGui, "AircraftModelImport.DrawGui");
            GuiIf("datalink", NavalSuite.Modules.AirPlus.InfoChainHud.DrawGui, "InfoChainHud.DrawGui");
            // m00727 缺陷校验：datalink 关掉时 DrawGui 不再执行，uGUI 根（DontDestroyOnLoad）会一直留在屏幕上。
            if (!FeatureGate.On("datalink"))
            {
                try { NavalSuite.Modules.AirPlus.InfoChainHud.HideUgui(); } catch (Exception) { }
            }
            if (UiProbe.On) GuiIf("multiSelect", UiProbe.DrawGui, "UiProbe.DrawGui"); // 测试探针（Ctrl+F12，m18788）
        }

        private void OnDestroy()
        {
            try { NavalSuite.AsyncWork.Drain(); } catch (Exception) { }
            try { ShipCombiner.Restore(); } catch (Exception) { }
            try { if (Suite.Harmony != null) Suite.Harmony.UnpatchSelf(); } catch (Exception) { }
        }

        /// <summary>
        /// 后台自动测试用的热键注入入口（m20878）：把按键挂进 InjectedKeys，
        /// 下一次 Update / 各模块 Tick 里的 Pressed() 就会当成“这一帧按下了”。
        /// 返回 false 表示这个键插件没接。
        /// </summary>
        internal static bool InjectHotkey(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            InjectedKeys.Push(key);
            return true;
        }

        /// <summary>真实按键或注入按键（m20878）。</summary>
        private static bool Pressed(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            return Input.GetKeyDown(key) || InjectedKeys.Tap(key);
        }

        private void DumpAll()
        {
            try { RenderPerf.Dump(); } catch (Exception ex) { Logger.LogWarning("[NavalSuite] RenderPerf.Dump: " + ex.Message); }
            try { BuilderPerf.Dump(); } catch (Exception ex) { Logger.LogWarning("[NavalSuite] BuilderPerf.Dump: " + ex.Message); }
            try { Vision.DebugReport(); } catch (Exception ex) { Logger.LogWarning("[NavalSuite] Vision.DebugReport: " + ex.Message); }
            try { Logger.LogInfo("[NavalSuite] 帧时间: 平均 " + Suite.FrameAvgDt.ToString("F1") + "ms / 峰值 " + Suite.FrameMaxDt.ToString("F1") + "ms"); }
            catch (Exception) { }
            try { PerfGuard.LogSummary(); } catch (Exception) { }
        }

        /// <summary>features.txt 开关：关掉的功能不跑 Tick；主线程预算用尽时本帧跳过（m15817）。</summary>
        private void TickIf(string feature, Action action, string name)
        {
            if (!FeatureGate.On(feature)) return;
            if (!PerfGuard.Allow(name))
            {
                PerfGuard.Skip();
                return;
            }
            Safe(action, name);
        }

        /// <summary>关键 Tick（操作/UI）：不看主线程预算，永远跑。</summary>
        private void TickAlways(string feature, Action action, string name)
        {
            if (!FeatureGate.On(feature)) return;
            Safe(action, name);
        }

        /// <summary>features.txt 开关：关掉的功能不画界面。</summary>
        private void GuiIf(string feature, Action action, string name)
        {
            if (!FeatureGate.On(feature)) return;
            Safe(action, name);
        }

        /// <summary>features.txt 开关：关掉的功能不做初始化。</summary>
        private void InitIf(string feature, Action action, string name)
        {
            if (!FeatureGate.On(feature)) return;
            Safe(action, name);
        }

        /// <summary>单个模块出错只影响它自己，不再中断整个 Update/OnGUI；同时记录耗时给性能守门。</summary>
        private void Safe(Action action, string name)
        {
            long ts = Stopwatch.GetTimestamp();
            try { action(); }
            catch (Exception ex)
            {
                if (!_warnedKeyClash)
                {
                    _warnedKeyClash = true;
                    Logger.LogWarning("[NavalSuite] " + name + " 抛异常（后续同类只记 Debug）: " + ex);
                }
                else
                {
                    Logger.LogDebug("[NavalSuite] " + name + " 抛异常: " + ex.Message);
                }
            }
            finally
            {
                PerfGuard.Record(name, ts);
            }
        }
    }
}
