using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Image), "set_sprite")]
internal static class Image_SetSprite_Cache
{
	private static readonly ConditionalWeakTable<Image, SpriteBox> _cache = new ConditionalWeakTable<Image, SpriteBox>();

	[HarmonyPrefix]
	private static bool Prefix(Image __instance, Sprite value)
	{
		if (_cache.TryGetValue(__instance, out var value2) && value2.Value == value)
		{
			return false;
		}
		_cache.Remove(__instance);
		_cache.Add(__instance, new SpriteBox
		{
			Value = value
		});
		return true;
	}
}
