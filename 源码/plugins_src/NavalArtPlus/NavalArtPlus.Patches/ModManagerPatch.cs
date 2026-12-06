using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

internal static class ModManagerPatch
{
	[HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
	internal static class EnsureVanillaPartsCached_Patch
	{
		private static bool _done;

		[HarmonyPostfix]
		private static void Postfix(Mod_Manager __instance)
		{
			Plugin.Log.LogInfo((object)$"[ModManagerPatch] ★Postfix 进入, _done={_done}");
			if (!_done && !(__instance == null))
			{
				Dictionary<string, PartAttribute> dictionary = (Dictionary<string, PartAttribute>)_mapField.GetValue(__instance);
				List<PartAttribute> list = (List<PartAttribute>)_listField.GetValue(__instance);
				if (dictionary != null && dictionary.Count != 0)
				{
					_done = true;
					Plugin.Log.LogInfo((object)$"[ModManagerPatch] postfix running, map.Count={dictionary.Count}");
					CloneAircraft(__instance, dictionary, list, "1477", "3001", "1476", new BombOverride
					{
						bombName = "NUKE",
						bulletType = Weapon_Bullet.BulletType.HE,
						damage = 1.165E+09f,
						penetration = 16f,
						count = 1
					});
					CloneAircraft(__instance, dictionary, list, "871", "3002", "871", new BombOverride
					{
						bombName = "3002-AP",
						bulletType = Weapon_Bullet.BulletType.AP,
						damage = 68800f,
						penetration = 305f,
						count = 1
					});
					FixBasePartId(dictionary, "869", "871");
					FixBasePartId(dictionary, "870", "871");
					ApplyRemoteBomberStats(dictionary, "693");
					ApplyRemoteBomberStats(dictionary, "1477");
					ApplyFfarWeapon(dictionary, "693");
					ApplyFfarWeapon(dictionary, "1477");
					BuildNewAircraft(__instance, dictionary, list);
				}
			}
		}
	}

	private struct BombOverride
	{
		public string bombName;

		public Weapon_Bullet.BulletType bulletType;

		public float damage;

		public float penetration;

		public int count;
	}

	private const string NewAircraftId = "3003";

	private static readonly FieldInfo _mapField = AccessTools.Field(typeof(Mod_Manager), "vanillaPartMap");

	private static readonly FieldInfo _listField = AccessTools.Field(typeof(Mod_Manager), "vanillaPartList");

	private static void ApplyRemoteBomberStats(Dictionary<string, PartAttribute> map, string id)
	{
		if (!map.TryGetValue(id, out var value) || value == null)
		{
			return;
		}
		Aircraft_Rts component = value.GetComponent<Aircraft_Rts>();
		if (component == null)
		{
			return;
		}
		component.attackRadius = 3700f;
		AirWeapon[] airWeapons = component.airWeapons;
		for (int i = 0; i < airWeapons.Length; i++)
		{
			if (airWeapons[i] is AirWeapon_Bomb airWeapon_Bomb)
			{
				airWeapon_Bomb.count = 24;
			}
		}
		Plugin.Log.LogInfo((object)$"[RemoteBomber] {id} attackRadius=3700, bombs=24, type={component.aircraftType}");
	}

	private static void ApplyFfarWeapon(Dictionary<string, PartAttribute> map, string id)
	{
		if (!map.TryGetValue(id, out var value) || value == null)
		{
			return;
		}
		Aircraft_Rts component = value.GetComponent<Aircraft_Rts>();
		if (component == null)
		{
			return;
		}
		AirWeapon[] airWeapons = component.airWeapons;
		for (int i = 0; i < airWeapons.Length; i++)
		{
			if (airWeapons[i] is AirWeapon_Bomb airWeapon_Bomb)
			{
				airWeapon_Bomb.bombName = "FFAR \"小老鼠\" (Mighty Mouse)";
				airWeapon_Bomb.bulletType = Weapon_Bullet.BulletType.SAP;
				airWeapon_Bomb.damage = 500f;
				airWeapon_Bomb.penetration = 16f;
				airWeapon_Bomb.count = 24;
			}
		}
		Plugin.Log.LogInfo((object)("[FFAR] " + id + " weapon applied"));
	}

	private static void BuildNewAircraft(Mod_Manager mm, Dictionary<string, PartAttribute> map, List<PartAttribute> list)
	{
		Plugin.Log.LogInfo((object)"[ModManagerPatch] BuildNewAircraft(3003) start");
		if (map.ContainsKey("3003"))
		{
			Plugin.Log.LogInfo((object)"[ModManagerPatch] 3003 already in map, skip");
			return;
		}
		GameObject gameObject = Resources.Load<GameObject>("Parts/762");
		GameObject gameObject2 = Resources.Load<GameObject>("Parts/693");
		Plugin.Log.LogInfo((object)$"[ModManagerPatch] 762={gameObject != null}, 693={gameObject2 != null}");
		if (gameObject == null)
		{
			Plugin.Log.LogError((object)"[ModManagerPatch] 762 missing, abort");
			return;
		}
		GameObject gameObject3 = Object.Instantiate(gameObject, mm.transform);
		gameObject3.name = "3003";
		gameObject3.SetActive(value: false);
		MeshRenderer[] componentsInChildren = gameObject3.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
		for (int i = 0; i < componentsInChildren.Length; i++)
		{
			componentsInChildren[i].enabled = false;
		}
		if (gameObject2 != null)
		{
			GameObject gameObject4 = Object.Instantiate(gameObject2, gameObject3.transform);
			gameObject4.name = "693_Visual";
			Collider[] componentsInChildren2 = gameObject4.GetComponentsInChildren<Collider>(includeInactive: true);
			for (int i = 0; i < componentsInChildren2.Length; i++)
			{
				Object.Destroy(componentsInChildren2[i]);
			}
			PartAttribute[] componentsInChildren3 = gameObject4.GetComponentsInChildren<PartAttribute>(includeInactive: true);
			for (int i = 0; i < componentsInChildren3.Length; i++)
			{
				Object.Destroy(componentsInChildren3[i]);
			}
			Aircraft_Rts[] componentsInChildren4 = gameObject4.GetComponentsInChildren<Aircraft_Rts>(includeInactive: true);
			for (int i = 0; i < componentsInChildren4.Length; i++)
			{
				Object.Destroy(componentsInChildren4[i]);
			}
			Boid_Entity[] componentsInChildren5 = gameObject4.GetComponentsInChildren<Boid_Entity>(includeInactive: true);
			for (int i = 0; i < componentsInChildren5.Length; i++)
			{
				Object.Destroy(componentsInChildren5[i]);
			}
			gameObject4.transform.localPosition = Vector3.zero;
			gameObject4.transform.localRotation = Quaternion.identity;
			gameObject4.transform.localScale = Vector3.one;
			componentsInChildren = gameObject4.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
			for (int i = 0; i < componentsInChildren.Length; i++)
			{
				componentsInChildren[i].enabled = true;
			}
		}
		PartAttribute component = gameObject3.GetComponent<PartAttribute>();
		if (component == null)
		{
			Plugin.Log.LogError((object)"[ModManagerPatch] clone has no PartAttribute");
			Object.Destroy(gameObject3);
			return;
		}
		component.isModPart = false;
		component.basePartId = "693";
		component.InstanceId = -1;
		Aircraft_Rts component2 = gameObject3.GetComponent<Aircraft_Rts>();
		if (component2 != null)
		{
			ApplyFighterStats(component2);
			Plugin.Log.LogInfo((object)$"[ModManagerPatch] applied fighter stats, type={component2.aircraftType}");
		}
		map["3003"] = component;
		if (list != null && !list.Contains(component))
		{
			list.Add(component);
		}
		Plugin.Log.LogInfo((object)string.Format("[ModManagerPatch] {0} added. map={1}, list={2}", "3003", map.ContainsKey("3003"), list?.Contains(component)));
	}

	private static void ApplyFighterStats(Aircraft_Rts ac)
	{
		ac.aircraftType = Aircraft_Rts.AircraftType.Fighter;
		ac.takeOffWay = Aircraft_Rts.TakeOffLandingMode.Runway;
		ac.landingWay = Aircraft_Rts.TakeOffLandingMode.Runway;
		ac.maxSpeed = 550f;
		ac.maxHp = 800f;
		ac.climbRate = 60f;
		ac.takeoffRun = 60f;
		ac.firepower = 630f;
		ac.maneuverability = 80f;
		ac.airCombatAmmo = 180;
		ac.strafeWidth = 175f;
		ac.strafeRange = 3125f;
		ac.strafeDeployDistance = 400f;
		ac.capacity = 5f;
		ac.attackRadius = 2000f;
	}

	private static void CloneAircraft(Mod_Manager mm, Dictionary<string, PartAttribute> map, List<PartAttribute> list, string baseId, string newId, string basePartId, BombOverride bomb)
	{
		if (map.ContainsKey(newId) || !map.TryGetValue(baseId, out var value) || value == null)
		{
			return;
		}
		GameObject gameObject = Object.Instantiate(value.gameObject, mm.transform);
		gameObject.name = newId;
		gameObject.SetActive(value: false);
		PartAttribute component = gameObject.GetComponent<PartAttribute>();
		if (component == null)
		{
			Object.Destroy(gameObject);
			return;
		}
		component.basePartId = basePartId;
		component.isModPart = false;
		component.InstanceId = -1;
		Aircraft_Rts component2 = gameObject.GetComponent<Aircraft_Rts>();
		if (component2 != null)
		{
			AirWeapon[] airWeapons = component2.airWeapons;
			for (int i = 0; i < airWeapons.Length; i++)
			{
				if (airWeapons[i] is AirWeapon_Bomb airWeapon_Bomb)
				{
					airWeapon_Bomb.bombName = bomb.bombName;
					airWeapon_Bomb.bulletType = bomb.bulletType;
					airWeapon_Bomb.damage = bomb.damage;
					airWeapon_Bomb.penetration = bomb.penetration;
					airWeapon_Bomb.count = bomb.count;
				}
			}
			component2.inHangar = false;
			component2.parked = true;
			component2.isHided = false;
		}
		map[newId] = component;
		list?.Add(component);
	}

	private static void FixBasePartId(Dictionary<string, PartAttribute> map, string id, string baseId)
	{
		if (map.TryGetValue(id, out var value) && value != null)
		{
			value.basePartId = baseId;
		}
	}
}
