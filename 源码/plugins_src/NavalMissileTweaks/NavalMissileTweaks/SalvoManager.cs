using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ZigAeroSpace;

namespace NavalMissileTweaks;

public static class SalvoManager
{
	public sealed class Round
	{
		public readonly HashSet<uint> MissileNetIds = new HashSet<uint>();

		public readonly float CreateTime = Time.time;
	}

	public sealed class ShipRecord
	{
		public readonly List<Round> ActiveRounds = new List<Round>();

		public int TotalRoundsFired;
	}

	private static readonly Dictionary<Ship_Manager, ShipRecord> Records = new Dictionary<Ship_Manager, ShipRecord>();

	private static readonly Dictionary<Ship_Manager, Round> CurrentRound = new Dictionary<Ship_Manager, Round>();

	public static string ShipId(Ship_Manager ship)
	{
		if (ship == null)
		{
			return "null";
		}
		return $"{ship.name}#{ship.GetHashCode():X}";
	}

	public static string LauncherId(Weapon_ASMLauncher launcher)
	{
		if (launcher == null || launcher.moduleOwner == null)
		{
			return "null";
		}
		return ShipId(launcher.moduleOwner);
	}

	private static ShipRecord GetOrCreate(Ship_Manager ship)
	{
		if (!Records.TryGetValue(ship, out var value))
		{
			value = new ShipRecord();
			Records[ship] = value;
		}
		return value;
	}

	private static void CleanupStaleRounds(Ship_Manager ship, ShipRecord record)
	{
		if (record == null)
		{
			return;
		}
		List<Round> activeRounds = record.ActiveRounds;
		for (int num = activeRounds.Count - 1; num >= 0; num--)
		{
			if (Time.time - activeRounds[num].CreateTime > 90f)
			{
				activeRounds.RemoveAt(num);
				Plugin.Log.LogInfo((object)("[Salvo] " + ShipId(ship) + " stale round removed (timeout)"));
			}
		}
	}

	public static int GetActiveRoundCount(Weapon_ASMLauncher launcher)
	{
		if (launcher == null || launcher.moduleOwner == null)
		{
			return 0;
		}
		if (!Records.TryGetValue(launcher.moduleOwner, out var value))
		{
			return 0;
		}
		return value.ActiveRounds.Count;
	}

	public static int GetFireControlCount(Ship_Manager ship)
	{
		if (ship == null || ship.modules == null)
		{
			return 0;
		}
		string[] array = (from s in Plugin.FireControlRadarIds.Value.Split(new char[1] { ',' })
			select s.Trim() into s
			where s.Length > 0
			select s).ToArray();
		if (array.Length == 0)
		{
			return 1;
		}
		int num = 0;
		Module[] modules = ship.modules;
		foreach (Module module in modules)
		{
			if (module == null || module.gameObject == null || module.status != Module.ModuleStatus.Normal)
			{
				continue;
			}
			string name = module.gameObject.name;
			string[] array2 = array;
			foreach (string value in array2)
			{
				if (name.Contains(value))
				{
					num++;
					break;
				}
			}
		}
		return num;
	}

	public static bool CanLaunch(Weapon_ASMLauncher launcher)
	{
		if (launcher == null || launcher.moduleOwner == null)
		{
			return false;
		}
		if (!Plugin.EnforceSalvoRateLimit.Value)
		{
			return true;
		}
		Ship_Manager moduleOwner = launcher.moduleOwner;
		ShipRecord orCreate = GetOrCreate(moduleOwner);
		CleanupStaleRounds(moduleOwner, orCreate);
		int fireControlCount = GetFireControlCount(moduleOwner);
		if (fireControlCount <= 0)
		{
			return false;
		}
		return orCreate.ActiveRounds.Count < fireControlCount;
	}

	public static void BeginSalvo(Weapon_ASMLauncher launcher)
	{
		Ship_Manager ship_Manager = launcher?.moduleOwner;
		if (!(ship_Manager == null))
		{
			ShipRecord orCreate = GetOrCreate(ship_Manager);
			if (CurrentRound.TryGetValue(ship_Manager, out var value) && value.MissileNetIds.Count == 0)
			{
				orCreate.ActiveRounds.Remove(value);
			}
			orCreate.TotalRoundsFired++;
			Round round = new Round();
			orCreate.ActiveRounds.Add(round);
			CurrentRound[ship_Manager] = round;
			int fireControlCount = GetFireControlCount(ship_Manager);
			Plugin.Log.LogInfo((object)($"[Salvo] {ShipId(ship_Manager)} round #{orCreate.TotalRoundsFired} started " + $"(active={orCreate.ActiveRounds.Count}/{fireControlCount} [FC Radars])"));
		}
	}

	public static void EndSalvo(Weapon_ASMLauncher launcher)
	{
	}

	public static void RemoveEmptyLastRound(Weapon_ASMLauncher launcher)
	{
		Ship_Manager ship_Manager = launcher?.moduleOwner;
		if (ship_Manager == null || !Records.TryGetValue(ship_Manager, out var value))
		{
			return;
		}
		List<Round> activeRounds = value.ActiveRounds;
		if (activeRounds.Count == 0)
		{
			return;
		}
		Round round = activeRounds[activeRounds.Count - 1];
		if (round.MissileNetIds.Count == 0)
		{
			activeRounds.RemoveAt(activeRounds.Count - 1);
			value.TotalRoundsFired--;
			if (CurrentRound.TryGetValue(ship_Manager, out var value2) && value2 == round)
			{
				CurrentRound.Remove(ship_Manager);
			}
			Plugin.Log.LogInfo((object)("[Salvo] " + ShipId(ship_Manager) + " empty round discarded"));
		}
	}

	public static void RecordLaunch(LauncherTube tube, Weapon_GenericMissile missile)
	{
		if (tube == null || tube.launcher == null)
		{
			return;
		}
		Ship_Manager moduleOwner = tube.launcher.moduleOwner;
		if (moduleOwner == null)
		{
			return;
		}
		uint num = ((missile != null) ? missile.netId : 0u);
		if (num != 0)
		{
			if (!CurrentRound.TryGetValue(moduleOwner, out var value))
			{
				value = new Round();
				GetOrCreate(moduleOwner).ActiveRounds.Add(value);
				CurrentRound[moduleOwner] = value;
				Plugin.Log.LogInfo((object)("[Salvo] " + ShipId(moduleOwner) + " implicit round started"));
			}
			value.MissileNetIds.Add(num);
		}
	}

	public static void NotifyResolved(Weapon_GenericMissile missile)
	{
		if (missile == null)
		{
			return;
		}
		uint netId = missile.netId;
		if (netId == 0)
		{
			return;
		}
		foreach (KeyValuePair<Ship_Manager, ShipRecord> record in Records)
		{
			List<Round> activeRounds = record.Value.ActiveRounds;
			for (int num = activeRounds.Count - 1; num >= 0; num--)
			{
				if (activeRounds[num].MissileNetIds.Remove(netId) && activeRounds[num].MissileNetIds.Count == 0)
				{
					activeRounds.RemoveAt(num);
					int fireControlCount = GetFireControlCount(record.Key);
					Plugin.Log.LogInfo((object)("[Salvo] " + ShipId(record.Key) + " round resolved " + $"(active={activeRounds.Count}/{fireControlCount} [FC Radars])"));
				}
			}
		}
	}
}
