using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(SquadronAstarPathFinder), "StartPath")]
internal static class AstarStartPathDiagPatch
{
	private static readonly FieldInfo SquadronField = AccessTools.Field(typeof(SquadronAstarPathFinder), "squadron");

	[HarmonyPrefix]
	private static void Prefix(SquadronAstarPathFinder __instance)
	{
		try
		{
			Squadron squadron = SquadronField?.GetValue(__instance) as Squadron;
			if (!(squadron == null))
			{
				Vector3 targetPosition = __instance.targetPosition;
				Vector3 vector = squadron.moveTarget;
				if (squadron.IsAttacking())
				{
					vector = squadron.attackMoveTarget;
				}
				else if (squadron.status == SquadronStatus.AirCombat)
				{
					vector = squadron.airCombatPosition;
				}
				Plugin.Log.LogInfo((object)($"[FarEngagement] StartPath status={squadron.status} " + $"start|{new Vector2(targetPosition.x, targetPosition.z).magnitude:F0}| " + $"end|{new Vector2(vector.x, vector.z).magnitude:F0}|"));
			}
		}
		catch
		{
		}
	}
}
