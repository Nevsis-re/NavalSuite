using System;
using System.Collections;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Suilt.RgbLight
{
    /// <summary>
    /// RGB 灯块：零件 2991。
    ///
    /// 做法和插件里 2992 倒角模具一样——不写进任何配置表，而是把克隆件塞进
    /// Mod_Manager.vanillaPartMap / vanillaPartList，于是：
    ///   · 零件仓库里能直接摆（装饰类）；
    ///   · 原版 SaveSinglePart 把实例当成原版零件，写 &lt;part id="2991"&gt; + &lt;color hex="RRGGBB!"/&gt;（感叹号＝发光件）；
    ///   · 原版读档 DockLoadSinglePart 从同一张 map 取到 2991，颜色/发光自动恢复，不需要额外存档。
    ///
    /// 实例上挂一盏点光源 + 一层加法混合的光晕，颜色每 0.25s 跟着涂装颜色走。
    /// </summary>
    internal static class RgbBlock
    {
        internal const string DefaultId = "2991";

        // 克隆基件候选：优先小方块类，其次顶点编辑船体、探照灯
        private static readonly string[] BaseCandidates = { "5", "6", "1", "701", "33" };

        private static readonly FieldInfo MapField = typeof(Mod_Manager).GetField(
            "vanillaPartMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ListField = typeof(Mod_Manager).GetField(
            "vanillaPartList", BindingFlags.Instance | BindingFlags.NonPublic);

        private static float _nextEnsure;
        private static bool _registeredOnce;
        private static bool _warnedOnce;
        private static bool _refreshPending;

        /// <summary>m21288：读档实例重新激活只打一次日志。</summary>
        internal static bool ActivationsLogged;

        private static ManualLogSource Log
        {
            get { return RgbLightPlugin.Log; }
        }

        internal static string Id
        {
            get
            {
                try
                {
                    string v = RgbLightPlugin.RgbBlockId != null ? RgbLightPlugin.RgbBlockId.Value : null;
                    if (!string.IsNullOrEmpty(v))
                    {
                        v = v.Trim();
                        int n;
                        if (int.TryParse(v, out n) && n > 0) return n.ToString();
                    }
                }
                catch (Exception)
                {
                }
                return DefaultId;
            }
        }

        internal static void Tick()
        {
            try
            {
                if (!RgbLightPlugin.RgbBlockEnabled.Value) return;
                if (Time.unscaledTime < _nextEnsure) return;
                _nextEnsure = Time.unscaledTime + 5f;
                EnsureRegistered();
                FlushRefresh();
            }
            catch (Exception ex)
            {
                if (!_warnedOnce)
                {
                    _warnedOnce = true;
                    if (Log != null) Log.LogWarning("[灯效] RGB 灯块注册失败（已忽略）: " + ex.Message);
                }
            }
        }

        /// <summary>原版重建零件缓存之后补一次注册（读档前就位）。</summary>
        internal static void OnPartsCached()
        {
            try
            {
                if (!RgbLightPlugin.RgbBlockEnabled.Value) return;
                EnsureRegistered();
                FlushRefresh();
            }
            catch (Exception ex)
            {
                if (!_warnedOnce)
                {
                    _warnedOnce = true;
                    if (Log != null) Log.LogWarning("[灯效] 缓存后注册 RGB 灯块失败（已忽略）: " + ex.Message);
                }
            }
        }

        internal static void EnsureRegistered()
        {
            var mm = Mod_Manager.instance;
            if (mm == null) return;
            if (MapField == null || ListField == null)
            {
                if (!_warnedOnce)
                {
                    _warnedOnce = true;
                    if (Log != null) Log.LogWarning("[灯效] 找不到 Mod_Manager 的零件缓存字段，RGB 灯块不可用");
                }
                return;
            }

            IDictionary map = MapField.GetValue(mm) as IDictionary;
            IList list = ListField.GetValue(mm) as IList;
            if (map == null || list == null) return;

            string id = Id;
            var existing = map[id] as PartAttribute;
            if (existing != null && existing.gameObject != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list[i], existing)) return;
                }
                list.Add(existing);
                _refreshPending = true;
                return;
            }

            // 找克隆基件
            PartAttribute source = null;
            string sourceId = "";
            for (int i = 0; i < BaseCandidates.Length; i++)
            {
                var cand = map[BaseCandidates[i]] as PartAttribute;
                if (cand == null || cand.gameObject == null) continue;
                if (cand.GetComponentInChildren<MeshRenderer>(true) == null) continue;
                source = cand;
                sourceId = BaseCandidates[i];
                break;
            }
            if (source == null)
            {
                if (!_warnedOnce)
                {
                    _warnedOnce = true;
                    if (Log != null) Log.LogWarning("[灯效] 找不到可克隆的基件（5/6/1/701/33），RGB 灯块暂时无法注册");
                }
                return;
            }

            // 清掉同名残留
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var old = list[i] as PartAttribute;
                if (old == null || old.Id != id) continue;
                list.RemoveAt(i);
                if (!ReferenceEquals(old, source) && old.gameObject != null) UnityEngine.Object.Destroy(old.gameObject);
            }

            var clone = UnityEngine.Object.Instantiate(source.gameObject, mm.transform);
            clone.name = id;
            clone.SetActive(false);
            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null)
            {
                if (Log != null) Log.LogWarning("[灯效] 克隆的 RGB 灯块缺少 PartAttribute，已销毁");
                UnityEngine.Object.Destroy(clone);
                return;
            }

            // 纯原版件：isModPart=false + 纯数字名，存档才会写成 <part id="2991">
            pa.isModPart = false;
            pa.modName = "";
            pa.modPartName = "";
            pa.modPartId = 0;
            pa.basePartId = "";
            pa.basePartModName = "";
            pa.isCustomPart = false;
            pa.InstanceId = -1;
            pa.cubeClass = PartClass.Decoration;
            pa.inventoryVersion = 0;
            pa.price = 0;
            pa.armor = 0;
            pa.specularLevel = 66;
            pa.isPhysical = true;
            pa.isLight = true;
            pa.color = Color.white;

            try { pa.SetLightColor(Color.white); }
            catch (Exception) { }

            // 基件本身如果带灯组件/灯脚本，去掉，避免每块灯多一份场景光
            try
            {
                var lights = clone.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null) UnityEngine.Object.DestroyImmediate(lights[i]);
                }
            }
            catch (Exception) { }

            map[id] = pa;
            list.Add(pa);
            _refreshPending = true;

            if (!_registeredOnce)
            {
                _registeredOnce = true;
                if (Log != null)
                {
                    Log.LogInfo("[灯效] 已注册 RGB 灯块零件 " + id + "（克隆自 " + sourceId
                        + "，装饰类、发光件；存船时按原版 <part id=\"" + id + "\"> 写入 .sav）");
                }
            }
        }

        /// <summary>
        /// 给零件仓库补一个中文名（原版本地化里没有 n2991）。
        /// 只在当前语言缺这个键时注入，切语言后会被重新补上。
        /// </summary>
        private static void EnsureLocalization()
        {
            try
            {
                var engine = global::TranslationEngine.Instance;
                if (engine == null) return;
                var trans = engine.Trans;
                if (trans == null) return;

                string key = "n" + Id;
                string current = trans[key];
                if (!string.IsNullOrEmpty(current) && current != "{" + key + "}") return;

                string lang = engine.Language ?? "";
                bool zh = lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
                trans.AddWord(key, zh ? "RGB 灯块" : "RGB Light Block");
            }
            catch (Exception)
            {
            }
        }

        private static void FlushRefresh()
        {
            if (!_refreshPending) return;
            _refreshPending = false;
            try
            {
                EnsureLocalization();
                var panel = UI_InventoryPanel.Instance;
                if (panel == null) return;
                panel.InitializeInventory();
                panel.RefreshInventory();
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------
        // 实例表现：点光源 + 加法光晕
        // ------------------------------------------------------------------
        internal static void SetupBlock(PartAttribute pa)
        {
            if (pa == null) return;
            if (pa.transform.Find("RgbBlockLight") != null) return;

            var node = new GameObject("RgbBlockLight");
            node.transform.SetParent(pa.transform, false);
            node.transform.localPosition = Vector3.zero;
            node.transform.localRotation = Quaternion.identity;
            node.transform.localScale = Vector3.one;

            var light = node.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = pa.color;
            // m23306：原版这里是 range 20 / intensity 1.6，等于把整块甲板糊成一片，
            // 看起来像“塑料自发光”。改成亮但近：够亮、范围只到身边一圈，接近灯条的观感。
            light.range = 6.5f;
            light.intensity = 4.0f;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;

            var halo = new GameObject("RgbBlockHalo");
            halo.transform.SetParent(pa.transform, false);
            halo.transform.localPosition = Vector3.zero;
            halo.transform.localRotation = Quaternion.identity;
            halo.transform.localScale = Vector3.one;
            var mf = halo.AddComponent<MeshFilter>();
            // m23306：光晕缩到灯块身边一小圈，亮一点，不再是一大团。
            mf.sharedMesh = Gfx.SphereMesh(0.70f, 6, 12);
            var mr = halo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Gfx.AdditiveMaterial(pa.color, 0.62f);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            var fx = pa.gameObject.AddComponent<RgbBlockFx>();
            fx.Light = light;
            fx.Halo = mr;
            fx.Part = pa;
        }
    }

    /// <summary>RGB 灯块实例的颜色同步：涂装颜色变了，灯光与光晕跟着变。</summary>
    internal sealed class RgbBlockFx : MonoBehaviour
    {
        internal Light Light;
        internal MeshRenderer Halo;
        internal PartAttribute Part;

        private float _next;
        private Color _cached = new Color(-1f, -1f, -1f, -1f);

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            try
            {
                if (Part == null)
                {
                    Part = GetComponent<PartAttribute>();
                    if (Part == null)
                    {
                        enabled = false;
                        return;
                    }
                }
                Color c = Part.color;
                bool on = Part.gameObject.activeInHierarchy;
                if (Light != null)
                {
                    Light.enabled = on;
                    if (c != _cached) Light.color = c;
                }
                if (Halo != null)
                {
                    Halo.enabled = on;
                    if (c != _cached && Halo.sharedMaterial != null) Gfx.Tint(Halo.sharedMaterial, c, 0.62f);
                }
                _cached = c;
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>原版零件缓存重建后补注册（读档前就位；和 2992 模具同一个挂钩点）。</summary>
    [HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
    internal static class PatchEnsureVanillaPartsCached
    {
        private static void Postfix()
        {
            RgbBlock.OnPartsCached();
        }
    }

    /// <summary>
    /// 零件一醒过来就判断：是不是 RGB 灯块 / 是不是灯零件，需要就挂光效。
    /// 这里只做“一次性挂组件”，不做每帧扫描。
    /// </summary>
    [HarmonyPatch(typeof(PartAttribute), "Awake")]
    internal static class PatchPartAttributeAwake
    {
        private static void Postfix(PartAttribute __instance)
        {
            try
            {
                if (!RgbLightPlugin.Enabled.Value) return;
                if (__instance == null) return;
                if (RgbLightPlugin.RgbBlockEnabled.Value && __instance.Id == RgbBlock.Id)
                {
                    RgbBlock.SetupBlock(__instance);
                    return;
                }
                LightBeams.OnPartAwake(__instance);
            }
            catch (Exception)
            {
            }
        }

    /// <summary>m19680：读档时若 2991 还没注册进缓存（读档早于缓存重建），先补注册再走原版读档。</summary>
    [HarmonyPatch(typeof(Mod_Manager), "LoadPart")]
    internal static class RgbBlockLoadPartPatch
    {
        [HarmonyPrefix]
        private static void Prefix(string id)
        {
            try
            {
                if (string.IsNullOrEmpty(id)) return;
                if (id != RgbBlock.Id) return;
                RgbBlock.EnsureRegistered();
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// m21288：修「RGB 灯块存了档但读回来不见了」。
    ///
    /// 缓存里的 2991 是场景里的克隆体，为了不在船坞里凭空多出一块灯，注册时保持 SetActive(false)；
    /// 但原版 CustomInstantiate 只是 Instantiate(预制体)，预制体的激活状态会被一起复制过去，
    /// 于是读档出来的每一块 RGB 灯块都是 inactive —— 不渲染、不发光，看起来就像「存档没保存」。
    /// 这里在原版实例化之后把 2991 的实例重新激活（激活会触发 Awake，再由 Awake 补丁挂上灯与光晕）。
    /// </summary>
    [HarmonyPatch(typeof(Mod_Manager), "CustomInstantiate")]
    internal static class RgbBlockInstantiatePatch
    {
        private static void Postfix(GameObject __result)
        {
            try
            {
                if (__result == null) return;
                if (__result.activeSelf) return;
                var pa = __result.GetComponent<PartAttribute>();
                if (pa == null) return;
                if (pa.Id != RgbBlock.Id) return;
                __result.SetActive(true);
                RgbBlock.SetupBlock(pa);
                if (!RgbBlock.ActivationsLogged)
                {
                    RgbBlock.ActivationsLogged = true;
                    if (RgbLightPlugin.Log != null)
                    {
                        RgbLightPlugin.Log.LogInfo("[灯效] 读档时发现 RGB 灯块实例是未激活的（原版把预制体状态一起复制了），"
                            + "已重新激活；之后每块灯都会正常亮起");
                    }
                }
            }
            catch (Exception) { }
        }
    }
}
}