using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace NavalArtPlus
{
    /// <summary>NavalArt Plus 插件入口，加载后打全部补丁。</summary>
    [BepInPlugin("yourname.navalartplus", "NavalArt Plus", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>插件日志。</summary>
        public static ManualLogSource Log;
        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            _harmony = new Harmony("yourname.navalartplus");
            _harmony.PatchAll();
            Log.LogInfo("NavalArt Plus loaded.");
        }

        private void OnDestroy() => _harmony?.UnpatchSelf();
    }
}