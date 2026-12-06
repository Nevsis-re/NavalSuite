using System;
using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Squadron), "GetCapacity")]
internal static class SquadronPatch
{
	private static void Postfix(Aircraft_Rts.AircraftType squadronType, SquadronFormation.Type formation, int modifier, ref int __result)
	{
		int typeCapacity = Squadron.GetTypeCapacity(squadronType);
		__result = Math.Max(1, typeCapacity + modifier);
	}
}
