using AdvanceOcean;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(WaveSpectrum), "Start")]
internal static class WaveSpectrum_ForceGPU_Patch
{
	[HarmonyPrefix]
	private static void Prefix(WaveSpectrum __instance)
	{
		bool flag = SystemInfo.graphicsShaderLevel >= 50 && SystemInfo.supportsComputeShaders;
		Plugin.Log.LogInfo((object)("[WaveSpectrum] Start Prefix: " + $"id={__instance.GetInstanceID()}, " + $"oldFourierSize={__instance.fourierSize}, " + $"disableReadBack={__instance.disableReadBack}, " + $"shaderLevel={SystemInfo.graphicsShaderLevel}, " + $"compute={SystemInfo.supportsComputeShaders}"));
		if (!flag)
		{
			Plugin.Log.LogWarning((object)"[WaveSpectrum] GPU not supported, staying CPU");
			return;
		}
		__instance.fourierSize = FOURIER_SIZE.MEDIUM_64_GPU;
		Plugin.Log.LogInfo((object)$"[WaveSpectrum] Set to GPU. new={__instance.fourierSize}");
	}
}
