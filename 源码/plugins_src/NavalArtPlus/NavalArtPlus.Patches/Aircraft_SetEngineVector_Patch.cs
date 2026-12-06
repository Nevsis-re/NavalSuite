using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Aircraft_Rts), "SetEngineVector")]
internal static class Aircraft_SetEngineVector_Patch
{
	[HarmonyPrefix]
	private static bool Prefix(Aircraft_Rts __instance)
	{
		return AircraftRtsHelpers.EnsureThisAnimator(__instance) != null;
	}
}
