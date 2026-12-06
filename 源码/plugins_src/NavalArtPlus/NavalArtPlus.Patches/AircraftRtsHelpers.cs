using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalArtPlus.Patches;

internal static class AircraftRtsHelpers
{
	public static readonly FieldInfo ThisAnimatorField = AccessTools.Field(typeof(Aircraft_Rts), "thisAnimator");

	public static Animator EnsureThisAnimator(Aircraft_Rts ac)
	{
		Animator animator = ThisAnimatorField.GetValue(ac) as Animator;
		if (animator != null)
		{
			return animator;
		}
		Animator componentInChildren = ac.GetComponentInChildren<Animator>(includeInactive: true);
		if (componentInChildren != null)
		{
			ThisAnimatorField.SetValue(ac, componentInChildren);
		}
		return componentInChildren;
	}
}
