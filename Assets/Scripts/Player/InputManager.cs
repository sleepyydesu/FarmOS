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
    public bool IsSprinting { get; private set; }

    // ?? One-frame events � true only the frame they fire ?????????????????????
    public bool InteractPressed { get; private set; }
    public bool ToggleCameraPressed { get; private set; }
    public bool ToggleLaptopPressed { get; private set; }
    public bool ToggleBuildPressed { get; private set; }
    public bool PlacePressed { get; private set; }
    public bool PlaceHeld { get; private set; }
    public bool PlaceReleased { get; private set; }
    public bool RemovePressed { get; private set; }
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
        InteractPressed = false;
        ToggleCameraPressed = false;
        ToggleLaptopPressed = false;
        ToggleBuildPressed = false;
        PlacePressed = false;
        PlaceReleased = false;
        RemovePressed = false;
        RotateForward = false;
        RotateBack = false;
        LiftUpDown = 0f;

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
        InteractPressed = actions.Player.Interact.WasPressedThisFrame();
        ToggleCameraPressed = actions.Player.ToggleCamera.WasPressedThisFrame();
        ToggleLaptopPressed = actions.Player.ToggleLaptop.WasPressedThisFrame();

        // ?? Building action map ???????????????????????????????????????????
        ToggleBuildPressed = actions.Building.ToggleBuild.WasPressedThisFrame();
        PlacePressed = actions.Building.PlaceBlock.WasPressedThisFrame();
        PlaceHeld = actions.Building.PlaceBlock.IsPressed();
        PlaceReleased = actions.Building.PlaceBlock.WasReleasedThisFrame();
        RemovePressed = actions.Building.RemoveBlock.WasPressedThisFrame();
        RemoveReleased = actions.Building.RemoveBlock.WasReleasedThisFrame();
        RotateForward = actions.Building.RotateCycleForward.WasPressedThisFrame();
        RotateBack = actions.Building.RotateCycleBack.WasPressedThisFrame();

        LiftUpDown = ReadLiftUpDown();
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