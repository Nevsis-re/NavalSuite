using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Zig.PerkSystem;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(SquadronPerkTable), "get_PerkTable")]
internal static class SquadronPerkTablePatch
{
	private static void Postfix(SquadronPerkTable __instance, ref IEnumerable<Perk<SquadronModifier>> __result)
	{
		SquadronPerk[] perks = __instance.Perks;
		if (perks == null || perks.Any((SquadronPerk p) => p != null && p.Id == 101))
		{
			return;
		}
		List<SquadronPerk> list = new List<SquadronPerk>(perks);
		foreach (SquadronPerk item in list)
		{
			if (item != null)
			{
				item.Hide = false;
			}
		}
		SetPerk(list, 16, 2, new Modifier<SquadronModifier>[4]
		{
			Mod(SquadronModifier.AADamageTaken, 7f),
			Mod(SquadronModifier.MoraleRecover, -20f),
			Mod(SquadronModifier.ResupplyDuration, 30f),
			Mod(SquadronModifier.FormationCapacity, 3f)
		}, new int[0], new int[0]);
		SetPerk(list, 52, 2, new Modifier<SquadronModifier>[4]
		{
			Mod(SquadronModifier.AADamageTaken, 5f),
			Mod(SquadronModifier.MoraleRecover, -20f),
			Mod(SquadronModifier.ResupplyDuration, 20f),
			Mod(SquadronModifier.FormationCapacity, 2f)
		}, new int[1] { 16 }, new int[0]);
		SetPerk(list, 38, 2, new Modifier<SquadronModifier>[4]
		{
			Mod(SquadronModifier.AADamageTaken, 7f),
			Mod(SquadronModifier.MoraleRecover, -20f),
			Mod(SquadronModifier.ResupplyDuration, 30f),
			Mod(SquadronModifier.FormationCapacity, 3f)
		}, new int[0], new int[1] { 47 });
		SetPerk(list, 53, 2, new Modifier<SquadronModifier>[4]
		{
			Mod(SquadronModifier.AADamageTaken, 5f),
			Mod(SquadronModifier.MoraleRecover, -20f),
			Mod(SquadronModifier.ResupplyDuration, 20f),
			Mod(SquadronModifier.FormationCapacity, 2f)
		}, new int[1] { 38 }, new int[0]);
		SetPerk(list, 12, 3, new Modifier<SquadronModifier>[4]
		{
			Mod(SquadronModifier.AADamageTaken, 5f),
			Mod(SquadronModifier.MoraleRecover, -20f),
			Mod(SquadronModifier.ResupplyDuration, 30f),
			Mod(SquadronModifier.FormationCapacity, 3f)
		}, new int[0], new int[1] { 46 });
		list.Add(MakePerk(101, Aircraft_Rts.AircraftType.Bomber, 2, new int[1] { 52 }, new Modifier<SquadronModifier>[5]
		{
			Mod(SquadronModifier.AADamageTaken, 8f),
			Mod(SquadronModifier.ResupplyDuration, 90f),
			Mod(SquadronModifier.InterceptDamageTaken, -5f),
			Mod(SquadronModifier.CruiseSpeed, 5f),
			Mod(SquadronModifier.FormationCapacity, 9f)
		}));
		list.Add(MakePerk(102, Aircraft_Rts.AircraftType.TorpedoBomber, 2, new int[1] { 53 }, new Modifier<SquadronModifier>[5]
		{
			Mod(SquadronModifier.AADamageTaken, 8f),
			Mod(SquadronModifier.ResupplyDuration, 90f),
			Mod(SquadronModifier.InterceptDamageTaken, -5f),
			Mod(SquadronModifier.CruiseSpeed, 5f),
			Mod(SquadronModifier.FormationCapacity, 9f)
		}));
		list.Add(MakePerk(103, Aircraft_Rts.AircraftType.DiveBomber, 2, new int[1] { 12 }, new Modifier<SquadronModifier>[5]
		{
			Mod(SquadronModifier.AADamageTaken, 10f),
			Mod(SquadronModifier.ResupplyDuration, 70f),
			Mod(SquadronModifier.InterceptDamageTaken, -5f),
			Mod(SquadronModifier.CruiseSpeed, 10f),
			Mod(SquadronModifier.FormationCapacity, 7f)
		}));
		list.Add(MakePerk(104, Aircraft_Rts.AircraftType.Fighter, 1, new int[1] { 43 }, new Modifier<SquadronModifier>[6]
		{
			Mod(SquadronModifier.FormationCapacity, 4f),
			Mod(SquadronModifier.Maneuverability, 10f),
			Mod(SquadronModifier.CruiseSpeed, 5f),
			Mod(SquadronModifier.Firepower, 40f),
			Mod(SquadronModifier.AirCombatAmmo, 10f),
			Mod(SquadronModifier.InterceptDamageTaken, -5f)
		}));
		__instance.Perks = list.ToArray();
		__result = __instance.Perks;
	}

	private static Modifier<SquadronModifier> Mod(SquadronModifier t, float v)
	{
		return new Modifier<SquadronModifier>
		{
			Type = t,
			Value = v
		};
	}

	private static void SetPerk(List<SquadronPerk> list, int id, int cost, Modifier<SquadronModifier>[] mods, int[] deps, int[] mutex)
	{
		SquadronPerk squadronPerk = list.FirstOrDefault((SquadronPerk x) => x != null && x.Id == id);
		if (squadronPerk != null)
		{
			squadronPerk.Cost = cost;
			squadronPerk.Modifiers = mods;
			squadronPerk.Rule = new PerkRule
			{
				Dependencies = deps,
				MutuallyExclusives = mutex
			};
		}
	}

	private static SquadronPerk MakePerk(int id, Aircraft_Rts.AircraftType type, int cost, int[] deps, Modifier<SquadronModifier>[] mods)
	{
		return new SquadronPerk
		{
			Id = id,
			Name = "{Perk" + id + "}",
			Description = "{Perk" + id + "_Description}",
			Cost = cost,
			Hide = false,
			SquadronType = type,
			Rule = new PerkRule
			{
				Dependencies = deps,
				MutuallyExclusives = new int[0]
			},
			Modifiers = mods
		};
	}
}
