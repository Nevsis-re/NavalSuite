using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 补给件：克隆原版装饰/机库零件，按 ID 给 5km 内友军加光环。
    ///
    ///   2998 / 2999 / 3000（源 952 / 1475 / 982）    每分钟给 5km 内友军回 1000 点生命
    ///   2995 / 2996 / 2997（源 186 / 1238 / 1475）    每 10 分钟给 5km 内友军回 10% 备弹
    ///   2993 / 2994       （源 588 / 589）            每分钟给 5km 内友军补充 1 架损失的飞机
    ///
    /// 数值按需求硬编码（用户明确不写配置表）。
    /// 距离：Game.DISTANCE_RATIO = 2，即 1 引擎单位 = 2 米，5km = 2500 引擎单位。
    /// </summary>
    internal static class SupplyAura
    {
        /// <summary>补给件类型。</summary>
        internal enum Kind
        {
            Heal,
            Ammo,
            Aircraft
        }

        /// <summary>补给件克隆定义。</summary>
        internal sealed class Def
        {
            /// <summary>新零件 ID。</summary>
            internal readonly string NewId;
            /// <summary>来源零件 ID。</summary>
            internal readonly string SourceId;
            /// <summary>补给类型。</summary>
            internal readonly Kind Kind;

            /// <summary>创建补给件定义。</summary>
            internal Def(string newId, string sourceId, Kind kind)
            {
                NewId = newId;
                SourceId = sourceId;
                Kind = kind;
            }
        }

        /// <summary>全部补给件定义。</summary>
        internal static readonly Def[] Defs = new Def[]
        {
            new Def("2998", "952",  Kind.Heal),
            new Def("2999", "1475", Kind.Heal),
            new Def("3000", "982",  Kind.Heal),
            new Def("2995", "186",  Kind.Ammo),
            new Def("2996", "1238", Kind.Ammo),
            new Def("2997", "1475", Kind.Ammo),
            new Def("2993", "588",  Kind.Aircraft),
            new Def("2994", "589",  Kind.Aircraft),
        };

        /// <summary>光环半径（米）。</summary>
        internal const float RadiusMeters = 5000f;
        /// <summary>每分钟恢复量。</summary>
        internal const int HealPerMinute = 1000;
        /// <summary>弹药补给间隔（秒）。</summary>
        internal const float AmmoInterval = 600f;
        /// <summary>治疗间隔（秒）。</summary>
        internal const float HealInterval = 60f;
        /// <summary>每次补给的弹药比例。</summary>
        internal const float AmmoFraction = 0.10f;

        /// <summary>5km 换算成引擎单位（DISTANCE_RATIO = 2 → 2500）。</summary>
        private static readonly float RadiusEngine = RadiusMeters / Game.DISTANCE_RATIO;

        private static readonly HashSet<string> Ids = BuildIds();
        private static readonly List<PartAttribute> Registered = new List<PartAttribute>();
        private static readonly Dictionary<int, float> NextHealAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> NextAmmoAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> NextPlaneAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, int> MissileCap = new Dictionary<int, int>();
        private static MethodInfo _magazineRoundsSetter;

        private static float _nextTick;
        private static float _nextEnsure;

        private static HashSet<string> BuildIds()
        {
            var set = new HashSet<string>();
            for (int i = 0; i < Defs.Length; i++) set.Add(Defs[i].NewId);
            return set;
        }

        /// <summary>判断零件 ID 是否为补给件。</summary>
        internal static bool IsSupplyId(string id)
        {
            return id != null && Ids.Contains(id);
        }

        /// <summary>登记补给件实例。</summary>
        internal static void Register(PartAttribute pa)
        {
            if (pa == null) return;
            for (int i = 0; i < Registered.Count; i++)
            {
                if (Registered[i] == pa) return;
            }
            Registered.Add(pa);
            Suite.Log.LogInfo("[补给] 补给件实例已登记：" + pa.Id + "（" + KindOf(pa.Id) + "）");
        }

        /// <summary>初始化补给件并输出统计。</summary>
        internal static void Init()
        {
            var list = new List<string>(Ids);
            Suite.Log.LogInfo("[补给] 补给件已登记：" + Defs.Length + " 个克隆 ID（" + string.Join(",", list.ToArray())
                     + "），光环半径 " + RadiusMeters + " 米（" + RadiusEngine + " 引擎单位）");
            try
            {
                _magazineRoundsSetter = AccessTools.PropertySetter(typeof(DepthChargeLauncher), "MagazineRounds");
            }
            catch (Exception)
            {
                _magazineRoundsSetter = null;
            }
        }

        /// <summary>原版零件缓存刚建好（EnsureVanillaPartsCached 的 Postfix）：立刻补一次克隆，
        /// 免得玩家在读档前还没轮到 Tick 就把 2993~3000 判成缺零件。</summary>
        internal static void OnPartsCached()
        {
            try
            {
                var mm = Mod_Manager.instance;
                if (mm == null) return;
                _nextEnsure = -1f;
                EnsureCloned(mm);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[补给] 缓存就绪后补克隆失败（已忽略）: " + e.Message);
            }
        }

        /// <summary>每秒应用补给光环。</summary>
        internal static void Tick()
        {
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + 1f;
            try
            {
                var mm = Mod_Manager.instance;
                if (mm == null) return;
                EnsureCloned(mm);
                ApplyAuras();
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[补给] 补给件 Tick 异常（已忽略）: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // 克隆 + 注册
        // ------------------------------------------------------------------
        private static void EnsureCloned(Mod_Manager mm)
        {
            if (Time.unscaledTime < _nextEnsure) return;
            _nextEnsure = Time.unscaledTime + 5f;

            IDictionary map = AircraftCloneService.VanillaPartMap(mm);
            IList list = AircraftCloneService.VanillaPartList(mm);
            if (map == null || list == null) return;

            bool cloned = false;
            for (int i = 0; i < Defs.Length; i++)
            {
                var def = Defs[i];
                if (map.Contains(def.NewId)) continue;
                if (CloneOne(mm, map, list, def)) cloned = true;
            }

            if (cloned) AircraftCloneService.NeedInventoryRefresh = true;
        }

        private static bool CloneOne(Mod_Manager mm, IDictionary map, IList list, Def def)
        {
            var source = map[def.SourceId] as PartAttribute;
            if (source == null)
            {
                Suite.Log.LogWarning("[补给] 克隆源 " + def.SourceId + " 不存在，跳过 " + def.NewId);
                return false;
            }

            int parsed;
            if (!int.TryParse(def.NewId, out parsed))
            {
                Suite.Log.LogWarning("[补给] 克隆 ID " + def.NewId + " 不是纯数字，跳过（存档读档只支持数字 ID）");
                return false;
            }

            var clone = UnityEngine.Object.Instantiate(source.gameObject, mm.transform);
            clone.name = def.NewId;
            clone.SetActive(false);

            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null)
            {
                Suite.Log.LogWarning("[补给] 克隆 " + def.NewId + " 缺少 PartAttribute，已销毁");
                UnityEngine.Object.Destroy(clone);
                return false;
            }

            pa.isModPart = false;
            pa.InstanceId = -1;
            pa.basePartId = "";
            // 补给件是纯装饰/光环载体：统一放装饰页，并去掉会改变行为的飞机/机库组件
            pa.cubeClass = PartClass.Decoration;
            var aircraftRts = clone.GetComponent<Aircraft_Rts>();
            if (aircraftRts != null) UnityEngine.Object.DestroyImmediate(aircraftRts);
            var hangarPart = clone.GetComponent<Part_Hangar>();
            if (hangarPart != null) UnityEngine.Object.DestroyImmediate(hangarPart);

            // vanillaPartList 里同 Id 重复会让 UI_InventoryPanel 的 partInfoMap.Add 抛重复键，
            // 整个零件库初始化中断，所以先清掉同名旧项再添加。
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var old = list[i] as PartAttribute;
                if (old == null) continue;
                if (old.Id != def.NewId) continue;
                list.RemoveAt(i);
                if (!ReferenceEquals(old, pa)) UnityEngine.Object.Destroy(old.gameObject);
            }

            map[def.NewId] = pa;
            list.Add(pa);
            Suite.Log.LogInfo("[补给] 已克隆补给件 " + def.NewId + "（源 " + def.SourceId + "，效果 " + def.Kind + "）");
            return true;
        }

        // ------------------------------------------------------------------
        // 光环
        // ------------------------------------------------------------------
        private static void ApplyAuras()
        {
            var ships = AllShips();
            if (ships == null || ships.Count == 0) return;

            // 1) 找到带了补给件的船
            var ownerKinds = new Dictionary<int, HashSet<Kind>>();
            var ownerShips = new Dictionary<int, Ship_Manager>();
            for (int i = Registered.Count - 1; i >= 0; i--)
            {
                var pa = Registered[i];
                if (pa == null) { Registered.RemoveAt(i); continue; }
                if (!pa.gameObject.activeInHierarchy) continue;

                var owner = pa.GetComponentInParent<Ship_Manager>();
                if (owner == null || !owner.isAlive) continue;

                Kind kind = KindOf(pa.Id);
                int key = owner.GetInstanceID();
                HashSet<Kind> kinds;
                if (!ownerKinds.TryGetValue(key, out kinds))
                {
                    kinds = new HashSet<Kind>();
                    ownerKinds[key] = kinds;
                    ownerShips[key] = owner;
                }
                kinds.Add(kind);
            }
            if (ownerKinds.Count == 0) return;

            float now = Time.unscaledTime;
            var touchedHeal = new HashSet<int>();
            var touchedAmmo = new HashSet<int>();
            var touchedPlane = new HashSet<int>();

            foreach (var pair in ownerShips)
            {
                var owner = pair.Value;
                if (owner == null || !owner.isAlive) continue;
                var kinds = ownerKinds[pair.Key];
                Vector3 origin = owner.GetWorldCubeCenter();

                for (int i = 0; i < ships.Count; i++)
                {
                    var target = ships[i];
                    if (target == null || !target.isAlive) continue;
                    if (target.team != owner.team) continue;
                    if ((target.GetWorldCubeCenter() - origin).sqrMagnitude > RadiusEngine * RadiusEngine) continue;

                    if (kinds.Contains(Kind.Heal)) HealShip(target, now, touchedHeal);
                    if (kinds.Contains(Kind.Ammo)) RestoreAmmo(target, now, touchedAmmo);
                    if (kinds.Contains(Kind.Aircraft)) RestoreAircraft(owner, target, now, touchedPlane);
                }
            }
        }

        private static void HealShip(Ship_Manager ship, float now, HashSet<int> touched)
        {
            int key = ship.GetInstanceID();
            if (touched.Contains(key)) return;      // 同一艘船同一波只加一次（多件补给不叠加）

            float next;
            if (NextHealAt.TryGetValue(key, out next) && now < next) return;

            touched.Add(key);
            NextHealAt[key] = now + HealInterval;

            if (ship.hp < ship.maxHp)
            {
                int before = ship.hp;
                // 只写字段，不制造一次真实伤害事件（避免伤害数字/抖屏/浮力重算）
                ship.hp = Mathf.Min(ship.maxHp, ship.hp + HealPerMinute);
                Suite.Log.LogInfo("[补给] " + ship.name + " 回血 " + (ship.hp - before) + " → " + ship.hp + "/" + ship.maxHp);
            }

            HealParts(ship);
        }

        /// <summary>
        /// 修理零件：原版只有 Module.UpdateRepair 会修「Repairing」，且只回到 80%；
        /// 被 DestroyPart 打掉的炮塔/鱼雷（Destroyed）永远不会恢复。
        /// 补给光环把受损/损毁零件拉回 80% 并重新启用碰撞体与炮塔/鱼雷模型，
        /// 让它们能重新开火（对应用户要求「维修覆盖损毁的零件」）。
        /// </summary>
        private static void HealParts(Ship_Manager ship)
        {
            if (ship == null || ship.modules == null) return;

            const float target = 0.8f;
            int repaired = 0;
            int revived = 0;

            for (int i = 0; i < ship.modules.Length; i++)
            {
                var module = ship.modules[i];
                if (module == null) continue;

                var pa = module.attribute != null ? module.attribute : module.GetComponent<PartAttribute>();
                if (pa == null || pa.maxSelfToughness <= 0f) continue;

                bool wasDestroyed = module.status == Module.ModuleStatus.Destroyed;
                bool needsHp = pa.selfToughness < pa.maxSelfToughness * target;
                if (!wasDestroyed && !needsHp && module.status == Module.ModuleStatus.Normal) continue;

                module.status = Module.ModuleStatus.Normal;
                module.leftRepairTime = 0f;
                if (needsHp || wasDestroyed)
                {
                    pa.selfToughness = Mathf.Max(pa.selfToughness, pa.maxSelfToughness * target);
                }

                // DestroyPart 会关掉碰撞体与炮塔/鱼雷模型，这里恢复
                var box = pa.GetComponent<BoxCollider>();
                if (box != null) box.enabled = true;

                var turret = pa.GetComponent<Weapon_Turrent>();
                if (turret != null && turret.turret != null && !turret.turret.activeSelf)
                {
                    turret.turret.SetActive(true);
                }

                var torpedo = pa.GetComponent<Weapon_Torpedo>();
                if (torpedo != null && !torpedo.gameObject.activeSelf)
                {
                    torpedo.gameObject.SetActive(true);
                }

                repaired++;
                if (wasDestroyed) revived++;
            }

            if (repaired > 0)
            {
                Suite.Log.LogInfo("[补给] " + ship.name + " 修复零件 " + repaired + " 个（其中复活损毁 " + revived + " 个）");
            }
        }

        private static void RestoreAmmo(Ship_Manager ship, float now, HashSet<int> touched)
        {
            int key = ship.GetInstanceID();
            if (touched.Contains(key)) return;

            float next;
            if (NextAmmoAt.TryGetValue(key, out next) && now < next) return;

            touched.Add(key);
            NextAmmoAt[key] = now + AmmoInterval;

            int missileAdded = 0;
            if (ship.missileLaunchers != null)
            {
                for (int i = 0; i < ship.missileLaunchers.Length; i++)
                {
                    var launcher = ship.missileLaunchers[i];
                    if (launcher == null || launcher.tubes == null) continue;
                    for (int t = 0; t < launcher.tubes.Length; t++)
                    {
                        var tube = launcher.tubes[t];
                        if (tube == null) continue;
                        int tubeKey = launcher.GetInstanceID() * 1000 + t;
                        int cap;
                        if (!MissileCap.TryGetValue(tubeKey, out cap) || cap < tube.missileCount)
                        {
                            cap = tube.missileCount;
                            MissileCap[tubeKey] = cap;
                        }
                        if (cap <= 0) continue;
                        int add = Mathf.CeilToInt(cap * AmmoFraction);
                        if (add <= 0) add = 1;
                        if (tube.missileCount >= cap) continue;
                        tube.missileCount = Mathf.Min(cap, tube.missileCount + add);
                        missileAdded++;
                    }
                }
            }

            int dcAdded = 0;
            if (ship.depthChargeLaunchers != null && _magazineRoundsSetter != null)
            {
                for (int i = 0; i < ship.depthChargeLaunchers.Length; i++)
                {
                    var dc = ship.depthChargeLaunchers[i];
                    if (dc == null || dc.MagazineCapacity <= 0) continue;
                    object current = AccessTools.Property(typeof(DepthChargeLauncher), "MagazineRounds").GetValue(dc, null);
                    int rounds = current is int ? (int)current : 0;
                    if (rounds >= dc.MagazineCapacity) continue;
                    int add = Mathf.CeilToInt(dc.MagazineCapacity * AmmoFraction);
                    if (add <= 0) add = 1;
                    _magazineRoundsSetter.Invoke(dc, new object[] { Mathf.Min(dc.MagazineCapacity, rounds + add) });
                    dcAdded++;
                }
            }

            // 舰炮 / 防空炮 / 近防炮 / 鱼雷的弹药量（原版没有弹药字段，见 Modules\Weapons\AmmoMagazine.cs）
            int gunAdded = 0;
            try
            {
                gunAdded = NavalSuite.Modules.Weapons.AmmoMagazine.RefillShip(ship, AmmoFraction);
            }
            catch (Exception e2)
            {
                Suite.Log.LogWarning("[补给] 回补弹药量失败（已忽略）: " + e2.Message);
            }

            if (missileAdded > 0)
            {
                // 导弹按钮是发射后销毁的，光改 missileCount 图标不会长回来，玩家舰还要重建面板
                if (ship.IsPlayer)
                {
                    try
                    {
                        if (UI_MissilePanel.Instance != null) UI_MissilePanel.Instance.InitializeMissilePanel(ship);
                    }
                    catch (Exception e)
                    {
                        Suite.Log.LogWarning("[补给] 重建导弹面板失败（已忽略）: " + e.Message);
                    }
                }
            }

            if (missileAdded > 0 || dcAdded > 0 || gunAdded > 0)
            {
                Suite.Log.LogInfo("[补给] " + ship.name + " 备弹恢复：导弹管 " + missileAdded + " 个、深弹 " + dcAdded + " 个、火炮/鱼雷 " + gunAdded + " 门");
            }
        }

        private static void RestoreAircraft(Ship_Manager owner, Ship_Manager target, float now, HashSet<int> touched)
        {
            if (target.squads == null || target.aircraftTypeStorage == null) return;
            if (target.aircraftTypeStorage.Count == 0) return;

            int key = target.GetInstanceID();
            if (touched.Contains(key)) return;      // 同一艘船每分钟最多补 1 架

            float next;
            if (NextPlaneAt.TryGetValue(key, out next) && now < next) return;

            for (int i = 0; i < target.squads.Length; i++)
            {
                var squad = target.squads[i];
                if (squad == null || squad.dockSquadron == null) continue;

                int intended = squad.dockSquadron.loadAircraftIndex != null ? squad.dockSquadron.loadAircraftIndex.Length : 0;
                if (intended <= 0) continue;
                int have = squad.sparePlaneCount + squad.CountAliveAircrafts();
                if (have >= intended) continue;

                if (CloneSparePlane(target, squad.Type))
                {
                    touched.Add(key);
                    NextPlaneAt[key] = now + HealInterval;
                    try
                    {
                        target.RecalculateSquadronSparePlanes();
                        if (squad.resupplyTime > 0f) squad.resupplyTime = 0f;
                    }
                    catch (Exception)
                    {
                    }
                    Suite.Log.LogInfo("[补给] " + target.name + " 补充 1 架 " + squad.Type + "（编制 " + intended
                             + "，现有 " + have + "）");
                    return;
                }
            }
        }

        private static bool CloneSparePlane(Ship_Manager ship, Aircraft_Rts.AircraftType type)
        {
            foreach (var pair in ship.aircraftTypeStorage)
            {
                Aircraft_Rts template = null;
                foreach (var a in pair.Value)
                {
                    if (a != null) { template = a; break; }
                }
                if (template == null) continue;
                if (template.aircraftType != type) continue;

                var go = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                go.name = template.name;
                var ac = go.GetComponent<Aircraft_Rts>();
                if (ac == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return false;
                }

                ac.isAlive = true;
                ac.isRecycled = false;
                ac.inHangar = false;
                ac.inSquadron = false;
                // 备用机只认 transform.position.y > 0，所以放在模板上方一点
                go.transform.position = template.transform.position + Vector3.up * 6f;
                go.SetActive(true);

                pair.Value.Add(ac);
                return true;
            }
            return false;
        }

        private static List<Ship_Manager> AllShips()
        {
            var rt = RunTime_Manager.instance;
            if (rt != null && rt.ships != null && rt.ships.Count > 0) return new List<Ship_Manager>(rt.ships);

            var bm = Battle_Manager.Instance;
            if (bm == null) return null;
            var list = new List<Ship_Manager>();
            if (bm.Allies != null) list.AddRange(bm.Allies);
            if (bm.Enemies != null) list.AddRange(bm.Enemies);
            return list;
        }

        private static Kind KindOf(string id)
        {
            for (int i = 0; i < Defs.Length; i++)
            {
                if (Defs[i].NewId == id) return Defs[i].Kind;
            }
            return Kind.Heal;
        }
    }

    /// <summary>
    /// 补给件实例化后要点亮（克隆模板是关着的，原版 CustomInstantiate 非 mod 分支不会 SetActive(true)），
    /// 同时登记到光环列表里。
    /// </summary>
    [HarmonyPatch(typeof(Mod_Manager), "CustomInstantiate")]
    internal static class SupplyAuraInstantiatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameObject __result)
        {
            try
            {
                if (__result == null) return;
                var pa = __result.GetComponent<PartAttribute>();
                if (pa == null) return;
                if (!SupplyAura.IsSupplyId(pa.Id)) return;
                if (!__result.activeSelf) __result.SetActive(true);
                SupplyAura.Register(pa);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[补给] 登记补给件失败（已忽略）: " + e.Message);
            }
        }
    }
}