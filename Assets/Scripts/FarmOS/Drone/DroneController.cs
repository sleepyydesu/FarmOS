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
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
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

        /// <summary>True while a charge() call is filling the battery inside the pod.</summary>
        public bool IsCharging { get; private set; }

        // ── Pod ──────────────────────────────────────────────────────────
        // The pod the drone was put into is its home. Set by the server.
        private readonly SyncVar<NetworkObject> homePod = new SyncVar<NetworkObject>();
        // A name the player typed in the pod window; empty = the default Drone-123.
        private readonly SyncVar<string> customName = new SyncVar<string>();

        /// <summary>The pod this drone lives in, or null (old saves, or its pod was picked up).</summary>
        public ChargingDock HomePod => homePod.Value != null ? homePod.Value.GetComponent<ChargingDock>() : null;

        /// <summary>Inside its own pod right now.</summary>
        public bool IsHome
        {
            get
            {
                ChargingDock pod = HomePod;
                return pod != null && NetworkObject != null && pod.HousedNob == NetworkObject;
            }
        }

        [Header("Rotors (auto-found: Rotor0..3)")]
        public float rotorIdleSpeed = 900f;     // degrees per second
        public float rotorFlySpeed = 2200f;
        private readonly List<Transform> rotors = new List<Transform>();
        private bool flying;                    // a move/launch/landing is animating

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
            customName.OnChange += (_, next, __) => ApplyName();
            homePod.OnChange += (_, __, ___) => OnHomeChanged();
            SetUpArms();
            CollectRotors(transform);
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
            ApplyName();
            homePos = transform.position;
            restPos = transform.position;
            OnHomeChanged();
        }

        /// <summary>The typed name, or a deterministic default (ObjectId matches on every client).</summary>
        private void ApplyName()
        {
            droneName = !string.IsNullOrWhiteSpace(customName.Value)
                ? customName.Value
                : $"Drone-{(ObjectId % 900) + 100}";
        }

        private void OnHomeChanged()
        {
            ChargingDock pod = HomePod;
            if (pod == null) return;
            // position() is measured from the pod, so a script can always find its way back.
            homePos = savedOrigin ?? pod.RestSeatPosition;
            if (IsHome) { restPos = pod.SeatPosition; settled = true; }
        }

        /// <summary>Where position() measures from. Saved, so a script's coordinates mean the same after loading.</summary>
        public Vector3 Origin => homePos;
        private Vector3? savedOrigin;

        /// <summary>From a save: a drone that was out keeps the zero point it left with.</summary>
        public void RestoreOrigin(Vector3 origin) { savedOrigin = origin; homePos = origin; }

        // ── Server: set by the pod ───────────────────────────────────────
        [Server]
        public void ServerSetHome(ChargingDock pod) => homePod.Value = pod != null ? pod.NetworkObject : null;

        [Server]
        public void ServerSetName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            customName.Value = name;
            ApplyName();
        }

        public string CustomName => customName.Value;

        private void CollectRotors(Transform t)
        {
            foreach (Transform c in t)
            {
                if (c.name.StartsWith("Rotor")) rotors.Add(c);
                CollectRotors(c);
            }
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Update()
        {
            SpinRotors();

            // Non-controlling clients only billboard the say text; the
            // NetworkTransform replicates all movement from the owner.
            if (!IsOwnedByLocal)
            {
                if (sayText != null && Time.time > sayUntil && sayText.gameObject.activeSelf)
                    sayText.gameObject.SetActive(false);
                return;
            }

            // Parked in its pod: sit on the seat, no bobbing.
            bool parked = IsHome && !flying;
            if (parked)
            {
                restPos = HomePod.SeatPosition;
                // The pod's build may have settled or driven off since: measure from where it is now.
                savedOrigin = null;
                homePos = HomePod.RestSeatPosition;
                settled = true;
            }
            // A drone from an old save, with no pod: settle above the ground once it exists.
            else if (!settled && !IsRunning && HomePod == null && TryFindGroundBelow(out Vector3 groundPoint))
            {
                restPos = groundPoint + Vector3.up * 1.2f;
                homePos = restPos;
                settled = true;
            }

            CarryOnWhenReady();
            PumpScript();

            // hover bob + gentle tilt return
            bobT += Time.deltaTime * bobFrequency * Mathf.PI * 2f;
            float bob = parked ? 0f : Mathf.Sin(bobT) * bobAmplitude;
            transform.position = restPos + new Vector3(0f, bob, 0f);
            Quaternion baseRot = HomePod != null ? Quaternion.Euler(0f, HomePod.transform.eulerAngles.y, 0f) : Quaternion.identity;
            transform.rotation = Quaternion.Slerp(transform.rotation, baseRot * targetTilt, Time.deltaTime * 5f);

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
        // A script can be saved with the world and carried on when it loads. On top
        // of the interpreter's own state that takes the half-done action: a flight
        // that is paid for but not finished, or what is left of a sleep.
        private string runningSource;
        private Vector3? flightTarget;          // the move in progress is heading here
        private bool homePaid;                  // home() has already taken its energy
        private float sleepUntil;
        private byte[] savedScript;             // loaded with the world, waiting to be carried on
        private float carryOnAt = -1f;
        private Vector3? resumeFlight;
        private bool resumeHomePaid;
        private float resumeSleep = -1f;

        /// <summary>Where the drone is, without the hover bob.</summary>
        public Vector3 RestPosition => IsOwnedByLocal ? restPos : transform.position;

        /// <summary>The running script and exactly where it is, for the world save. Null when none is running here.</summary>
        public byte[] SaveScript()
        {
            if (savedScript != null) return savedScript;   // saved again before it even started
            if (!IsRunning) return null;

            byte[] state = runtime.Snapshot();
            if (!IsRunning) return null;
            using var stream = new System.IO.MemoryStream();
            using var w = new System.IO.BinaryWriter(stream);
            w.Write(RunningFileName ?? "");
            w.Write(runningSource ?? "");

            string doing = activeCall?.Name;
            w.Write((doing == "move" || doing == "home") && flightTarget.HasValue);
            Vector3 t = flightTarget ?? Vector3.zero;
            w.Write(t.x); w.Write(t.y); w.Write(t.z);
            w.Write(doing == "home" && homePaid);
            w.Write(doing == "sleep" ? Mathf.Max(0f, sleepUntil - Time.time) : -1f);

            // It would not hold still (a long calculation): next time it starts from the top.
            w.Write(state?.Length ?? 0);
            if (state != null) w.Write(state);
            w.Flush();
            return stream.ToArray();
        }

        /// <summary>From the world save: carry this script on as soon as the drone is ready.</summary>
        public void LoadScript(byte[] data)
        {
            savedScript = data != null && data.Length > 0 ? data : null;
            carryOnAt = -1f;
        }

        private void CarryOnWhenReady()
        {
            if (savedScript == null) return;
            // The world has to be back first: ground to land on, pods, wires, power.
            if (WorldDeltas.Restoring || WorldGenerator.Instance == null || !WorldGenerator.Instance.IsComplete || PlayerController.Instance == null) return;
            if (carryOnAt < 0f) { carryOnAt = Time.time + 1f; return; }
            if (Time.time < carryOnAt) return;

            byte[] data = savedScript;
            savedScript = null;
            if (IsRunning) return;
            try
            {
                using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data));
                string file = r.ReadString(), source = r.ReadString();
                bool flight = r.ReadBoolean();
                var target = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                resumeFlight = flight ? target : (Vector3?)null;
                resumeHomePaid = r.ReadBoolean();
                resumeSleep = r.ReadSingle();
                int n = r.ReadInt32();
                byte[] state = n > 0 ? r.ReadBytes(n) : null;
                if (state == null) ForgetHalfDone();
                StartScript(source, file, state);
            }
            catch (Exception ex)
            {
                ForgetHalfDone();
                Debug.LogWarning($"[Drone] {droneName}: couldn't carry its script on: {ex.Message}");
            }
        }

        private void ForgetHalfDone() { resumeFlight = null; resumeHomePaid = false; resumeSleep = -1f; }

        /// <summary>The world is closing or the drone was picked up: don't leave its script thread waiting forever.</summary>
        private void OnDestroy() => runtime?.Stop();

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

            savedScript = null;
            ForgetHalfDone();
            StartScript(source, fileName, null);
        }

        private void StartScript(string source, string fileName, byte[] state)
        {
            RunningFileName = fileName;
            runningSource = source;
            activeCall = null;
            flightTarget = null;
            homePaid = false;
            runtime = new ScriptRuntime(UnlockManager.IsUnlocked);
            runtime.BindDeviceCall("move", null);      // variant lock handled in HandleCall
            runtime.BindDeviceCall("sleep", null);
            runtime.BindDeviceCall("energy", null);
            runtime.BindDeviceCall("position", null);
            runtime.BindDeviceCall("scan", "scan");
            runtime.BindDeviceCall("say", "say");
            runtime.BindDeviceCall("home", null);
            runtime.BindDeviceCall("docked", null);
            runtime.BindDeviceCall("charge", null);
            // Farming (one unlock: the Harvester Arm)
            runtime.BindDeviceCall("harvest", "harvest");
            runtime.BindDeviceCall("crop", "harvest");
            runtime.BindDeviceCall("ripe", "harvest");
            runtime.BindDeviceCall("cargo", "harvest");
            runtime.BindDeviceCall("unload", "harvest");
            runtime.BindDeviceCall("unload_except", "harvest");
            runtime.BindDeviceCall("count", "harvest");
            runtime.BindDeviceCall("seeds", "harvest");
            runtime.BindDeviceCall("plant", "harvest");
            runtime.BindDeviceCall("block", null);        // free: knowing what's below is basic

            Emit(state != null ? $"► {droneName} carries on with {fileName}" : $"► Running {fileName} on {droneName}", ConsoleLineKind.Info);
            runtime.Start(source, state);
        }

        public void StopScript()
        {
            if (runtime == null) return;
            runtime.Stop();
            if (activeCall != null) { activeCall = null; StopAllCoroutines(); }
            IsCharging = false;
            flightTarget = null;
            homePaid = false;
            if (flying) FinishFlightAfterStop();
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
                // The first call after loading is the one it was in the middle of.
                Vector3? flight = resumeFlight;
                bool paid = resumeHomePaid;
                float nap = resumeSleep;
                ForgetHalfDone();
                if (flight.HasValue && (call.Name == "move" || call.Name == "home"))
                {
                    Vector3 rest = flight.Value - restPos;
                    if (rest.magnitude < 0.001f) Complete(call, null);
                    else StartCoroutine(CoMove(call, flight.Value, rest.magnitude, rest.normalized));
                    return;
                }
                if (nap >= 0f && call.Name == "sleep") { StartCoroutine(CoSleep(call, nap)); return; }

                switch (call.Name)
                {
                    case "move":
                        // Inside the pod: open up and climb out first.
                        if (IsHome) StartCoroutine(CoLaunchThen(call, () => DispatchMove(call)));
                        else DispatchMove(call);
                        break;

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
                            ChargingDock pod = HomePod;
                            if (pod == null)
                            {
                                // Old save, or the pod was picked up: back to where it started.
                                BeginMove(call, homePos - restPos);
                                break;
                            }
                            if (IsHome) { Complete(call, null); break; }
                            if (!pod.IsEmpty)
                            { FailCall(call, "The pod is busy: another drone is inside it. Wait (sleep) and try home() again."); break; }

                            Vector3 delta = pod.HoverPosition - restPos;
                            float dist = delta.magnitude;
                            if (dist > maxStepMeters * 4f)
                            { FailCall(call, $"Too far from the pod ({dist:0} m). Fly closer first."); break; }
                            if (!paid && energy + 0.0001f < dist * energyPerMeter)
                            { FailCall(call, $"Not enough energy to fly home: need {dist * energyPerMeter:0.#}, have {energy:0.#}."); break; }
                            if (!paid) energy -= dist * energyPerMeter;
                            homePaid = true;
                            StartCoroutine(CoReturnHome(call, pod));
                            break;
                        }

                    case "docked":
                        Complete(call, IsHome);
                        break;

                    case "charge":
                        {
                            if (!IsHome)
                            { FailCall(call, "charge() only works inside the drone's pod. Call home() first."); break; }
                            StartCoroutine(CoCharge(call, HomePod));
                            break;
                        }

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

                    case "count":
                    case "seeds":
                        {
                            FarmManager fm = FarmManager.Instance;
                            NetworkObject nob = NetworkObject;
                            if (fm == null || offlineMode || nob == null) { Complete(call, 0.0); break; }
                            if (call.Args.Length > 1)
                            { FailCall(call, call.Name == "count" ? "count() takes at most 1 argument: what to count, e.g. count(\"wheat\")"
                                                                  : "seeds() takes at most 1 argument: the crop, e.g. seeds(\"wheat\")"); break; }
                            string what = call.Args.Length == 1 ? ItemSpec(call.Args[0], call.Name, call.Line) : "";
                            fm.RequestDroneCount(nob, what, call.Name == "seeds", (n, err, cargo) =>
                            {
                                cargoCount = cargo;
                                if (err != null) FailCall(call, err); else Complete(call, (double)n);
                            });
                            break;
                        }

                    case "unload":
                    case "unload_except":
                        {
                            FarmManager fm = FarmManager.Instance;
                            NetworkObject nob = NetworkObject;
                            string fn = call.Name + "()";
                            if (fm == null || offlineMode || nob == null)
                            { FailCall(call, fn + " needs the game world."); break; }
                            if (!IsHome)
                            { FailCall(call, fn + " only works inside the drone's pod. Call home() first."); break; }

                            bool except = call.Name == "unload_except";
                            if (call.Args.Length > 2 || (except && call.Args.Length == 0))
                            { FailCall(call, except ? "unload_except(what, keep) needs what to keep aboard, e.g. unload_except(\"seeds\") or unload_except(\"seeds\", 10)"
                                                    : "unload() takes at most 2 arguments: what and how many, e.g. unload(\"wheat\", 10)"); break; }
                            string what = call.Args.Length >= 1 ? ItemSpec(call.Args[0], call.Name, call.Line) : "";
                            int amount = -1;     // unload: no cap; unload_except: keep all of them
                            if (call.Args.Length == 2)
                            {
                                double n = PyInterpreter.AsNum(call.Args[1], call.Line);
                                if (n < 0) { FailCall(call, $"{fn}: the amount can't be negative"); break; }
                                amount = (int)n;
                            }

                            fm.RequestDroneUnload(nob, what, amount, except, (moved, err, cargo) =>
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

        /// <summary>A script's item argument: a name, a list of names, or None (everything).</summary>
        private static string ItemSpec(object arg, string fn, int line)
        {
            if (arg == null) return "";
            if (arg is string s) return s.Replace("|", " ");
            if (arg is List<object> list)
            {
                var names = new List<string>();
                foreach (object o in list) names.Add(PyInterpreter.AsStr(o, line).Replace("|", " "));
                return string.Join("|", names);
            }
            throw new PyError($"{fn}(): expected an item name like \"wheat\" or a list of names, got {PyInterpreter.TypeName(arg)}", line);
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
                    "Fly home() and charge() in the pod.");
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
            flightTarget = target;
            yield return CoFly(target, dist, dir);
            flightTarget = null;
            Complete(call, null);
        }

        /// <summary>Straight flight from restPos to target, with a lean into horizontal travel.</summary>
        private IEnumerator CoFly(Vector3 target, float dist, Vector3 dir)
        {
            flying = true;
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
            flying = false;
        }

        // ── Picked up by hand (hold right-click) ─────────────────────────

        /// <summary>Client: put this drone in the backpack, its cargo too.</summary>
        public void RequestPickUp() => RpcPickUp();

        [ServerRpc(RequireOwnership = false)]
        private void RpcPickUp(NetworkConnection conn = null)
        {
            PlayerInventory inv = null;
            if (conn == null) inv = PlayerInventory.LocalInstance;
            else foreach (NetworkObject nob in conn.Objects)
                    if (nob != null && nob.TryGetComponent(out inv)) break;
            if (inv == null || Vector3.Distance(inv.transform.position, transform.position) > 9f) return;
            if (Owner.IsValid && Owner != conn) { TargetPickUpFailed(conn, "That drone belongs to another player"); return; }

            ItemDefinition item = ChargingDock.DroneItem();
            if (item == null) return;

            // Cargo first, so nothing is lost with the drone.
            DroneCargo hold = GetComponent<DroneCargo>();
            if (hold != null)
            {
                for (int i = 0; i < hold.SlotCount; i++)
                {
                    ItemStack s = hold.GetSlot(i);
                    if (s?.item == null || s.amount <= 0) continue;
                    int left = inv.ServerAdd(s.item, s.amount);
                    hold.SetSlot(i, left > 0 ? new ItemStack(s.item, left) : null);
                }
                if (hold.TotalItems > 0) { TargetPickUpFailed(conn, "No room for everything in its cargo hold"); return; }
            }
            if (!inv.ServerTryAdd(item, 1)) { TargetPickUpFailed(conn, "No room in your backpack for the drone"); return; }

            ChargingDock pod = HomePod;
            if (pod != null) pod.ServerRelease(this);
            ServerManager.Despawn(NetworkObject);
        }

        [TargetRpc]
        private void TargetPickUpFailed(NetworkConnection conn, string text) => CombatHUD.Toast(text);

        // ── Pod: leaving and coming home ─────────────────────────────────

        /// <summary>Open the roof, rise out of the pod, close it behind, then run <paramref name="then"/>.</summary>
        private IEnumerator CoLaunchThen(HostCall call, Action then)
        {
            // Doors open, the lift raises us to the roof (we ride it: still
            // "parked"), the arms unfold as it arrives, then we take off.
            ChargingDock pod = HomePod;
            RpcPodRoof(true);
            yield return new WaitForSeconds((pod != null ? pod.roofSeconds : 1f) + ArmSeconds);
            if (pod != null)
            {
                flying = true;
                Vector3 up = pod.HoverPosition - restPos;
                yield return CoFly(pod.HoverPosition, up.magnitude, up.normalized);
            }
            flying = true;   // CoFly cleared it; keep it until the server says we're out
            RpcPodLeave();
            float wait = 0f;
            while (IsHome && wait < 3f) { wait += Time.deltaTime; yield return null; }
            flying = false;
            RpcPodRoof(false);
            then();
        }

        /// <summary>Fly over the pod; it opens and raises its lift; land on it; ride it down (arms fold) and it closes.</summary>
        private IEnumerator CoReturnHome(HostCall call, ChargingDock pod)
        {
            Vector3 over = pod.HoverPosition - restPos;
            yield return CoFly(pod.HoverPosition, over.magnitude, over.normalized);
            flying = true;

            if (!pod.IsEmpty)
            {
                flying = false;
                FailCall(call, "The pod got busy: another drone went in first.");
                yield break;
            }

            RpcPodRoof(true);
            yield return new WaitForSeconds(pod.roofSeconds);
            Vector3 down = pod.TopSeatPosition - restPos;
            yield return CoFly(pod.TopSeatPosition, down.magnitude, down.normalized);
            flying = true;   // stay "in flight" until the server confirms we're in
            RpcPodEnter();

            float wait = 0f;
            while (!IsHome && wait < 3f) { wait += Time.deltaTime; yield return null; }
            flying = false;  // parked: ride the lift down from here
            if (!IsHome) { FailCall(call, "Couldn't get into the pod."); yield break; }

            RpcPodRoof(false);
            yield return new WaitForSeconds(pod.roofSeconds);
            Complete(call, null);
        }

        /// <summary>charge(): fill the battery from the pod. Blocks until full; returns the energy.</summary>
        private IEnumerator CoCharge(HostCall call, ChargingDock pod)
        {
            bool powered = GameRules.Bool(GameRules.MachinesNeedPower) && pod.Block != null;
            if (powered && energy < maxEnergy && !pod.Block.connections.Exists(c => c != null))
            {
                FailCall(call, "This pod has no power. Wire it to a Battery with the Connector tool.");
                yield break;
            }

            IsCharging = energy < maxEnergy;
            float nextAsk = 0f, dark = 0f;
            bool warned = false;
            while (energy < maxEnergy && IsHome)
            {
                float speed = 1f;
                if (powered)
                {
                    if (Time.time >= nextAsk) { nextAsk = Time.time + 1f; pod.RequestCharging(true); }
                    speed = pod.Block.Speed();
                    dark = speed <= 0.01f ? dark + Time.deltaTime : 0f;
                    if (dark > 2f && !warned)
                    {
                        warned = true;
                        Emit("The pod has no power right now. Waiting for the sun, the wind, or a charged cell...", ConsoleLineKind.Info);
                    }
                }
                energy = Mathf.Min(maxEnergy, energy + pod.chargePerSecond * speed * Time.deltaTime);
                yield return null;
            }
            IsCharging = false;
            if (powered) pod.RequestCharging(false);
            Complete(call, (double)Mathf.Round(energy * 10f) / 10.0);
        }

        /// <summary>A script stopped mid-flight: snap back into the pod if it was there, else hover where it is.</summary>
        private void FinishFlightAfterStop()
        {
            flying = false;
            targetTilt = Quaternion.identity;
            if (HomePod != null && HomePod.RoofOpen) RpcPodRoof(false);
        }

        [ServerRpc]
        private void RpcPodRoof(bool open)
        {
            ChargingDock pod = HomePod;
            if (pod != null) pod.ServerSetRoof(open);
        }

        [ServerRpc]
        private void RpcPodLeave()
        {
            ChargingDock pod = HomePod;
            if (pod != null) pod.ServerRelease(this);
        }

        [ServerRpc]
        private void RpcPodEnter()
        {
            ChargingDock pod = HomePod;
            if (pod != null) pod.ServerTryHouse(this);
        }

        // ── Arms and rotors ─────────────────────────────────────────────
        // The arms fold in along the body while the drone is parked in its pod
        // and unfold when the lift has brought it up to the roof — derived from
        // state every peer has (the pod's lift and who is inside), so everyone
        // sees the same thing without an extra SyncVar.

        private const float ArmSeconds = 0.45f;
        private readonly List<Transform> arms = new List<Transform>();
        private readonly List<float> armFoldAngle = new List<float>();
        private readonly List<float> rotorParkYaw = new List<float>();
        private float armFold = 1f;   // 1 = folded

        /// <summary>Rotors become children of their arms (the FBX can't nest them), and each arm learns its fold angle.</summary>
        private void SetUpArms()
        {
            for (int i = 0; i < 4; i++)
            {
                Transform arm = FindDeep(transform, "Arm" + i);
                Transform rotor = FindDeep(transform, "Rotor" + i);
                if (arm == null || rotor == null) continue;
                if (rotor.parent != arm) rotor.SetParent(arm, true);

                Vector3 d = rotor.localPosition; d.y = 0f;          // arm direction, in the arm's own space
                if (d.sqrMagnitude < 1e-6f) continue;
                d.Normalize();
                Vector3 hinge = arm.localPosition;
                // Folded: along the body side, pointing toward the other end.
                Vector3 target = new Vector3(Mathf.Sign(hinge.x) * 0.25f, 0f, -Mathf.Sign(hinge.z)).normalized;
                arms.Add(arm);
                armFoldAngle.Add(Vector3.SignedAngle(d, target, Vector3.up));
                rotorParkYaw.Add(-Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg);   // blade lying along the arm
            }
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { Transform f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        private bool ArmsShouldFold()
        {
            ChargingDock pod = HomePod;
            return pod != null && IsHome && pod.LiftAmount < 0.98f;
        }

        private void SpinRotors()
        {
            if (arms.Count > 0)
            {
                armFold = Mathf.MoveTowards(armFold, ArmsShouldFold() ? 1f : 0f, Time.deltaTime / ArmSeconds);
                float k = armFold * armFold * (3f - 2f * armFold);
                for (int i = 0; i < arms.Count; i++)
                    if (arms[i] != null) arms[i].localRotation = Quaternion.Euler(0f, armFoldAngle[i] * k, 0f);
            }

            if (rotors.Count == 0) return;
            if (armFold > 0.02f)
            {
                // Folding or folded: blades swing round to lie along their arms.
                for (int i = 0; i < rotors.Count && i < rotorParkYaw.Count; i++)
                    rotors[i].localRotation = Quaternion.RotateTowards(rotors[i].localRotation,
                        Quaternion.Euler(0f, rotorParkYaw[i], 0f), 720f * Time.deltaTime);
                return;
            }
            float speed = flying ? rotorFlySpeed : rotorIdleSpeed;
            for (int i = 0; i < rotors.Count; i++)
                rotors[i].Rotate(0f, speed * Time.deltaTime * (i % 2 == 0 ? 1f : -1f), 0f, Space.Self);
        }

        private IEnumerator CoSleep(HostCall call, float secs)
        {
            sleepUntil = Time.time + secs;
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
        public bool IsDocked => IsHome;
        public string LastError => runtime != null && runtime.State == ScriptState.Failed ? runtime.ErrorText : null;

        /// <summary>
        /// What is directly below the drone. Short lowercase names for scripts
        /// ("soil", "wheat", "ground", "water", "chest", ...); with
        /// <paramref name="pretty"/> a readable line for the info window.
        /// </summary>
        public string DescribeBelow(bool pretty) => DescribeBelow(pretty, out _);

        /// <param name="farmTile">The farm tile below, when that is what it is.</param>
        public string DescribeBelow(bool pretty, out FarmTileNet? farmTile)
        {
            farmTile = null;
            if (IsHome) return pretty ? "Inside its pod" : "pod";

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
                farmTile = t;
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
            if (go.GetComponentInParent<ChargingDock>() != null) return pretty ? "Drone pod" : "pod";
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
            homePaid = false;
            call.Finish(result);
        }

        private void FailCall(HostCall call, string message)
        {
            if (activeCall == call) activeCall = null;
            homePaid = false;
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
