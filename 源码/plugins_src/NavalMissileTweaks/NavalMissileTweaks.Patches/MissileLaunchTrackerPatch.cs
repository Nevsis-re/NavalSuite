using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(Weapon_ASMLauncher), "Launch")]
internal static class MissileLaunchTrackerPatch
{
	[HarmonyPostfix]
	private static void Postfix(Weapon_ASMLauncher __instance, LauncherTube tube, Weapon_GenericMissile weaponCompo)
	{
		SalvoManager.RecordLaunch(tube, weaponCompo);
		if (!Plugin.EnableSalvoFire.Value || __instance.warheadType == Weapon_ASMLauncher.WarheadType.AA || tube == null || tube.singleMissileList == null)
		{
			return;
		}
		int num = 0;
		for (int i = 0; i < tube.singleMissileList.Count; i++)
		{
			if (!tube.singleMissileList[i].launched)
			{
				num++;
			}
		}
		if (num > 0)
		{
			tube.launched = false;
		}
	}
}
