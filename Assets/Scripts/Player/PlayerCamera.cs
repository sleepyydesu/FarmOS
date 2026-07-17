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
    public float tpDistance    = 4f;
    public float tpHeight      = 1.5f;
    public float tpSmoothSpeed = 10f;
    public LayerMask tpCollisionMask;

    // ── Runtime state ─────────────────────────────────────────────────────────
    public bool      IsFirstPerson { get; private set; } = true;
    public Transform ActiveCameraTransform => cam != null ? cam.transform : null;

    private Camera    cam;       // the actual Unity Camera component
    private Transform fpMount;   // child transform — eye-height offset
    private float     xRotation; // accumulated pitch (up/down)
    private float     yRotation; // accumulated yaw  (left/right)
    private bool      active;    // true only for the local player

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
        LockCursor(true);
        SetFirstPerson(true);
    }

    // ── Per-frame ─────────────────────────────────────────────────────────────

    void Update()
    {
        if (!active) return;

        bool uiOpen = LaptopUI.IsOpen || InventorySystem.IsInventoryOpen || PartMenuUI.IsOpen;
        LockCursor(!uiOpen);
        if (uiOpen) return;

        if (InputManager.Instance.ToggleCameraPressed)
            SetFirstPerson(!IsFirstPerson);

        HandleMouseLook();
    }

    void LateUpdate()
    {
        if (!active || IsFirstPerson) return;
        UpdateThirdPersonCamera();
    }

    // ── Mouse look ────────────────────────────────────────────────────────────

    void HandleMouseLook()
    {
        Vector2 look = InputManager.Instance.LookInput * mouseSensitivity;

        yRotation += look.x;
        xRotation =  Mathf.Clamp(xRotation - look.y, maxLookDown, maxLookUp);

        // Use world rotation so a spawner parent doesn't offset us
        transform.rotation          = Quaternion.Euler(0f,        yRotation, 0f);
        cam.transform.localRotation = Quaternion.Euler(xRotation, 0f,        0f);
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
        }
    }

    void UpdateThirdPersonCamera()
    {
        Vector3 pivot   = transform.position + Vector3.up * tpHeight;
        Vector3 desired = pivot - transform.forward * tpDistance + Vector3.up * tpHeight * 0.5f;

        if (Physics.Linecast(pivot, desired, out RaycastHit hit, tpCollisionMask))
            desired = hit.point + hit.normal * 0.2f;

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

        // Start disabled — Activate() enables it for the local player
        cam.enabled = false;
    }

    // ── Cursor ────────────────────────────────────────────────────────────────

    void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible   = !locked;
    }
}
