// Scripts/Player/PlayerController.cs
using System.Collections.Generic;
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
    public DriverSeatBlock CurrentSeat => currentSeat;
    private DriverSeatBlock currentSeat;

    // Movement is held off until the player has been snapped onto the generated
    // terrain — otherwise gravity accumulates while the world is still building
    // and the player falls through / spawns inside terrain that is higher than
    // the spawn point.
    private bool spawnGrounded;

    // ── Restored spawn (loading a save) ───────────────────────────────────────
    //
    // The default spawn drops the player onto the terrain surface at whatever
    // x/z the prefab sits at. That is right for a new world and wrong for a
    // loaded one — you should come back standing where you left, not on a hill
    // half a kilometre from your base.
    //
    // It is static because the pose is known BEFORE this controller exists:
    // WorldRestore runs while the world is still generating, and the local
    // player object is spawned by FishNet at some point during that. Handing it
    // to the type rather than the instance removes the ordering problem
    // entirely.
    private static bool    hasRestoredSpawn;
    private static Vector3 restoredPosition;
    private static float   restoredYaw;

    /// <summary>Called by WorldRestore. Consumed once, by whichever player object owns the camera.</summary>
    public static void SetRestoredSpawn(Vector3 position, float yaw)
    {
        hasRestoredSpawn = true;
        restoredPosition = position;
        restoredYaw      = yaw;
    }

    public static void ClearRestoredSpawn() => hasRestoredSpawn = false;

    /// <summary>
    /// Moves the player, with the CharacterController switched off around the
    /// write. A CharacterController owns its transform and silently discards a
    /// direct position assignment while enabled, which is the classic reason a
    /// teleport "does nothing".
    /// </summary>
    public void Teleport(Vector3 position, float yaw)
    {
        bool wasEnabled = cc != null && cc.enabled;
        if (cc != null) cc.enabled = false;

        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        velocity = Vector3.zero;

        if (cc != null) cc.enabled = wasEnabled;
    }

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

        if (hasRestoredSpawn)
        {
            // A loaded world: stand where the save says, not on the default
            // spawn hill. Consumed so a later quit-and-new-world doesn't
            // inherit the old world's position.
            hasRestoredSpawn = false;
            Teleport(restoredPosition, restoredYaw);

            if (PlayerCamera.Instance != null)
                ControlSettings.Apply();
        }
        else if (TerrainManager.Instance != null)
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
        // Runs for EVERY copy of the player, remote ones on the server included
        // — that is where vehicle physics is simulated. Must come before the
        // owner early-out below.
        TryRestoreBodyCollision();

        if (!offlineMode && !IsOwner) return;
        if (!spawnGrounded) return;
        if (UICursorState.WantsPointer) return;   // any open window (chest, drone, laptop, pause...)
        if (PlayerHealth.LocalKnockedOut)
        {
            if (!IsSeated) ApplyGravity();        // lie there until PlayerHealth wakes us up at the spawn point
            return;
        }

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

    // ── Body collision while seated ───────────────────────────────────────────
    //
    // THIS IS WHAT WAS TEARING STEERING ASSEMBLIES OFF VEHICLES.
    //
    // The 'PlayerBody' child is the capsule primitive used as the player's
    // visual, and it still carries the CapsuleCollider that CreatePrimitive
    // gives it. It has no Rigidbody, so PhysX treats it as STATIC WORLD
    // GEOMETRY — immovable, infinitely heavy — that we happen to teleport every
    // frame.
    //
    // Seated, HandleSeated() snaps the player onto the seat anchor, which buries
    // that capsule ~1 m into the seat block and ~0.1 m into the chassis deck.
    // The contact solver then tries to push the vehicle out of an immovable
    // object at full strength, every step. Measured live: ~1.6e4 N·s of impulse
    // per 0.02 s step (~8e5 N) shoving the chassis DOWN into the ground. The
    // chassis itself shrugs that off, but anything hanging off it on a joint
    // and also touching the ground — the blocks on a steering bearing — sits in
    // that load path, so the hinge carried ~1.2e5 N standing and snapped at its
    // 5e5 N break limit. Disabling this one collider dropped the same hinge to
    // ~3e3 N (its honest share of the chassis weight) in a single step.
    //
    // The CharacterController (already disabled while seated) is not affected.

    /// <summary>Every collider on the player except the CharacterController.</summary>
    private readonly List<Collider> bodyColliders = new();
    private bool bodyCollidersCached;
    private bool bodyCollisionRestorePending;
    private static readonly Collider[] overlapBuffer = new Collider[16];

    private void CacheBodyColliders()
    {
        if (bodyCollidersCached) return;
        bodyCollidersCached = true;

        foreach (var col in GetComponentsInChildren<Collider>(true))
            if (col != null && col is not CharacterController && !col.isTrigger)
                bodyColliders.Add(col);
    }

    /// <summary>
    /// Called on EVERY machine (server included) by DriverSeatBlock when this
    /// player sits down or gets up. Not only on the owner: the server simulates
    /// the vehicle, and its copy of a remote player carries the same collider.
    /// </summary>
    public void SetSeatedCollision(bool seated)
    {
        CacheBodyColliders();

        if (seated)
        {
            bodyCollisionRestorePending = false;
            foreach (var col in bodyColliders)
                if (col != null) col.enabled = false;
        }
        else
        {
            // Deferred, not immediate. On the server a remote player's transform
            // is still at the seat until the next NetworkTransform update, and
            // re-enabling there would bury the capsule in the vehicle again for a
            // few ticks — the exact shove this exists to prevent.
            bodyCollisionRestorePending = true;
        }
    }

    /// <summary>Re-enables the body colliders once they no longer overlap a moving body.</summary>
    private void TryRestoreBodyCollision()
    {
        if (!bodyCollisionRestorePending) return;
        if (IsSeated) return;
        if (OverlapsDynamicBody()) return;

        bodyCollisionRestorePending = false;
        foreach (var col in bodyColliders)
            if (col != null) col.enabled = true;
    }

    /// <summary>
    /// Whether the player's capsule volume intersects a non-kinematic
    /// rigidbody. Measured from the CharacterController's dimensions (same size
    /// as the body capsule) because a disabled collider reports zero bounds.
    /// Shrunk slightly so merely standing against a vehicle doesn't count.
    /// </summary>
    private bool OverlapsDynamicBody()
    {
        Vector3 up = transform.up;
        Vector3 centre = transform.TransformPoint(cc.center);
        float radius = cc.radius * 0.9f;
        float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);

        int n = Physics.OverlapCapsuleNonAlloc(centre + up * half, centre - up * half, radius,
                                               overlapBuffer, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider col = overlapBuffer[i];
            if (col == null || col.transform.IsChildOf(transform)) continue;

            Rigidbody rb = col.attachedRigidbody;
            if (rb != null && !rb.isKinematic) return true;
        }
        return false;
    }

    void HandleSeated()
    {
        // Follow the seat (the seat may be moving with a vehicle).
        transform.SetPositionAndRotation(
            currentSeat.SeatAnchorPosition, currentSeat.SeatAnchorRotation);

        // Drive input → server (server-authoritative vehicle physics).
        Vector2 move = InputManager.Instance.MoveInput;
        // Held, not pressed: a one-frame brake is no brake.
        bool brake = InputManager.Instance.JumpHeld || InputManager.Instance.IsSprinting;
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
