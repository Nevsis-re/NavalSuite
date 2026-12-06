using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using NavalSuite.Modules.Data;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 从「游戏原本的飞机配置」里提取各种弹药（m12554）。
    ///
    /// 做法（纯插件侧，不改游戏源码）：
    ///   1) 从 `_part_defaults.txt` 里读出所有带 aircraftType 的原版零件 ID（这份文件本来就是
    ///      从原版零件导出的，等于「游戏原本的飞机清单」）；
    ///   2) 逐架 `Mod_Manager.LoadPart(false, id, "")` 拿预制体，读 `Aircraft_Rts.airWeapons`
    ///      （B 的炸弹 / TB 的鱼雷 / DB 的炸弹，挂点顺序就是原版挂点顺序）；
    ///   3) 按「类型 + 名称 + 数值」去重，生成 `ammo.va.bomb.N` / `ammo.va.torp.N` 这类
    ///      弹药条目写进 ammo.txt（SetDefault，不覆盖玩家改过的值）；
    ///   4) 同时把每架飞机的每个挂点写成 `<飞机ID>.hardpoint.<n> = ammo.va.*`
    ///      写进 loadouts.txt（同样是 SetDefault），等于「原版挂载」被完整保留，
    ///      玩家之后在挂载编辑器里改哪个挂点都只是覆盖这一行。
    ///
    /// 这样弹药目录里就出现了原版所有炸弹/鱼雷，其他同国家/同机种的飞机也能直接选它们挂。
    /// 分帧执行（每次 Tick 处理 4 架），避免开场卡顿。
    /// </summary>
    internal static class VanillaAmmo
    {
        /// <summary>原版弹药是否已提取完成。</summary>
        internal static bool Done { get; private set; }

        private static bool _started;
        private static List<string> _ids;
        private static int _cursor;
        private static int _defCount;
        private static int _loadoutCount;
        private static string _signature;
        private const string MarkerFile = "_vanilla_ammo_done.txt";

        private static readonly Dictionary<string, string> _bySignature =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, int> _seq =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>分帧提取原版飞机弹药。</summary>
        internal static void Tick()
        {
            try
            {
                if (Done) return;
                if (Mod_Manager.instance == null) return;
                if (!AmmoCatalog.Ready) return;

                if (!_started)
                {
                    _started = true;
                    _ids = CollectVanillaAircraftIds();
                    _cursor = 0;
                    _signature = SignatureFromIds(_ids);
                    // 已经提取过（同一份原版零件清单 + 同样的飞机数）→ 直接跳过，避免每次开场都 LoadPart 188 架（m14572）
                    if (File.Exists(MarkerPath()) && ReadMarker() == _signature)
                    {
                        Done = true;
                        Suite.Log.LogInfo("[Ammo] 原版弹药已提取过（" + (_ids == null ? 0 : _ids.Count) +
                                          " 架），本次启动跳过重复扫描；要强制重扫请删 " + MarkerFile);
                        return;
                    }
                    Suite.Log.LogInfo("[Ammo] 准备从原版飞机配置提取弹药：" + (_ids == null ? 0 : _ids.Count) + " 架飞机");
                }

                int budget = 4;
                while (_cursor < _ids.Count && budget-- > 0)
                {
                    ExtractOne(_ids[_cursor]);
                    _cursor++;
                }

                if (_cursor >= _ids.Count) Finish();
            }
            catch (Exception e)
            {
                Done = true;
                Suite.Log.LogWarning("[Ammo] 原版弹药提取中断: " + e.Message);
            }
        }

        // =================================================================
        // 收集飞机 ID
        // =================================================================

        private static string MarkerPath()
        {
            string dir = Tables.Dir;
            if (string.IsNullOrEmpty(dir)) return null;
            return Path.Combine(dir, MarkerFile);
        }

        private static string SignatureFromIds(List<string> ids)
        {
            try
            {
                string path = PartDefaults.PathOf(Tables.Dir);
                string stamp = "none";
                if (File.Exists(path))
                {
                    var fi = new FileInfo(path);
                    stamp = fi.Length.ToString() + "@" + fi.LastWriteTimeUtc.Ticks.ToString();
                }
                return "v1|" + (ids == null ? 0 : ids.Count) + "|" + stamp;
            }
            catch (Exception) { return null; }
        }

        private static string ReadMarker()
        {
            try
            {
                string p = MarkerPath();
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) return null;
                return File.ReadAllText(p).Trim();
            }
            catch (Exception) { return null; }
        }

        private static void WriteMarker()
        {
            try
            {
                string p = MarkerPath();
                if (string.IsNullOrEmpty(p)) return;
                File.WriteAllText(p, (_signature ?? "unknown") + "\r\n");
            }
            catch (Exception) { }
        }
        private static List<string> CollectVanillaAircraftIds()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = PartDefaults.PathOf(Tables.Dir);
                if (!File.Exists(path))
                {
                    Suite.Log.LogWarning("[Ammo] 没找到 " + path + "，无法提取原版弹药（装个模组或进一次游戏让它导出后再试）");
                    return list;
                }

                foreach (string line in File.ReadAllLines(path))
                {
                    string s = line.Trim();
                    if (s.Length == 0 || s[0] == '#') continue;
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = s.Substring(0, eq).Trim();      // part.<id>.<field>
                    string val = s.Substring(eq + 1).Trim();
                    if (val.Length == 0) continue;

                    string[] seg = key.Split('.');
                    if (seg.Length != 3) continue;
                    if (!seg[0].Equals("part", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seg[2].Equals("aircraftType", StringComparison.OrdinalIgnoreCase)) continue;
                    if (val.Equals("None", StringComparison.OrdinalIgnoreCase)) continue;

                    string id = seg[1];
                    if (id.Length == 0) continue;
                    int num;
                    if (!int.TryParse(id, out num)) continue;
                    if (seen.Add(id)) list.Add(id);
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[Ammo] 读取原版飞机清单失败: " + e.Message);
            }

            list.Sort((a, b) =>
            {
                int x, y;
                int.TryParse(a, out x);
                int.TryParse(b, out y);
                return x.CompareTo(y);
            });
            return list;
        }

        // =================================================================
        // 单架提取
        // =================================================================

        private static void ExtractOne(string id)
        {
            try
            {
                GameObject prefab = Mod_Manager.instance.LoadPart(false, id, "");
                if (prefab == null) return;

                Aircraft_Rts ac = prefab.GetComponent<Aircraft_Rts>();
                if (ac == null) ac = prefab.GetComponentInChildren<Aircraft_Rts>(true);
                if (ac == null || ac.airWeapons == null) return;

                for (int i = 0; i < ac.airWeapons.Length; i++)
                {
                    AirWeapon w = ac.airWeapons[i];
                    if (w == null) continue;
                    if (w is AirWeapon_MachineGun) continue; // 机枪不作为可选挂载（原版战斗机专属）

                    string ammoId = EnsureDef(w);
                    if (string.IsNullOrEmpty(ammoId)) continue;

                    bool changed = AmmoCatalog.SetLoadoutDefault(id, "hardpoint." + i, ammoId,
                        "原版挂载（从游戏配置提取；可在此改，改了就是自定义挂载）");
                    if (changed) _loadoutCount++;
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[Ammo] 提取飞机 " + id + " 的挂载失败: " + e.Message);
            }
        }

        private static string EnsureDef(AirWeapon w)
        {
            string kind;
            string name;
            string sig;
            var props = new List<KeyValuePair<string, string>>();

            AirWeapon_Bomb bomb = w as AirWeapon_Bomb;
            if (bomb != null)
            {
                GameCompat.RocketInfo rocket = GameCompat.GetRocket(bomb);
                bool isRocket = rocket != null && rocket.AttackRange > 0f && !rocket.IsMissile;
                bool isMissile = rocket != null && rocket.IsMissile;
                kind = isMissile ? "missile" : (isRocket ? "rocket" : "bomb");
                name = string.IsNullOrEmpty(bomb.bombName) ? kind : bomb.bombName;
                sig = kind + "|" + name + "|" + bomb.damage + "|" + bomb.penetration + "|" +
                      (int)bomb.bulletType + "|" + bomb.count;
                props.Add(new KeyValuePair<string, string>("kind", kind));
                props.Add(new KeyValuePair<string, string>("name", name));
                props.Add(new KeyValuePair<string, string>("damage", bomb.damage.ToString("0.###")));
                props.Add(new KeyValuePair<string, string>("penetration", bomb.penetration.ToString("0.###")));
                props.Add(new KeyValuePair<string, string>("bulletType", bomb.bulletType.ToString()));
                props.Add(new KeyValuePair<string, string>("count", Mathf.Max(1, bomb.count).ToString()));
                if (isRocket || isMissile)
                {
                    props.Add(new KeyValuePair<string, string>("attackRange",
                        (rocket.AttackRange * Game.DISTANCE_RATIO).ToString("0.###")));
                    props.Add(new KeyValuePair<string, string>("salvo", Mathf.Max(1, rocket.Salvo).ToString()));
                    if (rocket.RocketSpeed > 0f)
                        props.Add(new KeyValuePair<string, string>("speed", rocket.RocketSpeed.ToString("0.###")));
                }
            }
            else
            {
                AirWeapon_Torpedo torp = w as AirWeapon_Torpedo;
                if (torp != null)
                {
                    kind = "torpedo";
                    name = string.IsNullOrEmpty(torp.torpedoName) ? "航空鱼雷" : torp.torpedoName;
                    sig = kind + "|" + name + "|" + torp.damage + "|" + torp.speed + "|" +
                          torp.caliber + "|" + torp.range + "|" + torp.height;
                    props.Add(new KeyValuePair<string, string>("kind", kind));
                    props.Add(new KeyValuePair<string, string>("name", name));
                    props.Add(new KeyValuePair<string, string>("damage", torp.damage.ToString("0.###")));
                    props.Add(new KeyValuePair<string, string>("speed", torp.speed.ToString("0.###")));
                    props.Add(new KeyValuePair<string, string>("caliber", torp.caliber.ToString("0.###")));
                    props.Add(new KeyValuePair<string, string>("range",
                        (torp.range * Game.DISTANCE_RATIO).ToString("0.###")));
                    props.Add(new KeyValuePair<string, string>("height",
                        (torp.height * Game.DISTANCE_RATIO).ToString("0.###")));
                }
                else
                {
                    return null;
                }
            }

            string existing;
            if (_bySignature.TryGetValue(sig, out existing)) return existing;

            string prefix = kind == "torpedo" ? "va.torp." : (kind == "missile" ? "va.msl." : (kind == "rocket" ? "va.rocket." : "va.bomb."));
            int n;
            _seq.TryGetValue(prefix, out n);
            n++;
            _seq[prefix] = n;

            string shortId = prefix + n;
            string id = "ammo." + shortId;

            bool changed = false;
            for (int i = 0; i < props.Count; i++)
            {
                changed |= AmmoCatalog.SetAmmoDefault(id, props[i].Key, props[i].Value,
                    "从原版飞机配置提取（" + kind + "）");
            }
            if (changed) _defCount++;

            _bySignature[sig] = id;
            return id;
        }

        private static void Finish()
        {
            Done = true;
            try
            {
                AmmoCatalog.SaveTables();
                AmmoCatalog.RebuildAfterExtract();
                WriteMarker();
                Suite.Log.LogInfo("[Ammo] 已从原版飞机配置提取 " + _bySignature.Count + " 种弹药、" +
                                  _loadoutCount + " 个默认挂点（写进 ammo.txt / loadouts.txt，只补缺不覆盖；" +
                                  "新条目 " + _defCount + " 条）");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[Ammo] 保存原版弹药提取结果失败: " + e.Message);
            }
        }
    }
}
