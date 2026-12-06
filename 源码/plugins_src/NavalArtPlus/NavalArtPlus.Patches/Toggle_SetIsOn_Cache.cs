using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UI;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Toggle), "set_isOn")]
internal static class Toggle_SetIsOn_Cache
{
	private static readonly ConditionalWeakTable<Toggle, BoolBox> _cache = new ConditionalWeakTable<Toggle, BoolBox>();

	[HarmonyPrefix]
	private static bool Prefix(Toggle __instance, bool value)
	{
		if (_cache.TryGetValue(__instance, out var value2) && value2.Value == value)
		{
			return false;
		}
		_cache.Remove(__instance);
		_cache.Add(__instance, new BoolBox
		{
			Value = value
		});
		return true;
	}
}
