using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace NavalWeaponOverrides
{
    /// <summary>Naval Weapon Overrides 插件入口，加载配置并打补丁。</summary>
    [BepInPlugin("yourname.navalweaponoverrides", "Naval Weapon Overrides", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>插件日志。</summary>
        public static ManualLogSource Log;
        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            try
            {
                Log.LogInfo("[WeaponOverride] Awake START");

                string cfgDir = Paths.ConfigPath;
                if (!Directory.Exists(cfgDir))
                {
                    Directory.CreateDirectory(cfgDir);
                    Log.LogInfo($"[WeaponOverride] Created config dir: {cfgDir}");
                }
                Log.LogInfo($"[WeaponOverride] Config directory: {cfgDir}");

                WeaponOverrideManager.Load();

                _harmony = new Harmony("yourname.navalweaponoverrides");
                _harmony.PatchAll();
                Log.LogInfo($"[WeaponOverride] Patched methods: {_harmony.GetPatchedMethods().Count()}");
            }
            catch (System.Exception ex)
            {
                Log.LogError($"[WeaponOverride] FATAL in Awake:\n{ex}");
            }

            Log.LogInfo("[WeaponOverride] Awake END");
        }

        private void OnDestroy() => _harmony?.UnpatchSelf();
    }
}