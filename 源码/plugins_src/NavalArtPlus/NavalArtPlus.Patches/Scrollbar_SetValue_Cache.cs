using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Scrollbar), "set_value")]
internal static class Scrollbar_SetValue_Cache
{
	private static readonly ConditionalWeakTable<Scrollbar, FloatBox> _cache = new ConditionalWeakTable<Scrollbar, FloatBox>();

	[HarmonyPrefix]
	private static bool Prefix(Scrollbar __instance, float value)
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
