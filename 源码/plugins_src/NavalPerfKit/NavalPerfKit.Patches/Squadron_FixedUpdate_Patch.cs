using HarmonyLib;
using NavalPerfKit.Core;

namespace NavalPerfKit.Patches;

[HarmonyPatch(typeof(Squadron), "FixedUpdate")]
public static class Squadron_FixedUpdate_Patch
{
	[HarmonyPrefix]
	public static void Prefix()
	{
		BoidCollisionBatcher.RunBatch();
	}
}
