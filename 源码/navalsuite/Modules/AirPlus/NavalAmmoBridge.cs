using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// ACS 原生弹药系统（类型全名 "NavalAirAmmo"）的反射桥。
    ///
    /// 为什么用反射：NavalAirAmmo 在 ACS（Assembly-CSharp）里，插件编译时可能还没有这个类型，
    /// 直接 using 会编译不过。所以这里一次性反射解析成员并缓存，类型不存在时退回插件自己的
    /// 旧弹药系统（AmmoCatalog），只打一条 Info，绝不抛异常、不影响其它功能。
    ///
    /// 数据流：
    ///   BepInEx\config\NavalSuite\ammo.txt      → NavalAirAmmo.LoadCatalog(text)
    ///   BepInEx\config\NavalSuite\loadouts.txt  → NavalAirAmmo.LoadLoadouts(text)
    ///   两份都成功 → NavalAirAmmo.Enabled = true
    ///   没有 loadouts.txt 时，用 NavalAirAmmo.ExportVanillaLoadouts() 生成一份模板。
    /// </summary>
    internal static class NavalAmmoBridge
    {
        private const string TYPE_NAME = "NavalAirAmmo";
        private const string AMMO_FILE = "ammo.txt";
        private const string LOADOUTS_FILE = "loadouts.txt";

        private static bool _resolveTried;
        private static bool _missingLogged;
        private static Type _type;

        private static FieldInfo _enabledField;
        private static PropertyInfo _enabledProperty;
        private static MethodInfo _loadCatalog;
        private static MethodInfo _loadLoadouts;
        private static FieldInfo _revisionField;
        private static PropertyInfo _revisionProperty;
        private static MethodInfo _exportVanilla;

        /// <summary>解析反射成员并做首次加载。类型缺失时只打一条 Info。</summary>
        internal static void Initialize()
        {
            try
            {
                Resolve();
                // 启动时就加载一次（Suite.OnReload 只在按 F5 时触发，不能等它）。
                Reload();
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[弹药] 原生弹药桥初始化失败（已忽略，不影响其它功能）: " + Describe(e));
            }
        }

        /// <summary>重新读 ammo.txt / loadouts.txt 并交给 ACS 原生弹药系统。F5 热重载会调。</summary>
        internal static void Reload()
        {
            try
            {
                ReloadCore();
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[弹药] 原生弹药加载失败（已忽略）: " + Describe(e));
            }
        }

        // ------------------------------------------------------------------
        // 反射解析（只做一次）
        // ------------------------------------------------------------------
        private static void Resolve()
        {
            if (_resolveTried) return;
            _resolveTried = true;

            try
            {
                _type = FindType(TYPE_NAME);
                if (_type == null) return;

                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

                var enabledField = _type.GetField("Enabled", flags);
                if (enabledField != null && enabledField.FieldType == typeof(bool)) _enabledField = enabledField;
                if (_enabledField == null)
                {
                    var enabledProp = _type.GetProperty("Enabled", flags);
                    if (enabledProp != null && enabledProp.PropertyType == typeof(bool) && enabledProp.CanWrite)
                        _enabledProperty = enabledProp;
                }

                _loadCatalog = FindMethod("LoadCatalog", typeof(bool), typeof(string));
                _loadLoadouts = FindMethod("LoadLoadouts", typeof(bool), typeof(string));
                _exportVanilla = FindMethod("ExportVanillaLoadouts", typeof(string));

                var revisionField = _type.GetField("Revision", flags);
                if (revisionField != null && revisionField.FieldType == typeof(int)) _revisionField = revisionField;
                if (_revisionField == null)
                {
                    var revisionProp = _type.GetProperty("Revision", flags);
                    if (revisionProp != null && revisionProp.PropertyType == typeof(int) && revisionProp.CanRead)
                        _revisionProperty = revisionProp;
                }

                // 核心接口不齐 → 当作「尚未就绪」，不要半残状态去调用。
                if ((_enabledField == null && _enabledProperty == null) ||
                    _loadCatalog == null || _loadLoadouts == null)
                {
                    _type = null;
                    _missingLogged = true;
                    Suite.Log.LogWarning("[弹药] 找到 NavalAirAmmo 但接口不完整（需要 Enabled / LoadCatalog / LoadLoadouts），本次跳过");
                }
            }
            catch (Exception e)
            {
                _type = null;
                _missingLogged = true;
                Suite.Log.LogWarning("[弹药] 反射解析 NavalAirAmmo 失败（已忽略）: " + Describe(e));
            }
        }

        /// <summary>先在 Assembly-CSharp 里按短名找，再遍历所有已加载程序集兜底。</summary>
        private static Type FindType(string fullName)
        {
            try
            {
                var direct = Type.GetType(fullName + ", Assembly-CSharp", false);
                if (direct != null) return direct;
            }
            catch { }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static MethodInfo FindMethod(string name, Type returnType, params Type[] paramTypes)
        {
            try
            {
                var methods = _type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                foreach (var m in methods)
                {
                    if (!string.Equals(m.Name, name, StringComparison.Ordinal)) continue;
                    if (m.ReturnType != returnType) continue;
                    var ps = m.GetParameters();
                    if (ps.Length != paramTypes.Length) continue;
                    var match = true;
                    for (var i = 0; i < ps.Length; i++)
                    {
                        if (ps[i].ParameterType != paramTypes[i]) { match = false; break; }
                    }
                    if (match) return m;
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------
        // 加载流程
        // ------------------------------------------------------------------
        private static void ReloadCore()
        {
            Resolve();
            if (_type == null)
            {
                LogMissingOnce();
                return;
            }

            var dir = Tables.Dir;
            if (string.IsNullOrEmpty(dir)) dir = Suite.TableDir;
            if (string.IsNullOrEmpty(dir))
            {
                Suite.Log.LogWarning("[弹药] 配置目录尚未就绪，跳过原生弹药加载");
                return;
            }

            var ammoPath = Path.Combine(dir, AMMO_FILE);
            var loadoutsPath = Path.Combine(dir, LOADOUTS_FILE);

            if (!File.Exists(ammoPath))
            {
                Suite.Log.LogWarning("[弹药] 找不到 " + ammoPath + "，跳过原生弹药加载");
                return;
            }

            var catalogText = File.ReadAllText(ammoPath, Encoding.UTF8);
            var ammoCount = CountAmmoDefs(catalogText);
            if (!InvokeBool(_loadCatalog, catalogText, "LoadCatalog"))
            {
                Suite.Log.LogWarning("[弹药] 原生弹药目录加载被拒绝（LoadCatalog 返回 false），本次不启用");
                return;
            }

            // 挂载表：没有就从原版飞机扫描生成一份模板（Lead 说 ExportVanillaLoadouts 就是干这个的）。
            var loadoutsText = string.Empty;
            var loadoutLines = 0;
            if (File.Exists(loadoutsPath))
            {
                loadoutsText = File.ReadAllText(loadoutsPath, Encoding.UTF8);
                loadoutLines = CountLoadoutLines(loadoutsText);
            }
            else
            {
                var vanilla = TryExportVanilla();
                if (!string.IsNullOrEmpty(vanilla))
                {
                    loadoutsText = vanilla;
                    loadoutLines = CountLoadoutLines(vanilla);
                    WriteLoadoutsTemplate(loadoutsPath, vanilla);
                    Suite.Log.LogInfo("[弹药] 未找到 loadouts.txt，已用 ExportVanillaLoadouts() 生成模板: " + loadoutsPath);
                }
                else
                {
                    Suite.Log.LogInfo("[弹药] 未找到 loadouts.txt，且 ExportVanillaLoadouts() 暂不可用，跳过挂载表加载");
                }
            }

            // 挂载表失败不算致命：弹药目录已经生效，仍然启用原生系统（只是没有挂载预设）。
            var loadoutsOk = true;
            if (!string.IsNullOrEmpty(loadoutsText))
            {
                loadoutsOk = InvokeBool(_loadLoadouts, loadoutsText, "LoadLoadouts");
                if (!loadoutsOk)
                {
                    // 兼容：loadouts.txt 可能是插件「二级挂载菜单」写的 <零件ID>.hardpoint.<序号> = <弹药ID>，
                    // 而原生接口按约定只认紧凑写法 <飞机零件ID> = <弹药ID>,<弹药ID>,...。
                    // 这里把旧格式转成紧凑格式再试一次（挂点序号有缺口的零件跳过，避免挂错位置）。
                    var compactText = BuildCompactLoadouts(loadoutsText);
                    if (!string.IsNullOrEmpty(compactText))
                    {
                        Suite.Log.LogInfo("[弹药] loadouts.txt 不是紧凑格式，改用 <飞机零件ID> = <弹药ID>,... 重试");
                        loadoutsOk = InvokeBool(_loadLoadouts, compactText, "LoadLoadouts(紧凑格式)");
                    }
                }
            }

            SetEnabled(true);

            var msg = new StringBuilder();
            msg.Append("[弹药] 原生弹药系统已启用：弹药 ").Append(ammoCount).Append(" 条");
            if (loadoutsOk) msg.Append("、挂载 ").Append(loadoutLines).Append(" 行");
            else msg.Append("、挂载加载失败（仅弹药目录生效）");
            var revision = ReadRevision();
            if (revision.HasValue) msg.Append("、Revision=").Append(revision.Value);
            Suite.Log.LogInfo(msg.ToString());

            LogVanillaSample();
        }

        private static string TryExportVanilla()
        {
            if (_exportVanilla == null) return null;
            try
            {
                return _exportVanilla.Invoke(null, null) as string;
            }
            catch (Exception e)
            {
                Suite.Log.LogInfo("[弹药] ExportVanillaLoadouts() 暂不可用（游戏可能尚未初始化完）: " + Describe(e));
                return null;
            }
        }

        /// <summary>日志里附前几行原版挂点，方便确认扫描结果对不对。</summary>
        private static void LogVanillaSample()
        {
            try
            {
                var text = TryExportVanilla();
                if (string.IsNullOrEmpty(text)) return;

                var sample = new List<string>();
                foreach (var raw in text.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '/' || line[0] == '[') continue;
                    sample.Add(line);
                    if (sample.Count >= 3) break;
                }
                if (sample.Count > 0)
                    Suite.Log.LogInfo("[弹药] 原版挂点示例: " + string.Join(" | ", sample.ToArray()));
            }
            catch (Exception e)
            {
                Suite.Log.LogInfo("[弹药] 读取原版挂点示例失败（已忽略）: " + Describe(e));
            }
        }

        // ------------------------------------------------------------------
        // loadouts.txt 旧格式（<零件ID>.hardpoint.<序号>）→ 紧凑格式
        // ------------------------------------------------------------------
        private static readonly Regex HardpointLineRe =
            new Regex(@"^([^=\s\.]+)\.hardpoint\.(\d+)\s*=\s*(\S+)$", RegexOptions.Compiled);

        private static readonly Regex CompactLineRe =
            new Regex(@"^([^=\s]+)\s*=\s*(\S.*)$", RegexOptions.Compiled);

        /// <summary>
        /// 把插件写出的 <零件ID>.hardpoint.<序号> = <弹药ID> 行合并成
        /// <飞机零件ID> = <弹药ID>,<弹药ID>,... 行；已经是紧凑写法的行原样保留。
        /// 只合并「从 0 开始且序号连续」的零件 —— 有缺口时无法用紧凑写法表达位置，跳过并记日志。
        /// </summary>
        private static string BuildCompactLoadouts(string text)
        {
            var order = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var compact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var hard = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '/' || line[0] == '[') continue;

                var mh = HardpointLineRe.Match(line);
                if (mh.Success)
                {
                    int idx;
                    if (!int.TryParse(mh.Groups[2].Value, out idx)) continue;
                    var id = mh.Groups[1].Value;
                    SortedDictionary<int, string> slots;
                    if (!hard.TryGetValue(id, out slots))
                    {
                        slots = new SortedDictionary<int, string>();
                        hard[id] = slots;
                        if (seen.Add(id)) order.Add(id);
                    }
                    slots[idx] = mh.Groups[3].Value;
                    continue;
                }

                var mc = CompactLineRe.Match(line);
                if (mc.Success)
                {
                    var id = mc.Groups[1].Value;
                    if (!compact.ContainsKey(id))
                    {
                        compact[id] = mc.Groups[2].Value;
                        if (seen.Add(id)) order.Add(id);
                    }
                }
            }

            if (order.Count == 0) return null;

            var sb = new StringBuilder();
            var skipped = 0;
            foreach (var id in order)
            {
                string value;
                if (compact.TryGetValue(id, out value))
                {
                    sb.Append(id).Append(" = ").Append(value).Append('\n');
                    continue;
                }

                SortedDictionary<int, string> slots;
                if (!hard.TryGetValue(id, out slots)) continue;

                var values = new List<string>();
                var expect = 0;
                var contiguous = true;
                foreach (var kv in slots)
                {
                    if (kv.Key != expect) { contiguous = false; break; }
                    values.Add(kv.Value);
                    expect++;
                }
                if (!contiguous) { skipped++; continue; }
                sb.Append(id).Append(" = ").Append(string.Join(",", values.ToArray())).Append('\n');
            }

            if (skipped > 0)
                Suite.Log.LogInfo("[弹药] 挂载表转换：跳过 " + skipped +
                                  " 个挂点序号不连续的零件（紧凑格式要求从 0 开始连续）");
            return sb.Length > 0 ? sb.ToString() : null;
        }

        private static void WriteLoadoutsTemplate(string path, string vanilla)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# 飞机挂载表（NavalSuite 与 ACS 原生弹药系统共用）");
                sb.AppendLine("# 新写法：<飞机零件ID> = <弹药ID>,<弹药ID>,...    按顺序挂到 0,1,2... 号挂点");
                sb.AppendLine("# 旧写法：<飞机零件ID>.hardpoint.<序号> = <弹药ID>  插件二级挂载菜单自动写入，优先级最高");
                sb.AppendLine("# 本文件由 NavalSuite 首次启动时按 ExportVanillaLoadouts() 扫描原版 B/TB/DB 飞机生成，可直接编辑；改完按 F5 重载。");
                sb.AppendLine();
                sb.AppendLine("# ---- 原版扫描结果（可直接编辑，改完 F5 重载） ----");
                sb.AppendLine(vanilla.TrimEnd());
                sb.AppendLine();
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[弹药] 生成 loadouts.txt 模板失败（已忽略）: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------------
        private static bool InvokeBool(MethodInfo method, string arg, string what)
        {
            if (method == null) return false;
            try
            {
                var result = method.Invoke(null, new object[] { arg });
                if (result is bool && (bool)result) return true;
                Suite.Log.LogWarning("[弹药] 原生弹药系统 " + what + " 返回 false");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[弹药] 原生弹药系统 " + what + " 调用失败（已忽略）: " + Describe(e));
            }
            return false;
        }

        private static void SetEnabled(bool value)
        {
            try
            {
                if (_enabledField != null) { _enabledField.SetValue(null, value); return; }
                if (_enabledProperty != null) _enabledProperty.SetValue(null, value, null);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[弹药] 设置 NavalAirAmmo.Enabled 失败（已忽略）: " + Describe(e));
            }
        }

        private static int? ReadRevision()
        {
            try
            {
                if (_revisionField != null) return (int)_revisionField.GetValue(null);
                if (_revisionProperty != null) return (int)_revisionProperty.GetValue(null, null);
            }
            catch { }
            return null;
        }

        /// <summary>ammo.<ID>.<字段> 行去重后的 ID 数（ID 允许带点，所以按最后一个 '.' 拆字段）。</summary>
        private static int CountAmmoDefs(string text)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '/' || line[0] == '[') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                if (!key.StartsWith("ammo.", StringComparison.OrdinalIgnoreCase)) continue;
                var lastDot = key.LastIndexOf('.');
                if (lastDot <= 5) continue;
                var id = key.Substring(5, lastDot - 5);
                if (id.Length > 0) ids.Add(id);
            }
            return ids.Count;
        }

        private static int CountLoadoutLines(string text)
        {
            var count = 0;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '/' || line[0] == '[') continue;
                if (line.IndexOf('=') > 0) count++;
            }
            return count;
        }

        private static void LogMissingOnce()
        {
            if (_missingLogged) return;
            _missingLogged = true;
            Suite.Log.LogInfo("[弹药] 原生弹药系统尚未就绪，本次跳过（NavalAirAmmo 不存在；ammo.txt/loadouts.txt 仍由插件旧弹药系统使用）");
        }

        private static string Describe(Exception e)
        {
            if (e == null) return string.Empty;
            var inner = e;
            while (inner is TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
            return inner.GetType().Name + ": " + inner.Message;
        }
    }
}
