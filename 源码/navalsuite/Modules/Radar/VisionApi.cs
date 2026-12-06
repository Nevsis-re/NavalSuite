using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 给"别的插件"用的公开入口：判断某艘船对某个阵营是否可见。
    ///
    /// 设计原因：
    ///   Vision 本体是 internal（模块内部实现细节，随时可以改），而那些插件
    ///   （例如 FarEngagement 的边缘敌人指示器）是通过反射找过来的，只认一个
    ///   稳定的公开签名。所以这里只暴露这两个方法，内部实现想怎么改都不影响调用方。
    ///
    /// 调用约定：
    ///   - 找不到本插件、或视野功能关掉时，调用方应视为"看不见限制"，照常显示；
    ///   - CanSee 只看敌方；友军永远算可见（自己的船当然看得到）。
    /// </summary>
    public static class VisionApi
    {
        /// <summary>视野系统当前是否在生效（配置表 global.visionEnabled 且影响 UI）。</summary>
        public static bool Enabled
        {
            get { return NavalSuite.Modules.Radar.Vision.Enabled; }
        }

        /// <summary>
        /// team 这一方能不能看到 ship（= 雷达/UI 层面，包含 demo 数据链共享到的目标）。
        /// ship 属于 team 时恒为 true（自己的船不需要雷达）。
        /// </summary>
        public static bool CanSee(int team, Ship_Manager ship)
        {
            if (ship == null)
            {
                return false;
            }

            if (ship.team == team)
            {
                return true;
            }

            // 视野功能关掉时一律算看得见，保证随时能一键退回原版表现。
            if (!Enabled || !NavalSuite.Modules.Radar.Vision.AffectsUI)
            {
                return true;
            }

            // 游戏侧（Ship_Manager.SetPlayerContacts）已经把雷达/数据链/目视算好写进原生字段了，
            // 这里直接读字段，保证和游戏内 UI、锁定、AI 的判定完全一致。
            // 新版游戏没有原生字段，GameCompat 会退回插件侧保存的接触状态（见 Core\GameCompat.cs）。
            // fa18 存在时：它的中波段雷达（5km）扫到舰船也算我们看到（和它的火控/数据链保持一致）
            if (NavalSuite.Fa18Bridge.SpottedByBand(ship, NavalSuite.Fa18Bridge.BandMedium)) return true;
            return GameCompat.RadarContact(ship);
        }

        /// <summary>剪影层面能不能看到（只和船体模型显示有关，不含 UI）。</summary>
        public static bool HasVisualContact(Ship_Manager ship)
        {
            if (ship == null) return false;
            return GameCompat.VisualContact(ship);
        }

        /// <summary>按世界坐标判断（给没有 Ship_Manager 的目标用，例如导弹/飞机）。</summary>
        public static bool CanSeePosition(int team, Vector3 worldPosition, bool isAir)
        {
            return NavalSuite.Modules.Radar.Vision.IsPosSpotted(team, worldPosition, isAir);
        }
    }
}
