using HarmonyLib;
using UnityEngine;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Ship_Manager), "CalculateAccuracyGain")]
internal static class AccuracyGainNoCapPatch
{
	[HarmonyPrefix]
	private static bool Prefix(float gain, ref float __result)
	{
		if (!Plugin.RemoveGainCap.Value)
		{
			return true;
		}
		float num = 4f / (Mathf.Sqrt(Mathf.Max(0f, gain)) + 2f);
		if (num <= 1f)
		{
			num = 1f - (1f - num) / 4f;
		}
		__result = num;
		return false;
	}
}
