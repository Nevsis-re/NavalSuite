using HarmonyLib;
using NavalPerfKit.Core;
using UnityEngine;

namespace NavalPerfKit.Patches;

[HarmonyPatch(typeof(Boid_Entity))]
public static class BoidEntity_Collision_Patch
{
	[HarmonyPatch("IsHeadingForCollision")]
	[HarmonyPrefix]
	public static bool IsHeadingForCollision_Prefix(Boid_Entity __instance, ref bool __result)
	{
		if (BoidCollisionCache.TryGet(__instance, out var r))
		{
			__result = r.HasCollision;
			return false;
		}
		return true;
	}

	[HarmonyPatch("ObstacleRays")]
	[HarmonyPrefix]
	public static bool ObstacleRays_Prefix(Boid_Entity __instance, ref Vector3 __result)
	{
		if (BoidCollisionCache.TryGet(__instance, out var r) && r.SafeDirectionValid)
		{
			__result = r.SafeDirection;
			return false;
		}
		return true;
	}
}
