// Scripts/UI/LoadingScreenController.cs
// Full-screen "mounting world" overlay shown while going from the main menu into
// GameWorld. Styled like the boot screen (FarmOS logo, thin bar, status line).
//
// The UI is a PREFAB — Assets/Resources/UI/LoadingScreen.prefab, made by
// FarmOS ▸ UI ▸ Build OS Shell — so it can be edited in the editor. Show()
// instantiates it and keeps it alive across the scene load (DontDestroyOnLoad).
//
// WHY THE BAR IS SIZED, NOT FILLED
// An Image with Type.Filled does nothing without a sprite (Unity's fill modes
// live in the sprite mesh generator), which is how the old bar sat full and
// never moved. The fill rect is anchored to the track's left edge and its
// anchorMax.x is driven instead: one float, no sprite involved.
//
// Progress is stitched from three phases that share no common unit:
//   1. FishNet's scene-load percent (SceneManager.OnLoadPercentChange) — quick.
//   2. WorldGenerator's world-gen percent (WorldGenerator.Progress01) — the slow part.
//   3. WorldRestore's rebuild of a loaded save — nothing at all for a new world.
// Call LoadingScreenController.Show() right before starting the host/scene load.
using FishNet;
using FishNet.Managing.Scened;
using UnityEngine;
using UnityEngine.UI;

public class LoadingScreenController : MonoBehaviour
{
    public const string PrefabPath = "UI/LoadingScreen";   // under a Resources folder

    static LoadingScreenController _instance;

    const float SceneLoadWeight = 0.20f;
    const float WorldGenWeight  = 0.65f;
    const float RestoreWeight   = 0.15f;
    const float HoldAtFullSecondsBeforeHide = 0.35f; // brief pause at 100% so it doesn't vanish instantly
    const float FadeOutSeconds = 0.35f;

    /// <summary>
    /// How fast the drawn bar chases the real value, in bar-fractions per second.
    /// Real progress arrives in jumps, and a bar that teleports reads as broken.
    /// </summary>
    const float BarCatchUpPerSecond = 1.6f;

    [Header("Prefab references")]
    public CanvasGroup group;
    public RectTransform barFill;     // anchored left; anchorMax.x is driven
    public Text statusLabel;
    public Text percentLabel;
    public Text worldLabel;           // "Island of Bolts · 1,840 blocks to rebuild"

    float sceneLoadPercent;
    bool  sceneQueueDone;
    bool  hiding;
    float fadeTimer = -1f;

    /// <summary>Smoothed value actually drawn. Only ever moves forward.</summary>
    float shownProgress;

    public static void Show()
    {
        if (_instance != null) return; // already up — don't double-create

        var prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[LoadingScreen] Missing Resources/{PrefabPath}.prefab. Run FarmOS ▸ UI ▸ Build OS Shell.");
            return;
        }

        GameObject go = Instantiate(prefab);
        go.name = "LoadingScreen";
        DontDestroyOnLoad(go);
        _instance = go.GetComponent<LoadingScreenController>();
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
        SetBar(0f);
        if (statusLabel != null) statusLabel.text = "Loading world…";

        if (worldLabel != null)
        {
            SaveManager sm = SaveManager.Instance;
            worldLabel.text = sm == null ? "" :
                sm.PendingRestore != null
                    ? $"{sm.ActiveWorldName}  ·  {sm.PendingRestore.BlockCount:N0} blocks to rebuild"
                    : sm.ActiveWorldName;
        }

        var sm2 = InstanceFinder.NetworkManager != null ? InstanceFinder.NetworkManager.SceneManager : null;
        if (sm2 != null)
        {
            sm2.OnLoadPercentChange += OnLoadPercentChange;
            sm2.OnQueueEnd          += OnSceneQueueEnd;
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
        if (fadeTimer >= 0f)
        {
            fadeTimer += Time.unscaledDeltaTime;
            if (group != null) group.alpha = 1f - Mathf.Clamp01(fadeTimer / FadeOutSeconds);
            if (fadeTimer >= FadeOutSeconds) Destroy(gameObject);
            return;
        }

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
    /// The real progress value, and the label that goes with it. Each phase is
    /// reported on its own scale by whoever owns it; this maps them onto one bar.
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
            // "Placing resources…") so the label matches what is actually slow.
            status = wg.PhaseLabel;
            return SceneLoadWeight + Mathf.Clamp01(wg.Progress01) * WorldGenWeight;
        }

        if (wg.IsRestoring)
        {
            status = "Rebuilding your world…";
            return SceneLoadWeight + WorldGenWeight
                 + Mathf.Clamp01(WorldRestore.Progress01) * RestoreWeight;
        }

        status = "Ready";
        hiding = true;
        Invoke(nameof(BeginFadeOut), HoldAtFullSecondsBeforeHide);
        return 1f;
    }

    /// <summary>
    /// Moves the drawn bar toward the target. Monotonic on purpose: a phase
    /// weight can briefly make the true value dip, and a bar that goes
    /// backwards looks like a fault.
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

    void BeginFadeOut()
    {
        if (group != null) group.blocksRaycasts = false;
        fadeTimer = 0f;
    }

    void SetBar(float t)
    {
        t = Mathf.Clamp01(t);
        if (barFill != null)
        {
            barFill.anchorMin = new Vector2(0f, 0f);
            barFill.anchorMax = new Vector2(t,  1f);
        }
        if (percentLabel != null) percentLabel.text = $"{Mathf.RoundToInt(t * 100f)}%";
    }
}
