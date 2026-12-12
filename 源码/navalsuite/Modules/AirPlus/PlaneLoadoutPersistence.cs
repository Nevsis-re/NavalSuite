using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 飞机挂载 / 机种的「原创」持久化（m15817）。
    ///
    /// 原版存船只写 id/position/rotation/color/armor/data/vertexData，没有任何弹药与机种字段；
    /// 战斗读档（RunTime_Manager.LoadShipInternal）也只认那些节点，所以船坞里改过的挂载与机种
    /// 到了战斗里必然丢。这里补三件事：
    ///
    ///   1) 存船时在飞机的 &lt;part&gt; 元素上写两个自定义属性（原版读档会忽略未知属性，不会报错）：
    ///        navalsuite.planeType  = Fighter / Bomber / DiveBomber / TorpedoBomber / ...
    ///        navalsuite.hardpoints = 0:asm1;1:aam2;2:tor1
    ///   2) 战斗读档后按「文档顺序 + 零件 id」把 &lt;part&gt; 与 parent 下已实例化的子物体对齐，
    ///      把这些数据写回 ExtraSave 的实例表，并立即 ApplyMap（换武器组件、写数值）。
    ///   3) 之后中队 InitializeAircraft 时 AircraftAmmoApplyPatch 会优先用这份实例表，
    ///      保证出击后仍然是玩家在船坞里配的那套，而不是 loadouts.txt 的全局默认。
    /// </summary>
    internal static class PlaneLoadoutPersistence
    {
        /// <summary>存档中机种属性的名称。</summary>
        internal const string AttrType = "navalsuite.planeType";
        /// <summary>存档中挂载属性的名称。</summary>
        internal const string AttrAmmo = "navalsuite.hardpoints";
        private const string LogTag = "[原创挂载] ";

        private static bool _saveLogged;
        private static bool _loadLogged;

        // ================= 存船：写进 <part> =================

        /// <summary>把机种与挂载写进零件节点。</summary>
        internal static void WritePart(XmlElement part, Transform t)
        {
            if (part == null || t == null) return;
            Aircraft_Rts ac = FindPlane(t);
            if (ac == null) return;   // 只有飞机零件才写

            string type = null;
            try { type = ExtraSave.TypeOf(ac); } catch (Exception) { }
            if (!string.IsNullOrEmpty(type)) part.SetAttribute(AttrType, type);

            string ammo = null;
            try
            {
                Dictionary<int, string> map = ExtraSave.LoadoutOf(ac);
                if (map != null && map.Count > 0) ammo = FormatMap(map);
            }
            catch (Exception) { }
            if (!string.IsNullOrEmpty(ammo)) part.SetAttribute(AttrAmmo, ammo);

            if (!_saveLogged && (!string.IsNullOrEmpty(type) || !string.IsNullOrEmpty(ammo)))
            {
                _saveLogged = true;
                Suite.Log.LogInfo(LogTag + "存船时已把飞机挂载与机种写进原版 <part> 属性（战斗读档可直接恢复，不依赖额外存档）");
            }
        }

        /// <summary>把挂载映射格式化成文本。</summary>
        internal static string FormatMap(Dictionary<int, string> map)
        {
            if (map == null || map.Count == 0) return null;
            List<int> keys = new List<int>(map.Keys);
            keys.Sort();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                string id = map[keys[i]];
                if (string.IsNullOrEmpty(id)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(keys[i]).Append(':').Append(id);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        /// <summary>解析挂载映射文本。</summary>
        internal static Dictionary<int, string> ParseMap(string text)
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(text)) return map;
            string[] parts = text.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split(new char[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (kv.Length < 2) continue;
                int slot;
                if (!int.TryParse(kv[0], out slot)) continue;
                string id = kv[1].Trim();
                if (id.Length == 0) continue;
                map[slot] = id;
            }
            return map;
        }

        // ================= 战斗读档：把 <part> 数据还给实例 =================

        /// <summary>战斗读档时把机种与挂载写回飞机。</summary>
        internal static void ApplyBattleLoad(string saveData, Transform parent)
        {
            if (string.IsNullOrEmpty(saveData) || parent == null) return;

            XmlDocument doc;
            try
            {
                doc = new XmlDocument();
                doc.LoadXml(saveData);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "战斗读档解析存档失败: " + ex.Message);
                return;
            }

            XmlNode ship = doc.SelectSingleNode("root/ship");
            if (ship == null) return;

            // parent 下已实例化的零件（原版按文档顺序 AddChild，name = 零件 id）
            List<Transform> kids = new List<Transform>();
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c != null) kids.Add(c);
            }

            int cursor = 0;
            int applied = 0;
            int planes = 0;
            foreach (XmlNode node in ship.ChildNodes)
            {
                XmlElement pe = node as XmlElement;
                if (pe == null || pe.Name != "part") continue;
                string id = pe.GetAttribute("id");
                if (string.IsNullOrEmpty(id)) continue;

                int found = -1;
                for (int i = cursor; i < kids.Count; i++)
                {
                    if (kids[i] == null) continue;
                    if (kids[i].name == id) { found = i; break; }
                }
                if (found < 0) continue;
                cursor = found + 1;

                string type = pe.GetAttribute(AttrType);
                string ammo = pe.GetAttribute(AttrAmmo);
                if ((type == null || type.Length == 0) && (ammo == null || ammo.Length == 0)) continue;

                Aircraft_Rts ac = FindPlane(kids[found]);
                if (ac == null) continue;

                Dictionary<int, string> map = ParseMap(ammo);
                try
                {
                    ExtraSave.StoreForInstance(ac, map.Count > 0 ? map : null, type);
                    applied++;
                }
                catch (Exception ex)
                {
                    Suite.Log.LogWarning(LogTag + "恢复飞机「" + id + "」挂载失败: " + ex.Message);
                }
                planes++;
            }

            if (applied > 0 && !_loadLogged)
            {
                _loadLogged = true;
                Suite.Log.LogInfo(LogTag + "战斗读档：已按原生存档恢复 " + applied + " 架飞机的挂载/机种（共匹配 " + planes + " 架）");
            }
        }

        private static Aircraft_Rts FindPlane(Transform t)
        {
            if (t == null) return null;
            Aircraft_Rts ac = t.GetComponent<Aircraft_Rts>();
            if (ac != null) return ac;
            try { return t.GetComponentInChildren<Aircraft_Rts>(true); }
            catch (Exception) { return null; }
        }

        // ================= 船坞读档：赶在中队过滤之前还原机种（m16435） =================
        //
        // 原版读档顺序是：LoadShip 逐个 DockLoadSinglePart → LoadSquadronAsDockSquadron
        // → FinishedLoadSquadrons → UI_SquadronPanel.ProcessDockSquadron。
        // ProcessDockSquadron 用 `飞机.aircraftType != 中队.squadronType` 过滤，机种不符的飞机
        // 直接被踢出中队；而机种以前要等 LoadShip 的 Postfix（额外存档）才恢复，此时飞机已经
        // 被踢掉了 —— 玩家的观感就是「读档后配置的飞机类型不起作用」。
        // 这里在每架飞机实例化完、还没进中队过滤之前，就把 <part> 属性里的机种/挂载写回。

        private static int _dockApplied;
        /// <summary>等待写回机种的飞机。</summary>
        internal static readonly List<Aircraft_Rts> TempTypes = new List<Aircraft_Rts>();

        /// <summary>船坞读档时把机种与挂载写回飞机。</summary>
        internal static void ApplyDockLoad(XmlElement part, Transform parent)
        {
            if (part == null || parent == null) return;
            string id = part.GetAttribute("id");
            string type = part.GetAttribute(AttrType);
            string ammo = part.GetAttribute(AttrAmmo);
            if (string.IsNullOrEmpty(type) && string.IsNullOrEmpty(ammo)) return;

            Aircraft_Rts ac = null;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform c = parent.GetChild(i);
                if (c == null) continue;
                if (!string.IsNullOrEmpty(id) && c.name != id) continue;
                ac = FindPlane(c);
                if (ac != null) break;
            }
            if (ac == null) return;

            Dictionary<int, string> map = ParseMap(ammo);
            try
            {
                ExtraSave.StoreForInstance(ac, map.Count > 0 ? map : null, type);
                if (_dockApplied++ == 0)
                {
                    Suite.Log.LogInfo(LogTag + "船坞读档：已按 <part> 属性还原飞机挂载/机种（在中队机种过滤之前，配置的机种不会再被原始类型顶掉）");
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "船坞读档恢复飞机「" + id + "」失败: " + ex.Message);
            }
        }

        /// <summary>把当前实例上记录的机种覆盖重新写回 aircraftType（过滤前调用）。</summary>
        internal static void ApplyTypes(List<Aircraft_Rts> planes)
        {
            if (planes == null) return;
            for (int i = 0; i < planes.Count; i++)
            {
                Aircraft_Rts ac = planes[i];
                if (ac == null) continue;
                try { ExtraSave.ReapplyType(ac); } catch (Exception) { }
            }
        }
    }

    /// <summary>
    /// 船坞读档：每个 &lt;part&gt; 实例化完立即还原机种/挂载（早于 FinishedLoadSquadrons 的机种过滤）。
    /// DockLoadSinglePart(bool isMod, string id, string modNameTemp, XmlElement part, Transform parent, …)
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "DockLoadSinglePart")]
    internal static class PlaneDockLoadRestorePatch
    {
        [HarmonyPostfix]
        private static void Postfix(XmlElement __3, Transform __4)
        {
            try { PlaneLoadoutPersistence.ApplyDockLoad(__3, __4); }
            catch (Exception ex) { Suite.Log.LogWarning("[原创挂载] 船坞读档补丁异常: " + ex.Message); }
        }
    }

    /// <summary>
    /// 中队按机种过滤飞机时（UI_SquadronPanel.ProcessDockSquadron）用「配置机种」而不是 prefab 原始类型：
    ///  - Prefix：先 ApplyTypes 把覆盖写回 aircraftType；
    ///    对「中队机种与配置机种不同」的飞机，临时把 aircraftType 改成中队机种，让原版过滤保留它
    ///    （飞机本身仍是玩家配置的机种，战斗里由混挂兜底按实际挂载投放）；
    ///  - Postfix：把临时改掉的机种恢复成配置值。
    /// </summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "ProcessDockSquadron")]
    internal static class PlaneDockSquadronTypeFilterPatch
    {
        [HarmonyPrefix]
        private static void Prefix(DockSquadron __0, List<Aircraft_Rts> __1)
        {
            try
            {
                PlaneLoadoutPersistence.ApplyTypes(__1);
                List<Aircraft_Rts> stash = PlaneLoadoutPersistence.TempTypes;
                stash.Clear();
                if (__0 == null || __1 == null) return;
                if (__0.squadronType == Aircraft_Rts.AircraftType.AirDemonstration) return;

                int mismatched = 0;
                string sample = null;
                for (int i = 0; i < __1.Count; i++)
                {
                    Aircraft_Rts ac = __1[i];
                    if (ac == null) continue;
                    if (string.IsNullOrEmpty(ExtraSave.TypeOf(ac))) continue;
                    if (ac.aircraftType == __0.squadronType) continue;
                    stash.Add(ac);
                    ac.aircraftType = __0.squadronType;
                    if (mismatched++ == 0) sample = ExtraSave.TypeOf(ac);
                }
                if (mismatched > 0)
                {
                    Suite.Log.LogInfo("[原创挂载] 中队「" + (__0.squadronName ?? "?") + "」机种 " + __0.squadronType
                        + " 与 " + mismatched + " 架飞机的配置机种不同（如 " + (sample ?? "?") + "）：已按配置保留在中队里");
                }
            }
            catch (Exception) { }
        }

        [HarmonyPostfix]
        private static void Postfix(List<Aircraft_Rts> __1)
        {
            try
            {
                List<Aircraft_Rts> stash = PlaneLoadoutPersistence.TempTypes;
                for (int i = 0; i < stash.Count; i++) ExtraSave.ReapplyType(stash[i]);
                stash.Clear();
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// 存船：Builder_Camera.SaveShip 对每个零件调用 SaveSinglePart，这里在结果元素上补属性。
    /// 原版读档不认识的属性会被忽略，所以对原版存档格式是安全的。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "SaveSinglePart")]
    internal static class PlanePartXmlSavePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Transform __0, XmlElement __result)
        {
            try { PlaneLoadoutPersistence.WritePart(__result, __0); }
            catch (Exception ex) { Suite.Log.LogWarning("[原创挂载] 写飞机存档属性失败: " + ex.Message); }
        }
    }

    /// <summary>
    /// 战斗读档：RunTime_Manager.LoadShipInternal 把存档里的零件全部实例化完之后，
    /// 把飞机挂载/机种还给它（船坞路径 Builder_Camera.LoadShip 走 ExtraSaveLoadPatch，不在这里）。
    /// </summary>
    [HarmonyPatch(typeof(RunTime_Manager), "LoadShipInternal")]
    internal static class PlaneLoadoutBattleLoadPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Transform __2, string __3)
        {
            try { PlaneLoadoutPersistence.ApplyBattleLoad(__3, __2); }
            catch (Exception ex) { Suite.Log.LogWarning("[原创挂载] 战斗读档恢复失败: " + ex.Message); }
        }
    }

    /// <summary>
    /// 原版 InitializeAircraft 的 Fighter 分支会把每个挂点强转成 AirWeapon_MachineGun，
    /// 战斗机一旦挂了 AAM/ASM（AirWeapon_Bomb）就会 InvalidCastException、整架飞机初始化中断
    /// （玩家看到的就是「弹药配置不好使」）。这里在临时窗口里把机种换成安全类型，
    /// 原版方法跑完后再恢复玩家设定的机种；兼容性判断改由 ExtraSave.EffectiveType 驱动，
    /// 所以临时换类型不会影响挂载校验。
    /// </summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "InitializeAircraft")]
    internal static class PlaneTypeInitGuardPatch
    {
        private sealed class Holder { internal bool Swapped; }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft_Rts, Holder> _swapped =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft_Rts, Holder>();

        [HarmonyPriority(Priority.Low)]
        private static void Prefix(Aircraft_Rts __instance)
        {
            try
            {
                if (__instance == null) return;
                if (!AircraftTypeConfig.IsManaged(__instance)) return;   // 第三方插件（如航空工坊）的机型不临时换机种
                if (ExtraSave.EffectiveType(__instance) != Aircraft_Rts.AircraftType.Fighter) return;
                AirWeapon[] weapons = __instance.airWeapons;
                if (weapons == null) return;
                bool mixed = false;
                for (int i = 0; i < weapons.Length; i++)
                {
                    if (weapons[i] == null) continue;
                    if (!(weapons[i] is AirWeapon_MachineGun)) { mixed = true; break; }
                }
                if (!mixed) return;

                Holder h;
                if (_swapped.TryGetValue(__instance, out h)) h.Swapped = true;
                else _swapped.Add(__instance, new Holder { Swapped = true });
                __instance.aircraftType = Aircraft_Rts.AircraftType.DiveBomber;
            }
            catch (Exception) { }
        }

        [HarmonyPriority(Priority.High)]
        private static void Postfix(Aircraft_Rts __instance)
        {
            try
            {
                if (__instance == null) return;
                Holder h;
                if (!_swapped.TryGetValue(__instance, out h) || !h.Swapped) return;
                _swapped.Remove(__instance);
                __instance.aircraftType = ExtraSave.EffectiveType(__instance);
            }
            catch (Exception) { }
        }
    }
}
