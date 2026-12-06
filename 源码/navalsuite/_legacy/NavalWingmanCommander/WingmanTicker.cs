using UnityEngine;

namespace NavalWingmanCommander
{
    /// <summary>每帧驱动僚机管理与状态同步。</summary>
    public class WingmanTicker : MonoBehaviour
    {
        private void LateUpdate()
        {
            WingmanManager.Tick();
            WingmanManager.Apply();
        }
    }
}