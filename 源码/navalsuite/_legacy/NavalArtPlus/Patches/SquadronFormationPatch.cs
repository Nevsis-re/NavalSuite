using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches
{
    /// <summary>修复编队位置查询对缺失队形的处理。</summary>
    [HarmonyPatch(typeof(SquadronFormation), nameof(SquadronFormation.GetPosition))]
    internal static class SquadronFormationPatch
    {
        private static readonly FieldInfo _formationMapField =
            AccessTools.Field(typeof(SquadronFormation), "formationMap");

        // Data 是 private struct，字段也是 private，全部反射
        private static readonly FieldInfo _slotsField =
            AccessTools.Field(AccessTools.Inner(typeof(SquadronFormation), "Data"), "Slots");

        static bool Prefix(SquadronFormation.Type type, int index, ref Vector3 __result)
        {
            // formationMap 是 Dictionary<Type, Data>
            // 因为 Data 是 private，不能强转成具体泛型字典，
            // 只能当 IDictionary 用。
            var raw = _formationMapField.GetValue(null);
            if (raw is not IDictionary map)
            {
                __result = Vector3.zero;
                return false;
            }

            if (!map.Contains(type))
            {
                __result = Vector3.zero;
                return false;
            }

            var data = map[type];                        // object（装箱的 Data struct）
            var slots = _slotsField.GetValue(data) as Vector3[];
            if (slots == null || slots.Length == 0)
            {
                __result = Vector3.zero;
                return false;
            }

            if (index < 0)
            {
                __result = Vector3.zero;
                return false;
            }

            // 正常范围内：直接返回
            if (index < slots.Length)
            {
                __result = slots[index];
                return false;
            }

            // 越界：基于最后一个槽位向外扩展
            var v = slots[slots.Length - 1];
            int overflow = index - slots.Length + 1;
            int row = (overflow + 1) / 2;
            __result = new Vector3(
                ((overflow % 2 == 1) ? -1f : 1f) * (Mathf.Abs(v.x) + 15f * row),
                v.y,
                v.z - 20f * row);
            return false;
        }
    }
}