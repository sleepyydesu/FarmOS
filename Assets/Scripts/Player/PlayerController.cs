// Scripts/Player/PlayerController.cs
using FishNet.Object;
using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class PlayerController : NetworkBehaviour
{
    public static PlayerController Instance { get; private set; }

    [Header("Movement")]
    public float walkSpeed = 5f;
    public float runSpeed = 10f;
    public float jumpHeight = 2f;
    public float gravity = -20f;

    [Header("Ground Check")]
    public Transform groundCheck;
    public float groundRadius = 0.3f;
    public LayerMask groundMask;

    private CharacterController cc;
    private Vector3 velocity;
    private bool isGrounded;

    public bool IsRunning { get; private set; }

    // ── Seated (vehicle driver seat) ──────────────────────────────────────────
    public bool IsSeated => currentSeat != null;
    private DriverSeatBlock currentSeat;

    // Movement is held off until the player has been snapped onto the generated
    // terrain — otherwise gravity accumulates while the world is still building
    // and the player falls through / spawns inside terrain that is higher than
    // the spawn point.
    private bool spawnGrounded;

    // Offline / editor testing (same pattern as PlayerCamera): scenes without a
    // NetworkManager (e.g. TestScene) never spawn network objects, so this
    // controller takes local control instead of waiting for FishNet.
    private bool offlineMode;

    void Awake()
    {
        cc = GetComponent<CharacterController>();

        if (groundCheck == null)
        {
            var gc = new GameObject("GroundCheck");
            gc.transform.SetParent(transform);
            gc.transform.localPosition = new Vector3(0f, -cc.height * 0.5f - 0.05f, 0f);
            groundCheck = gc.transform;
        }
    }

    void Start()
    {
        // Offline / editor testing: without a NetworkManager in the game,
        // FishNet can never spawn us — drive the controller locally.
        if (FishNet.InstanceFinder.NetworkManager == null)
        {
            offlineMode = true;
            Instance = this;
            cc.enabled = true;
            Debug.Log("PlayerController: no NetworkManager found — offline dev mode enabled.");
            StartCoroutine(SnapToTerrainWhenReady());
        }
    }

    public override void OnStartClient()
    {
        // Only the owning client drives this controller
        if (IsOwner) Instance = this;
        cc.enabled = IsOwner; // disable CC on remote players so they don't block physics

        if (IsOwner) StartCoroutine(SnapToTerrainWhenReady());
        else spawnGrounded = true;
    }

    // ── Spawn grounding ───────────────────────────────────────────────────────

    private System.Collections.IEnumerator SnapToTerrainWhenReady()
    {
        spawnGrounded = false;

        // Give WorldGenerator a few frames to register (scene load order).
        for (int i = 0; i < 10 && WorldGenerator.Instance == null; i++)
            yield return null;

        // Scenes with runtime terrain: wait until generation is complete so
        // chunk colliders exist before we place the player on them.
        if (WorldGenerator.Instance != null)
        {
            while (!WorldGenerator.Instance.IsComplete)
                yield return null;
        }

        if (TerrainManager.Instance != null)
        {
            Vector3 p = transform.position;
            float ground = TerrainManager.Instance.SampleHeight(p.x, p.z);

            cc.enabled = false;
            transform.position = new Vector3(p.x, ground + cc.height * 0.5f + 1f, p.z);
            cc.enabled = true;
        }

        velocity = Vector3.zero;
        spawnGrounded = true;
    }

    void Update()
    {
        if (!offlineMode && !IsOwner) return;
        if (!spawnGrounded) return;
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen || PartMenuUI.IsOpen) return;

        if (IsSeated)
        {
            HandleSeated();
            return;
        }

        HandleMovement();
        HandleJump();
        ApplyGravity();
    }

    // ── Vehicle seat ──────────────────────────────────────────────────────────

    /// <summary>Called (locally, on the owner) by DriverSeatBlock when this player becomes its occupant.</summary>
    public void EnterSeat(DriverSeatBlock seat)
    {
        currentSeat = seat;
        velocity = Vector3.zero;
        cc.enabled = false;
    }

    /// <summary>Called (locally, on the owner) when the player leaves the seat.</summary>
    public void ExitSeat(Vector3 exitPosition)
    {
        currentSeat = null;
        cc.enabled = false;                 // ensure teleport isn't blocked by CC
        transform.position = exitPosition;
        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        cc.enabled = true;
        velocity = Vector3.zero;
    }

    void HandleSeated()
    {
        // Follow the seat (the seat may be moving with a vehicle).
        transform.SetPositionAndRotation(
            currentSeat.SeatAnchorPosition, currentSeat.SeatAnchorRotation);

        // Drive input → server (server-authoritative vehicle physics).
        Vector2 move = InputManager.Instance.MoveInput;
        bool brake = InputManager.Instance.JumpPressed || InputManager.Instance.IsSprinting;
        VehicleManager.Instance?.SendDriveInput(currentSeat, move, brake);

        // E exits the seat.
        if (InputManager.Instance.InteractPressed)
            VehicleManager.Instance?.RequestExitSeat(currentSeat);
    }

    void HandleMovement()
    {
        Vector2 input = InputManager.Instance.MoveInput;
        IsRunning = InputManager.Instance.IsSprinting;
        float speed = IsRunning ? runSpeed : walkSpeed;

        Transform cam = PlayerCamera.Instance?.ActiveCameraTransform ?? transform;
        Vector3 forward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        Vector3 right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;

        Vector3 move = (forward * input.y + right * input.x) * speed;
        cc.Move(move * Time.deltaTime);

        // rotate player toward movement in TP mode
        if (PlayerCamera.Instance != null && !PlayerCamera.Instance.IsFirstPerson && move.magnitude > 0.1f)
        {
            Quaternion targetRot = Quaternion.LookRotation(move);
            transform.rotation = Quaternion.Slerp(
                transform.rotation, targetRot, Time.deltaTime * 10f);
        }
    }

    void HandleJump()
    {
        isGrounded = Physics.CheckSphere(
            groundCheck.position, groundRadius, groundMask);

        if (isGrounded && velocity.y < 0f)
            velocity.y = -2f;  // small downward force to keep grounded

        if (InputManager.Instance.JumpPressed && isGrounded)
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
    }

    void ApplyGravity()
    {
        velocity.y += gravity * Time.deltaTime;
        cc.Move(velocity * Time.deltaTime);
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        Rigidbody rb = hit.collider.attachedRigidbody;
        if (rb == null || rb.isKinematic) return;

        // only push objects roughly at the same height (not floors/ceilings)
        if (hit.moveDirection.y < -0.3f) return;

        // push force scales with player speed
        Vector3 pushDir = new Vector3(hit.moveDirection.x, 0, hit.moveDirection.z);
        float pushForce = IsRunning ? 8f : 4f;
        rb.AddForce(pushDir * pushForce, ForceMode.Force);
    }
}
