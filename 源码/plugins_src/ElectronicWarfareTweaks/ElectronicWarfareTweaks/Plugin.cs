using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace ElectronicWarfareTweaks;

[BepInPlugin("yourname.ewtweaks", "Electronic Warfare Tweaks", "0.3.0")]
public class Plugin : BaseUnityPlugin
{
	public static ManualLogSource Log;

	public static ConfigEntry<string> EwPartIds;

	public static ConfigEntry<string> ProbeAccuracyOverrides;

	public static ConfigEntry<bool> RemoveGainCap;

	public static ConfigEntry<float> AntiAirSuppressRatio;

	public static ConfigEntry<float> AntiShipMissChance;

	public static ConfigEntry<float> AntiShipBiasStartDistance;

	public static ConfigEntry<float> AntiShipBiasDistance;

	private Harmony _harmony;

	private static HashSet<string> _ewSet;

	private static string _ewRaw;

	private static Dictionary<string, float> _probeMap;

	private static string _probeRaw;

	private void Awake()
	{
		//IL_010a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0114: Expected Obj, but got Unknown
		Log = ((BaseUnityPlugin)this).Logger;
		EwPartIds = ((BaseUnityPlugin)this).Config.Bind<string>("EW", "PartIds", "300000", "电子战部件 ID 列表，逗号分隔。只要舰船上有一个未摧毁的部件属于此列表，即视为该舰船在提供电子战效果。");
		ProbeAccuracyOverrides = ((BaseUnityPlugin)this).Config.Bind<string>("FireControl", "ProbeAccuracyOverrides", "300000:100", "覆盖指定 Probe 部件的 accuracyGain。格式 id:值，逗号分隔。");
		RemoveGainCap = ((BaseUnityPlugin)this).Config.Bind<bool>("FireControl", "RemoveGainCap", true, "去掉 CalculateAccuracyGain 里 Mathf.Min(9f, gain) 的截断。");
		AntiAirSuppressRatio = ((BaseUnityPlugin)this).Config.Bind<float>("Missile", "AntiAirSuppressRatio", 0.6f, "敌方防空导弹对我方（飞机 + 反舰导弹）的拦截率削减比例（0~1）。0.6 = 拦截率乘以 0.4。");
		AntiShipMissChance = ((BaseUnityPlugin)this).Config.Bind<float>("Missile", "AntiShipMissChance", 0.6f, "反舰导弹进入 AntiShipBiasStartDistance 后的脱靶概率（0~1）。0.6 = 60% 的来袭反舰导弹被强制脱靶。");
		AntiShipBiasStartDistance = ((BaseUnityPlugin)this).Config.Bind<float>("Missile", "AntiShipBiasStartDistance", 20000f, "反舰导弹进入此距离后开始掷骰 + 施加偏置（米）。");
		AntiShipBiasDistance = ((BaseUnityPlugin)this).Config.Bind<float>("Missile", "AntiShipBiasDistance", 300f, "触发脱靶后，假目标距真目标的侧向偏移（米）。大于船半宽即可保证脱靶。");
		_harmony = new Harmony("yourname.ewtweaks");
		_harmony.PatchAll();
		Log.LogInfo((object)"Electronic Warfare Tweaks loaded.");
	}

	private void OnDestroy()
	{
		Harmony harmony = _harmony;
		if (harmony != null)
		{
			harmony.UnpatchSelf();
		}
	}

	public static HashSet<string> GetEwPartIdSet()
	{
		string text = EwPartIds.Value ?? string.Empty;
		if (_ewSet != null && text == _ewRaw)
		{
			return _ewSet;
		}
		HashSet<string> hashSet = new HashSet<string>();
		string[] array = text.Split(new char[1] { ',' });
		foreach (string text2 in array)
		{
			string text3 = text2.Trim();
			if (text3.Length > 0)
			{
				hashSet.Add(text3);
			}
		}
		_ewSet = hashSet;
		_ewRaw = text;
		return hashSet;
	}

	public static Dictionary<string, float> GetProbeOverrides()
	{
		string text = ProbeAccuracyOverrides.Value ?? string.Empty;
		if (_probeMap != null && text == _probeRaw)
		{
			return _probeMap;
		}
		Dictionary<string, float> dictionary = new Dictionary<string, float>();
		string[] array = text.Split(new char[1] { ',' });
		foreach (string text2 in array)
		{
			string text3 = text2.Trim();
			if (text3.Length == 0)
			{
				continue;
			}
			int num = text3.IndexOf(':');
			if (num > 0)
			{
				string text4 = text3.Substring(0, num).Trim();
				string s = text3.Substring(num + 1).Trim();
				if (text4.Length > 0 && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
				{
					dictionary[text4] = result;
				}
			}
		}
		_probeMap = dictionary;
		_probeRaw = text;
		return dictionary;
	}
}
