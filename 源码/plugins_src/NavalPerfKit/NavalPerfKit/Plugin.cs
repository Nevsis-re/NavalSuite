using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NavalPerfKit.Config;
using NavalPerfKit.Core;

namespace NavalPerfKit;

[BepInPlugin("yourname.navalperfkit", "Naval Perf Kit", "0.1.0")]
public class Plugin : BaseUnityPlugin
{
	public static ManualLogSource Log;

	private Harmony _harmony;

	private void Awake()
	{
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		PerfConfig.Bind(((BaseUnityPlugin)this).Config);
		_harmony = new Harmony("yourname.navalperfkit");
		_harmony.PatchAll();
		BoidCollisionBatcher.Probe();
		Log.LogInfo((object)"Naval Perf Kit loaded.");
	}

	private void OnDestroy()
	{
		Harmony harmony = _harmony;
		if (harmony != null)
		{
			harmony.UnpatchSelf();
		}
	}
}
