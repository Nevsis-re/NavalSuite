using System;
using AdvanceOcean;
using UnityEngine;
using UnityEngine.PostProcessing;
using UnityEngine.SceneManagement;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 高画质档位的渲染增强（m21994）。
    ///
    /// 原版的图形设置是逐项手调的（阴影/阴影分辨率/AO/抗锯齿/天空/海洋…），
    /// 默认值偏保守：阴影距离短、阴影只到 High、海洋网格是 LOW、LOD 偏置 1、
    /// 各向异性过滤跟随材质、MSAA 靠用户自己选。这里在「高 / 极高」档位按硬件
    /// 再往上推一档，全部走 Unity 原生 QualitySettings / Camera / PostProcessing
    /// 公开 API，不加任何 Harmony 拦截、不挂监听。
    ///
    /// 档位：mode = 0 跟随游戏画质（LightingQuality 2 算高、3 算极高），2 强制高，3 强制极高。
    /// 硬件保护：显存 &lt; 2 GB 最高只到「高」，&lt; 1 GB 直接不动。
    /// 面板「画质」按钮 / PlayerPrefs: NavalSuite.RenderBoost（1 开 0 关）。
    /// </summary>
    internal static class RenderQualityBoost
    {
        /// <summary>日志前缀。</summary>
        internal const string LogTag = "[画质] ";
        private const string PrefOn = "NavalSuite.RenderBoost";
        private const string PrefMode = "NavalSuite.RenderMode";

        /// <summary>是否启用画质增强。</summary>
        internal static bool Enabled = true;
        /// <summary>0 = 跟随游戏画质，2 = 强制高，3 = 强制极高。</summary>
        internal static int Mode;

        private static bool _loaded;
        private static int _lastTier = -1;
        private static int _lastLogTier = -2;
        private static string _lastScene = "";
        private static float _nextCheck;
        private static float _lastApply = -10f;
        private static int _applied;

        // 首次应用前的原版值，关掉时原样还回去
        private static bool _snapTaken;
        private static ShadowQuality _snapShadows;
        private static ShadowResolution _snapShadowRes;
        private static ShadowProjection _snapShadowProj;
        private static float _snapShadowDistance;
        private static int _snapCascades;
        private static int _snapPixelLights;
        private static int _snapAA;
        private static AnisotropicFiltering _snapAniso;
        private static float _snapLod;
        private static float _snapNearPlane;
        private static bool _snapRealtimeRefl;
        private static bool _snapSoftParticles;
        private static bool _snapSoftVegetation;
        private static bool _snapStreamActive;
        private static float _snapStreamBudget;
        private static int _snapMaxQueued;

        /// <summary>当前生效的画质档位。</summary>
        internal static int Tier { get { return _lastTier; } }

        /// <summary>每秒检查场景与档位并按需应用设置。</summary>
        internal static void Tick()
        {
            try
            {
                if (!_loaded) Load();
                if (Time.unscaledTime < _nextCheck) return;
                _nextCheck = Time.unscaledTime + 1f;

                string scene = "";
                try { scene = SceneManager.GetActiveScene().name; } catch { }
                int tier = WantedTier();
                bool sceneChanged = scene != _lastScene;
                bool tierChanged = tier != _lastTier;

                if (!sceneChanged && !tierChanged && _applied > 0)
                {
                    // 游戏自己改过设置（或读档重置）才补一次，且至少隔 3 秒，避免每帧对着干
                    if (!NeedsReapply() || Time.unscaledTime - _lastApply < 3f) return;
                }

                _lastScene = scene;
                _lastTier = tier;
                if (tier < 2)
                {
                    Restore();
                    return;
                }
                Apply(tier, sceneChanged || tierChanged);
            }
            catch (Exception e)
            {
                if (_applied >= 0) Log("渲染增强失败：" + e.Message);
                _applied = -1;
            }
        }

        private static void Load()
        {
            _loaded = true;
            Enabled = PlayerPrefs.GetInt(PrefOn, 1) != 0;
            Mode = PlayerPrefs.GetInt(PrefMode, 0);
            if (Mode != 0 && Mode != 2 && Mode != 3) Mode = 0;
        }

        /// <summary>切换画质增强开关。</summary>
        internal static void Toggle()
        {
            Enabled = !Enabled;
            PlayerPrefs.SetInt(PrefOn, Enabled ? 1 : 0);
            PlayerPrefs.Save();
            _lastTier = -1;
            _applied = 0;
            Log(Enabled
                ? "画质增强已开启：高画质档位会提高阴影距离/分辨率、像素灯、MSAA、各向异性过滤、LOD 与海洋/天空精度。"
                : "画质增强已关闭：把阴影/抗锯齿/各向异性等设置还原成原版的值。");
            Tick();
        }

        /// <summary>设置画质档位模式并保存。</summary>
        internal static void SetMode(int mode)
        {
            Mode = (mode == 2 || mode == 3) ? mode : 0;
            PlayerPrefs.SetInt(PrefMode, Mode);
            PlayerPrefs.Save();
            _lastTier = -1;
            _applied = 0;
            Tick();
        }

        /// <summary>返回当前画质档位描述。</summary>
        internal static string Describe()
        {
            if (!Enabled) return "关";
            int t = _lastTier;
            return t >= 3 ? "极高" : t == 2 ? "高" : "跟随";
        }

        private static int WantedTier()
        {
            if (!Enabled) return 1;

            int gameLevel;
            try { gameLevel = LightingQuality.CurrentLevel; }
            catch
            {
                try { gameLevel = QualitySettings.GetQualityLevel(); } catch { gameLevel = 2; }
            }
            if (gameLevel < 0) gameLevel = 2;
            if (gameLevel > 3) gameLevel = 3;

            int tier = Mode >= 2 ? Mode : (gameLevel >= 3 ? 3 : gameLevel == 2 ? 2 : 1);

            int vram = 0;
            try { vram = SystemInfo.graphicsMemorySize; } catch { }
            if (vram > 0)
            {
                if (vram < 1024) tier = 1;
                else if (vram < 2048 && tier > 2) tier = 2;
            }
            return tier;
        }

        private static bool NeedsReapply()
        {
            int tier = _lastTier;
            if (tier < 2) return false;
            float wantDist = tier >= 3 ? 420f : 300f;
            bool dock = false;
            try { dock = SceneManager.GetActiveScene().name == "Dock"; } catch { }
            if (!dock)
            {
                if (QualitySettings.shadows != ShadowQuality.All) return true;
                if (QualitySettings.shadowResolution != ShadowResolution.VeryHigh) return true;
                if (Mathf.Abs(QualitySettings.shadowDistance - wantDist) > 1f) return true;
                if (QualitySettings.shadowCascades != 4) return true;
            }
            // pixelLightCount 交给游戏「光照质量」设置（LightingQuality.cs:124-131），插件不再抢，避免每 3 秒重推一次完整 Apply
            if (QualitySettings.antiAliasing < (tier >= 3 ? 8 : 4)) return true;
            if (QualitySettings.anisotropicFiltering != AnisotropicFiltering.ForceEnable) return true;
            return false;
        }

        private static void Apply(int tier, bool changed)
        {
            bool ultra = tier >= 3;
            bool dock = false;
            try { dock = SceneManager.GetActiveScene().name == "Dock"; } catch { }
            TakeSnapshot();

            // 船坞里阴影开关由原版「船坞画质」下拉管（ChangeShadow），这里不抢，避免每帧互相覆盖
            if (!dock)
            {
                QualitySettings.shadows = ShadowQuality.All;
                QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
                QualitySettings.shadowProjection = ShadowProjection.StableFit;
                QualitySettings.shadowDistance = ultra ? 420f : 300f;
                QualitySettings.shadowCascades = 4;
                QualitySettings.shadowNearPlaneOffset = 2f;
            }
            // pixelLightCount 不写：玩家「光照质量」滑块的 8 盏是原版设定（hardware 审计 §3）
            QualitySettings.antiAliasing = ultra ? 8 : 4;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = ultra ? 2.6f : 2f;
            QualitySettings.masterTextureLimit = 0;
            QualitySettings.realtimeReflectionProbes = true;
            QualitySettings.softParticles = true;
            QualitySettings.softVegetation = true;

            ApplyCameras(ultra);
            ApplySun(ultra, dock);
            ApplyPostFx(ultra, changed);
            ApplySky(ultra);
            ApplyOcean(ultra);
            ApplyReflection(ultra);
            ApplyTextureStreaming(ultra);

            _applied++;
            _lastApply = Time.unscaledTime;
            if (changed || tier != _lastLogTier)
            {
                _lastLogTier = tier;
                Log(string.Format(
                    "渲染增强已应用（{0}{1}）：{2}像素灯 {3}，MSAA {4}x，各向异性 强制，LOD {5:0.0}×，天空云 High。",
                    ultra ? "极高" : "高",
                    dock ? " · 船坞" : "",
                    dock ? "" : string.Format("阴影 {0}m / VeryHigh / 4 级，", ultra ? 420 : 300),
                    QualitySettings.pixelLightCount,
                    QualitySettings.antiAliasing,
                    QualitySettings.lodBias));
            }
        }

        /// <summary>
        /// 主光源：船坞里原版默认把太阳阴影关掉，极高档给回柔性阴影；战斗里提高阴影强度、拉开可见距离。
        /// </summary>
        private static void ApplySun(bool ultra, bool dock)
        {
            try
            {
                Light sun = RenderSettings.sun;
                if (sun == null)
                {
                    Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
                    for (int i = 0; i < lights.Length; i++)
                    {
                        if (lights[i] != null && lights[i].type == LightType.Directional)
                        {
                            sun = lights[i];
                            break;
                        }
                    }
                }
                if (sun == null) return;

                if (ultra)
                {
                    if (sun.shadows != LightShadows.Soft) sun.shadows = LightShadows.Soft;
                    if (sun.shadowStrength < 0.85f) sun.shadowStrength = 0.85f;
                    if (sun.shadowBias > 0.02f) sun.shadowBias = 0.02f;
                    if (sun.shadowNormalBias < 0.3f) sun.shadowNormalBias = 0.3f;
                }
                else if (!dock)
                {
                    if (sun.shadows == LightShadows.None) sun.shadows = LightShadows.Soft;
                    if (sun.shadowStrength < 0.7f) sun.shadowStrength = 0.7f;
                }
            }
            catch (Exception e) { Log("光源增强跳过：" + e.Message); }
        }

        private static void ApplyCameras(bool ultra)
        {            Camera[] cams;
            try { cams = Camera.allCameras; } catch { return; }
            if (cams == null) return;
            float wantFar = ultra ? 6000f : 4000f;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null) continue;
                try
                {
                    if (!c.allowHDR) c.allowHDR = true;
                    if (!c.allowMSAA) c.allowMSAA = true;
                    if (c.farClipPlane < wantFar) c.farClipPlane = wantFar;
                }
                catch { }
            }
        }

        private static PostProcessingBehaviour[] _postBehs;

        private static void ApplyPostFx(bool ultra, bool changed)
        {
            try
            {
                // 全场景扫描很贵（hardware 审计 §3：单次 15ms 量级），只在切场景/换档位时重扫，其余复用缓存
                if (changed || _postBehs == null) _postBehs = UnityEngine.Object.FindObjectsOfType<PostProcessingBehaviour>();
                PostProcessingBehaviour[] behs = _postBehs;
                if (behs == null) return;
                for (int i = 0; i < behs.Length; i++)
                {
                    PostProcessingProfile p = behs[i] != null ? behs[i].profile : null;
                    if (p == null) continue;
                    // MSAA 已开 4/8x 时关掉 PPS 的 FXAA：两套抗锯齿叠加只会更糊、还多一遍全屏采样。
                    // 原版本身还有 AmplifyOcclusion（Game.AOQuality），PPS 的 AO 是第二套，一并关掉。
                    if (QualitySettings.antiAliasing <= 1)
                    {
                        if (!p.antialiasing.enabled) p.antialiasing.enabled = true;
                    }
                    else if (p.antialiasing.enabled)
                    {
                        p.antialiasing.enabled = false;
                    }
                    if (p.ambientOcclusion.enabled) p.ambientOcclusion.enabled = false;
                    if (ultra && !p.bloom.enabled) p.bloom.enabled = true;
                }
            }
            catch (Exception e) { Log("后期处理增强跳过：" + e.Message); }
        }

        private static void ApplySky(bool ultra)
        {
            try
            {
                TOD_Sky sky = TOD_Sky.Instance;
                if (sky == null) return;
                if (sky.CloudQuality != TOD_CloudQualityType.High) sky.CloudQuality = TOD_CloudQualityType.High;
                if (sky.MeshQuality != TOD_MeshQualityType.High) sky.MeshQuality = TOD_MeshQualityType.High;
                if (sky.StarQuality != TOD_StarQualityType.High) sky.StarQuality = TOD_StarQualityType.High;
                if (ultra && sky.SkyQuality != TOD_SkyQualityType.PerPixel) sky.SkyQuality = TOD_SkyQualityType.PerPixel;
            }
            catch (Exception e) { Log("天空增强跳过：" + e.Message); }
        }

        private static void ApplyOcean(bool ultra)
        {
            try
            {
                if (SceneManager.GetActiveScene().name == "Dock") return;
                Ocean ocean = Ocean.Instance;
                if (ocean == null || ocean.Grid == null || ocean.Spectrum == null) return;
                if (ocean.Grid.resolution != MESH_RESOLUTION.MEDIUM) ocean.Grid.resolution = MESH_RESOLUTION.MEDIUM;
                // 波谱 FFT 尺寸归 AirPlus 的 WaveSpectrumPatch 管（MEDIUM_64_GPU）；这里写会互相覆盖并重建 ~3MB buffer
                if (ocean.Spectrum.spectrumType != SPECTRUM_TYPE.UNIFIED) ocean.Spectrum.spectrumType = SPECTRUM_TYPE.UNIFIED;
            }
            catch (Exception e) { Log("海洋增强跳过：" + e.Message); }
        }

        /// <summary>
        /// 海面平面反射精度（v1.0）：反射本身很吃主线程（整趟场景再渲一遍），
        /// 由 RenderCadence 降到隔帧；省下来的预算换到反射分辨率上 ——
        /// 极高档 FULL、高档 HALF（原版默认 HALF），同样是隔帧，画面反而更清楚。
        /// </summary>
        private static void ApplyReflection(bool ultra)
        {
            try
            {
                if (SceneManager.GetActiveScene().name == "Dock") return;
                AdvanceOcean.Ocean ocean = AdvanceOcean.Ocean.Instance;
                if (ocean == null || ocean.Reflection == null) return;
                REFLECTION_RESOLUTION want = ultra ? REFLECTION_RESOLUTION.FULL : REFLECTION_RESOLUTION.HALF;
                if (ocean.Reflection.reflectionResolution != want) ocean.Reflection.reflectionResolution = want;
            }
            catch (Exception e) { Log("海面反射精度跳过：" + e.Message); }
        }

        /// <summary>
        /// 纹理串流（v1.0）：把纹理按显存预算异步流式加载，减少一次性上传造成的卡顿，
        /// 同时允许更高分辨率纹理（预算按显存 50% 给，16GB 卡约 8GB）。
        /// 纹理没有开 Mipmap/串流的资源会自动忽略，不会变糊。
        /// </summary>
        private static void ApplyTextureStreaming(bool ultra)
        {
            try
            {
                QualitySettings.streamingMipmapsActive = true;
                QualitySettings.streamingMipmapsAddAllCameras = true;
                QualitySettings.maxQueuedFrames = 2;
                int vram = 0;
                try { vram = SystemInfo.graphicsMemorySize; } catch { }
                if (vram > 0)
                {
                    int budget = Mathf.Clamp((int)(vram * 0.5f), 1024, 8192);
                    if (QualitySettings.streamingMipmapsMemoryBudget < budget * 0.9f)
                    {
                        QualitySettings.streamingMipmapsMemoryBudget = budget;
                    }
                }
                QualitySettings.streamingMipmapsMaxLevelReduction = ultra ? 2 : 1;
            }
            catch (Exception e) { Log("纹理串流跳过：" + e.Message); }
        }

        private static void TakeSnapshot()
        {
            if (_snapTaken) return;
            _snapTaken = true;
            try
            {
                _snapShadows = QualitySettings.shadows;
                _snapShadowRes = QualitySettings.shadowResolution;
                _snapShadowProj = QualitySettings.shadowProjection;
                _snapShadowDistance = QualitySettings.shadowDistance;
                _snapCascades = QualitySettings.shadowCascades;
                _snapPixelLights = QualitySettings.pixelLightCount;
                _snapAA = QualitySettings.antiAliasing;
                _snapAniso = QualitySettings.anisotropicFiltering;
                _snapLod = QualitySettings.lodBias;
                _snapNearPlane = QualitySettings.shadowNearPlaneOffset;
                _snapRealtimeRefl = QualitySettings.realtimeReflectionProbes;
                _snapSoftParticles = QualitySettings.softParticles;
                _snapSoftVegetation = QualitySettings.softVegetation;
                _snapStreamActive = QualitySettings.streamingMipmapsActive;
                _snapStreamBudget = QualitySettings.streamingMipmapsMemoryBudget;
                _snapMaxQueued = QualitySettings.maxQueuedFrames;
            }
            catch { _snapTaken = false; }
        }

        private static void Restore()
        {
            if (!_snapTaken) return;
            _snapTaken = false;
            try
            {
                QualitySettings.shadows = _snapShadows;
                QualitySettings.shadowResolution = _snapShadowRes;
                QualitySettings.shadowProjection = _snapShadowProj;
                QualitySettings.shadowDistance = _snapShadowDistance;
                QualitySettings.shadowCascades = _snapCascades;
                QualitySettings.pixelLightCount = _snapPixelLights;
                QualitySettings.antiAliasing = _snapAA;
                QualitySettings.anisotropicFiltering = _snapAniso;
                QualitySettings.lodBias = _snapLod;
                QualitySettings.shadowNearPlaneOffset = _snapNearPlane;
                QualitySettings.realtimeReflectionProbes = _snapRealtimeRefl;
                QualitySettings.softParticles = _snapSoftParticles;
                QualitySettings.softVegetation = _snapSoftVegetation;
                QualitySettings.streamingMipmapsActive = _snapStreamActive;
                QualitySettings.streamingMipmapsMemoryBudget = _snapStreamBudget;
                QualitySettings.maxQueuedFrames = _snapMaxQueued;
            }
            catch { }
            if (_applied > 0) Log("画质增强已还原为原版设置。");
            _applied = 0;
        }

        private static void Log(string msg)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
            }
            catch { }
        }
    }
}
