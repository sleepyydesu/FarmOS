// Scripts/UI/Crosshair.cs
//
// The + in the middle of the screen, and a ring around it that fills while
// you hold to do something slow (picking up a lift).
//
// Crosshair.Flash(top, bottom, seconds) tints the + for a moment: the top half
// and the bottom half can differ (a headshot kill is red over gold).
//
// The look lives in Resources/UI/Crosshair.prefab, built by
// FarmOS ▸ UI ▸ Build Crosshair and editable in the editor. It's parented to
// the gameplay HUD canvas when that canvas is created (InventoryUI.Create), so
// it hides along with the hotbar when the desktop is up.
//
// Anything with a hold action calls Crosshair.ReportProgress(0..1) every frame
// while it's being held. The ring shows only on frames where someone reported.
using UnityEngine;
using UnityEngine.UI;

public class Crosshair : MonoBehaviour
{
    public static Crosshair Instance { get; private set; }

    [Tooltip("The bars of the +: the whole + in the bottom colour.")]
    public Graphic[] bars;
    [Tooltip("A copy of the bars, clipped to the top half, in the top colour.")]
    public Graphic[] topBars;
    [Tooltip("Everything that makes up the +, shadow included: hidden while a window is open.")]
    public GameObject plus;
    [Tooltip("The + jumps to this size when it flashes.")]
    public float flashScale = 1.45f;
    [Tooltip("Faint full circle behind the progress ring.")]
    public Graphic ringTrack;
    [Tooltip("Image with Type = Filled (Radial 360): the progress itself.")]
    public Image ring;

    [Tooltip("Ring grows from this scale to 1 as it appears.")]
    public float popScale = 0.75f;

    private Color restColor = Color.white, flashTop, flashBottom;
    private float flashUntil, flashLength = 1f;

    /// <summary>Tint the + and fade back to normal.</summary>
    public static void Flash(Color color, float seconds) => Flash(color, color, seconds);

    /// <summary>Tint the top and bottom halves of the + and fade back to normal.</summary>
    public static void Flash(Color top, Color bottom, float seconds)
    {
        if (Instance == null) return;
        Instance.flashTop = top;
        Instance.flashBottom = bottom;
        Instance.flashLength = Mathf.Max(0.05f, seconds);
        Instance.flashUntil = Time.unscaledTime + Instance.flashLength;
    }

    static float reported = -1f;
    static int reportedFrame = -1;
    float shown;   // 0..1 visibility of the ring, eased

    /// <summary>Show the ring this frame, filled to progress01.</summary>
    public static void ReportProgress(float progress01)
    {
        reported = Mathf.Clamp01(progress01);
        reportedFrame = Time.frameCount;
    }

    /// <summary>Put the crosshair on the HUD canvas. Safe to call more than once.</summary>
    public static Crosshair Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<Crosshair>("UI/Crosshair");
        if (prefab == null) { Debug.LogWarning("[Crosshair] Resources/UI/Crosshair.prefab is missing (FarmOS ▸ UI ▸ Build Crosshair)."); return null; }
        Crosshair c = Instantiate(prefab, hudCanvas, false);
        c.name = "Crosshair";
        c.transform.SetAsFirstSibling();   // under the inventory window
        return c;
    }

    void Awake()
    {
        Instance = this;
        if (bars != null && bars.Length > 0) restColor = bars[0].color;
        SetRing(0f, 0f);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void LateUpdate()
    {
        // No crosshair over a window: the mouse is free then.
        bool uiOpen = InventorySystem.IsAnyInventoryOpen || PartMenuUI.IsOpen || PauseMenu.IsOpen;
        if (plus != null)
        {
            if (plus.activeSelf == uiOpen) plus.SetActive(!uiOpen);
            // Full colour for the first half, then back.
            float flash = Mathf.Clamp01((flashUntil - Time.unscaledTime) / flashLength * 2f);
            foreach (Graphic b in bars) if (b != null) b.color = Color.Lerp(restColor, flashBottom, flash);
            if (topBars != null) foreach (Graphic b in topBars) if (b != null) b.color = Color.Lerp(restColor, flashTop, flash);
            plus.transform.localScale = Vector3.one * Mathf.Lerp(1f, flashScale, flash * flash);
        }

        // Ring: reported this frame (or last; Update order isn't fixed).
        bool active = !uiOpen && reportedFrame >= Time.frameCount - 1;
        shown = Mathf.MoveTowards(shown, active ? 1f : 0f, Time.unscaledDeltaTime * 10f);
        SetRing(shown, active ? reported : (ring != null ? ring.fillAmount : 0f));
    }

    void SetRing(float visibility, float fill)
    {
        float scale = Mathf.Lerp(popScale, 1f, visibility);
        if (ring != null)
        {
            ring.fillAmount = fill;
            ring.canvasRenderer.SetAlpha(visibility);
            ring.rectTransform.localScale = Vector3.one * scale;
        }
        if (ringTrack != null)
        {
            ringTrack.canvasRenderer.SetAlpha(visibility);
            ringTrack.rectTransform.localScale = Vector3.one * scale;
        }
    }
}
