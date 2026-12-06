using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NavalSuite
{
    /// <summary>一条配置：零件ID.字段 = 值 # 行尾说明</summary>
    public sealed class CfgEntry
    {
        /// <summary>配置项所属的表名（ID）。</summary>
        public string Id = "";
        /// <summary>配置项的字段名。</summary>
        public string Prop = "";
        /// <summary>配置值原文。</summary>
        public string Value = "";
        /// <summary>行尾备注，可为空。</summary>
        public string Note;
        /// <summary>该条在源文件中的行号。</summary>
        public int Line;

        /// <summary>由 Id 与 Prop 拼成的查询键。</summary>
        public string Key { get { return Id + "." + Prop; } }
        /// <summary>返回“键 = 值”形式的调试文本。</summary>
        public override string ToString() { return Key + " = " + Value; }
    }

    /// <summary>
    /// 通用配置表。格式：一行一条 `零件ID.字段 = 值`，支持：
    ///   # 或 // 或 ; 开头的注释行、[分组] 行、值后面的行尾注释、空行。
    /// 保存时保留原有注释与行序，只改写数据行的值。
    /// </summary>
    public sealed class CfgTable
    {
        /// <summary>配置表名称。</summary>
        public string Name;
        /// <summary>配置文件完整路径。</summary>
        public string FilePath;

        private readonly List<object> _items = new List<object>();      // string = 原样保留的行；CfgEntry = 数据行
        private readonly Dictionary<string, CfgEntry> _index = new Dictionary<string, CfgEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _memo = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>创建配置表并记录名称与路径。</summary>
        public CfgTable(string name, string filePath) { Name = name; FilePath = filePath; }

        /// <summary>已建立的键值对数量。</summary>
        public int Count { get { return _index.Count; } }

        /// <summary>按文件顺序返回全部配置项（含原始行）。</summary>
        public List<CfgEntry> Entries
        {
            get
            {
                var list = new List<CfgEntry>();
                for (int i = 0; i < _items.Count; i++)
                {
                    var e = _items[i] as CfgEntry;
                    if (e != null) list.Add(e);
                }
                return list;
            }
        }

        // ---------------- 读 ----------------

        /// <summary>判断指定表项是否存在。</summary>
        public bool Has(string id, string prop)
        {
            return id != null && _index.ContainsKey(id + "." + prop);
        }

        /// <summary>读取字符串，缺失时返回默认值。</summary>
        public string GetString(string id, string prop, string def)
        {
            CfgEntry e;
            if (id != null && _index.TryGetValue(id + "." + prop, out e)) return e.Value;
            return def;
        }

        /// <summary>读取浮点数，解析失败时返回默认值。</summary>
        public float GetFloat(string id, string prop, float def)
        {
            CfgEntry e;
            if (id != null && _index.TryGetValue(id + "." + prop, out e))
            {
                float v;
                if (float.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            }
            return def;
        }

        /// <summary>读取整数，解析失败时返回默认值。</summary>
        public int GetInt(string id, string prop, int def)
        {
            CfgEntry e;
            if (id != null && _index.TryGetValue(id + "." + prop, out e))
            {
                int v;
                if (int.TryParse(e.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            }
            return def;
        }

        /// <summary>读取布尔值，缺失或无法识别时返回默认值。</summary>
        public bool GetBool(string id, string prop, bool def)
        {
            CfgEntry e;
            if (id != null && _index.TryGetValue(id + "." + prop, out e)) return ParseBool(e.Value, def);
            return def;
        }

        /// <summary>解析 1/true/yes/on/是 等布尔写法，无法识别时返回默认值。</summary>
        public static bool ParseBool(string s, bool def)
        {
            if (string.IsNullOrEmpty(s)) return def;
            s = s.Trim().ToLowerInvariant();
            if (s == "1" || s == "true" || s == "yes" || s == "on" || s == "是") return true;
            if (s == "0" || s == "false" || s == "no" || s == "off" || s == "否") return false;
            return def;
        }

        /// <summary>
        /// 宽松查找：先精确匹配零件 ID；否则按“配置里的 ID 是对象名字的子串”取最长匹配。
        /// 结果按 (名字|字段) 缓存，表重载时清空。
        /// </summary>
        public bool TryGetLoose(string nameOrId, string prop, out string value, out string matchedId)
        {
            value = null;
            matchedId = null;
            if (string.IsNullOrEmpty(nameOrId)) return false;

            string memoKey = nameOrId + "\u0001" + prop;
            string memoVal;
            if (_memo.TryGetValue(memoKey, out memoVal))
            {
                if (memoVal == null) return false;
                int bar = memoVal.IndexOf('\u0002');
                matchedId = memoVal.Substring(0, bar);
                value = memoVal.Substring(bar + 1);
                return true;
            }

            CfgEntry exact;
            if (_index.TryGetValue(nameOrId + "." + prop, out exact))
            {
                value = exact.Value;
                matchedId = exact.Id;
                _memo[memoKey] = exact.Id + "\u0002" + exact.Value;
                return true;
            }

            CfgEntry best = null;
            foreach (var kv in _index)
            {
                var c = kv.Value;
                if (!string.Equals(c.Prop, prop, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(c.Id)) continue;
                if (nameOrId.IndexOf(c.Id, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (best == null || c.Id.Length > best.Id.Length) best = c;
            }

            if (best == null) { _memo[memoKey] = null; return false; }

            matchedId = best.Id;
            value = best.Value;
            _memo[memoKey] = best.Id + "\u0002" + best.Value;
            return true;
        }

        /// <summary>
        /// 把一个对象名字（例如 “13433415(Clone)”）解析成表里的某个 ID：
        /// 精确相等优先，否则取“ID 是名字子串”里最长的那个。返回 null 表示表里没有相关配置。
        /// 整个对象的所有字段都用同一个 ID，避免不同字段匹配到不同零件。
        /// </summary>
        public string ResolveId(string nameOrId)
        {
            if (string.IsNullOrEmpty(nameOrId)) return null;

            string memoKey = nameOrId + "\u0003";
            string memoVal;
            if (_memo.TryGetValue(memoKey, out memoVal)) return memoVal;

            string best = null;
            foreach (var kv in _index)
            {
                var c = kv.Value;
                if (string.IsNullOrEmpty(c.Id)) continue;
                if (string.Equals(c.Id, nameOrId, StringComparison.OrdinalIgnoreCase)) { best = c.Id; break; }
                if (nameOrId.IndexOf(c.Id, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (best == null || c.Id.Length > best.Length) best = c.Id;
            }

            _memo[memoKey] = best;
            return best;
        }

        /// <summary>按名称或 ID 宽松查找并读取浮点数。</summary>
        public float GetFloatLoose(string nameOrId, string prop, float def)
        {
            string v, id;
            if (!TryGetLoose(nameOrId, prop, out v, out id)) return def;
            float f;
            return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : def;
        }

        /// <summary>按名称或 ID 宽松查找并读取整数。</summary>
        public int GetIntLoose(string nameOrId, string prop, int def)
        {
            string v, id;
            if (!TryGetLoose(nameOrId, prop, out v, out id)) return def;
            int i;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) ? i : def;
        }

        /// <summary>按名称或 ID 宽松查找并读取布尔值。</summary>
        public bool GetBoolLoose(string nameOrId, string prop, bool def)
        {
            string v, id;
            if (!TryGetLoose(nameOrId, prop, out v, out id)) return def;
            return ParseBool(v, def);
        }

        // ---------------- 写（供表编辑器 / 补全工具使用） ----------------

        /// <summary>写入或新增表项，可选更新备注。</summary>
        public CfgEntry Set(string id, string prop, string value, string note = null)
        {
            string key = id + "." + prop;
            CfgEntry e;
            if (_index.TryGetValue(key, out e))
            {
                e.Value = value;
                if (note != null) e.Note = note;
            }
            else
            {
                e = new CfgEntry { Id = id, Prop = prop, Value = value, Note = note };
                _items.Add(e);
                _index[key] = e;
            }
            _memo.Clear();
            return e;
        }

        /// <summary>只在不存在时写入（用于铺默认值，绝不覆盖用户已改的值）。</summary>
        public bool SetDefault(string id, string prop, string value, string note = null)
        {
            if (_index.ContainsKey(id + "." + prop)) return false;
            Set(id, prop, value, note);
            return true;
        }

        /// <summary>删掉一条键值（不存在返回 false）。保存后文件里对应的行会消失。</summary>
        public bool Remove(string id, string prop)
        {
            if (id == null || prop == null) return false;
            string key = id + "." + prop;
            CfgEntry e;
            if (!_index.TryGetValue(key, out e)) return false;
            _index.Remove(key);
            _items.Remove(e);
            _memo.Clear();
            return true;
        }

        /// <summary>追加一行原始文本（表头或注释行）。</summary>
        public void AppendRaw(string line)
        {
            _items.Add(line);
        }

        /// <summary>在文件最前面插入一段说明（多行，会按行拆开）。</summary>
        public void PrependRaw(string block)
        {
            if (string.IsNullOrEmpty(block)) return;
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            int count = lines.Length;
            while (count > 0 && lines[count - 1].Length == 0) count--;
            for (int i = 0; i < count; i++) _items.Insert(i, lines[i]);
        }

        /// <summary>文件是否已经有说明头（用来判断要不要补一段说明）。</summary>
        public bool HasDocHeader()
        {
            for (int i = 0; i < _items.Count && i < 5; i++)
            {
                var s = _items[i] as string;
                if (s == null) return false;
                if (s.StartsWith("# ====")) return true;
            }
            return false;
        }

        // ---------------- 载入 / 保存 ----------------

        /// <summary>重新从磁盘载入全部表项。</summary>
        public void Reload()
        {
            _items.Clear();
            _index.Clear();
            _memo.Clear();
            if (!File.Exists(FilePath)) return;

            string[] lines;
            try { lines = File.ReadAllLines(FilePath, Encoding.UTF8); }
            catch (Exception ex) { SafeLog("[NavalSuite] 读取配置表失败 " + FilePath + ": " + ex.Message); return; }

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                string line = raw.Trim();
                if (line.Length == 0) { _items.Add(raw); continue; }
                if (line[0] == '#' || line[0] == ';' || line.StartsWith("//")) { _items.Add(raw); continue; }
                if (line[0] == '[' && line[line.Length - 1] == ']') { _items.Add(raw); continue; }

                int eq = line.IndexOf('=');
                if (eq <= 0) { _items.Add(raw); continue; }

                string key = line.Substring(0, eq).Trim();
                string rest = line.Substring(eq + 1);

                string note = null;
                int hash = rest.IndexOf('#');
                if (hash >= 0) { note = rest.Substring(hash + 1).Trim(); rest = rest.Substring(0, hash); }

                string value = rest.Trim();
                int dot = key.LastIndexOf('.');
                if (dot <= 0 || dot == key.Length - 1) { _items.Add(raw); continue; }

                var e = new CfgEntry
                {
                    Id = key.Substring(0, dot).Trim(),
                    Prop = key.Substring(dot + 1).Trim(),
                    Value = value,
                    Note = note,
                    Line = i + 1
                };

                if (_index.ContainsKey(e.Key))
                {
                    // 重复键：保留后写的值（与旧行为一致），但把前面那条从 _items 里摘掉，
                    // 这样下次 Save 时文件会被整理干净，不会一直重复报警。
                    CfgEntry old;
                    if (_index.TryGetValue(e.Key, out old))
                    {
                        int at = _items.IndexOf(old);
                        if (at >= 0) _items.RemoveAt(at);
                    }
                    SafeLog("[NavalSuite] " + Name + ".txt 第 " + (i + 1) + " 行: 重复键 " + e.Key + "，后者覆盖前者（保存后自动整理）");
                }
                _index[e.Key] = e;
                _items.Add(e);
            }
        }

        /// <summary>把当前表项写回磁盘。</summary>
        public void Save()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _items.Count; i++)
            {
                var e = _items[i] as CfgEntry;
                if (e == null) { sb.Append((string)_items[i]).Append("\r\n"); continue; }
                sb.Append(e.Id).Append('.').Append(e.Prop).Append(" = ").Append(e.Value);
                if (!string.IsNullOrEmpty(e.Note)) sb.Append("   # ").Append(e.Note);
                sb.Append("\r\n");
            }
            try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception ex) { SafeLog("[NavalSuite] 写配置表失败 " + FilePath + ": " + ex.Message); }
        }

        private static void SafeLog(string msg)
        {
            if (Suite.Log != null) Suite.Log.LogWarning(msg);
        }
    }
}
