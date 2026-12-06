using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Zig.ArmorVsProjectile;

namespace NavalArtPlus.Patches
{
    /// <summary>在爆炸结算中按自定义规则调整范围。</summary>
    [HarmonyPatch(typeof(ArmorVsProjectileSolver), nameof(ArmorVsProjectileSolver.SolveExplosion))]
    internal static class ArmorVsProjectileSolver_SolveExplosion_Patch
    {
        static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            var list = new List<CodeInstruction>(instructions);
            var rangeField = AccessTools.Field(typeof(ExplosionProperties), "Range");
            var adjustMethod = AccessTools.Method(
                typeof(ArmorVsProjectileSolver_SolveExplosion_Patch), nameof(AdjustRange));

            for (int i = 0; i < list.Count - 2; i++)
            {
                if (list[i].opcode == OpCodes.Ldfld
                    && (FieldInfo)list[i].operand == rangeField
                    && (list[i + 1].opcode == OpCodes.Stloc
                        || list[i + 1].opcode == OpCodes.Stloc_S))
                {
                    var rangeLocal = list[i + 1].operand;

                    // 在 "stloc range" 之后插入：
                    //   range = AdjustRange(explosion, range);
                    list.InsertRange(i + 2, new[]
                    {
                        new CodeInstruction(OpCodes.Ldarg_1),             // explosion
                        new CodeInstruction(OpCodes.Ldloc, rangeLocal),   // range
                        new CodeInstruction(OpCodes.Call, adjustMethod),  // AdjustRange
                        new CodeInstruction(OpCodes.Stloc, rangeLocal),   // range = result
                    });

                    Plugin.Log.LogInfo("[SolveExplosion] Transpiler applied");
                    return list;
                }
            }

            Plugin.Log.LogError("[SolveExplosion] Transpiler: pattern not found");
            return list;
        }

        /// <summary>
        /// 爆炸范围调整：
        ///   - NUKE 类（伤害 > 100000）             → 乘 100
        ///   - FFAR  （SAP 弹种 + 伤害 == 500）    → 固定 0.05
        ///   - 其他                                  → 原值
        /// </summary>
        public static float AdjustRange(ExplosionProperties explosion, float range)
        {
            // NUKE：大伤害
            if (explosion.Damage > 100000f)
                return range * 100f;

            // FFAR：SAP 弹种 + 精确 500 伤害
            if (explosion.Type == AmmunitionType.SAP && explosion.Damage == 500f)
                return 0.05f;

            return range;
        }
    }
}