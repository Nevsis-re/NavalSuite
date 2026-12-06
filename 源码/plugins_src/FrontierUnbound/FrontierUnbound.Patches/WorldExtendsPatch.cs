using HarmonyLib;
using UnityEngine;

namespace FrontierUnbound.Patches;

[HarmonyPatch(/*Could not decode attribute arguments.*/)]
internal static class WorldExtendsPatch
{
	[HarmonyPostfix]
	private static void Postfix(ref float __result)
	{
		float value = BoundsConfig.WorldScale.Value;
		if (!Mathf.Approximately(value, 1f))
		{
			__result *= value;
		}
	}
}
