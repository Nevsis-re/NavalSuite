using HarmonyLib;
using Mirror;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(Weapon_ASMLauncher), "Launch")]
internal static class DynamicInterceptionRatePatch
{
	private const float Mach1 = 340f;

	[HarmonyPostfix]
	private static void Postfix(Weapon_GenericMissile weaponCompo, MissileTarget mt)
	{
		if (Plugin.EnableDynamicInterception.Value && !(weaponCompo == null) && weaponCompo.warhead == Weapon_ASMLauncher.WarheadType.AA && mt.mode == MissileTarget.Mode.FlyObjects)
		{
			float flyObjectSpeed = GetFlyObjectSpeed(mt.networkIndex);
			if (!(flyObjectSpeed <= 340f))
			{
				float num = 340f / flyObjectSpeed;
				float num2 = num * num * num;
				float interceptionRate = weaponCompo.interceptionRate;
				float num3 = Mathf.Max(Plugin.MinInterceptionRate.Value, interceptionRate * num2);
				Plugin.Log.LogInfo((object)($"[DynamicIntercept] speed={flyObjectSpeed:F1}m/s " + $"({flyObjectSpeed / 340f:F2}Ma) " + $"{interceptionRate:F1}% → {num3:F2}% (x{num2:F4})"));
				weaponCompo.interceptionRate = num3;
			}
		}
	}

	private static float GetFlyObjectSpeed(uint netId)
	{
		GameObject gameObject = TryGetSpawned(netId);
		if (gameObject == null)
		{
			return 0f;
		}
		FlyObjects component = gameObject.GetComponent<FlyObjects>();
		if (!(component != null))
		{
			return 0f;
		}
		return component.GetSpeed().magnitude;
	}

	private static GameObject TryGetSpawned(uint netId)
	{
		if (NetworkClient.spawned != null && NetworkClient.spawned.TryGetValue(netId, out var value) && value != null)
		{
			return value.gameObject;
		}
		if (NetworkServer.spawned != null && NetworkServer.spawned.TryGetValue(netId, out var value2) && value2 != null)
		{
			return value2.gameObject;
		}
		return null;
	}
}
