using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FrontierUnbound.Patches;

[HarmonyPatch(typeof(SquadronAstarPathFinder), "UpdatePathFinding")]
internal static class AstarThrottlePatch
{
	private const float IdleRepath = 2f;

	private const float CombatRepath = 0.5f;

	private const float EnteringRepath = 1f;

	private static readonly FieldInfo _squadronField = AccessTools.Field(typeof(SquadronAstarPathFinder), "squadron");

	[HarmonyPrefix]
	private static void Prefix(SquadronAstarPathFinder __instance)
	{
		if (_squadronField == null)
		{
			return;
		}
		Squadron squadron = _squadronField.GetValue(__instance) as Squadron;
		if (!((Object)(object)squadron == null))
		{
			switch (squadron.status)
			{
			case SquadronStatus.AttackInPositioning:
			case SquadronStatus.AttackDeploying:
			case SquadronStatus.AirCombat:
			case SquadronStatus.EscapingAirCombat:
			case SquadronStatus.Strafing:
			case SquadronStatus.BZStrafing:
				__instance.repathRate = 0.5f;
				break;
			case SquadronStatus.Entering:
			case SquadronStatus.Returning:
			case SquadronStatus.Landing:
				__instance.repathRate = 1f;
				break;
			default:
				__instance.repathRate = 2f;
				break;
			}
		}
	}
}
