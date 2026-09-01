// FarmOS — lets a player deploy drones (and future drills/tools) from their
// hotbar. Lives on the Player prefab next to PlayerInventory.
//
// Flow:
//   • Select a deployable item (ItemDefinition.deployablePrefab set) in the hotbar.
//   • A ghost shows where it will land; click to request placement.
//   • Server validates, consumes one item, spawns the prefab and gives
//     OWNERSHIP to the placing player — so only they can program it.
//
// Also carries the networked debug-item request so joining clients can use
// the G key giver (ServerAdd only works on the host otherwise).
using FishNet.Object;
using UnityEngine;

namespace FarmOS
{
    public class DronePlacer : NetworkBehaviour
    {
        public static DronePlacer LocalInstance { get; private set; }

        [Header("Placement")]
        public float placeRange = 10f;
        public float hoverHeight = 0.8f;

        private GameObject ghost;
        private MeshRenderer ghostRenderer;

        public override void OnStartClient()
        {
            if (IsOwner) LocalInstance = this;
        }

        public override void OnStopClient()
        {
            if (LocalInstance == this) LocalInstance = null;
            ClearGhost();
        }

        private void Update()
        {
            if (!IsOwner) return;

            if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen || PartMenuUI.IsOpen)
            {
                ClearGhost();
                return;
            }

            ItemDefinition item = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedItem : null;
            if (item == null || item.deployablePrefab == null)
            {
                ClearGhost();
                return;
            }

            // aim from the active camera
            Transform cam = PlayerCamera.Instance != null ? PlayerCamera.Instance.ActiveCameraTransform : null;
            if (cam == null) { ClearGhost(); return; }

            bool valid = TryFindSpot(cam, out Vector3 pos);
            ShowGhost(pos, valid);

            if (valid && InputManager.Instance != null && InputManager.Instance.PlacePressed)
            {
                int hotbar = InventorySystem.Instance.SelectedHotbarIndex;
                RpcDeploy(hotbar, pos);
            }
        }

        private bool TryFindSpot(Transform cam, out Vector3 pos)
        {
            pos = cam.position + cam.forward * placeRange;

            RaycastHit best = default;
            bool found = false;
            foreach (RaycastHit hit in Physics.RaycastAll(cam.position, cam.forward, placeRange,
                                                          ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform)) continue;      // skip self
                if (!found || hit.distance < best.distance) { best = hit; found = true; }
            }
            if (!found) return false;

            pos = best.point + Vector3.up * hoverHeight;

            // needs a little clearance for the drone body
            if (Physics.CheckBox(pos, new Vector3(0.45f, 0.3f, 0.45f), Quaternion.identity,
                                 ~0, QueryTriggerInteraction.Ignore))
            {
                // tolerate the surface we're placing on by nudging up once
                pos += Vector3.up * 0.4f;
                if (Physics.CheckBox(pos, new Vector3(0.45f, 0.3f, 0.45f), Quaternion.identity,
                                     ~0, QueryTriggerInteraction.Ignore))
                    return false;
            }
            return true;
        }

        // ── Ghost ────────────────────────────────────────────────────────
        private void ShowGhost(Vector3 pos, bool valid)
        {
            if (ghost == null)
            {
                ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ghost.name = "DronePlacementGhost";
                Object.Destroy(ghost.GetComponent<Collider>());
                ghost.transform.localScale = new Vector3(0.8f, 0.5f, 0.8f);
                ghostRenderer = ghost.GetComponent<MeshRenderer>();
            }
            ghost.SetActive(true);
            ghost.transform.position = pos;

            GhostPreview gp = GhostPreview.Instance;
            Material mat = null;
            if (gp != null) mat = valid ? gp.validMaterial : gp.invalidMaterial;
            if (mat != null && ghostRenderer != null) ghostRenderer.sharedMaterial = mat;
        }

        private void ClearGhost()
        {
            if (ghost != null) ghost.SetActive(false);
        }

        private void OnDestroy()
        {
            if (ghost != null) Destroy(ghost);
        }

        // ── Server: deploy ───────────────────────────────────────────────
        [ServerRpc]
        private void RpcDeploy(int hotbarSlot, Vector3 pos)
        {
            PlayerInventory inv = GetComponent<PlayerInventory>();
            if (inv == null) return;

            ItemStack stack = inv.GetSlot(hotbarSlot);
            ItemDefinition item = stack != null ? stack.item : null;
            if (item == null || item.deployablePrefab == null) return;

            // sanity: keep placement near the player
            if (Vector3.Distance(transform.position, pos) > placeRange + 12f) return;

            if (!inv.ServerConsume(hotbarSlot, 1)) return;

            GameObject go = Instantiate(item.deployablePrefab, pos, Quaternion.identity);
            NetworkObject nob = go.GetComponent<NetworkObject>();
            if (nob == null)
            {
                Debug.LogError($"Deployable '{item.deployablePrefab.name}' has no NetworkObject.");
                Destroy(go);
                return;
            }
            ServerManager.Spawn(nob, Owner);   // ownership → the placing player
        }

        // ── Server: debug item giving (works for joining clients too) ────
        [ServerRpc]
        public void RpcRequestDebugItems(int amount)
        {
            PlayerInventory inv = GetComponent<PlayerInventory>();
            if (inv == null || ItemRegistry.Instance == null) return;

            foreach (ItemDefinition item in ItemRegistry.Instance.items)
            {
                if (item == null) continue;

                if (item.MaxStack <= 1)
                {
                    if (!HasItem(inv, item)) inv.ServerAdd(item, 1);
                    continue;
                }
                inv.ServerAdd(item, amount);
            }
        }

        private static bool HasItem(PlayerInventory inv, ItemDefinition item)
        {
            for (int i = 0; i < PlayerInventory.TotalSlots; i++)
            {
                ItemStack stack = inv.GetSlot(i);
                if (stack != null && stack.item == item && stack.amount > 0) return true;
            }
            return false;
        }
    }
}
