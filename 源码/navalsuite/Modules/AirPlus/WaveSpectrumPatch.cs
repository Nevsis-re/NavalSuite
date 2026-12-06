using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 海面波谱：显卡支持 compute shader 时切到 GPU 傅里叶（原版默认 CPU 64，
    /// 在大场景里很吃 CPU）。不支持就保持 CPU，只记一条警告。
    /// 开关与参数在 world 表：global.waveGpu / waveFourierSize / waveMinShaderLevel。
    /// </summary>
    [HarmonyPatch(typeof(AdvanceOcean.WaveSpectrum), "Start")]
    internal static class WaveSpectrumStartPatch
    {
        private static bool _warned;

        [HarmonyPrefix]
        private static void Prefix(AdvanceOcean.WaveSpectrum __instance)
        {
            try
            {
                if (!AirPlusSettings.WaveGpu || __instance == null) return;

                var supported = SystemInfo.graphicsShaderLevel >= AirPlusSettings.WaveMinShaderLevel &&
                                SystemInfo.supportsComputeShaders;
                if (!supported)
                {
                    if (!_warned)
                    {
                        _warned = true;
                        Suite.Log.LogWarning("[AirPlus] 显卡不支持 compute shader（shaderLevel=" +
                                             SystemInfo.graphicsShaderLevel + "），海面保持 CPU 波谱");
                    }
                    return;
                }

                var oldSize = __instance.fourierSize;
                __instance.fourierSize = AirPlusSettings.WaveFourierSize;
                __instance.disableReadBack = AirPlusSettings.WaveDisableReadBack;

                Suite.Log.LogInfo("[AirPlus] 海面波谱 " + oldSize + " → " + __instance.fourierSize +
                                  "（禁用回读=" + __instance.disableReadBack + "）");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 波谱切换失败，保持原设置: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 设置面板点「应用」时，原版 ApplySettings 会把 Ocean.Spectrum.fourierSize 写回
    /// LOW_32_CPU / MEDIUM_64_CPU / HIGH_128_CPU，把 GPU 波谱悄悄覆盖回 CPU。
    /// 这里在它写完之后再切回 GPU（不改其它任何设置项）。
    /// </summary>
    [HarmonyPatch(typeof(SettingNew_Manager), "ApplySettings")]
    internal static class WaveSpectrumApplySettingsPatch
    {
        private static void Postfix()
        {
            try
            {
                if (!AirPlusSettings.WaveGpu) return;
                AdvanceOcean.Ocean ocean = AdvanceOcean.Ocean.Instance;
                if (ocean == null || ocean.Spectrum == null) return;
                if (!SystemInfo.supportsComputeShaders ||
                    SystemInfo.graphicsShaderLevel < AirPlusSettings.WaveMinShaderLevel) return;

                bool changed = false;
                if (ocean.Spectrum.fourierSize != AirPlusSettings.WaveFourierSize)
                {
                    ocean.Spectrum.fourierSize = AirPlusSettings.WaveFourierSize;
                    changed = true;
                }
                if (ocean.Spectrum.disableReadBack != AirPlusSettings.WaveDisableReadBack)
                {
                    ocean.Spectrum.disableReadBack = AirPlusSettings.WaveDisableReadBack;
                    changed = true;
                }
                if (changed)
                {
                    Suite.Log.LogInfo("[AirPlus] 设置已应用：海面波谱重新切回 " + ocean.Spectrum.fourierSize +
                                      "（禁用回读=" + ocean.Spectrum.disableReadBack + "）");
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 应用设置后恢复 GPU 波谱失败: " + e.Message);
            }
        }
    }
}
