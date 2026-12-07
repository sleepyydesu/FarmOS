// Scripts/UI/Shell/ShellWindowDrag.cs
// Put on a window's title bar. Drags the window, kept inside its parent.
using UnityEngine;
using UnityEngine.EventSystems;

namespace FarmOS.Shell
{
    public class ShellWindowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IPointerDownHandler
    {
        public RectTransform window;

        private Canvas canvas;

        public void OnPointerDown(PointerEventData _) => window.SetAsLastSibling();

        public void OnBeginDrag(PointerEventData _)
        {
            canvas = window.GetComponentInParent<Canvas>().rootCanvas;
        }

        public void OnDrag(PointerEventData e)
        {
            float scale = canvas != null ? canvas.scaleFactor : 1f;
            window.anchoredPosition += e.delta / scale;
            Clamp();
        }

        private void Clamp()
        {
            if (!(window.parent is RectTransform parent)) return;
            // Keep at least the title bar reachable: half the window may leave the screen.
            Vector2 half = parent.rect.size * 0.5f;
            Vector2 slack = window.rect.size * 0.5f;
            Vector2 p = window.anchoredPosition;
            p.x = Mathf.Clamp(p.x, -half.x - slack.x * 0.5f, half.x + slack.x * 0.5f);
            p.y = Mathf.Clamp(p.y, -half.y + 40f, half.y - window.rect.height * 0.5f - 40f);
            window.anchoredPosition = p;
        }
    }
}
