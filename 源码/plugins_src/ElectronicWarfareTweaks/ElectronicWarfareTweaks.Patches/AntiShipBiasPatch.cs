using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Weapon_GenericMissile), "FixedUpdate")]
internal static class AntiShipBiasPatch
{
	private class BiasState
	{
		public bool Rolled;

		public bool Triggered;

		public Transform OriginalTarget;

		public GameObject FakeTarget;

		public float Sign;
	}

	private static readonly ConditionalWeakTable<Weapon_GenericMissile, BiasState> _states = new ConditionalWeakTable<Weapon_GenericMissile, BiasState>();

	[HarmonyPrefix]
	private static void Prefix(Weapon_GenericMissile __instance)
	{
		if ((Object)(object)__instance == null || __instance.isHit)
		{
			return;
		}
		Weapon_ASMLauncher.WarheadType warhead = __instance.warhead;
		Weapon_ASMLauncher.WarheadType warheadType = warhead;
		if ((uint)warheadType > 1u && warheadType != Weapon_ASMLauncher.WarheadType.AP)
		{
			return;
		}
		Transform target = __instance.target;
		if (target == null)
		{
			return;
		}
		BiasState orCreateValue = _states.GetOrCreateValue(__instance);
		if (orCreateValue.Triggered)
		{
			UpdateFakeTarget(__instance, orCreateValue);
		}
		else
		{
			if (orCreateValue.Rolled)
			{
				return;
			}
			Ship_Manager component = target.GetComponent<Ship_Manager>();
			if ((Object)(object)component == null || !EwRegistry.HasActiveEwOnTeam(component.team))
			{
				return;
			}
			float num = Vector3.Distance(((Component)(object)__instance).transform.position, target.position);
			float value = Plugin.AntiShipBiasStartDistance.Value;
			if (num > value)
			{
				return;
			}
			orCreateValue.Rolled = true;
			orCreateValue.OriginalTarget = target;
			float num2 = Mathf.Clamp01(Plugin.AntiShipMissChance.Value);
			if (Random.value >= num2)
			{
				Plugin.Log.LogInfo((object)("[EW] ASM bias not triggered: " + ((Object)(object)__instance).name));
				return;
			}
			orCreateValue.Triggered = true;
			GameObject gameObject = (orCreateValue.FakeTarget = new GameObject("EW_FakeTarget"));
			Vector3 vector = target.position - ((Component)(object)__instance).transform.position;
			vector.y = 0f;
			if (vector.sqrMagnitude < 0.01f)
			{
				vector = Vector3.forward;
			}
			vector = vector.normalized;
			if (Vector3.Cross(vector, Vector3.up).normalized.sqrMagnitude < 0.01f)
			{
				Vector3 right = Vector3.right;
			}
			orCreateValue.Sign = ((Random.value < 0.5f) ? (-1f) : 1f);
			UpdateFakeTarget(__instance, orCreateValue);
			__instance.target = gameObject.transform;
			__instance.targetLocalOffset = Vector3.zero;
			Plugin.Log.LogInfo((object)("[EW] ASM bias triggered: " + ((Object)(object)__instance).name + " " + $"fakePos={gameObject.transform.position} dist={num:0}"));
		}
	}

	private static void UpdateFakeTarget(Weapon_GenericMissile missile, BiasState state)
	{
		if (!(state.FakeTarget == null) && !(state.OriginalTarget == null))
		{
			Vector3 vector = state.OriginalTarget.position - ((Component)(object)missile).transform.position;
			vector.y = 0f;
			if (vector.sqrMagnitude < 0.01f)
			{
				vector = Vector3.forward;
			}
			vector = vector.normalized;
			Vector3 vector2 = Vector3.Cross(vector, Vector3.up).normalized;
			if (vector2.sqrMagnitude < 0.01f)
			{
				vector2 = Vector3.right;
			}
			float value = Plugin.AntiShipBiasDistance.Value;
			Vector3 position = state.OriginalTarget.position + vector2 * state.Sign * value;
			position.y = Mathf.Max(0.5f, state.OriginalTarget.position.y);
			state.FakeTarget.transform.position = position;
		}
	}
}
