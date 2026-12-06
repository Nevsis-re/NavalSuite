using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Zig.ArmorVsProjectile;

namespace NavalArtPlus.Patches;

[HarmonyPatch(typeof(ArmorVsProjectileSolver), "SolveExplosion")]
internal static class ArmorVsProjectileSolver_SolveExplosion_Patch
{
	private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
	{
		//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Expected Obj, but got Unknown
		//IL_00d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00dc: Expected Obj, but got Unknown
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ea: Expected Obj, but got Unknown
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f9: Expected Obj, but got Unknown
		List<CodeInstruction> list = new List<CodeInstruction>(instructions);
		FieldInfo fieldInfo = AccessTools.Field(typeof(ExplosionProperties), "Range");
		MethodInfo methodInfo = AccessTools.Method(typeof(ArmorVsProjectileSolver_SolveExplosion_Patch), "AdjustRange", (Type[])null, (Type[])null);
		for (int i = 0; i < list.Count - 2; i++)
		{
			if (list[i].opcode == OpCodes.Ldfld && (FieldInfo)list[i].operand == fieldInfo && (list[i + 1].opcode == OpCodes.Stloc || list[i + 1].opcode == OpCodes.Stloc_S))
			{
				object operand = list[i + 1].operand;
				list.InsertRange(i + 2, new CodeInstruction[4]
				{
					new CodeInstruction(OpCodes.Ldarg_1, (object)null),
					new CodeInstruction(OpCodes.Ldloc, operand),
					new CodeInstruction(OpCodes.Call, (object)methodInfo),
					new CodeInstruction(OpCodes.Stloc, operand)
				});
				Plugin.Log.LogInfo((object)"[SolveExplosion] Transpiler applied");
				return list;
			}
		}
		Plugin.Log.LogError((object)"[SolveExplosion] Transpiler: pattern not found");
		return list;
	}

	public static float AdjustRange(ExplosionProperties explosion, float range)
	{
		if (explosion.Damage > 100000f)
		{
			return range * 100f;
		}
		if (explosion.Type == AmmunitionType.SAP && explosion.Damage == 500f)
		{
			return 0.05f;
		}
		return range;
	}
}
