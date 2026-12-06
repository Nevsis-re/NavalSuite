using System;
using System.Collections.Generic;
using HarmonyLib;
using Translation;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 原生零件选择界面（UI_PartInfo）里追加插件新增的数值行：
    ///   · 最小接战距离（Aircraft_Rts.attackRadius，表里按「米」写、游戏里是引擎单位）
    ///   · 雷达对空 / 对海探测距离（radars.txt 里按零件 ID 配的 rangeAA / rangeAS）
    ///   · 侦察机视野（radars.txt 里按机种配的 visionMeters / heliVisionMeters）
    ///   · 备弹量（AmmoMagazine 按口径/射速/装填拟合出来的弹仓容量）
    ///   · 克隆自（克隆件 2993~3004 的来源零件）
    /// 悬停浮窗（UI_PartInfoPanel）保持原样，只显示 id，不动它。
    /// </summary>
    internal static class PartExtraInfo
    {
        private const string RowName = "NavalSuiteExtra";

        /// <summary>UI_PartInfo（科技树 / 战役的零件选择界面）：用它的 PropertyParent + PropertyPrefab。</summary>
        internal static void Append(UI_PartInfo ui, PartAttribute part)
        {
            if (ui == null) return;
            AppendTo(ui.PropertyParent, ui.PropertyPrefab != null ? ui.PropertyPrefab.gameObject : null, part);
        }

        /// <summary>通用入口：往任意属性列表里追加若干行（行 GameObject 名统一为 NavalSuiteExtra，便于下次清理）。</summary>
        internal static void AppendTo(Transform parent, GameObject prefab, PartAttribute part)
        {
            if (parent == null || prefab == null || part == null) return;
            try
            {
                RemoveOldRows(parent);
                List<KeyValuePair<string, string>> rows = Collect(part);
                for (int i = 0; i < rows.Count; i++)
                {
                    GameObject go = UnityEngine.Object.Instantiate(prefab, parent);
                    if (go == null) continue;
                    go.name = RowName;
                    Image_PartProperty item = go.GetComponent<Image_PartProperty>();
                    if (item != null) item.InitializePropertyImage(rows[i].Key, rows[i].Value, "");
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 追加零件数值行失败: " + e.Message);
            }
        }

        private static void RemoveOldRows(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child != null && child.name == RowName) UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        private static List<KeyValuePair<string, string>> Collect(PartAttribute part)
        {
            var rows = new List<KeyValuePair<string, string>>();
            string id = part != null ? part.Id : null;
            if (string.IsNullOrEmpty(id)) return rows;

            // 克隆来源
            string src = CloneSourceMap.SourceOf(id);
            if (!string.IsNullOrEmpty(src))
            {
                string srcName = null;
                try
                {
                    srcName = TranslationEngine.Instance.Trans["n" + src];
                    if (srcName == "n" + src) srcName = null;
                }
                catch { }
                rows.Add(Pair("克隆自", src + (string.IsNullOrEmpty(srcName) ? "" : " " + srcName)));
            }

            // 雷达探测距离（radars.txt 里配过的零件才有）
            float air, surface;
            if (Radar.RadarModule.TryGetSpec(id, out air, out surface))
            {
                if (air > 0f) rows.Add(Pair("雷达对空", FormatKm(air)));
                if (surface > 0f) rows.Add(Pair("雷达对海", FormatKm(surface)));
            }

            // 飞机：最小接战距离 / 机种 / 侦察视野
            Aircraft_Rts ac = part.GetComponent<Aircraft_Rts>();
            if (ac != null)
            {
                float radiusMeters = ac.attackRadius * Mathf.Max(0.0001f, Game.DISTANCE_RATIO);
                rows.Add(Pair("最小接战距离", FormatKm(radiusMeters)));
                string typeName = ac.aircraftType.ToString();
                rows.Add(Pair("机种", typeName));

                bool heli = Radar.RadarModule.IsHelicopterId(id);
                if (heli) rows.Add(Pair("机型", "直升机"));
                float vision = Radar.RadarModule.ConfiguredVision(typeName, heli);
                if (vision > 0f)
                {
                    rows.Add(Pair("侦察视野", FormatKm(vision)));
                    float cap = Radar.RadarModule.AircraftVisionCap;
                    if (cap > 0f && cap < vision) rows.Add(Pair("视野上限", FormatKm(cap)));
                }
            }

            // 备弹（只有舰炮 / 防空炮 / 近防炮 / 鱼雷有弹仓）
            Component gun = part.GetComponent<Weapon_Turrent>();
            if (gun == null) gun = part.GetComponent<Weapon_AntiAirGun>();
            if (gun == null) gun = part.GetComponent<Weapon_Torpedo>();
            if (gun != null)
            {
                int cap = Weapons.AmmoMagazine.CapacityOfPublic(gun);
                if (cap > 0) rows.Add(Pair("备弹", cap.ToString()));
            }

            return rows;
        }

        private static KeyValuePair<string, string> Pair(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value);
        }

        private static string FormatKm(float meters)
        {
            if (meters >= 1000f) return (meters / 1000f).ToString("0.###") + " km";
            return meters.ToString("0") + " m";
        }
    }

    /// <summary>原生零件选择界面 UI_PartInfo.Init 的最后一步：追加插件数值行。</summary>
    [HarmonyPatch(typeof(UI_PartInfo), "Init")]
    internal static class PartInfoExtraValuesPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_PartInfo __instance, PartAttribute part)
        {
            PartExtraInfo.Append(__instance, part);
        }
    }

    /// <summary>
    /// 船坞零件仓库右侧详情：UI_InventoryPanel.LoadPartProperties(GameObject part) 是原版填数值行的地方，
    /// 它清空 propertyContent 后按组件类型逐条 AddPartProperty。这里在它跑完之后追加插件新增的数值行
    /// （不会和原版行重复，因为只加原版没有的：最小接战距离 / 雷达探测 / 侦察视野 / 备弹 / 克隆自）。
    /// </summary>
    [HarmonyPatch(typeof(UI_InventoryPanel), "LoadPartProperties")]
    internal static class InventoryPartExtraValuesPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_InventoryPanel __instance, GameObject part)
        {
            if (__instance == null || part == null || __instance.propertyContent == null || __instance.partPropertyImage == null) return;
            PartAttribute pa = part.GetComponent<PartAttribute>();
            if (pa == null) return;
            PartExtraInfo.AppendTo(__instance.propertyContent, __instance.partPropertyImage, pa);
        }
    }
}
