using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Aircraft_Rts), "SetAirbrakeStatus")]
internal static class Aircraft_SetAirbrakeStatus_Patch
{
	[HarmonyPrefix]
	private static bool Prefix(Aircraft_Rts __instance)
	{
		return AircraftRtsHelpers.EnsureThisAnimator(__instance) != null;
	}
}
