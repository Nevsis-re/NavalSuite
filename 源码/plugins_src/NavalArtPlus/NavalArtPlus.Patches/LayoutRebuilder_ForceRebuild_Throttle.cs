using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(LayoutRebuilder), "ForceRebuildLayoutImmediate")]
internal static class LayoutRebuilder_ForceRebuild_Throttle
{
	private const int Interval = 4;

	private static int _counter;

	[HarmonyPrefix]
	private static bool Prefix()
	{
		_counter++;
		if (_counter >= 4)
		{
			_counter = 0;
			return true;
		}
		return false;
	}
}
