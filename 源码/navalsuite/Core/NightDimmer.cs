using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 战斗夜景与光照氛围（m19680 起；m23306 大改；m23450 收敛为“只改战斗中的夜晚”；
    /// m00727 之后再次压暗，专门适配夜里的舰船阴影）。
    ///
    /// 用户要求：不是把整个游戏压暗，而是**只有战斗里的夜晚**更暗、明暗与光影更明显；
    /// 船坞/菜单/画廊保持原样。
    ///
    /// 游戏侧的黑夜逻辑（阅读 `ilspy_new\TOD_Sky.cs` 得到）：
    ///   · `TOD_Sky.cs:1159-1169` 每帧算光照：`IsNight=true` 时
    ///     `shadowStrength = Night.ShadowStrength; intensity = Mathf.Lerp(0f, Night.LightIntensity, MoonVisibility);`
    ///     —— 也就是夜里唯一的方向光就是月亮，它的强度与阴影硬度全靠这两个字段；
    ///   · `TOD_Sky.cs:354` 环境光 = `Mathf.Lerp(Night.AmbientMultiplier, Day.AmbientMultiplier, LerpValue)`；
    ///   · `TOD_Sky.cs:393` 反射强度 = `Mathf.Lerp(Night.ReflectionMultiplier, Day.ReflectionMultiplier, LerpValue)`；
    ///   · `TOD_Sky.UpdateAmbient()` 之后才把 AmbientColor 写进 RenderSettings，所以补丁用 Postfix 再乘一次系数；
    ///   · `TOD_LightAtNight.cs:14` 夜间灯光组按 `IsNight` 开关，属于“灯”，不是环境光，本类不动它。
    ///
    /// 做法：
    ///   1. 只在战斗里（RunTime_Manager 有舰船）才动 TOD_Sky 的公开参数；
    ///   2. 首次改之前记下原值，离开战斗立刻还原，界面不会残留变暗；
    ///   3. UpdateAmbient 之后乘系数兜底（对抗别的脚本写回）；
    ///   4. 月光直射与阴影强度单独给系数：夜里环境压暗之后，把月亮调弱、阴影调软，
    ///      舰船轮廓才有“夜里该有的”明暗，而不是白天级别的硬阴影。
    /// </summary>
    internal static class NightDimmer
    {
        private const string LogTag = "[夜景] ";

        /// <summary>
        /// 夜晚环境光系数：1 = 原版。**写死、不做成配置项**；0.22 是舰船还能看清轮廓、
        /// 但夜里明显偏暗的值（用户认可的那一版）。
        /// </summary>
        internal const float Factor = 0.22f;

        /// <summary>
        /// 背景（天空/海面/雾）压暗系数：只压 TOD_Sky 的大气亮度、天顶强度和雾色，
        /// 不碰月光直射与环境光，所以舰船本身不会再变暗，只有天与海变黑。
        /// 用户要求：舰船已经够暗了，要压的是作为背景的天和海。写死，不做成配置项。
        /// </summary>
        internal const float SkyScale = 0.32f;

        /// <summary>夜间月光直射强度系数：1 = TOD_Sky 原值（默认 0.14），0.6 ≈ 0.084。general.nightLightScale。</summary>
        internal static float LightScale = 0.60f;

        /// <summary>夜间月光阴影强度：1 = 原版硬阴影，0.55 = 夜里更柔。general.nightShadowStrength。</summary>
        internal static float ShadowStrength = 0.55f;

        /// <summary>夜间环境反射系数：1 = 原版，0.35 = 夜里水面/船壳反光更暗。general.nightReflection。</summary>
        internal static float ReflectionScale = 0.35f;

        /// <summary>是否启用夜间调暗。</summary>
        internal static bool Enabled = true;

        private static bool _logged;
        private static bool _applied;
        private static float _nextTune;
        private static string _lastScene;

        // 首次改动前的原值快照（退出战斗时按原值还原，而不是写死常量）。
        private static bool _snapTaken;
        private static float _origLight = 0.1f;
        private static float _origShadow = 1f;
        private static float _origReflection = 1f;
        private static float _origSaturation = 1f;
        private static float _origBrightness = 1f;
        private static float _origZenithIntensity = 1f;

        /// <summary>每帧由 Plugin 调用；战斗里每 2 秒对一次参数，离开战斗还原。</summary>
        internal static void Tick()
        {
            if (!Enabled) return;
            float now = Time.unscaledTime;
            string scene = "";
            try { scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name; } catch { }
            if (now < _nextTune && scene == _lastScene) return;
            _nextTune = now + 2f;
            _lastScene = scene;

            if (InBattle()) Apply();
            else Restore();
        }

        /// <summary>是否在战斗里：有运行时管理器、有舰船。</summary>
        internal static bool InBattle()
        {
            try
            {
                if (RunTime_Manager.instance == null) return false;
                var ships = RunTime_Manager.instance.ships;
                return ships != null && ships.Count > 0;
            }
            catch { return false; }
        }

        private static void Apply()
        {
            try
            {
                TOD_Sky sky = TOD_Sky.Instance;
                if (sky == null) return;

                if (sky.Night != null)
                {
                    if (!_snapTaken)
                    {
                        _snapTaken = true;
                        _origLight = sky.Night.LightIntensity;
                        _origShadow = sky.Night.ShadowStrength;
                        _origReflection = sky.Night.ReflectionMultiplier;
                    }
                    sky.Night.ReflectionMultiplier = Mathf.Clamp(ReflectionScale, 0.05f, 1f);
                    sky.Night.ShadowStrength = Mathf.Clamp(ShadowStrength, 0f, 1f);
                    // 月光保留一点：环境压暗、直射保留，夜里才有明确的明暗边界；
                    // 但不能再按白天强度打光，否则船体阴影看起来像下午。
                    sky.Night.LightIntensity = Mathf.Clamp(_origLight, 0.02f, 0.5f) * Mathf.Clamp(LightScale, 0.1f, 2f);
                }
                if (sky.Day != null) sky.Day.ShadowStrength = 1f;
                if (sky.Ambient != null)
                {
                    if (!_snapTaken) _origSaturation = sky.Ambient.Saturation;
                    sky.Ambient.Saturation = 1.12f;
                }

                // 背景压暗：只动大气亮度与天顶强度（决定天空底色和海面反射的天空光），
                // 不碰 LightIntensity / AmbientMultiplier，所以舰船本身的明暗不会被再压一次。
                if (sky.Atmosphere != null)
                {
                    if (!_snapTaken)
                    {
                        _origBrightness = sky.Atmosphere.Brightness;
                        _origZenithIntensity = sky.Atmosphere.ZenithIntensity;
                    }
                    sky.Atmosphere.Brightness = Mathf.Max(0f, _origBrightness) * Mathf.Clamp(SkyScale, 0.05f, 1f);
                    sky.Atmosphere.ZenithIntensity = Mathf.Max(0f, _origZenithIntensity) * Mathf.Clamp(SkyScale, 0.05f, 1f);
                }
                _applied = true;

                if (!_logged)
                {
                    _logged = true;
                    if (Suite.Log != null)
                        Suite.Log.LogInfo(LogTag + "战斗夜景已生效：夜环境光 " + Factor.ToString("0.00")
                            + " 倍（写死，不开放配置）"
                            + "、背景压暗 ×" + SkyScale.ToString("0.00")
                            + "（大气亮度 " + _origBrightness.ToString("0.00") + " → " + (Mathf.Max(0f, _origBrightness) * Mathf.Clamp(SkyScale, 0.05f, 1f)).ToString("0.00")
                            + "，雾色同步；天与海变暗，舰船照明不变）"
                            + "、月光直射 ×" + Mathf.Clamp(LightScale, 0.1f, 2f).ToString("0.00")
                            + "（" + (Mathf.Clamp(_origLight, 0.02f, 0.5f) * Mathf.Clamp(LightScale, 0.1f, 2f)).ToString("0.000") + "）"
                            + "、月光阴影 " + Mathf.Clamp(ShadowStrength, 0f, 1f).ToString("0.00")
                            + "、夜间反射 ×" + Mathf.Clamp(ReflectionScale, 0.05f, 1f).ToString("0.00")
                            + "（只作用于战斗，船坞/菜单保持原版；nightLightScale / nightShadowStrength / nightReflection 可调）");
                }
            }
            catch (Exception) { }
        }

        private static void Restore()
        {
            if (!_applied) return;
            _applied = false;
            try
            {
                TOD_Sky sky = TOD_Sky.Instance;
                if (sky == null) return;
                if (sky.Night != null)
                {
                    sky.Night.ReflectionMultiplier = _origReflection;
                    sky.Night.ShadowStrength = _origShadow;
                    sky.Night.LightIntensity = _origLight;
                }
                if (sky.Ambient != null) sky.Ambient.Saturation = _origSaturation;
                if (sky.Atmosphere != null)
                {
                    sky.Atmosphere.Brightness = _origBrightness;
                    sky.Atmosphere.ZenithIntensity = _origZenithIntensity;
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// 天空穹顶本身：TOD_Sky 每帧在 UpdateShaderProperties 里把
        /// TOD_MoonSkyColor / TOD_SunSkyColor / TOD_MoonCloudColor / TOD_SunCloudColor /
        /// TOD_ZenithColor / TOD_AmbientColor / TOD_GroundColor / TOD_FogColor 写成全局。
        /// 大气亮度系数对这些着色的影响有限（实测只暗 1 成），所以在这里把这些“背景色”
        /// 再乘一次背景系数——天穹、云、远景雾、以及读这些全局的海面都会变暗；
        /// 舰船材质用的是 Unity 环境光与月光，不读这些全局，因此不会被连带压暗。
        /// </summary>
        [HarmonyPatch(typeof(TOD_Sky), "UpdateShaderProperties")]
        internal static class UpdateShaderPropertiesPatch
        {
            [HarmonyPostfix]
            private static void Postfix(TOD_Sky __instance)
            {
                try
                {
                    if (!Enabled || __instance == null || !__instance.IsNight) return;
                    if (!InBattle()) return;
                    float f = Mathf.Clamp(SkyScale, 0.05f, 1f);
                    if (f >= 0.999f) return;

                    if (__instance.MoonSkyColor.a > 0f)
                        Shader.SetGlobalColor("TOD_MoonSkyColor", __instance.MoonSkyColor * f);
                    if (__instance.SunSkyColor.a > 0f)
                        Shader.SetGlobalColor("TOD_SunSkyColor", __instance.SunSkyColor * f);
                    if (__instance.MoonCloudColor.a > 0f)
                        Shader.SetGlobalColor("TOD_MoonCloudColor", __instance.MoonCloudColor * f);
                    if (__instance.SunCloudColor.a > 0f)
                        Shader.SetGlobalColor("TOD_SunCloudColor", __instance.SunCloudColor * f);
                    if (__instance.Atmosphere != null)
                        Shader.SetGlobalColor("TOD_ZenithColor", __instance.Atmosphere.ZenithColor * f);
                    if (__instance.AmbientColor.a > 0f)
                        Shader.SetGlobalColor("TOD_AmbientColor", __instance.AmbientColor * f);
                    if (__instance.GroundColor.a > 0f)
                        Shader.SetGlobalColor("TOD_GroundColor", __instance.GroundColor * f);
                    if (__instance.FogColor.a > 0f)
                        Shader.SetGlobalColor("TOD_FogColor", __instance.FogColor * f);
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// 雾色（远景天空与海面交界那条亮带）在 TOD_Sky.UpdateFog 里每帧重写，
        /// 所以在这个 Postfix 里再乘一次背景系数，才不会被下一帧覆盖回去。
        /// </summary>
        [HarmonyPatch(typeof(TOD_Sky), "UpdateFog")]
        internal static class UpdateFogPatch
        {
            [HarmonyPostfix]
            private static void Postfix(TOD_Sky __instance)
            {
                try
                {
                    if (!Enabled || __instance == null || !__instance.IsNight) return;
                    if (!InBattle()) return;
                    float f = Mathf.Clamp(SkyScale, 0.05f, 1f);
                    if (f >= 0.999f) return;
                    RenderSettings.fogColor = RenderSettings.fogColor * f;
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// 海面亮度：Ceto(Ocean) 每帧把 `Ceto_DefaultSkyColor` / `Ceto_SpecularIntensity`
        /// 写进 shader 全局，这里在其 Update 之后按背景系数改回来，
        /// 让海面反射的天空光跟着变暗——船体材质不受影响。
        /// </summary>
        [HarmonyPatch(typeof(AdvanceOcean.Ocean), "Update")]
        internal static class OceanUpdatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(AdvanceOcean.Ocean __instance)
            {
                try
                {
                    if (!Enabled || __instance == null || !InBattle()) return;
                    TOD_Sky sky = TOD_Sky.Instance;
                    if (sky == null || !sky.IsNight) return;
                    float f = Mathf.Clamp(SkyScale, 0.05f, 1f);
                    if (f >= 0.999f) return;

                    // Ocean.Update 刚把这两个用实例字段写进 shader 全局，这里用同一份字段算缩放值。
                    Color c = __instance.defaultSkyColor;
                    Shader.SetGlobalColor("Ceto_DefaultSkyColor", new Color(c.r * f, c.g * f, c.b * f, c.a));
                    Shader.SetGlobalFloat("Ceto_SpecularIntensity", Mathf.Max(0f, __instance.specularIntensity) * f);
                }
                catch (Exception) { }
            }
        }

        /// <summary>夜间环境光调暗的 Harmony 补丁。</summary>
        [HarmonyPatch(typeof(TOD_Sky), "UpdateAmbient")]
        internal static class UpdateAmbientPatch
        {
            [HarmonyPostfix]
            private static void Postfix(TOD_Sky __instance)
            {
                try
                {
                    if (!Enabled) return;
                    if (__instance == null || !__instance.IsNight) return;
                    if (!InBattle()) return;
                    float f = Mathf.Clamp(Factor, 0.05f, 1f);
                    if (f >= 0.999f) return;

                    RenderSettings.ambientLight = RenderSettings.ambientLight * f;
                    RenderSettings.ambientSkyColor = RenderSettings.ambientSkyColor * f;
                    RenderSettings.ambientEquatorColor = RenderSettings.ambientEquatorColor * f;
                    RenderSettings.ambientGroundColor = RenderSettings.ambientGroundColor * f;
                    RenderSettings.ambientIntensity = RenderSettings.ambientIntensity * f;
                    RenderSettings.reflectionIntensity = RenderSettings.reflectionIntensity * Mathf.Clamp(ReflectionScale, 0.05f, 1f);
                }
                catch (Exception) { }
            }
        }
    }
}
