// Scripts/Player/InputManager.cs
using UnityEngine;
using UnityEngine.InputSystem;

public class InputManager : MonoBehaviour
{
    public static InputManager Instance { get; private set; }

    private GameInputActions actions;

    // ?? Cached values read every frame ???????????????????????????????????????
    public Vector2 MoveInput { get; private set; }
    public Vector2 LookInput { get; private set; }
    public bool JumpPressed { get; private set; }
    /// <summary>Jump key held this frame (the handbrake while driving).</summary>
    public bool JumpHeld { get; private set; }
    public bool IsSprinting { get; private set; }
    /// <summary>Crouch held this frame. Crouch + Interact is the "quiet" variant of
    /// an interaction — closing a tank's glass panels rather than opening its menu.</summary>
    public bool CrouchHeld { get; private set; }

    // ?? One-frame events � true only the frame they fire ?????????????????????
    public bool InteractPressed { get; private set; }
    /// <summary>Interact (F) held this frame: holding a button down by hand.</summary>
    public bool InteractHeld { get; private set; }
    public bool ToggleCameraPressed { get; private set; }
    public bool ToggleLaptopPressed { get; private set; }
    public bool ToggleBuildPressed { get; private set; }
    public bool PlacePressed { get; private set; }
    public bool PlaceHeld { get; private set; }
    public bool PlaceReleased { get; private set; }
    public bool RemovePressed { get; private set; }
    public bool RemoveHeld { get; private set; }
    public bool RemoveReleased { get; private set; }
    public bool RotateForward { get; private set; }
    public bool RotateBack { get; private set; }

    // ?? Lift height (axis: +1 raise, -1 lower) ????????????????????????????????
    // Reads the "LiftOperations" action if it exists in the Input Action Asset
    // (1D axis: positive = Up Arrow, negative = Down Arrow). Falls back to the
    // arrow keys directly until that action is added.
    public float LiftUpDown { get; private set; }
    private InputAction liftAction;
    private bool liftActionSearched;

    // -- Camera distance (axis: +1 pull the camera back, -1 bring it closer) --
    // Reads the "CameraZoom" action if it exists in the Input Action Asset
    // (1D axis: positive = X, negative = C). Falls back to those keys directly
    // until that action is added.
    public float CameraZoom { get; private set; }
    private InputAction zoomAction;
    private bool zoomActionSearched;

    // -- Hotbar step (one notch of the wheel, or one shoulder press) ----------
    // Reads the "HotbarScroll" action (1D axis: mouse wheel Y, gamepad shoulders)
    // and turns it into an EDGE: -1, 0 or +1, emitted once per notch.
    //
    // The edge is what makes one action serve both devices. A wheel delta is
    // already momentary, but a held shoulder button reads as a steady 1 and
    // would spin the hotbar at the frame rate. Comparing against last frame's
    // sign costs nothing and means adding a controller later needs no new code.
    public int HotbarStep { get; private set; }
    private InputAction hotbarScrollAction;
    private bool hotbarScrollSearched;
    private int lastHotbarSign;

    // -- Crouch -------------------------------------------------------------
    // Reads the "Crouch" action if the Input Action Asset has one, and falls
    // back to Left Ctrl / C until it does. Same shape as the two axes above so
    // adding the action later needs no code change.
    private InputAction crouchAction;
    private bool crouchActionSearched;

    void Awake()
    {
        Instance = this;
        actions = new GameInputActions();
        actions.Enable();
    }

    void Update()
    {
        // reset one-frame flags first
        JumpPressed = false;
        JumpHeld = false;
        InteractPressed = false;
        InteractHeld = false;
        ToggleCameraPressed = false;
        ToggleLaptopPressed = false;
        ToggleBuildPressed = false;
        PlacePressed = false;
        PlaceHeld = false;
        PlaceReleased = false;
        RemovePressed = false;
        RemoveHeld = false;
        RotateForward = false;
        RotateBack = false;
        LiftUpDown = 0f;
        CameraZoom = 0f;
        CrouchHeld = false;
        HotbarStep = 0;

        // While the pause menu is up nothing gameplay-facing should read input at
        // all: not movement, not look, not place/remove. Returning with every
        // one-frame flag already cleared above means a click on "Resume" cannot
        // also place a block behind the menu.
        if (PauseMenu.IsOpen)
        {
            MoveInput = Vector2.zero;
            LookInput = Vector2.zero;
            IsSprinting = false;
            return;
        }

        // if laptop is open, only read UI input
        if (LaptopUI.IsOpen)
        {
            ToggleLaptopPressed = actions.Player.ToggleLaptop
                                    .WasPressedThisFrame();
            return;
        }

        // ?? Player action map ?????????????????????????????????????????????
        MoveInput = actions.Player.Move.ReadValue<Vector2>();
        LookInput = actions.Player.Look.ReadValue<Vector2>();
        IsSprinting = actions.Player.Sprint.IsPressed();

        JumpPressed = actions.Player.Jump.WasPressedThisFrame();
        JumpHeld = actions.Player.Jump.IsPressed();
        InteractPressed = actions.Player.Interact.WasPressedThisFrame();
        InteractHeld = actions.Player.Interact.IsPressed();
        ToggleCameraPressed = actions.Player.ToggleCamera.WasPressedThisFrame();
        ToggleLaptopPressed = actions.Player.ToggleLaptop.WasPressedThisFrame();

        // ?? Building action map ???????????????????????????????????????????
        ToggleBuildPressed = actions.Building.ToggleBuild.WasPressedThisFrame();
        PlacePressed = actions.Building.PlaceBlock.WasPressedThisFrame();
        PlaceHeld = actions.Building.PlaceBlock.IsPressed();
        PlaceReleased = actions.Building.PlaceBlock.WasReleasedThisFrame();
        RemovePressed = actions.Building.RemoveBlock.WasPressedThisFrame();
        RemoveHeld = actions.Building.RemoveBlock.IsPressed();
        RemoveReleased = actions.Building.RemoveBlock.WasReleasedThisFrame();
        RotateForward = actions.Building.RotateCycleForward.WasPressedThisFrame();
        RotateBack = actions.Building.RotateCycleBack.WasPressedThisFrame();

        LiftUpDown = ReadLiftUpDown();
        CameraZoom = ReadCameraZoom();
        CrouchHeld = ReadCrouch();
        HotbarStep = ReadHotbarStep();
    }

    private int ReadHotbarStep()
    {
        if (!hotbarScrollSearched)
        {
            hotbarScrollSearched = true;
            hotbarScrollAction = actions.asset.FindAction("HotbarScroll", throwIfNotFound: false);
        }

        float raw;
        if (hotbarScrollAction != null)
        {
            raw = hotbarScrollAction.ReadValue<float>();
        }
        else
        {
            // fallback: the wheel directly, until the HotbarScroll action is added
            var m = Mouse.current;
            raw = m != null ? m.scroll.ReadValue().y : 0f;
        }

        // A wheel notch is +-120 on Windows and +-1 elsewhere. Only the sign is
        // ever meaningful, so never scale it - just compare it to zero.
        int sign = raw > 0.01f ? 1 : raw < -0.01f ? -1 : 0;

        int step = (sign != 0 && lastHotbarSign == 0) ? sign : 0;
        lastHotbarSign = sign;
        return step;
    }

    private bool ReadCrouch()
    {
        if (!crouchActionSearched)
        {
            crouchActionSearched = true;
            crouchAction = actions.asset.FindAction("Crouch", throwIfNotFound: false);
        }

        if (crouchAction != null) return crouchAction.IsPressed();

        var k = Keyboard.current;
        return k != null && (k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed);
    }

    private float ReadCameraZoom()
    {
        if (!zoomActionSearched)
        {
            zoomActionSearched = true;
            zoomAction = actions.asset.FindAction("CameraZoom", throwIfNotFound: false);
        }

        if (zoomAction != null)
            return zoomAction.ReadValue<float>();

        // fallback: X pulls the camera back, C brings it closer
        var k = Keyboard.current;
        if (k == null) return 0f;
        return (k.xKey.isPressed ? 1f : 0f) - (k.cKey.isPressed ? 1f : 0f);
    }

    private float ReadLiftUpDown()
    {
        if (!liftActionSearched)
        {
            liftActionSearched = true;
            liftAction = actions.asset.FindAction("LiftOperations", throwIfNotFound: false);
        }

        if (liftAction != null)
            return liftAction.ReadValue<float>();

        // fallback: arrow keys, until the LiftOperations action is added
        var k = Keyboard.current;
        if (k == null) return 0f;
        return (k.upArrowKey.isPressed ? 1f : 0f) - (k.downArrowKey.isPressed ? 1f : 0f);
    }

    void OnDestroy() => actions.Disable();
}