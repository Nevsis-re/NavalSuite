using System;
using BepInEx.Configuration;

namespace FarEngagement;

internal static class SpawnConfig
{
	public static ConfigEntry<float> Near;

	public static ConfigEntry<float> Middle;

	public static ConfigEntry<float> Far;

	public static ConfigEntry<float> Historical;

	public static ConfigEntry<int> OverrideTier;

	public static ConfigEntry<float> PathfindingBounds;

	public static void Init(ConfigFile cfg)
	{
		//IL_00b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ba: Expected Obj, but got Unknown
		Near = cfg.Bind<float>("Multipliers", "Near", 0.5f, (ConfigDescription)null);
		Middle = cfg.Bind<float>("Multipliers", "Middle", 3f, (ConfigDescription)null);
		Far = cfg.Bind<float>("Multipliers", "Far", 10.8f, (ConfigDescription)null);
		Historical = cfg.Bind<float>("Multipliers", "Historical", 24f, (ConfigDescription)null);
		OverrideTier = cfg.Bind<int>("Multipliers", "OverrideTier", -1, "-1 = 用 UI 下拉框；0~3 = 强制覆盖");
		PathfindingBounds = cfg.Bind<float>("Bounds", "PathfindingBounds", 500000f, new ConfigDescription("A* 寻路边界半径（米）。原版 15360。\n建议值 = QuickBattle.distanceMultiplier × 8000 × 1.5（当前 spawn 平均距离约 6424m）。\n增大后：内存占用按平方增长；进战斗瞬间 Scan() 时间增长；主线程无感但编队寻路结果延迟。\n如果内存暴涨 / 进战斗卡顿，请降到 100000 或 50000 再测。", (AcceptableValueBase)(object)new AcceptableValueRange<float>(15360f, 500000f), Array.Empty<object>()));
	}

	public static float ForIndex(int index)
	{
		return index switch
		{
			0 => Near.Value, 
			1 => Middle.Value, 
			2 => Far.Value, 
			3 => Historical.Value, 
			_ => 1f, 
		};
	}
}
