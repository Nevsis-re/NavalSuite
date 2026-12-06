using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FarEngagement.UI;

public class EdgeIndicatorBehaviour : MonoBehaviour
{
	private GUIStyle _labelStyle;

	private GUIStyle _diagStyle;

	private Texture2D _bgTex;

	private int _lastFontSize = -1;

	private Camera _cachedCam;

	private float _lastCamRefresh = -1f;

	private float _lastDiagLog = -1f;

	private static FieldInfo _rtsField;

	private static PropertyInfo _instProp;

	private static bool _rtsResolved;

	private static readonly Color OnScreenColor = new Color(1f, 0.45f, 0.45f, 0.85f);

	private static readonly Color OffScreenColor = new Color(1f, 0.15f, 0.15f, 0.7f);

	private void Awake()
	{
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		_bgTex = MakeSolidTex(new Color(0f, 0f, 0f, 0.65f));
	}

	private void OnGUI()
	{
		if (Event.current == null || Event.current.type != EventType.Repaint)
		{
			return;
		}
		if (Time.unscaledTime - _lastDiagLog > 1f)
		{
			_lastDiagLog = Time.unscaledTime;
			DiagLog();
		}
		if (EdgeIndicatorConfig.DiagnosticOverlay.Value)
		{
			DrawDiagOverlay();
		}
		if (!EdgeIndicatorConfig.Enabled.Value)
		{
			return;
		}
		bool flag = Game.IsBattleScene();
		bool flag2 = Battle_Manager.Instance != null;
		Camera activeCamera = GetActiveCamera();
		if (flag2 && Battle_Manager.Instance.Enemies != null)
		{
			_ = Battle_Manager.Instance.Enemies.Count;
		}
		if (!flag || !flag2 || activeCamera == null || (EdgeIndicatorConfig.ShowInRtsOnly.Value && !IsRtsEnabledReflect()))
		{
			return;
		}
		List<Ship_Manager> enemies = Battle_Manager.Instance.Enemies;
		if (enemies == null)
		{
			return;
		}
		EnsureStyle();
		float value = EdgeIndicatorConfig.MaxDistance.Value;
		float value2 = EdgeIndicatorConfig.EdgeMargin.Value;
		float value3 = EdgeIndicatorConfig.BottomMarginExtra.Value;
		float value4 = EdgeIndicatorConfig.IconSize.Value;
		bool value5 = EdgeIndicatorConfig.ShowOnScreen.Value;
		Vector2 vector = new Vector2((float)Screen.width * 0.5f, (float)Screen.height * 0.5f);
		Color color = GUI.color;
		for (int i = 0; i < enemies.Count; i++)
		{
			Ship_Manager ship_Manager = enemies[i];
			if (ship_Manager == null || !ship_Manager.isAlive)
			{
				continue;
			}
			Vector3 position = ship_Manager.transform.position;
			float num = Vector3.Distance(activeCamera.transform.position, position);
			if (num > value)
			{
				continue;
			}
			Vector3 vector2 = activeCamera.WorldToScreenPoint(position);
			bool num2 = !activeCamera.orthographic && vector2.z < 0f;
			Vector2 vector3 = new Vector2(vector2.x, (float)Screen.height - vector2.y);
			if (num2)
			{
				vector3.x = (float)Screen.width - vector3.x;
				vector3.y = (float)Screen.height - vector3.y;
			}
			bool flag3 = !num2 && vector2.x >= 0f && vector2.x <= (float)Screen.width && vector2.y >= 0f && vector2.y <= (float)Screen.height;
			if (flag3 && !value5)
			{
				continue;
			}
			Vector2 vector4;
			if (flag3)
			{
				vector4 = vector3;
			}
			else
			{
				Vector2 vector5 = vector3 - vector;
				if (vector5.sqrMagnitude < 0.0001f)
				{
					vector5 = Vector2.up;
				}
				float num3 = (float)Screen.width * 0.5f - value2;
				float num4 = (float)Screen.height * 0.5f - value2 - value3 * 0.5f;
				float a = ((Mathf.Abs(vector5.x) > 0.0001f) ? (num3 / Mathf.Abs(vector5.x)) : float.PositiveInfinity);
				float b = ((Mathf.Abs(vector5.y) > 0.0001f) ? (num4 / Mathf.Abs(vector5.y)) : float.PositiveInfinity);
				float num5 = Mathf.Min(a, b);
				vector4 = vector + vector5 * num5;
				if (vector5.y > 0f)
				{
					vector4.y -= value3 * 0.5f;
				}
			}
			GUI.color = (flag3 ? OnScreenColor : OffScreenColor);
			GUI.DrawTexture(new Rect(vector4.x - value4 * 0.5f, vector4.y - value4 * 0.5f, value4, value4), Texture2D.whiteTexture);
			GUI.color = Color.white;
			GUIContent content = new GUIContent($"{ShortName(ship_Manager)}\n{num / 1000f:F1}km");
			Vector2 vector6 = _labelStyle.CalcSize(content);
			float num6 = vector4.y + value4 * 0.5f + 2f;
			if (num6 + vector6.y > (float)Screen.height - 4f)
			{
				num6 = vector4.y - value4 * 0.5f - vector6.y - 2f;
			}
			GUI.Label(new Rect(vector4.x - vector6.x * 0.5f, num6, vector6.x, vector6.y), content, _labelStyle);
		}
		GUI.color = color;
	}

	private static bool IsRtsEnabledReflect()
	{
		if (!_rtsResolved)
		{
			_rtsResolved = true;
			Type type = AccessTools.TypeByName("Camera_Tactics");
			if (type != null)
			{
				_instProp = type.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
				_rtsField = type.GetField("rtsEnabled", BindingFlags.Instance | BindingFlags.Public);
				if (_rtsField == null)
				{
					_rtsField = type.GetField("RTSenabled", BindingFlags.IgnoreCase | BindingFlags.Instance | BindingFlags.Public);
				}
			}
		}
		if (_instProp == null || _rtsField == null)
		{
			return true;
		}
		try
		{
			object value = _instProp.GetValue(null);
			if (value == null)
			{
				return true;
			}
			return (bool)_rtsField.GetValue(value);
		}
		catch
		{
			return true;
		}
	}

	private void DiagLog()
	{
		if (EdgeIndicatorConfig.Enabled.Value)
		{
			Battle_Manager instance = Battle_Manager.Instance;
			Camera activeCamera = GetActiveCamera();
			Plugin.Log.LogInfo((object)("[FarEngagement][Diag] " + $"enabled={EdgeIndicatorConfig.Enabled.Value} " + $"battleScene={Game.IsBattleScene()} " + $"bm={instance != null} " + $"enemies={instance?.Enemies?.Count ?? (-1)} " + $"allies={instance?.Allies?.Count ?? (-1)} " + "cam=" + (activeCamera ? activeCamera.name : "NULL") + " " + $"rts={IsRtsEnabledReflect()} " + $"showRtsOnly={EdgeIndicatorConfig.ShowInRtsOnly.Value} " + $"maxDist={EdgeIndicatorConfig.MaxDistance.Value:F0}"));
		}
	}

	private void DrawDiagOverlay()
	{
		if (_diagStyle == null)
		{
			_diagStyle = new GUIStyle(GUI.skin.label)
			{
				fontSize = 12,
				alignment = TextAnchor.UpperLeft,
				fontStyle = FontStyle.Normal,
				padding = new RectOffset(6, 6, 4, 4)
			};
			_diagStyle.normal.textColor = Color.white;
			_diagStyle.normal.background = _bgTex;
		}
		Battle_Manager instance = Battle_Manager.Instance;
		Camera activeCamera = GetActiveCamera();
		string text = "[FarEngagement] " + $"Enemy={instance?.Enemies?.Count ?? (-1)} " + $"Ally={instance?.Allies?.Count ?? (-1)} " + "Cam=" + (activeCamera ? activeCamera.name : "NULL") + " " + $"RTS={IsRtsEnabledReflect()} " + $"ShowRtsOnly={EdgeIndicatorConfig.ShowInRtsOnly.Value}";
		Vector2 vector = _diagStyle.CalcSize(new GUIContent(text));
		GUI.Label(new Rect(6f, 6f, vector.x + 6f, vector.y + 4f), text, _diagStyle);
	}

	private Camera GetActiveCamera()
	{
		if (_cachedCam != null && _cachedCam.enabled && _cachedCam.gameObject.activeInHierarchy && Time.unscaledTime - _lastCamRefresh < 0.5f)
		{
			return _cachedCam;
		}
		_cachedCam = PickCamera();
		_lastCamRefresh = Time.unscaledTime;
		return _cachedCam;
	}

	private static Camera PickCamera()
	{
		Camera main = Camera.main;
		if (main != null && main.enabled && main.gameObject.activeInHierarchy)
		{
			return main;
		}
		Camera_Battle instance = Camera_Battle.Instance;
		if (instance != null)
		{
			Camera camera = AccessTools.Field(typeof(Camera_Battle), "mainCam")?.GetValue(instance) as Camera;
			if (camera != null && camera.enabled && camera.gameObject.activeInHierarchy)
			{
				return camera;
			}
		}
		Camera result = null;
		float num = float.MinValue;
		Camera[] allCameras = Camera.allCameras;
		foreach (Camera camera2 in allCameras)
		{
			if (!(camera2 == null) && camera2.enabled && camera2.depth > num)
			{
				num = camera2.depth;
				result = camera2;
			}
		}
		return result;
	}

	private void EnsureStyle()
	{
		int value = EdgeIndicatorConfig.FontSize.Value;
		if (_labelStyle == null || _lastFontSize != value)
		{
			_labelStyle = new GUIStyle(GUI.skin.label)
			{
				fontSize = value,
				alignment = TextAnchor.MiddleCenter,
				fontStyle = FontStyle.Bold,
				padding = new RectOffset(4, 4, 2, 2)
			};
			_labelStyle.normal.textColor = Color.white;
			_labelStyle.normal.background = _bgTex;
			_lastFontSize = value;
		}
	}

	private static string ShortName(Ship_Manager ship)
	{
		string text = ship.name;
		if (string.IsNullOrEmpty(text))
		{
			return "敌";
		}
		text = text.Replace("(Clone)", "").Trim();
		if (text.Length > 16)
		{
			text = text.Substring(0, 16) + "…";
		}
		return text;
	}

	private static Texture2D MakeSolidTex(Color c)
	{
		Texture2D texture2D = new Texture2D(1, 1);
		texture2D.SetPixel(0, 0, c);
		texture2D.Apply();
		return texture2D;
	}
}
