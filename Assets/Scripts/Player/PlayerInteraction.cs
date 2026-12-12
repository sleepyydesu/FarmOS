// Scripts/Player/PlayerInteraction.cs
using UnityEngine;

public class PlayerInteraction : MonoBehaviour
{
    public static PlayerInteraction Instance { get; private set; }

    [Header("Raycast")]
    public float interactRange = 4f;
    public LayerMask interactMask;

    public GameObject HoveredObject { get; private set; }

    /// <summary>
    /// The raycast behind <see cref="HoveredObject"/>. Needed because structural
    /// blocks share one merged collider per construct, so the hit POINT is what
    /// identifies the block, not the collider.
    /// </summary>
    public RaycastHit? HoveredHit { get; private set; }

    /// <summary>The drone under the crosshair, if any (right-click opens it).</summary>
    public FarmOS.DroneController AimedDrone { get; private set; }

    /// <summary>The drone pod under the crosshair, if any (right-click or F opens it).</summary>
    public FarmOS.ChargingDock AimedPod { get; private set; }

    void Awake()
    {
        Instance = this;

        // Sensible default when added programmatically (mask left at Nothing)
        if (interactMask.value == 0)
            interactMask = LayerMask.GetMask("Resource", "OreNode", "Block");
    }

    // The player + camera spawn over the network AFTER scene objects Awake,
    // so never cache Camera.main — resolve the active camera every use.
    private Transform CamTransform
    {
        get
        {
            if (PlayerCamera.Instance != null)
            {
                Transform t = PlayerCamera.Instance.ActiveCameraTransform;
                if (t != null) return t;
            }
            return Camera.main != null ? Camera.main.transform : null;
        }
    }

    void Update()
    {
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen ||
            PartMenuUI.IsOpen || ContainerUI.IsOpen) return;

        // The key press that just closed a window doesn't also open one.
        if (ContainerUI.LastClosedFrame == Time.frameCount ||
            PartMenuUI.LastClosedFrame == Time.frameCount) return;

        // While driving, PlayerController owns the Interact key (it exits the seat).
        if (PlayerController.Instance != null && PlayerController.Instance.IsSeated) return;

        UpdateHover();
        UpdateAimedDrone();

        // Right-click a drone → its window: status, battery, cargo hold.
        if (AimedDrone != null && InputManager.Instance.RemovePressed)
        {
            ContainerUI.Instance?.Open(AimedDrone);
            return;
        }

        // Right-click a pod holding a drone → put the drone in.
        // Right-click (or F) a pod otherwise → the pod window.
        ItemDefinition heldItem = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedItem : null;
        bool buildRemove = InputManager.Instance.RemovePressed && heldItem != null && heldItem.IsBlock;   // right-click with a block = remove it
        if (AimedPod != null && !buildRemove && (InputManager.Instance.RemovePressed || InputManager.Instance.InteractPressed))
        {
            ItemDefinition held = heldItem;
            bool holdingDrone = held != null && held.deployablePrefab != null &&
                                held.deployablePrefab.GetComponent<FarmOS.DroneController>() != null;
            if (InputManager.Instance.RemovePressed && holdingDrone && AimedPod.IsEmpty)
                AimedPod.RequestInsertFromHotbar(InventorySystem.Instance.SelectedHotbarIndex);
            else
                ContainerUI.Instance?.Open(AimedPod);
            return;
        }

        if (InputManager.Instance.InteractPressed)
            HandleInteract();
    }

    void UpdateHover()
    {
        Transform cam = CamTransform;
        if (cam == null) { HoveredObject = null; HoveredHit = null; return; }

        Ray ray = new Ray(cam.position, cam.forward);

        if (Physics.Raycast(ray, out RaycastHit hit, interactRange, interactMask))
        {
            HoveredObject = hit.collider.gameObject;
            HoveredHit = hit;
        }
        else
        {
            HoveredObject = null;
            HoveredHit = null;
        }
    }

    void UpdateAimedDrone()
    {
        AimedDrone = null;
        AimedPod = null;
        Transform cam = CamTransform;
        if (cam == null) return;

        // Nearest hit of anything except our own body (third-person camera sits
        // behind it); a drone counts only if nothing else is in front of it.
        float best = float.MaxValue;
        Collider bestCol = null;
        foreach (RaycastHit h in Physics.RaycastAll(cam.position, cam.forward, interactRange * 1.5f,
                     ~LayerMask.GetMask("UI", "Ignore Raycast"), QueryTriggerInteraction.Ignore))
        {
            if (h.collider.GetComponentInParent<PlayerController>() != null) continue;
            if (h.distance < best) { best = h.distance; bestCol = h.collider; }
        }
        if (bestCol != null)
        {
            AimedDrone = bestCol.GetComponentInParent<FarmOS.DroneController>();
            if (AimedDrone == null && best <= interactRange * 1.5f)
                AimedPod = bestCol.GetComponentInParent<FarmOS.ChargingDock>();
        }
    }

    void HandleInteract()
    {
        // ── Vehicle interactions (own raycast — Block layer may not be in
        //    interactMask): driver seats and lifts ─────────────────────────────
        if (TryVehicleInteract()) return;

        if (HoveredObject == null) return;

        // ── Harvestable resources: trees and rocks ────────────────────────────
        // Check parent chain so a child collider (e.g. a leaf mesh) still
        // registers a hit on the TreeNode/RockNode at the root.
        HarvestableResource harvestable = HoveredObject.GetComponentInParent<HarvestableResource>();
        if (harvestable != null)
        {
            harvestable.Hit();
            return;
        }

        // ── Ore node (manual inspection — drill required for extraction) ───────
        if (HoveredObject.TryGetComponent(out OreNode ore))
        {
            Debug.Log($"Manual mining: {ore.oreDefinition?.oreName}");
            return;
        }

        // ── Placed blocks ─────────────────────────────────────────────────────
        // Structural blocks share one merged collider per construct, so the
        // hovered GameObject is the construct's collision proxy — resolve the
        // actual block from where the ray landed.
        BaseBlock block = HoveredHit.HasValue
            ? GridSnap.FindBlock(HoveredHit.Value)
            : (HoveredObject != null ? HoveredObject.GetComponent<BaseBlock>() : null);

        if (block != null)
        {
            Debug.Log($"Interacting with: {block.name}");
            return;
        }
    }

    bool TryVehicleInteract()
    {
        Transform cam = CamTransform;
        if (cam == null) return false;

        Ray ray = new Ray(cam.position, cam.forward);
        if (!Physics.Raycast(ray, out RaycastHit hit, interactRange * 1.5f,
                LayerMask.GetMask("Block")))
            return false;

        BaseBlock block = GridSnap.FindBlock(hit);

        // F on an irrigation valve → open / close it
        if (block is IrrigationValveBlock valve)
        {
            FarmManager.Instance?.RequestToggleValve(valve);
            return true;
        }

        // F on a driver seat → sit down
        if (block is DriverSeatBlock seat)
        {
            VehicleManager.Instance?.RequestEnterSeat(seat);
            return true;
        }

        // Crouch + F on a tank closes or opens its glass panels. Crouch is what
        // separates "hide the contents" from "open the menu" — both are things
        // you do to the same face of the same block, and a second key is a lot
        // cheaper than a submenu you have to open to reach a one-bit toggle.
        if (block is FluidTankBlock tank &&
            InputManager.Instance != null && InputManager.Instance.CrouchHeld)
        {
            FluidManager.Instance?.RequestToggleGlass(tank);
            return true;
        }

        // F on a chest or a vault → the container window.
        // Checked BEFORE the part menu: a vault port is a VehiclePart too, and
        // what you want when you press F on storage is its contents.
        if (block is ChestBlock || block is StorageVaultBlock)
        {
            ContainerUI.Instance?.Open(block);
            return true;
        }

        // F on an engine, tank, port or pump → settings menu
        if (block is EngineBlock || block is FluidTankBlock ||
            block is FluidPumpBlock)
        {
            PartMenuUI.Instance?.Open((VehiclePart)block);
            return true;
        }

        // F on a lift → toggle hold/release
        LiftController lift = hit.collider.GetComponentInParent<LiftController>();
        if (lift != null)
        {
            VehicleManager.Instance?.RequestLiftInteract(lift);
            return true;
        }

        return false;
    }

    public bool GetWorldRaycast(out RaycastHit hit, LayerMask mask)
    {
        Transform cam = CamTransform;
        if (cam == null) { hit = default; return false; }

        Ray ray = new Ray(cam.position, cam.forward);
        return Physics.Raycast(ray, out hit, interactRange * 3f, mask);
    }
}
