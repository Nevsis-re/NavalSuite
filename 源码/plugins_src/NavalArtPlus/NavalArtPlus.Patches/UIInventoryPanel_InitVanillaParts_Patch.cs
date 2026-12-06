using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(UI_InventoryPanel), "InitVanillaParts")]
internal static class UIInventoryPanel_InitVanillaParts_Patch
{
	private static readonly FieldInfo _mapField = AccessTools.Field(typeof(Mod_Manager), "vanillaPartMap");

	[HarmonyPrefix]
	private static void Prefix()
	{
		Mod_Manager instance = Mod_Manager.instance;
		if (instance == null)
		{
			return;
		}
		Dictionary<string, PartAttribute> dictionary = (Dictionary<string, PartAttribute>)_mapField.GetValue(instance);
		if (dictionary == null)
		{
			return;
		}
		int num = 0;
		foreach (KeyValuePair<string, PartAttribute> item in dictionary)
		{
			PartAttribute value = item.Value;
			if (!(value == null) && value.cubeClass != PartClass.Hide && value.inventoryVersion > num)
			{
				num = value.inventoryVersion;
			}
		}
		if (num <= 0)
		{
			num = 1;
		}
		foreach (KeyValuePair<string, PartAttribute> item2 in dictionary)
		{
			PartAttribute value2 = item2.Value;
			if (!(value2 == null) && value2.cubeClass == PartClass.Hide)
			{
				value2.inventoryVersion = num;
				if (value2.GetComponent<Weapon_Turrent>() != null || value2.GetComponent<Weapon_Torpedo>() != null || value2.GetComponent<Weapon_AntiAirGun>() != null || value2.GetComponent("Weapon_ASMLauncher") != null)
				{
					value2.cubeClass = PartClass.Weapon;
				}
				else if (value2.GetComponent<Aircraft_Rts>() != null)
				{
					value2.cubeClass = PartClass.Aircraft;
				}
				else if (value2.GetComponent<Part_Engine>() != null)
				{
					value2.cubeClass = PartClass.Engine;
				}
				else if (value2.GetComponent<Module>() != null)
				{
					value2.cubeClass = PartClass.Module;
				}
				else
				{
					value2.cubeClass = PartClass.Decoration;
				}
			}
		}
	}
}
