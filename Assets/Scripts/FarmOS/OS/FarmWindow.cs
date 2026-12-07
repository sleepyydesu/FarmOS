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

        public const float HeaderHeight = 48f;

        private RectTransform rt;
        private CanvasGroup group;
        private Coroutine anim;

        // ── Creation ────────────────────────────────────────────────────
        public static FarmWindow Create(Transform windowLayer, string icon, string title, Vector2 size)
        {
            Image bg = FarmUI.Panel(windowLayer, $"Window - {title}", FarmUI.WindowBg, 14);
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

            // Same look as the OS shell's own windows (GNOME-style): thin light
            // outline, drop shadow, header in the body's colour family with a
            // centred title and round buttons on the right.
            var outline = bg.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.06f);
            outline.effectDistance = new Vector2(1f, -1f);
            var shadow = bg.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
            shadow.effectDistance = new Vector2(0f, -6f);

            // ── header bar ──
            Image bar = FarmUI.Panel(bg.transform, "HeaderBar", FarmUI.TitleBar, 14);
            var barRt = (RectTransform)bar.transform;
            barRt.anchorMin = new Vector2(0f, 1f);
            barRt.anchorMax = new Vector2(1f, 1f);
            barRt.pivot = new Vector2(0.5f, 1f);
            barRt.offsetMin = new Vector2(0f, -HeaderHeight);
            barRt.offsetMax = new Vector2(0f, 0f);
            bar.raycastTarget = true;
            var drag = bar.gameObject.AddComponent<WindowDrag>();
            drag.window = win;

            Image square = FarmUI.Panel(bar.transform, "SquareBottom", FarmUI.TitleBar);   // hide the lower rounded corners
            var sqRt = (RectTransform)square.transform;
            sqRt.anchorMin = Vector2.zero; sqRt.anchorMax = new Vector2(1f, 0f); sqRt.pivot = new Vector2(0.5f, 0f);
            sqRt.offsetMin = Vector2.zero; sqRt.offsetMax = new Vector2(0f, 14f);
            square.raycastTarget = false;

            Image line = FarmUI.Panel(bar.transform, "HeaderLine", new Color(0f, 0f, 0f, 0.35f));
            var lineRt = (RectTransform)line.transform;
            lineRt.anchorMin = Vector2.zero; lineRt.anchorMax = new Vector2(1f, 0f); lineRt.pivot = new Vector2(0.5f, 0f);
            lineRt.offsetMin = Vector2.zero; lineRt.offsetMax = new Vector2(0f, 1f);
            line.raycastTarget = false;

            Text titleT = FarmUI.Label(bar.transform, "Title", title, 15, FarmUI.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            FarmUI.Place((RectTransform)titleT.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 24f));
            ((RectTransform)titleT.transform).pivot = new Vector2(0.5f, 0.5f);

            Button closeB = FarmUI.TextButton(bar.transform, "Close", "×", 18,
                FarmUI.Hex("#3A3E41"), FarmUI.Text, win.Close, 13);
            FarmUI.Place((RectTransform)closeB.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(26f, 26f));

            Button minB = FarmUI.TextButton(bar.transform, "Minimize", "–", 16,
                FarmUI.Hex("#3A3E41"), FarmUI.Text, win.ToggleMinimize, 13);
            FarmUI.Place((RectTransform)minB.transform, new Vector2(1f, 0.5f), new Vector2(-46f, 0f), new Vector2(26f, 26f));

            // ── content area ──
            RectTransform content = FarmUI.Rect("Content", bg.transform);
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = new Vector2(8f, 8f);
            content.offsetMax = new Vector2(-8f, -(HeaderHeight + 6f));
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
