using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Text), "set_text")]
internal static class Text_SetText_Cache_Patch
{
	private static readonly ConditionalWeakTable<Text, string> _cache = new ConditionalWeakTable<Text, string>();

	[HarmonyPrefix]
	private static bool Prefix(Text __instance, string value)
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
