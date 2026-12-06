using System;
using BepInEx;
using BepInEx.Logging;
using FarEngagement.UI;
using HarmonyLib;
using UnityEngine;

namespace FarEngagement;

[BepInPlugin("far.engagement", "Far Engagement", "1.2.0")]
public class Plugin : BaseUnityPlugin
{
	public const string GUID = "far.engagement";

	internal static ManualLogSource Log;

	private Harmony _harmony;

	private void Awake()
	{
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_0031: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		SpawnConfig.Init(((BaseUnityPlugin)this).Config);
		EdgeIndicatorConfig.Init(((BaseUnityPlugin)this).Config);
		_harmony = new Harmony("far.engagement");
		_harmony.PatchAll();
		CreateEdgeIndicator();
		Log.LogInfo((object)"========================================");
		Log.LogInfo((object)"[FarEngagement] v1.2.0 加载完成");
		Log.LogInfo((object)($"  距离倍率   : Near={SpawnConfig.Near.Value} " + $"Middle={SpawnConfig.Middle.Value} " + $"Far={SpawnConfig.Far.Value} " + $"Historical={SpawnConfig.Historical.Value}"));
		Log.LogInfo((object)$"  强制档位   : OverrideTier={SpawnConfig.OverrideTier.Value} (-1=跟随UI)");
		Log.LogInfo((object)$"  寻路边界   : PathfindingBounds={SpawnConfig.PathfindingBounds.Value:F0}m");
		Log.LogInfo((object)($"  边缘指示器 : Enabled={EdgeIndicatorConfig.Enabled.Value} " + $"RTSOnly={EdgeIndicatorConfig.ShowInRtsOnly.Value} " + $"MaxDist={EdgeIndicatorConfig.MaxDistance.Value:F0}m"));
		Log.LogInfo((object)"========================================");
	}

	private void CreateEdgeIndicator()
	{
		try
		{
			GameObject gameObject = new GameObject("[FarEngagement]EdgeIndicator");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			gameObject.AddComponent<EdgeIndicatorBehaviour>();
		}
		catch (Exception arg)
		{
			Log.LogError((object)$"[FarEngagement] EdgeIndicator 挂载失败: {arg}");
		}
	}

	private void OnDestroy()
	{
		Harmony harmony = _harmony;
		if (harmony != null)
		{
			harmony.UnpatchSelf();
		}
		_harmony = null;
	}
}
