using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace Suilt.RgbLight
{
    /// <summary>
    /// 给船上各种灯加“射线光效”：
    ///   · 聚光灯（探照灯）→ 沿灯正前方画一道会淡出的锥形光柱；
    ///   · 点光（甲板灯/舱壁灯等）→ 加一层加法混合的球形光晕；
    ///   · 只有 isLight 而没有 Light 组件的灯零件 → 从零件位置补一盏点光 + 光晕。
    /// 全部在 Awake 时一次性挂上，另外每 5 秒兜底扫一遍场景里漏掉的灯。
    /// </summary>
    internal static class LightBeams
    {
        private const string BeamName = "RgbBeam";
        private const string GlowName = "RgbGlow";

        private static int _count;
        private static float _nextScan;
        private static bool _logged;

        private static ManualLogSource Log
        {
            get { return RgbLightPlugin.Log; }
        }

        /// <summary>
        /// 只在“真的装在船上”的零件上画光柱：
        /// 零件仓库里的 3D 预览、船坞里的摆放预览不画（否则预览界面里会多出一堆光柱）。
        /// </summary>
        private static bool InShip(PartAttribute pa)
        {
            if (pa == null) return false;
            try
            {
                if (pa.owner != null) return true;
                if (pa.GetComponentInParent<Ship_Manager>() != null) return true;

                // 船坞里：零件是 Builder_Camera.parent 的子物体（零件仓库的 3D 预览不在这个层级下）
                var bc = Builder_Camera.instance;
                if (bc != null && bc.parent != null)
                {
                    Transform t = pa.transform;
                    while (t != null)
                    {
                        if (t == bc.parent) return true;
                        t = t.parent;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        internal static void OnPartAwake(PartAttribute pa)
        {
            try
            {
                if (!RgbLightPlugin.BeamEnabled.Value) return;
                if (pa == null) return;
                if (!InShip(pa)) return;

                bool isLamp = pa.isLight;
                if (!isLamp)
                {
                    var any = pa.GetComponentInChildren<Light>(true);
                    if (any == null) return;
                }
                AttachToPart(pa);
            }
            catch (Exception)
            {
            }
        }

        internal static void Tick()
        {
            try
            {
                if (!RgbLightPlugin.BeamEnabled.Value) return;
                if (Time.unscaledTime < _nextScan) return;
                _nextScan = Time.unscaledTime + 2.5f;

                var lights = UnityEngine.Object.FindObjectsOfType<Light>();
                int attached = 0;
                for (int i = 0; i < lights.Length; i++)
                {
                    var l = lights[i];
                    if (l == null) continue;
                    if (l.transform.Find(BeamName) != null) continue;
                    if (l.transform.Find(GlowName) != null) continue;
                    var pa = l.GetComponentInParent<PartAttribute>();
                    if (pa == null) continue;
                    if (pa.Id == RgbBlock.Id) continue; // 灯块自己有点光+光晕，不重复
                    if (!InShip(pa)) continue;
                    AttachToPart(pa);
                    attached++;
                    if (attached >= 16) break;
                }

                // m19680：原版探照灯零件有的只有 isLight 标记、没有 Light 组件，夜里看着完全不亮。
                // 只给「名字里带 探照/searchlight」的零件补一盏点光（上限 16，避免全船灯零件一起爆光）。
                if (attached < 16) AttachMissingSearchlights(16 - attached);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>给「只有 isLight、没有 Light」的探照灯零件补光（m19680）。</summary>
        private static void AttachMissingSearchlights(int budget)
        {
            var parts = UnityEngine.Object.FindObjectsOfType<PartAttribute>();
            int added = 0;
            for (int i = 0; i < parts.Length && added < budget; i++)
            {
                var pa = parts[i];
                if (pa == null || !pa.isLight) continue;
                if (pa.Id == RgbBlock.Id) continue;
                if (pa.transform.Find("RgbLampLight") != null) continue;
                if (!InShip(pa)) continue;
                if (!LooksLikeSearchlight(pa)) continue;
                if (pa.GetComponentsInChildren<Light>(true).Length > 0) continue;

                CreateFallbackLamp(pa);
                added++;
            }
            if (added > 0 && !_loggedSearchlight)
            {
                _loggedSearchlight = true;
                LogInfo("[灯效] 给没有 Light 组件的探照灯补了自发光：" + added + " 座（上限 16，可在配置里关 beams）");
            }
        }

        private static bool _loggedSearchlight;

        private static bool LooksLikeSearchlight(PartAttribute pa)
        {
            try
            {
                string key = "n" + pa.Id;
                var tr = TranslationEngine.Instance;
                if (tr != null && tr.Trans != null)
                {
                    string s = null;
                    try { s = tr.Trans[key]; } catch (Exception) { }
                    if (!string.IsNullOrEmpty(s) && s != "{" + key + "}")
                    {
                        string low = s.ToLowerInvariant();
                        if (low.Contains("探照") || low.Contains("searchlight") || low.Contains("search light")) return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        private static void LogInfo(string msg)
        {
            try
            {
                if (RgbLightPlugin.Log != null) RgbLightPlugin.Log.LogInfo(msg);
            }
            catch (Exception) { }
        }

        internal static void AttachToPart(PartAttribute pa)
        {
            if (pa == null) return;
            if (pa.Id == RgbBlock.Id) return;

            var lights = pa.GetComponentsInChildren<Light>(true);
            if (lights != null && lights.Length > 0)
            {
                for (int i = 0; i < lights.Length; i++)
                {
                    var l = lights[i];
                    if (l == null) continue;
                    if (l.transform.Find(BeamName) != null) continue;
                    if (l.transform.Find(GlowName) != null) continue;
                    if (_count >= RgbLightPlugin.MaxBeams.Value) return;
                    CreateForLight(pa, l);
                }
                return;
            }

            // 只有 isLight、没有 Light 组件：补一盏点光 + 光晕，沿零件正前方给一道光柱
            if (!pa.isLight) return;
            if (pa.transform.Find("RgbLampLight") != null) return;
            if (_count >= RgbLightPlugin.MaxBeams.Value) return;
            CreateFallbackLamp(pa);
        }

        private static void CreateForLight(PartAttribute pa, Light light)
        {
            bool spot = light.type == LightType.Spot;
            if (spot)
            {
                CreateBeam(pa, light);
            }
            else
            {
                CreateGlow(pa, light);
            }

            if (!_logged)
            {
                _logged = true;
                if (Log != null)
                {
                    Log.LogInfo("[灯效] 已开始给灯零件加射线光效；嫌多/嫌亮可在 "
                        + "BepInEx\\config\\suilt.rgblight.cfg 里把 beams.enabled 关掉或调小 intensity。");
                }
            }
        }

        private static void CreateBeam(PartAttribute pa, Light light)
        {
            float range = light.range > 1f ? light.range : 30f;
            float scale = Mathf.Clamp(RgbLightPlugin.BeamLengthScale.Value, 0.2f, 5f);
            float intensity = Mathf.Clamp(RgbLightPlugin.BeamIntensity.Value, 0.05f, 2f);
            float length = Mathf.Clamp(range * 2f, 6f, 160f) * scale;
            float radius;
            if (light.type == LightType.Spot)
            {
                radius = Mathf.Max(0.25f, length * Mathf.Tan(Mathf.Clamp(light.spotAngle, 5f, 120f) * 0.5f * Mathf.Deg2Rad));
            }
            else
            {
                radius = Mathf.Clamp(length * 0.12f, 0.4f, 14f);
            }
            radius *= intensity;

            var go = new GameObject(BeamName);
            go.transform.SetParent(light.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = Gfx.ConeMesh(length, radius, 20);

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Gfx.AdditiveMaterial(light.color, 0.55f * intensity);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            var sync = go.AddComponent<BeamSync>();
            sync.Light = light;
            sync.Renderer = mr;
            sync.Part = pa;
            _count++;
        }

        private static void CreateGlow(PartAttribute pa, Light light)
        {
            float intensity = Mathf.Clamp(RgbLightPlugin.BeamIntensity.Value, 0.05f, 2f);
            float range = light.range > 1f ? light.range : 12f;
            float r = Mathf.Clamp(range * 0.22f, 0.8f, 8f) * Mathf.Clamp(intensity, 0.3f, 2f);

            var go = new GameObject(GlowName);
            go.transform.SetParent(light.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = Gfx.SphereMesh(r, 6, 12);

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Gfx.AdditiveMaterial(light.color, 0.35f * intensity);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            var sync = go.AddComponent<BeamSync>();
            sync.Light = light;
            sync.Renderer = mr;
            sync.Part = pa;
            _count++;
        }

        private static void CreateFallbackLamp(PartAttribute pa)
        {
            var node = new GameObject("RgbLampLight");
            node.transform.SetParent(pa.transform, false);
            node.transform.localPosition = Vector3.zero;
            node.transform.localRotation = Quaternion.identity;

            var light = node.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = pa.color;
            light.range = 30f;
            light.spotAngle = 40f;
            light.intensity = 1.2f;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;

            CreateBeam(pa, light);
            CreateGlow(pa, light);
        }
    }

    /// <summary>光柱/光晕的颜色和开关跟着灯走（灯被关掉时一起隐藏）。</summary>
    internal sealed class BeamSync : MonoBehaviour
    {
        internal Light Light;
        internal MeshRenderer Renderer;
        internal PartAttribute Part;

        private float _next;
        private Color _cached = new Color(-1f, -1f, -1f, -1f);

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            try
            {
                if (Light == null || Renderer == null)
                {
                    enabled = false;
                    return;
                }
                Color c = Light.color;
                if (Part != null && Part.isLight) c = Part.color;
                if (c != _cached)
                {
                    float a = 0.55f * Mathf.Clamp(RgbLightPlugin.BeamIntensity.Value, 0.05f, 2f);
                    if (Renderer.sharedMaterial != null) Gfx.Tint(Renderer.sharedMaterial, c, a);
                    _cached = c;
                }
                bool on = Light.enabled && Light.gameObject.activeInHierarchy;
                if (Renderer.enabled != on) Renderer.enabled = on;
            }
            catch (Exception)
            {
            }
        }
    }
}
