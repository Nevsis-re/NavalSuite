using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 二级挂载菜单的状态与入口。
    /// 选择原生方案：复用插件已有的 IMGUI 风格（WingmanCommandUI 同款），不做原生 UI_ZigButton 克隆。
    /// 取舍：克隆原生按钮要找到 UI_ImageButton / UI_ZigButton 的 prefab 资源并处理多分辨率锚点，
    /// 改动面大、易受游戏 UI 改版影响；IMGUI 窗口几十行就能工作、且不依赖游戏 UI 层级，
    /// 代价是视觉风格与原生面板不一致（后续要美化时只需替换 DrawWindow 的实现）。
    /// </summary>
    internal static class AmmoLoadoutMenu
    {
        /// <summary>当前编辑的飞机。</summary>
        internal static Aircraft_Rts Target;
        /// <summary>当前编辑的挂点。</summary>
        internal static int Hardpoint = -1;
        /// <summary>菜单是否可见。</summary>
        internal static bool Visible;

        // demo 飞机没有原版挂点时自动弹一次，避免每次刷新都弹
        private static string _fallbackPartId;

        /// <summary>给插件宿主挂载菜单组件。</summary>
        internal static void Install()
        {
            if (Suite.Instance == null) return;
            GameObject host = Suite.Instance.gameObject;
            if (host == null) return;
            if (host.GetComponent<AmmoLoadoutMenuHost>() == null) host.AddComponent<AmmoLoadoutMenuHost>();
        }

        /// <summary>打开指定飞机的挂点菜单。</summary>
        internal static void Open(Aircraft_Rts ac, int hardpoint)
        {
            if (ac == null) return;
            Target = ac;
            Hardpoint = hardpoint;
            Visible = true;
            try { DemoAmmoCatalog.EnsureScanned(); }
            catch (Exception ex) { Suite.Log.LogWarning("[Ammo] 扫描 demo 弹药失败: " + ex.Message); }
        }

        /// <summary>关闭挂点菜单。</summary>
        internal static void Close()
        {
            Visible = false;
            Target = null;
        }

        /// <summary>demo 飞机没有任何原生 AirWeapon 时，用这个在选中飞机后自动弹一次菜单。</summary>
        internal static void OpenFallback(Aircraft_Rts ac, string partId)
        {
            if (ac == null) return;
            if (Visible) return;
            if (!string.IsNullOrEmpty(partId) && partId == _fallbackPartId) return;
            _fallbackPartId = partId;
            Open(ac, 0);
        }
    }

    /// <summary>
    /// IMGUI 弹药列表窗口宿主。挂在 Suite 的插件 GameObject 上（AddComponent），
    /// 因此不需要改 Core\Suite.cs 的 Update/OnGUI。
    /// </summary>
    public sealed class AmmoLoadoutMenuHost : MonoBehaviour
    {
        private Rect _rect = new Rect(430f, 110f, 430f, 540f);
        private Vector2 _scroll;

        private void Update()
        {
            try { DemoAmmoCatalog.Tick(); }
            catch (Exception ex) { Suite.Log.LogWarning("[Ammo] 弹药目录 Tick 失败: " + ex.Message); }

            if (!AmmoLoadoutMenu.Visible) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                AmmoLoadoutMenu.Close();
                return;
            }
            if (AmmoLoadoutMenu.Target == null) AmmoLoadoutMenu.Close();
        }

        private void OnGUI()
        {
            if (!AmmoLoadoutMenu.Visible) return;
            try
            {
                _rect = GUILayout.Window(190020, _rect, DrawWindow, "挂载弹药 (NavalSuite)");
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 挂载菜单绘制失败: " + ex.Message);
                AmmoLoadoutMenu.Close();
            }
        }

        private void DrawWindow(int windowId)
        {
            Aircraft_Rts ac = AmmoLoadoutMenu.Target;
            if (ac == null)
            {
                GUILayout.Label("（没有选中飞机）");
                if (GUILayout.Button("关闭")) AmmoLoadoutMenu.Close();
                GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
                return;
            }

            int index = AmmoLoadoutMenu.Hardpoint;
            string current = AmmoCatalog.DescribeCurrent(ac, index);
            GUILayout.Label("飞机：" + ac.gameObject.name + "    挂点：" +
                            (index >= 0 ? "#" + (index + 1) : "整机（demo）"));
            GUILayout.Label("当前：" + current);
            GUILayout.Space(4f);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(360f));
            List<AmmoDef> list = AmmoCatalog.GetCompatibleAmmo(ac);
            if (list.Count == 0)
            {
                GUILayout.Label("没有可选弹药：检查 ammo.txt 的 kind，或这架飞机的机种是否允许该挂点。");
            }
            for (int i = 0; i < list.Count; i++)
            {
                AmmoDef def = list[i];
                bool isCurrent = !string.IsNullOrEmpty(def.DisplayName) &&
                                 current.StartsWith(def.DisplayName, StringComparison.Ordinal);
                string label = (isCurrent ? "● " : "○ ") + def.DisplayName +
                               "   [" + def.KindLabel + " / " + def.SourceLabel + "]";
                if (GUILayout.Button(label, GUILayout.Height(24f)))
                {
                    AmmoCatalog.Select(ac, index, def);
                }
                GUILayout.Label("    " + def.Summary + "     " + def.Id);
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            GUILayout.Label("选择后立即写入 loadouts.txt 并刷新挂点；按 Esc 关闭。");
            if (GUILayout.Button("关闭（Esc）")) AmmoLoadoutMenu.Close();
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
        }
    }

    /// <summary>挂在原版挂点按钮上，接收点击后打开弹药菜单（UI_ZigButton 的点击不受影响）。</summary>
    public sealed class LoadoutBtnClicker : MonoBehaviour, IPointerClickHandler
    {
        /// <summary>按钮对应的飞机。</summary>
        public Aircraft_Rts aircraft;
        /// <summary>按钮对应的挂点索引。</summary>
        public int index;

        /// <summary>点击按钮时打开挂点菜单。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;
            AmmoLoadoutMenu.Open(aircraft, index);
        }
    }

    // =====================================================================
    // Harmony 挂载点
    // =====================================================================

    /// <summary>
    /// 飞机初始化完成后应用挂点映射。
    /// 用 Priority.Low 让 Postfix 排在 AircraftTypeConfigPatch（Normal）之后，
    /// 保证机种改写 / 数值改写先完成，再按映射换挂点；Execute 顺序：高优先级先跑。
    /// </summary>
    [HarmonyPatch(typeof(Aircraft_Rts), "InitializeAircraft")]
    internal static class AircraftAmmoApplyPatch
    {
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(Aircraft_Rts __instance)
        {
            try
            {
                // 优先用「本舰这架飞机」的存档挂载（船坞里配的 / 战斗读档恢复的），
                // 没有才退回 loadouts.txt 的全局默认（m15817）。
                if (ExtraSave.HasStored(__instance))
                {
                    ExtraSave.ApplyStored(__instance);
                    return;
                }
                AmmoCatalog.ApplyLoadout(__instance);
            }
            catch (Exception ex) { Suite.Log.LogWarning("[Ammo] 应用挂点映射失败: " + ex); }
        }
    }

    /// <summary>
    /// 原版挂点按钮初始化后：记住它对应哪架飞机的第几个挂点，并挂上点击组件。
    /// 同时把 tooltip 换成「当前弹药 + 左键选择」，方便玩家看到二级菜单入口。
    /// </summary>
    [HarmonyPatch(typeof(UI_LoadoutBtn), "InitialzeLoadoutBtn")]
    internal static class AmmoLoadoutBtnPatch
    {
        private static void Postfix(UI_LoadoutBtn __instance, int index, AirWeapon airWeapon)
        {
            try
            {
                if (__instance == null || airWeapon == null) return;
                Aircraft_Rts ac = airWeapon.GetComponentInParent<Aircraft_Rts>();
                if (ac == null) return;

                LoadoutBtnClicker clicker = __instance.GetComponent<LoadoutBtnClicker>();
                if (clicker == null) clicker = __instance.gameObject.AddComponent<LoadoutBtnClicker>();
                clicker.aircraft = ac;
                clicker.index = index;

                UI_ZigButton zig = __instance.GetComponent<UI_ZigButton>();
                if (zig != null)
                {
                    string desc = AmmoCatalog.DescribeCurrent(ac, index);
                    if (!string.IsNullOrEmpty(desc)) zig.tip = desc + "\n（左键选择挂载弹药）";
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 挂点按钮补丁失败: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// 兜底：demo 飞机如果没有任何原生 AirWeapon，原版中队面板不会生成挂点按钮，
    /// 这时选中飞机后自动弹一次整机弹药菜单。
    /// </summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "LoadAircraftInformation")]
    internal static class AmmoPanelFallbackPatch
    {
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(Aircraft_Rts aircraft)
        {
            try
            {
                if (aircraft == null) return;
                if (!DemoAmmoCatalog.HasProxy(aircraft.gameObject)) return;
                AirWeapon[] weapons = aircraft.airWeapons;
                if (weapons != null && weapons.Length > 0) return;
                AmmoLoadoutMenu.OpenFallback(aircraft, AircraftTypeConfig.IdOf(aircraft));
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] demo 飞机兜底菜单失败: " + ex.Message);
            }
        }
    }
}
