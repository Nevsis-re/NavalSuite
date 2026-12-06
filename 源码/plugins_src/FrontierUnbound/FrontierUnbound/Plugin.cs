using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace FrontierUnbound;

[BepInPlugin("frontier.unbound", "Frontier Unbound", "1.1.0")]
public class Plugin : BaseUnityPlugin
{
	public const string GUID = "frontier.unbound";

	internal static ManualLogSource Log;

	internal static Harmony Harmony;

	private void Awake()
	{
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_002d: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		BoundsConfig.Init(((BaseUnityPlugin)this).Config);
		_ = MainThreadRunner.Instance;
		Harmony = new Harmony("frontier.unbound");
		Harmony.PatchAll();
		Log.LogInfo((object)$"FrontierUnbound loaded. World={BoundsConfig.WorldScale.Value}x, Pathfind={BoundsConfig.PathfindingScale.Value}x");
	}

	private void OnDestroy()
	{
		Harmony harmony = Harmony;
		if (harmony != null)
		{
			harmony.UnpatchSelf();
		}
	}
}
