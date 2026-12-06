using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(TMP_Text), "set_text")]
internal static class TMPText_SetText_Cache_Patch
{
	private static readonly ConditionalWeakTable<TMP_Text, string> _cache = new ConditionalWeakTable<TMP_Text, string>();

	[HarmonyPrefix]
	private static bool Prefix(TMP_Text __instance, string value)
	{
		if (_cache.TryGetValue(__instance, out var value2) && value2 == value)
		{
			return false;
		}
		_cache.Remove(__instance);
		_cache.Add(__instance, value);
		return true;
	}
}
