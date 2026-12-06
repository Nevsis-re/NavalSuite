using HarmonyLib;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Ship_Manager), "OnDestroy")]
public static class ShipManagerDestroyPatch
{
	private static void Prefix(Ship_Manager __instance)
	{
		EwRegistry.Unregister(__instance);
	}
}
