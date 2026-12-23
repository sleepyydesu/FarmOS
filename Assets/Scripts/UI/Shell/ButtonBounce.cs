// Scripts/UI/Shell/ButtonBounce.cs
// Grows a little under the pointer, squashes when pressed, springs back.
// Unscaled time, so it works while the game is paused.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class ButtonBounce : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
                                IPointerDownHandler, IPointerUpHandler
    {
        public float hoverScale = 1.035f;
        public float pressScale = 0.95f;
        public float stiffness = 420f;
        public float damping = 22f;

        private Selectable selectable;
        private bool over, down;
        private float scale = 1f, velocity;

        private void Awake() => selectable = GetComponent<Selectable>();

        private void OnDisable()
        {
            over = down = false;
            scale = 1f;
            velocity = 0f;
            transform.localScale = Vector3.one;
        }

        public void OnPointerEnter(PointerEventData _) => over = true;
        public void OnPointerExit(PointerEventData _)  => over = down = false;
        public void OnPointerDown(PointerEventData _)  => down = true;
        public void OnPointerUp(PointerEventData _)    => down = false;

        private void Update()
        {
            bool usable = selectable == null || selectable.IsInteractable();
            float target = !usable ? 1f : down ? pressScale : over ? hoverScale : 1f;
            if (Mathf.Abs(target - scale) < 0.0005f && Mathf.Abs(velocity) < 0.001f) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 60f);   // stays stable through a hitch
            velocity += ((target - scale) * stiffness - velocity * damping) * dt;
            scale += velocity * dt;
            transform.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
