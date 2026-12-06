using System.Reflection;
using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(Aircraft_Rts), "Update")]
internal static class Aircraft_Update_Patch
{
	private static readonly FieldInfo _currentPitchField = AccessTools.Field(typeof(Aircraft_Rts), "currentPitch");

	[HarmonyPostfix]
	private static void Postfix(Aircraft_Rts __instance)
	{
		float f = (float)_currentPitchField.GetValue(__instance);
		if (float.IsNaN(f) || float.IsInfinity(f))
		{
			_currentPitchField.SetValue(__instance, __instance.normalPitch);
		}
	}
}
