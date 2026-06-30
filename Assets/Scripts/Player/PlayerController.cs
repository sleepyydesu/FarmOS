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

    public override void OnStartClient()
    {
        // Only the owning client drives this controller
        if (IsOwner) Instance = this;
        cc.enabled = IsOwner; // disable CC on remote players so they don't block physics
    }

    void Update()
    {
        if (!IsOwner) return;
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen) return;

        HandleMovement();
        HandleJump();
        ApplyGravity();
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
