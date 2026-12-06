using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Builder_Camera), "GetPartAmorInfo")]
internal static class BuilderCamera_GetArmorInfo_Patch
{
	[HarmonyPostfix]
	private static void Postfix(PartAttribute attribute, ref string __result)
	{
		if (!(attribute == null) && __result != null)
		{
			string text = TranslationEngine.Instance.Trans["ArmorNotEditable"];
			if (!string.IsNullOrEmpty(text) && __result.Contains(text))
			{
				__result = __result.Replace("\n" + text, "");
			}
		}
	}
}
