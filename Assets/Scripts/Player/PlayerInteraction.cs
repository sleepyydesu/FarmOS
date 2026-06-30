// Scripts/Player/PlayerInteraction.cs
using UnityEngine;

public class PlayerInteraction : MonoBehaviour
{
    public static PlayerInteraction Instance { get; private set; }

    [Header("Raycast")]
    public float interactRange = 4f;
    public LayerMask interactMask;

    public GameObject HoveredObject { get; private set; }

    private Camera mainCam;

    void Awake()
    {
        Instance = this;
        mainCam = Camera.main;
    }

    void Update()
    {
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen) return;

        UpdateHover();

        if (InputManager.Instance.InteractPressed)
            HandleInteract();
    }

    void UpdateHover()
    {
        Ray ray = new Ray(mainCam.transform.position,
                          mainCam.transform.forward);

        HoveredObject = Physics.Raycast(ray, out RaycastHit hit,
                            interactRange, interactMask)
                        ? hit.collider.gameObject
                        : null;
    }

    void HandleInteract()
    {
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
        if (HoveredObject.TryGetComponent(out BaseBlock block))
        {
            Debug.Log($"Interacting with: {block.name}");
            return;
        }
    }

    public bool GetWorldRaycast(out RaycastHit hit, LayerMask mask)
    {
        Ray ray = new Ray(mainCam.transform.position,
                          mainCam.transform.forward);
        return Physics.Raycast(ray, out hit, interactRange * 3f, mask);
    }
}
