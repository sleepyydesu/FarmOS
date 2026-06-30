// Scripts/Player/HeldItemDisplay.cs
// Spawns and destroys the 3-D "held item" model whenever the player's hotbar
// selection changes.
//
// Setup:
//   1. Attach this component to the Player (or CameraRig) GameObject.
//   2. Assign "handTransform" in the Inspector – a child Transform positioned
//      where the right hand / tool-tip is (e.g. a bone called "Hand_R" or an
//      empty GameObject parented to the camera).
//   3. Each ItemDefinition has a "heldPrefab" field.  Assign a small 3-D model
//      there (can be the same as the block prefab or a custom hand-sized asset).
using UnityEngine;

public class HeldItemDisplay : MonoBehaviour
{
    [Header("Hand Attachment")]
    [Tooltip("The Transform the held model will be parented to (e.g. a hand bone or camera child).")]
    public Transform handTransform;

    [Tooltip("Local position offset applied to the spawned model inside handTransform.")]
    public Vector3 positionOffset = new Vector3(0.25f, -0.22f, 0.45f);

    [Tooltip("Local rotation applied to the spawned model.")]
    public Vector3 rotationOffset = Vector3.zero;

    [Tooltip("Uniform scale applied to the spawned held model.")]
    public float scale = 0.35f;

    // ── Runtime ───────────────────────────────────────────────────────────────
    private ItemDefinition currentItem;
    private GameObject     heldInstance;

    private void Start()
    {
        if (InventorySystem.Instance != null)
            InventorySystem.Instance.SelectedHotbarChanged += OnHotbarChanged;

        Refresh();
    }

    private void OnDestroy()
    {
        if (InventorySystem.Instance != null)
            InventorySystem.Instance.SelectedHotbarChanged -= OnHotbarChanged;
    }

    private void OnHotbarChanged(int _) => Refresh();

    private void Refresh()
    {
        ItemDefinition item = InventorySystem.Instance?.SelectedItem;

        // No change needed
        if (item == currentItem) return;
        currentItem = item;

        // Destroy old model
        if (heldInstance != null)
        {
            Destroy(heldInstance);
            heldInstance = null;
        }

        if (item == null || item.heldPrefab == null || handTransform == null) return;

        // Spawn new model
        heldInstance = Instantiate(item.heldPrefab, handTransform);
        heldInstance.name = $"[Held] {item.itemName}";

        // Apply offsets
        heldInstance.transform.localPosition = positionOffset;
        heldInstance.transform.localRotation = Quaternion.Euler(rotationOffset);
        heldInstance.transform.localScale    = Vector3.one * scale;

        // Disable physics / colliders on the held visual so it doesn't interfere
        foreach (var col in heldInstance.GetComponentsInChildren<Collider>())
            col.enabled = false;
        foreach (var rb in heldInstance.GetComponentsInChildren<Rigidbody>())
            rb.isKinematic = true;

        // Put on the UI / held-item layer so it renders on top of geometry
        SetLayerRecursive(heldInstance, LayerMask.NameToLayer("UI"));
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        if (layer < 0) return; // layer doesn't exist yet – skip silently
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursive(child.gameObject, layer);
    }
}
