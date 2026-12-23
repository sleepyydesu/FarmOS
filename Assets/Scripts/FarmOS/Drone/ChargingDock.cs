// FarmOS — the Drone Pod (class name kept as ChargingDock so existing
// prefabs, saves and the item stay linked).
//
// Since 2026-12-12 the pod is a 1x1x1 BLOCK (see DronePodBlock, on the same
// object): a cube on the build grid with the standard Item Port on its front.
//
//   • ONE drone inside at a time. Right-click the pod while holding a drone to
//     put it in; that drone now calls this pod home. Several drones can share
//     a pod as their home, but only one can be inside it.
//   • Leaving: the two roof doors swing open, the lift raises the drone to the
//     top, its arms unfold, it takes off, and the lift goes back down. Coming
//     home is the same in reverse (the arms fold as the lift lowers).
//   • Inside, and only inside, a script can charge() and unload(). unload()
//     sends the cargo out of the port: straight into a chest/vault against it,
//     or into the item pipe joined to it.
//   • Right-click (or F) the pod for its window: drone slot, name, port,
//     battery, cargo.
//
// Server-authoritative: who is inside, the doors/lift and the name are
// SyncVars; clients ask through the RPCs below.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace FarmOS
{
    public class ChargingDock : NetworkBehaviour
    {
        public static readonly List<ChargingDock> All = new List<ChargingDock>();

        /// <summary>Raised on the client that asked, when the server turns a request down.</summary>
        public static event System.Action<ChargingDock, string> Message;

        [Header("Charging")]
        [Tooltip("Energy per second while a drone runs charge() inside the pod.")]
        public float chargePerSecond = 9f;

        [Header("Lift (pod-local, Y of the platform's top surface)")]
        public float liftRestY = -0.355f;
        public float liftUpY = 0.494f;
        [Tooltip("Drone centre above the platform's top surface (its skids touch the platform).")]
        public float droneOnPlatform = 0.123f;
        [Tooltip("Where the drone hovers above the pod on its way in or out.")]
        public Vector3 hoverLocal = new Vector3(0f, 1.15f, 0f);

        [Header("Moving parts (auto-found by name under the model)")]
        public Transform doorL;
        public Transform doorR;
        public Transform lift;
        public Transform column;
        [Tooltip("How far the doors swing open, degrees.")]
        public float doorOpenAngle = 112f;
        [Tooltip("Seconds for the whole open-and-raise (or lower-and-close) sequence.")]
        public float roofSeconds = 1.4f;

        [Header("Charge light (auto-found: child named 'Lamp')")]
        public Renderer lamp;

        // ── Synced state ──────────────────────────────────────────────────
        private readonly SyncVar<NetworkObject> housed = new SyncVar<NetworkObject>();
        // Doors open + lift up. Named for the old folding roof; same meaning: "open up".
        private readonly SyncVar<bool> roofOpen = new SyncVar<bool>();

        public NetworkObject HousedNob => housed.Value;
        public DroneController Housed => housed.Value != null ? housed.Value.GetComponent<DroneController>() : null;
        public bool IsEmpty => housed.Value == null;
        public bool RoofOpen => roofOpen.Value;

        /// <summary>0..1 through the whole sequence (doors first, then the lift). Animated locally.</summary>
        public float RoofAmount => roofT;
        /// <summary>0 = doors shut, 1 = fully open.</summary>
        public float DoorAmount => Mathf.Clamp01(roofT / 0.35f);
        /// <summary>0 = lift down, 1 = platform flush with the roof.</summary>
        public float LiftAmount => Mathf.Clamp01((roofT - 0.35f) / 0.65f);

        public float LiftY => Mathf.Lerp(liftRestY, liftUpY, Ease(LiftAmount));

        /// <summary>Where the drone sits right now: on the platform, wherever the lift is.</summary>
        public Vector3 SeatPosition => transform.TransformPoint(new Vector3(0f, LiftY + droneOnPlatform, 0f));
        /// <summary>The seat with the lift down, whatever it is doing now. Zero for position().</summary>
        public Vector3 RestSeatPosition => transform.TransformPoint(new Vector3(0f, liftRestY + droneOnPlatform, 0f));
        /// <summary>The seat with the lift all the way up.</summary>
        public Vector3 TopSeatPosition => transform.TransformPoint(new Vector3(0f, liftUpY + droneOnPlatform, 0f));
        public Vector3 HoverPosition => transform.TransformPoint(hoverLocal);

        private DronePodBlock block;
        public DronePodBlock Block => block != null ? block : (block = GetComponent<DronePodBlock>());

        private float roofT;
        private float lampPulse;
        private Material lampMat;
        private float columnBaseY;

        // ─────────────────────────────────────────────────────────────────
        private void Awake()
        {
            if (lamp == null) lamp = FindDeep(transform, "Lamp")?.GetComponent<Renderer>();
            if (doorL == null) doorL = FindDeep(transform, "DoorL");
            if (doorR == null) doorR = FindDeep(transform, "DoorR");
            if (lift == null) lift = FindDeep(transform, "Lift");
            if (column == null) column = FindDeep(transform, "Column");
            if (column != null) columnBaseY = column.localPosition.y;
            ApplyLook();
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        private static float Ease(float x) => x * x * (3f - 2f * x);

        // ── Look ──────────────────────────────────────────────────────────
        private void Update()
        {
            float target = roofOpen.Value ? 1f : 0f;
            if (!Mathf.Approximately(roofT, target))
            {
                roofT = Mathf.MoveTowards(roofT, target, Time.deltaTime / Mathf.Max(0.05f, roofSeconds));
                ApplyLook();
            }

            if (lamp != null)
            {
                if (lampMat == null)
                {
                    lampMat = lamp.material;
                    lampMat.EnableKeyword("_EMISSION");
                }
                DroneController d = Housed;
                bool charging = d != null && d.IsCharging;
                lampPulse += Time.deltaTime * (charging ? 4f : 1.2f);
                float k = (Mathf.Sin(lampPulse) + 1f) * 0.5f;
                Color c = charging ? Color.Lerp(new Color(0.2f, 0.9f, 0.45f), new Color(0.6f, 1f, 0.75f), k)
                        : d != null ? new Color(0.3f, 0.85f, 1f)
                        : new Color(0.12f, 0.3f, 0.36f);
                lampMat.color = c;
                lampMat.SetColor("_EmissionColor", c * (charging ? 1.6f + k : d != null ? 1.1f : 0.25f));
            }
        }

        /// <summary>Doors swing up and out on their outer hinges; the lift and its column follow.</summary>
        private void ApplyLook()
        {
            float door = Ease(DoorAmount) * doorOpenAngle;
            // A door hinged on +X swings its panel (which points toward -X) up: negative Z rotation.
            if (doorL != null) doorL.localRotation = Quaternion.Euler(0f, 0f, doorL.localPosition.x > 0f ? -door : door);
            if (doorR != null) doorR.localRotation = Quaternion.Euler(0f, 0f, doorR.localPosition.x > 0f ? -door : door);

            float y = LiftY;
            if (lift != null) { Vector3 p = lift.localPosition; p.y = y; lift.localPosition = p; }
            if (column != null)
            {
                Vector3 s = column.localScale;
                s.y = Mathf.Max(0.02f, y - 0.06f - columnBaseY);
                column.localScale = s;
            }
        }

        // ── Port ──────────────────────────────────────────────────────────
        /// <summary>A chest or vault plugged straight into the port, or null.</summary>
        public IItemContainer PortContainer() => Block != null ? Block.DirectContainer : null;

        /// <summary>One line about its power, for the window.</summary>
        public string PowerLine()
        {
            if (Block == null) return "";
            bool wired = false;
            foreach (VehiclePart c in Block.connections) if (c != null) { wired = true; break; }
            if (!GameRules.Bool(GameRules.MachinesNeedPower)) return "not needed in this world";
            if (!wired) return "<color=#8F4A00>not wired</color> · wire it to a Battery with the Connector";
            float s = Block.Speed();
            return s <= 0.01f ? "<color=#A82A17>none right now</color>" : s >= 0.99f ? "OK" : $"<color=#8F4A00>low, charging at {s * 100f:0}% speed</color>";
        }

        /// <summary>What the port is plugged into, for the window. Null = nothing.</summary>
        public string PortTargetName()
        {
            if (Block == null) return null;
            BaseBlock b = Block.BlockAtPort;
            if (b is ChestBlock || b is StorageVaultBlock)
                return b.definition != null ? b.definition.itemName : b.name.Replace("(Clone)", "");
            if (Block.PortHasPipe) return "Item pipe";
            return null;
        }

        /// <summary>Kept for old callers; a pod is a block now and rotates like one.</summary>
        public static Quaternion PlacementRotation(Vector3 pos, Vector3 playerForward) => Quaternion.identity;

        // ══════════════════════════════════════════════════════════════════
        //  Client requests
        // ══════════════════════════════════════════════════════════════════

        public void RequestInsertFromHotbar(int hotbarSlot) => RpcInsert(false, hotbarSlot);
        public void RequestInsertFromCursor() => RpcInsert(true, -1);
        public void RequestTakeOut() => RpcTakeOut();
        public void RequestPickUp() => RpcPickUp();
        public void RequestRename(string newName) => RpcRename(newName);

        private float chargingUntil;

        /// <summary>Server: the drone inside is charging, so the pod needs power.</summary>
        public bool ServerCharging => Time.time < chargingUntil && !IsEmpty;

        /// <summary>The drone's owner, every second while charge() runs. Its battery lives on that machine.</summary>
        public void RequestCharging(bool on) => RpcCharging(on);

        [ServerRpc(RequireOwnership = false)]
        private void RpcCharging(bool on, NetworkConnection conn = null) => chargingUntil = on ? Time.time + 2.5f : 0f;

        [ServerRpc(RequireOwnership = false)]
        private void RpcInsert(bool fromCursor, int hotbarSlot, NetworkConnection conn = null)
        {
            PlayerInventory inv = InventoryOf(conn);
            if (inv == null || !InReach(inv)) return;
            if (!IsEmpty) { Tell(conn, "There's already a drone in this pod."); return; }

            ItemStack stack = fromCursor ? inv.ServerGetCursor() : inv.GetSlot(hotbarSlot);
            ItemDefinition item = stack?.item;
            if (item == null || item.deployablePrefab == null ||
                item.deployablePrefab.GetComponent<DroneController>() == null)
            { Tell(conn, "Only a drone fits in a drone pod."); return; }

            if (fromCursor)
            {
                int left = stack.amount - 1;
                inv.ServerSetCursor(left > 0 ? item : null, left);
            }
            else if (!inv.ServerConsume(hotbarSlot, 1)) return;

            ServerSpawnDroneInside(item.deployablePrefab, conn, null, -1f, null);
        }

        /// <summary>Spawns a drone inside this pod, owned by <paramref name="owner"/>. Also used when a world loads.</summary>
        [Server]
        public DroneController ServerSpawnDroneInside(GameObject prefab, NetworkConnection owner,
                                                      string name, float energy, ItemStack[] cargo)
        {
            GameObject go = Instantiate(prefab, SeatPosition, transform.rotation);
            DroneController drone = go.GetComponent<DroneController>();
            NetworkObject nob = go.GetComponent<NetworkObject>();
            if (drone == null || nob == null) { Destroy(go); return null; }

            if (energy >= 0f) drone.energy = Mathf.Clamp(energy, 0f, drone.maxEnergy);
            if (cargo != null) go.GetComponent<DroneCargo>()?.Restore(cargo);

            ServerManager.Spawn(nob, owner);
            drone.ServerSetHome(this);
            if (!string.IsNullOrEmpty(name)) drone.ServerSetName(name);
            housed.Value = nob;
            roofOpen.Value = false;
            return drone;
        }

        [ServerRpc(RequireOwnership = false)]
        private void RpcTakeOut(NetworkConnection conn = null)
        {
            PlayerInventory inv = InventoryOf(conn);
            if (inv == null || !InReach(inv)) return;

            DroneController drone = Housed;
            if (drone == null) return;
            if (drone.Owner != conn && drone.Owner.IsValid) { Tell(conn, "That drone belongs to another player."); return; }

            DroneCargo hold = drone.GetComponent<DroneCargo>();
            if (hold != null && hold.TotalItems > 0)
            { Tell(conn, "Empty the drone's cargo hold first."); return; }

            ItemDefinition item = DroneItem();
            if (item == null) return;

            ItemStack held = inv.ServerGetCursor();
            if (held == null || held.item == null) inv.ServerSetCursor(item, 1);
            else if (held.item == item && held.amount < item.MaxStack) inv.ServerSetCursor(item, held.amount + 1);
            else if (!inv.ServerTryAdd(item, 1)) { Tell(conn, "No room in your inventory."); return; }

            housed.Value = null;
            roofOpen.Value = false;
            ServerManager.Despawn(drone.NetworkObject);
        }

        [ServerRpc(RequireOwnership = false)]
        private void RpcPickUp(NetworkConnection conn = null)
        {
            PlayerInventory inv = InventoryOf(conn);
            if (inv == null || !InReach(inv)) return;
            if (!IsEmpty) { Tell(conn, "Take the drone out first."); return; }
            if (Block == null || BlockPlacer.Instance == null) return;

            ItemDefinition item = Block.definition != null ? Block.definition : PodItem();
            if (item == null) return;
            if (!inv.ServerTryAdd(item, 1)) { Tell(conn, "No room in your inventory."); return; }

            ServerOrphanDrones();
            BlockPlacer.Instance.RemoveBlock(Block);
        }

        /// <summary>Drones that called this pod home have nowhere to go back to.</summary>
        [Server]
        public void ServerOrphanDrones()
        {
            foreach (DroneController d in DroneController.All)
                if (d != null && d.HomePod == this) d.ServerSetHome(null);
        }

        [ServerRpc(RequireOwnership = false)]
        private void RpcRename(string newName, NetworkConnection conn = null)
        {
            DroneController drone = Housed;
            if (drone == null) return;
            if (drone.Owner != conn && drone.Owner.IsValid) { Tell(conn, "That drone belongs to another player."); return; }
            drone.ServerSetName(newName);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Server: the drone coming and going
        // ══════════════════════════════════════════════════════════════════

        [Server]
        public void ServerSetRoof(bool open) => roofOpen.Value = open;

        /// <summary>A drone arriving home. False if another drone is already inside or it isn't actually here.</summary>
        [Server]
        public bool ServerTryHouse(DroneController drone)
        {
            if (drone == null) return false;
            if (housed.Value != null && housed.Value != drone.NetworkObject) return false;
            if (Vector3.Distance(drone.transform.position, TopSeatPosition) > 0.9f &&
                Vector3.Distance(drone.transform.position, SeatPosition) > 0.9f) return false;
            housed.Value = drone.NetworkObject;
            return true;
        }

        [Server]
        public void ServerRelease(DroneController drone)
        {
            if (drone != null && housed.Value == drone.NetworkObject) housed.Value = null;
            if (Block != null) { Block.pushing = false; Block.pushView = null; }
        }

        /// <summary>
        /// unload(): straight into a chest/vault at the port, or start pushing
        /// into the pipe at the port. Returns items moved (or queued for the
        /// pipe), or -1 with an error.
        /// </summary>
        [Server]
        public int ServerUnload(DroneCargo hold, int[] plan, out string error)
        {
            error = null;
            IItemContainer chest = PortContainer();
            if (chest != null)
            {
                int wanted = DroneCargo.Total(plan);
                int moved = hold.MoveInto(chest, plan);
                if (wanted > 0 && moved == 0) error = "That chest is full";
                return moved;
            }
            if (Block != null && Block.PortHasPipe)
            {
                int queued = DroneCargo.Total(plan);
                Block.pushView = hold.View(plan);
                Block.pushing = queued > 0;
                return queued;
            }
            error = "Nothing is plugged into the pod's port. Put a chest against the blue port on its front, or run an item pipe to it.";
            return -1;
        }

        // ── Helpers ───────────────────────────────────────────────────────
        private bool InReach(PlayerInventory inv) =>
            Vector3.Distance(inv.transform.position, transform.position) < 10f;

        /// <summary>Server: tell one player why something didn't happen.</summary>
        [Server]
        public void ServerTell(NetworkConnection conn, string text) => Tell(conn, text);

        private void Tell(NetworkConnection conn, string text)
        {
            if (conn != null && conn.IsValid) TargetMessage(conn, text);
        }

        [TargetRpc]
        private void TargetMessage(NetworkConnection conn, string text) => Message?.Invoke(this, text);

        public static ItemDefinition DroneItem() => ItemWith<DroneController>();
        public static ItemDefinition PodItem() => ItemWith<ChargingDock>();

        private static ItemDefinition ItemWith<T>() where T : Component
        {
            ItemRegistry reg = ItemRegistry.Instance;
            if (reg == null) return null;
            foreach (ItemDefinition it in reg.items)
            {
                if (it == null) continue;
                if (it.deployablePrefab != null && it.deployablePrefab.GetComponent<T>() != null) return it;
                if (it.blockPrefab != null && it.blockPrefab.GetComponent<T>() != null) return it;
            }
            return null;
        }

        private static PlayerInventory InventoryOf(NetworkConnection conn)
        {
            if (conn == null) return PlayerInventory.LocalInstance;
            foreach (NetworkObject nob in conn.Objects)
                if (nob != null && nob.TryGetComponent(out PlayerInventory inv)) return inv;
            return null;
        }
    }
}
