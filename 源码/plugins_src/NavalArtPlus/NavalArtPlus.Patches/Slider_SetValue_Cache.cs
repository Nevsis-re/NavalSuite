using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Slider), "set_value")]
internal static class Slider_SetValue_Cache
{
	private static readonly ConditionalWeakTable<Slider, FloatBox> _cache = new ConditionalWeakTable<Slider, FloatBox>();

	[HarmonyPrefix]
	private static bool Prefix(Slider __instance, float value)
	{
		if (_cache.TryGetValue(__instance, out var value2) && value2.Value == value)
		{
			return false;
		}
		_cache.Remove(__instance);
		_cache.Add(__instance, new FloatBox
		{
			Value = value
		});
		return true;
	}
}
