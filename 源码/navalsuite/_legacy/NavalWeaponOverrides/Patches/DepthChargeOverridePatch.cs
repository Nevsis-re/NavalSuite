using HarmonyLib;

namespace NavalWeaponOverrides.Patches
{
    /// <summary>
    /// 深水炸弹。字段名我不确定，全部用 Traverse 反射。
    /// </summary>
    [HarmonyPatch(typeof(DepthChargeLauncher), "Awake")]
    internal static class DepthChargeOverridePatch
    {
        [HarmonyPostfix]
        static void Postfix(DepthChargeLauncher __instance)
        {
            var e = WeaponOverrideManager.FindMatch(__instance.gameObject);
            if (e == null || e.IsEmpty) return;

            var tr = Traverse.Create(__instance);

            if (e.MaxSpeed.HasValue) TrySet(tr, "EngineMuzzleSpeed", e.MaxSpeed.Value);
            if (e.Range.HasValue)    TrySet(tr, "MaxRange",         e.Range.Value);
            if (e.Damage.HasValue)   TrySet(tr, "Damage",           e.Damage.Value);
            if (e.ReloadTime.HasValue) TrySet(tr, "ReloadTime",     e.ReloadTime.Value);

            Plugin.Log.LogInfo(
                $"[WeaponOverride] DepthCharge '{__instance.gameObject.name}': applied.");
        }

        static void TrySet(Traverse tr, string prop, float value)
        {
            if (tr.Property(prop).PropertyExists())
                tr.Property(prop).SetValue(value);
            else if (tr.Field(prop).FieldExists())
                tr.Field(prop).SetValue(value);
            else
                Plugin.Log.LogWarning($"[WeaponOverride] DepthCharge member '{prop}' not found.");
        }
    }
}