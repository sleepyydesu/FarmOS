// Scripts/UI/Shell/ShellWindow.cs
// A prebuilt desktop window: title bar (drag with ShellWindowDrag), close button,
// fade/scale open and close. Unlike FarmOS.OS.FarmWindow (the in-game laptop's
// runtime-created window), this one lives in the scene and is just shown/hidden.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class ShellWindow : MonoBehaviour, IPointerDownHandler
    {
        public CanvasGroup group;
        public Text titleText;
        public Button closeButton;

        public bool IsOpen { get; private set; }
        public event Action Closed;

        private Coroutine anim;
        private RectTransform Rect => (RectTransform)transform;

        private void Awake()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
        }

        public void OnPointerDown(PointerEventData _) => transform.SetAsLastSibling();

        public void Open()
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            if (IsOpen) return;
            IsOpen = true;
            group.interactable = group.blocksRaycasts = true;
            Play(1f, 1f, false);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            group.interactable = group.blocksRaycasts = false;
            Play(0f, 0.94f, true);
            Closed?.Invoke();
        }

        public void CloseInstant()
        {
            IsOpen = false;
            ShellAnim.SetVisible(group, false);
            gameObject.SetActive(false);
        }

        private void Play(float alpha, float scale, bool deactivate)
        {
            if (anim != null) StopCoroutine(anim);
            if (alpha > 0f && group.alpha <= 0.01f) Rect.localScale = Vector3.one * 0.94f;
            anim = StartCoroutine(CoPlay(alpha, scale, deactivate));
        }

        private IEnumerator CoPlay(float alpha, float scale, bool deactivate)
        {
            float a0 = group.alpha, s0 = Rect.localScale.x;
            yield return ShellAnim.Tween(0.16f, k =>
            {
                group.alpha = Mathf.Lerp(a0, alpha, k);
                float s = Mathf.Lerp(s0, scale, k);
                Rect.localScale = new Vector3(s, s, 1f);
            });
            if (deactivate) gameObject.SetActive(false);
            anim = null;
        }
    }
}
