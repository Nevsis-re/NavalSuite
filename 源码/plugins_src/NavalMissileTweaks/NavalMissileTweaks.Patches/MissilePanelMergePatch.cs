using System.Collections.Generic;
using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(UI_MissilePanel), "InitializeMissilePanel")]
internal static class MissilePanelMergePatch
{
	[HarmonyPostfix]
	private static void Postfix(UI_MissilePanel __instance)
	{
		List<UI_MissileButton> value = Traverse.Create((object)__instance).Field("missileBtnList").GetValue<List<UI_MissileButton>>();
		if (value == null)
		{
			return;
		}
		Dictionary<Weapon_ASMLauncher, UI_MissileButton> dictionary = new Dictionary<Weapon_ASMLauncher, UI_MissileButton>();
		List<UI_MissileButton> list = new List<UI_MissileButton>();
		foreach (UI_MissileButton item in value)
		{
			if (item == null)
			{
				continue;
			}
			LauncherTube tube = item.tube;
			if (tube != null && !(tube.launcher == null))
			{
				if (!dictionary.ContainsKey(tube.launcher))
				{
					dictionary[tube.launcher] = item;
					continue;
				}
				item.gameObject.SetActive(value: false);
				list.Add(item);
			}
		}
		foreach (KeyValuePair<Weapon_ASMLauncher, UI_MissileButton> item2 in dictionary)
		{
			Weapon_ASMLauncher key = item2.Key;
			UI_MissileButton value2 = item2.Value;
			if (key.tubes == null)
			{
				continue;
			}
			LauncherTube[] tubes = key.tubes;
			foreach (LauncherTube launcherTube in tubes)
			{
				if (launcherTube?.singleMissileList != null)
				{
					for (int j = 0; j < launcherTube.singleMissileList.Count; j++)
					{
						launcherTube.singleMissileList[j].button = value2;
					}
				}
			}
		}
		foreach (UI_MissileButton item3 in list)
		{
			value.Remove(item3);
		}
		Plugin.Log.LogInfo((object)($"[Salvo-UI] merged: kept {value.Count} buttons, " + $"removed {list.Count} duplicates"));
	}
}
