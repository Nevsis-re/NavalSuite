using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Weapons
{
    /// <summary>
    /// 武器数值覆盖（原 NavalWeaponOverrides 的全部能力，合并到一个表：weapons.txt）
    /// 覆盖范围：导弹发射架、舰炮、鱼雷、深水炸弹，以及“最小射程盲区”拦截。
    /// 全部按字段名反射写入 —— 游戏字段改名时只是这一项失效，不会让插件加载失败。
    /// </summary>
    public sealed class WeaponsModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "武器数值覆盖"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 10; } }

        /// <summary>武器配置表。</summary>
        internal static CfgTable Cfg;

        // 发射架字段（与游戏 Weapon_ASMLauncher 字段名一致）
        private static readonly string[] LauncherProps =
        {
            "missleMaxSpeed", "missleJetSpeed", "missleAcceleration", "missileMaxRange",
            "maxGForce", "interceptionRate", "damage", "explosionRadius",
            "boosterSpiltTime", "startManeuverTime", "animTime"
        };

        // 舰炮字段
        private static readonly string[] TurretProps =
        {
            "bulletSpeed", "maxRange", "heDamage", "apDamage", "spreadX", "spreadY",
            "reloadTime", "traverseSpeed", "verticleTraverse", "aaSpread", "aaDamage", "caliber"
        };

        // 鱼雷字段（游戏里装填时间叫 loadTime，不是 reloadTime）
        private static readonly string[] TorpedoProps = { "torpedoSpeed", "maxRange", "damage", "loadTime", "caliber", "cruiseHeight" };
        // 深弹字段（真实字段名：MuzzleSpeed / ReloadTime / Caliber / SpreadXDegs / SpreadYDegs / MaxDepth / SinkingSpeed）
        private static readonly string[] DepthChargeProps = { "MuzzleSpeed", "ReloadTime", "Caliber", "SpreadXDegs", "SpreadYDegs", "MaxDepth", "SinkingSpeed", "RandomDepthRange" };

        /// <summary>载入武器覆盖表并初始化弹药系统。</summary>
        public void Initialize()
        {
            Cfg = Tables.Get(Tables.Weapons);
            Suite.Log.LogInfo("[NavalSuite] 武器覆盖表: " + (Cfg == null ? 0 : Cfg.Count) + " 条，按零件 ID 生效（F5 重载）");
            // 弹药量系统同属「武器」dll，一起初始化（Core 不再硬引用本程序集）
            try { AmmoMagazine.Init(); }
            catch (System.Exception ex) { Suite.Log.LogError("[NavalSuite] AmmoMagazine.Init 失败: " + ex.Message); }
        }

        /// <summary>重载武器配置并重新应用。</summary>
        public void OnReload()
        {
            Cfg = Tables.Get(Tables.Weapons);
            LauncherReload.Clear();
            LauncherAim.Clear();
            ReapplyAll();
            try { AmmoMagazine.OnReload(); }
            catch (System.Exception ex) { Suite.Log.LogError("[NavalSuite] AmmoMagazine.OnReload 失败: " + ex.Message); }
        }

        /// <summary>F5 热重载：把新数值重新套到已经在场上的武器上。</summary>
        private static void ReapplyAll()
        {
            Weapon_ASMLauncher[] launchers = Object.FindObjectsOfType<Weapon_ASMLauncher>();
            for (int i = 0; i < launchers.Length; i++) ApplyLauncher(launchers[i]);

            Weapon_Turrent[] turrets = Object.FindObjectsOfType<Weapon_Turrent>();
            for (int i = 0; i < turrets.Length; i++) ApplyTurret(turrets[i]);

            Weapon_Torpedo[] torpedos = Object.FindObjectsOfType<Weapon_Torpedo>();
            for (int i = 0; i < torpedos.Length; i++) ApplyTorpedo(torpedos[i]);

            DepthChargeLauncher[] depthCharges = Object.FindObjectsOfType<DepthChargeLauncher>();
            for (int i = 0; i < depthCharges.Length; i++) ApplyDepthCharge(depthCharges[i]);
        }

        private static string IdOf(GameObject go)
        {
            if (Cfg == null) return null;
            return go == null ? null : Cfg.ResolveId(go.name);
        }

        // ---------------- 应用覆盖 ----------------

        /// <summary>按零件 ID 应用导弹发射器覆盖。</summary>
        public static void ApplyLauncher(Weapon_ASMLauncher inst)
        {
            if (inst == null) return;
            string id = IdOf(inst.gameObject);
            if (id == null) return;

            for (int i = 0; i < LauncherProps.Length; i++)
            {
                string p = LauncherProps[i];
                if (!Cfg.Has(id, p)) continue;
                FieldRef.Set(inst, p, Cfg.GetFloat(id, p, 0f));
            }

            // 发射角：任一角度被配置就整体重写 targetFinalRotation，避免只改一半
            bool anyRot = Cfg.Has(id, "animYaw") || Cfg.Has(id, "animPitch") || Cfg.Has(id, "animRoll");
            if (anyRot)
            {
                Vector3 rot = inst.targetFinalRotation;
                if (Cfg.Has(id, "animPitch")) rot.x = Cfg.GetFloat(id, "animPitch", rot.x);
                if (Cfg.Has(id, "animYaw")) rot.y = Cfg.GetFloat(id, "animYaw", rot.y);
                if (Cfg.Has(id, "animRoll")) rot.z = Cfg.GetFloat(id, "animRoll", rot.z);
                inst.targetFinalRotation = rot;
            }

            // 装填时间 / 连发数（见 LauncherReload.cs）
            LauncherReload.Apply(inst, id);
            LauncherAim.Apply(inst, id);

            // 没有任何显式射程配置时，可用百科众数兜底（见 WikiDefaults.cs）
            NavalSuite.Modules.Data.WikiDefaults.ApplyLauncher(inst, id, Cfg.Has(id, "missileMaxRange"));
        }

        /// <summary>按零件 ID 应用舰炮覆盖。</summary>
        public static void ApplyTurret(Weapon_Turrent inst)
        {
            if (inst == null) return;
            string id = IdOf(inst.gameObject);
            if (id == null) return;
            for (int i = 0; i < TurretProps.Length; i++)
            {
                string p = TurretProps[i];
                if (!Cfg.Has(id, p)) continue;
                float v = Cfg.GetFloat(id, p, 0f);
                // 新版游戏里舰炮 maxRange 是只读属性（getter = lowArcRange / highArcMaxRange），不是字段，
                // FieldRef 找不到；走 GameCompat 写底层字段，保证新旧版本都能改射程。
                if (p == "maxRange") GameCompat.SetTurretMaxRange(inst, v);
                else FieldRef.Set(inst, p, v);
            }

            NavalSuite.Modules.Data.WikiDefaults.ApplyTurret(inst, id, Cfg.Has(id, "maxRange"));
        }

        /// <summary>按零件 ID 应用鱼雷覆盖。</summary>
        public static void ApplyTorpedo(Weapon_Torpedo inst)
        {
            if (inst == null) return;
            string id = IdOf(inst.gameObject);
            if (id == null) return;
            for (int i = 0; i < TorpedoProps.Length; i++)
            {
                string p = TorpedoProps[i];
                if (!Cfg.Has(id, p)) continue;
                FieldRef.Set(inst, p, Cfg.GetFloat(id, p, 0f));
            }
            // 旧表写的是 reloadTime，游戏字段叫 loadTime（Weapon_Torpedo.loadTime 是 public 字段，直接赋值）
            if (!Cfg.Has(id, "loadTime") && Cfg.Has(id, "reloadTime"))
                inst.loadTime = Cfg.GetFloat(id, "reloadTime", 0f);
        }

        /// <summary>按零件 ID 应用深弹发射器覆盖。</summary>
        public static void ApplyDepthCharge(DepthChargeLauncher inst)
        {
            if (inst == null) return;
            string id = IdOf(inst.gameObject);
            if (id == null) return;
            for (int i = 0; i < DepthChargeProps.Length; i++)
            {
                string p = DepthChargeProps[i];
                if (!Cfg.Has(id, p)) continue;
                FieldRef.Set(inst, p, Cfg.GetFloat(id, p, 0f));
            }
            // 旧表沿用导弹/舰炮的命名字段，转成深弹的真实字段（MuzzleSpeed 是 public 字段）
            if (!Cfg.Has(id, "MuzzleSpeed") && Cfg.Has(id, "EngineMuzzleSpeed"))
                inst.MuzzleSpeed = Cfg.GetFloat(id, "EngineMuzzleSpeed", 0f);
        }

        // ---------------- 最小射程盲区 ----------------

        /// <summary>目标距离小于配置的 minRange 时返回 true（本次发射被拒绝）。</summary>
        public static bool BlocksLaunch(Weapon_ASMLauncher inst)
        {
            if (inst == null || Cfg == null) return false;
            string id = IdOf(inst.gameObject);
            if (id == null) return false;

            float minRange = Cfg.GetFloat(id, "minRange", 0f);
            if (minRange <= 0f) return false;

            Vector3 tgt;
            if (inst.targetTransform != null) tgt = inst.targetTransform.position;
            else if (inst.targetShip != null) tgt = inst.targetShip.GetWorldCubeCenter();
            else if (inst.moduleOwner != null && inst.moduleOwner.lockShip != null) tgt = inst.moduleOwner.lockShip.GetWorldCubeCenter();
            else return false;

            float dist = Vector3.Distance(inst.transform.position, tgt) * Game.DISTANCE_RATIO;
            if (dist >= minRange) return false;

            if (Suite.Verbose != null && Suite.Verbose.Value)
                Suite.Log.LogInfo("[NavalSuite] " + inst.gameObject.name + " 盲区拒绝: " + dist.ToString("F0") + "m < " + minRange.ToString("F0") + "m");
            return true;
        }
    }

    // ---------------- 补丁 ----------------

    /// <summary>发射器创建时应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "Awake")]
    internal static class LauncherAwakePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance) { WeaponsModule.ApplyLauncher(__instance); }
    }

    /// <summary>发射器初始化时应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "InitializeMissileLauncher")]
    internal static class LauncherInitPatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance) { WeaponsModule.ApplyLauncher(__instance); }
    }

    /// <summary>舰炮创建时应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "Awake")]
    internal static class TurretAwakePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance) { WeaponsModule.ApplyTurret(__instance); }
    }

    /// <summary>舰炮初始化时应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "InitializeTurret")]
    internal static class TurretInitPatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance) { WeaponsModule.ApplyTurret(__instance); }
    }

    /// <summary>鱼雷启动时应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_Torpedo), "Start")]
    internal static class TorpedoAwakePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Torpedo __instance) { WeaponsModule.ApplyTorpedo(__instance); }
    }

    /// <summary>深弹发射器创建时应用覆盖。</summary>
    [HarmonyPatch(typeof(DepthChargeLauncher), "Awake")]
    internal static class DepthChargeAwakePatch
    {
        [HarmonyPostfix]
        static void Postfix(DepthChargeLauncher __instance) { WeaponsModule.ApplyDepthCharge(__instance); }
    }
}
