using HarmonyLib;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(Battle_Manager), "LoadQuickBattle")]
internal static class LoadQuickBattleDiagnosticPatch
{
	[HarmonyPrefix]
	private static void Prefix()
	{
		int value = SpawnConfig.OverrideTier.Value;
		if (value >= 0 && value <= 3)
		{
			float num = (QuickBattle.distanceMultiplier = SpawnConfig.ForIndex(value));
			Plugin.Log.LogInfo((object)$"[FarEngagement] LoadQuickBattle OverrideTier={value} → {num:F3}");
		}
		else
		{
			Plugin.Log.LogInfo((object)$"[FarEngagement] LoadQuickBattle distanceMultiplier = {QuickBattle.distanceMultiplier:F3}");
		}
	}
}
