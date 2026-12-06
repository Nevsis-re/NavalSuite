using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Ship_Manager), "InitializeShip")]
public static class ShipManagerInitPatch
{
	private static void Postfix(Ship_Manager __instance)
	{
		if ((Object)(object)__instance == null)
		{
			return;
		}
		HashSet<string> ewPartIdSet = Plugin.GetEwPartIdSet();
		if (ewPartIdSet.Count == 0)
		{
			return;
		}
		PartAttribute[] componentsInChildren = ((Component)(object)__instance).GetComponentsInChildren<PartAttribute>(true);
		if (componentsInChildren == null || componentsInChildren.Length == 0)
		{
			return;
		}
		List<PartAttribute> list = new List<PartAttribute>();
		List<string> list2 = new List<string>();
		PartAttribute[] array = componentsInChildren;
		foreach (PartAttribute partAttribute in array)
		{
			if (!(partAttribute == null))
			{
				string id = partAttribute.Id;
				if (!string.IsNullOrEmpty(id) && ewPartIdSet.Contains(id))
				{
					list.Add(partAttribute);
					list2.Add(id);
				}
			}
		}
		if (list.Count == 0)
		{
			Plugin.Log.LogInfo((object)("[EW] Ship '" + ((Object)(object)__instance).name + "': no EW part matched. " + $"Ship part count = {componentsInChildren.Length}"));
			return;
		}
		EwRegistry.Register(__instance, list.ToArray());
		Plugin.Log.LogInfo((object)("[EW] Ship '" + ((Object)(object)__instance).name + "' registered EW parts=[" + string.Join(",", list2.ToArray()) + "]"));
	}
}
