// Scripts/Player/PlayerCamera.cs
// Attach to the root of the Player prefab.
// Handles first-person and third-person camera, mouse look, and
// local/remote player separation in multiplayer.
using UnityEngine;

public class PlayerCamera : MonoBehaviour
{
    public static PlayerCamera Instance { get; private set; }

    [Header("Sensitivity")]
    public float mouseSensitivity = 0.1f;
    public float maxLookUp        =  80f;
    public float maxLookDown      = -80f;

    [Header("Third Person")]
    [Tooltip("Current camera distance. X pushes it out, C pulls it in.")]
    public float tpDistance    = 4f;
    public float tpHeight      = 1.5f;
    public float tpSmoothSpeed = 10f;
    public LayerMask tpCollisionMask;

    [Header("Camera Distance (X out / C in)")]
    [Tooltip("Metres per second while holding X or C.")]
    public float zoomSpeed   = 6f;
    [Tooltip("Furthest the camera can pull back.")]
    public float maxDistance = 10f;
    [Tooltip("Closest third-person distance; pulling in past this snaps to first person.")]
    public float minDistance = 1.5f;

    [Header("Aiming down sights")]
    [Tooltip("Field of view while aiming.")]
    [Range(10f, 60f)] public float aimFieldOfView = 45f;
    [Tooltip("Seconds to raise or lower the weapon.")]
    [Min(0.01f)] public float aimTime = 0.14f;

    // ── Runtime state ─────────────────────────────────────────────────────────
    public bool      IsFirstPerson { get; private set; } = true;
    public Transform ActiveCameraTransform => cam != null ? cam.transform : null;

    private Camera    cam;       // the actual Unity Camera component
    private Transform fpMount;   // child transform — eye-height offset
    private float     xRotation; // accumulated pitch (up/down)
    private float     yRotation; // accumulated yaw  (left/right)
    private bool      active;    // true only for the local player

    // ── Aiming down sights ────────────────────────────────────────────────────

    /// <summary>0 = hip, 1 = fully aimed. Eased; for the zoom, the mouse and the held model.</summary>
    public float Aim01 { get; private set; }
    public bool IsAiming { get; private set; }
    private bool backToThirdPerson;
    private float hipFieldOfView = 60f;

    /// <summary>
    /// Raise or lower the sights. From third person this goes through the
    /// player's eyes and back out again afterwards.
    /// </summary>
    public void SetAiming(bool on)
    {
        if (on == IsAiming || !active) return;
        IsAiming = on;
        if (on)
        {
            backToThirdPerson = !IsFirstPerson;
            if (backToThirdPerson) SetFirstPerson(true);
        }
        else if (backToThirdPerson)
        {
            backToThirdPerson = false;
            SetFirstPerson(false);
        }
    }

    private void UpdateAim()
    {
        Aim01 = Mathf.MoveTowards(Aim01, IsAiming ? 1f : 0f, Time.deltaTime / aimTime);
        cam.fieldOfView = Mathf.Lerp(hipFieldOfView, aimFieldOfView, Mathf.SmoothStep(0f, 1f, Aim01));
    }

    // ── Setup ─────────────────────────────────────────────────────────────────

    void Awake()
    {
        // Build the FPMount + Camera hierarchy regardless of network state
        // so that ActiveCameraTransform is never null even before activation.
        EnsureHierarchy();
    }

    void Start()
    {
        // Offline / editor testing: no PlayerInventory → activate immediately
        if (GetComponent<PlayerInventory>() == null)
            Activate();
    }

    /// <summary>Called by PlayerInventory.OnStartClient once IsOwner is valid.</summary>
    public void OnNetworkReady(bool isOwner)
    {
        if (isOwner)
            Activate();
        else
        {
            cam.enabled = false; // remote player — hide their camera
            enabled = false;
        }
    }

    private void Activate()
    {
        Instance    = this;
        active      = true;
        cam.enabled = true;
        cam.tag     = "MainCamera";
        yRotation   = transform.eulerAngles.y; // start from current facing
        UICursorState.Refresh();
        SetFirstPerson(true);
    }

    // ── Per-frame ─────────────────────────────────────────────────────────────

    void Update()
    {
        if (!active) return;

        // Every window that frees the pointer (chest, drone, laptop, pause, ...)
        // also stops mouse-look. UICursorState owns the cursor lock itself — this
        // used to re-lock it every frame and only knew about three windows, so a
        // chest freed the cursor while the head kept turning.
        if (UICursorState.WantsPointer) return;

        if (!IsAiming)      // aiming owns the view until it's let go
        {
            if (InputManager.Instance.ToggleCameraPressed)
                SetFirstPerson(!IsFirstPerson);

            HandleCameraDistance();
        }
        HandleMouseLook();
    }

    void LateUpdate()
    {
        if (!active) return;
        UpdateAim();
        if (!IsFirstPerson) UpdateThirdPersonCamera();
    }

    // ── Camera distance (X = back, C = closer) ────────────────────────────────

    void HandleCameraDistance()
    {
        float zoom = InputManager.Instance.CameraZoom;
        if (Mathf.Abs(zoom) < 0.01f) return;

        // Pushing out from first person drops straight into third person at the
        // closest over-the-shoulder distance; pulling in past it snaps back.
        if (IsFirstPerson)
        {
            if (zoom <= 0f) return;
            tpDistance = minDistance;
            SetFirstPerson(false);
            return;
        }

        tpDistance += zoom * zoomSpeed * Time.deltaTime;

        if (tpDistance < minDistance)
        {
            tpDistance = minDistance;
            SetFirstPerson(true);
            return;
        }

        tpDistance = Mathf.Min(tpDistance, maxDistance);
    }

    // ── Mouse look ────────────────────────────────────────────────────────────

    void HandleMouseLook()
    {
        Vector2 look = InputManager.Instance.LookInput * mouseSensitivity;
        look *= cam.fieldOfView / hipFieldOfView;      // zoomed in, the same hand movement covers the same part of the screen

        yRotation += look.x;
        xRotation =  Mathf.Clamp(xRotation - look.y, maxLookDown, maxLookUp);

        // Use world rotation so a spawner parent doesn't offset us
        transform.rotation = Quaternion.Euler(0f, yRotation, 0f);

        // In third person the camera is unparented, so localRotation IS world
        // rotation — writing pitch-only there would swing its forward to +Z for
        // the whole Update phase, and everything that raycasts from the camera
        // (block placement, tools) would aim at nothing.
        if (IsFirstPerson)
            cam.transform.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
        else
            cam.transform.rotation = Quaternion.Euler(xRotation, yRotation, 0f);
    }

    // ── First / Third person ──────────────────────────────────────────────────

    void SetFirstPerson(bool fp)
    {
        IsFirstPerson = fp;

        if (fp)
        {
            cam.transform.SetParent(fpMount);
            cam.transform.localPosition = Vector3.zero;
            // don't reset localRotation — HandleMouseLook owns it
        }
        else
        {
            cam.transform.SetParent(null);

            // Start from the shoulder position instead of lerping in from
            // wherever the camera happened to be left.
            cam.transform.position = ThirdPersonTarget(out Vector3 pivot);
            cam.transform.LookAt(pivot);
        }
    }

    Vector3 ThirdPersonTarget(out Vector3 pivot)
    {
        pivot = transform.position + Vector3.up * tpHeight;

        // Orbit from the accumulated look angles rather than the camera's own
        // forward — LateUpdate re-aims the camera every frame, so feeding that
        // back in would let the rig drift.
        Quaternion orbit = Quaternion.Euler(xRotation, yRotation, 0f);
        Vector3 desired = pivot - orbit * Vector3.forward * tpDistance;

        if (Physics.Linecast(pivot, desired, out RaycastHit hit, tpCollisionMask))
            desired = hit.point + hit.normal * 0.2f;

        return desired;
    }

    void UpdateThirdPersonCamera()
    {
        Vector3 desired = ThirdPersonTarget(out Vector3 pivot);

        cam.transform.position = Vector3.Lerp(cam.transform.position, desired,
                                              Time.deltaTime * tpSmoothSpeed);
        cam.transform.LookAt(pivot);
    }

    // ── Hierarchy setup ───────────────────────────────────────────────────────

    void EnsureHierarchy()
    {
        // FPMount — a child of this transform for pitch rotation
        fpMount = transform.Find("FPMount");
        if (fpMount == null)
        {
            var go = new GameObject("FPMount");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.7f, 0f);
            fpMount = go.transform;
        }

        // Camera — child of FPMount
        cam = fpMount.GetComponentInChildren<Camera>();
        if (cam == null)
        {
            // Check if there's a camera anywhere else on the prefab
            cam = GetComponentInChildren<Camera>();
            if (cam != null)
            {
                cam.transform.SetParent(fpMount, false);
                cam.transform.localPosition = Vector3.zero;
                cam.transform.localRotation = Quaternion.identity;
            }
        }

        if (cam == null)
        {
            // Create one from scratch
            var camGo = new GameObject("PlayerCam");
            camGo.transform.SetParent(fpMount, false);
            camGo.transform.localPosition = Vector3.zero;
            cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
        }

        hipFieldOfView = cam.fieldOfView;

        // Start disabled — Activate() enables it for the local player
        cam.enabled = false;
    }

    // ── Cursor ────────────────────────────────────────────────────────────────

    // Cursor lock/visibility is owned by UICursorState (one place, every window).
}
