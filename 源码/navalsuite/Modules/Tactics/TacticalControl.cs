using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using ZigRTS;
using NavalSuite.Modules.Wingman;

namespace NavalSuite.Modules.Tactics
{
    /// <summary>
    /// 战术视角（RTS，按 T 进入）下用 F1~F4 接管最多 4 艘友舰：
    ///  · 鼠标指向友舰 / 左键选中友舰后按 F1~F4 绑定并接管；
    ///  · 接管后该舰脱离僚机编队同步（飞机跟随也一起停），可像自己的船一样右键移动；
    ///  · 底边原中队栏临时切换成这艘友舰的中队，数字键 1~0 照原版逻辑选/起飞它的中队；
    ///  · 再按同一 F 键交还玩家自己的舰，底栏恢复原样；
    ///  · 底栏右侧新增一列 F1~F4 舰船图标；世界图标（UI_TacImage）上给这些舰/它们的中队打 F 标号。
    /// 全部复用原版 UI，不新建面板。
    /// </summary>
    public sealed class TacticalControl : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name { get { return "战术视角 F1~F4 接管友舰"; } }
        /// <summary>模块加载顺序。</summary>
        public int Order { get { return 85; } }

        private static readonly Ship_Manager[] Slots = new Ship_Manager[4];
        private static Ship_Manager _active;
        private static int _activeSlot = -1;

        private static RtsCommandManager _subscribedManager;
        private static readonly GameObject[] _iconObjects = new GameObject[4];
        private static readonly Text[] _iconIndex = new Text[4];
        private static readonly Text[] _iconName = new Text[4];
        private static int _lastIconFrame = int.MinValue;
        private static bool _loadLogged;

        /// <summary>初始化战术接管并输出提示。</summary>
        public void Initialize()
        {
            // 兜底：如果游戏侧 DLL 不是最新（Game.cs 默认值仍是 10），插件也把中队上限抬到 20。
            if (Game.MaximumSquadronCount < 20) Game.MaximumSquadronCount = 20;
            if (!_loadLogged)
            {
                _loadLogged = true;
                if (Suite.Log != null)
                    Suite.Log.LogInfo("[战术] 已加载：战术视角按 F1~F4 接管友舰（最多 4 艘），数字键 1~0 控制该舰中队，再按同一 F 键交还玩家舰");
            }
        }

        /// <summary>重载时清空战术接管状态。</summary>
        public void OnReload()
        {
            ClearAll(true);
        }

        /// <summary>当前是否处于战术视角（RTS）。</summary>
        internal static bool RtsActive()
        {
            Camera_Tactics camera = Camera_Tactics.Instance;
            return camera != null && camera.rtsEnabled;
        }
        /// <summary>这艘友舰当前是否由玩家在战术视角里接管（僚机拦截/同步要放行）。</summary>
        internal static bool IsPlayerControlled(Ship_Manager ship)
        {
            return ship != null && ship == _active;
        }

        /// <summary>公开的友舰判定。</summary>
        internal static bool IsAllyShipPublic(Ship_Manager ship)
        {
            return IsAllyShip(ship);
        }

        /// <summary>选择一艘友舰并接管。</summary>
        internal static void SelectAllyShip(Ship_Manager ship)
        {
            if (!IsAllyShip(ship)) return;
            int slot = IndexOf(ship);
            if (slot < 0) slot = FirstFreeSlot();
            if (slot >= 0) Slots[slot] = ship;
            Activate(ship, slot);
        }

        /// <summary>处理战术视角的接管与交还。</summary>
        public static void Tick()
        {
            Camera_Tactics camera = Camera_Tactics.Instance;
            if (camera == null)
            {
                if (_active != null) ClearAll(false);
                return;
            }
            if (!camera.rtsEnabled) return;

            try { EnsureSubscribed(); }
            catch (Exception ex) { Warn("订阅 RTS 单位注册失败: " + ex.Message); }

            for (int i = 0; i < 4; i++)
            {
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.F1 + i))) HandleSlotKey(i);
            }

            if (Time.frameCount - _lastIconFrame >= 15)
            {
                _lastIconFrame = Time.frameCount;
                RefreshIcons();
                TagTacImages();
                SyncRetargetedPanelSquadrons();
            }
        }

        /// <summary>
        /// 底栏被切换到友舰（或切回自己的舰）后，原版 Squadron.InitializeSquadron 只在
        /// `owner.IsPlayer` 时才回写底栏（Squadron.cs:721-724），友舰的中队起飞时不会更新按钮；
        /// 反过来切换舰船时也可能残留上一艘舰的“已起飞”状态。这里每 15 帧校正一次。
        /// </summary>
        private static void SyncRetargetedPanelSquadrons()
        {
            UI_RTSCommandPanel panel = UI_RTSCommandPanel.Instance;
            if (panel == null || panel.unitButtons == null) return;
            Ship_Manager shown = panel.playerShip;
            if (shown == null || shown.squads == null) return;

            int count = Mathf.Min(panel.unitButtons.Length, Mathf.Min(20, shown.squads.Length));
            for (int i = 0; i < count; i++)
            {
                UI_RTSUnitImage image = panel.unitButtons[i];
                if (image == null) continue;
                Squadron airborne = FindSquadron(shown, shown.squads[i].id);
                if (airborne == null)
                {
                    if (image.SquadSortied || image.squadron != null) ResetSortiedState(image);
                    continue;
                }
                if (image.SquadSortied)
                {
                    RtsUnit_Squadron shownUnit = image.Unit as RtsUnit_Squadron;
                    if (shownUnit != null && shownUnit.Squadron == airborne) continue;
                    ResetSortiedState(image);
                }
                MarkSortied(image, airborne);
            }
        }

        private static readonly System.Reflection.MethodInfo OnSquadronDestroyedMethod =
            typeof(UI_RTSUnitImage).GetMethod("OnSquadronDestroyed",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>清掉按钮上的“已起飞”状态（原版 OnSquadronDestroyed 是私有方法，用反射调用）。</summary>
        private static void ResetSortiedState(UI_RTSUnitImage image)
        {
            if (image == null) return;
            try
            {
                if (OnSquadronDestroyedMethod != null) OnSquadronDestroyedMethod.Invoke(image, null);
                image.squadron = null;
                image.readyToDeploy = false;
                image.ResetRTSUnitImage();
            }
            catch (Exception ex) { Warn("重置中队按钮状态失败: " + ex.Message); }
        }

        /// <summary>
        /// 标记按钮“已起飞”。原版 OnSquadronSortied 会把 squadron.moveTarget 改成代理按钮的
        /// 记忆点（切换舰船后这个值没有意义），也会强制选中该中队，这里保存并还原这两项。
        /// </summary>
        private static void MarkSortied(UI_RTSUnitImage image, Squadron airborne)
        {
            try
            {
                Vector3 savedTarget = airborne.moveTarget;
                RtsUnit_Squadron unit = airborne.GetComponent<RtsUnit_Squadron>();
                bool wasSelected = unit != null && unit.IsSelected;
                image.OnSquadronSortied(airborne);
                airborne.moveTarget = savedTarget;
                if (unit != null && !wasSelected)
                {
                    RtsCommandManager manager = RtsCommandManager.Instance;
                    if (manager != null) manager.SetUnitSelected(unit, false, false);
                }
            }
            catch (Exception ex) { Warn("同步中队按钮状态失败: " + ex.Message); }
        }

        private static Squadron FindSquadron(Ship_Manager ship, int squadId)
        {
            if (ship == null || ship.squadronList == null) return null;
            for (int i = 0; i < ship.squadronList.Count; i++)
            {
                Squadron squadron = ship.squadronList[i];
                if (squadron != null && squadron.squadId == squadId) return squadron;
            }
            return null;
        }

        private static void HandleSlotKey(int slot)
        {
            Ship_Manager ship = Slots[slot];
            if (ship != null && !ship.isAlive) { Slots[slot] = null; ship = null; }

            if (ship == null)
            {
                Ship_Manager candidate = PickCandidate();
                if (candidate == null)
                {
                    Message("F" + (slot + 1) + "：把鼠标指向一艘友舰（或左键选中它）再按 F" + (slot + 1) + " 绑定");
                    return;
                }
                Slots[slot] = candidate;
                ship = candidate;
            }

            if (_active == ship)
            {
                RestorePlayerShip();
                return;
            }
            Activate(ship, slot);
        }

        private static Ship_Manager PickCandidate()
        {
            RtsCommandManager manager = RtsCommandManager.Instance;
            if (manager == null) return null;

            foreach (RtsUnit unit in manager.HoveredUnits)
            {
                Ship_Manager ship = ShipOf(unit);
                if (IsAllyShip(ship)) return ship;
            }
            foreach (RtsUnit unit in manager.SelectedUnits)
            {
                Ship_Manager ship = ShipOf(unit);
                if (IsAllyShip(ship)) return ship;
            }
            return null;
        }

        private static Ship_Manager ShipOf(RtsUnit unit)
        {
            if (unit == null) return null;
            RtsUnit_Ship shipUnit = unit as RtsUnit_Ship;
            if (shipUnit != null) return shipUnit.Ship;
            RtsUnit_Squadron squadronUnit = unit as RtsUnit_Squadron;
            if (squadronUnit != null && squadronUnit.Squadron != null)
                return squadronUnit.Squadron.owner as Ship_Manager;
            return null;
        }

        private static bool IsAllyShip(Ship_Manager ship)
        {
            if (ship == null || ship.gameObject == null || !ship.isAlive) return false;
            if (ship.IsPlayer) return false;
            RunTime_Manager runtime = RunTime_Manager.instance;
            if (runtime == null) return false;
            return ship.team == runtime.GetPlayerTeam();
        }

        private static int _playerTeamCache = -1;
        private static int _playerTeamFrame = int.MinValue;

        /// <summary>玩家所在队伍。优先用自己的舰（联机下也最可靠），退回运行时 GetPlayerTeam，再退回 -1。</summary>
        internal static int PlayerTeamSafe()
        {
            if (_playerTeamFrame == Time.frameCount) return _playerTeamCache;
            Ship_Manager player = WingmanManager.PlayerShip;
            if (player == null || player.gameObject == null || !player.isAlive) player = FindPlayerShip();
            int team = -1;
            if (player != null)
            {
                team = player.team;
            }
            else
            {
                RunTime_Manager runtime = RunTime_Manager.instance;
                if (runtime != null)
                {
                    try { team = runtime.GetPlayerTeam(); }
                    catch (Exception) { }
                }
            }
            _playerTeamCache = team;
            _playerTeamFrame = Time.frameCount;
            return team;
        }

        /// <summary>
        /// 战术视角下右键友舰：让选中集合里属于这艘舰的中队全部返航降落。
        /// 原版 RtsCommandManager.OnClickUnit 的右键分支要求 clickingUnit.OwnedByPlayer，
        /// 而友舰（RtsUnit_Ship.OwnedByPlayer）恒为 false，所以放行到原版什么也不会发生。
        /// </summary>
        internal static void ReturnSelectedSquadronsTo(Ship_Manager ship)
        {
            if (ship == null) return;
            RtsCommandManager manager = RtsCommandManager.Instance;
            if (manager == null) return;
            bool clearQueue = manager.ClearCommandQueue;
            int count = 0;
            List<RtsUnit> selected = new List<RtsUnit>(manager.SelectedUnits);
            for (int i = 0; i < selected.Count; i++)
            {
                RtsUnit_Squadron squadronUnit = selected[i] as RtsUnit_Squadron;
                if (squadronUnit == null || squadronUnit.Squadron == null) continue;
                if ((squadronUnit.Squadron.owner as Ship_Manager) != ship) continue;
                try
                {
                    if (clearQueue) ((ICmdHandler)squadronUnit).ClearCommandQueue();
                    ((IRTBHandler)squadronUnit).RTB();
                    count++;
                }
                catch (Exception ex) { Warn("命令中队返航失败: " + ex.Message); }
            }

            if (count > 0)
            {
                Message("已命令 " + count + " 个中队返航降落到 " + ship.name);
            }
            else
            {
                Message("右键 " + ship.name + "：选中的中队里没有属于这艘舰的（先框选它的舰载机中队）");
            }
        }

        private static void Activate(Ship_Manager ship, int slot)
        {
            if (ship == null) return;
            Detach(ship);
            _active = ship;
            _activeSlot = slot;

            RtsCommandManager manager = RtsCommandManager.Instance;
            if (manager != null)
            {
                List<RtsUnit> previous = new List<RtsUnit>(manager.SelectedUnits);
                for (int i = 0; i < previous.Count; i++)
                {
                    if (previous[i] != null) manager.SetUnitSelected(previous[i], false, false);
                }
                RtsUnit_Ship unit = ship.GetComponent<RtsUnit_Ship>();
                if (unit != null)
                {
                    manager.SetUnitSelected(unit, true, false);
                    Camera_Tactics camera = Camera_Tactics.Instance;
                    if (camera != null) camera.Focus(unit);
                }
            }

            RetargetPanel(ship);
            RefreshIcons();

            string label = slot >= 0 ? ("F" + (slot + 1)) : "临时";
            Message(label + " 接管：" + ship.name + "（数字键 1~0 控制该舰中队；再按同一 F 键交还）");
        }

        /// <summary>解除这艘友舰的编队跟随/飞机跟随，让玩家的指令不被僚机逻辑覆盖。</summary>
        internal static void Detach(Ship_Manager ship)
        {
            if (ship == null) return;
            try
            {
                WingmanData data = WingmanManager.GetWingman(ship);
                if (data != null) data.Detached = true;
            }
            catch (Exception ex) { Warn("解除编队跟随失败: " + ex.Message); }

            try
            {
                if (ship.autoPilot) ship.ToggleAutoPilot(false, false);
            }
            catch (Exception ex) { Warn("关闭自动驾驶失败: " + ex.Message); }

            try
            {
                if (ship.squadronList != null)
                {
                    for (int i = 0; i < ship.squadronList.Count; i++)
                    {
                        Squadron squadron = ship.squadronList[i];
                        if (squadron != null && squadron.followSquadron != null) squadron.SetStatusToIdle();
                    }
                }
            }
            catch (Exception ex) { Warn("解除飞机跟随失败: " + ex.Message); }
        }

        private static void RestorePlayerShip()
        {
            Ship_Manager player = WingmanManager.PlayerShip;
            if (player == null) player = FindPlayerShip();

            _active = null;
            _activeSlot = -1;

            RtsCommandManager manager = RtsCommandManager.Instance;
            if (manager != null)
            {
                List<RtsUnit> previous = new List<RtsUnit>(manager.SelectedUnits);
                for (int i = 0; i < previous.Count; i++)
                {
                    if (previous[i] != null) manager.SetUnitSelected(previous[i], false, false);
                }
            }

            if (player != null)
            {
                RetargetPanel(player);
                if (manager != null)
                {
                    RtsUnit_Ship unit = player.GetComponent<RtsUnit_Ship>();
                    if (unit != null)
                    {
                        manager.SetUnitSelected(unit, true, false);
                        Camera_Tactics camera = Camera_Tactics.Instance;
                        if (camera != null) camera.Focus(unit);
                    }
                }
            }
            RefreshIcons();
            Message("已交还玩家舰，底栏恢复原样");
        }

        private static Ship_Manager FindPlayerShip()
        {
            RunTime_Manager runtime = RunTime_Manager.instance;
            if (runtime == null || runtime.ships == null) return null;
            for (int i = 0; i < runtime.ships.Count; i++)
            {
                Ship_Manager ship = runtime.ships[i];
                if (ship != null && ship.isAlive && ship.IsPlayer) return ship;
            }
            return null;
        }

        private static void RetargetPanel(Ship_Manager ship)
        {
            try
            {
                UI_RTSCommandPanel panel = UI_RTSCommandPanel.Instance;
                if (panel != null && ship != null) panel.InitializeRTSCommandPanel(ship);
            }
            catch (Exception ex) { Warn("切换底边中队栏失败: " + ex.Message); }
        }

        // ---------------- 底边 F1~F4 舰船图标列 ----------------

        private static void RefreshIcons()
        {
            UI_RTSCommandPanel panel = UI_RTSCommandPanel.Instance;
            if (panel == null || panel.unitButtons == null || panel.unitButtons.Length < 11) return;
            // 底栏扩容后（NavalSuite 中队上限 20）自舰按钮移到倒数第二个位置；
            // 没扩容（原版 12 个按钮）时自舰仍是下标 10。
            int templateIndex = panel.unitButtons.Length >= 22
                ? panel.unitButtons.Length - 2
                : Mathf.Min(10, panel.unitButtons.Length - 1);
            UI_RTSUnitImage template = panel.unitButtons[templateIndex];
            if (template == null) return;

            for (int i = 0; i < 4; i++)
            {
                Ship_Manager ship = Slots[i];
                bool bound = ship != null && ship.isAlive;
                GameObject icon = _iconObjects[i];

                if (icon == null)
                {
                    if (!bound) continue;
                    icon = CreateIcon(template, i);
                    if (icon == null) continue;
                    _iconObjects[i] = icon;
                }
                icon.SetActive(bound);
                if (!bound) continue;

                if (_iconIndex[i] != null) _iconIndex[i].text = "F" + (i + 1);
                if (_iconName[i] != null) _iconName[i].text = ship.name;
            }
        }

        private static GameObject CreateIcon(UI_RTSUnitImage template, int slot)
        {
            try
            {
                GameObject icon = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                icon.name = "NavalSuiteTacticalF" + (slot + 1);

                SquadCommandProxy proxy = icon.GetComponent<SquadCommandProxy>();
                if (proxy != null) proxy.enabled = false;

                UI_RTSUnitImage image = icon.GetComponent<UI_RTSUnitImage>();
                if (image != null)
                {
                    image.enabled = false;
                    if (image.emptyMask != null) image.emptyMask.SetActive(true);
                    _iconIndex[slot] = image.indexText;
                    _iconName[slot] = image.nameText;
                    if (image.indexText != null) image.indexText.gameObject.SetActive(true);
                    if (image.nameText != null) image.nameText.gameObject.SetActive(true);
                }

                RectTransform rect = icon.GetComponent<RectTransform>();
                RectTransform source = template.GetComponent<RectTransform>();
                if (rect != null && source != null)
                {
                    rect.anchorMin = source.anchorMin;
                    rect.anchorMax = source.anchorMax;
                    rect.pivot = source.pivot;
                    rect.sizeDelta = source.sizeDelta;
                    rect.localScale = source.localScale;
                    float rowHeight = source.sizeDelta.y;
                    if (rowHeight < 10f) rowHeight = source.rect.height;
                    if (rowHeight < 10f) rowHeight = 64f;
                    float step = rowHeight + 4f;
                    rect.anchoredPosition = source.anchoredPosition + new Vector2(0f, step * (slot + 1));
                }

                Button button = icon.GetComponentInChildren<Button>(true);
                if (button != null)
                {
                    int index = slot;
                    button.onClick = new Button.ButtonClickedEvent();
                    button.onClick.AddListener(delegate { OnIconClicked(index); });
                }

                icon.SetActive(true);
                return icon;
            }
            catch (Exception ex)
            {
                Warn("创建底边 F 图标失败: " + ex.Message);
                return null;
            }
        }

        private static void OnIconClicked(int slot)
        {
            Ship_Manager ship = Slots[slot];
            if (ship == null || !ship.isAlive) { Slots[slot] = null; return; }
            if (_active == ship) { RestorePlayerShip(); return; }
            Activate(ship, slot);
        }

        // ---------------- 世界图标（UI_TacImage）F 标号 ----------------

        private static void EnsureSubscribed()
        {
            RtsCommandManager manager = RtsCommandManager.Instance;
            if (manager == null || manager == _subscribedManager) return;
            _subscribedManager = manager;
            if (manager.OnUnitRegisterEvent != null) manager.OnUnitRegisterEvent.AddListener(OnUnitRegistered);
        }

        private static void OnUnitRegistered(RtsUnit unit)
        {
            try { TagUnit(unit); }
            catch (Exception ex) { Warn("标记世界图标失败: " + ex.Message); }
        }

        private static void TagTacImages()
        {
            try
            {
                UI_TacImageManager manager = UI_TacImageManager.Instance;
                if (manager == null) return;
                foreach (UI_TacImage image in manager.TacImages)
                {
                    if (image != null && image.owner != null) TagUnit(image.owner);
                }
            }
            catch (Exception ex) { Warn("刷新世界图标失败: " + ex.Message); }
        }

        private static void TagUnit(RtsUnit unit)
        {
            UI_TacImageManager manager = UI_TacImageManager.Instance;
            if (manager == null || unit == null) return;

            UI_TacImage image = null;
            foreach (UI_TacImage candidate in manager.TacImages)
            {
                if (candidate != null && candidate.owner == unit) { image = candidate; break; }
            }
            if (image == null) return;

            int slot = SlotOf(unit);
            if (slot < 0) return;

            if (unit.Type == UnitType.Ship)
            {
                if (image.nameText != null)
                {
                    image.nameText.gameObject.SetActive(true);
                    image.nameText.text = "F" + (slot + 1);
                }
            }
            else if (unit.Type == UnitType.Squadron && image.teamText != null && image.teamImage != null)
            {
                image.teamImage.SetActive(true);
                image.teamText.text = "F" + (slot + 1);
            }
        }

        private static int SlotOf(RtsUnit unit)
        {
            Ship_Manager ship = ShipOf(unit);
            return IndexOf(ship);
        }

        private static int IndexOf(Ship_Manager ship)
        {
            if (ship == null) return -1;
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i] == ship) return i;
            }
            return -1;
        }

        private static int FirstFreeSlot()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i] == null || !Slots[i].isAlive) { Slots[i] = null; return i; }
            }
            return -1;
        }

        private static void ClearAll(bool destroyIcons)
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                Slots[i] = null;
                if (destroyIcons && _iconObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(_iconObjects[i]);
                    _iconObjects[i] = null;
                    _iconIndex[i] = null;
                    _iconName[i] = null;
                }
            }
            _active = null;
            _activeSlot = -1;
        }

        private static void Message(string text)
        {
            try
            {
                if (UI_MessageBroadcast.instance != null)
                    UI_MessageBroadcast.instance.BroadcastConsoleMessage("[战术] " + text);
                else Warn(text);
            }
            catch (Exception ex) { Warn(text + "（提示输出失败: " + ex.Message + "）"); }
        }

        private static void Warn(string text)
        {
            if (Suite.Log != null) Suite.Log.LogWarning("[战术] " + text);
        }
    }
}
