using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ZigAeroSpace;

namespace NavalSuite.Modules.Data
{
    /// <summary>
    /// 读取 tools\mode_fill.ps1 生成的 _wiki_defaults.txt（维基/百科众数统计）。
    /// 只有 global.wikiAutoFill = 1 时才会把众数当成"没被配置的零件的默认值"，
    /// 显式写在 weapons.txt 里的值永远优先。
    /// </summary>
    internal static class WikiDefaults
    {
        /// <summary>是否启用 Wiki 默认值。</summary>
        internal static bool Enabled;
        /// <summary>是否自动补全缺失字段。</summary>
        internal static bool AutoFill;

        private static readonly Dictionary<string, float> _vals =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> _logged = new HashSet<string>();

        /// <summary>已载入的默认值条目数。</summary>
        internal static int Count { get { return _vals.Count; } }
        /// <summary>已处理的零件数。</summary>
        internal static int PartCount;

        /// <summary>载入 Wiki 默认值表。</summary>
        internal static void Init(string tableDir)
        {
            _vals.Clear();
            _logged.Clear();
            PartCount = 0;
            Enabled = true;
            AutoFill = false;

            try
            {
                CfgTable world = Tables.Get(Tables.World);
                if (world != null)
                {
                    Enabled = world.GetBool("global", "wikiDefaults", true);
                    AutoFill = world.GetBool("global", "wikiAutoFill", false);
                }
            }
            catch (Exception ex) { Suite.Log.LogWarning("[Wiki] 读取开关失败: " + ex.Message); }

            if (!Enabled) return;

            string path = Path.Combine(tableDir, "_wiki_defaults.txt");
            if (!File.Exists(path))
            {
                Suite.Log.LogInfo("[Wiki] 未找到 _wiki_defaults.txt（可运行 navalsuite\\tools\\mode_fill.ps1 生成）");
                return;
            }

            int bad = 0;
            try
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string raw = lines[i];
                    if (raw == null) continue;

                    // 行形如： "#  asm.range_km = 50   # n=6 mode=2/6"
                    int p = 0;
                    while (p < raw.Length && (raw[p] == '#' || raw[p] == ' ' || raw[p] == '\t')) p++;
                    if (p >= raw.Length) continue;

                    string s = raw.Substring(p);
                    int hash = s.IndexOf('#');
                    if (hash >= 0) s = s.Substring(0, hash);
                    s = s.Trim();
                    if (s.Length == 0 || s[0] == '[') continue;

                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = s.Substring(0, eq).Trim();
                    string val = s.Substring(eq + 1).Trim();
                    if (key.IndexOf('.') <= 0) continue;

                    float f;
                    if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) _vals[key] = f;
                    else bad++;
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Wiki] 解析 _wiki_defaults.txt 失败: " + ex.Message);
                return;
            }

            Suite.Log.LogInfo("[Wiki] 众数默认值: " + _vals.Count + " 项" +
                              (bad > 0 ? "，无法解析 " + bad + " 项" : "") +
                              "，自动填充=" + (AutoFill ? "开" : "关"));

            LoadPartValues(tableDir);
        }

        /// <summary>读取 part_index.ps1 生成的 _part_values.txt（按型号的原始百科数值）。</summary>
        private static void LoadPartValues(string tableDir)
        {
            string path = Path.Combine(tableDir, "_part_values.txt");
            if (!File.Exists(path)) return;

            int bad = 0;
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
                    if (hash >= 0) s = s.Substring(0, hash);
                    s = s.Trim();
                    if (s.Length == 0) continue;

                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = s.Substring(0, eq).Trim();
                    string val = s.Substring(eq + 1).Trim();
                    if (!key.StartsWith("part.", StringComparison.OrdinalIgnoreCase)) continue;
                    if (key.IndexOf('.') <= 0) continue;

                    float f;
                    if (!float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) { bad++; continue; }
                    if (key.EndsWith(".__ref", StringComparison.OrdinalIgnoreCase))
                    {
                        if (f > 0f) _vals[key] = f;
                        continue;
                    }
                    _vals[key] = f;
                    PartCount++;
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Wiki] 解析 _part_values.txt 失败: " + ex.Message);
                return;
            }

            Suite.Log.LogInfo("[Wiki] 按型号匹配: " + PartCount + " 项数值" +
                              (bad > 0 ? "，无法解析 " + bad + " 项" : ""));
        }

        /// <summary>取该零件（按型号）的百科数值。</summary>
        internal static bool TryGetPart(string id, string field, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(id) || field == null) return false;
            return _vals.TryGetValue("part." + id + "." + field, out value);
        }

        /// <summary>该零件的数值是不是"按同口径参考"来的（不是同名型号）。</summary>
        internal static bool IsReference(string id)
        {
            float v;
            return !string.IsNullOrEmpty(id) && _vals.TryGetValue("part." + id + ".__ref", out v) && v > 0f;
        }

        /// <summary>优先取该型号的百科值，取不到再退到同类别的众数。</summary>
        private static bool Pick(string id, string category, string field, out float value, out bool fromModel)
        {
            fromModel = false;
            if (TryGetPart(id, field, out value) && value > 0f) { fromModel = true; return true; }
            return TryGet(category, field, out value) && value > 0f;
        }

        /// <summary>按类别与字段读取默认值。</summary>
        internal static bool TryGet(string category, string field, out float value)
        {
            value = 0f;
            if (category == null || field == null) return false;
            return _vals.TryGetValue(category + "." + field, out value);
        }

        private static void LogOnce(string id, string what)
        {
            if (id == null) return;
            if (!_logged.Add(id)) return;
            Suite.Log.LogInfo("[Wiki] " + id + " 未单独配置，" + what);
        }

        /// <summary>发射架：没在 weapons.txt 里配 missileMaxRange 时，优先用该型号的百科射程，其次用众数（km）。</summary>
        internal static void ApplyLauncher(Weapon_ASMLauncher inst, string id, bool hasExplicitRange)
        {
            if (!AutoFill || inst == null || hasExplicitRange) return;

            bool isAA = false;
            try { isAA = inst.warheadType == Weapon_ASMLauncher.WarheadType.AA; } catch { }

            float km;
            bool fromModel;
            if (!Pick(id, isAA ? "sam" : "asm", "range_km", out km, out fromModel)) return;

            inst.missileMaxRange = km;   // 该字段本身就是 km（见 UI_PartInfo 显示逻辑）
            string how = fromModel
                ? "按该型号的百科射程填 " + km.ToString("0.##", CultureInfo.InvariantCulture) + " km" +
                  (IsReference(id) ? "（同口径参考）" : "")
                : "按" + (isAA ? "防空导弹" : "反舰导弹") + "众数射程填 " + km.ToString("0.##", CultureInfo.InvariantCulture) + " km";
            LogOnce(id, how);
        }

        /// <summary>舰炮：没配 maxRange 时优先用该型号的百科射程，其次众数（km → 米）。</summary>
        internal static void ApplyTurret(Weapon_Turrent inst, string id, bool hasExplicitRange)
        {
            if (!AutoFill || inst == null || hasExplicitRange) return;

            float km;
            bool fromModel;
            if (!Pick(id, "gun", "range_km", out km, out fromModel)) return;

            GameCompat.SetTurretMaxRange(inst, km * 1000f);

            float rpm;
            bool rpmFromModel;
            if (Pick(id, "gun", "rate_rpm", out rpm, out rpmFromModel) && rpm > 0f && inst.reloadTime > 0f)
            {
                float wanted = 60f / rpm;
                if (wanted < inst.reloadTime) inst.reloadTime = wanted;
            }

            string how = fromModel
                ? "按该型号的百科射程填 " + km.ToString("0.##", CultureInfo.InvariantCulture) + " km" +
                  (IsReference(id) ? "（同口径参考）" : "")
                : "按舰炮众数射程填 " + km.ToString("0.##", CultureInfo.InvariantCulture) + " km";
            LogOnce(id, how);
        }
    }
}
