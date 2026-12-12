using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 五类机种的公共参数（f/b/tb/db/r）。
    ///
    /// 配置表里的优先级（后者覆盖前者）：
    ///   原版默认值
    ///     ↓
    ///   type.&lt;f|b|tb|db|r&gt;.&lt;字段&gt;     —— 按机种统一套一遍
    ///     ↓
    ///   &lt;零件 ID&gt;.&lt;字段&gt;             —— 单个零件再单独覆盖
    ///
    /// 机种本身也能改：写 &lt;零件 ID&gt;.aircraftType = f|b|tb|db|r（或 Fighter/Bomber/…）。
    /// 改机种发生在 Aircraft_Rts.InitializeAircraft 之前（Prefix），
    /// 因为原版在这个方法里会根据机种决定要不要装机枪粒子；改晚了会漏、改错了会崩。
    /// </summary>
    internal static class AircraftTypeConfig
    {
        // ---------------- 机种键 ----------------

        /// <summary>机种 → 配置键里的短名（Fighter=f、Bomber=b、TorpedoBomber=tb、DiveBomber=db、Reconnaissance=r）。</summary>
        internal static string KeyOf(Aircraft_Rts.AircraftType type)
        {
            switch (type)
            {
                case Aircraft_Rts.AircraftType.Fighter: return "f";
                case Aircraft_Rts.AircraftType.Bomber: return "b";
                case Aircraft_Rts.AircraftType.TorpedoBomber: return "tb";
                case Aircraft_Rts.AircraftType.DiveBomber: return "db";
                case Aircraft_Rts.AircraftType.Reconnaissance: return "r";
                default: return "";
            }
        }

        /// <summary>把配置表里写的机种文本解析成枚举。认短名、英文全名和中文名。</summary>
        internal static bool TryParse(string text, out Aircraft_Rts.AircraftType type)
        {
            type = Aircraft_Rts.AircraftType.Fighter;
            if (string.IsNullOrEmpty(text)) return false;

            string s = text.Trim().ToLowerInvariant();
            switch (s)
            {
                case "f":
                case "fighter":
                case "战斗机":
                    type = Aircraft_Rts.AircraftType.Fighter;
                    return true;
                case "b":
                case "bomber":
                case "轰炸机":
                    type = Aircraft_Rts.AircraftType.Bomber;
                    return true;
                case "tb":
                case "torpedobomber":
                case "torpedo":
                case "鱼雷机":
                    type = Aircraft_Rts.AircraftType.TorpedoBomber;
                    return true;
                case "db":
                case "divebomber":
                case "dive":
                case "俯冲轰炸机":
                    type = Aircraft_Rts.AircraftType.DiveBomber;
                    return true;
                case "r":
                case "recon":
                case "reconnaissance":
                case "侦察机":
                    type = Aircraft_Rts.AircraftType.Reconnaissance;
                    return true;
                case "demo":
                case "airdemonstration":
                case "表演机":
                    type = Aircraft_Rts.AircraftType.AirDemonstration;
                    return true;
            }

            try
            {
                type = (Aircraft_Rts.AircraftType)Enum.Parse(typeof(Aircraft_Rts.AircraftType), text.Trim(), true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>机种的中文名，只用于日志。</summary>
        internal static string LabelOf(Aircraft_Rts.AircraftType type)
        {
            switch (type)
            {
                case Aircraft_Rts.AircraftType.Fighter: return "战斗机";
                case Aircraft_Rts.AircraftType.Bomber: return "轰炸机";
                case Aircraft_Rts.AircraftType.TorpedoBomber: return "鱼雷机";
                case Aircraft_Rts.AircraftType.DiveBomber: return "俯冲轰炸机";
                case Aircraft_Rts.AircraftType.Reconnaissance: return "侦察机";
                default: return "表演机";
            }
        }

        // ---------------- 取 ID ----------------

        /// <summary>取飞机的零件 ID。</summary>
        internal static string IdOf(Aircraft_Rts ac)
        {
            if (ac == null) return null;
            PartAttribute pa = PartIndex.PartOf(ac.gameObject);
            string id = pa != null ? PartIndex.IdStr(pa) : null;
            if (string.IsNullOrEmpty(id))
            {
                CfgTable cfg = AirPlusModule.Aircraft;
                if (cfg != null) id = cfg.ResolveId(ac.gameObject.name);
            }
            return string.IsNullOrEmpty(id) ? null : id;
        }

        /// <summary>
        /// 这架飞机是否归本插件管：原版零件 0..1578、插件生成 2992..3000，或 aircraft.txt 里有它的键。
        /// 第三方插件（如航空工坊的 NavalArtCustomAircraft，id 900001 之类）一律返回 false，
        /// 这样 type.* 公共数值不会去覆盖别人 aircraft.json 里的性能。
        /// </summary>
        internal static bool IsManaged(Aircraft_Rts ac)
        {
            if (ac == null) return false;
            string id = IdOf(ac);
            if (string.IsNullOrEmpty(id)) return false;

            int num;
            if (int.TryParse(id, out num))
            {
                if (num >= 0 && num <= 1578) return true;
                if (num >= 2992 && num <= 3000) return true;
            }

            CfgTable cfg = AirPlusModule.Aircraft;
            return cfg != null && cfg.ResolveId(id) != null;
        }

        // ---------------- 机种前置（Prefix） ----------------

        /// <summary>
        /// 在 InitializeAircraft 之前改机种。
        /// 想改成 Fighter 时必须确认机上是机枪：原版这段代码会把 airWeapons 硬转成
        /// AirWeapon_MachineGun，转不了就是 InvalidCastException，飞机就地报废。
        /// </summary>
        internal static void ApplyTypeBeforeInit(Aircraft_Rts ac)
        {
            if (ac == null) return;
            CfgTable cfg = AirPlusModule.Aircraft;
            if (cfg == null) return;

            // 本舰这架飞机在挂载编辑器里改过机种（或战斗读档从原生存档恢复）→ 以它为准，
            // 不再被 aircraft.txt 的全局 aircraftType 覆盖（m15817）。
            if (!string.IsNullOrEmpty(ExtraSave.TypeOf(ac))) return;

            string id = IdOf(ac);
            if (id == null) return;

            string text = cfg.GetString(id, "aircraftType", "");
            if (string.IsNullOrEmpty(text)) return;

            Aircraft_Rts.AircraftType want;
            if (!TryParse(text, out want)) return;
            if (want == ac.aircraftType) return;

            if (want == Aircraft_Rts.AircraftType.Fighter && !HasMachineGun(ac))
            {
                Suite.Log.LogWarning("[AirPlus] 零件 " + id + " 想改成战斗机，但机上没有机枪，跳过（否则原版硬转会崩）");
                return;
            }

            Aircraft_Rts.AircraftType old = ac.aircraftType;
            ac.aircraftType = want;
            Suite.Log.LogInfo("[AirPlus] 零件 " + id + " 机种：" + LabelOf(old) + " → " + LabelOf(want));

            // 起降方式不动：克隆件应当沿用克隆源（舰载机就是弹射/水上起飞）。
            // 以前这里会在用户没写 takeOffWay/landingWay 时强制改成 Runway，
            // 结果舰载机克隆件被要求「跑道起飞」，航母上 RequestProperRunway 返回 null，
            // SquadSortie() 静默 return false —— 玩家的观感就是「飞机弹回机库、起飞不了」。
            // 要改起降方式请在表里显式写 takeOffWay / landingWay（ApplyScope 会处理）。
        }

        private static bool HasMachineGun(Aircraft_Rts ac)
        {
            if (ac.airWeapons == null) return false;
            for (int i = 0; i < ac.airWeapons.Length; i++)
            {
                if (ac.airWeapons[i] is AirWeapon_MachineGun) return true;
            }
            return false;
        }

        // ---------------- 数值注入（Postfix） ----------------

        /// <summary>按机种与零件 ID 注入飞机数值。</summary>
        internal static void ApplyStats(Aircraft_Rts ac)
        {
            if (ac == null) return;
            CfgTable cfg = AirPlusModule.Aircraft;
            if (cfg == null) return;

            string id = IdOf(ac);

            // 1) 先按机种套一遍公共参数（只对归本插件管的飞机，避免覆盖第三方插件的机型数值）
            string key = KeyOf(ac.aircraftType);
            if (key.Length > 0 && IsManaged(ac)) ApplyScope(cfg, "type." + key, ac);

            // 2) 再用这个零件自己的键覆盖
            if (!string.IsNullOrEmpty(id)) ApplyScope(cfg, id, ac);
        }

        private static void ApplyScope(CfgTable cfg, string scope, Aircraft_Rts ac)
        {
            if (cfg == null || string.IsNullOrEmpty(scope)) return;

            ac.maxSpeed = cfg.GetFloat(scope, "maxSpeed", ac.maxSpeed);
            ac.maxHp = cfg.GetFloat(scope, "maxHp", ac.maxHp);
            ac.climbRate = cfg.GetFloat(scope, "climbRate", ac.climbRate);
            ac.takeoffRun = cfg.GetFloat(scope, "takeoffRun", ac.takeoffRun);
            ac.capacity = cfg.GetFloat(scope, "capacity", ac.capacity);
            // attackRadius 是「最小接战距离」（目标进到这个距离以内原版就拒绝攻击、并提示 Minimum Range），
            // 不是射程；而且它是引擎单位（1 单位 = 2 米）。配置表里写的单位是米，所以必须换回引擎单位，
            // 否则 3003.attackRadius = 6000 会变成 12 km：目标全被 Minimum Range 拒掉，瞄准圈/箭头也被藏起来。
            if (cfg.Has(scope, "attackRadius"))
            {
                float attackMeters = cfg.GetFloat(scope, "attackRadius", 0f);
                if (attackMeters > 0f)
                {
                    ac.attackRadius = attackMeters / Mathf.Max(0.0001f, Game.DISTANCE_RATIO);
                }
            }
            ac.firepower = cfg.GetFloat(scope, "firepower", ac.firepower);
            ac.maneuverability = cfg.GetFloat(scope, "maneuverability", ac.maneuverability);
            ac.airCombatAmmo = cfg.GetInt(scope, "airCombatAmmo", ac.airCombatAmmo);

            ac.strafeWidth = cfg.GetFloat(scope, "strafeWidth", ac.strafeWidth);
            ac.strafeRange = cfg.GetFloat(scope, "strafeRange", ac.strafeRange);
            ac.strafeDeployDistance = cfg.GetFloat(scope, "strafeDeployDistance", ac.strafeDeployDistance);

            ac.torDeployDistance = cfg.GetFloat(scope, "torDeployDistance", ac.torDeployDistance);
            ac.torpedoDivision = cfg.GetFloat(scope, "torpedoDivision", ac.torpedoDivision);

            float errX = cfg.GetFloat(scope, "bombingErrorX", ac.bombingError.x);
            float errY = cfg.GetFloat(scope, "bombingErrorY", ac.bombingError.y);
            ac.bombingError = new Vector2(errX, errY);

            ac.normalPitch = cfg.GetFloat(scope, "normalPitch", ac.normalPitch);
            if (cfg.Has(scope, "foldable")) ac.Foldable = cfg.GetBool(scope, "foldable", ac.Foldable);

            ApplyModeRef(cfg, scope, "takeOffWay", ref ac.takeOffWay);
            ApplyModeRef(cfg, scope, "landingWay", ref ac.landingWay);

            // ac.maxHp 改了以后，运行时血量上限也要跟着走，否则血条和伤害判定还是旧值
            if (ac.maxHp < 1f) ac.maxHp = 1f;
            Aircraft_Rts.RuntimeData rd = ac.runtimeData;
            rd.MaxHp = ac.maxHp;
            rd.MaxSpeed = ac.maxSpeed;
            rd.Firepower = ac.firepower;
            rd.Maneuverability = ac.maneuverability;
            if (rd.Hp > rd.MaxHp) rd.Hp = rd.MaxHp;
            ac.runtimeData = rd;

            ClampAttackRadius(ac);
        }

        private static readonly HashSet<string> RadiusClamped = new HashSet<string>();

        /// <summary>
        /// attackRadius 是「最小接战距离」（引擎单位，1 单位 = 2 米）：目标落进这个半径以内，
        /// 原版 StartAutoAttack 直接提示 Minimum Range 拒绝攻击，瞄准阶段的 attackShape/arrow 也会隐藏。
        /// 这里做一次钳制：下限避免被压成 0（整队不能攻击），
        /// 战斗机再按扫射几何封顶 —— 扫射终点 = strafeRange - (AttackRadius - strafeDeployDistance) - strafeRange/3，
        /// 半径超过 strafeDeployDistance + 2/3*strafeRange 时终点会落到目标前面，等于扫不到人。
        /// </summary>
        private static void ClampAttackRadius(Aircraft_Rts ac)
        {
            if (ac == null) return;
            float min = 25f;                                       // 50 m
            float max = 12000f;                                    // 24 km
            if (ac.aircraftType == Aircraft_Rts.AircraftType.Fighter)
            {
                float strafeMax = ac.strafeDeployDistance + ac.strafeRange * 2f / 3f;
                if (strafeMax > 0f && strafeMax < max) max = strafeMax;
            }
            if (max < min) max = min;
            if (ac.attackRadius >= min && ac.attackRadius <= max) return;

            float before = ac.attackRadius;
            ac.attackRadius = Mathf.Clamp(ac.attackRadius, min, max);
            if (RadiusClamped.Add(ac.name))
            {
                Suite.Log.LogInfo("[AirPlus] " + ac.name + " 攻击半径（最小接战距离）" + before
                    + " → " + ac.attackRadius + " 引擎单位 = "
                    + (ac.attackRadius * Game.DISTANCE_RATIO).ToString("0") + " m（钳制区间 " + min + "~" + max + "）");
            }
        }

        /// <summary>起飞/降落方式：认英文枚举名，也认数字（按 [Flags] 位组合）。</summary>
        private static void ApplyModeRef(CfgTable cfg, string scope, string prop, ref Aircraft_Rts.TakeOffLandingMode mode)
        {
            if (!cfg.Has(scope, prop)) return;
            string text = cfg.GetString(scope, prop, "");
            if (text == null) text = "";
            text = text.Trim();
            if (text.Length == 0)
            {
                mode = Aircraft_Rts.TakeOffLandingMode.Runway;
                return;
            }

            int num;
            if (int.TryParse(text, out num))
            {
                mode = (Aircraft_Rts.TakeOffLandingMode)num;
                return;
            }

            try
            {
                mode = (Aircraft_Rts.TakeOffLandingMode)Enum.Parse(typeof(Aircraft_Rts.TakeOffLandingMode), text, true);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 起飞/降落方式 \"" + text + "\" 认不出来，保持原值: " + e.Message);
            }
        }

        // ---------------- 字段清单（给日志与调试用） ----------------

        /// <summary>可注入的数值字段清单。</summary>
        internal static readonly string[] StatFields =
        {
            "maxSpeed", "maxHp", "climbRate", "takeoffRun", "capacity", "attackRadius",
            "firepower", "maneuverability", "airCombatAmmo",
            "strafeWidth", "strafeRange", "strafeDeployDistance",
            "torDeployDistance", "torpedoDivision", "bombingErrorX", "bombingErrorY",
            "normalPitch", "foldable", "takeOffWay", "landingWay"
        };

        /// <summary>机种短键列表。</summary>
        internal static IEnumerable<string> TypeKeys()
        {
            yield return "f";
            yield return "b";
            yield return "tb";
            yield return "db";
            yield return "r";
        }
    }

    /// <summary>挂到原版初始化上：先改机种，再灌数值。</summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "InitializeAircraft")]
    internal static class AircraftTypeConfigPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Aircraft_Rts __instance)
        {
            try
            {
                // 兜底：克隆件的实例可能出生时是关闭状态（inactive 的 GameObject 不跑 Awake，
                // thisAnimator 等缓存全是 null，原版 InitializeAircraft 第 346 行就会空引用）。
                // 只对我们管的机型做，第三方插件的机型交给它自己的初始化流程。
                if (__instance != null && AircraftTypeConfig.IsManaged(__instance))
                {
                    AircraftActivate.EnsureActive(__instance.gameObject, "Aircraft_Rts.InitializeAircraft");
                }
                AircraftTypeConfig.ApplyTypeBeforeInit(__instance);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 改写机种失败: " + e.Message);
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Aircraft_Rts __instance)
        {
            try
            {
                AircraftTypeConfig.ApplyStats(__instance);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 注入飞机参数失败: " + e.Message);
            }
        }
    }
}
