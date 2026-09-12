// Scripts/Network/LocalHostBootstrap.cs
//
// Drop this on a NetworkManager in any TEST scene (TestScene) to make F5 /
// Play behave like a real single-player session.
//
// Why it's needed: FishNet deactivates every scene object that has a
// NetworkObject until a server spawns it. Without a running server a test
// scene's Player, Drone, blocks, etc. sit there disabled and nothing works —
// which is exactly the "I can't move the player" symptom.
//
// Starting a local host instead of faking an offline mode means the test scene
// runs the SAME code path as multiplayer: server authority, ownership,
// PlayerSpawner, RPCs. Anything that works here works in a real session.
using FishNet;
using FishNet.Transporting;
using UnityEngine;

public class LocalHostBootstrap : MonoBehaviour
{
    [Tooltip("Port for the local loopback session. Nothing else needs to know it.")]
    public ushort port = 7777;

    [Tooltip("Skip auto-hosting when the game was launched as a dedicated server.")]
    public bool skipOnDedicatedServer = true;

    private void Start()
    {
        if (skipOnDedicatedServer && Application.isBatchMode) return;

        var nm = InstanceFinder.NetworkManager;
        if (nm == null)
        {
            Debug.LogError("[LocalHost] No NetworkManager found — add this component to one.");
            return;
        }

        if (nm.ServerManager.Started || nm.ClientManager.Started) return;   // already running

        nm.ServerManager.OnServerConnectionState += OnServerState;
        nm.ServerManager.StartConnection(port);
    }

    private void OnServerState(ServerConnectionStateArgs args)
    {
        if (args.ConnectionState != LocalConnectionState.Started) return;

        var nm = InstanceFinder.NetworkManager;
        nm.ServerManager.OnServerConnectionState -= OnServerState;
        nm.ClientManager.StartConnection("localhost", port);
        Debug.Log("[LocalHost] Test scene hosting locally — same server/ownership rules as multiplayer.");
    }
}
