using HarmonyLib;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>炮塔 Awake 后应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "Awake")]
    internal static class TurretAwakeOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance)
        {
            ApplyOverrides(__instance, "Awake");
        }

        [HarmonyPatch(typeof(Weapon_Turrent), "InitializeTurret")]
        [HarmonyPostfix]
        static void InitPostfix(Weapon_Turrent __instance)
        {
            // 单独 patch 在同一个类里也可以
        }

        /// <summary>把匹配到的覆盖值写入炮塔。</summary>
        internal static void ApplyOverrides(Weapon_Turrent inst, string tag)
        {
            if (inst == null) return;

            var e = WeaponOverrideManager.FindMatch(inst.gameObject);
            Plugin.Log.LogInfo(
                $"[WeaponOverride] Turret check ({tag}): '{inst.gameObject.name}' " +
                $"matched={(e != null)} empty={(e?.IsEmpty ?? true)}");

            if (e == null || e.IsEmpty) return;

            if (e.BulletSpeed.HasValue)      inst.bulletSpeed = e.BulletSpeed.Value;
            if (e.MaxRange.HasValue)         inst.maxRange = e.MaxRange.Value;
            if (e.HeDamage.HasValue)         inst.heDamage = e.HeDamage.Value;
            if (e.ApDamage.HasValue)         inst.apDamage = e.ApDamage.Value;
            if (e.SpreadX.HasValue)          inst.spreadX = e.SpreadX.Value;
            if (e.SpreadY.HasValue)          inst.spreadY = e.SpreadY.Value;
            if (e.ReloadTime.HasValue)       inst.reloadTime = e.ReloadTime.Value;
            if (e.TraverseSpeed.HasValue)    inst.traverseSpeed = e.TraverseSpeed.Value;
            if (e.VerticleTraverse.HasValue) inst.verticleTraverse = e.VerticleTraverse.Value;
            if (e.AaSpread.HasValue)         inst.aaSpread = e.AaSpread.Value;
            if (e.AaDamage.HasValue)         inst.aaDamage = e.AaDamage.Value;
            if (e.Caliber.HasValue)          inst.caliber = e.Caliber.Value;

            Plugin.Log.LogInfo(
                $"[WeaponOverride] Turret '{inst.gameObject.name}': " +
                $"bullet={inst.bulletSpeed} range={inst.maxRange} " +
                $"he={inst.heDamage} ap={inst.apDamage} " +
                $"spread={inst.spreadX}/{inst.spreadY}");
        }
    }

    /// <summary>炮塔初始化后再次应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "InitializeTurret")]
    internal static class TurretInitOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Turrent __instance)
        {
            TurretAwakeOverridePatch.ApplyOverrides(__instance, "Init");
        }
    }
}