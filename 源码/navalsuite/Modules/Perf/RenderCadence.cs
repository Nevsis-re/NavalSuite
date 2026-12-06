using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 渲染节奏控制（v1.0）：
    ///   把「每帧都重算、但慢一帧看不出来」的两项开销降到隔帧：
    ///   · 海面平面反射（AdvanceOcean.PlanarReflection.RenderReflection）：整趟把场景再渲染一遍再模糊，
    ///     主线程要重新提交一遍绘制，实测 1.5~3ms/帧；隔帧后变成每两帧一次。
    ///   · 天空 TOD_Sky.LateUpdate：每帧 60 次 Shader.SetGlobal + 18 个关键字检查 + 材质/相机参数，
    ///     天空只随时间缓慢变化，隔帧更新肉眼看不出差别。
    ///
    /// 省下来的主线程时间用来把画质档位往上抬（见 RenderQualityBoost），
    /// 这样是「同样的帧率，更好的画面」，而不是单纯降画质。
    ///
    /// 参数在 world.txt：
    ///   render.reflectionEvery    海面反射每几帧更新一次（1=原版每帧，2=隔帧，默认 2；0/1 视为关闭）
    ///   render.skyEvery           天空每几帧更新一次（默认 2）
    /// 两者都受 features.txt 的 perf.render 开关控制（关掉就完全不挂钩）。
    /// </summary>
    internal static class RenderCadence
    {
        /// <summary>反射探针每几帧更新一次。</summary>
        internal static int ReflectionEvery = 2;
        /// <summary>天空每几帧更新一次。</summary>
        internal static int SkyEvery = 2;

        private static int _lastReflectionFrame = -9999;
        private static int _lastSkyFrame = -9999;
        private static int _reflectionCalls;
        private static int _reflectionSkipped;
        private static int _skySkipped;
        private static float _lastLog = -100f;

        /// <summary>F5 / 启动时从 world.txt 读一次；读不到就保持默认 2。</summary>
        internal static void Reload()
        {
            try
            {
                CfgTable t = Tables.Get(Tables.World);
                int r = t.GetInt("render", "reflectionEvery", 2);
                int s = t.GetInt("render", "skyEvery", 2);
                ReflectionEvery = Mathf.Clamp(r <= 0 ? 1 : r, 1, 6);
                SkyEvery = Mathf.Clamp(s <= 0 ? 1 : s, 1, 6);
            }
            catch (System.Exception)
            {
                ReflectionEvery = 2;
                SkyEvery = 2;
            }
        }

        /// <summary>判断本帧是否允许更新反射。</summary>
        internal static bool AllowReflection()
        {
            if (ReflectionEvery <= 1) return true;
            int f = Time.frameCount;
            _reflectionCalls++;
            if (f - _lastReflectionFrame < ReflectionEvery)
            {
                _reflectionSkipped++;
                return false;
            }
            _lastReflectionFrame = f;
            return true;
        }

        /// <summary>判断本帧是否允许更新天空。</summary>
        internal static bool AllowSky()
        {
            if (SkyEvery <= 1) return true;
            int f = Time.frameCount;
            if (f - _lastSkyFrame < SkyEvery)
            {
                _skySkipped++;
                return false;
            }
            _lastSkyFrame = f;
            return true;
        }

        /// <summary>每 30 秒报一次，确认节奏控制真的生效（也方便对比开关前后的帧时间）。</summary>
        internal static void Tick()
        {
            if (Time.unscaledTime - _lastLog < 30f) return;
            _lastLog = Time.unscaledTime;
            if (_reflectionCalls == 0) return;
            if (Suite.Log == null) return;
            Suite.Log.LogInfo("[渲染节奏] 海面反射 " + _reflectionCalls + " 次调用，跳过 " + _reflectionSkipped +
                              " 次（每 " + ReflectionEvery + " 帧一次）；天空跳过 " + _skySkipped +
                              " 次（每 " + SkyEvery + " 帧一次）。");
            _reflectionCalls = 0;
            _reflectionSkipped = 0;
            _skySkipped = 0;
        }

        /// <summary>返回降频设置描述。</summary>
        internal static string Describe()
        {
            if (ReflectionEvery <= 1 && SkyEvery <= 1) return "关";
            return "反射 1/" + ReflectionEvery + " 帧 · 天空 1/" + SkyEvery + " 帧";
        }
    }

    /// <summary>海面平面反射隔帧：返回 false 时跳过本次 RenderReflection，保留上一帧的反射纹理。</summary>
    [SuiteGate("perf.render")]
    [HarmonyPatch(typeof(AdvanceOcean.PlanarReflection), "RenderReflection", new System.Type[] { typeof(GameObject) })]
    internal static class PlanarReflectionCadencePatch
    {
        /// <summary>反射更新前缀，按帧降频。</summary>
        [HarmonyPrefix]
        internal static bool Prefix()
        {
            try { return RenderCadence.AllowReflection(); }
            catch (System.Exception) { return true; }
        }
    }

    /// <summary>天空隔帧：只在 TOD_Sky 初始化完成后才允许跳帧，避免第一帧不建资源。</summary>
    [SuiteGate("perf.render")]
    [HarmonyPatch(typeof(TOD_Sky), "LateUpdate")]
    internal static class TodSkyCadencePatch
    {
        /// <summary>天空更新前缀，按帧降频。</summary>
        [HarmonyPrefix]
        internal static bool Prefix(TOD_Sky __instance)
        {
            try
            {
                if (__instance == null || !__instance.Initialized) return true;
                return RenderCadence.AllowSky();
            }
            catch (System.Exception) { return true; }
        }
    }
}
