using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FrontierUnbound.Patches;

internal static class AstarConcurrencyLimitPatch
{
	[HarmonyPatch(typeof(SquadronAstarPathFinder), "StartPath")]
	internal static class StartPathThrottle
	{
		[HarmonyPrefix]
		private static bool Prefix(SquadronAstarPathFinder __instance)
		{
			if (Time.frameCount != _frame)
			{
				_frame = Time.frameCount;
				_issuedThisFrame = 0;
			}
			if (_issuedThisFrame < 8)
			{
				_issuedThisFrame++;
				return true;
			}
			if (_lastRepathField != null)
			{
				_lastRepathField.SetValue(__instance, float.NegativeInfinity);
			}
			return false;
		}
	}

	private const int MaxRequestsPerFrame = 8;

	private static int _frame = -1;

	private static int _issuedThisFrame;

	private static readonly FieldInfo _lastRepathField = AccessTools.Field(typeof(SquadronAstarPathFinder), "lastRepath");
}
