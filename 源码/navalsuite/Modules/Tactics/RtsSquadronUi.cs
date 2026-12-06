using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using ZigRTS;

namespace NavalSuite.Modules.Tactics
{
    /// <summary>
    /// 新版 ACS 的 RTS 指挥面板 20 中队扩容（纯插件：Harmony + 反射，零游戏源码修改）。
    ///
    /// 原版底栏只有 12 个按钮：[0..9] 中队 1~10、[10] 自舰（Tab）、[11] 尾格。
    /// 扩容后的数组布局：[0..9] 中队 1~10、[10..19] 中队 11~20（克隆第一排、摆在其正上方）、
    /// [20] 原自舰按钮、[21] 原尾格。
    /// 这样原版 <c>Squadron.InitializeInternal</c> 里 <c>unitButtons[squadId]</c> 的语义完全不变
    /// （squadId 0..19 仍指向对应中队），自舰按钮挪到数组末尾不影响任何原版按 squadId 取按钮的代码。
    ///
    /// 旧版 ACS 已在游戏源码里实现同一套逻辑（<c>!GameCompat.IsNewEngine == true</c>），
    /// 此时本模块所有补丁直接 return true 让原版方法执行，不做任何事。
    ///
    /// 接线：Core\Suite.cs 的 Update() 里，在 TacticalControl.Tick() 之后调用 RtsSquadronUi.Tick()。
    /// </summary>
    internal static class RtsSquadronUi
    {
        /// <summary>每排按钮数量：1~0 对应本排 10 个中队。</summary>
        private const int RowSize = 10;

        /// <summary>每艘船最多 20 个中队。</summary>
        private const int SquadCount = 20;

        /// <summary>自舰按钮（原版 unitButtons[10]）在扩容后数组里的下标。</summary>
        private const int ShipKeyIndex = 20;

        /// <summary>扩容后按钮总数：20 个中队 + 自舰 + 原版尾格。</summary>
        private const int TotalButtons = SquadCount + 2;

        /// <summary>双击判定窗口（秒），与原版 KeyCodesUpdate 保持一致。</summary>
        private const float DoubleClickTime = 0.5f;

        /// <summary>UI_RTSCommandPanel.playerShipUnit 是私有字段，只能反射读写。</summary>
        private static readonly FieldInfo PlayerShipUnitField = typeof(UI_RTSCommandPanel)
            .GetField("playerShipUnit", BindingFlags.Instance | BindingFlags.NonPublic);

        private static int _lastRepairFrame;
        private static float _lastClickTime;
        private static int _prevKeyIndex = -1;
        private static bool _missingPlayerShipUnitFieldWarned;
        private static bool _expandedLogged;
        private static bool _initLogged;

        /// <summary>扩容后自舰按钮的数组下标（TacticalControl.RefreshIcons 用它当模板）。</summary>
        internal static int ShipIndex => 20;

        /// <summary>
        /// 每帧兜底维护（由 Core\Suite.cs 的 Update 调用）：
        /// - 面板实例晚于补丁创建 / 热重载时，补做按钮扩容；
        /// - 面板打开、父级 LayoutGroup 重排后，把第二排重新对齐到第一排上方；
        /// - 检测到按钮与当前舰船中队不一致（例如原版初始化漏跑）时整体重建一次。
        /// 正常路径下 Awake / InitializeRTSCommandPanel 补丁已经处理完，这里基本空转。
        /// </summary>
        internal static void Tick()
        {
            if (!GameCompat.IsNewEngine) return;
            try
            {
                UI_RTSCommandPanel panel = UI_RTSCommandPanel.Instance;
                if (panel == null) return;

                EnsureExpandedButtons(panel);
                if (panel.unitButtons == null || panel.unitButtons.Length < TotalButtons) return;

                // 不需要每帧做：30 帧一次足够，避免无谓开销。
                if (Time.frameCount - _lastRepairFrame < 30) return;
                _lastRepairFrame = Time.frameCount;

                if (panel.gameObject == null || !panel.gameObject.activeInHierarchy) return;

                RepositionSecondRow(panel);

                Ship_Manager ship = panel.playerShip;
                if (ship != null) RepairIfNeeded(panel, ship);
            }
            catch (Exception ex)
            {
                Warn("Tick 刷新失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 幂等扩容：长度已经是 22 就直接返回。以第一排前 10 个按钮为模板克隆第二排（中队 11~20），
        /// 自舰/尾格按钮挪到数组末尾。
        /// </summary>
        internal static void EnsureExpandedButtons(UI_RTSCommandPanel panel)
        {
            if (panel == null) return;
            UI_RTSUnitImage[] old = panel.unitButtons;
            if (old == null || old.Length >= TotalButtons) return;
            if (old.Length == 0 || old[0] == null) return;

            UI_RTSUnitImage[] expanded = new UI_RTSUnitImage[TotalButtons];
            for (int i = 0; i < RowSize && i < old.Length; i++)
            {
                expanded[i] = old[i];
            }
            for (int i = RowSize; i < SquadCount; i++)
            {
                expanded[i] = CloneButton(old[i - RowSize], i);
            }
            if (old.Length > RowSize) expanded[ShipKeyIndex] = old[RowSize];
            if (old.Length > RowSize + 1) expanded[ShipKeyIndex + 1] = old[RowSize + 1];
            panel.unitButtons = expanded;

            if (!_expandedLogged)
            {
                _expandedLogged = true;
                Info("RTS 指挥面板按钮已扩容: " + old.Length + " -> " + TotalButtons + "（两排 20 中队 + 自舰 + 尾格）");
            }
        }

        private static UI_RTSUnitImage CloneButton(UI_RTSUnitImage source, int slot)
        {
            if (source == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(source.gameObject, source.transform.parent);
            go.name = "NavalSuiteSquadSlot" + slot;
            UI_RTSUnitImage clone = go.GetComponent<UI_RTSUnitImage>();
            if (clone == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }

            RectTransform sourceRect = source.GetComponent<RectTransform>();
            RectTransform rect = go.GetComponent<RectTransform>();
            if (sourceRect != null && rect != null)
            {
                rect.anchorMin = sourceRect.anchorMin;
                rect.anchorMax = sourceRect.anchorMax;
                rect.pivot = sourceRect.pivot;
                rect.sizeDelta = sourceRect.sizeDelta;
                rect.localScale = sourceRect.localScale;
                rect.localRotation = sourceRect.localRotation;
                float rowHeight = sourceRect.sizeDelta.y;
                if (rowHeight < 10f) rowHeight = sourceRect.rect.height;
                if (rowHeight < 10f) rowHeight = 64f;
                rect.anchoredPosition = sourceRect.anchoredPosition + new Vector2(0f, rowHeight + 6f);
            }

            // 不让父级 LayoutGroup 重排克隆按钮，位置由我们手动给。
            LayoutElement layout = go.GetComponent<LayoutElement>();
            if (layout == null) layout = go.AddComponent<LayoutElement>();
            layout.ignoreLayout = true;

            // 克隆出来的是“空按钮”，等 InitializeRTSUnitImage 再填内容。
            clone.squadron = null;
            clone.shipSquad = null;
            clone.readyToDeploy = false;
            if (clone.emptyMask != null) clone.emptyMask.SetActive(true);
            if (clone.indexText != null) clone.indexText.gameObject.SetActive(true);
            go.SetActive(false);
            return clone;
        }

        /// <summary>
        /// 清掉旧监听再重挂。原版 InitializeRTSUnitImage 每次调用都会给 deployBtn.onClick 加 2 个监听，
        /// 同一按钮反复初始化会让点一次起飞触发多次，所以重绑前先清空。
        /// </summary>
        private static void RebindDeployButton(UI_RTSUnitImage image)
        {
            if (image == null || image.deployBtn == null) return;
            image.deployBtn.onClick = new Button.ButtonClickedEvent();
        }

        /// <summary>从舰船当前在空中的中队里找 squadId 对应的那一个（返航/降落完成后会从 squadronList 移除）。</summary>
        private static Squadron FindAirborneSquadron(Ship_Manager ship, int squadId)
        {
            if (ship == null || ship.squadronList == null) return null;
            for (int i = 0; i < ship.squadronList.Count; i++)
            {
                Squadron squadron = ship.squadronList[i];
                if (squadron != null && squadron.squadId == squadId) return squadron;
            }
            return null;
        }

        /// <summary>
        /// 第二排按钮跟随第一排的当前位置重新对齐：Awake 时父级 LayoutGroup 可能还没排完，
        /// 面板每次打开/打开后布局变化时再按第一排的实际位置摆一次，避免两排错位。
        /// </summary>
        private static void RepositionSecondRow(UI_RTSCommandPanel panel)
        {
            if (panel == null) return;
            UI_RTSUnitImage[] buttons = panel.unitButtons;
            if (buttons == null || buttons.Length < SquadCount) return;
            for (int i = RowSize; i < SquadCount; i++)
            {
                UI_RTSUnitImage image = buttons[i];
                UI_RTSUnitImage source = buttons[i - RowSize];
                if (image == null || source == null) continue;
                RectTransform src = source.GetComponent<RectTransform>();
                RectTransform dst = image.GetComponent<RectTransform>();
                if (src == null || dst == null) continue;
                dst.anchorMin = src.anchorMin;
                dst.anchorMax = src.anchorMax;
                dst.pivot = src.pivot;
                dst.sizeDelta = src.sizeDelta;
                dst.localScale = src.localScale;
                dst.localRotation = src.localRotation;
                float rowHeight = src.sizeDelta.y;
                if (rowHeight < 10f) rowHeight = src.rect.height;
                if (rowHeight < 10f) rowHeight = 64f;
                dst.anchoredPosition = src.anchoredPosition + new Vector2(0f, rowHeight + 6f);
                LayoutElement layout = dst.GetComponent<LayoutElement>();
                if (layout == null) layout = dst.gameObject.AddComponent<LayoutElement>();
                layout.ignoreLayout = true;
            }
        }

        /// <summary>
        /// 完整重建面板按钮状态：替代新版原版 InitializeRTSCommandPanel（新版硬编码只初始化前 10 个、
        /// 没有第二排、没有换船清理、还会重复 AddListener）。语义与旧版 ACS 的 20 中队实现一致。
        /// </summary>
        internal static void RebuildPanel(UI_RTSCommandPanel panel, Ship_Manager ship)
        {
            if (panel == null) return;
            EnsureExpandedButtons(panel);
            UI_RTSUnitImage[] buttons = panel.unitButtons;
            if (buttons == null) return;
            RepositionSecondRow(panel);

            bool switchingShip = panel.playerShip != null && panel.playerShip != ship;

            if (ship != null)
            {
                panel.playerShip = ship;
                SetPlayerShipUnit(panel, ship.GetComponent<RtsUnit>());

                for (int i = 0; i < buttons.Length && i < SquadCount; i++)
                {
                    UI_RTSUnitImage image = buttons[i];
                    if (image == null) continue;

                    bool used = ship.squads != null && i < ship.squads.Length;
                    if (!used)
                    {
                        // 这艘船没有第 i+1 个中队：清掉可能残留的空中/起飞状态。
                        // 第一排 10 格始终显示（空位用 emptyMask 盖住），第二排是我们扩出来的，没用到就整个隐藏。
                        image.squadron = null;
                        image.readyToDeploy = false;
                        image.shipSquad = null;
                        if (i < RowSize)
                        {
                            image.gameObject.SetActive(true);
                            if (image.emptyMask != null) image.emptyMask.SetActive(true);
                            if (image.indexText != null) image.indexText.gameObject.SetActive(false);
                        }
                        else
                        {
                            image.gameObject.SetActive(false);
                        }
                        continue;
                    }

                    image.gameObject.SetActive(true);
                    if (switchingShip)
                    {
                        // 换了一艘船：清掉上一艘船留下的空中状态，避免选到别的船的中队。
                        image.squadron = null;
                        image.shipSquad = null;
                        image.readyToDeploy = false;
                    }
                    // 同一个中队不重复初始化，避免 deployBtn 监听越堆越多（点一次起飞多次）。
                    if (image.shipSquad != ship.squads[i])
                    {
                        RebindDeployButton(image);
                        image.InitializeRTSUnitImage(ship, ship.squads[i], i);
                    }
                    // 以舰船当前在空中的中队为准（InitializeRTSUnitImage 不恢复“已起飞”状态）。
                    image.squadron = FindAirborneSquadron(ship, ship.squads[i].id);
                    if (image.indexText != null)
                    {
                        image.indexText.gameObject.SetActive(true);
                        // 第二排角标仍显示 1~0（与前排一致，配合 ~ 组合键），而不是 11~20。
                        if (i >= RowSize)
                        {
                            int display = i - RowSize + 1;
                            if (display == 10) display = 0;
                            image.indexText.text = display.ToString();
                        }
                    }
                }

                if (!_initLogged)
                {
                    _initLogged = true;
                    Info("RTS 中队按钮已按两排 20 中队初始化（当前舰 " + ship.squads.Length + " 个中队）");
                }
            }
            else
            {
                panel.playerShip = null;
                SetPlayerShipUnit(panel, null);
                for (int j = 0; j < buttons.Length; j++)
                {
                    UI_RTSUnitImage image = buttons[j];
                    if (image == null) continue;
                    if (j >= RowSize && j < ShipKeyIndex)
                    {
                        image.squadron = null;
                        image.readyToDeploy = false;
                        image.gameObject.SetActive(false);
                        continue;
                    }
                    image.gameObject.SetActive(true);
                    if (image.emptyMask != null) image.emptyMask.SetActive(true);
                    if (image.indexText != null) image.indexText.gameObject.SetActive(false);
                }
                return;
            }

            // 自舰按钮 / 原版尾格始终可见。
            for (int k = SquadCount; k < buttons.Length; k++)
            {
                UI_RTSUnitImage image = buttons[k];
                if (image != null) image.gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// `~`+1~0 选择第二排中队（11~20）。语义对齐旧版 ACS：有空中中队就选空中中队，
        /// 否则选地面代理按钮并进入部署状态；双击（0.5s 内按同一个数字两次）把镜头切到空中中队。
        /// 注意调用前必须确认 playerShip / image.shipSquad 非空：UI_RTSUnitImage.StartDeploy 会直接解引用 shipSquad。
        /// </summary>
        internal static void SelectHighRow(UI_RTSCommandPanel panel, int keyIndex)
        {
            if (panel == null) return;
            Ship_Manager ship = panel.playerShip;
            if (ship == null || ship.squads == null) return;
            UI_RTSUnitImage[] buttons = panel.unitButtons;
            if (buttons == null) return;

            int slot = keyIndex + RowSize;
            if (slot < 0 || slot >= SquadCount || slot >= ship.squads.Length || slot >= buttons.Length) return;

            UI_RTSUnitImage image = buttons[slot];
            if (image == null || image.shipSquad == null) return;

            bool doubleClick = Time.unscaledTime - _lastClickTime <= DoubleClickTime && keyIndex == _prevKeyIndex;
            _lastClickTime = Time.unscaledTime;
            _prevKeyIndex = keyIndex;

            RtsUnit selected = null;
            Squadron airborne = FindAirborneSquadron(ship, ship.squads[slot].id);
            if (airborne != null)
            {
                RtsUnit_Squadron squadronUnit = airborne.GetComponent<RtsUnit_Squadron>();
                if (squadronUnit != null)
                {
                    squadronUnit.SetSelected(true);
                    selected = squadronUnit;
                }
            }
            else
            {
                SquadCommandProxy commandProxy = image.GetComponent<SquadCommandProxy>();
                if (commandProxy != null) commandProxy.SetSelected(true);
            }

            image.StartDeploy();

            if (doubleClick && selected != null)
            {
                Camera_Tactics camera = Camera_Tactics.Instance;
                if (camera != null) camera.Focus(selected);
            }
        }

        /// <summary>
        /// `~`（反引号）作为“第二排中队”的组合键；部分键盘布局上 `~` 需要 Shift+反引号，所以不排除 Shift。
        /// 带 Ctrl/Alt 时不算（保留给改键/系统快捷键）。
        /// </summary>
        internal static bool IsHighRowModifier()
        {
            if (!Input.GetKey(KeyCode.BackQuote)) return false;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return false;
            if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return false;
            return true;
        }

        /// <summary>检测按钮与当前舰船中队不一致（面板延迟创建 / 热重载 / 原版初始化漏跑）时重建一次。</summary>
        private static void RepairIfNeeded(UI_RTSCommandPanel panel, Ship_Manager ship)
        {
            if (panel.unitButtons == null || ship.squads == null) return;
            int count = Mathf.Min(SquadCount, ship.squads.Length);
            for (int i = 0; i < count; i++)
            {
                UI_RTSUnitImage image = panel.unitButtons[i];
                if (image == null || image.shipSquad != ship.squads[i])
                {
                    RebuildPanel(panel, ship);
                    return;
                }
            }
        }

        /// <summary>UI_RTSCommandPanel.playerShipUnit 是私有字段，这里用反射写入（Tab 自舰/双击聚焦要用）。</summary>
        private static void SetPlayerShipUnit(UI_RTSCommandPanel panel, RtsUnit unit)
        {
            if (PlayerShipUnitField == null)
            {
                if (!_missingPlayerShipUnitFieldWarned)
                {
                    _missingPlayerShipUnitFieldWarned = true;
                    Warn("找不到私有字段 UI_RTSCommandPanel.playerShipUnit，Tab 选本舰/双击聚焦可能异常");
                }
                return;
            }
            PlayerShipUnitField.SetValue(panel, unit);
        }

        /// <summary>输出中队扩容信息日志。</summary>
        internal static void Info(string text)
        {
            if (Suite.Log != null) Suite.Log.LogInfo("[RTS 中队扩容] " + text);
        }

        /// <summary>输出中队扩容警告日志。</summary>
        internal static void Warn(string text)
        {
            if (Suite.Log != null) Suite.Log.LogWarning("[RTS 中队扩容] " + text);
        }
    }

    /// <summary>
    /// 面板创建时把 12 个按钮扩成 22 个。新版 Awake 只 `Instance = this;`，这里补上扩容。
    /// 旧版由游戏源码自己扩容，NativeRocketSupport 为 true 时直接跳过。
    /// </summary>
    [HarmonyPatch(typeof(UI_RTSCommandPanel), "Awake")]
    internal static class RtsSquadronAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(UI_RTSCommandPanel __instance)
        {
            if (!GameCompat.IsNewEngine || __instance == null) return;
            try
            {
                RtsSquadronUi.EnsureExpandedButtons(__instance);
            }
            catch (Exception ex)
            {
                RtsSquadronUi.Warn("Awake 扩容按钮失败: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// 用旧版 ACS 的 20 中队语义整体替换新版 InitializeRTSCommandPanel。
    /// 新版原版实现硬编码只处理前 10 个按钮、没有换船清理、也不重绑 deployBtn 监听。
    /// </summary>
    [HarmonyPatch(typeof(UI_RTSCommandPanel), "InitializeRTSCommandPanel")]
    internal static class RtsSquadronInitPanelPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UI_RTSCommandPanel __instance, Ship_Manager ship)
        {
            if (!GameCompat.IsNewEngine || __instance == null) return true;
            try
            {
                RtsSquadronUi.RebuildPanel(__instance, ship);
            }
            catch (Exception ex)
            {
                // 替换失败就回退原版实现，至少保持原版 12 按钮可用。
                RtsSquadronUi.Warn("InitializeRTSCommandPanel 替换失败，回退原版: " + ex.Message);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 新版原版 KeyCodesUpdate 把 `keyIndex == 10` 当成自舰按钮（Tab），而扩容后自舰按钮在数组下标 20、
    /// 下标 10 是中队 11。因此按住 `~` 时数字键不再交给原版，而由插件按旧版语义处理第二排（11~20）；
    /// Tab（keyIndex == 10）和不按 `~` 的第一排仍走原版逻辑，保持原版行为不变。
    /// </summary>
    [HarmonyPatch(typeof(UI_RTSCommandPanel), "KeyCodesUpdate")]
    internal static class RtsSquadronKeyCodesPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UI_RTSCommandPanel __instance, int keyIndex)
        {
            if (!GameCompat.IsNewEngine || __instance == null) return true;
            // 0~9 是 SelectUnit1~10 的数字键；其他下标（10 = Tab/自舰）交回原版。
            if (keyIndex < 0 || keyIndex >= 10) return true;
            // 没按 `~` 时交回原版选第一排。
            if (!RtsSquadronUi.IsHighRowModifier()) return true;

            try
            {
                RtsSquadronUi.SelectHighRow(__instance, keyIndex);
            }
            catch (Exception ex)
            {
                RtsSquadronUi.Warn("第二排中队选择失败: " + ex.Message);
            }
            // 无论是否选中都吞掉这次数字键，避免再落到原版第一排。
            return false;
        }
    }

    /// <summary>
    /// 旧版 ACS 在游戏源码里给 ProcessToggle 打过补丁：RTS 视角下按住 `~` 不打开玩家列表
    /// （避免选择 11~20 中队时玩家列表弹出来）。新版没有这个补丁，这里用 Harmony 复刻。
    /// </summary>
    [HarmonyPatch(typeof(UI_PlayerListPanel), "ProcessToggle")]
    internal static class RtsSquadronPlayerListPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UI_PlayerListPanel __instance)
        {
            if (!GameCompat.IsNewEngine || __instance == null) return true;
            try
            {
                Camera_Tactics camera = Camera_Tactics.Instance;
                if (camera != null && camera.rtsEnabled && Input.GetKey(KeyCode.BackQuote))
                {
                    if (__instance.opened) __instance.CloseCanvas();
                    return false;
                }
            }
            catch (Exception ex)
            {
                RtsSquadronUi.Warn("玩家列表 `~` 拦截失败: " + ex.Message);
                return true;
            }
            return true;
        }
    }
}
