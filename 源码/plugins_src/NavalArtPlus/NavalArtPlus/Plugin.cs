using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace NavalArtPlus;

[BepInPlugin("yourname.navalartplus", "NavalArt Plus", "1.0.0")]
public class Plugin : BaseUnityPlugin
{
	public static ManualLogSource Log;

	private Harmony _harmony;

	private void Awake()
	{
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		//IL_001b: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		_harmony = new Harmony("yourname.navalartplus");
		_harmony.PatchAll();
		Log.LogInfo((object)"NavalArt Plus loaded.");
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
