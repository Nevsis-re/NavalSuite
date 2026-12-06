using HarmonyLib;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>
    /// 鱼雷发射器。字段名我用 Traverse 反射读，避免编译期硬引用。
    /// </summary>
    [HarmonyPatch(typeof(Weapon_Torpedo), "Awake")]
    internal static class TorpedoOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_Torpedo __instance)
        {
            var e = WeaponOverrideManager.FindMatch(__instance.gameObject);
            if (e == null || e.IsEmpty) return;

            var tr = Traverse.Create(__instance);

            if (e.MaxSpeed.HasValue) TrySet(tr, "torpedoSpeed", e.MaxSpeed.Value);
            if (e.Range.HasValue)    TrySet(tr, "maxRange",     e.Range.Value);
            if (e.Damage.HasValue)   TrySet(tr, "damage",       e.Damage.Value);
            if (e.ReloadTime.HasValue) TrySet(tr, "reloadTime", e.ReloadTime.Value);

            Plugin.Log.LogInfo(
                $"[WeaponOverride] Torpedo '{__instance.gameObject.name}': applied.");
        }

        static void TrySet(Traverse tr, string field, float value)
        {
            if (tr.Field(field).FieldExists())
                tr.Field(field).SetValue(value);
            else
                Plugin.Log.LogWarning($"[WeaponOverride] Torpedo field '{field}' not found.");
        }
    }
}