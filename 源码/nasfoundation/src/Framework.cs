using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: AssemblyInformationalVersion("NaSFoundation 1.2.0")]
namespace NaSFoundation
{
    // ------------------------------------------------------------------
    // 1. 元数据 / 解析
    // ------------------------------------------------------------------

    /// <summary>一个 mod 的 mod.info 内容与加载状态。</summary>
    public sealed class NaSModInfo
    {
        /// <summary>mod 唯一 ID。</summary>
        public string Id = "";
        /// <summary>显示名称。</summary>
        public string Name = "";
        /// <summary>版本号。</summary>
        public string Version = "0.0.0";
        /// <summary>作者。</summary>
        public string Author = "";
        /// <summary>简介。</summary>
        public string Description = "";
        /// <summary>mod 所在文件夹。</summary>
        public string Folder = "";
        /// <summary>mod.info 清单路径。</summary>
        public string ManifestPath = "";
        /// <summary>创意工坊 ID。</summary>
        public string WorkshopId = "";
        /// <summary>入口类型，插件 dll 填完整类型名。</summary>
        public string EntryType = "";
        /// <summary>是否启用。</summary>
        public bool Enabled = true;
        /// <summary>是否自动应用 Harmony 补丁。</summary>
        public bool AutoPatch = true;
        /// <summary>是否已装载成功。</summary>
        public bool IsLoaded;
        /// <summary>是否被跳过。</summary>
        public bool IsSkipped;

        /// <summary>必装依赖的 mod ID。</summary>
        public List<string> Dependencies = new List<string>();
        /// <summary>可选依赖的 mod ID。</summary>
        public List<string> OptionalDependencies = new List<string>();
        /// <summary>冲突的 mod ID。</summary>
        public List<string> Conflicts = new List<string>();
        /// <summary>排在这些 mod 之后加载。</summary>
        public List<string> LoadAfter = new List<string>();
        /// <summary>需要装载的程序集文件名。</summary>
        public List<string> Assemblies = new List<string>();

        /// <summary>已发现的插件类型。</summary>
        public readonly List<Type> PluginTypes = new List<Type>();
        /// <summary>已装载的程序集。</summary>
        public readonly List<Assembly> LoadedAssemblies = new List<Assembly>();
        /// <summary>已打补丁的目标描述。</summary>
        public readonly List<string> PatchTargets = new List<string>();
        /// <summary>装载错误。</summary>
        public readonly List<string> Errors = new List<string>();
        /// <summary>装载警告。</summary>
        public readonly List<string> Warnings = new List<string>();

        /// <summary>显示名，为空时用 ID。</summary>
        public string Label { get { return string.IsNullOrEmpty(Name) ? Id : Name; } }
        /// <summary>版本号，为空时显示问号。</summary>
        public string VersionText { get { return string.IsNullOrEmpty(Version) ? "?" : Version; } }
    }

    /// <summary>解析 mod.info 清单。</summary>
    internal static class ModManifest
    {
        /// <summary>清单文件名。</summary>
        internal static readonly string FileName = "mod.info";

        /// <summary>读取 mod.info，失败时返回错误原因。</summary>
        internal static bool TryParse(string path, NaSModInfo info, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "缺少 " + FileName; return false; }
                info.ManifestPath = path;
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    if (val.Length >= 2 && val[0] == '"' && val[val.Length - 1] == '"')
                        val = val.Substring(1, val.Length - 2);
                    switch (key)
                    {
                        case "id": info.Id = val; break;
                        case "name": info.Name = val; break;
                        case "version": info.Version = val; break;
                        case "author": info.Author = val; break;
                        case "description": info.Description = val; break;
                        case "workshopid": info.WorkshopId = val; break;
                        case "entry": info.EntryType = val; break;
                        case "enabled": info.Enabled = !(val == "0" || val.Equals("false", StringComparison.OrdinalIgnoreCase)); break;
                        case "autopatch": info.AutoPatch = !(val == "0" || val.Equals("false", StringComparison.OrdinalIgnoreCase)); break;
                        case "dependencies": info.Dependencies = SplitList(val); break;
                        case "optionaldependencies": info.OptionalDependencies = SplitList(val); break;
                        case "conflicts": info.Conflicts = SplitList(val); break;
                        case "loadafter": info.LoadAfter = SplitList(val); break;
                        case "assemblies": info.Assemblies = SplitList(val); break;
                    }
                }
                if (string.IsNullOrEmpty(info.Id)) info.Id = Path.GetFileName(Path.GetDirectoryName(path));
                if (string.IsNullOrEmpty(info.Name)) info.Name = info.Id;
                if (string.IsNullOrEmpty(info.Version)) info.Version = "0.0.0";
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static List<string> SplitList(string val)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(val)) return list;
            string[] parts = val.Split(new char[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length > 0) list.Add(p);
            }
            return list;
        }

        /// <summary>改写清单里的 enabled 值。</summary>
        internal static void WriteEnabled(string manifestPath, bool enabled)
        {
            string[] lines = File.ReadAllLines(manifestPath);
            bool wrote = false;
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0) continue;
                if (lines[i].Substring(0, eq).Trim().Equals("enabled", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "enabled = " + (enabled ? "1" : "0");
                    wrote = true;
                    break;
                }
            }
            if (!wrote)
            {
                var list = new List<string>(lines);
                list.Add("enabled = " + (enabled ? "1" : "0"));
                lines = list.ToArray();
            }
            File.WriteAllLines(manifestPath, lines);
        }
    }

    // ------------------------------------------------------------------
    // 2. 兼容接口：mod 之间只通过这里的服务表通信，互不引用
    // ------------------------------------------------------------------

    /// <summary>
    /// 服务表：某个 mod 把自己能力注册成接口实现，其它 mod 只按“字符串 + 接口”取用。
    /// 提供者不存在时返回 null，调用方自行降级 —— 这就是“有兼容内容但不是必要前置”。
    /// </summary>
    public static class NaSServices
    {
        private static readonly Dictionary<string, object> Map =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> Owners =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>注册服务实现，重复注册时后加载者生效。</summary>
        public static void Register(string service, object impl, string modId)
        {
            if (string.IsNullOrEmpty(service)) throw new ArgumentException("service");
            object old;
            if (Map.TryGetValue(service, out old) && old != null && !ReferenceEquals(old, impl))
            {
                string owner;
                Owners.TryGetValue(service, out owner);
                NaSApi.LogWarning("[NaSFoundation] 服务 " + service + " 被 " + (modId ?? "?") +
                                  " 覆盖（原提供者 " + (owner ?? "?") + "），按后加载者生效。");
            }
            Map[service] = impl;
            Owners[service] = modId ?? "?";
        }

        /// <summary>按名称取服务，未注册返回 null。</summary>
        public static object Get(string service)
        {
            object v;
            return (!string.IsNullOrEmpty(service) && Map.TryGetValue(service, out v)) ? v : null;
        }

        /// <summary>按类型取服务。</summary>
        public static T Get<T>(string service) where T : class
        {
            return Get(service) as T;
        }

        /// <summary>判断服务是否已注册。</summary>
        public static bool Has(string service)
        {
            return Get(service) != null;
        }

        /// <summary>已注册的服务名。</summary>
        public static IReadOnlyList<string> Names
        {
            get { return Map.Keys.ToList(); }
        }

        /// <summary>清空服务表。</summary>
        internal static void Clear()
        {
            Map.Clear();
            Owners.Clear();
        }
    }

    // ------------------------------------------------------------------
    // 3. 事件总线 & mod 上下文
    // ------------------------------------------------------------------

    /// <summary>事件总线。</summary>
    public static class NaSEvents
    {
        private static readonly Dictionary<string, List<Action<object>>> Handlers =
            new Dictionary<string, List<Action<object>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>订阅事件，回调异常会被记录。</summary>
        public static void Subscribe(string evt, Action<object> handler, string modId)
        {
            if (string.IsNullOrEmpty(evt) || handler == null) return;
            List<Action<object>> list;
            if (!Handlers.TryGetValue(evt, out list))
            {
                list = new List<Action<object>>();
                Handlers[evt] = list;
            }
            list.Add(handler);
        }

        /// <summary>发布事件，逐个调用订阅者。</summary>
        public static void Publish(string evt, object arg)
        {
            List<Action<object>> list;
            if (!Handlers.TryGetValue(evt, out list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                try { list[i](arg); }
                catch (Exception ex) { NaSApi.LogWarning("[NaSFoundation] 事件 " + evt + " 处理失败: " + ex.Message); }
            }
        }

        /// <summary>清空事件表。</summary>
        internal static void Clear()
        {
            Handlers.Clear();
        }
    }

    /// <summary>非 BepInEx 插件式 mod 的基类（可选）。实现了它的类型会在装载时被实例化。</summary>
    public abstract class NaSMod
    {
        /// <summary>所属 mod 的清单信息。</summary>
        public NaSModInfo Info { get; internal set; }
        /// <summary>运行上下文。</summary>
        public NaSModContext Context { get; internal set; }
        /// <summary>装载完成时调用。</summary>
        public virtual void OnLoad() { }
        /// <summary>每帧调用。</summary>
        public virtual void OnUpdate() { }
        /// <summary>每帧绘制 GUI。</summary>
        public virtual void OnGui() { }
        /// <summary>每帧 LateUpdate 调用。</summary>
        public virtual void OnLateUpdate() { }
        /// <summary>卸载时调用。</summary>
        public virtual void OnUnload() { }
    }

    /// <summary>传给 mod 的上下文：日志、Harmony、每帧回调、服务注册。</summary>
    public sealed class NaSModContext
    {
        private readonly List<Action> _update = new List<Action>();
        private readonly List<Action> _gui = new List<Action>();
        private readonly List<Action> _late = new List<Action>();
        private readonly List<string> _names = new List<string>();

        /// <summary>所属 mod 的清单信息。</summary>
        public NaSModInfo Info { get; internal set; }
        /// <summary>该 mod 的日志源。</summary>
        public ManualLogSource Log { get; internal set; }
        /// <summary>该 mod 的 Harmony 实例。</summary>
        public Harmony Harmony { get; internal set; }
        /// <summary>该 mod 所在目录。</summary>
        public string ModDir { get; internal set; }
        /// <summary>该 mod 的配置文件。</summary>
        public ConfigFile Config { get; internal set; }

        /// <summary>输出信息日志。</summary>
        public void LogInfo(string message) { if (Log != null) Log.LogInfo(message); }
        /// <summary>输出警告日志。</summary>
        public void LogWarning(string message) { if (Log != null) Log.LogWarning(message); }
        /// <summary>输出错误日志。</summary>
        public void LogError(string message) { if (Log != null) Log.LogError(message); }

        /// <summary>注册每帧回调。</summary>
        public void EveryFrame(Action action, string name) { if (action != null) { _update.Add(action); _names.Add(name ?? "update"); } }
        /// <summary>注册每帧 GUI 回调。</summary>
        public void EveryGui(Action action, string name) { if (action != null) { _gui.Add(action); _names.Add(name ?? "gui"); } }
        /// <summary>注册每帧 LateUpdate 回调。</summary>
        public void EveryLateFrame(Action action, string name) { if (action != null) { _late.Add(action); _names.Add(name ?? "late"); } }

        /// <summary>以本 mod 名义注册服务。</summary>
        public void RegisterService(string service, object impl) { NaSServices.Register(service, impl, Info != null ? Info.Id : "?"); }
        /// <summary>取服务并按类型转换。</summary>
        public T GetService<T>(string service) where T : class { return NaSServices.Get<T>(service); }
        /// <summary>判断服务是否可用。</summary>
        public bool HasService(string service) { return NaSServices.Has(service); }
        /// <summary>订阅事件。</summary>
        public void Subscribe(string evt, Action<object> handler) { NaSEvents.Subscribe(evt, handler, Info != null ? Info.Id : "?"); }

        /// <summary>依次执行每帧回调并隔离异常。</summary>
        internal void FireUpdate() { for (int i = 0; i < _update.Count; i++) { try { _update[i](); } catch (Exception ex) { NaSApi.LogException(_names[i], ex); } } }
        /// <summary>依次执行 GUI 回调并隔离异常。</summary>
        internal void FireGui() { for (int i = 0; i < _gui.Count; i++) { try { _gui[i](); } catch (Exception ex) { NaSApi.LogException(_names[i], ex); } } }
        /// <summary>依次执行 LateUpdate 回调并隔离异常。</summary>
        internal void FireLate() { for (int i = 0; i < _late.Count; i++) { try { _late[i](); } catch (Exception ex) { NaSApi.LogException(_names[i], ex); } } }
    }

    // ------------------------------------------------------------------
    // 4. 公共 API（mod 开发者只用这里）
    // ------------------------------------------------------------------

    /// <summary>框架对 mod 暴露的公共 API。</summary>
    public static class NaSApi
    {
        /// <summary>框架日志源。</summary>
        internal static ManualLogSource Logger;
        /// <summary>框架根配置。</summary>
        internal static ConfigFile RootConfig;
        /// <summary>全部 mod 清单。</summary>
        internal static readonly List<NaSModInfo> ModList = new List<NaSModInfo>();
        /// <summary>脚本式 mod 实例。</summary>
        internal static readonly List<NaSMod> ScriptMods = new List<NaSMod>();
        /// <summary>脚本式 mod 上下文。</summary>
        internal static readonly List<NaSModContext> ScriptContexts = new List<NaSModContext>();
        private static readonly Dictionary<string, int> ExceptionCounts = new Dictionary<string, int>();

        /// <summary>框架版本。</summary>
        public static string FrameworkVersion { get { return "1.1.0"; } }
        /// <summary>游戏根目录。</summary>
        public static string GameRoot { get; internal set; }
        /// <summary>mod 目录。</summary>
        public static string ModsDir { get; internal set; }
        /// <summary>配置目录。</summary>
        public static string ConfigDir { get; internal set; }
        /// <summary>开发库目录（BepInEx/NaSDev）：引用库、模板工程与引用清单由 NaSLauncher 生成。</summary>
        public static string DevDir { get { return Path.Combine(GameRoot ?? Paths.GameRootPath, "BepInEx", "NaSDev"); } }
        /// <summary>启动器安装的引用库目录（BepInEx/NaSDev/refs）。</summary>
        public static string DevRefsDir { get { return Path.Combine(DevDir, "refs"); } }
        /// <summary>框架版本别名。</summary>
        public static string Version { get { return FrameworkVersion; } }

        /// <summary>只读的 mod 列表。</summary>
        public static IReadOnlyList<NaSModInfo> Mods { get { return ModList; } }

        /// <summary>输出信息日志。</summary>
        public static void LogInfo(string message) { if (Logger != null) Logger.LogInfo(message); }
        /// <summary>输出警告日志。</summary>
        public static void LogWarning(string message) { if (Logger != null) Logger.LogWarning(message); }
        /// <summary>输出错误日志。</summary>
        public static void LogError(string message) { if (Logger != null) Logger.LogError(message); }
        /// <summary>输出调试日志。</summary>
        public static void LogDebug(string message) { if (Logger != null) Logger.LogDebug(message); }

        /// <summary>记录异常，同一位置只详细输出前两次。</summary>
        public static void LogException(string where, Exception ex)
        {
            int n;
            ExceptionCounts.TryGetValue(where, out n);
            ExceptionCounts[where] = n + 1;
            if (n < 2 && Logger != null) Logger.LogWarning("[NaSFoundation] " + where + " 异常: " + ex);
            else if (Logger != null) Logger.LogDebug("[NaSFoundation] " + where + " 异常: " + ex.Message);
        }

        /// <summary>把配置项绑定到指定 mod 的配置文件。</summary>
        public static ConfigEntry<T> Bind<T>(string modId, string section, string key, T defaultValue, string description)
        {
            ConfigFile cfg = GetConfig(modId);
            if (cfg == null) throw new InvalidOperationException("NaSFoundation 尚未初始化");
            if (string.IsNullOrEmpty(description)) description = key;
            return cfg.Bind(section ?? "general", key, defaultValue, description);
        }

        /// <summary>取 mod 配置，首次访问时创建。</summary>
        public static ConfigFile GetConfig(string modId)
        {
            if (RootConfig == null) return null;
            if (string.IsNullOrEmpty(modId) || modId == "NaSFoundation") return RootConfig;
            ConfigFile cfg;
            if (!ModConfigs.TryGetValue(modId, out cfg))
            {
                string dir = Path.Combine(ConfigDir ?? Paths.ConfigPath, "NaSFoundation");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                cfg = new ConfigFile(Path.Combine(dir, modId + ".cfg"), true);
                ModConfigs[modId] = cfg;
            }
            return cfg;
        }

        private static readonly Dictionary<string, ConfigFile> ModConfigs = new Dictionary<string, ConfigFile>(StringComparer.OrdinalIgnoreCase);

        /// <summary>创建以 mod ID 命名的 Harmony 实例。</summary>
        public static Harmony Harmony(string modId) { return new Harmony("nas." + (modId ?? "mod")); }

        /// <summary>判断 mod 是否已装载。</summary>
        public static bool IsEnabled(string modId)
        {
            for (int i = 0; i < ModList.Count; i++)
                if (string.Equals(ModList[i].Id, modId, StringComparison.OrdinalIgnoreCase)) return ModList[i].IsLoaded;
            return false;
        }

        /// <summary>按 ID 取 mod 信息。</summary>
        public static NaSModInfo GetMod(string modId)
        {
            for (int i = 0; i < ModList.Count; i++)
                if (string.Equals(ModList[i].Id, modId, StringComparison.OrdinalIgnoreCase)) return ModList[i];
            return null;
        }

        // ---------- 反射小工具（“开放尽可能多的 API”） ----------
        /// <summary>在所有已加载程序集里按全名查找类型。</summary>
        public static Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                try { Type t = asms[i].GetType(fullName, false); if (t != null) return t; }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>在类型里按名称和参数个数查找方法。</summary>
        public static MethodInfo FindMethod(Type type, string name, int argCount)
        {
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
                if (methods[i].Name == name && (argCount < 0 || methods[i].GetParameters().Length == argCount)) return methods[i];
            return null;
        }

        /// <summary>反射调用静态方法。</summary>
        public static object CallStatic(Type type, string name, params object[] args)
        {
            MethodInfo m = FindMethod(type, name, args == null ? -1 : args.Length);
            if (m == null) return null;
            return m.Invoke(null, args);
        }

        /// <summary>反射写入字段。</summary>
        public static void SetField(object target, string name, object value, BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        {
            if (target == null) return;
            FieldInfo f = target.GetType().GetField(name, flags);
            if (f != null) f.SetValue(target, value);
        }

        /// <summary>反射读取字段。</summary>
        public static object GetField(object target, string name, BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        {
            if (target == null) return null;
            FieldInfo f = target.GetType().GetField(name, flags);
            return f == null ? null : f.GetValue(target);
        }

        // ---------- 游戏 mod 目录检查（文件夹名 vs .namod 名） ----------
        /// <summary>游戏 mod 目录的检查结果。</summary>
        public sealed class GameModCheck
        {
            /// <summary>mod 目录路径。</summary>
            public string FolderPath = "";
            /// <summary>mod 目录名。</summary>
            public string FolderName = "";
            /// <summary>.namod 文件路径。</summary>
            public string NamodPath = "";
            /// <summary>.namod 文件名。</summary>
            public string NamodName = "";
            /// <summary>检查是否通过。</summary>
            public bool Ok = true;
            /// <summary>检查说明。</summary>
            public string Message = "";
        }

        /// <summary>检查游戏 Mods 目录里文件夹名与 .namod 是否一致。</summary>
        public static List<GameModCheck> ValidateGameModFolders()
        {
            var list = new List<GameModCheck>();
            string root = Path.Combine(GameRoot ?? "", "NavalArt_Data", "Mods");
            if (!Directory.Exists(root)) return list;
            foreach (string dir in Directory.GetDirectories(root))
            {
                var check = new GameModCheck { FolderPath = dir, FolderName = Path.GetFileName(dir) };
                string[] namods = Directory.GetFiles(dir, "*.namod", SearchOption.TopDirectoryOnly);
                if (namods.Length == 0)
                {
                    check.Ok = false;
                    check.Message = "目录里没有 .namod 文件";
                }
                else if (namods.Length > 1)
                {
                    check.Ok = false;
                    check.NamodPath = namods[0];
                    check.NamodName = Path.GetFileNameWithoutExtension(namods[0]);
                    check.Message = "目录里有多个 .namod（游戏只认一个）";
                }
                else
                {
                    check.NamodPath = namods[0];
                    check.NamodName = Path.GetFileNameWithoutExtension(namods[0]);
                    if (!string.Equals(check.NamodName, check.FolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        check.Ok = false;
                        check.Message = "文件夹名「" + check.FolderName + "」与 mod 名「" + check.NamodName +
                                        "」不一致，游戏会找不到这个 mod";
                    }
                }
                list.Add(check);
            }
            return list;
        }

        /// <summary>清空全部框架状态。</summary>
        internal static void Reset()
        {
            ModList.Clear();
            ScriptMods.Clear();
            ScriptContexts.Clear();
            NaSServices.Clear();
            NaSEvents.Clear();
            ExceptionCounts.Clear();
            ModConfigs.Clear();
        }
    }

    // ------------------------------------------------------------------
    // 5. 装载器
    // ------------------------------------------------------------------

    /// <summary>扫描并装载 mod 的加载器。</summary>
    internal sealed class ModLoader
    {
        private const string LogTag = "[NaSFoundation] ";
        private readonly Dictionary<string, Assembly> _byName = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private readonly List<NaSModInfo> _all = new List<NaSModInfo>();
        private readonly Dictionary<string, NaSModInfo> _byId = new Dictionary<string, NaSModInfo>(StringComparer.OrdinalIgnoreCase);

        /// <summary>扫描到的全部 mod。</summary>
        internal IReadOnlyList<NaSModInfo> All { get { return _all; } }

        /// <summary>扫描 mod 目录并解析清单。</summary>
        internal void Scan()
        {
            _all.Clear();
            _byId.Clear();
            NaSApi.ModsDir = Path.Combine(NaSApi.GameRoot ?? Paths.GameRootPath, "BepInEx", "NaSMods");
            if (!Directory.Exists(NaSApi.ModsDir))
            {
                try { Directory.CreateDirectory(NaSApi.ModsDir); } catch (Exception) { }
                NaSApi.LogInfo(LogTag + "已创建 mod 目录 " + NaSApi.ModsDir);
            }

            string[] dirs = Directory.GetDirectories(NaSApi.ModsDir);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string manifest = Path.Combine(dir, ModManifest.FileName);
                if (!File.Exists(manifest))
                {
                    string legacy = Path.Combine(dir, "mod.json");
                    if (File.Exists(legacy))
                        NaSApi.LogWarning(LogTag + "跳过 " + Path.GetFileName(dir) + "：只支持 mod.info（不支持 mod.json）");
                    continue;
                }
                var info = new NaSModInfo { Folder = dir };
                string err;
                if (!ModManifest.TryParse(manifest, info, out err))
                {
                    NaSApi.LogError(LogTag + "读取失败 " + manifest + "：" + err);
                    continue;
                }
                info.PatchTargets.Clear();
                if (File.Exists(Path.Combine(dir, "disabled"))) info.Enabled = false;
                if (!string.IsNullOrEmpty(info.Id) && _byId.ContainsKey(info.Id))
                {
                    NaSApi.LogError(LogTag + "mod id 重复：" + info.Id + "（" + dir + "）");
                    continue;
                }
                _all.Add(info);
                _byId[info.Id] = info;
            }
            NaSApi.LogInfo(LogTag + "扫描到 " + _all.Count + " 个 mod（目录 " + NaSApi.ModsDir + "）");
        }

        /// <summary>按顺序装载 mod 并触发回调。</summary>
        internal void LoadAll()
        {
            BuildOrder();
            HookResolver();
            foreach (NaSModInfo info in _all)
            {
                if (!info.Enabled) { info.IsSkipped = true; NaSApi.LogInfo(LogTag + "已禁用：" + info.Label + "（" + info.Id + "）"); continue; }
                if (HasBlockingProblem(info)) continue;
                LoadOne(info);
            }
            // 两阶段：插件 Awake 已跑完，再调用脚本式 mod 的 OnLoad 与 all.loaded
            for (int i = 0; i < NaSApi.ScriptMods.Count; i++)
            {
                try { NaSApi.ScriptMods[i].OnLoad(); }
                catch (Exception ex) { NaSApi.LogException("NaSMod.OnLoad " + (NaSApi.ScriptMods[i].Info != null ? NaSApi.ScriptMods[i].Info.Id : "?"), ex); }
            }
            NaSEvents.Publish("all.loaded", null);
            ReportSummary();
        }

        private bool HasBlockingProblem(NaSModInfo info)
        {
            bool bad = false;
            foreach (string dep in info.Dependencies)
            {
                NaSModInfo other;
                if (!_byId.TryGetValue(dep, out other))
                {
                    info.Errors.Add("缺少必需前置 " + dep);
                    NaSApi.LogError(LogTag + "跳过 " + info.Id + "：缺少必需前置 " + dep);
                    bad = true;
                }
                else if (!other.Enabled || other.IsSkipped || !other.IsLoaded)
                {
                    info.Errors.Add("必需前置未加载 " + dep);
                    NaSApi.LogError(LogTag + "跳过 " + info.Id + "：前置 " + dep + " 未加载");
                    bad = true;
                }
            }
            foreach (string dep in info.OptionalDependencies)
            {
                NaSModInfo other;
                if (!_byId.TryGetValue(dep, out other))
                    NaSApi.LogInfo(LogTag + info.Id + " 的可选前置 " + dep + " 不存在（相关兼容功能自动关闭）");
            }
            foreach (string conflict in info.Conflicts)
            {
                NaSModInfo other;
                if (_byId.TryGetValue(conflict, out other) && other.Enabled)
                {
                    info.Errors.Add("声明与 " + conflict + " 冲突");
                    NaSApi.LogWarning(LogTag + info.Id + " 声明与已启用的 " + conflict + " 冲突，按声明跳过它");
                    bad = true;
                }
            }
            if (bad) info.IsSkipped = true;
            return bad;
        }

        private void BuildOrder()
        {
            // 拓扑排序：依赖 + loadAfter；无法满足的保持原顺序并记录
            var ordered = new List<NaSModInfo>();
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _all.Count; i++) Visit(_all[i], ordered, state, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            _all.Clear();
            _all.AddRange(ordered);
        }

        private void Visit(NaSModInfo info, List<NaSModInfo> ordered, Dictionary<string, int> state, HashSet<string> stack)
        {
            if (info == null) return;
            int s;
            if (state.TryGetValue(info.Id, out s))
            {
                if (s == 1)
                {
                    NaSApi.LogWarning(LogTag + "前置关系存在环：" + info.Id + "，跳过该环的排序约束");
                    return;
                }
                if (s == 2) return;
            }
            state[info.Id] = 1;
            foreach (string dep in info.Dependencies.Concat(info.LoadAfter).Concat(info.OptionalDependencies))
            {
                NaSModInfo other;
                if (_byId.TryGetValue(dep, out other) && other != info) Visit(other, ordered, state, stack);
            }
            state[info.Id] = 2;
            if (!ordered.Contains(info)) ordered.Add(info);
        }

        private void LoadOne(NaSModInfo info)
        {
            NaSApi.LogInfo(LogTag + "加载 " + info.Label + " " + info.VersionText + "（" + info.Id + "）");
            var ctx = new NaSModContext
            {
                Info = info,
                ModDir = info.Folder,
                Log = BepInEx.Logging.Logger.CreateLogSource("NaS-" + info.Id),
                Harmony = NaSApi.Harmony(info.Id),
                Config = NaSApi.GetConfig(info.Id)
            };
            string[] dlls;
            if (info.Assemblies.Count > 0)
                dlls = info.Assemblies.Select(a => Path.Combine(info.Folder, a)).Where(File.Exists).ToArray();
            else
                dlls = Directory.GetFiles(info.Folder, "*.dll", SearchOption.TopDirectoryOnly);

            if (dlls.Length == 0)
            {
                info.Errors.Add("没有找到 dll");
                NaSApi.LogError(LogTag + "跳过 " + info.Id + "：目录里没有 dll");
                info.IsSkipped = true;
                return;
            }

            foreach (string dll in dlls)
            {
                try
                {
                    Assembly asm = Assembly.Load(File.ReadAllBytes(dll));
                    info.LoadedAssemblies.Add(asm);
                    if (!_byName.ContainsKey(asm.GetName().Name)) _byName[asm.GetName().Name] = asm;
                }
                catch (Exception ex)
                {
                    info.Errors.Add("加载 " + Path.GetFileName(dll) + " 失败: " + ex.Message);
                    NaSApi.LogError(LogTag + "加载 " + Path.GetFileName(dll) + " 失败: " + ex);
                }
            }
            if (info.LoadedAssemblies.Count == 0) { info.IsSkipped = true; return; }

            // 1) 脚本式 mod（NaSMod 子类）
            foreach (Assembly asm in info.LoadedAssemblies)
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                catch (Exception ex) { info.Errors.Add("枚举类型失败: " + ex.Message); continue; }
                foreach (Type t in types)
                {
                    try
                    {
                        if (t.IsAbstract || !typeof(NaSMod).IsAssignableFrom(t)) continue;
                        var mod = (NaSMod)Activator.CreateInstance(t);
                        mod.Info = info;
                        mod.Context = ctx;
                        NaSApi.ScriptMods.Add(mod);
                        NaSApi.ScriptContexts.Add(ctx);
                    }
                    catch (Exception ex) { info.Errors.Add("实例化脚本 mod " + t.Name + " 失败: " + ex.Message); }
                }
            }

            // 2) BepInEx 插件式 mod（有 BepInPlugin 的 BaseUnityPlugin）
            foreach (Assembly asm in info.LoadedAssemblies)
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                catch (Exception) { continue; }
                foreach (Type t in types)
                {
                    try
                    {
                        if (t.IsAbstract || !typeof(BaseUnityPlugin).IsAssignableFrom(t)) continue;
                        BepInPlugin attr = t.GetCustomAttributes(typeof(BepInPlugin), false).FirstOrDefault() as BepInPlugin;
                        if (attr == null) continue;
                        if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(attr.GUID))
                        {
                            NaSApi.LogWarning(LogTag + info.Id + " 的插件 " + attr.GUID +
                                              " 已由 BepInEx 正常加载（plugins 目录），这里跳过以免重复。");
                            info.Warnings.Add("重复插件 " + attr.GUID);
                            continue;
                        }
                        GameObject go = FrameworkHost.GetOrCreateHost();
                        Component c = go.AddComponent(t);
                        if (c == null)
                        {
                            info.Errors.Add("AddComponent 失败: " + t.FullName);
                            NaSApi.LogError(LogTag + "AddComponent 失败: " + t.FullName);
                        }
                        else
                        {
                            info.PluginTypes.Add(t);
                        }
                    }
                    catch (Exception ex)
                    {
                        info.Errors.Add("初始化插件 " + t.Name + " 失败: " + ex.Message);
                        NaSApi.LogError(LogTag + "初始化插件 " + t.Name + " 失败: " + ex);
                    }
                }
            }

            // 3) 自动打补丁（库式 mod 默认开；插件式 mod 默认关，由插件自己 PatchAll）
            bool anyPlugin = info.PluginTypes.Count > 0;
            bool autoPatch = info.AutoPatch && (!anyPlugin || info.AutoPatch);
            if (autoPatch)
            {
                foreach (Assembly asm in info.LoadedAssemblies)
                    PatchAssembly(ctx, asm, info);
            }

            info.IsLoaded = true;
        }

        /// <summary>给程序集里的 HarmonyPatch 类打补丁。</summary>
        internal void PatchAssembly(NaSModContext ctx, Assembly asm, NaSModInfo info)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            catch (Exception) { return; }
            int classes = 0, methods = 0;
            foreach (Type t in types)
            {
                try
                {
                    object[] attrs = t.GetCustomAttributes(typeof(HarmonyPatch), false);
                    if (attrs.Length == 0) continue;
                    string target = DescribeTarget(attrs[0] as HarmonyPatch);
                    if (!string.IsNullOrEmpty(target))
                    {
                        info.PatchTargets.Add(target);
                        int n;
                        string key = target;
                        if (!PatchIndex.TryGetValue(key, out n)) n = 0;
                        PatchIndex[key] = n + 1;
                    }
                    ctx.Harmony.CreateClassProcessor(t).Patch();
                    classes++;
                    methods += CountPatchedMethods(t);
                }
                catch (Exception ex)
                {
                    info.Errors.Add("补丁 " + t.Name + " 失败: " + ex.Message);
                    NaSApi.LogWarning(LogTag + "补丁 " + t.Name + " 失败（" + info.Id + "）: " + ex.Message);
                }
            }
            if (classes > 0)
                NaSApi.LogInfo(LogTag + info.Id + " 打补丁：类 " + classes + " 个 / 方法 " + methods + " 个");
        }

        private static int CountPatchedMethods(Type type)
        {
            int n = 0;
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            foreach (MethodInfo m in methods)
                if (m.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0) n++;
            return n;
        }

        private static string DescribeTarget(HarmonyPatch patch)
        {
            if (patch == null) return "";
            try
            {
                HarmonyMethod m = patch.info;
                if (m == null) return "";
                string type = m.declaringType != null ? m.declaringType.FullName : "(未知类型)";
                string name = !string.IsNullOrEmpty(m.methodName) ? m.methodName : m.methodType.ToString();
                return type + "." + name;
            }
            catch (Exception) { return ""; }
        }

        /// <summary>补丁目标计数。</summary>
        internal static readonly Dictionary<string, int> PatchIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private void HookResolver()
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        private Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string simple = new AssemblyName(args.Name).Name;
            Assembly asm;
            if (_byName.TryGetValue(simple, out asm)) return asm;
            // 到所有已加载 mod 的目录里按文件名找
            foreach (NaSModInfo info in _all)
            {
                if (!info.IsLoaded) continue;
                try
                {
                    string candidate = Path.Combine(info.Folder, simple + ".dll");
                    if (!File.Exists(candidate)) continue;
                    asm = Assembly.Load(File.ReadAllBytes(candidate));
                    _byName[simple] = asm;
                    return asm;
                }
                catch (Exception) { }
            }
            return null;
        }

        private void ReportSummary()
        {
            int loaded = 0, skipped = 0;
            foreach (NaSModInfo m in _all) { if (m.IsLoaded) loaded++; if (m.IsSkipped) skipped++; }
            NaSApi.LogInfo(LogTag + "加载完成：成功 " + loaded + " / 跳过 " + skipped + " / 共 " + _all.Count +
                           "；已注册服务 " + string.Join(", ", NaSServices.Names.ToArray()));
            var conflicts = PatchIndex.Where(kv => kv.Value > 1).ToList();
            if (conflicts.Count > 0)
            {
                foreach (var kv in conflicts)
                    NaSApi.LogWarning(LogTag + "补丁冲突：方法 " + kv.Key + " 被 " + kv.Value +
                                      " 个 mod 同时修改（按加载顺序生效；出问题请只保留一个）");
            }
            else NaSApi.LogInfo(LogTag + "补丁冲突检查：没有多个 mod 修改同一个方法");
        }
    }

    // ------------------------------------------------------------------
    // 6. BepInEx 入口
    // ------------------------------------------------------------------

    /// <summary>BepInEx 入口插件。</summary>
    [BepInPlugin(Guid, "NaSFoundation", Version)]
    public sealed class NaSFoundationPlugin : BaseUnityPlugin
    {
        /// <summary>插件 GUID。</summary>
        public const string Guid = "nas.foundation";
        /// <summary>插件版本。</summary>
        public const string Version = "1.2.0";

        private ModLoader _loader;
        private bool _warned;

        private void Awake()
        {
            NaSApi.Logger = Logger;
            NaSApi.GameRoot = Paths.GameRootPath;
            NaSApi.ConfigDir = Paths.ConfigPath;
            NaSApi.RootConfig = Config;
            NaSApi.Reset();

            Logger.LogInfo("[NaSFoundation] NaSFoundation " + Version +
                           " 已启动：mod 目录 BepInEx\\NaSMods，每个 mod 独立装载、独立补丁、可单独禁用。");

            try
            {
                _loader = new ModLoader();
                _loader.Scan();
                _loader.LoadAll();
            }
            catch (Exception ex)
            {
                Logger.LogError("[NaSFoundation] 装载 mod 失败: " + ex);
            }
        }

        private void Update()
        {
            for (int i = 0; i < NaSApi.ScriptContexts.Count; i++) NaSApi.ScriptContexts[i].FireUpdate();
        }

        private void OnGUI()
        {
            for (int i = 0; i < NaSApi.ScriptContexts.Count; i++) NaSApi.ScriptContexts[i].FireGui();
        }

        private void LateUpdate()
        {
            for (int i = 0; i < NaSApi.ScriptContexts.Count; i++) NaSApi.ScriptContexts[i].FireLate();
        }

        private void OnDestroy()
        {
            for (int i = 0; i < NaSApi.ScriptMods.Count; i++)
            {
                try { NaSApi.ScriptMods[i].OnUnload(); }
                catch (Exception ex) { if (!_warned) { _warned = true; Logger.LogWarning("[NaSFoundation] OnUnload 失败: " + ex.Message); } }
            }
            for (int i = 0; i < NaSApi.ScriptContexts.Count; i++)
            {
                try { NaSApi.ScriptContexts[i].Harmony.UnpatchSelf(); } catch (Exception) { }
            }
        }
    }

    /// <summary>框架自己的宿主 GameObject，插件式 mod 都 AddComponent 到它上面。</summary>
    internal static class FrameworkHost
    {
        private static GameObject _go;

        /// <summary>取或创建跨场景常驻的宿主对象。</summary>
        internal static GameObject GetOrCreateHost()
        {
            if (_go != null) return _go;
            _go = new GameObject("NaSFoundation.Host");
            UnityEngine.Object.DontDestroyOnLoad(_go);
            return _go;
        }
    }
}
