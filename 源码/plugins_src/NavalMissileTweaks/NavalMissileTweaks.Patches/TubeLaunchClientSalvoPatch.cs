using HarmonyLib;
using ZigAeroSpace;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(Weapon_ASMLauncher), "TubeLaunchClient")]
internal static class TubeLaunchClientSalvoPatch
{
	private static bool _inSalvo;

	[HarmonyPrefix]
	private static bool Prefix(Weapon_ASMLauncher __instance, LauncherTube tube, out bool __result)
	{
		__result = false;
		if (_inSalvo)
		{
			return true;
		}
		if (!Plugin.EnableSalvoFire.Value)
		{
			return true;
		}
		if (__instance == null || __instance.moduleOwner == null)
		{
			return true;
		}
		if (__instance.warheadType == Weapon_ASMLauncher.WarheadType.AA)
		{
			return true;
		}
		bool flag = false;
		LauncherTube[] tubes = __instance.tubes;
		foreach (LauncherTube launcherTube in tubes)
		{
			if (launcherTube != null && !launcherTube.launched)
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			return true;
		}
		if (!SalvoManager.CanLaunch(__instance))
		{
			int fireControlCount = SalvoManager.GetFireControlCount(__instance.moduleOwner);
			Plugin.Log.LogInfo((object)("[Salvo] " + SalvoManager.LauncherId(__instance) + " BLOCKED " + $"(active={SalvoManager.GetActiveRoundCount(__instance)}/{fireControlCount} [FC Radars])"));
			return false;
		}
		Ship_Manager ship_Manager = __instance.moduleOwner.lockShip ?? __instance.targetShip;
		if (ship_Manager == null)
		{
			return true;
		}
		MissileTarget missileTarget = new MissileTarget();
		missileTarget.mode = ((ship_Manager.modules.Length != 0) ? MissileTarget.Mode.ShipModule : MissileTarget.Mode.ShipCoord);
		missileTarget.networkIndex = ship_Manager.netId;
		_inSalvo = true;
		SalvoManager.BeginSalvo(__instance);
		int num = 0;
		try
		{
			tubes = __instance.tubes;
			foreach (LauncherTube launcherTube2 in tubes)
			{
				if (launcherTube2 == null || launcherTube2.launched)
				{
					continue;
				}
				int[] array = __instance.FindLauncherTubeByIndex(launcherTube2);
				if (array[0] == -1 || array[1] == -1)
				{
					continue;
				}
				int num2 = -1;
				if (launcherTube2.singleMissileList != null)
				{
					for (int j = 0; j < launcherTube2.singleMissileList.Count; j++)
					{
						if (!launcherTube2.singleMissileList[j].launched)
						{
							num2 = j;
							break;
						}
					}
				}
				if (num2 != -1)
				{
					__instance.targetShip = ship_Manager;
					__instance.moduleOwner.networkShip.ShipFireMissile(array, num2, missileTarget);
					launcherTube2.launched = true;
					num++;
				}
			}
		}
		finally
		{
			SalvoManager.EndSalvo(__instance);
			_inSalvo = false;
		}
		if (num == 0)
		{
			SalvoManager.RemoveEmptyLastRound(__instance);
		}
		else
		{
			Plugin.Log.LogInfo((object)("[Salvo] " + SalvoManager.LauncherId(__instance) + " " + $"manual-salvo fired {num} missiles"));
			__result = true;
		}
		return false;
	}
}
