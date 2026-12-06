using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches
{
    /// <summary>克隆原版飞机并改写部件表，注入自定义机型。</summary>
    internal static class ModManagerPatch
    {
        // ★ 3003 的 ID，改这里就能换名
        private const string NewAircraftId = "3003";

        private static readonly FieldInfo _mapField =
            AccessTools.Field(typeof(Mod_Manager), "vanillaPartMap");
        private static readonly FieldInfo _listField =
            AccessTools.Field(typeof(Mod_Manager), "vanillaPartList");

        // ==================================================================
        // EnsureVanillaPartsCached 后处理
        // ==================================================================
        /// <summary>原版部件缓存完成后的注入补丁，只执行一次。</summary>
        [HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
        internal static class EnsureVanillaPartsCached_Patch
        {
            private static bool _done;

            [HarmonyPostfix]
            private static void Postfix(Mod_Manager __instance)
            {

                Plugin.Log.LogInfo($"[ModManagerPatch] ★Postfix 进入, _done={_done}");

                if (_done) return;
                if (__instance == null) return;

                var map = (Dictionary<string, PartAttribute>)_mapField.GetValue(__instance);
                var list = (List<PartAttribute>)_listField.GetValue(__instance);
                if (map == null || map.Count == 0) return;

                _done = true;

                Plugin.Log.LogInfo($"[ModManagerPatch] postfix running, map.Count={map.Count}");

                // ---- 3001 / 3002 克隆 ----
                CloneAircraft(__instance, map, list, "1477", "3001", "1476", new BombOverride
                {
                    bombName = "NUKE",
                    bulletType = Weapon_Bullet.BulletType.HE,
                    damage = 1.165E+09f,
                    penetration = 16f,
                    count = 1,
                });

                CloneAircraft(__instance, map, list, "871", "3002", "871", new BombOverride
                {
                    bombName = "3002-AP",
                    bulletType = Weapon_Bullet.BulletType.AP,
                    damage = 68800f,
                    penetration = 305f,
                    count = 1,
                });

                // ---- basePartId 修正 ----
                FixBasePartId(map, "869", "871");
                FixBasePartId(map, "870", "871");

                // ---- 693 / 1477 远距离投放 + FFAR 火箭弹 ----
                ApplyRemoteBomberStats(map, "693");
                ApplyRemoteBomberStats(map, "1477");
                ApplyFfarWeapon(map, "693");
                ApplyFfarWeapon(map, "1477");

                // ---- 3003 克隆 ----
                BuildNewAircraft(__instance, map, list);
            }
        }

        // ==================================================================
        // 远距离投放 + 挂载量
        // ==================================================================
        private static void ApplyRemoteBomberStats(Dictionary<string, PartAttribute> map, string id)
        {
            if (!map.TryGetValue(id, out var pa) || pa == null) return;
            var ac = pa.GetComponent<Aircraft_Rts>();
            if (ac == null) return;

            ac.attackRadius = 3700f;

            foreach (var w in ac.airWeapons)
            {
                if (w is AirWeapon_Bomb b)
                    b.count = 24;
            }

            Plugin.Log.LogInfo($"[RemoteBomber] {id} attackRadius=3700, bombs=24, type={ac.aircraftType}");
        }

        // ==================================================================
        // FFAR "小老鼠" 火箭弹
        // ==================================================================
        private static void ApplyFfarWeapon(Dictionary<string, PartAttribute> map, string id)
        {
            if (!map.TryGetValue(id, out var pa) || pa == null) return;
            var ac = pa.GetComponent<Aircraft_Rts>();
            if (ac == null) return;

            foreach (var w in ac.airWeapons)
            {
                if (w is AirWeapon_Bomb b)
                {
                    b.bombName    = "FFAR \"小老鼠\" (Mighty Mouse)";
                    b.bulletType  = Weapon_Bullet.BulletType.SAP;
                    b.damage      = 500f;
                    b.penetration = 16f;
                    b.count       = 24;
                    // 爆炸范围由 ArmorVsProjectileSolverPatch 统一处理
                }
            }

            Plugin.Log.LogInfo($"[FFAR] {id} weapon applied");
        }

        // ==================================================================
        // 3003：从 762 克隆物理 + 从 693 拿视觉 + 套用战斗机数据
        // ==================================================================
        private static void BuildNewAircraft(Mod_Manager mm,
                                              Dictionary<string, PartAttribute> map,
                                              List<PartAttribute> list)
        {
            Plugin.Log.LogInfo($"[ModManagerPatch] BuildNewAircraft({NewAircraftId}) start");

            if (map.ContainsKey(NewAircraftId))
            {
                Plugin.Log.LogInfo($"[ModManagerPatch] {NewAircraftId} already in map, skip");
                return;
            }

            var src762 = Resources.Load<GameObject>("Parts/762");
            var src693 = Resources.Load<GameObject>("Parts/693");
            Plugin.Log.LogInfo($"[ModManagerPatch] 762={(src762 != null)}, 693={(src693 != null)}");

            if (src762 == null)
            {
                Plugin.Log.LogError($"[ModManagerPatch] 762 missing, abort");
                return;
            }

            // 1) 克隆 762 作为基体
            var clone = UnityEngine.Object.Instantiate(src762, mm.transform);
            clone.name = NewAircraftId;
            clone.SetActive(false);

            // 2) 隐藏 762 自带的所有 mesh
            foreach (var mr in clone.GetComponentsInChildren<MeshRenderer>(true))
                mr.enabled = false;

            // 3) 附加 693 作为视觉
            if (src693 != null)
            {
                var visual = UnityEngine.Object.Instantiate(src693, clone.transform);
                visual.name = "693_Visual";

                foreach (var c in visual.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.Destroy(c);
                foreach (var p in visual.GetComponentsInChildren<PartAttribute>(true))
                    UnityEngine.Object.Destroy(p);
                foreach (var a in visual.GetComponentsInChildren<Aircraft_Rts>(true))
                    UnityEngine.Object.Destroy(a);
                foreach (var b in visual.GetComponentsInChildren<Boid_Entity>(true))
                    UnityEngine.Object.Destroy(b);

                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;

                foreach (var mr in visual.GetComponentsInChildren<MeshRenderer>(true))
                    mr.enabled = true;
            }

            // 4) PartAttribute
            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null)
            {
                Plugin.Log.LogError($"[ModManagerPatch] clone has no PartAttribute");
                UnityEngine.Object.Destroy(clone);
                return;
            }

            pa.isModPart = false;
            pa.basePartId = "693";
            pa.InstanceId = -1;

            // 5) 战斗机数据
            var ac = clone.GetComponent<Aircraft_Rts>();
            if (ac != null)
            {
                ApplyFighterStats(ac);
                Plugin.Log.LogInfo($"[ModManagerPatch] applied fighter stats, type={ac.aircraftType}");
            }

            // 6) map + list
            map[NewAircraftId] = pa;
            if (list != null && !list.Contains(pa))
                list.Add(pa);

            Plugin.Log.LogInfo($"[ModManagerPatch] {NewAircraftId} added. map={map.ContainsKey(NewAircraftId)}, list={list?.Contains(pa)}");
        }

        // ==================================================================
        // 通用工具
        // ==================================================================
        private struct BombOverride
        {
            /// <summary>覆盖后的炸弹显示名。</summary>
            public string bombName;
            /// <summary>覆盖后的弹种。</summary>
            public Weapon_Bullet.BulletType bulletType;
            /// <summary>覆盖后的伤害。</summary>
            public float damage;
            /// <summary>覆盖后的穿深。</summary>
            public float penetration;
            /// <summary>单次挂载数量。</summary>
            public int count;
        }

        private static void ApplyFighterStats(Aircraft_Rts ac)
        {
            ac.aircraftType = Aircraft_Rts.AircraftType.Fighter;
            ac.takeOffWay = Aircraft_Rts.TakeOffLandingMode.Runway;
            ac.landingWay = Aircraft_Rts.TakeOffLandingMode.Runway;
            ac.maxSpeed = 550f;               // ← 已降速，避免物理卡顿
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

        private static void CloneAircraft(Mod_Manager mm,
                                          Dictionary<string, PartAttribute> map,
                                          List<PartAttribute> list,
                                          string baseId, string newId, string basePartId,
                                          BombOverride bomb)
        {
            if (map.ContainsKey(newId)) return;
            if (!map.TryGetValue(baseId, out var src) || src == null) return;

            var clone = UnityEngine.Object.Instantiate(src.gameObject, mm.transform);
            clone.name = newId;
            clone.SetActive(false);

            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null) { UnityEngine.Object.Destroy(clone); return; }

            pa.basePartId = basePartId;
            pa.isModPart = false;
            pa.InstanceId = -1;

            var ac = clone.GetComponent<Aircraft_Rts>();
            if (ac != null)
            {
                foreach (var w in ac.airWeapons)
                {
                    if (w is AirWeapon_Bomb b)
                    {
                        b.bombName = bomb.bombName;
                        b.bulletType = bomb.bulletType;
                        b.damage = bomb.damage;
                        b.penetration = bomb.penetration;
                        b.count = bomb.count;
                    }
                }
                ac.inHangar = false;
                ac.parked = true;
                ac.isHided = false;
            }

            map[newId] = pa;
            list?.Add(pa);
        }

        private static void FixBasePartId(Dictionary<string, PartAttribute> map, string id, string baseId)
        {
            if (map.TryGetValue(id, out var pa) && pa != null)
                pa.basePartId = baseId;
        }
    }
}