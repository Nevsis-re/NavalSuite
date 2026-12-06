using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>ASM 发射器 Awake 后应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "Awake")]
    internal static class ASMLauncherAwakeOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance)
        {
            ApplyOverrides(__instance, "Awake");
        }

        /// <summary>把匹配到的覆盖值写入发射器。</summary>
        internal static void ApplyOverrides(Weapon_ASMLauncher inst, string tag)
        {
            if (inst == null) return;

            var e = WeaponOverrideManager.FindMatch(inst.gameObject);
            Plugin.Log.LogInfo(
                $"[WeaponOverride] ASM check ({tag}): '{inst.gameObject.name}' " +
                $"matched={(e != null)} empty={(e?.IsEmpty ?? true)}");

            if (e == null || e.IsEmpty) return;

            // 数值覆盖
            if (e.MissleMaxSpeed.HasValue)     inst.missleMaxSpeed = e.MissleMaxSpeed.Value;
            if (e.MissleJetSpeed.HasValue)     inst.missleJetSpeed = e.MissleJetSpeed.Value;
            if (e.MissleAcceleration.HasValue) inst.missleAcceleration = e.MissleAcceleration.Value;
            if (e.MissileMaxRange.HasValue)    inst.missileMaxRange = e.MissileMaxRange.Value;
            if (e.MaxGForce.HasValue)          inst.maxGForce = e.MaxGForce.Value;
            if (e.InterceptionRate.HasValue)   inst.interceptionRate = e.InterceptionRate.Value;
            if (e.Damage.HasValue)             inst.damage = e.Damage.Value;
            if (e.ExplosionRadius.HasValue)    inst.explosionRadius = e.ExplosionRadius.Value;
            if (e.BoosterSpiltTime.HasValue)   inst.boosterSpiltTime = e.BoosterSpiltTime.Value;
            if (e.StartManeuverTime.HasValue)  inst.startManeuverTime = e.StartManeuverTime.Value;

            // ── 角度控制 ──
            // animTime 单独处理：负值 = 不旋转
            if (e.AnimTime.HasValue)
            {
                inst.animTime = e.AnimTime.Value;
                Plugin.Log.LogInfo(
                    $"[WeaponOverride] ASM '{inst.gameObject.name}' animTime → " +
                    $"{inst.animTime} ({(inst.animTime <= 0f ? "不旋转" : "会旋转")})");
            }

            // 只要任一角度被覆盖，就整体重写 targetFinalRotation
            bool anyRot = e.AnimYaw.HasValue || e.AnimPitch.HasValue || e.AnimRoll.HasValue;
            if (anyRot)
            {
                Vector3 rot = inst.targetFinalRotation;
                if (e.AnimPitch.HasValue) rot.x = e.AnimPitch.Value;
                if (e.AnimYaw.HasValue)   rot.y = e.AnimYaw.Value;
                if (e.AnimRoll.HasValue)  rot.z = e.AnimRoll.Value;
                inst.targetFinalRotation = rot;

                Plugin.Log.LogInfo(
                    $"[WeaponOverride] ASM '{inst.gameObject.name}' " +
                    $"targetFinalRotation → {rot}");
            }

            Plugin.Log.LogInfo(
                $"[WeaponOverride] ASM '{inst.gameObject.name}': " +
                $"speed={inst.missleMaxSpeed} range={inst.missileMaxRange} " +
                $"intercept={inst.interceptionRate}% dmg={inst.damage} " +
                $"animTime={inst.animTime} rot={inst.targetFinalRotation}");
        }
    }

    /// <summary>初始化后再次应用覆盖。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "InitializeMissileLauncher")]
    internal static class ASMLauncherInitOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance)
        {
            ASMLauncherAwakeOverridePatch.ApplyOverrides(__instance, "Init");
        }
    }
}