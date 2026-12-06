using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Data
{
    /// <summary>
    /// 导出原版零件的原始数值到 _part_defaults.txt，供配置表编辑器显示「原版值」列。
    ///
    /// 用法：进游戏后按 F3 立刻导出；也可以在文件缺失时自动分帧扫一遍（默认开）。
    /// 注意：LoadPartAttribute 对原版零件返回的是 vanillaPartMap 里的共享缓存对象，
    /// 绝对不能 Destroy，也不能改它的字段——这里只读。
    /// </summary>
    internal static class PartDefaults
    {
        private const string FileName = "_part_defaults.txt";
        private const string ModFileName = "_mod_part_defaults.txt";
        private const int ChunkPerFrame = 80;

        /// <summary>原版零件 ID 上界：0..1578 是原版（含原版新增），2992..3004 是插件生成。</summary>
        internal const int VanillaMaxId = 1578;
        /// <summary>插件生成零件的最小 ID。</summary>
        internal const int PluginMinId = 2992;
        /// <summary>插件生成零件的最大 ID。</summary>
        internal const int PluginMaxId = 3004;

        /// <summary>是否启用零件默认值。</summary>
        internal static bool Enabled = true;
        /// <summary>是否自动扫描原版零件。</summary>
        internal static bool AutoScan = true;

        private static string _dir;
        private static MethodInfo _load;
        private static readonly Dictionary<string, string> _vals =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _skip = new HashSet<string>(StringComparer.Ordinal)
        {
            "timer", "currentBarrelElevation", "lastFireTime", "LastFireTime"
        };

        private static bool _pending;      // 还没开始扫（等 Mod_Manager 就绪）
        private static bool _waitLogged;
        private static int _fail;
        private static string _firstFail;
        private static int _processed;
        private static List<string> _queue;
        private static int _cursor;
        private static int _savedCount;
        private static int _modSavedCount;

        /// <summary>是否把「模组零件」的数值单独写到 _mod_part_defaults.txt（world.txt 的 global.separateModParts）。</summary>
        internal static bool SeparateMod
        {
            get
            {
                try
                {
                    CfgTable world = Tables.Get(Tables.World);
                    if (world != null) return world.GetBool("global", "separateModParts", true);
                }
                catch (Exception) { }
                return true;
            }
        }

        /// <summary>这个零件 ID 是不是模组零件（既不是原版也不是插件生成）。</summary>
        internal static bool IsModId(string id)
        {
            int n;
            if (!int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return false;
            if (n < 0) return false;
            if (n <= VanillaMaxId) return false;
            if (n >= PluginMinId && n <= PluginMaxId) return false;
            return true;
        }

        /// <summary>MOD 零件默认值文件路径。</summary>
        internal static string ModPathOf(string tableDir) { return System.IO.Path.Combine(tableDir, ModFileName); }

        private static string _lastError;
        /// <summary>已载入的默认值数量。</summary>
        internal static int Count { get { return _vals.Count; } }
        /// <summary>默认值是否已就绪。</summary>
        internal static bool Ready { get { return _vals.Count > 0; } }

        /// <summary>原版零件默认值文件路径。</summary>
        internal static string PathOf(string tableDir) { return System.IO.Path.Combine(tableDir, FileName); }

        /// <summary>初始化目录并载入默认值。</summary>
        internal static void Init(string tableDir)
        {
            _dir = tableDir;
            _vals.Clear();
            _queue = null;
            _cursor = 0;
            _savedCount = 0;
            Enabled = true;
            AutoScan = true;

            try
            {
                CfgTable world = Tables.Get(Tables.World);
                if (world != null)
                {
                    Enabled = world.GetBool("global", "vanillaDefaults", true);
                    AutoScan = world.GetBool("global", "vanillaDefaultsAutoScan", true);
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 读取开关失败: " + ex.Message); }

            if (!Enabled) return;

            string path = PathOf(tableDir);
            if (File.Exists(path))
            {
                Load(path);
                Suite.Log.LogInfo("[PartDefaults] 已读取原版数值 " + _vals.Count + " 项（" + path + "）");
                return;
            }

            if (AutoScan)
            {
                Suite.Log.LogInfo("[PartDefaults] 还没导出过原版数值，等游戏世界加载完之后自动扫一遍（也可以按 F3 立刻导出）");
                _pending = true;   // 真正开扫要等 Mod_Manager.instance 可用
            }
        }

        /// <summary>分帧扫描并补齐原版零件默认值。</summary>
        internal static void Tick()
        {
            if (!Enabled) return;

            // 加载阶段 Mod_Manager 还没实例化，这时候扫会全部拿到 null —— 必须等它
            if (_pending)
            {
                if (Mod_Manager.instance == null)
                {
                    if (!_waitLogged)
                    {
                        _waitLogged = true;
                        Suite.Log.LogInfo("[PartDefaults] 等 Mod_Manager 就绪后再扫描原版零件");
                    }
                    return;
                }
                _pending = false;
                _queue = CollectIds();
                _cursor = 0;
                _processed = 0; _fail = 0; _firstFail = null;
                if (_queue == null || _queue.Count == 0)
                {
                    Suite.Log.LogWarning("[PartDefaults] 零件清单是空的（_part_index.txt 里没读到数字 ID），跳过扫描");
                    _queue = null;
                    return;
                }
                Suite.Log.LogInfo("[PartDefaults] 开始扫描 " + _queue.Count + " 个原版零件");
            }

            if (_queue == null) return;
            if (_cursor >= _queue.Count) { Finish(); return; }

            int end = Math.Min(_cursor + ChunkPerFrame, _queue.Count);
            for (; _cursor < end; _cursor++) GrabOne(_queue[_cursor]);
            if (_cursor >= _queue.Count) Finish();
        }

        /// <summary>立刻全量扫描并写盘（F3）。</summary>
        internal static void Export()
        {
            if (!Enabled) { Suite.Log.LogInfo("[PartDefaults] 原版数值导出已关闭（world.txt 的 global.vanillaDefaults = 0）"); return; }
            List<string> ids = CollectIds();
            if (ids.Count == 0) { Suite.Log.LogWarning("[PartDefaults] 没有找到零件清单，先确认 _part_index.txt 存在（deploy 会自动生成）"); return; }

            _vals.Clear();
            for (int i = 0; i < ids.Count; i++) GrabOne(ids[i]);
            _queue = ids;
            _cursor = ids.Count;
            Finish();
        }

        private static void Finish()
        {
            _queue = null;
            _cursor = 0;
            if (_processed > 0)
                Suite.Log.LogInfo("[PartDefaults] 扫描完成: 成功 " + (_processed - _fail) + " / 失败 " + _fail +
                                  (_firstFail == null ? "" : ("，首个失败原因: " + _firstFail)));
            Save();
        }

        private static void Save()
        {
            if (string.IsNullOrEmpty(_dir)) return;
            try
            {
                if (!Directory.Exists(_dir)) Directory.CreateDirectory(_dir);
                List<string> keys = new List<string>(_vals.Keys);
                keys.Sort(StringComparer.Ordinal);

                bool separate = SeparateMod;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 原版零件数值（插件自动导出，给配置表编辑器显示「原版值」用）");
                sb.AppendLine("# 格式： part.<零件ID>.<字段> = 值");
                sb.AppendLine("# 说明： 这里永远是游戏预制体里的原始数值；表里写了同名字段就是覆盖它。");
                sb.AppendLine("# 生成： 进游戏按 F3 重新导出（换了 mod 或改了游戏文件后要重导）。");
                sb.AppendLine("# 范围： 只含原版零件（ID 0-" + VanillaMaxId + "）与插件生成零件（" + PluginMinId + "-" + PluginMaxId + "）；");
                sb.AppendLine("#       模组零件的数值单独导出到 _mod_part_defaults.txt（world.txt 的 global.separateModParts = 0 可关掉分离）。");
                sb.AppendLine("# 条数： " + keys.Count.ToString(CultureInfo.InvariantCulture));

                StringBuilder mod = separate ? new StringBuilder() : null;
                int modCount = 0;
                int modIdCount = 0;
                string lastModId = null;
                if (mod != null)
                {
                    mod.AppendLine("# 模组零件数值（插件自动导出，单独存放，不混进原版数据）");
                    mod.AppendLine("# 格式： part.<零件ID>.<字段> = 值");
                    mod.AppendLine("# 说明： 这些是 MOD 零件的原始数值；配置表里对它们的覆盖行可用编辑器「导出 MOD 并清理配置」搬走。");
                    mod.AppendLine("# 生成： 进游戏按 F3 重新导出。");
                }

                for (int i = 0; i < keys.Count; i++)
                {
                    string key = keys[i];
                    string id = IdOf(key);
                    if (mod != null && IsModId(id))
                    {
                        mod.AppendLine("part." + key + " = " + _vals[key]);
                        modCount++;
                        if (lastModId != id) { lastModId = id; modIdCount++; }
                        continue;
                    }
                    sb.AppendLine("part." + key + " = " + _vals[key]);
                }

                File.WriteAllText(PathOf(_dir), sb.ToString(), new UTF8Encoding(false));
                if (keys.Count != _savedCount)
                {
                    _savedCount = keys.Count;
                    Suite.Log.LogInfo("[PartDefaults] 已导出原版数值 " + keys.Count + " 项（其中模组 " + modCount + " 项已分离）→ " + PathOf(_dir));
                }

                if (mod != null)
                {
                    if (modCount > 0)
                    {
                        mod.AppendLine("# 条数： " + modCount.ToString(CultureInfo.InvariantCulture) +
                                       "（零件 " + modIdCount.ToString(CultureInfo.InvariantCulture) + " 个）");
                    }
                    File.WriteAllText(ModPathOf(_dir), mod.ToString(), new UTF8Encoding(false));
                    if (modCount != _modSavedCount)
                    {
                        _modSavedCount = modCount;
                        Suite.Log.LogInfo("[PartDefaults] 模组零件已单独导出: " + modIdCount + " 个零件 / " + modCount + " 项 → " + ModPathOf(_dir));
                    }
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 写入失败: " + ex.Message); }
        }

        private static string IdOf(string key)
        {
            int d = key.IndexOf('.');
            return d > 0 ? key.Substring(0, d) : key;
        }
        private static void Load(string path)
        {
            try
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string raw = lines[i];
                    if (raw == null) continue;
                    int p = 0;
                    while (p < raw.Length && (raw[p] == '#' || raw[p] == ' ' || raw[p] == '\t')) p++;
                    if (p >= raw.Length) continue;
                    string s = raw.Substring(p);
                    int hash = s.IndexOf('#');
                    if (hash >= 0) s = s.Substring(0, hash).Trim();
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = s.Substring(0, eq).Trim();
                    string val = s.Substring(eq + 1).Trim();
                    if (!key.StartsWith("part.", StringComparison.Ordinal)) continue;
                    _vals[key.Substring(5)] = val;
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 读取失败: " + ex.Message); }
        }

        /// <summary>从 _part_index.txt 里取全部零件 ID（行形如 "#  211 = ..."）。</summary>
        private static List<string> CollectIds()
        {
            List<string> ids = new List<string>();
            if (string.IsNullOrEmpty(_dir)) return ids;
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            string path = System.IO.Path.Combine(_dir, "_part_index.txt");
            if (File.Exists(path))
            {
                try
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string raw = lines[i];
                        if (raw == null) continue;
                        int p = 0;
                        while (p < raw.Length && (raw[p] == '#' || raw[p] == ' ' || raw[p] == '\t')) p++;
                        if (p >= raw.Length) continue;
                        string s = raw.Substring(p);
                        int eq = s.IndexOf('=');
                        if (eq <= 0) continue;
                        string id = s.Substring(0, eq).Trim();
                        if (id.Length == 0) continue;
                        bool digit = true;
                        for (int c = 0; c < id.Length; c++) { if (id[c] < '0' || id[c] > '9') { digit = false; break; } }
                        if (!digit) continue;
                        if (seen.Add(id)) ids.Add(id);
                    }
                }
                catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 读取零件清单失败: " + ex.Message); }
            }

            // 已加载的 MOD 零件也要扫：数值会单独写进 _mod_part_defaults.txt，
            // 这样卸载 MOD 后原版数据里的模组行不会残留（_part_index.txt 只列原版 + 插件生成件）。
            try
            {
                if (Mod_Manager.instance != null)
                {
                    int added = 0;
                    List<string> modIds = new List<string>();
                    if (Mod_Manager.instance.modPartDictionary != null)
                    {
                        foreach (ModPart mp in Mod_Manager.instance.modPartDictionary)
                        {
                            if (!string.IsNullOrEmpty(mp.id)) modIds.Add(mp.id);
                        }
                    }
                    if (Mod_Manager.instance.modPartMap != null)
                    {
                        foreach (ModPart mp in Mod_Manager.instance.modPartMap.Values)
                        {
                            if (!string.IsNullOrEmpty(mp.id)) modIds.Add(mp.id);
                        }
                    }
                    for (int i = 0; i < modIds.Count; i++)
                    {
                        string id = modIds[i];
                        bool digit = true;
                        for (int c = 0; c < id.Length; c++) { if (id[c] < '0' || id[c] > '9') { digit = false; break; } }
                        if (!digit) continue;
                        if (seen.Add(id)) { ids.Add(id); added++; }
                    }
                    if (added > 0) Suite.Log.LogInfo("[PartDefaults] 零件清单额外包含 " + added + " 个 MOD 零件（数值将单独导出）");
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 读取 MOD 零件清单失败: " + ex.Message); }
            return ids;
        }

        private static PartAttribute LoadVanilla(string id)
        {
            try
            {
                if (_load == null)
                {
                    _load = AccessTools.Method(typeof(Mod_Manager), "LoadPartAttribute");
                    if (_load == null) { Suite.Log.LogWarning("[PartDefaults] 找不到 Mod_Manager.LoadPartAttribute"); return null; }
                }
                if (Mod_Manager.instance == null) { _lastError = "Mod_Manager.instance 为 null"; return null; }
                object[] args = new object[] { false, id, null, null };
                object r = _load.Invoke(Mod_Manager.instance, args);
                if (r == null && IsModId(id))
                {
                    // 模组零件要带 modName 且 isMod=true 才能加载
                    string modName = FindModName(id);
                    if (!string.IsNullOrEmpty(modName))
                    {
                        args = new object[] { true, id, modName, null };
                        r = _load.Invoke(Mod_Manager.instance, args);
                    }
                }
                if (r == null)
                {
                    object err = args[3];
                    _lastError = err == null ? "返回 null" : (err.GetType().Name + " " + err.ToString());
                    return null;
                }
                _lastError = null;
                return r as PartAttribute;
            }
            catch (Exception ex)
            {
                Exception inner = ex.InnerException ?? ex;
                _lastError = inner.GetType().Name + ": " + inner.Message;
                Suite.Log.LogWarning("[PartDefaults] 加载零件 " + id + " 失败: " + inner.Message);
                return null;
            }
        }

        private static string FindModName(string id)
        {
            try
            {
                if (Mod_Manager.instance == null || Mod_Manager.instance.modPartDictionary == null) return null;
                foreach (ModPart mp in Mod_Manager.instance.modPartDictionary)
                {
                    if (mp.id == id) return mp.abName;
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[PartDefaults] 查模组名失败: " + ex.Message); }
            return null;
        }

        private static void GrabOne(string id)
        {
            _processed++;
            PartAttribute pa = LoadVanilla(id);
            if (pa == null)
            {
                _fail++;
                if (_firstFail == null) _firstFail = id + ": " + (_lastError ?? "LoadPartAttribute 返回 null");
                return;
            }

            Put(id, "armor", pa.armor.ToString(CultureInfo.InvariantCulture));
            Put(id, "density", F(pa.density));
            Put(id, "volume", F(pa.volume));

            GrabFloats<Weapon_Turrent>(pa, id);
            GrabFloats<Weapon_ASMLauncher>(pa, id);
            GrabFloats<Weapon_Torpedo>(pa, id);
            GrabFloats<DepthChargeLauncher>(pa, id);

            // 弹头类型（AA / HE / AP / SemiAp）：编辑器按它把"导弹发射架"分成
            // 反舰发射架（HE/AP/SAP）和防空发射架（AA）。枚举字段不是 float，单独抓。
            GrabEnums<Weapon_ASMLauncher>(pa, id);
            GrabEnums<Weapon_Torpedo>(pa, id);
            GrabEnums<DepthChargeLauncher>(pa, id);

            // 飞机：机种 / 起降方式（枚举）、性能（float）、可否折翼（bool）、投弹误差（Vector2）、空战弹药（int）。
            // 编辑器「新建飞机」会拿这些值当默认值，所以要和 aircraft.txt 的字段名对齐。
            GrabFloats<Aircraft_Rts>(pa, id);
            GrabEnums<Aircraft_Rts>(pa, id);
            GrabBools<Aircraft_Rts>(pa, id);
            Aircraft_Rts ac = pa.GetComponent<Aircraft_Rts>();
            if (ac != null)
            {
                Put(id, "bombingErrorX", F(ac.bombingError.x));
                Put(id, "bombingErrorY", F(ac.bombingError.y));
                Put(id, "airCombatAmmo", ac.airCombatAmmo.ToString(CultureInfo.InvariantCulture));
            }

            Probe probe = pa.GetComponent<Probe>();
            if (probe != null) Put(id, "accuracyGain", F(probe.accuracyGain));
        }

        private static void GrabFloats<T>(PartAttribute pa, string id) where T : Component
        {
            T c = pa.GetComponent<T>();
            if (c == null) return;
            FieldInfo[] fs = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.FieldType != typeof(float)) continue;
                if (_skip.Contains(f.Name)) continue;
                if (f.Name.Length > 0 && f.Name[0] == '_') continue;
                try { Put(id, f.Name, F((float)f.GetValue(c))); }
                catch (Exception) { }
            }
        }

        private static void GrabEnums<T>(PartAttribute pa, string id) where T : Component
        {
            T c = pa.GetComponent<T>();
            if (c == null) return;
            FieldInfo[] fs = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (!f.FieldType.IsEnum) continue;
                if (f.Name.Length > 0 && f.Name[0] == '_') continue;
                try
                {
                    object v = f.GetValue(c);
                    if (v == null) continue;
                    Put(id, f.Name, v.ToString());
                }
                catch (Exception) { }
            }
        }

        private static void GrabBools<T>(PartAttribute pa, string id) where T : Component
        {
            T c = pa.GetComponent<T>();
            if (c == null) return;
            FieldInfo[] fs = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.FieldType != typeof(bool)) continue;
                // 只导出"能改的"那几个 bool，isAlive / parked / inHangar 这类运行期状态不要。
                if (f.Name != "Foldable") continue;
                try { Put(id, f.Name, ((bool)f.GetValue(c)) ? "1" : "0"); }
                catch (Exception) { }
            }
        }

        private static string F(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static void Put(string id, string field, string value)
        {
            _vals[id + "." + field] = value;
        }
    }
}
