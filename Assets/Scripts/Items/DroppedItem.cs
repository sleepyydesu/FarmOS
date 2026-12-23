// Scripts/Items/DroppedItem.cs
//
// Items lying on the ground. A first, simple version: it falls, waits, and goes
// to the first player who walks up with room for it. Used for batteries that
// don't fit in an inventory when a Battery is picked up or smashed; the
// proper drop system (throwing items, merging, saving) can grow from here.
//
// Not saved with the world: it is gone after ten minutes or when the world closes.
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class DroppedItem : NetworkBehaviour
{
    public float pickUpRange = 1.6f;
    [Tooltip("Seconds before it can be picked up, so it is seen to drop.")]
    public float pickUpDelay = 1f;
    public float lifetime = 600f;

    private readonly SyncVar<string> itemId = new();
    private readonly SyncVar<int> amount = new();

    private float bornAt, nextLook;
    private Transform view;

    public ItemDefinition Item => ItemRegistry.Instance?.Get(itemId.Value);
    public int Amount => amount.Value;

    /// <summary>Server: drop this many of an item here, split into stacks.</summary>
    public static void ServerDrop(DroppedItem prefab, ItemDefinition item, int count, Vector3 at)
    {
        if (prefab == null || item == null) return;
        string id = ItemRegistry.Instance.GetId(item);
        while (count > 0)
        {
            int n = Mathf.Min(count, item.MaxStack);
            count -= n;
            Vector2 side = Random.insideUnitCircle * 0.3f;
            DroppedItem d = Instantiate(prefab, at + new Vector3(side.x, 0.1f, side.y), Quaternion.Euler(0f, Random.value * 360f, 0f));
            d.itemId.Value = id;
            d.amount.Value = n;
            FishNet.InstanceFinder.ServerManager.Spawn(d.gameObject);
            if (d.TryGetComponent(out Rigidbody rb)) rb.linearVelocity = new Vector3(side.x * 5f, 2.5f, side.y * 5f);
        }
    }

    public override void OnStartNetwork()
    {
        bornAt = Time.time;
        if (!IsServerInitialized && TryGetComponent(out Rigidbody rb)) rb.isKinematic = true;   // NetworkTransform moves it
    }

    private void Update()
    {
        if (view == null) MakeView();
        else view.localRotation = Quaternion.Euler(0f, Time.time * 60f, 0f);

        if (!IsServerInitialized || Time.time < nextLook) return;
        nextLook = Time.time + 0.2f;
        if (Time.time - bornAt > lifetime) { Despawn(); return; }
        if (Time.time - bornAt < pickUpDelay) return;

        foreach (NetworkConnection conn in ServerManager.Clients.Values)
        {
            PlayerInventory inv = CombatLayers.PlayerComponent<PlayerInventory>(conn);
            if (inv == null || (inv.transform.position - transform.position).sqrMagnitude > pickUpRange * pickUpRange) continue;
            int left = inv.ServerAdd(Item, amount.Value);
            if (left <= 0) { Despawn(); return; }
            if (left != amount.Value) amount.Value = left;
        }
    }

    private void MakeView()
    {
        ItemDefinition item = Item;
        if (item == null) return;
        GameObject model = item.heldPrefab != null ? item.heldPrefab : item.blockPrefab;
        if (model == null) return;
        // Only the shapes: a block prefab's scripts must not wake up in here.
        view = new GameObject("View").transform;
        view.SetParent(transform, false);
        foreach (MeshFilter f in model.GetComponentsInChildren<MeshFilter>())
        {
            if (!f.TryGetComponent(out MeshRenderer r)) continue;
            var g = new GameObject(f.name, typeof(MeshFilter), typeof(MeshRenderer));
            g.transform.SetParent(view, false);
            Matrix4x4 m = model.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
            g.transform.localPosition = m.GetColumn(3);
            g.transform.localRotation = m.rotation;
            g.transform.localScale = m.lossyScale;
            g.GetComponent<MeshFilter>().sharedMesh = f.sharedMesh;
            g.GetComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
            g.layer = gameObject.layer;
        }
        if (item.IsBlock) view.localScale = Vector3.one * 0.35f;
    }
}
