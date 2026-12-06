using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Squadron), "TickAttackDeploying")]
internal static class Squadron_TickAttackDeploying_RemoteBomber_Patch
{
	private static readonly HashSet<string> RemoteBomberIds = new HashSet<string> { "693", "1477" };

	private static readonly MethodInfo _delayReturningMethod = AccessTools.Method(typeof(Squadron), "DelayReturning", (Type[])null, (Type[])null);

	[HarmonyPostfix]
	private static void Postfix(Squadron __instance)
	{
		if ((UnityEngine.Object)(object)__instance == null || __instance.squadronType != Aircraft_Rts.AircraftType.Bomber || __instance.deployDelayed || !__instance.IsAttacking())
		{
			return;
		}
		List<Aircraft_Rts> planeList = __instance.planeList;
		if (planeList == null || planeList.Count == 0)
		{
			return;
		}
		Aircraft_Rts aircraft_Rts = planeList[0];
		if (aircraft_Rts == null)
		{
			return;
		}
		PartAttribute component = aircraft_Rts.GetComponent<PartAttribute>();
		if (component == null || !RemoteBomberIds.Contains(component.Id))
		{
			return;
		}
		Vector3 vector = ((!((UnityEngine.Object)(object)__instance.attackShipTarget != null)) ? __instance.manualAttackPosition : __instance.attackShipTarget.GetWorldCubeCenter());
		vector.y = 0f;
		Vector3 position = ((Component)(object)__instance).transform.position;
		position.y = 0f;
		float attackRadius = __instance.BuffedStats.AttackRadius;
		float sqrMagnitude = (vector - position).sqrMagnitude;
		Plugin.Log.LogInfo((object)$"[RemoteBomber] {component.Id} distSqr={sqrMagnitude:F0} radius²={attackRadius * attackRadius:F0}");
		if (sqrMagnitude <= attackRadius * attackRadius)
		{
			__instance.deployDelayed = true;
			if (!__instance.weaponFired)
			{
				__instance.ReleaseWeapon();
			}
			if (_delayReturningMethod != null)
			{
				IEnumerator routine = (IEnumerator)_delayReturningMethod.Invoke(__instance, null);
				((MonoBehaviour)(object)__instance).StartCoroutine(routine);
			}
		}
	}
}
