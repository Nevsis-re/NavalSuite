using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 克隆机型 / 远程轰炸机 / 隐藏零件 / 库存重分类。
    /// 全部工作在 Mod_Manager 的原版零件缓存上（vanillaPartMap / vanillaPartList），
    /// 这两个字段是私有的，统一走 FieldRef。
    /// </summary>
    internal static class AircraftCloneService
    {
        // 反射拿到的私有容器（实现已下沉到 Core\VanillaPartCache，船坞模块也要用）
        /// <summary>反射取原版零件映射。</summary>
        internal static IDictionary VanillaPartMap(Mod_Manager mm)
        {
            return NavalSuite.VanillaPartCache.Map(mm);
        }

        /// <summary>反射取原版零件列表。</summary>
        internal static IList VanillaPartList(Mod_Manager mm)
        {
            return NavalSuite.VanillaPartCache.List(mm);
        }

        /// <summary>应用全部克隆机与零件修正。</summary>
        internal static void ApplyAll(Mod_Manager mm)
        {
            if (mm == null) return;
            var map = VanillaPartMap(mm);
            var list = VanillaPartList(mm);
            if (map == null || list == null)
            {
                Suite.Log.LogWarning("[AirPlus] 取不到 Mod_Manager.vanillaPartMap/vanillaPartList，跳过克隆");
                return;
            }

            // 配置表克隆机总开关（aircraft.txt → global.enableClonedAircraft，默认 0）：
            // 关闭时完全不生成 3001-3004 这类克隆机 —— 它们的武器数值已经迁到 ammo.txt，
            // 作为独立弹药类型交给 ACS 原生弹药系统；这里仍然保留零件库/隐藏/装甲等修正。
            var clonesEnabled = AirPlusSettings.EnableClonedAircraft;
            if (clonesEnabled)
            {
                ApplyClones(mm, map, list);
            }
            else if (AirPlusSettings.CloneIds.Count > 0)
            {
                Suite.Log.LogInfo("[AirPlus] global.enableClonedAircraft=0，跳过生成 " +
                                  AirPlusSettings.CloneIds.Count + " 架配置表克隆机（武器数值见 ammo.txt）");
            }

            ApplyBasePartIdFixes(map);
            ApplyRemoteBombers(map);

            // 克隆件已经存在时，每轮都按表刷新数值 → F5 热重载后改表能直接生效。
            if (clonesEnabled) RefreshClones(map);

            ApplyHiddenParts(map);
            ApplyPartOverrides(map);
            ReclassifyHiddenParts(map);
        }

        private static void RefreshClones(IDictionary map)
        {
            foreach (var newId in AirPlusSettings.CloneIds)
            {
                // 用 Contains 而不是直接索引：克隆万一没注册成功（源件缺失等），
                // 直接索引会抛 KeyNotFoundException，把整轮 ApplyAll 后半段全打断。
                if (newId == null || !map.Contains(newId)) continue;
                var pa = map[newId] as PartAttribute;
                if (pa == null || pa.gameObject == null) continue;
                var ac = pa.GetComponent<Aircraft_Rts>();
                if (ac == null) continue;
                ApplyBombOverride(ac, newId);
                ApplyTorpedoOverride(ac, newId);
                ApplyAircraftStats(ac, newId);
            }
        }

        // ------------------------------------------------------------------
        // 克隆机型
        // ------------------------------------------------------------------
        private static void ApplyClones(Mod_Manager mm, IDictionary map, IList list)
        {
            foreach (var newId in AirPlusSettings.CloneIds)
            {
                try
                {
                    CloneOne(mm, map, list, newId);
                }
                catch (Exception e)
                {
                    Suite.Log.LogError("[AirPlus] 克隆机型 " + newId + " 失败: " + e);
                }
            }
        }

        /// <summary>克隆过的零件 ID（本轮新增的），用于稍后刷新码头零件库列表。</summary>
        internal static bool NeedInventoryRefresh;

        private static float _nextSelfHealAt;

        /// <summary>
        /// 自愈：克隆件必须一直待在 vanillaPartMap 里，否则战斗读档时
        /// RunTime_Manager.LoadPart 会返回 null 并直接 continue —— 飞机整架从船上消失，
        /// 玩家观感就是「克隆飞机回机库了 / 出击没反应」。每 5 秒检查一次，丢了就重新注册。
        /// </summary>
        private static void SelfHealRegistration()
        {
            // 开关关闭时根本不生成克隆件，自然不需要自愈；否则每 5 秒会反复 ApplyAll。
            if (!AirPlusSettings.EnableClonedAircraft) return;
            if (AirPlusSettings.CloneIds == null || AirPlusSettings.CloneIds.Count == 0) return;
            if (Time.unscaledTime < _nextSelfHealAt) return;
            _nextSelfHealAt = Time.unscaledTime + 5f;

            var mm = Mod_Manager.instance;
            if (mm == null) return;
            var map = VanillaPartMap(mm);
            if (map == null) return;

            for (var i = 0; i < AirPlusSettings.CloneIds.Count; i++)
            {
                var id = AirPlusSettings.CloneIds[i];
                if (id != null && !map.Contains(id))
                {
                    Suite.Log.LogWarning("[AirPlus] 克隆件 " + id + " 从 vanillaPartMap 里丢了（重进战斗/重载场景？），重新注册一次");
                    ApplyAll(mm);
                    return;
                }
            }
        }

        /// <summary>码头零件库列表只在 Start() 里建一次，新克隆的零件要显式重建一次列表才会出现。</summary>
        internal static void TickRefresh()
        {
            try
            {
                SelfHealRegistration();
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 克隆件注册自检失败（已忽略）: " + e.Message);
            }

            bool requested = NeedInventoryRefresh;
            NeedInventoryRefresh = false;
            // 船坞模块（倒角模具等）也会往零件缓存里加零件，统一走 Core 的刷新请求
            try { requested |= NavalSuite.VanillaPartCache.TakeRefreshRequest(); } catch (Exception) { }
            if (!requested) return;
            try
            {
                if (UI_InventoryPanel.Instance == null) return;
                UI_InventoryPanel.Instance.InitializeInventory();
                UI_InventoryPanel.Instance.RefreshInventory();
                Suite.Log.LogInfo("[AirPlus] 已刷新码头零件库（让新克隆的飞机出现在列表里）");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 刷新零件库失败: " + e.Message);
            }
        }

        private static void CloneOne(Mod_Manager mm, IDictionary map, IList list, string newId)
        {
            if (map.Contains(newId)) return;                        // 已经存在（重复调用）
            var cfg = AirPlusModule.Aircraft;
            // 表头里玩家看到的是 cloneFrom，老的表可能是 cloneOf —— 两种都认
            var sourceId = cfg.GetString(newId, "cloneOf", "");
            if (string.IsNullOrEmpty(sourceId)) sourceId = cfg.GetString(newId, "cloneFrom", "");
            if (string.IsNullOrEmpty(sourceId)) return;
            var source = map[sourceId] as PartAttribute;
            if (source == null)
            {
                Suite.Log.LogWarning("[AirPlus] 克隆源 " + sourceId + " 不存在，跳过 " + newId);
                return;
            }

            // 新零件 ID 必须是纯数字：存档里是 int.Parse(id)，非数字会在读档时炸。
            int parsed;
            if (!int.TryParse(newId, out parsed))
            {
                Suite.Log.LogWarning("[AirPlus] 克隆 ID " + newId + " 不是纯数字，跳过（存档读档只支持数字 ID）");
                return;
            }

            var clone = UnityEngine.Object.Instantiate(source.gameObject, mm.transform);
            clone.name = newId;
            clone.SetActive(false);

            var pa = clone.GetComponent<PartAttribute>();
            if (pa == null)
            {
                Suite.Log.LogWarning("[AirPlus] 克隆 " + newId + " 缺少 PartAttribute，已销毁");
                UnityEngine.Object.Destroy(clone);
                return;
            }

            // 默认不继承源件的 basePartId：非空会被零件库当成"变体"藏到基件下面（看不出来新飞机）
            pa.basePartId = cfg.GetString(newId, "basePartId", "");
            pa.isModPart = false;
            pa.InstanceId = -1;

            var ac = clone.GetComponent<Aircraft_Rts>();
            if (ac != null)
            {
                ac.inHangar = false;
                ac.parked = true;
                ac.isHided = false;
            }

            ApplyBombOverride(ac, newId);
            ApplyTorpedoOverride(ac, newId);

            // 视觉零件（3003 = 762 机体 + 693 外观）；visualOf / visualId 都认
            var visualOf = cfg.GetString(newId, "visualOf", "");
            if (string.IsNullOrEmpty(visualOf)) visualOf = cfg.GetString(newId, "visualId", "");
            if (!string.IsNullOrEmpty(visualOf))
            {
                // 顺序很重要：先把外观挂上，确认挂成功了才销毁源模型的渲染器。
                // 反过来做的话，一旦 Resources.Load 失败整架飞机就变透明。
                bool attached = AttachVisual(clone, visualOf);
                if (attached && cfg.GetBool(newId, "hideCloneRenderers", true))
                {
                    HideRenderers(clone);
                }
            }

            ApplyAircraftStats(ac, newId);

            map[newId] = pa;
            list.Add(pa);
            NeedInventoryRefresh = true;
            Suite.Log.LogInfo("[AirPlus] 已克隆机型 " + newId + "（源 " + sourceId + "）");
        }

        private static void ApplyBombOverride(Aircraft_Rts ac, string id)
        {
            if (ac == null) return;
            var cfg = AirPlusModule.Aircraft;
            if (!cfg.Has(id, "bombName")) return;

            var name = cfg.GetString(id, "bombName", "");
            var type = AirPlusSettings.ParseBulletType(cfg.GetString(id, "bombType", "HE"), Weapon_Bullet.BulletType.HE);
            var damage = cfg.GetFloat(id, "bombDamage", 0f);
            var penetration = cfg.GetFloat(id, "bombPenetration", 0f);
            var count = cfg.GetInt(id, "bombCount", 1);

            foreach (var weapon in ac.airWeapons ?? new AirWeapon[0])
            {
                var bomb = weapon == null ? null : weapon.GetComponent<AirWeapon_Bomb>();
                if (bomb == null) continue;
                bomb.bombName = name;
                bomb.bulletType = type;
                bomb.damage = damage;
                bomb.penetration = penetration;
                bomb.count = count;
            }
        }

        /// <summary>
        /// 鱼雷机：改写机上挂的航空鱼雷（AirWeapon_Torpedo）参数。
        /// 表里写任意一个 torpedo* 键就会触发。
        /// </summary>
        private static void ApplyTorpedoOverride(Aircraft_Rts ac, string id)
        {
            if (ac == null) return;
            var cfg = AirPlusModule.Aircraft;
            if (!cfg.Has(id, "torpedoName") && !cfg.Has(id, "torpedoSpeed") && !cfg.Has(id, "torpedoCaliber")
                && !cfg.Has(id, "torpedoRange") && !cfg.Has(id, "torpedoHeight") && !cfg.Has(id, "torpedoDamage"))
                return;

            foreach (var weapon in ac.airWeapons ?? new AirWeapon[0])
            {
                var torp = weapon == null ? null : weapon.GetComponent<AirWeapon_Torpedo>();
                if (torp == null) continue;
                var name = cfg.GetString(id, "torpedoName", "");
                if (!string.IsNullOrEmpty(name)) torp.torpedoName = name;
                torp.speed = cfg.GetFloat(id, "torpedoSpeed", torp.speed);
                torp.caliber = cfg.GetFloat(id, "torpedoCaliber", torp.caliber);
                torp.range = cfg.GetFloat(id, "torpedoRange", torp.range);
                torp.height = cfg.GetFloat(id, "torpedoHeight", torp.height);
                torp.damage = cfg.GetFloat(id, "torpedoDamage", torp.damage);
                Suite.Log.LogInfo("[AirPlus] 鱼雷机 " + id + " 鱼雷已改写：" + torp.torpedoName
                    + " 伤 " + torp.damage + " 程 " + torp.range + " 速 " + torp.speed);
            }
        }

        /// <summary>
        /// 克隆体的机种与参数。真正的字段清单在 AircraftTypeConfig 里（按机种 f/b/tb/db/r 一套 + 零件 ID 覆盖），
        /// 这里只是提前套一遍，让克隆出来就能用；正常运行时的注入由 InitializeAircraft 的补丁负责。
        /// </summary>
        private static void ApplyAircraftStats(Aircraft_Rts ac, string id)
        {
            if (ac == null) return;
            AircraftTypeConfig.ApplyTypeBeforeInit(ac);
            AircraftTypeConfig.ApplyStats(ac);
        }

        /// <summary>
        /// 隐藏源模型：直接销毁渲染器组件，而不是 renderer.enabled = false。
        ///
        /// 原因：NavalArt 里 Renderer.enabled 被三套可见性系统整体接管，会在出击瞬间被
        /// 无条件刷回 true —— Aircraft_Rts.SetVisibleByPlayer（Aircraft_Rts.cs:854，缓存了
        /// includeInactive 的 renderers，见 :263）、ShipAdvancedLOD（:211）、
        /// Physics_Manager（:273）。组件被销毁后它们的 enabled = true 就没东西可点了。
        ///
        /// 必须用 DestroyImmediate：Destroy 延迟到帧末，同帧内已经 Instantiate 出来的拷贝
        /// 还会带着这些渲染器（表现为"隐藏了但出击时又冒出来"）。
        /// </summary>
        private static void HideRenderers(GameObject go)
        {
            // 只销毁克隆体「自带」的模型，不碰 AttachVisual 挂上来的 <外观ID>_Visual 子物体。
            // 之前一律按 GetComponentsInChildren 销毁，把刚贴上去的外观也一起灭了：
            // 结果克隆机在船坞里完全看不见、体型也没有 MeshRenderer，
            // 一存档 Builder_Camera.SaveSinglePart 取 material.color 就空引用，整艘船存不下来。
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                if (IsInsideVisual(renderer.transform, go.transform)) continue;
                UnityEngine.Object.DestroyImmediate(renderer);
            }
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter == null) continue;
                if (IsInsideVisual(filter.transform, go.transform)) continue;
                UnityEngine.Object.DestroyImmediate(filter);
            }
        }

        /// <summary>这个节点是不是挂在 &lt;外观ID&gt;_Visual 下面（外观是 AttachVisual 贴上去的，必须留着）。</summary>
        private static bool IsInsideVisual(Transform node, Transform root)
        {
            for (Transform t = node; t != null && t != root; t = t.parent)
            {
                if (t.name.EndsWith("_Visual", System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>把另一个零件模型挂到克隆体下面，并去掉它的碰撞/逻辑组件，只留外观。</summary>
        private static bool AttachVisual(GameObject clone, string visualId)
        {
            var asset = Resources.Load<GameObject>("Parts/" + visualId);
            if (asset == null)
            {
                Suite.Log.LogWarning("[AirPlus] Resources.Load(\"Parts/" + visualId + "\") 失败，跳过外观叠加");
                return false;
            }

            var visual = UnityEngine.Object.Instantiate(asset, clone.transform);
            visual.name = visualId + "_Visual";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;

            // 对齐：原版零件的模型锚点通常不在包围盒中心，直接叠在原点会看出偏移
            // （表现就是「壳子略微错位」）。用两者 BoxCollider 的中心差补偿。
            AlignVisualToClone(clone, visual);

            StripLogicComponents(visual);

            foreach (var renderer in visual.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer != null) renderer.enabled = true;
            }
            return true;
        }

        /// <summary>
        /// 把外观模型对齐到克隆件的包围盒中心。
        /// 只补偿位移，不改旋转/缩放：不同机体的模型朝向是一致的，偏移来自锚点差异。
        /// </summary>
        private static void AlignVisualToClone(GameObject clone, GameObject visual)
        {
            BoxCollider cloneBox = clone.GetComponent<BoxCollider>();
            if (cloneBox == null) return;

            Vector3 visualCenter;
            BoxCollider visualBox = visual.GetComponent<BoxCollider>();
            if (visualBox != null)
            {
                visualCenter = visualBox.center;
            }
            else
            {
                Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0) return;
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
                visualCenter = clone.transform.InverseTransformPoint(bounds.center);
            }

            Vector3 delta = cloneBox.center - visualCenter;
            if (delta.sqrMagnitude < 0.000001f) return;
            visual.transform.localPosition = delta;
            Suite.Log.LogInfo("[AirPlus] 外观对齐：克隆件包围盒中心 " + cloneBox.center.ToString("F2")
                     + " ，外观模型中心 " + visualCenter.ToString("F2") + " ，位移 " + delta.ToString("F2"));
        }
        /// <summary>清掉叠加模型上的碰撞与飞机逻辑，避免它变成第二架可交互飞机。</summary>
        private static void StripLogicComponents(GameObject go)
        {
            foreach (var collider in go.GetComponentsInChildren<Collider>(true))
            {
                if (collider != null) UnityEngine.Object.DestroyImmediate(collider);
            }
            foreach (var component in go.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                var typeName = component.GetType().Name;
                if (typeName == "PartAttribute" || typeName == "Aircraft_Rts" || typeName == "Boid_Entity")
                {
                    UnityEngine.Object.DestroyImmediate(component);
                }
            }
        }

        // ------------------------------------------------------------------
        // basePartId 修正（869/870 → 871）
        // ------------------------------------------------------------------
        private static void ApplyBasePartIdFixes(IDictionary map)
        {
            foreach (var id in AllAircraftRowIds())
            {
                if (!AirPlusModule.Aircraft.Has(id, "basePartId")) continue;
                if (AirPlusModule.Aircraft.Has(id, "cloneOf")) continue;   // 克隆行由 CloneOne 处理
                var pa = map[id] as PartAttribute;
                if (pa == null) continue;
                pa.basePartId = AirPlusModule.Aircraft.GetString(id, "basePartId", pa.basePartId);
            }
        }

        // ------------------------------------------------------------------
        // 远程轰炸机（693 / 1477）
        // ------------------------------------------------------------------
        private static void ApplyRemoteBombers(IDictionary map)
        {
            foreach (var id in AirPlusSettings.RemoteBomberIds)
            {
                var pa = map[id] as PartAttribute;
                if (pa == null)
                {
                    Suite.Log.LogWarning("[AirPlus] 远程轰炸机 " + id + " 不存在，跳过");
                    continue;
                }

                var ac = pa.GetComponent<Aircraft_Rts>();
                if (ac == null) continue;

                // 这里本来就是引擎单位，不要再除 2；只做一次钳制（0 或离谱值会让整队无法攻击）
                ac.attackRadius = Mathf.Clamp(AirPlusSettings.RemoteAttackRadius, 25f, 12000f);

                foreach (var weapon in ac.airWeapons ?? new AirWeapon[0])
                {
                    var bomb = weapon == null ? null : weapon.GetComponent<AirWeapon_Bomb>();
                    if (bomb == null) continue;
                    bomb.bombName = AirPlusSettings.RemoteBombName;
                    bomb.bulletType = AirPlusSettings.RemoteBombType;
                    bomb.damage = AirPlusSettings.RemoteBombDamage;
                    bomb.penetration = AirPlusSettings.RemoteBombPenetration;
                    bomb.count = AirPlusSettings.RemoteBombCount;
                }
            }
        }

        // ------------------------------------------------------------------
        // 隐藏零件
        // ------------------------------------------------------------------
        private static void ApplyHiddenParts(IDictionary map)
        {
            foreach (var id in AirPlusSettings.HiddenIds)
            {
                var pa = map[id] as PartAttribute;
                if (pa == null) continue;
                pa.cubeClass = PartClass.Hide;
            }
        }

        /// <summary>
        /// 旧插件行为：原版里所有 PartClass.Hide 的零件重新归类成可见零件，
        /// 否则玩家根本看不到它们。hidden 表里点名要隐藏的零件保持 Hide。
        /// </summary>
        private static void ReclassifyHiddenParts(IDictionary map)
        {
            foreach (DictionaryEntry entry in map)
            {
                var pa = entry.Value as PartAttribute;
                if (pa == null || pa.cubeClass != PartClass.Hide) continue;

                var id = pa.Id;
                if (AirPlusSettings.ApplyHiddenList && AirPlusSettings.HiddenIds.Contains(id)) continue;

                pa.cubeClass = InferVisibleClass(pa);
            }
        }

        private static PartClass InferVisibleClass(PartAttribute pa)
        {
            if (pa.GetComponent<Weapon_Turrent>() != null) return PartClass.Weapon;
            if (pa.GetComponent<Weapon_Torpedo>() != null) return PartClass.Weapon;
            if (pa.GetComponent<Weapon_AntiAirGun>() != null) return PartClass.Weapon;
            if (pa.GetComponent("Weapon_ASMLauncher") != null) return PartClass.Weapon;
            if (pa.GetComponent<Aircraft_Rts>() != null) return PartClass.Aircraft;
            if (pa.GetComponent<Part_Engine>() != null) return PartClass.Engine;
            if (pa.GetComponent<Module>() != null) return PartClass.Module;
            return PartClass.Decoration;
        }

        // ------------------------------------------------------------------
        // parts 表：零件数值覆盖
        // ------------------------------------------------------------------
        private static void ApplyPartOverrides(IDictionary map)
        {
            var cfg = AirPlusModule.Parts;
            foreach (DictionaryEntry entry in map)
            {
                var pa = entry.Value as PartAttribute;
                if (pa == null) continue;
                var id = pa.Id;
                if (cfg.Has(id, "armor")) pa.armor = cfg.GetInt(id, "armor", pa.armor);
                if (cfg.Has(id, "inventoryVersion")) pa.inventoryVersion = cfg.GetInt(id, "inventoryVersion", pa.inventoryVersion);
            }
        }

        // ------------------------------------------------------------------
        private static IEnumerable<string> AllAircraftRowIds()
        {
            var ids = new HashSet<string>();
            foreach (var entry in AirPlusModule.Aircraft.Entries) ids.Add(entry.Id);
            return ids;
        }
    }

    /// <summary>
    /// 在原版零件缓存建好之后做一次加工（克隆、改数值、重分类）。
    /// 只挂这一个入口，避免 patch 多个 UI 方法导致顺序不确定。
    /// </summary>
    [HarmonyPatch(typeof(Mod_Manager), "EnsureVanillaPartsCached")]
    internal static class ModManagerEnsureCachedPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Mod_Manager __instance)
        {
            try
            {
                AircraftCloneService.ApplyAll(__instance);
            }
            catch (Exception e)
            {
                Suite.Log.LogError("[AirPlus] EnsureVanillaPartsCached 后处理异常: " + e);
            }
        }
    }
}
