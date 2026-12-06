using HarmonyLib;

namespace FrontierUnbound.Patches;

[HarmonyPatch(typeof(Squadron), "StrafingDamageFrame")]
internal static class StrafingDamageBudgetPatch
{
	[HarmonyPrefix]
	private static bool Prefix()
	{
		if (FrameBudget.Exhausted)
		{
			return false;
		}
		return true;
	}
}
