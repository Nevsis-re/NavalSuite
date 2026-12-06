using System;
using System.Collections.Generic;
using HarmonyLib;
using Translation;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 克隆件（2993~3004 这类运行时注册的零件）在游戏里没有自己的图标：
    /// 原版所有图标都走约定路径 Resources.Load&lt;Sprite&gt;("Images/" + 零件ID)，
    /// 克隆件的 ID 不在资源里，于是列表/大图/选择界面全是空白。
    ///
    /// 这里只做一件事：把克隆件的图标换成「克隆来源零件」的图标，名字用来源零件的翻译名 +「（克隆）」。
    /// 不改 PartAttribute、不动 Resources，只在几个 UI 赋值点做 Postfix。
    /// </summary>
    internal static class CloneSourceMap
    {
        private static readonly Dictionary<string, string> Sources = new Dictionary<string, string>();
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();

        /// <summary>克隆服务可以主动登记（目前是懒解析，登记后就不用再读配置表）。</summary>
        internal static void Note(string newId, string sourceId)
        {
            if (string.IsNullOrEmpty(newId) || string.IsNullOrEmpty(sourceId)) return;
            Sources[newId] = sourceId;
            Sprites.Remove(newId);
            Names.Remove(newId);
            // 船坞模块也会登记（如倒角模具 2992 → 701），统一记到 Core 的登记表
            NavalSuite.PartSourceRegistry.Note(newId, sourceId);
        }

        /// <summary>返回克隆来源零件 ID；不是克隆件返回 null。</summary>
        internal static string SourceOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string src;
            if (Sources.TryGetValue(id, out src)) return string.IsNullOrEmpty(src) ? null : src;

            // 其它模块（船坞）登记过来的来源
            string reg = NavalSuite.PartSourceRegistry.Get(id);
            if (!string.IsNullOrEmpty(reg))
            {
                Sources[id] = reg;
                return reg;
            }

            src = null;
            try
            {
                var cfg = AirPlusModule.Aircraft;
                if (cfg != null)
                {
                    src = cfg.GetString(id, "cloneOf", "");
                    if (string.IsNullOrEmpty(src)) src = cfg.GetString(id, "cloneFrom", "");
                }
                if (string.IsNullOrEmpty(src))
                {
                    // 补给船 2993~3000 不写在 aircraft.txt 里，走 SupplyAura 的硬编码表
                    SupplyAura.Def[] defs = SupplyAura.Defs;
                    if (defs != null)
                    {
                        for (int i = 0; i < defs.Length; i++)
                        {
                            if (defs[i] != null && defs[i].NewId == id)
                            {
                                src = defs[i].SourceId;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 查询克隆来源失败 " + id + ": " + e.Message);
            }

            Sources[id] = src;
            return string.IsNullOrEmpty(src) ? null : src;
        }

        /// <summary>克隆件的图标（来源零件的 Images/&lt;srcId&gt;）；不是克隆件或取不到图返回 null。</summary>
        internal static Sprite SpriteOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            Sprite cached;
            if (Sprites.TryGetValue(id, out cached)) return cached;

            Sprite sprite = null;
            string src = SourceOf(id);
            if (!string.IsNullOrEmpty(src))
            {
                try { sprite = Resources.Load<Sprite>("Images/" + src); }
                catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 加载克隆源图标失败 " + src + ": " + e.Message); }
            }
            Sprites[id] = sprite;
            return sprite;
        }

        /// <summary>克隆件的显示名（来源零件翻译名 +「（克隆）」）；不是克隆件返回 null。</summary>
        internal static string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string cached;
            if (Names.TryGetValue(id, out cached)) return cached;

            string name = null;
            string src = SourceOf(id);
            if (!string.IsNullOrEmpty(src))
            {
                try
                {
                    name = TranslationEngine.Instance.Trans["n" + src];
                    if (name == "n" + src) name = null;           // 没有翻译时索引器会把 key 原样返回
                }
                catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 取克隆源名字失败 " + src + ": " + e.Message); }
                if (string.IsNullOrEmpty(name)) name = "零件 " + src;
                name = name + "（克隆）";
            }
            Names[id] = name;
            return name;
        }
    }

    /// <summary>船坞零件仓库的格子：UI_PartButton.Bind 里 thumbnail.sprite = info.thumbnail（无图标时是通用占位图）。</summary>
    [HarmonyPatch(typeof(UI_PartButton), "Bind")]
    internal static class PartButtonCloneIconPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_PartButton __instance, UI_InventoryPanel.PartInfo info)
        {
            if (__instance == null || info == null || info.isMod || info.isCustomPart) return;
            try
            {
                Sprite sprite = CloneSourceMap.SpriteOf(info.id);
                if (sprite != null && __instance.thumbnail != null) __instance.thumbnail.sprite = sprite;
                if (string.IsNullOrEmpty(info.partName))
                {
                    string name = CloneSourceMap.NameOf(info.id);
                    if (!string.IsNullOrEmpty(name)) info.partName = name;
                }
            }
            catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 克隆件图标（列表）失败: " + e.Message); }
        }
    }

    /// <summary>船坞零件仓库右侧大图：UI_InventoryPanel.LoadPartInfo 里没有 null 兜底。</summary>
    [HarmonyPatch(typeof(UI_InventoryPanel), "LoadPartInfo")]
    internal static class InventoryCloneIconPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_InventoryPanel __instance, string id, bool isMod, bool isCustomPart)
        {
            if (__instance == null || isMod || isCustomPart) return;
            try
            {
                Sprite sprite = CloneSourceMap.SpriteOf(id);
                if (sprite != null && __instance.partThumbnail != null) __instance.partThumbnail.sprite = sprite;
            }
            catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 克隆件图标（大图）失败: " + e.Message); }
        }
    }

    /// <summary>原生零件选择界面：UI_PartInfo.Init 里 ThumbnailImage.sprite = Resources.Load(...)，无兜底。</summary>
    [HarmonyPatch(typeof(UI_PartInfo), "Init")]
    internal static class PartInfoCloneIconPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_PartInfo __instance, PartAttribute part)
        {
            if (__instance == null || part == null || part.isModPart) return;
            try
            {
                string id = part.Id;
                Sprite sprite = CloneSourceMap.SpriteOf(id);
                if (sprite != null && __instance.ThumbnailImage != null) __instance.ThumbnailImage.sprite = sprite;
                if (__instance.Name != null && string.IsNullOrEmpty(__instance.Name.text))
                {
                    string name = CloneSourceMap.NameOf(id);
                    if (!string.IsNullOrEmpty(name)) __instance.Name.text = name;
                }
            }
            catch (Exception e) { Suite.Log.LogWarning("[AirPlus] 克隆件图标（选择界面）失败: " + e.Message); }
        }
    }
}
