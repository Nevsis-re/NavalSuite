using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Ui
{
    /// <summary>
    /// 在游戏版本号后面追加插件版本（例如主菜单：Version 1.2 (12345)  V0.1-nevsis(1)）。
    /// 版号只改 PlugVer 这一行；BepInEx 的 Suite.Version 不动。
    /// </summary>
    internal static class VersionTag
    {
        /// <summary>插件显示版本（改版号只改这里）。</summary>
        internal const string PlugVer = "V1.0-nevsis(34)";

        /// <summary>已追加过的文本里带这个标记就不再重复追加。</summary>
        private const string Marker = "nevsis";

        /// <summary>给已存在的菜单与视频界面追加版本号。</summary>
        internal static void ApplyExisting()
        {
            try
            {
                Menu_Manager[] menus = UnityEngine.Object.FindObjectsOfType<Menu_Manager>();
                for (int i = 0; i < menus.Length; i++)
                {
                    Apply(menus[i]);
                }

                Video_Manager[] videos = UnityEngine.Object.FindObjectsOfType<Video_Manager>();
                for (int i = 0; i < videos.Length; i++)
                {
                    Apply(videos[i]);
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[版本] 扫描现有界面失败: " + ex.Message);
            }
        }

        /// <summary>给菜单界面的版本文本追加插件版本。</summary>
        internal static void Apply(Menu_Manager menu)
        {
            if (menu == null || menu.versionCode == null) return;
            menu.versionCode.text = Append(menu.versionCode.text);
        }

        /// <summary>给视频界面的版本文本追加插件版本。</summary>
        internal static void Apply(Video_Manager video)
        {
            if (video == null || video.versionText == null) return;
            video.versionText.text = Append(video.versionText.text);
        }

        /// <summary>在原始文本后追加插件版本（幂等）。</summary>
        internal static string Append(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) >= 0) return text;
            return text + "  " + PlugVer;
        }
    }

    /// <summary>主菜单版本文本（Menu_Manager.InitializeMenu 里写入 versionCode）。</summary>
    [HarmonyPatch(typeof(Menu_Manager), "InitializeMenu")]
    internal static class MenuVersionTagPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Menu_Manager __instance)
        {
            try
            {
                VersionTag.Apply(__instance);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[版本] 主菜单版本显示失败: " + ex.Message);
            }
        }
    }

    /// <summary>启动画面版本文本（Video_Manager.Start 里写入 versionText）。</summary>
    [HarmonyPatch(typeof(Video_Manager), "Start")]
    internal static class VideoVersionTagPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Video_Manager __instance)
        {
            try
            {
                VersionTag.Apply(__instance);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[版本] 启动画面版本显示失败: " + ex.Message);
            }
        }
    }

    /// <summary>负责显示插件版本的模块。</summary>
    internal sealed class VersionTagModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "版本显示"; } }

        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 950; } }

        /// <summary>初始化时刷新版本标签。</summary>
        public void Initialize()
        {
            VersionTag.ApplyExisting();
            Suite.Log.LogInfo("[版本] 插件版本显示已启用：" + VersionTag.PlugVer);
        }

        /// <summary>重载时刷新版本标签。</summary>
        public void OnReload()
        {
            VersionTag.ApplyExisting();
        }
    }
}
