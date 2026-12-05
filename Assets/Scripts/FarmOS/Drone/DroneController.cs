// FarmOS — programmable farm drone (networked).
//
// Ownership model:
//   • The player who deploys a drone owns it (FishNet ownership, given at spawn
//     by DronePlacer). Only the owner's laptop can see it and run scripts on it.
//   • Scripts run on the OWNER's client; movement is client-authoritative and
//     replicated to everyone through the NetworkTransform on the prefab.
//   • say() is replicated so every player sees the speech bubble.
//
// Offline (TestScene, no NetworkManager): the drone behaves as if locally
// owned, same pattern as PlayerController's offline dev mode.
using System;
using System.Collections;
using System.Collections.Generic;
using FarmOS.Scripting;
using FishNet;
using FishNet.Object;
using UnityEngine;

namespace FarmOS
{
    public class DroneController : NetworkBehaviour
    {
        public static readonly List<DroneController> All = new List<DroneController>();

        /// <summary>Drones the local player may program (owned, or offline).</summary>
        public static List<DroneController> OwnedByLocal()
        {
            var list = new List<DroneController>();
            foreach (DroneController d in All)
                if (d != null && d.IsOwnedByLocal) list.Add(d);
            return list;
        }

        [Header("Identity")]
        public string droneName = "Drone-01";

        [Header("Energy")]
        public float maxEnergy = 100f;
        public float energy = 100f;
        [Tooltip("Energy cost for each meter of travel")]
        public float energyPerMeter = 1f;
        [Tooltip("Flat energy cost for a scan() call")]
        public float scanCost = 0.5f;
        [Tooltip("Flat energy cost for a harvest() call")]
        public float harvestCost = 1f;
        [Tooltip("Flat energy cost for a plant() call")]
        public float plantCost = 0.5f;

        /// <summary>Items in the cargo hold, as last reported by the server.</summary>
        private int cargoCount;

        /// <summary>True while sitting on / hovering over a charging dock.</summary>
        public bool IsCharging { get; private set; }

        [Header("Movement")]
        public float moveSpeed = 3.5f;          // meters per second
        public float maxStepMeters = 50f;       // longest single move command
        public bool checkCollisions = true;
        public LayerMask collisionMask = ~0;

        [Header("Idle hover")]
        public float bobAmplitude = 0.06f;
        public float bobFrequency = 1.2f;

        // ── Runtime ──────────────────────────────────────────────────────
        public ScriptState State => runtime?.State ?? ScriptState.Idle;
        public bool IsRunning => runtime != null && runtime.State == ScriptState.Running;
        public string RunningFileName { get; private set; }

        /// <summary>True when the local player may program this drone.</summary>
        public bool IsOwnedByLocal => offlineMode || IsOwner;

        /// <summary>Console lines (print output, status, errors) for the IDE.</summary>
        public event Action<string, ConsoleLineKind> ConsoleLine;

        public enum ConsoleLineKind { Output, Info, Error, Success }

        private ScriptRuntime runtime;
        private HostCall activeCall;            // the world-action currently animating
        private Vector3 homePos;
        private Vector3 restPos;                // where the drone "is" ignoring bob
        private float bobT;
        private Quaternion targetTilt = Quaternion.identity;
        private TextMesh sayText;
        private float sayUntil;
        private bool settled;                   // has found the ground after spawn
        private bool offlineMode;               // no NetworkManager → local control

        // ─────────────────────────────────────────────────────────────────
        private void Awake()
        {
            if (GetComponent<DroneCargo>() == null) gameObject.AddComponent<DroneCargo>();
            homePos = transform.position;
            restPos = transform.position;
            energy = maxEnergy;
        }

        private void Start()
        {
            // Offline / editor testing (same pattern as PlayerController)
            if (InstanceFinder.NetworkManager == null)
                offlineMode = true;
        }

        public override void OnStartClient()
        {
            // Deterministic per-drone name — ObjectId matches on every client.
            droneName = $"Drone-{(ObjectId % 900) + 100}";
            homePos = transform.position;
            restPos = transform.position;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Update()
        {
            // Non-controlling clients only billboard the say text; the
            // NetworkTransform replicates all movement from the owner.
            if (!IsOwnedByLocal)
            {
                if (sayText != null && Time.time > sayUntil && sayText.gameObject.activeSelf)
                    sayText.gameObject.SetActive(false);
                return;
            }

            // settle ~1.2 m above the ground once the (runtime-generated) terrain exists
            if (!settled && !IsRunning && TryFindGroundBelow(out Vector3 groundPoint))
            {
                restPos = groundPoint + Vector3.up * 1.2f;
                homePos = restPos;
                settled = true;
            }

            PumpScript();

            // Charging: ONLY on a charging dock (no more free solar trickle).
            ChargingDock dock = ChargingDock.DockAt(restPos);
            IsCharging = dock != null && energy < maxEnergy;
            if (dock != null && energy < maxEnergy)
                energy = Mathf.Min(maxEnergy, energy + dock.chargePerSecond * Time.deltaTime);

            // hover bob + gentle tilt return
            bobT += Time.deltaTime * bobFrequency * Mathf.PI * 2f;
            float bob = Mathf.Sin(bobT) * bobAmplitude;
            transform.position = restPos + new Vector3(0f, bob, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetTilt, Time.deltaTime * 5f);

            if (sayText != null && Time.time > sayUntil && sayText.gameObject.activeSelf)
                sayText.gameObject.SetActive(false);
        }

        /// <summary>
        /// Highest surface under the drone, ignoring its OWN colliders. A plain
        /// downward Raycast starting above the drone hits the drone itself, which
        /// made it settle a body-height too high (and miss its charging dock).
        /// </summary>
        private bool TryFindGroundBelow(out Vector3 point)
        {
            point = default;
            Vector3 origin = restPos + Vector3.up * 2f;

            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 500f,
                                                   collisionMask, QueryTriggerInteraction.Ignore);
            bool found = false;
            float best = float.MaxValue;
            foreach (RaycastHit h in hits)
            {
                if (h.collider.transform == transform || h.collider.transform.IsChildOf(transform)) continue;
                if (h.distance < best) { best = h.distance; point = h.point; found = true; }
            }
            return found;
        }

        // ── Script control ───────────────────────────────────────────────
        public void RunScript(string source, string fileName)
        {
            if (!IsOwnedByLocal)
            {
                Emit("This drone belongs to another player.", ConsoleLineKind.Error);
                return;
            }
            if (IsRunning)
            {
                Emit("A script is already running — stop it first.", ConsoleLineKind.Error);
                return;
            }

            RunningFileName = fileName;
            runtime = new ScriptRuntime(UnlockManager.IsUnlocked);
            runtime.BindDeviceCall("move", null);      // variant lock handled in HandleCall
            runtime.BindDeviceCall("sleep", null);
            runtime.BindDeviceCall("energy", null);
            runtime.BindDeviceCall("position", null);
            runtime.BindDeviceCall("scan", "scan");
            runtime.BindDeviceCall("say", "say");
            runtime.BindDeviceCall("home", null);
            runtime.BindDeviceCall("docked", null);
            // Farming (one unlock: the Harvester Arm)
            runtime.BindDeviceCall("harvest", "harvest");
            runtime.BindDeviceCall("crop", "harvest");
            runtime.BindDeviceCall("ripe", "harvest");
            runtime.BindDeviceCall("cargo", "harvest");
            runtime.BindDeviceCall("unload", "harvest");
            runtime.BindDeviceCall("plant", "harvest");
            runtime.BindDeviceCall("block", null);        // free: knowing what's below is basic

            Emit($"► Running {fileName} on {droneName}", ConsoleLineKind.Info);
            runtime.Start(source);
        }

        public void StopScript()
        {
            if (runtime == null) return;
            runtime.Stop();
            if (activeCall != null) { activeCall = null; StopAllCoroutines(); }
            Emit("■ Stopped.", ConsoleLineKind.Info);
        }

        private bool finishedAnnounced = true;

        private void PumpScript()
        {
            if (runtime == null) return;

            while (runtime.TryDequeueOutput(out string line))
                Emit(line, ConsoleLineKind.Output);

            if (activeCall == null && runtime.State == ScriptState.Running &&
                runtime.TryDequeueCall(out HostCall call))
            {
                activeCall = call;
                HandleCall(call);
            }

            if (runtime.State != ScriptState.Running && !finishedAnnounced)
            {
                finishedAnnounced = true;
                switch (runtime.State)
                {
                    case ScriptState.Finished:
                        Emit("√ Script finished.", ConsoleLineKind.Success);
                        break;
                    case ScriptState.Failed:
                        string where = runtime.ErrorLine > 0 ? $" (line {runtime.ErrorLine})" : "";
                        Emit($"× Error{where}: {runtime.ErrorText}", ConsoleLineKind.Error);
                        break;
                    case ScriptState.Stopped:
                        break;
                }
            }
            else if (runtime.State == ScriptState.Running)
                finishedAnnounced = false;
        }

        private void Emit(string text, ConsoleLineKind kind) => ConsoleLine?.Invoke(text, kind);

        // ── Host call dispatch (owner client main thread) ────────────────
        private void HandleCall(HostCall call)
        {
            try
            {
                switch (call.Name)
                {
                    case "move": DispatchMove(call); break;

                    case "sleep":
                        {
                            if (call.Args.Length != 1)
                                throw new PyError("sleep() takes 1 argument: seconds", call.Line);
                            float secs = (float)PyInterpreter.AsNum(call.Args[0], call.Line);
                            secs = Mathf.Clamp(secs, 0f, 60f);
                            StartCoroutine(CoSleep(call, secs));
                            break;
                        }

                    case "energy":
                        Complete(call, (double)Mathf.Round(energy * 10f) / 10.0);
                        break;

                    case "position":
                        {
                            Vector3 p = restPos - homePos;
                            Complete(call, new List<object>
                            {
                                (double)Mathf.Round(p.x * 100f) / 100.0,
                                (double)Mathf.Round(p.y * 100f) / 100.0,
                                (double)Mathf.Round(p.z * 100f) / 100.0,
                            });
                            break;
                        }

                    case "scan":
                        {
                            if (!TrySpend(scanCost, call)) break;
                            double dist = -1;
                            // self-filtered, same reason as the settle raycast
                            if (TryFindGroundBelow(out Vector3 ground))
                            {
                                float d = restPos.y - ground.y;
                                if (d >= 0f && d <= 100f) dist = Mathf.Round(d * 100f) / 100.0;
                            }
                            Complete(call, dist);
                            break;
                        }

                    case "say":
                        {
                            if (call.Args.Length != 1)
                                throw new PyError("say() takes 1 argument: text", call.Line);
                            BroadcastSay(PyInterpreter.Str(call.Args[0]));
                            Complete(call, null);
                            break;
                        }

                    case "home":
                        {
                            Vector3 delta = homePos - restPos;
                            BeginMove(call, delta);
                            break;
                        }

                    case "docked":
                        Complete(call, ChargingDock.DockAt(restPos) != null);
                        break;

                    // ── Farming ───────────────────────────────────────────
                    case "crop":
                        {
                            // Read from this client's mirror of the farm — instant, free.
                            FarmManager fm = FarmManager.Instance;
                            string name = "none";
                            if (fm != null && fm.TryGetTile(FarmGrid.WorldToTile(restPos), out FarmTileNet t))
                            {
                                CropDefinition c = FarmManager.CropById(t.crop);
                                name = c != null ? c.cropName.ToLowerInvariant() : (t.HasCrop ? t.crop : "soil");
                            }
                            Complete(call, name);
                            break;
                        }

                    case "ripe":
                        {
                            FarmManager fm = FarmManager.Instance;
                            Complete(call, fm != null && fm.IsRipe(FarmGrid.WorldToTile(restPos)));
                            break;
                        }

                    case "cargo":
                        {
                            FarmManager fm = FarmManager.Instance;
                            if (fm == null || offlineMode || NetworkObject == null) { Complete(call, 0.0); break; }
                            // Ask the server: you can move items in by hand at any time,
                            // so the drone can't know its own hold from memory.
                            fm.RequestDroneCargo(NetworkObject, (n, err, _) =>
                            {
                                cargoCount = n;
                                if (err != null) FailCall(call, err); else Complete(call, (double)n);
                            });
                            break;
                        }

                    case "block":
                        Complete(call, DescribeBelow(false));
                        break;

                    case "plant":
                        {
                            FarmManager fm = FarmManager.Instance;
                            NetworkObject nob = NetworkObject;
                            if (fm == null || offlineMode || nob == null)
                            { FailCall(call, "plant() needs the game world — there is no farm here."); break; }
                            if (call.Args.Length > 1)
                            { FailCall(call, "plant() takes at most 1 argument: the crop name, e.g. plant(\"wheat\")"); break; }
                            string filter = call.Args.Length == 1 ? PyInterpreter.Str(call.Args[0]) : null;
                            if (!TrySpend(plantCost, call)) break;

                            fm.RequestDronePlant(nob, FarmGrid.WorldToTile(restPos), filter, (ok, err, cargo) =>
                            {
                                cargoCount = cargo;
                                if (err != null) FailCall(call, err);
                                else
                                {
                                    if (ok > 0) StartCoroutine(CoDip());
                                    Complete(call, ok > 0);
                                }
                            });
                            break;
                        }

                    case "harvest":
                        {
                            FarmManager fm = FarmManager.Instance;
                            NetworkObject nob = NetworkObject;
                            if (fm == null || offlineMode || nob == null)
                            { FailCall(call, "harvest() needs the game world — there is no farm here."); break; }
                            if (!TrySpend(harvestCost, call)) break;

                            fm.RequestDroneHarvest(nob, FarmGrid.WorldToTile(restPos), (got, err, cargo) =>
                            {
                                cargoCount = cargo;
                                if (err != null) FailCall(call, err);
                                else
                                {
                                    if (got > 0) StartCoroutine(CoDip());
                                    Complete(call, (double)got);
                                }
                            });
                            break;
                        }

                    case "unload":
                        {
                            FarmManager fm = FarmManager.Instance;
                            NetworkObject nob = NetworkObject;
                            if (fm == null || offlineMode || nob == null)
                            { FailCall(call, "unload() needs the game world."); break; }

                            fm.RequestDroneUnload(nob, (moved, err, cargo) =>
                            {
                                cargoCount = cargo;
                                if (err != null) FailCall(call, err);
                                else Complete(call, (double)moved);
                            });
                            break;
                        }

                    default:
                        FailCall(call, $"Unknown device call '{call.Name}'");
                        break;
                }
            }
            catch (PyError pe) { FailCall(call, pe.Message); }
            catch (Exception ex) { FailCall(call, "Drone error: " + ex.Message); }
        }

        private static readonly Dictionary<string, Vector3> Directions =
            new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase)
        {
            { "forward", Vector3.forward }, { "f", Vector3.forward },
            { "back", Vector3.back },       { "backward", Vector3.back }, { "b", Vector3.back },
            { "left", Vector3.left },       { "l", Vector3.left },
            { "right", Vector3.right },     { "r", Vector3.right },
            { "up", Vector3.up },           { "u", Vector3.up },
            { "down", Vector3.down },       { "d", Vector3.down },
        };

        private void DispatchMove(HostCall call)
        {
            object[] a = call.Args;

            // move("forward")  /  move("forward", 3)
            if (a.Length >= 1 && a[0] is string dirName)
            {
                if (!UnlockManager.IsUnlocked("move_basic"))
                { FailCall(call, "move() is locked — open FarmOS > Upgrades"); return; }

                if (!Directions.TryGetValue(dirName.Trim(), out Vector3 dir))
                { FailCall(call, $"Unknown direction '{dirName}'. Try \"forward\", \"back\", \"left\", \"right\", \"up\" or \"down\""); return; }

                double steps = 1;
                if (a.Length == 2) steps = PyInterpreter.AsNum(a[1], call.Line);
                else if (a.Length > 2)
                { FailCall(call, "move(direction) takes at most 2 arguments: direction and steps"); return; }

                BeginMove(call, dir * (float)steps);
                return;
            }

            // move(x, y, z)
            if (a.Length == 3)
            {
                if (!UnlockManager.IsUnlocked("move_vector"))
                {
                    FailCall(call,
                        "move(x, y, z) is locked — unlock Vector Movement in FarmOS > Upgrades. " +
                        "For now use move(\"forward\"), move(\"up\", 2), …");
                    return;
                }
                float x = (float)PyInterpreter.AsNum(a[0], call.Line);
                float y = (float)PyInterpreter.AsNum(a[1], call.Line);
                float z = (float)PyInterpreter.AsNum(a[2], call.Line);
                BeginMove(call, new Vector3(x, y, z));
                return;
            }

            FailCall(call, "move() usage: move(\"forward\") · move(\"up\", 3) · move(x, y, z)");
        }

        // ── Movement ─────────────────────────────────────────────────────
        private void BeginMove(HostCall call, Vector3 delta)
        {
            float dist = delta.magnitude;
            if (dist < 0.001f) { Complete(call, null); return; }

            if (dist > maxStepMeters)
            { FailCall(call, $"That single move is too far ({dist:0.#} m). Max is {maxStepMeters:0} m — split it into steps."); return; }

            float cost = dist * energyPerMeter;
            if (energy + 0.0001f < cost)
            {
                FailCall(call,
                    $"Not enough energy: need {cost:0.#}, have {energy:0.#}. " +
                    "Land on a charging dock to recharge (check docked() and energy()).");
                return;
            }

            Vector3 target = restPos + delta;

            if (checkCollisions)
            {
                Vector3 half = Vector3.one * 0.45f;   // slightly smaller than the 1m cube
                if (Physics.BoxCast(restPos, half, delta.normalized, out RaycastHit hit,
                                    Quaternion.identity, dist, collisionMask, QueryTriggerInteraction.Ignore))
                {
                    if (!hit.collider.transform.IsChildOf(transform))
                    {
                        float safe = Mathf.Max(0f, hit.distance - 0.05f);
                        FailCall(call, $"Path blocked by '{hit.collider.gameObject.name}' after {safe:0.##} m.");
                        return;
                    }
                }
            }

            energy -= cost;
            StartCoroutine(CoMove(call, target, dist, delta.normalized));
        }

        private IEnumerator CoMove(HostCall call, Vector3 target, float dist, Vector3 dir)
        {
            Vector3 from = restPos;
            float duration = Mathf.Max(0.08f, dist / Mathf.Max(0.01f, moveSpeed));
            float t = 0f;

            // lean into horizontal travel a touch
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude > 0.01f)
                targetTilt = Quaternion.AngleAxis(10f, Vector3.Cross(Vector3.up, flat).normalized * -1f);

            while (t < duration)
            {
                t += Time.deltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
                restPos = Vector3.Lerp(from, target, k);
                yield return null;
            }
            restPos = target;
            targetTilt = Quaternion.identity;
            Complete(call, null);
        }

        private IEnumerator CoSleep(HostCall call, float secs)
        {
            yield return new WaitForSeconds(secs);
            Complete(call, null);
        }

        /// <summary>Little dip-and-rise so you can see the drone pick a crop.</summary>
        private IEnumerator CoDip()
        {
            Quaternion from = targetTilt;
            targetTilt = Quaternion.Euler(18f, 0f, 0f);
            yield return new WaitForSeconds(0.25f);
            targetTilt = from;
        }

        // ── Read-outs for the drone window ────────────────────────────────
        public float Energy => energy;
        public float MaxEnergy => maxEnergy;
        /// <summary>Position relative to where it was deployed — what position() returns.</summary>
        public Vector3 RelativePosition => restPos - homePos;
        public bool IsDocked => ChargingDock.DockAt(restPos) != null;
        public string LastError => runtime != null && runtime.State == ScriptState.Failed ? runtime.ErrorText : null;

        /// <summary>
        /// What is directly below the drone. Short lowercase names for scripts
        /// ("soil", "wheat", "ground", "water", "chest", ...); with
        /// <paramref name="pretty"/> a readable line for the info window.
        /// </summary>
        public string DescribeBelow(bool pretty)
        {
            Vector3 origin = (IsOwnedByLocal ? restPos : transform.position);
            RaycastHit best = default;
            bool found = false;
            foreach (RaycastHit h in Physics.RaycastAll(origin + Vector3.up * 0.2f, Vector3.down, 100f,
                                                       ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform == transform || h.collider.transform.IsChildOf(transform)) continue;
                if (!found || h.distance < best.distance) { best = h; found = true; }
            }

            // Farmland is drawn without colliders, so check the farm grid first
            // whenever the ray reached the ground (or found nothing loaded yet).
            int terrain = LayerMask.NameToLayer("Terrain");
            bool groundish = !found || best.collider.gameObject.layer == terrain;
            Vector2Int tile = FarmGrid.WorldToTile(origin);
            FarmManager fm = FarmManager.Instance;
            if (groundish && fm != null && fm.TryGetTile(tile, out FarmTileNet t))
            {
                CropDefinition c = FarmManager.CropById(t.crop);
                if (c == null) return pretty ? $"Tilled soil ({(t.wet ? "wet" : "dry")})" : "soil";
                bool ripe = t.stage >= c.RipeStage;
                return pretty ? $"{c.cropName} — {(ripe ? "ripe" : $"stage {t.stage + 1}/{c.stages}")}, {(t.wet ? "wet" : "dry")}"
                              : c.cropName.ToLowerInvariant();
            }

            if (!found)
            {
                if (TerrainManager.Instance != null && TerrainManager.Instance.IsUnderwater(origin.x, origin.z))
                    return pretty ? "Water" : "water";
                return pretty ? "Nothing within 100 m" : "none";
            }

            GameObject go = best.collider.gameObject;
            if (go.layer == terrain || go.GetComponentInParent<TerrainChunk>() != null)
            {
                bool wet = TerrainManager.Instance != null && TerrainManager.Instance.IsUnderwater(best.point.x, best.point.z);
                return wet ? (pretty ? "Water" : "water") : (pretty ? "Ground (can be tilled)" : "ground");
            }
            if (go.layer == LayerMask.NameToLayer("Water")) return pretty ? "Water" : "water";

            BaseBlock block = GridSnap.FindBlock(best);
            if (block != null)
            {
                string name = block.definition != null ? block.definition.itemName : block.name.Replace("(Clone)", "");
                return pretty ? name : name.Trim().ToLowerInvariant();
            }
            if (go.GetComponentInParent<TreeNode>() != null || go.GetComponentInParent<StumpNode>() != null)
                return pretty ? "Tree" : "tree";
            if (go.GetComponentInParent<OreNode>() != null) return pretty ? "Ore" : "ore";
            if (go.GetComponentInParent<RockNode>() != null) return pretty ? "Rock" : "rock";
            if (go.GetComponentInParent<DroneController>() != null) return pretty ? "Another drone" : "drone";
            if (go.GetComponentInParent<ChargingDock>() != null) return pretty ? "Charging dock" : "dock";
            return pretty ? go.name : "object";
        }

        private bool TrySpend(float cost, HostCall call)
        {
            if (energy + 0.0001f < cost)
            {
                FailCall(call, $"Not enough energy: need {cost:0.#}, have {energy:0.#}.");
                return false;
            }
            energy -= cost;
            return true;
        }

        private void Complete(HostCall call, object result)
        {
            if (activeCall == call) activeCall = null;
            call.Finish(result);
        }

        private void FailCall(HostCall call, string message)
        {
            if (activeCall == call) activeCall = null;
            call.Fail(message);
        }

        // ── say() speech bubble (replicated) ─────────────────────────────
        private void BroadcastSay(string text)
        {
            if (offlineMode) { ShowSay(text); return; }
            ServerRpcSay(text);
        }

        [ServerRpc]
        private void ServerRpcSay(string text) => ObserversRpcSay(text);

        [ObserversRpc]
        private void ObserversRpcSay(string text) => ShowSay(text);

        private void ShowSay(string text)
        {
            if (sayText == null)
            {
                var go = new GameObject("SayText");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                sayText = go.AddComponent<TextMesh>();
                sayText.characterSize = 0.08f;
                sayText.fontSize = 48;
                sayText.anchor = TextAnchor.LowerCenter;
                sayText.alignment = TextAlignment.Center;
                sayText.color = Color.white;
            }
            sayText.text = text.Length > 60 ? text.Substring(0, 60) + "…" : text;
            sayText.gameObject.SetActive(true);
            sayUntil = Time.time + 3.5f;
        }

        private void LateUpdate()
        {
            if (sayText != null && sayText.gameObject.activeSelf && Camera.main != null)
                sayText.transform.rotation =
                    Quaternion.LookRotation(sayText.transform.position - Camera.main.transform.position);
        }
    }
}
