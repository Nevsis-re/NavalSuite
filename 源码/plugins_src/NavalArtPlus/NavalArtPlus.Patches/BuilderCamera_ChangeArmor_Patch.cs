using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Builder_Camera), "ChangeArmor")]
internal static class BuilderCamera_ChangeArmor_Patch
{
	[HarmonyPrefix]
	private static bool Prefix(Builder_Camera __instance, GameObject hit, bool isNewPart, bool playSound)
	{
		PartAttribute component = hit.GetComponent<PartAttribute>();
		if (component == null)
		{
			return false;
		}
		if (component.armor == __instance.armor)
		{
			UI_InfoPanel.Instance.RefreshInfo();
			return false;
		}
		if (!isNewPart)
		{
			new ChangeArmorCommand(component, __instance.armor).Execute();
		}
		if (playSound)
		{
			__instance.GetComponent<AudioSource>().PlayOneShot(Resources.Load<AudioClip>("Audios/ChangeArmor"), 0.4f);
		}
		UI_InfoPanel.Instance.RefreshInfo();
		return false;
	}
}
