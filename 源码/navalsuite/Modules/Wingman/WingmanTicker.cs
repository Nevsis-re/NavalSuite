using System;
using UnityEngine;

namespace NavalSuite.Modules.Wingman
{
    /// <summary>每帧驱动僚机同步（原 WingmanTicker）。</summary>
    public sealed class WingmanTicker : MonoBehaviour
    {
        private float _nextErrorLog;

        private void LateUpdate()
        {
            try
            {
                WingmanManager.Tick();
                WingmanManager.Apply();
            }
            catch (Exception ex)
            {
                // 单帧异常不该刷屏，也不该让整个模块停摆：5 秒最多报一次
                if (Time.unscaledTime < _nextErrorLog) return;
                _nextErrorLog = Time.unscaledTime + 5f;
                if (Suite.Log != null) Suite.Log.LogError("[NavalSuite] 僚机同步异常: " + ex);
            }
        }
    }
}
