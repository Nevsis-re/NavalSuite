using System;
using BepInEx.Configuration;

namespace FrontierUnbound;

internal static class BoundsConfig
{
	public static ConfigEntry<float> WorldScale;

	public static ConfigEntry<float> PathfindingScale;

	public static ConfigEntry<float> FrameBudgetMs;

	public static void Init(ConfigFile cfg)
	{
		//IL_002a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Expected Obj, but got Unknown
		//IL_0062: Unknown result type (might be due to invalid IL or missing references)
		//IL_006c: Expected Obj, but got Unknown
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Expected Obj, but got Unknown
		WorldScale = cfg.Bind<float>("Bounds", "WorldScale", 16f, new ConfigDescription("Game.WorldExtends 扩展倍率。原版 15000。", (AcceptableValueBase)(object)new AcceptableValueRange<float>(1f, 20f), Array.Empty<object>()));
		PathfindingScale = cfg.Bind<float>("Bounds", "PathfindingScale", 4f, new ConfigDescription("Game.WorldExtendsForPathfinding 扩展倍率。不要与 WorldScale 拉平，A* 网格是平方级放大。", (AcceptableValueBase)(object)new AcceptableValueRange<float>(1f, 20f), Array.Empty<object>()));
		FrameBudgetMs = cfg.Bind<float>("Performance", "FrameBudgetMs", 4f, new ConfigDescription("单帧可用于重计算的主线程毫秒预算。", (AcceptableValueBase)(object)new AcceptableValueRange<float>(0.5f, 16f), Array.Empty<object>()));
		FrameBudget.BudgetMs = FrameBudgetMs.Value;
	}
}
