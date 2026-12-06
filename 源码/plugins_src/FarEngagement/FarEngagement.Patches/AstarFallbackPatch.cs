using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FarEngagement.Patches;

[HarmonyPatch(typeof(SquadronAstarPathFinder), "UpdatePathFinding")]
internal static class AstarFallbackPatch
{
	private static readonly FieldInfo SquadronField = AccessTools.Field(typeof(SquadronAstarPathFinder), "squadron");

	private static bool _loggedOnce;

	private static int _fallbackSquadronsCount;

	[HarmonyPostfix]
	private static void Postfix(SquadronAstarPathFinder __instance)
	{
		if (__instance.path != null)
		{
			return;
		}
		Squadron squadron = SquadronField?.GetValue(__instance) as Squadron;
		if (squadron == null || !squadron.hasAuthority || squadron.status == SquadronStatus.Landing)
		{
			return;
		}
		Vector3 vector = squadron.moveTarget;
		if (squadron.IsAttacking())
		{
			vector = squadron.attackMoveTarget;
		}
		else if (squadron.status == SquadronStatus.AirCombat)
		{
			vector = squadron.airCombatPosition;
		}
		vector.y = 0f;
		Vector3 targetPosition = __instance.targetPosition;
		targetPosition.y = 0f;
		Vector3 vector2 = vector - targetPosition;
		float magnitude = vector2.magnitude;
		float num = Time.fixedDeltaTime * Time.timeScale * __instance.speed;
		if (magnitude < __instance.nextWaypointDistance + num)
		{
			__instance.reachedEndOfPath = true;
			return;
		}
		__instance.reachedEndOfPath = false;
		Vector3 vector3 = vector2 / magnitude;
		__instance.targetPosition += vector3 * __instance.speed * Time.deltaTime;
		__instance.targetRotation = Quaternion.LookRotation(vector3);
		if (!_loggedOnce)
		{
			_loggedOnce = true;
			Plugin.Log.LogInfo((object)("[FarEngagement] ★ A* fallback 首次激活（网格外直线飞行）: " + $"status={squadron.status} from|{targetPosition.magnitude:F0}| to|{vector.magnitude:F0}|"));
		}
		_fallbackSquadronsCount++;
	}
}
