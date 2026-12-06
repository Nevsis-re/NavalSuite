using UnityEngine;

namespace NavalWingmanCommander
{
    /// <summary>僚机指挥面板的按键开关与绘制。</summary>
    public class CommandUI : MonoBehaviour
    {
        private bool _visible;
        private Rect _rect = new Rect(30, 200, 420, 540);
        private bool _loggedFirstUpdate;

        private void Update()
        {
            if (!_loggedFirstUpdate)
            {
                Plugin.Log.LogInfo("[Wingman-UI] CommandUI.Update first tick");
                _loggedFirstUpdate = true;
            }

            if (Input.GetKeyDown(Plugin.PanelKey.Value))
            {
                _visible = !_visible;
                Plugin.Log.LogInfo($"[Wingman-UI] panel toggled: {_visible}");
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;
            _rect = GUILayout.Window(190019, _rect, DrawWindow, "僚机指挥 [F9]");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            GUILayout.Label($"玩家: {WingmanManager.PlayerShip?.name ?? "(未识别)"}");
            GUILayout.Label($"僚机数: {WingmanManager.Wingmen.Count}");
            GUILayout.Label($"锁定目标: {WingmanManager.PlayerShip?.lockShip?.name ?? "(无)"}");
            GUILayout.Space(6);

            GUILayout.Label("── 操作 ──");
            GUILayout.Label("主炮：僚机 AI 自动瞄准并开火，打你锁定的目标");
            GUILayout.Label("导弹：从导弹面板点击僚机按钮");
            GUILayout.Space(8);

            GUILayout.Label("── 开关 ──");
            WingmanManager.FormationFollow    = GUILayout.Toggle(WingmanManager.FormationFollow,    "编队跟随");
            WingmanManager.SyncAAState        = GUILayout.Toggle(WingmanManager.SyncAAState,        "同步防空模式");
            WingmanManager.SyncWeaponSwitches = GUILayout.Toggle(WingmanManager.SyncWeaponSwitches, "同步反导/反机开关");
            GUILayout.Space(10);

            GUILayout.Label("── 僚机 ──");
            foreach (var w in WingmanManager.Wingmen)
            {
                if (w?.Ship == null) continue;
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.BeginHorizontal();
                w.Enabled = GUILayout.Toggle(w.Enabled, "", GUILayout.Width(20));
                GUILayout.Label(w.Ship.name);
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("方位", GUILayout.Width(30));
                w.BearingDeg = GUILayout.HorizontalSlider(w.BearingDeg, -180f, 180f);
                GUILayout.Label($"{w.BearingDeg,5:F0}°", GUILayout.Width(50));
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("距离", GUILayout.Width(30));
                w.Distance = GUILayout.HorizontalSlider(w.Distance, 200f, 5000f);
                GUILayout.Label($"{w.Distance,5:F0}m", GUILayout.Width(50));
                GUILayout.EndHorizontal();

                GUILayout.Label(w.Arrived ? "状态: 已就位" : "状态: 航行中");
                GUILayout.EndVertical();
            }

            GUILayout.Space(8);
            if (GUILayout.Button("关闭面板")) _visible = false;
            GUILayout.EndVertical();
            GUI.DragWindow();
        }
    }
}