using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(UI_MissileButton), "HideBtn")]
internal static class MissileButtonHidePatch
{
	[HarmonyPrefix]
	private static bool Prefix(UI_MissileButton __instance)
	{
		LauncherTube launcherTube = ((__instance != null) ? __instance.tube : null);
		if (launcherTube == null || launcherTube.launcher == null)
		{
			return true;
		}
		Weapon_ASMLauncher launcher = launcherTube.launcher;
		bool flag = false;
		if (launcher.tubes != null)
		{
			LauncherTube[] tubes = launcher.tubes;
			foreach (LauncherTube launcherTube2 in tubes)
			{
				if (launcherTube2?.singleMissileList == null)
				{
					continue;
				}
				for (int j = 0; j < launcherTube2.singleMissileList.Count; j++)
				{
					if (!launcherTube2.singleMissileList[j].launched)
					{
						flag = true;
						break;
					}
				}
				if (flag)
				{
					break;
				}
			}
		}
		if (flag)
		{
			return false;
		}
		return true;
	}
}
