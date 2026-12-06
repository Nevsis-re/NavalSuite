using HarmonyLib;
using Translation;
using UnityEngine;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// 取消"只有 Hull 类零件才能改装甲厚度"的限制，
    /// 允许武器、引擎、装饰等所有零件改 armor 值。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), nameof(Builder_Camera.ChangeArmor))]
    internal static class BuilderCamera_ChangeArmor_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(Builder_Camera __instance, GameObject hit,
                            bool isNewPart, bool playSound)
        {
            var component = hit.GetComponent<PartAttribute>();
            if (component == null) return false;
            if (component.armor == __instance.armor)
            {
                UI_InfoPanel.Instance.RefreshInfo();
                return false;
            }

            if (!isNewPart)
            {
                new ChangeArmorCommand(component, __instance.armor).Execute(true);
            }

            if (playSound)
            {
                __instance.GetComponent<AudioSource>().PlayOneShot(
                    Resources.Load<AudioClip>("Audios/ChangeArmor"), 0.4f);
            }

            UI_InfoPanel.Instance.RefreshInfo();
            return false;
        }
    }

    /// <summary>
    /// 取消 GetPartAmorInfo 里的 "ArmorNotEditable" 提示。
    /// 让悬停时显示的文本对任何零件都提示"可改为 X mm"。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "GetPartAmorInfo")]
    internal static class BuilderCamera_GetArmorInfo_Patch
    {
        [HarmonyPostfix]
        static void Postfix(PartAttribute attribute, ref string __result)
        {
            // 把 "ArmorNotEditable" 那段替换掉
            if (attribute == null || __result == null) return;

            string notEditable = TranslationEngine.Instance.Trans["ArmorNotEditable"];
            if (!string.IsNullOrEmpty(notEditable) && __result.Contains(notEditable))
            {
                __result = __result.Replace("\n" + notEditable, "");
            }
        }
    }
}