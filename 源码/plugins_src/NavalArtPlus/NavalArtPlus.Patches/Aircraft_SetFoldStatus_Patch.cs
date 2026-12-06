using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Aircraft_Rts), "SetFoldStatus")]
internal static class Aircraft_SetFoldStatus_Patch
{
	[HarmonyPrefix]
	private static bool Prefix(Aircraft_Rts __instance)
	{
		if (!__instance.Foldable)
		{
			return false;
		}
		return AircraftRtsHelpers.EnsureThisAnimator(__instance) != null;
	}
}
