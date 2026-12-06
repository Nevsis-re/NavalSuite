using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Zig.PerkSystem;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 中队 perk 表：改写原版 16/52/38/53/12 的花费/效果/前置（只改 perks 表里写了值的键，
    /// 空值不再把原版规则清空），并按 perks 表追加 101~104 这类「按机种解锁」的新 perk。
    ///
    /// 为什么要单独抽一个 Apply：
    ///   ilspy\UI_SquadronPerkSelection.cs:36-52 的 Awake() 读的是**字段** PerkTable.Perks，
    ///   而我们的改写原来只挂在 get_PerkTable 的 Postfix 上 —— Awake 先跑，新 perk 一个 toggle 都建不出来，
    ///   表现就是「克隆出来的 perk 在界面上不存在」。
    ///   所以除了 getter，还要在 Awake 之前直接把表内容改好。
    ///
    /// Apply 是幂等的：先按 Id 去重再补齐，重复调用不会产生重复 perk。
    /// </summary>
    internal static class SquadronPerkRewrite
    {
        /// <summary>已知的技能表名。</summary>
        internal static readonly string[] KnownTables = { "Perks" };

        /// <summary>用配置表改写或新增中队技能。</summary>
        internal static void Apply(SquadronPerkTable table)
        {
            if (table == null) return;

            CfgTable cfg = AirPlusModule.Perks;
            if (cfg == null) return;

            List<SquadronPerk> perks = (table.Perks ?? new SquadronPerk[0]).Where(p => p != null).ToList();
            int rewritten = 0;
            int added = 0;

            // 1) 改写已有的原版 perk：只有配置表里出现且**有值**的键才覆盖，避免空行把原版规则清空
            foreach (SquadronPerk perk in perks)
            {
                string id = perk.Id.ToString(CultureInfo.InvariantCulture);
                if (!cfg.Has(id, "cost") && !cfg.Has(id, "modifiers") && !cfg.Has(id, "dependencies")
                    && !cfg.Has(id, "mutuallyExclusive") && !cfg.Has(id, "hide"))
                {
                    continue;
                }

                if (cfg.Has(id, "hide")) perk.Hide = cfg.GetBool(id, "hide", perk.Hide);
                if (cfg.Has(id, "cost")) perk.Cost = cfg.GetInt(id, "cost", perk.Cost);

                string modifierText = cfg.GetString(id, "modifiers", "");
                if (!string.IsNullOrEmpty(modifierText))
                {
                    Modifier<SquadronModifier>[] modifiers = ParseModifiers(modifierText);
                    if (modifiers != null) perk.Modifiers = modifiers;
                }

                string dependencies = cfg.GetString(id, "dependencies", "");
                string mutuallyExclusive = cfg.GetString(id, "mutuallyExclusive", "");
                if (!string.IsNullOrEmpty(dependencies) || !string.IsNullOrEmpty(mutuallyExclusive))
                {
                    // PerkRule 是 struct（ilspy\Zig.PerkSystem\PerkRule.cs:6），先拷一份再改再写回
                    PerkRule rule = perk.Rule;
                    if (!string.IsNullOrEmpty(dependencies)) rule.Dependencies = ParseIds(dependencies);
                    if (!string.IsNullOrEmpty(mutuallyExclusive)) rule.MutuallyExclusives = ParseIds(mutuallyExclusive);
                    perk.Rule = rule;
                }

                rewritten++;
            }

            // 2) 新增/刷新「按机种解锁」的 perk（101~104 这类）
            foreach (string id in ExtraPerkIds(cfg))
            {
                int numericId;
                if (!int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out numericId)) continue;

                Aircraft_Rts.AircraftType squadronType;
                string typeText = cfg.GetString(id, "squadronType", "");
                if (!Enum.TryParse(typeText, true, out squadronType)) continue;

                perks.RemoveAll(p => p.Id == numericId);
                perks.Add(new SquadronPerk
                {
                    Id = numericId,
                    SquadronType = squadronType,
                    Name = cfg.GetString(id, "name", "{Perk" + id + "}"),
                    Description = cfg.GetString(id, "description", "{Perk" + id + "_Description}"),
                    Hide = cfg.GetBool(id, "hide", false),
                    Cost = cfg.GetInt(id, "cost", 0),
                    Modifiers = ParseModifiers(cfg.GetString(id, "modifiers", "")) ?? new Modifier<SquadronModifier>[0],
                    Rule = new PerkRule
                    {
                        Dependencies = ParseIds(cfg.GetString(id, "dependencies", "")),
                        MutuallyExclusives = ParseIds(cfg.GetString(id, "mutuallyExclusive", "")),
                    },
                });
                added++;
            }

            table.Perks = perks.ToArray();

            if (added > 0 && !_logged)
            {
                _logged = true;
                Suite.Log.LogInfo("[AirPlus] perk 表已重写：改写 " + rewritten + " 个原版 perk，新增 " + added
                                  + " 个机种 perk，表内共 " + table.Perks.Length + " 个");
            }
        }

        /// <summary>每个会话只打一次日志，避免 Awake + getter 双路过吵。</summary>
        private static bool _logged;

        private static IEnumerable<string> ExtraPerkIds(CfgTable cfg)
        {
            List<string> ids = new List<string>();
            foreach (CfgEntry entry in cfg.Entries)
            {
                if (entry.Prop != "squadronType") continue;
                if (!string.IsNullOrEmpty(entry.Value) && !ids.Contains(entry.Id)) ids.Add(entry.Id);
            }
            return ids;
        }

        private static Modifier<SquadronModifier>[] ParseModifiers(string text)
        {
            List<string> items = Split(text);
            if (items.Count == 0) return null;

            List<Modifier<SquadronModifier>> result = new List<Modifier<SquadronModifier>>();
            foreach (string item in items)
            {
                int separator = item.IndexOf(':');
                if (separator <= 0) continue;

                SquadronModifier type;
                if (!Enum.TryParse(item.Substring(0, separator), true, out type)) continue;

                float value;
                if (!float.TryParse(item.Substring(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) continue;

                result.Add(new Modifier<SquadronModifier> { Type = type, Value = value });
            }
            return result.ToArray();
        }

        private static int[] ParseIds(string text)
        {
            List<string> items = Split(text);
            if (items.Count == 0) return new int[0];

            List<int> result = new List<int>();
            foreach (string item in items)
            {
                int id;
                if (int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) result.Add(id);
            }
            return result.ToArray();
        }

        private static List<string> Split(string text)
        {
            if (string.IsNullOrEmpty(text)) return new List<string>();
            return text.Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }
    }

    /// <summary>技能表读取后应用改写。</summary>
    [HarmonyPatch(typeof(SquadronPerkTable), "get_PerkTable")]
    internal static class SquadronPerkTablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SquadronPerkTable __instance, ref IEnumerable<Perk<SquadronModifier>> __result)
        {
            try
            {
                SquadronPerkRewrite.Apply(__instance);
                if (__instance != null) __result = __instance.Perks;
            }
            catch (Exception e)
            {
                Suite.Log.LogError("[AirPlus] perk 表改写失败（已忽略）: " + e);
            }
        }
    }

    /// <summary>
    /// UI_SquadronPerkSelection.Awake() 会直接用字段 PerkTable.Perks 建 toggle，
    /// 所以我们必须在它之前把表改好，否则 101~104 在界面上根本没有按钮。
    /// </summary>
    [HarmonyPatch(typeof(UI_SquadronPerkSelection), "Awake")]
    internal static class SquadronPerkSelectionAwakePatch
    {
        [HarmonyPrefix]
        private static void Prefix(UI_SquadronPerkSelection __instance)
        {
            try
            {
                if (__instance == null) return;
                SquadronPerkRewrite.Apply(__instance.PerkTable);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] perk 界面预改写失败（已忽略）: " + e.Message);
            }
        }
    }
}
