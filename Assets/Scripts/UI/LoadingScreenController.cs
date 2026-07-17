// Scripts/UI/LoadingScreenController.cs
// Full-screen loading overlay with a progress bar, shown while transitioning from the main
// menu into GameWorld. Built as a DontDestroyOnLoad runtime UI (same code-first style as
// MainMenuManager) rather than a separate LoadingScreen.unity scene — avoids the extra
// complexity of juggling additive FishNet scene loads just to keep something on screen
// during the transition.
//
// Progress is stitched from two phases that FishNet/WorldGenerator don't share any common
// unit for:
//   1. FishNet's own scene-load percent (SceneManager.OnLoadPercentChange) — usually quick.
//   2. WorldGenerator's world-gen percent (WorldGenerator.Progress01) — the slower part.
// Call LoadingScreenController.Show() right before starting the host/scene load.
using FishNet;
using FishNet.Managing.Scened;
using UnityEngine;
using UnityEngine.UI;

public class LoadingScreenController : MonoBehaviour
{
    static LoadingScreenController _instance;

    const float SceneLoadWeight = 0.25f;
    const float WorldGenWeight  = 0.75f;
    const float HoldAtFullSecondsBeforeHide = 0.35f; // brief pause at 100% so it doesn't vanish instantly

    Image barFill;
    Text  statusLabel;

    float sceneLoadPercent;
    bool  sceneQueueDone;
    bool  hiding;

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
        if (hiding) return;

        float progress;
        string status;

        if (!sceneQueueDone)
        {
            progress = sceneLoadPercent * SceneLoadWeight;
            status   = "Loading world...";
        }
        else
        {
            var wg = WorldGenerator.Instance;
            if (wg == null || !wg.IsGenerating && !wg.IsComplete)
            {
                // Scene is in, but WorldGenerator hasn't run its Awake/Start yet this frame.
                progress = SceneLoadWeight;
                status   = "Loading world...";
            }
            else if (!wg.IsComplete)
            {
                progress = SceneLoadWeight + wg.Progress01 * WorldGenWeight;
                status   = "Generating world...";
            }
            else
            {
                progress = 1f;
                status   = "Ready!";
                hiding   = true;
                Invoke(nameof(HideAndDestroy), HoldAtFullSecondsBeforeHide);
            }
        }

        SetBar(progress);
        if (statusLabel != null) statusLabel.text = status;
    }

    void HideAndDestroy() => Destroy(gameObject);

    void SetBar(float t)
    {
        if (barFill != null) barFill.fillAmount = Mathf.Clamp01(t);
    }

    // ── UI builder (mirrors MainMenuManager's runtime-UI style) ────────────────

    void BuildUI()
    {
        var canvasGo = new GameObject("LoadingCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100; // above the main menu canvas (sortingOrder 10)
        canvasGo.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasGo.AddComponent<GraphicRaycaster>();

        var root = canvas.GetComponent<RectTransform>();

        var bg = MakeImage(root, "Background", Color.black);
        Fill(bg.rectTransform);

        var title = MakeText(root, "FarmOS", 40, TextAnchor.MiddleCenter, new Vector2(0, 80));
        title.color = Color.white;

        // Bar track (empty) + bar fill (radial-free horizontal fill via Image.Type.Filled)
        var trackGo = new GameObject("BarTrack", typeof(RectTransform));
        trackGo.transform.SetParent(root, false);
        var trackRt = trackGo.GetComponent<RectTransform>();
        trackRt.anchorMin = trackRt.anchorMax = new Vector2(0.5f, 0.5f);
        trackRt.sizeDelta = new Vector2(500, 28);
        trackRt.anchoredPosition = new Vector2(0, 0);
        var trackImg = trackGo.AddComponent<Image>();
        trackImg.color = new Color(0.2f, 0.2f, 0.2f);

        var fillGo = new GameObject("BarFill", typeof(RectTransform));
        fillGo.transform.SetParent(trackGo.transform, false);
        Fill(fillGo.GetComponent<RectTransform>(), new Vector2(4, 4));
        barFill = fillGo.AddComponent<Image>();
        barFill.color     = new Color(0.9f, 0.65f, 0.15f); // matches the orange hotbar-selection accent
        barFill.type      = Image.Type.Filled;
        barFill.fillMethod = Image.FillMethod.Horizontal;
        barFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        barFill.fillAmount = 0f;

        statusLabel = MakeText(root, "Loading world...", 20, TextAnchor.MiddleCenter, new Vector2(0, -40));
        statusLabel.color = new Color(0.8f, 0.8f, 0.8f);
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
