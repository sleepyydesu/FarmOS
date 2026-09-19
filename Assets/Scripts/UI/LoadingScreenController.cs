// Scripts/UI/LoadingScreenController.cs
// Full-screen loading overlay with a progress bar, shown while transitioning from the main
// menu into GameWorld. Built as a DontDestroyOnLoad runtime UI (same code-first style as
// MainMenuManager) rather than a separate LoadingScreen.unity scene — avoids the extra
// complexity of juggling additive FishNet scene loads just to keep something on screen
// during the transition.
//
// WHY THE BAR USED TO SIT FULL AND NEVER MOVE
// ───────────────────────────────────────────
// It was an Image with Type.Filled, FillMethod.Horizontal and a driven
// fillAmount — which is the documented way to do a bar, and does nothing at all
// here, because that Image had no SPRITE. Unity's fill modes are implemented by
// the sprite mesh generator: with sprite == null the Image falls back to drawing
// a plain quad over its whole rect and fillAmount is never consulted. So the
// code set 0.0 → 1.0 every frame and the bar rendered as a full orange block the
// entire time, exactly as reported.
//
// The fix is to stop asking the fill machinery for something it cannot do
// without an asset and SIZE the fill rect instead: anchor it to the left edge of
// the track and drive anchorMax.x. That is one float, needs no sprite, and is
// immune to a missing/incorrectly-imported texture.
//
// Progress is stitched from three phases that FishNet/WorldGenerator don't share any
// common unit for:
//   1. FishNet's own scene-load percent (SceneManager.OnLoadPercentChange) — usually quick.
//   2. WorldGenerator's world-gen percent (WorldGenerator.Progress01) — the slower part.
//   3. WorldRestore's rebuild of a loaded save — nothing at all for a new world.
// Call LoadingScreenController.Show() right before starting the host/scene load.
using FishNet;
using FishNet.Managing.Scened;
using UnityEngine;
using UnityEngine.UI;

public class LoadingScreenController : MonoBehaviour
{
    static LoadingScreenController _instance;

    const float SceneLoadWeight = 0.20f;
    const float WorldGenWeight  = 0.65f;
    const float RestoreWeight   = 0.15f;
    const float HoldAtFullSecondsBeforeHide = 0.35f; // brief pause at 100% so it doesn't vanish instantly

    /// <summary>
    /// How fast the displayed bar chases the real value, in bar-fractions per
    /// second. Real progress arrives in jumps — a chunk phase completing moves
    /// it several percent in one frame — and a bar that teleports reads as
    /// broken even when it is correct.
    /// </summary>
    const float BarCatchUpPerSecond = 1.6f;

    RectTransform barFill;
    Text  statusLabel;
    Text  percentLabel;

    float sceneLoadPercent;
    bool  sceneQueueDone;
    bool  hiding;

    /// <summary>Smoothed value actually drawn. Only ever moves forward.</summary>
    float shownProgress;

    public static void Show()
    {
        if (_instance != null) return; // already up — don't double-create
        var go = new GameObject("LoadingScreenController");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<LoadingScreenController>();
    }

    /// <summary>Force-dismiss immediately — used when a connection attempt fails before any
    /// scene ever starts loading, so the bar doesn't sit stuck on-screen forever.</summary>
    public static void Hide()
    {
        if (_instance != null) Destroy(_instance.gameObject);
        _instance = null;
    }

    void Awake()
    {
        BuildUI();

        var sm = InstanceFinder.NetworkManager != null ? InstanceFinder.NetworkManager.SceneManager : null;
        if (sm != null)
        {
            sm.OnLoadPercentChange += OnLoadPercentChange;
            sm.OnQueueEnd          += OnSceneQueueEnd;
        }
    }

    void OnDestroy()
    {
        var sm = InstanceFinder.NetworkManager != null ? InstanceFinder.NetworkManager.SceneManager : null;
        if (sm != null)
        {
            sm.OnLoadPercentChange -= OnLoadPercentChange;
            sm.OnQueueEnd          -= OnSceneQueueEnd;
        }
        if (_instance == this) _instance = null;
    }

    void OnLoadPercentChange(SceneLoadPercentEventArgs args) => sceneLoadPercent = args.Percent;
    void OnSceneQueueEnd() => sceneQueueDone = true;

    void Update()
    {
        if (hiding)
        {
            // Keep animating to 100% during the hold, so the bar visibly
            // finishes rather than being cut off mid-sweep.
            Advance(1f);
            return;
        }

        float target = ResolveProgress(out string status);

        Advance(target);
        if (statusLabel != null) statusLabel.text = status;
    }

    /// <summary>
    /// The real progress value, and the label that goes with it.
    ///
    /// Each phase is reported on its own scale by whoever owns it, so this is
    /// where they are mapped onto one bar. The phases are deliberately NOT
    /// interchangeable: scene load is fast and coarse, generation is slow and
    /// fine-grained, restore only exists when loading a save.
    /// </summary>
    float ResolveProgress(out string status)
    {
        if (!sceneQueueDone)
        {
            status = "Loading world…";
            return Mathf.Clamp01(sceneLoadPercent) * SceneLoadWeight;
        }

        var wg = WorldGenerator.Instance;

        if (wg == null)
        {
            // Scene is in, but WorldGenerator hasn't run its Awake/Start yet.
            status = "Preparing world…";
            return SceneLoadWeight;
        }

        if (!wg.IsComplete)
        {
            // WorldGenerator names its own phase ("Building terrain…",
            // "Placing resources…") so the label matches what is actually slow,
            // rather than saying one thing for eight seconds.
            status = wg.PhaseLabel;
            return SceneLoadWeight + Mathf.Clamp01(wg.Progress01) * WorldGenWeight;
        }

        if (wg.IsRestoring)
        {
            status = "Rebuilding your world…";
            return SceneLoadWeight + WorldGenWeight
                 + Mathf.Clamp01(WorldRestore.Progress01) * RestoreWeight;
        }

        status = "Ready!";
        hiding = true;
        Invoke(nameof(HideAndDestroy), HoldAtFullSecondsBeforeHide);
        return 1f;
    }

    /// <summary>
    /// Moves the drawn bar toward the target. Monotonic on purpose: a phase
    /// weight can briefly make the true value dip (generation reports 0 for a
    /// frame before it knows its chunk count) and a bar that goes backwards
    /// looks like a fault.
    /// </summary>
    void Advance(float target)
    {
        target = Mathf.Clamp01(target);
        if (target > shownProgress)
        {
            // unscaledDeltaTime: a loading screen must keep animating even if
            // something has set timeScale to 0.
            shownProgress = Mathf.MoveTowards(shownProgress, target,
                                              BarCatchUpPerSecond * Time.unscaledDeltaTime);
            // Never lag so far behind that the bar looks stuck on a long phase.
            if (target - shownProgress > 0.25f) shownProgress = target - 0.25f;
        }

        SetBar(shownProgress);
    }

    void HideAndDestroy() => Destroy(gameObject);

    /// <summary>
    /// Drives the fill by WIDTH, not by Image.fillAmount — see the note at the
    /// top of the file. anchorMin stays pinned to the track's left edge, so
    /// setting anchorMax.x to t makes the fill exactly t of the track wide at
    /// any resolution, with no sprite involved.
    /// </summary>
    void SetBar(float t)
    {
        if (barFill == null) return;
        t = Mathf.Clamp01(t);

        barFill.anchorMin = new Vector2(0f, 0f);
        barFill.anchorMax = new Vector2(t,  1f);

        if (percentLabel != null) percentLabel.text = $"{Mathf.RoundToInt(t * 100f)}%";
    }

    // ── UI builder (mirrors MainMenuManager's runtime-UI style) ────────────────

    void BuildUI()
    {
        var canvasGo = new GameObject("LoadingCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100; // above the main menu canvas (sortingOrder 10)
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var root = canvas.GetComponent<RectTransform>();

        var bg = MakeImage(root, "Background", Color.black);
        Fill(bg.rectTransform);

        var title = MakeText(root, "FarmOS", 40, TextAnchor.MiddleCenter, new Vector2(0, 80));
        title.color = Color.white;

        // Bar track (empty)
        var trackGo = new GameObject("BarTrack", typeof(RectTransform));
        trackGo.transform.SetParent(root, false);
        var trackRt = trackGo.GetComponent<RectTransform>();
        trackRt.anchorMin = trackRt.anchorMax = new Vector2(0.5f, 0.5f);
        trackRt.sizeDelta = new Vector2(500, 28);
        trackRt.anchoredPosition = new Vector2(0, 0);
        var trackImg = trackGo.AddComponent<Image>();
        trackImg.color = new Color(0.2f, 0.2f, 0.2f);

        // Inset frame so the fill reads as sitting inside the track.
        var innerGo = new GameObject("BarInner", typeof(RectTransform));
        innerGo.transform.SetParent(trackGo.transform, false);
        var innerRt = innerGo.GetComponent<RectTransform>();
        Fill(innerRt, new Vector2(4, 4));

        // Fill: a plain Image whose RECT is resized. No sprite, no fill mode,
        // nothing that can silently do nothing.
        var fillGo = new GameObject("BarFill", typeof(RectTransform));
        fillGo.transform.SetParent(innerGo.transform, false);
        barFill = fillGo.GetComponent<RectTransform>();
        barFill.anchorMin = new Vector2(0f, 0f);
        barFill.anchorMax = new Vector2(0f, 1f);
        barFill.pivot     = new Vector2(0f, 0.5f);
        barFill.offsetMin = Vector2.zero;
        barFill.offsetMax = Vector2.zero;

        var fillImg = fillGo.AddComponent<Image>();
        fillImg.color = new Color(0.9f, 0.65f, 0.15f); // matches the orange hotbar-selection accent

        // To the RIGHT of the track, not on top of it: over the bar the number
        // sits on dark track at 0% and on bright orange at 100%, so no single
        // colour stays readable through the sweep.
        percentLabel = MakeText(root, "0%", 17, TextAnchor.MiddleLeft, new Vector2(288, 0));
        percentLabel.rectTransform.sizeDelta = new Vector2(90, 28);
        percentLabel.rectTransform.pivot     = new Vector2(0f, 0.5f);
        percentLabel.color = new Color(0.75f, 0.75f, 0.75f);

        statusLabel = MakeText(root, "Loading world…", 20, TextAnchor.MiddleCenter, new Vector2(0, -40));
        statusLabel.color = new Color(0.8f, 0.8f, 0.8f);

        var hint = MakeText(root, "", 14, TextAnchor.MiddleCenter, new Vector2(0, -78));
        hint.color = new Color(0.45f, 0.45f, 0.45f);
        SaveManager sm = SaveManager.Instance;
        if (sm != null && sm.PendingRestore != null)
            hint.text = $"{sm.ActiveWorldName} — {sm.PendingRestore.BlockCount} blocks to rebuild";
    }

    static Image MakeImage(RectTransform parent, string name, Color color)
    {
        var go  = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static Text MakeText(RectTransform parent, string content, int size, TextAnchor anchor, Vector2 pos)
    {
        var go = new GameObject("Text_" + content, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(600, 60);
        rt.anchoredPosition = pos;
        var txt = go.AddComponent<Text>();
        txt.text      = content;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = size;
        txt.alignment = anchor;
        txt.color     = Color.white;
        txt.raycastTarget = false;
        return txt;
    }

    static void Fill(RectTransform rt, Vector2 padding = default)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(padding.x, padding.y);
        rt.offsetMax = new Vector2(-padding.x, -padding.y);
    }
}
