// Scripts/UI/Crosshair.cs
//
// The dot in the middle of the screen, and a ring around it that fills while
// you hold to do something slow (picking up a lift).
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

    [Tooltip("The centre dot.")]
    public Graphic dot;
    [Tooltip("Faint full circle behind the progress ring.")]
    public Graphic ringTrack;
    [Tooltip("Image with Type = Filled (Radial 360): the progress itself.")]
    public Image ring;

    [Tooltip("Ring grows from this scale to 1 as it appears.")]
    public float popScale = 0.75f;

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
        if (dot != null) dot.enabled = !uiOpen;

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
