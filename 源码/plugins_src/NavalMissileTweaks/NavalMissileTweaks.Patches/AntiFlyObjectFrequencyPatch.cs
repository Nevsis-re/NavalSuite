using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(OtherWeapon_Manager), "CororAntiFlyObject")]
internal static class AntiFlyObjectFrequencyPatch
{
	[HarmonyPrefix]
	private static bool Prefix(OtherWeapon_Manager __instance, ref IEnumerator __result)
	{
		if (Mathf.Approximately(Plugin.AntiFlyObjectInterval.Value, 1f))
		{
			return true;
		}
		__result = FastLoop(__instance);
		return false;
	}

	private static IEnumerator FastLoop(OtherWeapon_Manager mgr)
	{
		float seconds = Mathf.Max(0.05f, Plugin.AntiFlyObjectInterval.Value);
		WaitForSeconds wait = new WaitForSeconds(seconds);
		MethodInfo updateMethod = AccessTools.Method(typeof(OtherWeapon_Manager), "AntiFlyObjectUpdate", (Type[])null, (Type[])null);
		while (mgr.shipManager != null && mgr.shipManager.isAlive)
		{
			yield return wait;
			if (mgr.shipManager == null || !mgr.shipManager.isAlive)
			{
				break;
			}
			updateMethod.Invoke(mgr, null);
		}
	}
}
