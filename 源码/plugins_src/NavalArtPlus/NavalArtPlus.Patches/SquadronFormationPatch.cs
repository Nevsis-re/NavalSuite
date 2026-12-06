using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(SquadronFormation), "GetPosition")]
internal static class SquadronFormationPatch
{
	private static readonly FieldInfo _formationMapField = AccessTools.Field(typeof(SquadronFormation), "formationMap");

	private static readonly FieldInfo _slotsField = AccessTools.Field(AccessTools.Inner(typeof(SquadronFormation), "Data"), "Slots");

	private static bool Prefix(SquadronFormation.Type type, int index, ref Vector3 __result)
	{
		if (!(_formationMapField.GetValue(null) is IDictionary dictionary))
		{
			__result = Vector3.zero;
			return false;
		}
		if (!dictionary.Contains(type))
		{
			__result = Vector3.zero;
			return false;
		}
		object obj = dictionary[type];
		if (!(_slotsField.GetValue(obj) is Vector3[] array) || array.Length == 0)
		{
			__result = Vector3.zero;
			return false;
		}
		if (index < 0)
		{
			__result = Vector3.zero;
			return false;
		}
		if (index < array.Length)
		{
			__result = array[index];
			return false;
		}
		Vector3 vector = array[^1];
		int num = index - array.Length + 1;
		int num2 = (num + 1) / 2;
		__result = new Vector3(((num % 2 == 1) ? (-1f) : 1f) * (Mathf.Abs(vector.x) + 15f * (float)num2), vector.y, vector.z - 20f * (float)num2);
		return false;
	}
}
