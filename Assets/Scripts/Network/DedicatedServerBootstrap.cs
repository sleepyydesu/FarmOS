// Scripts/Network/DedicatedServerBootstrap.cs
//
// Headless / dedicated server support (Minecraft-server style).
//
// Launch the SAME build with the -server flag (or use a Dedicated Server
// build, which runs in batch mode automatically):
//
//     FarmOS.exe -server -port 7777 -seed 12345 -nographics -batchmode
//
// The bootstrap skips the main menu entirely: it starts the FishNet server,
// loads GameWorld globally, and lets WorldGenerator + WorldSync hand the seed
// to every client that joins. No client/player runs on the server itself.
using System;
using FishNet;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;
// NOTE: not `using UnityEngine.SceneManagement` — FishNet.Managing.Scened also
// defines a SceneManager, and the two collide. Fully qualify Unity's instead.

public static class DedicatedServerBootstrap
{
    private static bool started;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (started) return;
        if (!IsServerMode()) return;
        // menu scene hosts the NetworkManager
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
        started = true;

        var nm = InstanceFinder.NetworkManager;
        if (nm == null)
        {
            Debug.LogError("[DedicatedServer] No NetworkManager in the scene — cannot start.");
            return;
        }

        ushort port = (ushort)GetIntArg("-port", 7777);
        int seed = GetIntArg("-seed", 0);
        if (seed != 0) PendingWorldSettings.Set(seed, DifficultySettings.LastUsed);

        Application.targetFrameRate = 60;   // don't spin the CPU at 1000s of fps headless

        nm.ServerManager.OnServerConnectionState += args =>
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                Debug.Log($"[DedicatedServer] Server listening on port {port} — loading GameWorld…");
                var sld = new SceneLoadData("GameWorld") { ReplaceScenes = ReplaceOption.All };
                nm.SceneManager.LoadGlobalScenes(sld);
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                Debug.Log("[DedicatedServer] Server stopped.");
            }
        };

        Debug.Log($"[DedicatedServer] Starting server on port {port} (seed: {(seed == 0 ? "random" : seed.ToString())})");
        nm.ServerManager.StartConnection(port);
    }

    private static bool IsServerMode()
    {
        // A Dedicated Server build runs headless; a normal build opts in with -server.
        if (Application.isBatchMode) return true;
        foreach (string arg in Environment.GetCommandLineArgs())
            if (string.Equals(arg, "-server", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static int GetIntArg(string name, int fallback)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out int value))
                return value;
        return fallback;
    }
}
