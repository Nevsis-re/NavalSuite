using HarmonyLib;
using Mirror;

namespace NavalMissileTweaks.Patches;

[HarmonyPatch(typeof(Weapon_GenericMissile), "InvokeUserCode_RpcDestroyMissile")]
internal static class MissileDestroyedPatch
{
	[HarmonyPostfix]
	private static void Postfix(NetworkBehaviour obj)
	{
		Weapon_GenericMissile weapon_GenericMissile = obj as Weapon_GenericMissile;
		if (!(weapon_GenericMissile == null))
		{
			Plugin.Log.LogInfo((object)$"[Salvo-Dbg] RpcDestroyMissile received netId={weapon_GenericMissile.netId}");
			SalvoManager.NotifyResolved(weapon_GenericMissile);
		}
	}
}
