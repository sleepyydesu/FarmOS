// FarmOS — draggable in-OS window with title bar, minimize/close and
// smooth open/close animation.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FarmOS.OS
{
    public class FarmWindow : MonoBehaviour, IPointerDownHandler
    {
        public string Title { get; private set; }
        public string Icon { get; private set; }
        public RectTransform Content { get; private set; }
        public bool IsMinimized { get; private set; }

        public event Action Closed;
        public event Action<FarmWindow> Focused;
        public event Action MinimizedChanged;

        private RectTransform rt;
        private CanvasGroup group;
        private Coroutine anim;

        // ── Creation ────────────────────────────────────────────────────
        public static FarmWindow Create(Transform windowLayer, string icon, string title, Vector2 size)
        {
            Image bg = FarmUI.Panel(windowLayer, $"Window - {title}", FarmUI.WindowBg, 10);
            bg.raycastTarget = true;
            var win = bg.gameObject.AddComponent<FarmWindow>();
            win.Title = title;
            win.Icon = icon;
            win.rt = (RectTransform)bg.transform;
            FarmUI.Place(win.rt, new Vector2(0.5f, 0.5f), Vector2.zero, size);
            // slight cascade so stacked windows don't fully overlap
            int existing = windowLayer.childCount - 1;
            win.rt.anchoredPosition = new Vector2((existing % 5) * 28f, -(existing % 5) * 22f);

            win.group = bg.gameObject.AddComponent<CanvasGroup>();

            // subtle border
            Image border = FarmUI.Panel(bg.transform, "Border", FarmUI.Border, 10);
            border.raycastTarget = false;
            FarmUI.Fill((RectTransform)border.transform, -1f);
            border.transform.SetAsFirstSibling();
            border.type = Image.Type.Sliced;

            // ── title bar ──
            Image bar = FarmUI.Panel(bg.transform, "TitleBar", FarmUI.TitleBar, 10);
            var barRt = (RectTransform)bar.transform;
            barRt.anchorMin = new Vector2(0f, 1f);
            barRt.anchorMax = new Vector2(1f, 1f);
            barRt.pivot = new Vector2(0.5f, 1f);
            barRt.offsetMin = new Vector2(0f, -34f);
            barRt.offsetMax = new Vector2(0f, 0f);
            bar.raycastTarget = true;
            var drag = bar.gameObject.AddComponent<WindowDrag>();
            drag.window = win;

            Text iconT = FarmUI.Label(bar.transform, "Icon", icon, 16, FarmUI.Accent, TextAnchor.MiddleCenter);
            FarmUI.Place((RectTransform)iconT.transform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(22f, 22f));
            iconT.alignment = TextAnchor.MiddleLeft;

            Text titleT = FarmUI.Label(bar.transform, "Title", title, 14, FarmUI.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)titleT.transform, new Vector2(0f, 0.5f), new Vector2(38f, 0f), new Vector2(400f, 22f));

            Button closeB = FarmUI.TextButton(bar.transform, "Close", "X", 13,
                new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, win.Close, 6);
            FarmUI.Place((RectTransform)closeB.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(30f, 24f));
            AddHoverTint(closeB, FarmUI.Red);

            Button minB = FarmUI.TextButton(bar.transform, "Minimize", "—", 13,
                new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, win.ToggleMinimize, 6);
            FarmUI.Place((RectTransform)minB.transform, new Vector2(1f, 0.5f), new Vector2(-44f, 0f), new Vector2(30f, 24f));

            // ── content area ──
            RectTransform content = FarmUI.Rect("Content", bg.transform);
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = new Vector2(8f, 8f);
            content.offsetMax = new Vector2(-8f, -40f);
            win.Content = content;

            win.PlayOpen();
            return win;
        }

        private static void AddHoverTint(Button b, Color hoverBg)
        {
            var colors = b.colors;
            colors.highlightedColor = hoverBg;
            colors.pressedColor = hoverBg * 0.85f;
            b.colors = colors;
        }

        // ── Behaviour ───────────────────────────────────────────────────
        public void OnPointerDown(PointerEventData _) => Focus();

        public void Focus()
        {
            rt.SetAsLastSibling();
            Focused?.Invoke(this);
        }

        public void ToggleMinimize()
        {
            IsMinimized = !IsMinimized;
            if (anim != null) StopCoroutine(anim);
            if (IsMinimized)
                anim = StartCoroutine(CoFade(0f, 0.94f, 0.12f, deactivate: true));
            else
            {
                gameObject.SetActive(true);
                Focus();
                anim = StartCoroutine(CoFade(1f, 1f, 0.12f, deactivate: false));
            }
            MinimizedChanged?.Invoke();
        }

        public void Restore()
        {
            if (IsMinimized) ToggleMinimize();
            else Focus();
        }

        public void Close()
        {
            if (anim != null) StopCoroutine(anim);
            StartCoroutine(CoClose());
        }

        private IEnumerator CoClose()
        {
            yield return CoFade(0f, 0.92f, 0.12f, deactivate: false);
            Closed?.Invoke();
            Destroy(gameObject);
        }

        private void PlayOpen()
        {
            group.alpha = 0f;
            rt.localScale = Vector3.one * 0.94f;
            anim = StartCoroutine(CoFade(1f, 1f, 0.16f, deactivate: false));
        }

        private IEnumerator CoFade(float toAlpha, float toScale, float dur, bool deactivate)
        {
            float fromA = group.alpha;
            float fromS = rt.localScale.x;
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
                group.alpha = Mathf.Lerp(fromA, toAlpha, k);
                float s = Mathf.Lerp(fromS, toScale, k);
                rt.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
            group.alpha = toAlpha;
            rt.localScale = new Vector3(toScale, toScale, 1f);
            if (deactivate) gameObject.SetActive(false);
            anim = null;
        }

        // ── Title-bar drag ──────────────────────────────────────────────
        private class WindowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IPointerDownHandler
        {
            public FarmWindow window;
            private Vector2 offset;

            public void OnPointerDown(PointerEventData e) => window.Focus();

            public void OnBeginDrag(PointerEventData e)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    (RectTransform)window.rt.parent, e.position, e.pressEventCamera, out Vector2 local);
                offset = window.rt.anchoredPosition - local;
            }

            public void OnDrag(PointerEventData e)
            {
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    (RectTransform)window.rt.parent, e.position, e.pressEventCamera, out Vector2 local))
                    window.rt.anchoredPosition = local + offset;
            }
        }
    }
}
