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

    // ?? One-frame events — true only the frame they fire ?????????????????????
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
    }

    void OnDestroy() => actions.Disable();
}