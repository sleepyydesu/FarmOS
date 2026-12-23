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

        private GameObject ghost;
        private GameObject ghostSource;      // prefab the current ghost was built from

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

            if (UICursorState.WantsPointer)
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

            // Drones aren't placed loose any more: right-click a Drone Pod to put one in.
            if (item.deployablePrefab.GetComponent<DroneController>() != null)
            {
                ClearGhost();
                return;
            }

            // aim from the active camera
            Transform cam = PlayerCamera.Instance != null ? PlayerCamera.Instance.ActiveCameraTransform : null;
            if (cam == null) { ClearGhost(); return; }

            bool valid = TryFindSpot(cam, item.deployHoverHeight, out Vector3 pos);
            bool isBot = item.deployablePrefab.TryGetComponent(out RaidBot _);
            if (isBot) valid &= RaidManager.Instance != null;
            Quaternion rot = isBot ? Quaternion.Euler(0f, cam.eulerAngles.y + 180f, 0f)      // facing you
                                   : PlacementRotation(item.deployablePrefab, pos, cam.forward);
            ShowGhost(item.deployablePrefab, pos, valid);
            if (ghost != null) ghost.transform.rotation = rot;

            if (valid && InputManager.Instance != null && InputManager.Instance.PlacePressed)
            {
                int hotbar = InventorySystem.Instance.SelectedHotbarIndex;
                RpcDeploy(hotbar, pos, cam.forward);
                if (isBot && CreativeMode.IsActiveLocally)
                    CombatHUD.Toast("Bots ignore you in creative: press G to fight it");
            }
        }

        private bool TryFindSpot(Transform cam, float hover, out Vector3 pos)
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

            pos = best.point + Vector3.up * hover;

            // needs a little clearance for the body being placed
            var half = new Vector3(0.45f, 0.2f, 0.45f);
            if (Physics.CheckBox(pos + Vector3.up * 0.25f, half, Quaternion.identity,
                                 ~0, QueryTriggerInteraction.Ignore))
            {
                // tolerate the surface we're placing on by nudging up once
                pos += Vector3.up * 0.4f;
                if (Physics.CheckBox(pos + Vector3.up * 0.25f, half, Quaternion.identity,
                                     ~0, QueryTriggerInteraction.Ignore))
                    return false;
            }
            return true;
        }

        // ── Ghost ────────────────────────────────────────────────────────
        private void ShowGhost(GameObject prefab, Vector3 pos, bool valid)
        {
            if (ghost == null || ghostSource != prefab)
            {
                if (ghost != null) Destroy(ghost);
                ghostSource = prefab;

                // Build the preview from the real prefab so a dock looks like a
                // dock and a drone like a drone — visuals only, no physics/scripts.
                // (A raid bot's brain must not even wake up, so only its model is copied.)
                Transform model = prefab.TryGetComponent(out RaidBot _) ? prefab.transform.Find("Model") : null;
                ghost = Instantiate(model != null ? model.gameObject : prefab);
                ghost.name = "DeployGhost";
                foreach (var c in ghost.GetComponentsInChildren<Collider>()) Destroy(c);
                foreach (var r in ghost.GetComponentsInChildren<Rigidbody>()) Destroy(r);
                foreach (var s in ghost.GetComponentsInChildren<MonoBehaviour>()) Destroy(s);
                foreach (var n in ghost.GetComponentsInChildren<FishNet.Object.NetworkObject>()) Destroy(n);
            }

            ghost.SetActive(true);
            ghost.transform.position = pos;

            GhostPreview gp = GhostPreview.Instance;
            Material mat = null;
            if (gp != null) mat = valid ? gp.validMaterial : gp.invalidMaterial;
            if (mat != null)
            {
                foreach (var mr in ghost.GetComponentsInChildren<MeshRenderer>())
                {
                    var mats = new Material[mr.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    mr.sharedMaterials = mats;
                }
            }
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
        /// <summary>A pod turns its port toward a chest beside it; anything else faces the world axes.</summary>
        private static Quaternion PlacementRotation(GameObject prefab, Vector3 pos, Vector3 forward)
        {
            if (prefab != null && prefab.GetComponent<ChargingDock>() != null)
                return ChargingDock.PlacementRotation(pos, forward);
            return Quaternion.identity;
        }

        [ServerRpc]
        private void RpcDeploy(int hotbarSlot, Vector3 pos, Vector3 lookForward)
        {
            PlayerInventory inv = GetComponent<PlayerInventory>();
            if (inv == null) return;

            ItemStack stack = inv.GetSlot(hotbarSlot);
            ItemDefinition item = stack != null ? stack.item : null;
            if (item == null || item.deployablePrefab == null) return;
            if (item.deployablePrefab.GetComponent<DroneController>() != null) return;   // drones go in pods

            // sanity: keep placement near the player
            if (Vector3.Distance(transform.position, pos) > placeRange + 12f) return;

            // Bot capsule: the raid system makes the bot (difficulty, no owner).
            // Free in creative, like blocks.
            if (item.deployablePrefab.TryGetComponent(out RaidBot kind))
            {
                if (RaidManager.Instance == null) return;
                bool free = CreativeMode.Instance != null && CreativeMode.Instance.IsCreative(Owner);
                if (free || inv.ServerConsume(hotbarSlot, 1))
                    RaidManager.Instance.ServerSpawnBot(pos, transform.position, shooter: kind.kind == RaidBot.BotKind.Shooter);
                return;
            }

            if (!inv.ServerConsume(hotbarSlot, 1)) return;

            GameObject go = Instantiate(item.deployablePrefab, pos,
                                        PlacementRotation(item.deployablePrefab, pos, lookForward));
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
