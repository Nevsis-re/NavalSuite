using System.Collections.Generic;
using HarmonyLib;

namespace ElectronicWarfareTweaks.Patches;

[HarmonyPatch(typeof(Mod_Manager), "LoadPartAttribute")]
internal static class ProbeAccuracyOverridePatch
{
	[HarmonyPostfix]
	private static void Postfix(bool isMod, string id, PartAttribute __result)
	{
		if (!isMod || __result == null || string.IsNullOrEmpty(id))
		{
			return;
		}
		Dictionary<string, float> probeOverrides = Plugin.GetProbeOverrides();
		if (probeOverrides.TryGetValue(id, out var value))
		{
			Probe probe = __result.GetComponent<Probe>();
			if (probe == null)
			{
				probe = __result.GetComponentInChildren<Probe>(includeInactive: true);
			}
			if (probe == null)
			{
				Plugin.Log.LogWarning((object)("[EW] id=" + id + " 命中配置，但部件上没有 Probe/Part_RangeFinder 组件，跳过。"));
				return;
			}
			float accuracyGain = probe.accuracyGain;
			probe.accuracyGain = value;
			Plugin.Log.LogInfo((object)$"[EW] {id}: Probe.accuracyGain {accuracyGain} -> {value}");
		}
	}
}
