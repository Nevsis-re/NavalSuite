using System;

namespace NavalSuite
{
    /// <summary>
    /// 原版船坞的大浮层是否打开（编队 / 航空器 / 仓库）。
    /// 放在 Core 里，Builder / Air 等程序集都能引用，用来在浮层打开时收起插件自己的 IMGUI 窗口。
    /// 注意：右侧「设置」面板在船坞里默认就是打开的，不能作为判定条件。
    /// </summary>
    internal static class DockModal
    {
        /// <summary>是否有码头、机库或库存面板处于打开状态。</summary>
        internal static bool Open()
        {
            try
            {
                if (Opened(UI_SquadronPanel.Instance)) return true;
                if (Opened(UI_AircraftPanel.Instance)) return true;
                if (Opened(UI_InventoryPanel.Instance)) return true;
            }
            catch (Exception) { }
            return false;
        }

        private static bool Opened(UI_BasePanel panel)
        {
            try { return panel != null && panel.opened; } catch (Exception) { return false; }
        }
    }
}
