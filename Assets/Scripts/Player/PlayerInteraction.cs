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

        if (PlayerHealth.LocalKnockedOut) return;

        // While driving, PlayerController owns the Interact key (it exits the seat).
        if (PlayerController.Instance != null && PlayerController.Instance.IsSeated) return;

        UpdateHover();
        UpdateAimedDrone();

        // A drone: F opens its window (status, battery, cargo hold); holding
        // right-click picks it up, cargo and all, so a drone that ran flat out
        // in the field can be carried home.
        // (Not with the potato cannon: there right-click aims.)
        bool rightClick = InputManager.Instance.RemovePressed && !CombatToolController.CannonSelected;
        if (AimedDrone != null)
        {
            if (InputManager.Instance.InteractPressed) { ContainerUI.Instance?.Open(AimedDrone); return; }
            if (HoldToPickUpDrone()) return;
        }
        else droneHeld = null;

        // Right-click a pod holding a drone → put the drone in.
        // Right-click (or F) a pod otherwise → the pod window.
        ItemDefinition heldItem = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedItem : null;
        bool buildRemove = rightClick && heldItem != null && heldItem.IsBlock;   // right-click with a block = remove it
        if (AimedPod != null && !buildRemove && (rightClick || InputManager.Instance.InteractPressed))
        {
            ItemDefinition held = heldItem;
            bool holdingDrone = held != null && held.deployablePrefab != null &&
                                held.deployablePrefab.GetComponent<FarmOS.DroneController>() != null;
            if (rightClick && holdingDrone && AimedPod.IsEmpty)
                AimedPod.RequestInsertFromHotbar(InventorySystem.Instance.SelectedHotbarIndex);
            else
                ContainerUI.Instance?.Open(AimedPod);
            return;
        }

        if (InputManager.Instance.InteractPressed)
            HandleInteract();
    }

    [Tooltip("Seconds of held right-click on a drone before it is picked up.")]
    public float dronePickUpHold = 0.6f;
    private FarmOS.DroneController droneHeld;
    private float droneHeldSince;
    private bool dronePickedUp;

    /// <summary>Right-click held on the aimed drone: fill the crosshair ring, then pick it up once.</summary>
    bool HoldToPickUpDrone()
    {
        if (!InputManager.Instance.RemoveHeld || CombatToolController.CannonSelected)
        {
            droneHeld = null;
            return false;
        }
        if (droneHeld != AimedDrone)
        {
            droneHeld = AimedDrone;
            droneHeldSince = Time.time;
            dronePickedUp = false;
        }
        if (dronePickedUp) return true;

        float progress = (Time.time - droneHeldSince) / Mathf.Max(0.05f, dronePickUpHold);
        Crosshair.ReportProgress(progress);
        if (progress >= 1f)
        {
            dronePickedUp = true;
            AimedDrone.RequestPickUp();
        }
        return true;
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
            int hotbar = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedHotbarIndex : 0;
            if (CombatManager.Instance != null) CombatManager.Instance.RequestHarvest(harvestable, hotbar, swing: false);
            else harvestable.Hit(1, 0);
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

    /// <summary>
    /// What the keys do to the thing in the crosshair, as "F — Open Battery" lines for
    /// GameHUD. Follows the same order as Update and TryVehicleInteract.
    /// </summary>
    public void DescribeTarget(System.Collections.Generic.List<string> into)
    {
        if (PlayerHealth.LocalKnockedOut) return;
        if (PlayerController.Instance != null && PlayerController.Instance.IsSeated) return;

        if (AimedDrone != null)
        {
            into.Add($"F — Open {AimedDrone.droneName}");
            if (!CombatToolController.CannonSelected) into.Add("HOLD RMB — Pick up");
            return;
        }
        if (AimedPod != null) { into.Add("F — Open Drone Pod"); return; }

        Transform cam = CamTransform;
        if (cam == null || !Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, interactRange * 1.5f, LayerMask.GetMask("Block"))) return;

        BaseBlock block = GridSnap.FindBlock(hit);
        switch (block)
        {
            case IrrigationValveBlock valve: into.Add(valve.open ? "F — Close valve" : "F — Open valve"); return;
            case ControlBlock control: into.Add(control.momentary ? "F — Hold button" : control.IsOn ? "F — Switch off" : "F — Switch on"); return;
            case DriverSeatBlock _: into.Add("F — Sit down"); return;
            case BatteryBlock battery:
                into.Add($"F — Open {PartMenuUI.NameOf(battery)}  <color=#2F6B14>{battery.Power.level * 100f:0}% charged</color>");
                return;
            case ChestBlock _:
            case StorageVaultBlock _:
            case EngineBlock _:
            case PowerBlock _:
            case FluidTankBlock _:
            case FluidPumpBlock _:
            case SuspensionBlock _:
                into.Add($"F — Open {PartMenuUI.NameOf(block)}");
                return;
        }
        if (hit.collider.GetComponentInParent<LiftController>() != null) into.Add("F — Hold or let go");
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

        // F on a switch flips it; F on a button holds it down while F is held.
        if (block is ControlBlock control)
        {
            SeatControlsHUD.PressByHand(control);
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

        // F on a battery → its cells
        if (block is BatteryBlock)
        {
            ContainerUI.Instance?.Open(block);
            return true;
        }

        // F on an engine, tank, port, pump or power block → settings menu
        if (block is EngineBlock || block is PowerBlock || block is FluidTankBlock ||
            block is FluidPumpBlock || block is SuspensionBlock)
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
