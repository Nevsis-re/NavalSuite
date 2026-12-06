using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 机库飞机预览修复（m17848）。
    ///
    /// 原版行为：`UI_SquadronPanel.LoadAircraftInformation` 直接把“机库里的那架飞机”交给
    /// `Camera_Aircraft` 预览。但机库里的飞机是 `SetActive(false)` 的（未激活），Unity 不会渲染
    /// 未激活的物体，所以预览框里只有一块空的渲染纹理 + `hangarAircraftMask` 遮罩。
    ///
    /// 做法：飞机未激活时，克隆一份“只用于看”的预览体——
    ///   - 去掉 Aircraft_Rts / PartAttribute / Collider / Rigidbody，避免它参与逻辑、物理和拾取；
    ///   - 放到船体上方 300m 的空中（不跟船体模型互相遮挡），层设为 17（预览相机只在 17 层）；
    ///   - 把预览相机的 ship 指向克隆体，并隐藏原版的“在机库中”遮罩；
    ///   - 下一帧再激活克隆体（等 Destroy 真正生效），关闭面板时销毁。
    /// </summary>
    internal static class HangarPreview
    {
        private const string LogTag = "[机库预览] ";
        private const int PreviewLayer = 17;

        private static GameObject _clone;
        private static GameObject _driverObject;
        private static bool _logged;

        /// <summary>在机库面板里生成未激活飞机的预览副本。</summary>
        internal static void Apply(UI_SquadronPanel panel, Aircraft_Rts aircraft)
        {
            try
            {
                if (panel == null || aircraft == null) return;

                Clear();

                // 激活的飞机本来就能预览，不用管
                if (aircraft.gameObject.activeInHierarchy) return;

                GameObject clone = UnityEngine.Object.Instantiate(aircraft.gameObject);
                if (clone == null) return;

                clone.name = "NavalSuite_HangarPreview";
                clone.transform.SetParent(null, false);
                clone.transform.position = aircraft.transform.position + Vector3.up * 300f;
                clone.transform.rotation = aircraft.transform.rotation;

                // 只保留“看得见”的部分
                Strip<Aircraft_Rts>(clone);
                Strip<PartAttribute>(clone);
                Strip<Collider>(clone);
                Strip<Rigidbody>(clone);
                AudioSource[] sounds = clone.GetComponentsInChildren<AudioSource>(true);
                for (int i = 0; i < sounds.Length; i++) sounds[i].mute = true;

                UI_AircraftPanel.SetLayerRecursively(clone, PreviewLayer);

                clone.SetActive(false);
                _clone = clone;

                if (panel.aircraftCam != null)
                {
                    panel.aircraftCam.ship = clone;
                    panel.aircraftCam.offset = Vector3.zero;
                }
                if (panel.hangarAircraftMask != null) panel.hangarAircraftMask.SetActive(false);

                _driverObject = new GameObject("NavalSuite_HangarPreviewDriver");
                HangarPreviewDriver driver = _driverObject.AddComponent<HangarPreviewDriver>();
                driver.Target = clone;

                if (!_logged)
                {
                    _logged = true;
                    Log("机库里的飞机是未激活状态，原版不渲染所以预览框是空的；现在改为克隆一架只看不动的预览体，"
                        + "选中机库飞机也能看到模型了（不影响存档和战斗）。");
                }
            }
            catch (Exception ex)
            {
                Warn("机库预览失败：" + ex.Message);
            }
        }

        /// <summary>清理预览副本与驱动物体。</summary>
        internal static void Clear()
        {
            try
            {
                if (_clone != null) UnityEngine.Object.Destroy(_clone);
                _clone = null;

                if (_driverObject != null) UnityEngine.Object.Destroy(_driverObject);
                _driverObject = null;
            }
            catch (Exception) { }
        }

        private static void Strip<T>(GameObject root) where T : Component
        {
            T[] list = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null) UnityEngine.Object.Destroy(list[i]);
            }
        }

        private static void Log(string message)
        {
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + message);
        }

        private static void Warn(string message)
        {
            if (Suite.Log != null) Suite.Log.LogWarning(LogTag + message);
        }
    }

    /// <summary>下一帧把预览体激活（Destroy 是延迟执行的）。</summary>
    public class HangarPreviewDriver : MonoBehaviour
    {
        /// <summary>预览驱动目标。</summary>
        public GameObject Target;
        private int _createdFrame;

        private void Awake()
        {
            _createdFrame = Time.frameCount;
        }

        private void Update()
        {
            if (Target == null)
            {
                UnityEngine.Object.Destroy(gameObject);
                return;
            }
            if (Time.frameCount > _createdFrame && !Target.activeSelf) Target.SetActive(true);
        }
    }

    /// <summary>加载飞机信息后生成预览。</summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "LoadAircraftInformation")]
    internal static class HangarPreviewLoadPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_SquadronPanel __instance, Aircraft_Rts aircraft)
        {
            HangarPreview.Apply(__instance, aircraft);
        }
    }

    /// <summary>卸载飞机信息前清理预览。</summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "UnloadAirCraftInformation")]
    internal static class HangarPreviewUnloadPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            HangarPreview.Clear();
        }
    }
}
