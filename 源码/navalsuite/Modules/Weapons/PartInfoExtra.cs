using System;
using System.Reflection;
using HarmonyLib;
using NavalSuite.Modules.Missiles;
using NavalSuite.Modules.Radar;
using NavalSuite.Modules.Weapons;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 船坞零件信息面板（右键查看零件时那个浮窗）补齐数据。
    ///
    /// 原版 UI_PartInfo.InitProperties 只列一部分字段，这里在末尾追加：
    ///   · 最小射程（minRange，来自武器表）
    ///   · 单管装填 / 每轮发数（tubeReloadTime / shotsPerLoad）
    ///   · 是否火控雷达（武器表里的 fireControlRadarIds）
    ///   · 对空 / 对海探测距离（雷达表）
    ///   · 是否随动瞄准（aimRotate）
    /// 没有配置的项不会显示，所以不会污染原版零件的信息。
    /// </summary>
    internal static class PartInfoExtra
    {
        private static readonly MethodInfo AddProperty =
            AccessTools.Method(typeof(UI_PartInfo), "AddPartProperty", new[] { typeof(string), typeof(string), typeof(string) });

        private static readonly object[] Args = new object[3];

        private static bool Warned;

        private static void Add(UI_PartInfo ui, string name, string value, string unit)
        {
            if (AddProperty == null)
            {
                if (!Warned) { Warned = true; Suite.Log.LogWarning("[PartInfo] 找不到 AddPartProperty，跳过追加显示"); }
                return;
            }
            Args[0] = name;
            Args[1] = value;
            Args[2] = unit ?? "";
            AddProperty.Invoke(ui, Args);
        }

        private static string Km(float meters)
        {
            return (meters / 1000f).ToString("0.##");
        }

        /// <summary>向零件信息面板追加射程与弹药数据。</summary>
        public static void Append(UI_PartInfo ui, PartAttribute part)
        {
            if (ui == null || part == null) return;

            string id = PartIndex.IdStr(part);
            if (string.IsNullOrEmpty(id)) return;

            CfgTable cfg = WeaponsModule.Cfg;
            if (cfg != null)
            {
                if (cfg.Has(id, "minRange"))
                {
                    float v = cfg.GetFloat(id, "minRange", 0f);
                    if (v > 0f) Add(ui, "最小射程", Km(v), "km");
                }
                if (cfg.Has(id, "tubeReloadTime"))
                {
                    float v = cfg.GetFloat(id, "tubeReloadTime", -1f);
                    if (v >= 0f) Add(ui, "单管装填", v.ToString("0.##"), "s");
                }
                if (cfg.Has(id, "shotsPerLoad"))
                {
                    int n = cfg.GetInt(id, "shotsPerLoad", 0);
                    if (n > 0) Add(ui, "每轮发数", n.ToString(), "发");
                }
                if (cfg.Has(id, "aimRotate"))
                {
                    Add(ui, "随动瞄准", cfg.GetBool(id, "aimRotate", false) ? "是" : "否", "");
                }
            }

            string[] fc = SalvoTracker.FireControlIds;
            if (fc != null && fc.Length > 0)
            {
                bool isFc = false;
                for (int i = 0; i < fc.Length; i++)
                {
                    if (string.IsNullOrEmpty(fc[i])) continue;
                    if (PartIndex.Matches(part, fc[i])) { isFc = true; break; }
                }
                Add(ui, "火控雷达", isFc ? "是" : "否", "");
            }

            float air, surface;
            if (RadarModule.TryGetSpec(id, out air, out surface))
            {
                if (air > 0f) Add(ui, "对空探测", Km(air), "km");
                if (surface > 0f) Add(ui, "对海探测", Km(surface), "km");
            }
        }
    }

    /// <summary>零件信息初始化后追加额外数据。</summary>
    [HarmonyPatch(typeof(UI_PartInfo), "InitProperties")]
    internal static class PartInfoExtraPatch
    {
        private static void Postfix(UI_PartInfo __instance, PartAttribute __0)
        {
            try { PartInfoExtra.Append(__instance, __0); }
            catch (Exception ex) { Suite.Log.LogWarning("[PartInfo] 追加数据失败: " + ex.Message); }
        }
    }
}
