// Scripts/Commands/ServerConsole.cs
//
// The server terminal: on a dedicated server (FarmOS.exe -server -batchmode),
// type commands into the window the server runs in, Minecraft-server style:
//
//     > op Sleepyy
//     Sleepyy is now op.
//
// The console counts as the top operator: every command runs, cheats or not.
// Lines are read on a background thread (Console.ReadLine blocks) and run on
// the main thread, where Unity and FishNet can be touched.
//
// Execute() is also the way to run a console command from code or the editor.
using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

public static class ServerConsole
{
    private static readonly ConcurrentQueue<string> pending = new();
    private static Thread reader;
    private static Pump pump;

    /// <summary>Starts reading stdin. Only on a dedicated server; a host has the laptop Terminal.</summary>
    public static void Begin()
    {
        if (!DedicatedServerBootstrap.IsServerMode()) return;
        EnsurePump();
        if (reader != null) return;

        reader = new Thread(ReadLoop) { IsBackground = true, Name = "FarmOS server console" };
        reader.Start();
        Write("Server console ready. Type help for commands, op <name> to give a player the Terminal.", LineKind.Ok);
    }

    private static void ReadLoop()
    {
        try
        {
            while (true)
            {
                string line = Console.ReadLine();
                if (line == null) { Thread.Sleep(500); continue; }   // no stdin attached (e.g. a service)
                if (!string.IsNullOrWhiteSpace(line)) pending.Enqueue(line);
            }
        }
        catch (Exception e) { Debug.LogWarning($"[Console] Stopped reading input: {e.Message}"); }
    }

    /// <summary>Runs a line as the server console, now. Output goes to the log and stdout.</summary>
    public static void Execute(string line)
    {
        var ctx = new CommandContext(CommandManager.Instance, null, Write);
        Write("> " + line, LineKind.Echo);
        ServerCommands.Run(ctx, line);
    }

    private static void Write(string text, LineKind kind)
    {
        if (kind == LineKind.Error) Debug.LogWarning("[Console] " + text);
        else Debug.Log("[Console] " + text);
        if (Application.isBatchMode) { try { Console.WriteLine(text); } catch { /* no stdout */ } }
    }

    private static void EnsurePump()
    {
        if (pump != null) return;
        var go = new GameObject("ServerConsole") { hideFlags = HideFlags.HideInHierarchy };
        UnityEngine.Object.DontDestroyOnLoad(go);
        pump = go.AddComponent<Pump>();
    }

    private class Pump : MonoBehaviour
    {
        private void Update()
        {
            while (pending.TryDequeue(out string line))
            {
                if (CommandManager.Instance == null || !CommandManager.Instance.IsServerInitialized)
                {
                    Write("The world isn't loaded yet; try again in a moment.", LineKind.Error);
                    continue;
                }
                Execute(line);
            }
        }
    }
}
