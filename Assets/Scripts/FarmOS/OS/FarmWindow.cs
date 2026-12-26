// FarmOS — one app on the laptop: a wooden board you can drag by its top edge,
// minimise and close. The look is in the app prefabs (Resources/UI/Laptop); the
// app's own script sits on the same object.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FarmOS.OS
{
    [RequireComponent(typeof(CanvasGroup))]
    public class FarmWindow : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        public CanvasGroup group;
        public Button closeButton;
        public Button minimizeButton;
        [Tooltip("Covers the app while the laptop has no charge.")]
        public GameObject batteryCover;
        [Tooltip("How far down from the top edge the board can be grabbed.")]
        public float gripHeight = 84f;

        public bool IsMinimized { get; private set; }
        public event Action Closed;

        private RectTransform rt;
        private Coroutine anim;
        private Vector2 grab;
        private bool dragging;

        private void Awake()
        {
            rt = (RectTransform)transform;
            closeButton.onClick.AddListener(Close);
            minimizeButton.onClick.AddListener(ToggleMinimize);
            batteryCover.SetActive(false);

            group.alpha = 0f;
            rt.localScale = Vector3.one * 0.94f;
        }

        private void Start() => anim = StartCoroutine(CoFade(1f, 1f, 0.16f, false));

        public void Focus() => transform.SetAsLastSibling();

        public void ToggleMinimize()
        {
            IsMinimized = !IsMinimized;
            if (anim != null) StopCoroutine(anim);
            if (IsMinimized) anim = StartCoroutine(CoFade(0f, 0.94f, 0.12f, true));
            else
            {
                gameObject.SetActive(true);
                Focus();
                anim = StartCoroutine(CoFade(1f, 1f, 0.12f, false));
            }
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
            yield return CoFade(0f, 0.92f, 0.12f, false);
            Closed?.Invoke();
            Destroy(gameObject);
        }

        private IEnumerator CoFade(float toAlpha, float toScale, float seconds, bool deactivate)
        {
            float fromAlpha = group.alpha, fromScale = rt.localScale.x;
            for (float t = 0f; t < seconds;)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / seconds));
                group.alpha = Mathf.Lerp(fromAlpha, toAlpha, k);
                float s = Mathf.Lerp(fromScale, toScale, k);
                rt.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
            group.alpha = toAlpha;
            rt.localScale = new Vector3(toScale, toScale, 1f);
            anim = null;
            if (deactivate) gameObject.SetActive(false);
        }

        // ── Dragging ────────────────────────────────────────────────────

        public void OnBeginDrag(PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.pressPosition, e.pressEventCamera, out Vector2 at);
            dragging = at.y > rt.rect.yMax - gripHeight;
            if (dragging && InParent(e, out Vector2 p)) grab = rt.anchoredPosition - p;
        }

        public void OnDrag(PointerEventData e)
        {
            if (!dragging || !InParent(e, out Vector2 p)) return;
            // The top edge stays on screen, so the board can always be grabbed again.
            Rect area = ((RectTransform)rt.parent).rect;
            Vector2 to = p + grab;
            to.x = Mathf.Clamp(to.x, area.xMin, area.xMax);
            to.y = Mathf.Clamp(to.y, area.yMin + gripHeight - rt.rect.height * 0.5f, area.yMax - rt.rect.height * 0.5f);
            rt.anchoredPosition = to;
        }

        private bool InParent(PointerEventData e, out Vector2 local) =>
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)rt.parent, e.position, e.pressEventCamera, out local);
    }
}
