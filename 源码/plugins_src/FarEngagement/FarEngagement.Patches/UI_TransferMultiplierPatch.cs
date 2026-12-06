using HarmonyLib;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(UI_QuickBattlePanel), "TransferQuickBattleStartDistanceMultiplier")]
internal static class UI_TransferMultiplierPatch
{
	[HarmonyPrefix]
	private static bool Prefix(int value)
	{
		float num = (QuickBattle.distanceMultiplier = SpawnConfig.ForIndex(value));
		string arg = value switch
		{
			0 => "Near", 
			1 => "Middle", 
			2 => "Far", 
			3 => "Historical", 
			_ => "Unknown", 
		};
		float num2 = 8000f * num * 1.5f;
		float value2 = SpawnConfig.PathfindingBounds.Value;
		Plugin.Log.LogInfo((object)($"[FarEngagement] UI Dropdown={value} ({arg}) " + $"→ QuickBattle.distanceMultiplier = {num:F3}"));
		if (num2 > value2)
		{
			Plugin.Log.LogWarning((object)($"[FarEngagement] PathfindingBounds={value2:F0}m 不足 " + $"（估计需要 ≥{num2:F0}m），编队寻路可能仍在边界失败。" + $"请把 config 里 Bounds.PathfindingBounds 调到 {num2:F0} 或以上。"));
		}
		return false;
	}
}
