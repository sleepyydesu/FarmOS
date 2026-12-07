// Scripts/UI/Shell/GameWindow.cs
// The game, presented as an app window on the OS desktop.
//
//   ENTERING A WORLD  The world loads behind a window on the desktop that shows
//                     the FarmOS progress bar. Near the end the loading panel
//                     fades, revealing the real game inside the window, and the
//                     window zooms out to fill the screen.
//   ESC               The reverse: the full-screen game shrinks into a framed,
//                     slightly darker window with the desktop's top bar and dock
//                     around it. Esc again (or a click on the game) zooms back.
//
// HOW THE GAME GETS INTO THE WINDOW
// It isn't a screenshot or a render texture. Every game camera's viewport
// (Camera.rect) is set to the window's content rect each frame, so the world
// is genuinely rendered in that rectangle and keeps running. A backdrop camera
// clears the rest of the screen to the desktop colour behind it.
//
// THE BACKDROP CAMERA ALSO RUNS ON ITS OWN whenever no game camera covers the
// whole screen — e.g. between the menu scene unloading and the player camera
// spawning. Without it the editor shows "No cameras rendering" and a build
// shows smeared garbage behind the UI for that moment.
using System;
using System.Collections;
using FishNet;
using FishNet.Managing.Scened;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class GameWindow : MonoBehaviour
    {
        public enum State { Hidden, Loading, Revealing, Full, ZoomingOut, Framed, ZoomingIn }

        [Header("Frame")]
        public DesktopShell desktop;
        public RectTransform frame;            // stretch-anchored; offsets = inset
        public CanvasGroup frameGroup;
        public RectTransform header;
        public CanvasGroup headerGroup;
        public Text titleText;
        public RectTransform viewport;         // where the game is rendered
        public Image viewportDim;              // "a little darker" when framed; click = back to game
        public Button viewportButton;

        [Header("Loading panel (inside the viewport)")]
        public CanvasGroup loadingGroup;
        public RectTransform barFill;
        public Text statusLabel;
        public Text percentLabel;
        public Text worldLabel;

        [Header("Geometry (px at 1920×1080: left, bottom, right, top)")]
        public Vector4 loadingInset = new Vector4(360f, 190f, 360f, 170f);
        public Vector4 framedInset  = new Vector4(28f, 96f, 28f, 44f);
        public float headerHeight = 36f;

        [Header("Feel")]
        public float revealSeconds = 0.35f;
        public float zoomSeconds = 0.5f;
        [Range(0f, 1f)] public float framedDim = 0.3f;
        public Color backdropColor = new Color(0.05f, 0.07f, 0.065f, 1f);

        public State Current { get; private set; } = State.Hidden;

        /// <summary>Mid-load or mid-animation: the desktop shouldn't react to Esc or mode changes.</summary>
        public bool IsBusy => Current == State.Loading || Current == State.Revealing
                           || Current == State.ZoomingOut || Current == State.ZoomingIn;

        /// <summary>The world has finished loading and the zoom-in has landed.</summary>
        public event Action Entered;
        /// <summary>The player clicked the framed game.</summary>
        public event Action GameClicked;

        private Camera backdrop;
        private bool forceBackdrop;    // framed / zooming: backdrop clears around the game
        private bool framedViewport;   // game cameras follow the viewport rect
        private readonly Camera[] cameraBuffer = new Camera[32];
        private Coroutine anim;

        // loading progress (moved from the old full-screen loading screen)
        private const float SceneLoadWeight = 0.20f, WorldGenWeight = 0.65f, RestoreWeight = 0.15f;
        private const float BarCatchUpPerSecond = 1.6f;
        private float sceneLoadPercent, shownProgress;
        private bool sceneQueueDone, subscribed;

        private void Awake()
        {
            if (viewportButton != null) viewportButton.onClick.AddListener(() =>
            {
                if (Current == State.Framed) GameClicked?.Invoke();
            });
        }

        private void OnDestroy() => Unsubscribe();

        // ══════════════════════════════════════════════════════════════════
        //  Entering a world
        // ══════════════════════════════════════════════════════════════════

        public void BeginLoading(string title, string subtitle)
        {
            StopAnim();
            Current = State.Loading;
            titleText.text = title;
            worldLabel.text = subtitle ?? "";
            statusLabel.text = "Loading world…";
            sceneLoadPercent = shownProgress = 0f;
            sceneQueueDone = false;
            SetBar(0f);
            Subscribe();

            loadingGroup.alpha = 1f;
            frameGroup.blocksRaycasts = true;
            viewportDim.color = new Color(0f, 0f, 0f, 0f);
            viewportDim.raycastTarget = false;
            SetGeometry(loadingInset, 1f);   // the frame sits just under the window layer, dock and top bar (see builder)

            anim = StartCoroutine(CoOpen());
        }

        /// <summary>A join failed before any scene loaded.</summary>
        public void Abort() => ResetToHidden();

        private IEnumerator CoOpen()
        {
            frameGroup.alpha = 0f;
            frame.localScale = Vector3.one * 0.94f;
            yield return ShellAnim.Tween(0.2f, k =>
            {
                frameGroup.alpha = k;
                float s = Mathf.Lerp(0.94f, 1f, k);
                frame.localScale = new Vector3(s, s, 1f);
            });
            anim = null;
        }

        private void Update()
        {
            if (Current != State.Loading && Current != State.Revealing) return;

            if (Current == State.Revealing) { Advance(1f); return; }

            float target = ResolveProgress(out string status, out bool ready);
            statusLabel.text = status;
            if (ready && anim == null) anim = StartCoroutine(CoRevealAndZoom());
            Advance(target);
        }

        private void LateUpdate()
        {
            // Cameras can appear at any time (the player camera is created when
            // the player spawns), so the viewport is re-applied every frame.
            if (framedViewport) ApplyViewportToCameras();

            EnsureBackdrop();
            bool want = forceBackdrop || !AnyFullScreenGameCamera();
            if (backdrop.enabled != want) backdrop.enabled = want;
        }

        private bool AnyFullScreenGameCamera()
        {
            int n = Camera.GetAllCameras(cameraBuffer);
            for (int i = 0; i < n; i++)
            {
                Camera c = cameraBuffer[i];
                if (c == backdrop || c.targetTexture != null || c.cameraType != CameraType.Game) continue;
                Rect r = c.rect;
                if (r.xMin <= 0f && r.yMin <= 0f && r.xMax >= 1f && r.yMax >= 1f) return true;
            }
            return false;
        }

        private IEnumerator CoRevealAndZoom()
        {
            Current = State.Revealing;
            Unsubscribe();

            // 1. The loading panel and the desktop wallpaper fade; the real game
            //    shows through, drawn inside the window.
            SetBackdrop(true);
            framedViewport = true;
            ApplyViewportToCameras();
            yield return ShellAnim.Tween(revealSeconds, k =>
            {
                loadingGroup.alpha = 1f - k;
                desktop.SetMenuBackgroundAlpha(1f - k);
            }, ShellAnim.EaseInOut);

            // 2. Zoom: the window grows to fill the screen; the desktop's top bar
            //    and dock fade away.
            yield return Zoom(loadingInset, Vector4.zero, 1f, 0f, 0f, 0f, 1f, 0f);

            framedViewport = false;
            ResetCameras();
            SetBackdrop(false);
            HideFrame();
            Current = State.Full;
            anim = null;
            Entered?.Invoke();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Esc: zoom out to the desktop / back in
        // ══════════════════════════════════════════════════════════════════

        public void ZoomOut()
        {
            // Hidden = the game was started without the loading window (e.g. Play
            // pressed in the GameWorld scene); it's full screen all the same.
            if (Current != State.Full && Current != State.Hidden) return;
            StopAnim();
            anim = StartCoroutine(CoZoomOut());
        }

        public void ZoomIn(Action done)
        {
            if (Current != State.Framed) { done?.Invoke(); return; }
            StopAnim();
            anim = StartCoroutine(CoZoomIn(done));
        }

        private IEnumerator CoZoomOut()
        {
            Current = State.ZoomingOut;
            loadingGroup.alpha = 0f;
            frameGroup.alpha = 1f;
            frameGroup.blocksRaycasts = true;
            frame.localScale = Vector3.one;
            SetBackdrop(true);
            framedViewport = true;

            yield return Zoom(Vector4.zero, framedInset, 0f, 1f, 0f, framedDim, 0f, 1f);

            viewportDim.raycastTarget = true;
            Current = State.Framed;
            anim = null;
        }

        private IEnumerator CoZoomIn(Action done)
        {
            Current = State.ZoomingIn;
            viewportDim.raycastTarget = false;

            yield return Zoom(framedInset, Vector4.zero, 1f, 0f, framedDim, 0f, 1f, 0f);

            framedViewport = false;
            ResetCameras();
            SetBackdrop(false);
            HideFrame();
            Current = State.Full;
            anim = null;
            done?.Invoke();
        }

        /// <summary>Leaving a world, or anything else that should drop the game window at once.</summary>
        public void ResetToHidden()
        {
            StopAnim();
            Unsubscribe();
            framedViewport = false;
            ResetCameras();
            SetBackdrop(false);
            HideFrame();
            viewportDim.raycastTarget = false;
            desktop.SetMenuBackgroundAlpha(1f);
            desktop.SetChromeAlpha(1f);
            Current = State.Hidden;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Animation helpers
        // ══════════════════════════════════════════════════════════════════

        private IEnumerator Zoom(Vector4 fromInset, Vector4 toInset, float fromHeader, float toHeader,
                                 float fromDim, float toDim, float fromChrome, float toChrome)
        {
            yield return ShellAnim.Tween(zoomSeconds, k =>
            {
                SetGeometry(Vector4.LerpUnclamped(fromInset, toInset, k), Mathf.Lerp(fromHeader, toHeader, k));
                viewportDim.color = new Color(0f, 0f, 0f, Mathf.Lerp(fromDim, toDim, k));
                desktop.SetChromeAlpha(Mathf.Lerp(fromChrome, toChrome, k));
                if (framedViewport) ApplyViewportToCameras();
            }, ShellAnim.EaseInOut);
        }

        private void SetGeometry(Vector4 inset, float headerT)
        {
            frame.offsetMin = new Vector2(inset.x, inset.y);
            frame.offsetMax = new Vector2(-inset.z, -inset.w);
            float h = headerHeight * Mathf.Clamp01(headerT);
            header.offsetMin = new Vector2(0f, -h);
            viewport.offsetMax = new Vector2(0f, -h);
            headerGroup.alpha = Mathf.Clamp01(headerT);
        }

        /// <summary>Invisible AND click-through, so the hidden header can't block the desktop.</summary>
        private void HideFrame()
        {
            frameGroup.alpha = 0f;
            frameGroup.blocksRaycasts = false;
        }

        private void StopAnim()
        {
            if (anim != null) StopCoroutine(anim);
            anim = null;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Cameras
        // ══════════════════════════════════════════════════════════════════

        private void ApplyViewportToCameras()
        {
            var corners = new Vector3[4];
            viewport.GetWorldCorners(corners);   // screen pixels on an overlay canvas
            float w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            var r = Rect.MinMaxRect(corners[0].x / w, corners[0].y / h, corners[2].x / w, corners[2].y / h);
            SetCameraRects(r);
        }

        private void ResetCameras() => SetCameraRects(new Rect(0f, 0f, 1f, 1f));

        private void SetCameraRects(Rect r)
        {
            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == backdrop || cam.targetTexture != null || cam.cameraType != CameraType.Game) continue;
                if (cam.rect != r) cam.rect = r;
            }
        }

        private void SetBackdrop(bool on)
        {
            EnsureBackdrop();
            forceBackdrop = on;
            backdrop.enabled = on || !AnyFullScreenGameCamera();
        }

        private void EnsureBackdrop()
        {
            if (backdrop != null) return;
            var go = new GameObject("DesktopBackdropCamera");
            DontDestroyOnLoad(go);
            backdrop = go.AddComponent<Camera>();
            backdrop.clearFlags = CameraClearFlags.SolidColor;
            backdrop.backgroundColor = backdropColor;
            backdrop.cullingMask = 0;
            backdrop.depth = -100f;
            backdrop.useOcclusionCulling = false;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Loading progress
        // ══════════════════════════════════════════════════════════════════

        private void Subscribe()
        {
            if (subscribed) return;
            var sm = InstanceFinder.NetworkManager != null ? InstanceFinder.NetworkManager.SceneManager : null;
            if (sm == null) return;
            sm.OnLoadPercentChange += OnLoadPercentChange;
            sm.OnQueueEnd += OnSceneQueueEnd;
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed) return;
            var sm = InstanceFinder.NetworkManager != null ? InstanceFinder.NetworkManager.SceneManager : null;
            if (sm != null)
            {
                sm.OnLoadPercentChange -= OnLoadPercentChange;
                sm.OnQueueEnd -= OnSceneQueueEnd;
            }
            subscribed = false;
        }

        private void OnLoadPercentChange(SceneLoadPercentEventArgs args) => sceneLoadPercent = args.Percent;
        private void OnSceneQueueEnd() => sceneQueueDone = true;

        /// <summary>The real progress and its label. Same phases as the old loading screen.</summary>
        private float ResolveProgress(out string status, out bool ready)
        {
            ready = false;
            if (!sceneQueueDone)
            {
                status = "Loading world…";
                return Mathf.Clamp01(sceneLoadPercent) * SceneLoadWeight;
            }

            var wg = WorldGenerator.Instance;
            if (wg == null) { status = "Preparing world…"; return SceneLoadWeight; }

            if (!wg.IsComplete)
            {
                status = wg.PhaseLabel;
                return SceneLoadWeight + Mathf.Clamp01(wg.Progress01) * WorldGenWeight;
            }

            if (wg.IsRestoring)
            {
                status = "Rebuilding your world…";
                return SceneLoadWeight + WorldGenWeight + Mathf.Clamp01(WorldRestore.Progress01) * RestoreWeight;
            }

            status = "Ready";
            ready = true;
            return 1f;
        }

        /// <summary>Monotonic, smoothed bar (a bar that jumps or goes backwards reads as broken).</summary>
        private void Advance(float target)
        {
            target = Mathf.Clamp01(target);
            if (target > shownProgress)
            {
                shownProgress = Mathf.MoveTowards(shownProgress, target, BarCatchUpPerSecond * Time.unscaledDeltaTime);
                if (target - shownProgress > 0.25f) shownProgress = target - 0.25f;
            }
            SetBar(shownProgress);
        }

        private void SetBar(float t)
        {
            t = Mathf.Clamp01(t);
            barFill.anchorMin = Vector2.zero;
            barFill.anchorMax = new Vector2(t, 1f);
            percentLabel.text = $"{Mathf.RoundToInt(t * 100f)}%";
        }
    }
}
