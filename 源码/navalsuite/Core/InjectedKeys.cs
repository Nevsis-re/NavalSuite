using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 后台测试用的「假按键」（m20878）。
    /// 不发 Windows 消息、不抢焦点：只在本进程里挂一个待处理的按键，
    /// 各模块的热键判断改成 Input.GetKeyDown(k) || InjectedKeys.Tap(k)。
    /// 只保留一帧，没人取走就过期，避免误触发。
    /// </summary>
    internal static class InjectedKeys
    {
        private static KeyCode _pending = KeyCode.None;
        private static int _frame = -1;

        /// <summary>记录本帧注入的按键。</summary>
        internal static void Push(KeyCode key)
        {
            _pending = key;
            _frame = Time.frameCount;
        }

        /// <summary>判断指定按键是否在最近两帧内被注入。</summary>
        internal static bool Tap(KeyCode key)
        {
            if (_pending != key) return false;
            if (Time.frameCount - _frame > 2)
            {
                _pending = KeyCode.None;
                return false;
            }
            _pending = KeyCode.None;
            return true;
        }
    }
}
