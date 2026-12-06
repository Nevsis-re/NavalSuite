using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Image), "set_fillAmount")]
internal static class Image_SetFillAmount_Cache
{
	private static readonly ConditionalWeakTable<Image, FloatBox> _cache = new ConditionalWeakTable<Image, FloatBox>();

	[HarmonyPrefix]
	private static bool Prefix(Image __instance, float value)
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
