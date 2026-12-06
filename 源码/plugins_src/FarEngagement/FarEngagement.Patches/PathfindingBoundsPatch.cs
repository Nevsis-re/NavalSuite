using HarmonyLib;

namespace FarEngagement.Patches;

[HarmonyPatch(/*Could not decode attribute arguments.*/)]
internal static class PathfindingBoundsPatch
{
	private static bool _logged;

	[HarmonyPostfix]
	private static void Postfix(ref float __result)
	{
		float value = SpawnConfig.PathfindingBounds.Value;
		if (!(__result >= value))
		{
			float num = __result;
			__result = value;
			if (!_logged)
			{
				_logged = true;
				Plugin.Log.LogInfo((object)($"[FarEngagement] WorldExtendsForPathfinding: {num:F0}m → {__result:F0}m " + $"(A* 网格面积 ≈ ×{__result / num * (__result / num):F1})"));
				Plugin.Log.LogWarning((object)"[FarEngagement] 进战斗场景瞬间可能因为 A* 网格 Scan() 卡顿数秒，且内存占用会上升。如不满意请调低 Bounds.PathfindingBounds。");
			}
		}
	}
}
