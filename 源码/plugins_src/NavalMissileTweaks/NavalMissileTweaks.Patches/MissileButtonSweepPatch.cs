using System.Collections.Generic;
using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(UI_MissilePanel), "Update")]
internal static class MissileButtonSweepPatch
{
	[HarmonyPostfix]
	private static void Postfix(UI_MissilePanel __instance)
	{
		List<UI_MissileButton> value = Traverse.Create((object)__instance).Field("missileBtnList").GetValue<List<UI_MissileButton>>();
		if (value == null)
		{
			return;
		}
		foreach (UI_MissileButton item in value)
		{
			if (item == null || !item.gameObject.activeSelf)
			{
				continue;
			}
			LauncherTube tube = item.tube;
			if (tube == null || tube.launcher == null)
			{
				continue;
			}
			bool flag = true;
			LauncherTube[] tubes = tube.launcher.tubes;
			foreach (LauncherTube launcherTube in tubes)
			{
				if (launcherTube?.singleMissileList == null)
				{
					continue;
				}
				for (int j = 0; j < launcherTube.singleMissileList.Count; j++)
				{
					if (!launcherTube.singleMissileList[j].launched)
					{
						flag = false;
						break;
					}
				}
				if (!flag)
				{
					break;
				}
			}
			if (flag)
			{
				item.gameObject.SetActive(value: false);
				Plugin.Log.LogInfo((object)"[Salvo-UI] sweep: deactivated empty launcher button");
			}
		}
	}
}
