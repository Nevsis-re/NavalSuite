using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// 原生指针点击回调：实现 <see cref="IPointerClickHandler"/>，由 EventSystem 直接派发，
    /// 不走 <c>Button.onClick</c> 这类 UnityEvent 监听（克隆原版按钮时那些监听还带着原版行为，必须清掉）。
    /// 比 AddListener 少一层事件容器，也不会被 UnityEvent 的持久监听器串味。
    /// </summary>
    internal sealed class NativeClick : MonoBehaviour, IPointerClickHandler
    {
        /// <summary>点击回调。</summary>
        internal Action OnClick;

        /// <summary>Button.onClick 的私有字段；用它把 Inspector 里的持久监听一起清空。</summary>
        private static readonly FieldInfo OnClickField =
            typeof(Button).GetField("m_OnClick", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>处理鼠标左键点击并调用回调。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData == null) return;
            if (eventData.button != PointerEventData.InputButton.Left) return;
            Action cb = OnClick;
            if (cb == null) return;
            try { cb(); }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[点击] 回调异常：" + ex.Message);
            }
        }

        /// <summary>给物体挂接原生点击组件。</summary>
        internal static NativeClick Attach(GameObject go, Action onClick)
        {
            if (go == null || onClick == null) return null;
            NativeClick c = go.GetComponent<NativeClick>();
            if (c == null) c = go.AddComponent<NativeClick>();
            c.OnClick = onClick;
            return c;
        }

        /// <summary>
        /// 清空按钮点击事件（含 Inspector 里的持久监听）。
        /// UnityEvent.RemoveAllListeners() 只删脚本加的监听，删不掉持久监听，
        /// 直接换一个空的 ButtonClickedEvent 才干净。
        /// </summary>
        internal static void ClearPersistent(Button button)
        {
            if (button == null) return;
            try
            {
                if (OnClickField != null) OnClickField.SetValue(button, new Button.ButtonClickedEvent());
                else button.onClick = new Button.ButtonClickedEvent();
            }
            catch (Exception)
            {
                try { button.onClick.RemoveAllListeners(); } catch (Exception) { }
            }
        }
    }
}
