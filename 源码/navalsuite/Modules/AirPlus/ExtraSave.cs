using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 额外存档：把「本舰每架飞机的挂载」和「本舰用到的插件零件」写到原生 .sav 旁边，
    /// 并在原生存档的 &lt;ship&gt; 里塞一个只给我们读的 &lt;navalsuite&gt; 标记（原版读档只认
    /// part / squadron，会忽略这个元素）。
    ///
    ///   * 保存舰船时：写 &lt;舰名&gt;.navalsuite.xml，并把标记塞进原生 XML
    ///   * 读取舰船时：看到标记才去加载额外存档，按飞机实例恢复挂载
    ///
    /// 额外存档不改变原版存档的语义；原版客户端拿走 .sav 仍然能正常读（只是没有挂载）。
    /// </summary>
    internal static class ExtraSave
    {
        /// <summary>存档中的插件标记名。</summary>
        internal const string MarkerName = "navalsuite";
        /// <summary>额外存档格式版本。</summary>
        internal const int Version = 1;
        private const string LogTag = "[额外存档] ";
        private const string ExtraSuffix = ".navalsuite.xml";

        private static readonly ConditionalWeakTable<Aircraft_Rts, Dictionary<int, string>> _inst =
            new ConditionalWeakTable<Aircraft_Rts, Dictionary<int, string>>();

        private static readonly List<Aircraft_Rts> _planes = new List<Aircraft_Rts>();
        private static string _lastLoaded;

        /// <summary>计算存档对应的额外文件路径。</summary>
        internal static string ExtraPathOf(string savePath)
        {
            if (string.IsNullOrEmpty(savePath)) return null;
            string dir = Path.GetDirectoryName(savePath);
            string name = Path.GetFileNameWithoutExtension(savePath);
            return Path.Combine(dir ?? "", name + ExtraSuffix);
        }

        /// <summary>读取飞机的挂载映射。</summary>
        internal static Dictionary<int, string> LoadoutOf(Aircraft_Rts ac)
        {
            if (ac == null) return null;
            Dictionary<int, string> map;
            if (_inst.TryGetValue(ac, out map)) return map;
            map = new Dictionary<int, string>();
            // 初始值用全局 loadouts.txt（只作为显示/起点，真正生效以本舰存档为准）
            try
            {
                string id = AircraftTypeConfig.IdOf(ac);
                if (!string.IsNullOrEmpty(id))
                {
                    Dictionary<int, string> g = AmmoCatalog.GetMappings(id);
                    if (g != null)
                    {
                        foreach (KeyValuePair<int, string> kv in g) map[kv.Key] = kv.Value;
                    }
                }
            }
            catch (Exception) { }
            _inst.AddOrUpdate(ac, map);
            return map;
        }

        /// <summary>设置某架飞机某挂点的弹药；null/空 = 不配置。立即生效到该实例。</summary>
        internal static void SetSlot(Aircraft_Rts ac, int slot, string ammoId)
        {
            if (ac == null || slot < 0) return;
            Dictionary<int, string> map = LoadoutOf(ac);
            if (string.IsNullOrEmpty(ammoId)) map.Remove(slot);
            else map[slot] = ammoId;
            try { if (map.Count > 0) AmmoCatalog.ApplyMap(ac, map); }
            catch (Exception ex) { Suite.Log.LogWarning(LogTag + "应用挂载失败: " + ex.Message); }
        }

        /// <summary>判断飞机是否有已保存的挂载。</summary>
        internal static bool HasStored(Aircraft_Rts ac)
        {
            if (ac == null) return false;
            Dictionary<int, string> map;
            return _inst.TryGetValue(ac, out map) && map != null && map.Count > 0;
        }

        /// <summary>把已保存的挂载应用到飞机。</summary>
        internal static bool ApplyStored(Aircraft_Rts ac)
        {
            if (ac == null) return false;
            Dictionary<int, string> map;
            if (!_inst.TryGetValue(ac, out map) || map == null || map.Count == 0) return false;
            try
            {
                AmmoCatalog.ApplyMap(ac, map);
                return true;
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "恢复挂载失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 战斗读档时把原生存档 &lt;part&gt; 里的机种/挂载写回实例（m15817）。
        /// map 为 null 表示这架飞机只改过机种。
        /// </summary>
        internal static void StoreForInstance(Aircraft_Rts ac, Dictionary<int, string> map, string typeName)
        {
            if (ac == null) return;
            if (map != null && map.Count > 0)
            {
                _inst.Remove(ac);
                _inst.AddOrUpdate(ac, map);
            }
            if (!string.IsNullOrEmpty(typeName)) SetType(ac, typeName);
            ApplyStored(ac);
        }

        // ================= 机种覆盖（挂载编辑器里改飞机类型，m14572） =================

        private sealed class TypeHolder { internal string Name; }

        private static readonly ConditionalWeakTable<Aircraft_Rts, TypeHolder> _types =
            new ConditionalWeakTable<Aircraft_Rts, TypeHolder>();

        /// <summary>全部机种。</summary>
        internal static readonly Aircraft_Rts.AircraftType[] AllTypes = new Aircraft_Rts.AircraftType[]
        {
            Aircraft_Rts.AircraftType.Fighter,
            Aircraft_Rts.AircraftType.Bomber,
            Aircraft_Rts.AircraftType.DiveBomber,
            Aircraft_Rts.AircraftType.TorpedoBomber,
            Aircraft_Rts.AircraftType.Reconnaissance,
            Aircraft_Rts.AircraftType.AirDemonstration
        };

        /// <summary>本舰这架飞机被挂载编辑器改过的机种名（null = 用原版）。</summary>
        internal static string TypeOf(Aircraft_Rts ac)
        {
            if (ac == null) return null;
            TypeHolder h;
            return _types.TryGetValue(ac, out h) ? h.Name : null;
        }

        /// <summary>取飞机实际生效的机种。</summary>
        internal static Aircraft_Rts.AircraftType EffectiveType(Aircraft_Rts ac)
        {
            if (ac == null) return Aircraft_Rts.AircraftType.Fighter;
            string t = TypeOf(ac);
            if (!string.IsNullOrEmpty(t))
            {
                Aircraft_Rts.AircraftType parsed;
                if (Enum.TryParse<Aircraft_Rts.AircraftType>(t, true, out parsed)) return parsed;
            }
            try { return ac.aircraftType; }
            catch (Exception) { return Aircraft_Rts.AircraftType.Fighter; }
        }

        /// <summary>取机种简称。</summary>
        internal static string TypeShortName(Aircraft_Rts ac)
        {
            switch (EffectiveType(ac))
            {
                case Aircraft_Rts.AircraftType.Bomber: return "B";
                case Aircraft_Rts.AircraftType.DiveBomber: return "DB";
                case Aircraft_Rts.AircraftType.TorpedoBomber: return "TB";
                case Aircraft_Rts.AircraftType.Fighter: return "F";
                case Aircraft_Rts.AircraftType.Reconnaissance: return "R";
                case Aircraft_Rts.AircraftType.AirDemonstration: return "DM";
                default: return "?";
            }
        }

        /// <summary>设置飞机机种。</summary>
        internal static void SetType(Aircraft_Rts ac, string typeName)
        {
            if (ac == null) return;
            Aircraft_Rts.AircraftType parsed;
            if (string.IsNullOrEmpty(typeName) || !Enum.TryParse<Aircraft_Rts.AircraftType>(typeName, true, out parsed))
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "机种名无效：" + typeName);
                return;
            }
            string old = TypeOf(ac);
            TypeHolder h;
            if (_types.TryGetValue(ac, out h)) h.Name = typeName;
            else _types.Add(ac, new TypeHolder { Name = typeName });
            try { ac.aircraftType = parsed; }
            catch (Exception ex) { if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "改机种失败: " + ex.Message); }
            if (Suite.Log != null)
                Suite.Log.LogInfo(LogTag + "飞机 #" + SafeIndex(ac) + " 机种 " + (old ?? "(原版)") + " → " + typeName);
            // 只改这架飞机的机种字段：中队机种由 DockSquadron 决定，下次打开机库/编队面板会按新类型显示
        }

        /// <summary>
        /// 把已记录的机种覆盖重新写回 ac.aircraftType（m16435）。
        /// 读档/初始化过程中原版代码会按 prefab 原始类型重新赋值，覆盖会丢；在
        /// 「按机种过滤飞机」的节点之前调一次，过滤看到的就是玩家配置的机种。
        /// </summary>
        internal static void ReapplyType(Aircraft_Rts ac)
        {
            if (ac == null) return;
            string t = TypeOf(ac);
            if (string.IsNullOrEmpty(t)) return;
            Aircraft_Rts.AircraftType parsed;
            if (!Enum.TryParse<Aircraft_Rts.AircraftType>(t, true, out parsed)) return;
            try
            {
                if (ac.aircraftType != parsed) ac.aircraftType = parsed;
            }
            catch (Exception) { }
        }

        /// <summary>当前舰船里的飞机（含机库里未放出的），按 aircraftIndex 排序。</summary>
        internal static List<Aircraft_Rts> PlanesOf(Builder_Camera bc)
        {
            _planes.Clear();
            if (bc == null || bc.parent == null) return _planes;
            try
            {
                Aircraft_Rts[] arr = bc.parent.GetComponentsInChildren<Aircraft_Rts>(true);
                for (int i = 0; i < arr.Length; i++) if (arr[i] != null) _planes.Add(arr[i]);
                _planes.Sort(delegate (Aircraft_Rts a, Aircraft_Rts b)
                {
                    int ia = SafeIndex(a), ib = SafeIndex(b);
                    if (ia != ib) return ia.CompareTo(ib);
                    return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "扫描本舰飞机失败: " + ex.Message);
            }
            return _planes;
        }

        private static int SafeIndex(Aircraft_Rts ac)
        {
            try { return ac.aircraftIndex; } catch (Exception) { return 9999; }
        }

        // ================= 保存 =================

        /// <summary>保存舰船并写入额外存档标记。</summary>
        internal static void SaveAndMark(Builder_Camera bc, string savePath)
        {
            if (bc == null || string.IsNullOrEmpty(savePath)) return;
            WriteExtra(bc, savePath);
            InjectMarker(savePath);
        }

        /// <summary>为当前舰船保存额外存档。</summary>
        internal static void SaveForCurrentShip(Builder_Camera bc)
        {
            if (bc == null) return;
            try
            {
                string folder = Game.shipFolder;
                string name = Game.shipName;
                if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(name))
                {
                    Suite.Log.LogWarning(LogTag + "当前舰船还没有保存过（Game.shipFolder/shipName 为空），先保存一次舰船");
                    return;
                }
                string path = Path.Combine(folder, name + ".sav");
                SaveAndMark(bc, path);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "写入额外存档失败: " + ex);
            }
        }

        private static void WriteExtra(Builder_Camera bc, string savePath)
        {
            try
            {
                string extra = ExtraPathOf(savePath);
                List<Aircraft_Rts> planes = PlanesOf(bc);
                XmlDocument doc = new XmlDocument();
                XmlElement root = doc.CreateElement(MarkerName);
                root.SetAttribute("version", Version.ToString(CultureInfo.InvariantCulture));
                root.SetAttribute("ship", Game.shipName ?? "");
                root.SetAttribute("saved", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

                XmlElement parts = doc.CreateElement("pluginParts");
                Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                PartAttribute[] attrs = bc.parent.GetComponentsInChildren<PartAttribute>(true);
                for (int i = 0; i < attrs.Length; i++)
                {
                    string pid = SafeId(attrs[i]);
                    if (!IsPluginPart(pid) || seen.ContainsKey(pid)) continue;
                    seen[pid] = true;
                    XmlElement p = doc.CreateElement("part");
                    p.SetAttribute("id", pid);
                    p.SetAttribute("name", DisplayName(pid));
                    string baseId = TryCfg(Tables.Aircraft, pid, "basePartId");
                    if (string.IsNullOrEmpty(baseId) && attrs[i] != null) baseId = attrs[i].basePartId;
                    if (!string.IsNullOrEmpty(baseId)) p.SetAttribute("base", baseId);
                    string cloneOf = TryCfg(Tables.Aircraft, pid, "cloneOf");
                    if (string.IsNullOrEmpty(cloneOf)) cloneOf = TryCfg(Tables.Aircraft, pid, "cloneFrom");
                    if (!string.IsNullOrEmpty(cloneOf)) p.SetAttribute("cloneOf", cloneOf);
                    string visual = TryCfg(Tables.Aircraft, pid, "visualId");
                    if (string.IsNullOrEmpty(visual)) visual = TryCfg(Tables.Aircraft, pid, "visualOf");
                    if (!string.IsNullOrEmpty(visual)) p.SetAttribute("visual", visual);
                    string type = TryCfg(Tables.Aircraft, pid, "aircraftType");
                    if (!string.IsNullOrEmpty(type)) p.SetAttribute("aircraftType", type);
                    parts.AppendChild(p);
                }

                XmlElement air = doc.CreateElement("aircraft");
                for (int i = 0; i < planes.Count; i++)
                {
                    Aircraft_Rts ac = planes[i];
                    if (ac == null) continue;
                    XmlElement plane = doc.CreateElement("plane");
                    plane.SetAttribute("index", SafeIndex(ac).ToString(CultureInfo.InvariantCulture));
                    string id = SafeId(ac.GetComponent<PartAttribute>());
                    if (string.IsNullOrEmpty(id)) id = ac.name;
                    plane.SetAttribute("id", id ?? "");
                    string typeOverride = TypeOf(ac);
                    if (!string.IsNullOrEmpty(typeOverride)) plane.SetAttribute("type", typeOverride);
                    Dictionary<int, string> map = LoadoutOf(ac);
                    if (map != null)
                    {
                        foreach (KeyValuePair<int, string> kv in map)
                        {
                            if (string.IsNullOrEmpty(kv.Value)) continue;
                            XmlElement hp = doc.CreateElement("hardpoint");
                            hp.SetAttribute("n", kv.Key.ToString(CultureInfo.InvariantCulture));
                            hp.SetAttribute("ammo", kv.Value);
                            plane.AppendChild(hp);
                        }
                    }
                    air.AppendChild(plane);
                }

                root.AppendChild(parts);
                root.AppendChild(air);
                // 彩模等其它模块的数据：通过 Core 的扩展槽回调（本 dll 不引用船坞 dll）
                NavalSuite.ExtraSaveExtensions.WriteAll(doc, root, extra);
                doc.AppendChild(root);
                string dir = Path.GetDirectoryName(extra);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                doc.Save(extra);
                Suite.Log.LogInfo(LogTag + "已写入 " + Path.GetFileName(extra) + "：" + air.ChildNodes.Count + " 架飞机、" +
                                  parts.ChildNodes.Count + " 个插件零件");
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "写额外存档失败: " + ex);
            }
        }

        private static void InjectMarker(string savePath)
        {
            try
            {
                if (!File.Exists(savePath)) return;
                XmlDocument doc = new XmlDocument();
                doc.Load(savePath);
                XmlNode root = doc.SelectSingleNode("root");
                if (root == null) return;
                XmlElement ship = null;
                foreach (XmlNode n in root.ChildNodes)
                {
                    XmlElement e = n as XmlElement;
                    if (e != null && e.Name == "ship") { ship = e; break; }
                }
                if (ship == null) return;

                XmlElement marker = null;
                foreach (XmlNode n in ship.ChildNodes)
                {
                    XmlElement e = n as XmlElement;
                    if (e != null && e.Name == MarkerName) { marker = e; break; }
                }
                if (marker == null)
                {
                    marker = doc.CreateElement(MarkerName);
                    ship.AppendChild(marker);
                }
                marker.SetAttribute("version", Version.ToString(CultureInfo.InvariantCulture));
                marker.SetAttribute("extra", Path.GetFileName(ExtraPathOf(savePath)));
                marker.SetAttribute("plugin", "suilt.NavalSuite");
                // 原版读档只处理 part / squadron，其它元素会被忽略；我们用它确认「是否引导额外存档」。
                doc.Save(savePath);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "写存档标记失败: " + ex.Message);
            }
        }

        /// <summary>判断存档是否带插件标记。</summary>
        internal static bool HasMarker(string savePath)
        {
            try
            {
                if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath)) return false;
                XmlDocument doc = new XmlDocument();
                doc.Load(savePath);
                XmlNode root = doc.SelectSingleNode("root/ship/" + MarkerName);
                return root != null;
            }
            catch (Exception) { return false; }
        }

        // ================= 读取 =================

        /// <summary>读档后恢复额外存档数据。</summary>
        internal static void OnLoaded(Builder_Camera bc, string savePath)
        {
            if (bc == null || string.IsNullOrEmpty(savePath)) return;
            try
            {
                string extra = ExtraPathOf(savePath);
                bool marked = HasMarker(savePath);
                if (!marked && !File.Exists(extra))
                {
                    // 老存档：没有任何插件数据，保持原版行为
                    return;
                }
                if (!File.Exists(extra))
                {
                    Suite.Log.LogWarning(LogTag + "原生存档带标记，但找不到 " + Path.GetFileName(extra) + "（挂载按 loadouts.txt 默认值）");
                    return;
                }
                ApplyExtra(bc, extra);
                _lastLoaded = savePath;
                ReprocessDockSquadrons();
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "读取额外存档失败: " + ex.Message);
            }
        }

        private static void ApplyExtra(Builder_Camera bc, string extraPath)
        {
            XmlDocument doc = new XmlDocument();
            doc.Load(extraPath);
            XmlNode root = doc.SelectSingleNode(MarkerName);
            if (root == null) return;
            XmlNode air = root.SelectSingleNode("aircraft");
            if (air == null)
            {
                // 没有飞机挂载记录也要恢复彩模（m13719）
                NavalSuite.ExtraSaveExtensions.ReadAll(bc, extraPath, root);
                return;
            }

            List<Aircraft_Rts> planes = PlanesOf(bc);
            int applied = 0, missing = 0;
            foreach (XmlNode n in air.ChildNodes)
            {
                XmlElement plane = n as XmlElement;
                if (plane == null || plane.Name != "plane") continue;
                string id = plane.GetAttribute("id");
                int index = ParseInt(plane.GetAttribute("index"), -1);
                Aircraft_Rts ac = FindPlane(planes, id, index);
                if (ac == null) { missing++; continue; }
                string typeOverride = plane.GetAttribute("type");
                if (!string.IsNullOrEmpty(typeOverride)) SetType(ac, typeOverride);

                Dictionary<int, string> map = new Dictionary<int, string>();
                foreach (XmlNode hn in plane.ChildNodes)
                {
                    XmlElement hp = hn as XmlElement;
                    if (hp == null || hp.Name != "hardpoint") continue;
                    int slot = ParseInt(hp.GetAttribute("n"), -1);
                    string ammo = hp.GetAttribute("ammo");
                    if (slot < 0 || string.IsNullOrEmpty(ammo)) continue;
                    map[slot] = ammo;
                }
                try
                {
                    _inst.Remove(ac);
                    _inst.AddOrUpdate(ac, map);
                    if (map.Count > 0) AmmoCatalog.ApplyMap(ac, map);
                    applied++;
                }
                catch (Exception ex)
                {
                    Suite.Log.LogWarning(LogTag + "恢复 " + id + " 挂载失败: " + ex.Message);
                }
            }
            Suite.Log.LogInfo(LogTag + "已按额外存档恢复挂载：" + applied + " 架" + (missing > 0 ? "，另有 " + missing + " 架找不到对应飞机" : ""));
            // 彩模：额外存档里有 <coloredModel> 就重新导入显示（m13719）
            NavalSuite.ExtraSaveExtensions.ReadAll(bc, extraPath, root);
        }

        /// <summary>
        /// 老存档（&lt;part&gt; 里没写 navalsuite.planeType）走这条兜底：机种要等本类的 LoadShip Postfix
        /// 才从额外存档恢复，此时原版 FinishedLoadSquadrons 已经用原始类型把飞机踢出中队了。
        /// 这里按「应载数量 &gt; 当前数量」找出被踢过的中队，清空后重新过滤一遍（m16435）。
        /// </summary>
        private static void ReprocessDockSquadrons()
        {
            try
            {
                UI_SquadronPanel panel = UI_SquadronPanel.Instance;
                if (panel == null || panel.dockSquadronList == null || panel.dockSquadronList.Count == 0) return;

                Builder_Camera bc = Builder_Camera.instance;
                Transform root = panel.ship;
                if (root == null && bc != null) root = bc.parent;
                if (root == null) return;

                List<Aircraft_Rts> list = new List<Aircraft_Rts>();
                for (int i = 0; i < root.childCount; i++)
                {
                    Aircraft_Rts ac = root.GetChild(i).GetComponent<Aircraft_Rts>();
                    if (ac != null) list.Add(ac);
                }
                if (list.Count == 0) return;

                int repaired = 0;
                for (int i = 0; i < panel.dockSquadronList.Count; i++)
                {
                    DockSquadron sq = panel.dockSquadronList[i];
                    if (sq == null || sq.loadAircraftIndex == null || sq.loadAircraftIndex.Length == 0) continue;
                    int have = sq.aircraftList != null ? sq.aircraftList.Count : 0;
                    if (have >= sq.loadAircraftIndex.Length) continue;   // 没被过滤掉，不用动

                    if (sq.aircraftList != null)
                    {
                        for (int k = 0; k < sq.aircraftList.Count; k++)
                        {
                            Aircraft_Rts old = sq.aircraftList[k];
                            if (old != null && old.assignedDockSquadron == sq) old.assignedDockSquadron = null;
                        }
                        sq.aircraftList.Clear();
                    }
                    try { UI_SquadronPanel.ProcessDockSquadron(sq, list, int.MaxValue); } catch (Exception) { }
                    repaired++;
                    int now = sq.aircraftList != null ? sq.aircraftList.Count : 0;
                    Suite.Log.LogInfo(LogTag + "中队「" + (sq.squadronName ?? "?") + "」重新按配置机种编队：" + have + " → " + now + " 架（原版按 prefab 原始类型过滤过）");
                }
                if (repaired > 0)
                    Suite.Log.LogInfo(LogTag + "读档后已修复 " + repaired + " 个被「飞机原始类型」过滤过的中队（m16435）");
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "修复中队机种失败: " + ex.Message);
            }
        }

        private static Aircraft_Rts FindPlane(List<Aircraft_Rts> planes, string id, int index)
        {
            if (planes == null) return null;
            if (index >= 0)
            {
                for (int i = 0; i < planes.Count; i++)
                {
                    if (SafeIndex(planes[i]) == index) return planes[i];
                }
            }
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < planes.Count; i++)
                {
                    string pid = SafeId(planes[i].GetComponent<PartAttribute>());
                    if (pid == id) return planes[i];
                }
            }
            return null;
        }

        // ================= 工具 =================

        private static string SafeId(PartAttribute pa)
        {
            if (pa == null) return null;
            try { return pa.Id; } catch (Exception) { return null; }
        }

        private static bool IsPluginPart(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int n;
            if (!int.TryParse(id, out n)) return false;
            if (n >= 2992 && n <= 3004) return true;
            // 其它由 aircraft.txt 生成的克隆机也一起带上
            return !string.IsNullOrEmpty(TryCfg(Tables.Aircraft, id, "cloneOf")) ||
                   !string.IsNullOrEmpty(TryCfg(Tables.Aircraft, id, "cloneFrom"));
        }

        private static string TryCfg(string table, string id, string field)
        {
            try { return Tables.Get(table).GetString(id, field, ""); }
            catch (Exception) { return ""; }
        }

        private static string DisplayName(string id)
        {
            try
            {
                TranslationEngine trans = TranslationEngine.Instance;
                if (trans != null)
                {
                    string s = trans.Trans["n" + id];
                    if (!string.IsNullOrEmpty(s) && s != "n" + id) return s;
                }
            }
            catch (Exception) { }
            return id;
        }

        private static int ParseInt(string s, int fallback)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        /// <summary>最近一次读取的存档路径。</summary>
        internal static string LastLoaded { get { return _lastLoaded; } }
    }

    /// <summary>保存舰船后写入额外存档。</summary>
    [HarmonyPatch(typeof(Builder_Camera), "SaveShip")]
    internal static class ExtraSaveShipPatch
    {
        [HarmonyPostfix]
        private static void Postfix(bool __result, string __0)
        {
            try
            {
                if (!__result) return;
                ExtraSave.SaveAndMark(Builder_Camera.instance, __0);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[额外存档] SaveShip 补丁异常: " + ex.Message);
            }
        }
    }

    /// <summary>读档后恢复额外存档。</summary>
    [HarmonyPatch(typeof(Builder_Camera), "LoadShip")]
    internal static class ExtraSaveLoadPatch
    {
        [HarmonyPostfix]
        private static void Postfix(string __1)
        {
            try
            {
                ExtraSave.OnLoaded(Builder_Camera.instance, __1);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[额外存档] LoadShip 补丁异常: " + ex.Message);
            }
        }
    }
}
