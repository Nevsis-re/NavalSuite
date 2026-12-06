using HarmonyLib;
using Pathfinding;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(SquadronAstarPathFinder), "OnPathComplete")]
internal static class AstarOnPathCompleteDiagPatch
{
	[HarmonyPrefix]
	private static void Prefix(Path p)
	{
		if (p != null && p.error)
		{
			Plugin.Log.LogError((object)("[FarEngagement] ★ OnPathComplete FAILED: " + p.errorLog));
		}
	}
}
