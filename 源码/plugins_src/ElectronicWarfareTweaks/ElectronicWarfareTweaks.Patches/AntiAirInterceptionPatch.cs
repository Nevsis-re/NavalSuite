using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Weapon_GenericMissile), "UserCode_CmdInterception__Boolean")]
internal static class AntiAirInterceptionPatch
{
	[HarmonyPrefix]
	private static void Prefix(Weapon_GenericMissile __instance, ref bool calculateDamage, out float __state)
	{
		__state = -1f;
		if ((Object)(object)__instance == null)
		{
			return;
		}
		Plugin.Log.LogInfo((object)($"[EW] CmdInterception: warhead={__instance.warhead}, " + $"calcDmg={calculateDamage}, target=" + ((__instance.target != null) ? __instance.target.name : "null")));
		if (!calculateDamage || __instance.warhead != Weapon_ASMLauncher.WarheadType.AA)
		{
			return;
		}
		Transform target = __instance.target;
		if (target == null)
		{
			return;
		}
		if (!TryResolveTargetTeam(target, out var team))
		{
			Plugin.Log.LogInfo((object)"[EW] target team unresolved, skip.");
			return;
		}
		if (!EwRegistry.HasActiveEwOnTeam(team))
		{
			Plugin.Log.LogInfo((object)$"[EW] team {team} has no active EW, skip.");
			return;
		}
		float num = Mathf.Clamp01(Plugin.AntiAirSuppressRatio.Value);
		if (!(num <= 0f))
		{
			__state = __instance.interceptionRate;
			__instance.interceptionRate = __state * (1f - num);
			Plugin.Log.LogInfo((object)($"[EW] AA interception vs team {team}: " + $"{__state:0.0} -> {__instance.interceptionRate:0.0} (suppress={num:0.00})"));
		}
	}

	[HarmonyPostfix]
	private static void Postfix(Weapon_GenericMissile __instance, float __state)
	{
		if (__state >= 0f && (Object)(object)__instance != null)
		{
			__instance.interceptionRate = __state;
		}
	}

	private static bool TryResolveTargetTeam(Transform target, out int team)
	{
		team = -1;
		Ship_Manager component = target.GetComponent<Ship_Manager>();
		if ((Object)(object)component != null)
		{
			team = component.team;
			return true;
		}
		Weapon_GenericMissile component2 = target.GetComponent<Weapon_GenericMissile>();
		if ((Object)(object)component2 != null && (Object)(object)component2.producer != null)
		{
			team = component2.producer.team;
			return true;
		}
		Squadron component3 = target.GetComponent<Squadron>();
		if ((Object)(object)component3 != null && component3.owner != null)
		{
			team = component3.owner.Team;
			return true;
		}
		return false;
	}
}
