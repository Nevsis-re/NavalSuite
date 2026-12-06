using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace NavalWeaponOverrides
{
    /// <summary>按 GameObject 名称匹配并应用武器数值覆盖。</summary>
    public static class WeaponOverrideManager
    {
        /// <summary>单条武器覆盖配置，未设置的字段保持 null。</summary>
        public sealed class Entry
        {
            // ── ASM Launcher ──
            /// <summary>导弹最大速度。</summary>
            public float? MissleMaxSpeed;
            /// <summary>导弹巡航速度。</summary>
            public float? MissleJetSpeed;
            /// <summary>导弹加速度。</summary>
            public float? MissleAcceleration;
            /// <summary>导弹最大射程。</summary>
            public float? MissileMaxRange;
            /// <summary>导弹最大过载。</summary>
            public float? MaxGForce;
            /// <summary>拦截率。</summary>
            public float? InterceptionRate;
            /// <summary>伤害。</summary>
            public float? Damage;
            /// <summary>爆炸半径。</summary>
            public float? ExplosionRadius;
            /// <summary>助推分离时间。</summary>
            public float? BoosterSpiltTime;
            /// <summary>开始机动时间。</summary>
            public float? StartManeuverTime;
            /// <summary>最小射程。</summary>
            public float? MinRange;

            // ── ASM Launcher 角度 ──
            /// <summary>发射动画时长，负值表示不旋转。</summary>
            public float? AnimTime;
            /// <summary>发射动画偏航角。</summary>
            public float? AnimYaw;
            /// <summary>发射动画俯仰角。</summary>
            public float? AnimPitch;
            /// <summary>发射动画翻滚角。</summary>
            public float? AnimRoll;

            // ── Turret ──
            /// <summary>炮弹速度。</summary>
            public float? BulletSpeed;
            /// <summary>最大射程。</summary>
            public float? MaxRange;
            /// <summary>高爆伤害。</summary>
            public float? HeDamage;
            /// <summary>穿甲伤害。</summary>
            public float? ApDamage;
            /// <summary>水平散布。</summary>
            public float? SpreadX;
            /// <summary>垂直散布。</summary>
            public float? SpreadY;
            /// <summary>装填时间。</summary>
            public float? ReloadTime;
            /// <summary>炮塔旋转速度。</summary>
            public float? TraverseSpeed;
            /// <summary>俯仰范围。</summary>
            public float? VerticleTraverse;
            /// <summary>防空散布。</summary>
            public float? AaSpread;
            /// <summary>防空伤害。</summary>
            public float? AaDamage;
            /// <summary>口径。</summary>
            public float? Caliber;

            /// <summary>是否所有覆盖字段都未设置。</summary>
            public bool IsEmpty
            {
                get
                {
                    return !MissleMaxSpeed.HasValue
                        && !MissleJetSpeed.HasValue
                        && !MissleAcceleration.HasValue
                        && !MissileMaxRange.HasValue
                        && !MaxGForce.HasValue
                        && !InterceptionRate.HasValue
                        && !Damage.HasValue
                        && !ExplosionRadius.HasValue
                        && !BoosterSpiltTime.HasValue
                        && !StartManeuverTime.HasValue
                        && !AnimTime.HasValue
                        && !AnimYaw.HasValue
                        && !AnimPitch.HasValue
                        && !AnimRoll.HasValue
                        && !BulletSpeed.HasValue
                        && !MaxRange.HasValue
                        && !HeDamage.HasValue
                        && !ApDamage.HasValue
                        && !SpreadX.HasValue
                        && !SpreadY.HasValue
                        && !ReloadTime.HasValue
                        && !TraverseSpeed.HasValue
                        && !VerticleTraverse.HasValue
                        && !AaSpread.HasValue
                        && !AaDamage.HasValue
                        && !Caliber.HasValue;
                        && !MinRange.HasValue
                }
            }
        }

        private static readonly Dictionary<string, Entry> Table =
            new Dictionary<string, Entry>();
        private static readonly object TableLock = new object();

        /// <summary>覆盖表文件名。</summary>
        public const string FileName = "NavalWeaponOverrides.txt";

        private const string Template = @"# Naval Weapon Overrides
# 格式：<id>.<property> = <value>
# id：GameObject 名字里出现的子串。例如零件 ID 是 13433415，
#     gameObject.name 实际是 '13433415(Clone)'，写 '13433415' 即可。
# 匹配优先级：最长子串优先。
#
# ============================================================
# [ASM Launcher]  导弹发射器
#   missleMaxSpeed        导弹最大速度
#   missleJetSpeed        出管初速
#   missleAcceleration    加速度
#   missileMaxRange       最大射程
#   maxGForce             最大过载
#   interceptionRate      拦截率(%)  仅防空弹
#   damage                伤害
#   explosionRadius       爆炸半径
#   boosterSpiltTime      助推器分离时间
#   startManeuverTime     开始机动时间
#   animTime              发射前旋转动画时长（秒）。设为负值 = 完全不旋转。
#   animYaw               旋转终点水平角（targetFinalRotation.y）
#   animPitch             旋转终点俯仰角（targetFinalRotation.x）
#   animRoll              旋转终点滚转角（targetFinalRotation.z）
#   minRange              最小射程（米）。目标距离 < 该值时不允许发射。
#                         防空弹与反舰弹通用；0 或不写 = 不限制。
#                         例：近程弹 500，中程弹 2000，远程弹 4000。
#
# [Turret]  舰炮
#   bulletSpeed           炮口初速
#   maxRange              射程
#   heDamage              HE 伤害
#   apDamage              AP 伤害
#   spreadX / spreadY     散布
#   reloadTime            装填时间
#   traverseSpeed         水平转速
#   verticleTraverse      俯仰速度
#   aaSpread              防空弹散布
#   aaDamage              防空弹伤害
#   caliber               口径
# ============================================================
# 示例（去掉 # 生效）：
# 13433415.missleMaxSpeed = 500
# 13433415.missileMaxRange = 8000
# 13433415.interceptionRate = 60
# 932.animTime = -1
# 932.animYaw  = 0
";

        /// <summary>配置文件的完整路径。</summary>
        public static string ConfigPath
        {
            get { return Path.Combine(Paths.ConfigPath, FileName); }
        }

        /// <summary>读取覆盖表，文件不存在时写出模板。</summary>
        public static void Load()
        {
            lock (TableLock)
            {
                Table.Clear();
                string path = ConfigPath;

                if (!File.Exists(path))
                {
                    try
                    {
                        File.WriteAllText(path, Template, new UTF8Encoding(false));
                        Plugin.Log.LogInfo($"[WeaponOverride] Template written: {path}");
                    }
                    catch (System.Exception ex)
                    {
                        Plugin.Log.LogError($"[WeaponOverride] Write failed: {ex}");
                    }
                    return;
                }

                string[] lines;
                try
                {
                    lines = File.ReadAllLines(path);
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogError($"[WeaponOverride] Read failed: {ex}");
                    return;
                }

                int parsed = 0, skipped = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    int eq = line.IndexOf('=');
                    if (eq < 0) { skipped++; continue; }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int dot = key.LastIndexOf('.');
                    if (dot <= 0) { skipped++; continue; }

                    string id = key.Substring(0, dot).Trim();
                    string prop = key.Substring(dot + 1).Trim();

                    if (!float.TryParse(val,
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out float v))
                    {
                        Plugin.Log.LogWarning(
                            $"[WeaponOverride] Line {i + 1}: cannot parse '{val}'");
                        skipped++;
                        continue;
                    }

                    if (!Table.TryGetValue(id, out var e))
                    {
                        e = new Entry();
                        Table[id] = e;
                    }
                    ApplyProp(e, prop, v, i + 1);
                    parsed++;
                }

                Plugin.Log.LogInfo(
                    $"[WeaponOverride] Loaded ids={Table.Count} entries={parsed} skipped={skipped}");
            }
        }

        private static void ApplyProp(Entry e, string prop, float v, int lineNo)
        {
            switch (prop)
            {
                // ASM 数值
                case "missleMaxSpeed":     e.MissleMaxSpeed = v; break;
                case "missleJetSpeed":     e.MissleJetSpeed = v; break;
                case "missleAcceleration": e.MissleAcceleration = v; break;
                case "missileMaxRange":    e.MissileMaxRange = v; break;
                case "maxGForce":          e.MaxGForce = v; break;
                case "interceptionRate":   e.InterceptionRate = v; break;
                case "damage":             e.Damage = v; break;
                case "explosionRadius":    e.ExplosionRadius = v; break;
                case "boosterSpiltTime":   e.BoosterSpiltTime = v; break;
                case "startManeuverTime":  e.StartManeuverTime = v; break;
                case "minRange": e.MinRange = v; break;

                // ASM 角度
                case "animTime":           e.AnimTime = v; break;
                case "animYaw":            e.AnimYaw = v; break;
                case "animPitch":          e.AnimPitch = v; break;
                case "animRoll":           e.AnimRoll = v; break;

                // Turret
                case "bulletSpeed":        e.BulletSpeed = v; break;
                case "maxRange":           e.MaxRange = v; break;
                case "heDamage":           e.HeDamage = v; break;
                case "apDamage":           e.ApDamage = v; break;
                case "spreadX":            e.SpreadX = v; break;
                case "spreadY":            e.SpreadY = v; break;
                case "reloadTime":         e.ReloadTime = v; break;
                case "traverseSpeed":      e.TraverseSpeed = v; break;
                case "verticleTraverse":   e.VerticleTraverse = v; break;
                case "aaSpread":           e.AaSpread = v; break;
                case "aaDamage":           e.AaDamage = v; break;
                case "caliber":            e.Caliber = v; break;

                default:
                    Plugin.Log.LogWarning(
                        $"[WeaponOverride] Line {lineNo}: unknown property '{prop}'");
                    break;
            }
        }

        /// <summary>按精确名称或最长子串匹配覆盖项。</summary>
        public static Entry FindMatch(GameObject go)
        {
            if (go == null) return null;
            string name = go.name;

            lock (TableLock)
            {
                if (Table.Count == 0) return null;

                // 精确匹配
                if (Table.TryGetValue(name, out var exact)) return exact;

                // 最长子串优先
                string bestKey = null;
                foreach (var kv in Table)
                {
                    if (kv.Key.Length == 0) continue;
                    if (!name.Contains(kv.Key)) continue;
                    if (bestKey == null || kv.Key.Length > bestKey.Length)
                        bestKey = kv.Key;
                }
                return bestKey != null ? Table[bestKey] : null;
            }
        }
    }
}