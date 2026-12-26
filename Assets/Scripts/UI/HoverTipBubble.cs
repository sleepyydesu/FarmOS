// Scripts/UI/HoverTipBubble.cs
//
// The one speech bubble that shows the words of the HoverTip under the mouse.
// Lives on Resources/UI/HoverTip.prefab (FarmOS ▸ UI ▸ Build In-Game UI), on a canvas
// above every window.
using UnityEngine;
using UnityEngine.UI;

public class HoverTipBubble : MonoBehaviour
{
    public RectTransform bubble;
    public Text label;
    public float maxTextWidth = 360f;
    public Vector2 padding = new(16f, 10f);
    [Tooltip("Space between the bubble and what it is about.")]
    public float above = 8f;
    [Tooltip("Seconds the mouse has to rest on it.")]
    public float delay = 0.15f;

    private static HoverTipBubble instance;
    private static readonly Vector3[] corners = new Vector3[4];
    private HoverTip shown;
    private float since;

    public static void Wake()
    {
        if (instance != null) return;
        var prefab = Resources.Load<HoverTipBubble>("UI/HoverTip");
        if (prefab == null) return;
        instance = Instantiate(prefab);
        instance.name = "Hover Tip";
        instance.bubble.gameObject.SetActive(false);
        DontDestroyOnLoad(instance.gameObject);
    }

    private static bool Faded(HoverTip tip)
    {
        var group = tip.GetComponentInParent<CanvasGroup>();
        return group != null && group.alpha < 0.01f;
    }

    private void LateUpdate()
    {
        HoverTip tip = HoverTip.Current;
        if (tip != shown) { shown = tip; since = Time.unscaledTime; }

        // The part menus close by fading out, which can leave the mouse "on" their pictures.
        bool show = tip != null && !Faded(tip) && !string.IsNullOrEmpty(tip.text) && Cursor.lockState != CursorLockMode.Locked
                 && Time.unscaledTime - since >= delay;
        if (bubble.gameObject.activeSelf != show) bubble.gameObject.SetActive(show);
        if (!show) return;

        if (label.text != tip.text) label.text = tip.text;
        float w = Mathf.Min(maxTextWidth, Mathf.Ceil(label.preferredWidth) + 1f);
        label.rectTransform.sizeDelta = new Vector2(w, 0f);
        float h = label.preferredHeight;
        label.rectTransform.sizeDelta = new Vector2(w, h);
        bubble.sizeDelta = new Vector2(w, h) + padding * 2f;

        // Everything is on overlay canvases, so world corners are screen pixels.
        ((RectTransform)tip.transform).GetWorldCorners(corners);
        float s = bubble.lossyScale.x;
        Vector2 size = bubble.sizeDelta * s;
        float x = Mathf.Clamp((corners[1].x + corners[2].x) * 0.5f, size.x * 0.5f + 8f, Screen.width - size.x * 0.5f - 8f);
        float y = corners[1].y + above * s;
        if (y + size.y > Screen.height - 8f) y = corners[0].y - above * s - size.y;
        bubble.position = new Vector3(x, y, 0f);
    }
}
