using System;
using BepInEx.Configuration;

namespace FarEngagement.UI;

internal static class EdgeIndicatorConfig
{
	public static ConfigEntry<bool> Enabled;

	public static ConfigEntry<bool> ShowInRtsOnly;

	public static ConfigEntry<bool> DiagnosticOverlay;

	public static ConfigEntry<float> MaxDistance;

	public static ConfigEntry<float> EdgeMargin;

	public static ConfigEntry<float> BottomMarginExtra;

	public static ConfigEntry<float> IconSize;

	public static ConfigEntry<int> FontSize;

	public static ConfigEntry<bool> ShowOnScreen;

	public static void Init(ConfigFile cfg)
	{
		//IL_0076: Unknown result type (might be due to invalid IL or missing references)
		//IL_0080: Expected Obj, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b8: Expected Obj, but got Unknown
		//IL_00e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f0: Expected Obj, but got Unknown
		//IL_011e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0128: Expected Obj, but got Unknown
		//IL_014c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0156: Expected Obj, but got Unknown
		Enabled = cfg.Bind<bool>("EdgeIndicator", "Enabled", true, (ConfigDescription)null);
		ShowInRtsOnly = cfg.Bind<bool>("EdgeIndicator", "ShowInRtsOnly", false, "true=只在战术视角(RTS)显示；false=所有战斗视角都显示\n如果选了 true 却看不到指示，先把它设为 false 排查是不是 RTS 判定问题。");
		DiagnosticOverlay = cfg.Bind<bool>("EdgeIndicator", "DiagnosticOverlay", true, "true=在屏幕左上角显示运行状态（敌人数量/相机/RTS状态），排查用\n确认一切正常后建议关闭");
		MaxDistance = cfg.Bind<float>("EdgeIndicator", "MaxDistance", 500000f, new ConfigDescription("最大显示距离（米）", (AcceptableValueBase)(object)new AcceptableValueRange<float>(1000f, 2000000f), Array.Empty<object>()));
		EdgeMargin = cfg.Bind<float>("EdgeIndicator", "EdgeMargin", 60f, new ConfigDescription("边缘最小留白(px)", (AcceptableValueBase)(object)new AcceptableValueRange<float>(10f, 500f), Array.Empty<object>()));
		BottomMarginExtra = cfg.Bind<float>("EdgeIndicator", "BottomMarginExtra", 180f, new ConfigDescription("底部额外留白(px)，避开 RTS 命令栏", (AcceptableValueBase)(object)new AcceptableValueRange<float>(0f, 500f), Array.Empty<object>()));
		IconSize = cfg.Bind<float>("EdgeIndicator", "IconSize", 18f, new ConfigDescription("图标大小(px)", (AcceptableValueBase)(object)new AcceptableValueRange<float>(6f, 64f), Array.Empty<object>()));
		FontSize = cfg.Bind<int>("EdgeIndicator", "FontSize", 14, new ConfigDescription("字体大小", (AcceptableValueBase)(object)new AcceptableValueRange<int>(8, 40), Array.Empty<object>()));
		ShowOnScreen = cfg.Bind<bool>("EdgeIndicator", "ShowOnScreen", true, "屏幕内的敌人是否也显示标记");
	}
}
