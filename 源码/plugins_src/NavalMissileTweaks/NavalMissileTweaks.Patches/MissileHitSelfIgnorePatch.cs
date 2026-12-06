using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(Weapon_GenericMissile), "Hit")]
internal static class MissileHitSelfIgnorePatch
{
	[HarmonyPrefix]
	private static bool Prefix(Weapon_GenericMissile __instance, RaycastHit hit)
	{
		if (__instance == null)
		{
			return true;
		}
		if (__instance.warhead == Weapon_ASMLauncher.WarheadType.AA)
		{
			return true;
		}
		if (__instance.producer == null)
		{
			return true;
		}
		if (hit.transform == null)
		{
			return true;
		}
		Ship_Manager componentInParent = hit.transform.GetComponentInParent<Ship_Manager>();
		if (componentInParent != null && componentInParent == __instance.producer)
		{
			return false;
		}
		return true;
	}
}
