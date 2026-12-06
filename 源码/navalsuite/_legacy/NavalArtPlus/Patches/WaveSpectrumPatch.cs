using HarmonyLib;
using UnityEngine;
using AdvanceOcean;

namespace NavalArtPlus.Patches
{
    /// <summary>GPU 支持时把波浪频谱切到 GPU 模式。</summary>
    [HarmonyPatch(typeof(WaveSpectrum), "Start")]
    internal static class WaveSpectrum_ForceGPU_Patch
    {
        [HarmonyPrefix]
        static void Prefix(WaveSpectrum __instance)
        {
            bool supportsComputeShaders =
                SystemInfo.graphicsShaderLevel >= 50
                && SystemInfo.supportsComputeShaders;

            Plugin.Log.LogInfo(
                $"[WaveSpectrum] Start Prefix: " +
                $"id={__instance.GetInstanceID()}, " +
                $"oldFourierSize={__instance.fourierSize}, " +
                $"disableReadBack={__instance.disableReadBack}, " +
                $"shaderLevel={SystemInfo.graphicsShaderLevel}, " +
                $"compute={SystemInfo.supportsComputeShaders}");

            if (!supportsComputeShaders)
            {
                Plugin.Log.LogWarning("[WaveSpectrum] GPU not supported, staying CPU");
                return;
            }

            __instance.fourierSize = FOURIER_SIZE.MEDIUM_64_GPU;
            Plugin.Log.LogInfo($"[WaveSpectrum] Set to GPU. new={__instance.fourierSize}");
        }
    }
}