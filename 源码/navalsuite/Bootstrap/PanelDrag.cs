using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace NavalSuite
{
    /// <summary>
    /// 面板拖动（m21288）：让「船坞工具」面板能按住空白处/标题拖到任意位置。
    ///
    /// 只挂在面板根节点上——按在按钮上时 eventData.pointerDrag 是按钮自己，
    /// 拖动事件不会冒到根节点，所以点按钮和拖面板互不干扰。
    /// </summary>
    internal sealed class PanelDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>被拖动的面板。</summary>
        internal RectTransform Target;
        /// <summary>拖动结束回调。</summary>
        internal Action<Vector2> OnMoved;

        private Vector2 _startAnchored;
        private Vector2 _startLocal;

        private Camera Cam(PointerEventData e)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay) return null;
            return e.pressEventCamera != null ? e.pressEventCamera : canvas.worldCamera;
        }

        /// <summary>记录拖动起点。</summary>
        public void OnBeginDrag(PointerEventData eventData)
        {
            try
            {
                if (Target == null) Target = transform as RectTransform;
                if (Target == null || Target.parent == null) return;
                _startAnchored = Target.anchoredPosition;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        Target.parent as RectTransform, eventData.position, Cam(eventData), out _startLocal))
                {
                    _startLocal = Vector2.zero;
                }
            }
            catch (Exception) { }
        }

        /// <summary>按鼠标位移移动面板。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            try
            {
                if (Target == null || Target.parent == null) return;
                Vector2 local;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        Target.parent as RectTransform, eventData.position, Cam(eventData), out local)) return;

                Vector2 pos = _startAnchored + (local - _startLocal);
                Target.anchoredPosition = Clamp(pos);
            }
            catch (Exception) { }
        }

        /// <summary>拖动结束并回报位置。</summary>
        public void OnEndDrag(PointerEventData eventData)
        {
            try
            {
                if (Target != null && OnMoved != null) OnMoved(Target.anchoredPosition);
            }
            catch (Exception) { }
        }

        /// <summary>把面板限制在父矩形内，至少留 60px 让标题一直抓得到。</summary>
        private Vector2 Clamp(Vector2 pos)
        {
            try
            {
                RectTransform parent = Target.parent as RectTransform;
                if (parent == null) return pos;
                Rect pr = parent.rect;
                float w = Target.rect.width > 1f ? Target.rect.width : Mathf.Abs(Target.sizeDelta.x);
                float h = Target.rect.height > 1f ? Target.rect.height : Mathf.Abs(Target.sizeDelta.y);
                if (w <= 0f || h <= 0f || pr.width <= 1f || pr.height <= 1f) return pos;

                // 锚点/pivot 都在右上角：0 = 父矩形右边/上边，往左/往下是负值
                float margin = 8f;
                float minX = w - pr.width + margin;   // 左边缘刚好贴到父矩形左边
                float maxX = -margin;                 // 右边缘不越过父矩形右边
                float minY = h - pr.height + margin;  // 下边缘不越过父矩形下边
                float maxY = -60f;                    // 上边缘至少留 60px 标题栏
                pos.x = Mathf.Clamp(pos.x, Mathf.Min(minX, maxX), Mathf.Max(minX, maxX));
                pos.y = Mathf.Clamp(pos.y, Mathf.Min(minY, maxY), Mathf.Max(minY, maxY));
                return pos;
            }
            catch (Exception)
            {
                return pos;
            }
        }
    }
}
