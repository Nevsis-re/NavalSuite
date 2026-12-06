using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace NavalMissileTweaks;

[BepInPlugin("yourname.navalmissiletweaks", "Naval Missile Tweaks", "1.0.0")]
public class Plugin : BaseUnityPlugin
{
	public static ManualLogSource Log;

	public static ConfigEntry<bool> EnableDynamicInterception;

	public static ConfigEntry<float> SpeedPenaltyBase;

	public static ConfigEntry<float> MinInterceptionRate;

	public static ConfigEntry<float> AntiFlyObjectInterval;

	public static ConfigEntry<bool> EnableSalvoFire;

	public static ConfigEntry<bool> EnforceSalvoRateLimit;

	public static ConfigEntry<int> MaxRoundsBeforeHitCheck;

	public static ConfigEntry<string> FireControlRadarIds;

	public static ConfigEntry<int> ExtraAAChannels;

	private Harmony _harmony;

	private void Awake()
	{
		//IL_0142: Unknown result type (might be due to invalid IL or missing references)
		//IL_014c: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		EnableDynamicInterception = ((BaseUnityPlugin)this).Config.Bind<bool>("Interception", "Enabled", true, "启用动态拦截率：目标速度越快，拦截率越低（三阶衰减）。");
		SpeedPenaltyBase = ((BaseUnityPlugin)this).Config.Bind<float>("Interception", "SpeedPenaltyBase", 340f, "基准速度（m/s），即 1 马赫。目标速度超过此值后拦截率按 (base/v)^3 衰减。");
		MinInterceptionRate = ((BaseUnityPlugin)this).Config.Bind<float>("Interception", "MinInterceptionRate", 0.5f, "动态衰减后的拦截率下限（%）。");
		AntiFlyObjectInterval = ((BaseUnityPlugin)this).Config.Bind<float>("Interception", "AntiFlyObjectInterval", 0.25f, "防空导弹拦截扫描间隔（秒）。原版 1.0。越小扫描越频繁，来袭目标被发现越快。建议 0.1~0.5，不要低于 0.05（会明显耗性能）。");
		EnableSalvoFire = ((BaseUnityPlugin)this).Config.Bind<bool>("Salvo", "EnableSalvoFire", true, "反舰齐射：玩家点击或 AI 自动开火时，一整根发射器所有管一起发射。");
		EnforceSalvoRateLimit = ((BaseUnityPlugin)this).Config.Bind<bool>("Salvo", "EnforceRateLimit", true, "启用发射频率限制（同一艘船最多 N 个齐射轮次同时飞行）。");
		MaxRoundsBeforeHitCheck = ((BaseUnityPlugin)this).Config.Bind<int>("Salvo", "MaxRoundsBeforeHitCheck", 10, "（已废弃）同时处于飞行中的最大齐射轮次数。现在由 FireControlRadarIds 的存活数量决定。");
		FireControlRadarIds = ((BaseUnityPlugin)this).Config.Bind<string>("Salvo", "FireControlRadarIds", "940019,940023", "火控雷达的零件 ID（逗号分隔）。飞船的齐射轮次上限 = 存活火控雷达的数量。");
		ExtraAAChannels = ((BaseUnityPlugin)this).Config.Bind<int>("AA", "ExtraChannels", 4, "在玩家 UI 选择值基础上额外增加的防空拦截通道数（当前未启用）。");
		_harmony = new Harmony("yourname.navalmissiletweaks");
		_harmony.PatchAll();
		Log.LogInfo((object)"Naval Missile Tweaks loaded.");
	}

	private void OnDestroy()
	{
		Harmony harmony = _harmony;
		if (harmony != null)
		{
			harmony.UnpatchSelf();
		}
	}
}
