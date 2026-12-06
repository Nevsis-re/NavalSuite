using System.Collections.Generic;
using UnityEngine;

namespace ElectronicWarfareTweaks;

public static class EwRegistry
{
	private static readonly Dictionary<Ship_Manager, EwProfile> _profiles = new Dictionary<Ship_Manager, EwProfile>();

	public static void Register(Ship_Manager ship, PartAttribute[] parts)
	{
		if (!((Object)(object)ship == null))
		{
			if (parts == null || parts.Length == 0)
			{
				_profiles.Remove(ship);
				return;
			}
			_profiles[ship] = new EwProfile
			{
				Ship = ship,
				Team = ship.team,
				EwParts = parts
			};
		}
	}

	public static void Unregister(Ship_Manager ship)
	{
		if (!((Object)(object)ship == null))
		{
			_profiles.Remove(ship);
		}
	}

	public static EwProfile Get(Ship_Manager ship)
	{
		if ((Object)(object)ship == null)
		{
			return null;
		}
		EwProfile value;
		return _profiles.TryGetValue(ship, out value) ? value : null;
	}

	public static bool HasActiveEwOnTeam(int team)
	{
		foreach (KeyValuePair<Ship_Manager, EwProfile> profile in _profiles)
		{
			EwProfile value = profile.Value;
			if ((Object)(object)value.Ship == null || !value.Ship.isAlive || value.Team != team || !HasLivePart(value))
			{
				continue;
			}
			return true;
		}
		return false;
	}

	private static bool HasLivePart(EwProfile p)
	{
		if (p.EwParts == null)
		{
			return false;
		}
		PartAttribute[] ewParts = p.EwParts;
		foreach (PartAttribute partAttribute in ewParts)
		{
			if (!(partAttribute == null))
			{
				Module module = partAttribute.module;
				if (!(module == null) && module.status != Module.ModuleStatus.Destroyed)
				{
					return true;
				}
			}
		}
		return false;
	}
}
