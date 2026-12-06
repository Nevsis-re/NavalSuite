using System;
using UnityEngine;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>僚机指挥面板（原 CommandUI）：按键开关，逐个僚机调方位/距离。</summary>
    public sealed class WingmanCommandUI : MonoBehaviour
    {
        private bool _visible;
        private Rect _windowRect = new Rect(30f, 200f, 430f, 560f);
        private Vector2 _scroll;

        private void Update()
        {
            if (Input.GetKeyDown(WingmanModule.PanelKey)) _visible = !_visible;
        }

        private void OnGUI()
        {
            if (!_visible) return;

            string title = "僚机指挥 [" + WingmanModule.PanelKey + "]";
            _windowRect = GUILayout.Window(190019, _windowRect, DrawWindow, title);
        }

        private void DrawWindow(int id)
        {
            Ship_Manager player = WingmanManager.PlayerShip;
            GUILayout.Label("玩家：" + (player != null ? player.name : "未找到（等待上船）"));
            GUILayout.Label("僚机数量：" + WingmanManager.Wingmen.Count);

            Ship_Manager playerLock = player != null ? player.lockShip : null;
            GUILayout.Label("锁定目标：" + (playerLock != null && playerLock.isAlive ? playerLock.name : "无"));

            GUILayout.Space(4f);
            GUILayout.Label("—— 操作 ——");
            GUILayout.Label("主炮：僚机 AI 自动瞄准并开火，打你锁定的目标");
            GUILayout.Label("导弹：从导弹面板点击僚机按钮");

            GUILayout.Space(6f);
            GUILayout.Label("—— 同步开关 ——");
            WingmanManager.FormationFollow = GUILayout.Toggle(WingmanManager.FormationFollow, " 编队跟随");
            WingmanManager.SyncAAState = GUILayout.Toggle(WingmanManager.SyncAAState, " 同步防空模式");
            WingmanManager.SyncWeaponSwitches = GUILayout.Toggle(WingmanManager.SyncWeaponSwitches, " 同步反导/反机开关");

            GUILayout.Space(4f);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(300f));
            for (int i = 0; i < WingmanManager.Wingmen.Count; i++)
            {
                WingmanData w = WingmanManager.Wingmen[i];
                if (w == null || w.Ship == null) continue;

                GUILayout.BeginVertical(GUI.skin.box);
                w.Enabled = GUILayout.Toggle(w.Enabled, " " + w.Ship.name);

                GUILayout.Label("方位：" + Mathf.RoundToInt(w.BearingDeg) + "°（负=左舷）");
                w.BearingDeg = GUILayout.HorizontalSlider(w.BearingDeg, -180f, 180f);

                GUILayout.Label("距离：" + Mathf.RoundToInt(w.Distance) + " m");
                w.Distance = GUILayout.HorizontalSlider(w.Distance, 200f, 5000f);

                GUILayout.Label(w.Arrived ? "状态：已就位" : "状态：机动中");
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            if (GUILayout.Button("关闭面板")) _visible = false;

            GUI.DragWindow();
        }
    }
}
