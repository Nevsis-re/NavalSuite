using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Graphic), "set_color")]
internal static class Graphic_SetColor_Cache
{
	private static readonly ConditionalWeakTable<Graphic, ColorBox> _cache = new ConditionalWeakTable<Graphic, ColorBox>();

	[HarmonyPrefix]
	private static bool Prefix(Graphic __instance, Color value)
	{
		if (_cache.TryGetValue(__instance, out var value2) && value2.Value == value)
		{
			return false;
		}
		_cache.Remove(__instance);
		_cache.Add(__instance, new ColorBox
		{
			Value = value
		});
		return true;
	}
}
