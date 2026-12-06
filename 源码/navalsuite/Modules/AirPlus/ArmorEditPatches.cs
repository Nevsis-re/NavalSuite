using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 装甲编辑：原版只允许船体零件和 mod 零件改装甲，
    /// 这里放开成“任意零件都能改”，并去掉信息面板里的“不可修改装甲”提示。
    /// 开关与音效音量在 world 表：global.armorAnyPart / global.armorSoundVolume。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "ChangeArmor")]
    internal static class BuilderCameraChangeArmorPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Builder_Camera __instance, GameObject hit, bool isNewPart, bool playSound)
        {
            if (!AirPlusSettings.ArmorAnyPart) return true;      // 关闭 → 走原版逻辑
            if (__instance == null || hit == null) return true;

            var part = hit.GetComponent<PartAttribute>();
            if (part == null) return false;

            var target = __instance.armor;
            if (part.armor != target)
            {
                if (!isNewPart)
                {
                    // 走原版的命令栈（UndoRedoExtensions.Execute），保持可撤销；Do() 不入栈。
                    new ChangeArmorCommand(part, target).Execute(true);
                }
                if (playSound)
                {
                    var clip = Resources.Load<AudioClip>("Audios/ChangeArmor");
                    var source = __instance.GetComponent<AudioSource>();
                    if (clip != null && source != null)
                    {
                        source.PlayOneShot(clip, AirPlusSettings.ArmorSoundVolume);
                    }
                }
            }

            if (UI_InfoPanel.Instance != null) UI_InfoPanel.Instance.RefreshInfo();
            return false;                                        // 完全接管，不再执行原版
        }
    }

    /// <summary>
    /// 信息面板里的装甲提示：把“不可编辑装甲”那一行去掉。
    /// 目标是私有方法，只能按名字 patch；找不到时由 Suite 记一条警告，不影响其他补丁。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "GetPartAmorInfo")]
    internal static class BuilderCameraArmorInfoPatch
    {
        private static bool _translationLookedUp;
        private static string _notEditableText;

        [HarmonyPostfix]
        private static void Postfix(ref string __result)
        {
            if (!AirPlusSettings.ArmorAnyPart) return;
            if (string.IsNullOrEmpty(__result)) return;

            try
            {
                var notEditable = GetNotEditableText();
                if (string.IsNullOrEmpty(notEditable)) return;

                var line = "\n" + notEditable;
                if (__result.Contains(line))
                {
                    __result = __result.Replace(line, string.Empty);
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 去掉装甲提示失败: " + e.Message);
            }
        }

        /// <summary>
        /// 通过反射读取 TranslationEngine.Instance.Trans["ArmorNotEditable"]。
        /// 不直接引用 TranslationEngine：该类型所在程序集/命名空间在不同版本里不稳定，
        /// 编译期硬引用容易在别的游戏版本上直接编不过；拿不到就当成没有提示。
        /// </summary>
        private static string GetNotEditableText()
        {
            if (_translationLookedUp) return _notEditableText;
            _translationLookedUp = true;

            var engineType = AccessTools.TypeByName("TranslationEngine")
                             ?? AccessTools.TypeByName("Translation.TranslationEngine");
            if (engineType == null) return null;

            object instance = null;
            var instanceProp = AccessTools.Property(engineType, "Instance");
            if (instanceProp != null) instance = instanceProp.GetValue(null, null);
            if (instance == null)
            {
                var instanceField = AccessTools.Field(engineType, "Instance");
                if (instanceField != null) instance = instanceField.GetValue(null);
            }
            if (instance == null) return null;

            object trans = null;
            var transProp = AccessTools.Property(engineType, "Trans");
            if (transProp != null) trans = transProp.GetValue(instance, null);
            if (trans == null)
            {
                var transField = AccessTools.Field(engineType, "Trans");
                if (transField != null) trans = transField.GetValue(instance);
            }
            if (trans == null) return null;

            var indexer = trans.GetType().GetProperty("Item", new[] { typeof(string) });
            var text = indexer == null ? null : indexer.GetValue(trans, new object[] { "ArmorNotEditable" }) as string;

            if (string.IsNullOrEmpty(text))
            {
                Suite.Log.LogWarning("[AirPlus] 未取到翻译 ArmorNotEditable，装甲提示保持原样");
                return null;
            }

            _notEditableText = text;
            return text;
        }
    }
}
