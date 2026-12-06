using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 核心宿主：只保存跨模块共享的状态（日志、Harmony、配置目录、模块列表、帧时间统计），
    /// 不引用任何功能模块。真正的 BepInPlugin 入口在 <c>suilt.NavalSuite.dll</c>（Bootstrap\Plugin.cs）。
    ///
    /// 这样拆分的目的：
    ///   * 强相关功能各自一个 dll（航空 / 船坞 / 雷达 / 武器 / 战术 / 性能），
    ///   * 公共设施只放 Core，避免所有功能挤在一个大 dll 里，
    ///   * 任意模块可以单独替换/停用，主程序集也不依赖具体模块实现。
    /// </summary>
    internal static class Suite
    {
        /// <summary>插件 GUID。</summary>
        internal const string Guid = "suilt.navalsuite";
        /// <summary>插件版本号。</summary>
        internal const string Version = "1.0.34";

        /// <summary>插件实例。</summary>
        internal static BaseUnityPlugin Instance;
        /// <summary>共享日志源。</summary>
        internal static ManualLogSource Log;
        /// <summary>共享 Harmony 实例。</summary>
        internal static Harmony Harmony;

        /// <summary>配置表目录：BepInEx\config\NavalSuite\</summary>
        internal static string TableDir;

        /// <summary>详细日志开关。</summary>
        internal static ConfigEntry<bool> Verbose;

        /// <summary>已发现的模块列表。</summary>
        internal static readonly List<ISuiteModule> Modules = new List<ISuiteModule>();

        /// <summary>所有插件程序集的前缀（Core / 各模块 / 主程序集）。</summary>
        internal const string AssemblyPrefix = "suilt.NavalSuite";

        /// <summary>
        /// 主动加载同目录下所有 suilt.NavalSuite.*.dll。
        ///
        /// BepInEx 只会自动加载带 [BepInPlugin] 的那个 dll；其余模块 dll 本来是「用到哪个类型才加载哪个」，
        /// 但模块发现 / 补丁扫描是在 Awake 里一次跑完的 —— 如果某个模块只在 Update/OnGUI 里被引用，
        /// 它的 JIT 还没发生，程序集就还没进 AppDomain，于是它的补丁类和 ISuiteModule 都会被漏掉。
        /// 这里显式扫目录加载一遍，保证 8 个 dll 全部就位。
        /// </summary>
        internal static void EnsureAssembliesLoaded()
        {
            try
            {
                string dir = BepInEx.Paths.PluginPath;
                if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) return;

                var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        string n = asm.GetName().Name;
                        if (!string.IsNullOrEmpty(n)) loaded.Add(n);
                    }
                    catch (Exception) { }
                }

                var files = System.IO.Directory.GetFiles(dir, AssemblyPrefix + "*.dll", System.IO.SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(files[i]);
                    if (loaded.Contains(name)) continue;
                    try
                    {
                        Assembly.LoadFrom(files[i]);
                        if (Log != null && Verbose != null && Verbose.Value) Log.LogInfo("[NavalSuite] 已预加载模块 " + name + ".dll");
                    }
                    catch (Exception ex)
                    {
                        if (Log != null) Log.LogWarning("[NavalSuite] 预加载 " + name + ".dll 失败: " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                if (Log != null) Log.LogWarning("[NavalSuite] 扫描插件目录失败: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 模块发现 / 初始化 / 打补丁（全部用反射，Core 不硬引用模块类型）
        // ------------------------------------------------------------------

        /// <summary>扫描插件程序集发现 ISuiteModule 实现。</summary>
        internal static void DiscoverModules()
        {
            var found = new List<ISuiteModule>();
            foreach (var asm in PluginAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                catch (Exception ex)
                {
                    if (Log != null) Log.LogWarning("[NavalSuite] 枚举程序集失败 " + asm.GetName().Name + ": " + ex.Message);
                    continue;
                }
                foreach (var t in types)
                {
                    if (t == null || t.IsAbstract || t.IsInterface) continue;
                    if (!typeof(ISuiteModule).IsAssignableFrom(t)) continue;
                    try
                    {
                        found.Add((ISuiteModule)Activator.CreateInstance(t));
                    }
                    catch (Exception ex)
                    {
                        if (Log != null) Log.LogError("[NavalSuite] 模块实例化失败 " + t.FullName + ": " + ex.Message);
                    }
                }
            }
            found.Sort((a, b) => a.Order.CompareTo(b.Order));
            Modules.Clear();
            Modules.AddRange(found);
        }

        /// <summary>按功能开关初始化所有模块。</summary>
        internal static void InitializeModules()
        {
            for (int i = 0; i < Modules.Count; i++)
            {
                var m = Modules[i];
                try
                {
                    string feat = FeatureGate.FeatureOf(m.GetType());
                    if (feat != null && !FeatureGate.On(feat))
                    {
                        if (Log != null) Log.LogInfo("[功能开关] 跳过模块 " + m.Name + "（" + feat + ".enabled = 0）");
                        continue;
                    }
                    m.Initialize();
                    if (Verbose != null && Verbose.Value && Log != null) Log.LogInfo("[NavalSuite] 模块已初始化: " + m.Name);
                }
                catch (Exception ex)
                {
                    if (Log != null) Log.LogError("[NavalSuite] 模块初始化失败 " + m.Name + ": " + ex);
                }
            }
        }

        /// <summary>
        /// 逐类打补丁：某个目标方法消失（游戏更新/Mirror 织入变更）只让这一个类失败，
        /// 不再像 PatchAll 那样把整个插件拖垮。扫描所有 suilt.NavalSuite.* 程序集。
        /// </summary>
        internal static void PatchEverything()
        {
            int okClasses = 0;
            int candidates = 0;
            int skipped = 0;
            var failures = new List<string>();

            foreach (var asm in PluginAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                catch (Exception) { continue; }

                foreach (var t in types)
                {
                    // 注意：C# 的 static class 在 IL 里是 abstract+sealed，所以这里**不能**跳过 IsAbstract。
                    if (t == null || t.IsInterface || t.IsGenericTypeDefinition) continue;
                    if (!LooksLikePatchClass(t)) continue;
                    candidates++;

                    // 功能开关（features.txt）：模块/功能被关掉时整类不挂钩。
                    string feat = FeatureGate.FeatureOf(t);
                    if (feat != null && !FeatureGate.On(feat))
                    {
                        skipped++;
                        continue;
                    }
                    try
                    {
                        Harmony.CreateClassProcessor(t).Patch();
                        okClasses++;
                    }
                    catch (Exception ex)
                    {
                        failures.Add(t.FullName + " -> " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }

            int patchedMethods = 0;
            try { foreach (var m in Harmony.GetAllPatchedMethods()) patchedMethods++; }
            catch (Exception ex) { if (Log != null) Log.LogWarning("[NavalSuite] 统计补丁方法失败: " + ex.Message); }

            if (Log != null)
            {
                Log.LogInfo("[NavalSuite] 补丁类成功 " + okClasses + "/" + candidates + " 个，失败 " + failures.Count
                            + " 个，按功能开关跳过 " + skipped + " 个；已挂钩方法 " + patchedMethods + " 个");
                Log.LogInfo("[NavalSuite] " + FeatureGate.Summary());
                for (int i = 0; i < failures.Count; i++) Log.LogWarning("[NavalSuite] 补丁失败 " + failures[i]);
            }
        }

        /// <summary>所有已加载的插件程序集（含未带 BepInPlugin 的模块 dll）。</summary>
        internal static IEnumerable<Assembly> PluginAssemblies()
        {
            Assembly[] all;
            try { all = AppDomain.CurrentDomain.GetAssemblies(); }
            catch (Exception) { yield break; }

            for (int i = 0; i < all.Length; i++)
            {
                Assembly asm = all[i];
                if (asm == null) continue;
                string name;
                try { name = asm.GetName().Name; }
                catch (Exception) { continue; }
                if (name == null || !name.StartsWith(AssemblyPrefix, StringComparison.Ordinal)) continue;
                yield return asm;
            }
        }

        /// <summary>
        /// 判断一个类型是不是 Harmony 补丁类：
        /// ① 类上有 [HarmonyPatch]；或 ② 类里任一声明方法带 Prefix/Postfix/Transpiler/Finalizer。
        /// </summary>
        private static bool LooksLikePatchClass(Type t)
        {
            if (t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) return true;

            MethodInfo[] methods;
            try
            {
                methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                                       | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            }
            catch { return false; }

            for (int i = 0; i < methods.Length; i++)
            {
                var m = methods[i];
                if (m.GetCustomAttributes(typeof(HarmonyPrefix), true).Length > 0) return true;
                if (m.GetCustomAttributes(typeof(HarmonyPostfix), true).Length > 0) return true;
                if (m.GetCustomAttributes(typeof(HarmonyTranspiler), true).Length > 0) return true;
                if (m.GetCustomAttributes(typeof(HarmonyFinalizer), true).Length > 0) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 热重载 / 启动摘要 / 帧时间统计
        // ------------------------------------------------------------------

        /// <summary>重读配置表并通知各模块重载。</summary>
        internal static void ReloadAll()
        {
            try { Tables.ReloadAll(); }
            catch (Exception ex) { if (Log != null) Log.LogError("[NavalSuite] 重读配置表失败: " + ex); }

            for (int i = 0; i < Modules.Count; i++)
            {
                try { Modules[i].OnReload(); }
                catch (Exception ex) { if (Log != null) Log.LogError("[NavalSuite] 模块重载失败 " + Modules[i].Name + ": " + ex); }
            }

            // 各模块的 OnReload 已覆盖自己负责的系统（弹药量在 WeaponsModule.OnReload 里）

            if (Log != null) Log.LogInfo("[NavalSuite] 配置已重载（" + DateTime.Now.ToString("HH:mm:ss") + "）");
        }

        /// <summary>输出配置表与模块加载摘要。</summary>
        internal static void LogSummary()
        {
            string[] names = { "parts", "missiles", "weapons", "radars", "ai", "aircraft", "perks", "hidden", "world" };
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < names.Length; i++)
            {
                int count = 0;
                try { count = Tables.Get(names[i]).Count; }
                catch (Exception ex) { if (Log != null) Log.LogWarning("[NavalSuite] 表 " + names[i] + " 读取失败: " + ex.Message); }
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(names[i]).Append('=').Append(count);
            }
            if (Log != null) Log.LogInfo("[NavalSuite] 表条目: " + sb);

            var ms = new System.Text.StringBuilder();
            for (int i = 0; i < Modules.Count; i++)
            {
                if (ms.Length > 0) ms.Append(", ");
                ms.Append(Modules[i].Name).Append('(').Append(Modules[i].Order).Append(')');
            }
            if (Log != null) Log.LogInfo("[NavalSuite] 模块: " + ms);
        }

        /// <summary>平均帧时间。</summary>
        internal static float FrameAvgDt { get; private set; }
        /// <summary>采样期内最大帧时间。</summary>
        internal static float FrameMaxDt { get; private set; }
        /// <summary>最近一帧的帧时间。</summary>
        internal static float FrameLastDt { get; private set; }
        /// <summary>帧时间采样数。</summary>
        internal static int FrameSamples { get; private set; }

        private static float _dtSum;
        private static int _dtCount;

        /// <summary>帧时间采样，用来判断「卡」到底是帧率低还是主线程被单次重活堵住。</summary>
        internal static void SampleFrameTime()
        {
            float dt = Time.unscaledDeltaTime;
            FrameLastDt = dt;
            _dtSum += dt;
            _dtCount++;
            if (dt > FrameMaxDt) FrameMaxDt = dt;
            if (_dtCount >= 120)
            {
                FrameAvgDt = _dtSum / _dtCount;
                FrameSamples = _dtCount;
                _dtSum = 0f;
                _dtCount = 0;
                FrameMaxDt = 0f;
            }
        }

        /// <summary>清零帧时间统计。</summary>
        internal static void ResetFrameStats()
        {
            FrameAvgDt = 0f;
            FrameMaxDt = 0f;
            FrameSamples = 0;
        }
    }
}
