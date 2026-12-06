using System;
using HarmonyLib;
using Pathfinding;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(Battle_Manager), "StartBattle")]
internal static class AstarGridDumpPatch
{
	[HarmonyPostfix]
	private static void Postfix()
	{
		AstarPath active = AstarPath.active;
		if (active == null)
		{
			Plugin.Log.LogWarning((object)"[FarEngagement] AstarPath.active == null");
			return;
		}
		NavGraph[] graphs = active.data.graphs;
		if (graphs == null)
		{
			Plugin.Log.LogWarning((object)"[FarEngagement] graphs == null");
			return;
		}
		Plugin.Log.LogInfo((object)$"[FarEngagement] === A* 网格 ({graphs.Length} 个 graph) ===");
		for (int i = 0; i < graphs.Length; i++)
		{
			NavGraph navGraph = graphs[i];
			if (navGraph == null)
			{
				Plugin.Log.LogInfo((object)$"  graph[{i}]: null");
			}
			else if (navGraph is GridGraph gridGraph)
			{
				float num = (float)gridGraph.width * gridGraph.nodeSize;
				float num2 = (float)gridGraph.depth * gridGraph.nodeSize;
				Plugin.Log.LogInfo((object)($"  graph[{i}] GridGraph: center={gridGraph.center} " + $"width={gridGraph.width} depth={gridGraph.depth} nodeSize={gridGraph.nodeSize}"));
				Plugin.Log.LogInfo((object)($"    世界跨度 = {num:F0}m × {num2:F0}m | " + $"中心覆盖半径 ≈ {Math.Min(num, num2) / 2f:F0}m"));
			}
			else
			{
				Plugin.Log.LogInfo((object)$"  graph[{i}] {navGraph.GetType().Name}");
			}
		}
	}
}
