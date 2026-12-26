// Scripts/Debug/PerfProbe.cs
//
// An on-screen performance readout, because "the game is laggy" is a symptom
// with a dozen possible causes and optimising the wrong one costs days.
//
// It answers the only question that matters first — WHERE is the frame going? —
// by separating the three budgets that get confused with each other:
//
//   • RENDERING — draw calls, batches, SetPass calls, triangles. High numbers
//     here mean too many separate objects on screen (a thousand trees and rocks
//     each drawn individually), and the fix is batching/instancing/LOD, not
//     touching gameplay code at all.
//   • SCRIPTS   — Behaviour Update and FixedUpdate time. High here means code
//     running per-object per-frame.
//   • ALLOCATION — bytes allocated per frame. This is the usual cause of
//     STUTTER specifically: steady allocation forces garbage collections, and
//     each one is a freeze. A game can hold 60fps average and still feel awful
//     because of this, which is why it gets its own line.
//
// Plus the object counts that explain those numbers: rigidbodies (physics
// cost), colliders, constructs, renderers.
//
// F3 toggles the readout (hidden at first). F4 dumps one detailed report to the console.
// A report is also logged automatically about ten seconds after a world
// finishes generating, so a single play session is enough to diagnose from.
//
// ProfilerRecorder works in the editor and in development builds. Stat names
// have moved between Unity versions, so every recorder is created defensively
// and an unavailable one is simply omitted rather than throwing.
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using UnityEngine;

public class PerfProbe : MonoBehaviour
{
    public static PerfProbe Instance { get; private set; }

    /// <summary>Frames kept for the average and the 1%-worst figure.</summary>
    private const int SampleCount = 240;

    private readonly float[] frameMs = new float[SampleCount];
    private int   sampleHead;
    private int   samplesTaken;

    private bool showHud;   // F3 shows it
    private bool autoReported;
    private float worldReadyAt = -1f;

    // ── Recorders ─────────────────────────────────────────────────────────────

    private ProfilerRecorder drawCalls, batches, setPass, triangles, vertices;
    private ProfilerRecorder gcPerFrame, gcReserved;
    private ProfilerRecorder behaviourUpdate, fixedUpdate, renderThread;

    private readonly List<ProfilerRecorder> all = new();

    // ══════════════════════════════════════════════════════════════════════════
    //  Bootstrap
    // ══════════════════════════════════════════════════════════════════════════

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (Instance != null) return;

        var go = new GameObject("~PerfProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<PerfProbe>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        drawCalls = Make(ProfilerCategory.Render, "Draw Calls Count");
        batches   = Make(ProfilerCategory.Render, "Batches Count");
        setPass   = Make(ProfilerCategory.Render, "SetPass Calls Count");
        triangles = Make(ProfilerCategory.Render, "Triangles Count");
        vertices  = Make(ProfilerCategory.Render, "Vertices Count");

        gcPerFrame = Make(ProfilerCategory.Memory, "GC Allocated In Frame");
        gcReserved = Make(ProfilerCategory.Memory, "GC Reserved Memory");

        behaviourUpdate = Make(ProfilerCategory.Scripts, "Behaviour Update");
        fixedUpdate     = Make(ProfilerCategory.Scripts, "FixedUpdate");
        renderThread    = Make(ProfilerCategory.Render,  "CPU Total Frame Time");
    }

    private ProfilerRecorder Make(ProfilerCategory category, string stat)
    {
        try
        {
            var r = ProfilerRecorder.StartNew(category, stat);
            if (r.Valid) { all.Add(r); return r; }
            r.Dispose();
        }
        catch { /* stat not present in this Unity version — omit the line */ }

        return default;
    }

    private void OnDestroy()
    {
        foreach (var r in all) if (r.Valid) r.Dispose();
        all.Clear();
        if (Instance == this) Instance = null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Sampling
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        frameMs[sampleHead] = Time.unscaledDeltaTime * 1000f;
        sampleHead = (sampleHead + 1) % SampleCount;
        if (samplesTaken < SampleCount) samplesTaken++;

        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.f3Key.wasPressedThisFrame) showHud = !showHud;
            if (keyboard.f4Key.wasPressedThisFrame) Debug.Log(Report());
        }

        AutoReportOnce();
    }

    /// <summary>
    /// One report ten seconds after the world is ready, so diagnosing a
    /// complaint needs one play session and no instructions. Ten seconds in
    /// rather than immediately because the frames right after generation are
    /// dominated by one-off warm-up work and would misrepresent the steady state.
    /// </summary>
    private void AutoReportOnce()
    {
        if (autoReported) return;

        WorldGenerator wg = WorldGenerator.Instance;
        if (wg == null || !wg.IsComplete) return;

        if (worldReadyAt < 0f) { worldReadyAt = Time.unscaledTime; return; }
        if (Time.unscaledTime - worldReadyAt < 10f) return;

        autoReported = true;
        Debug.Log(Report());
    }

    // ── Frame-time statistics ─────────────────────────────────────────────────

    private float AverageMs
    {
        get
        {
            if (samplesTaken == 0) return 0f;
            float total = 0f;
            for (int i = 0; i < samplesTaken; i++) total += frameMs[i];
            return total / samplesTaken;
        }
    }

    /// <summary>
    /// The mean of the worst 1% of frames — the number that corresponds to how
    /// bad the stutters FEEL. An average alone hides them completely.
    /// </summary>
    private float WorstOnePercentMs
    {
        get
        {
            if (samplesTaken == 0) return 0f;

            var sorted = new float[samplesTaken];
            System.Array.Copy(frameMs, sorted, samplesTaken);
            System.Array.Sort(sorted);

            int take = Mathf.Max(1, samplesTaken / 100);
            float total = 0f;
            for (int i = samplesTaken - take; i < samplesTaken; i++) total += sorted[i];
            return total / take;
        }
    }

    private static long Value(ProfilerRecorder r) => r.Valid ? r.LastValue : -1;

    // ══════════════════════════════════════════════════════════════════════════
    //  Reporting
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>A full breakdown, for the console.</summary>
    public string Report()
    {
        var sb = new StringBuilder(1024);
        float avg = AverageMs;

        sb.AppendLine("── PerfProbe ────────────────────────────────────────────");
        sb.AppendLine($"  frame     {avg:0.0} ms  ({(avg > 0.01f ? 1000f / avg : 0f):0} fps avg), " +
                      $"worst 1% {WorstOnePercentMs:0.0} ms   [{samplesTaken} frames sampled]");

        Line(sb, "scripts   Behaviour Update", behaviourUpdate, " ns", 1_000_000f, " ms");
        Line(sb, "scripts   FixedUpdate     ", fixedUpdate,     " ns", 1_000_000f, " ms");

        sb.AppendLine($"  render    draw calls {Value(drawCalls)}, batches {Value(batches)}, " +
                      $"SetPass {Value(setPass)}, tris {Value(triangles):n0}, verts {Value(vertices):n0}");

        long perFrame = Value(gcPerFrame);
        sb.AppendLine($"  alloc     {(perFrame < 0 ? "n/a" : $"{perFrame / 1024f:0.0} KB/frame")}" +
                      $"   GC heap {(Value(gcReserved) < 0 ? "n/a" : $"{Value(gcReserved) / (1024f * 1024f):0.0} MB")}" +
                      (perFrame > 20 * 1024 ? "   <-- allocating heavily; this is what causes stutter" : ""));

        // ── What is in the world ──────────────────────────────────────────────
        int rigidbodies = 0, awake = 0;
        foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
        {
            rigidbodies++;
            if (!rb.IsSleeping()) awake++;
        }

        int colliders = 0, enabledColliders = 0;
        foreach (var col in FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            colliders++;
            if (col.enabled) enabledColliders++;
        }

        int renderers = 0, visibleRenderers = 0;
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            renderers++;
            if (r.isVisible) visibleRenderers++;
        }

        int statics = 0, dynamics = 0, blocks = 0;
        foreach (Construct c in Construct.All)
        {
            if (c == null) continue;
            if (c.IsStatic) statics++; else dynamics++;
            blocks += c.BlockCount;
        }

        sb.AppendLine($"  physics   rigidbodies {rigidbodies} ({awake} awake), " +
                      $"colliders {colliders} ({enabledColliders} enabled), " +
                      $"fixedDeltaTime {Time.fixedDeltaTime * 1000f:0.#} ms");
        sb.AppendLine($"  scene     GameObjects {FindObjectsByType<Transform>(FindObjectsSortMode.None).Length}, " +
                      $"renderers {renderers} ({visibleRenderers} visible)");
        sb.AppendLine($"  build     constructs {Construct.All.Count} ({statics} static, {dynamics} dynamic), " +
                      $"blocks {blocks}, parts {VehiclePart.All.Count}, creations {CreationRoot.All.Count}");

        int trees = 0, rocks = 0, stumps = 0, ore = 0;
        foreach (var h in FindObjectsByType<HarvestableResource>(FindObjectsSortMode.None))
        {
            if (h is TreeNode) trees++;
            else if (h is RockNode) rocks++;
            else if (h is StumpNode) stumps++;
        }
        foreach (var _ in FindObjectsByType<OreNode>(FindObjectsSortMode.None)) ore++;

        sb.AppendLine($"  world     trees {trees}, stumps {stumps}, rocks {rocks}, ore {ore}, " +
                      $"foliage quality {GraphicsSettings.FoliageQuality}");
        sb.AppendLine($"  editor    {(Application.isEditor ? "YES — expect a large penalty vs a build" : "no")}");
        sb.Append    ("─────────────────────────────────────────────────────────");

        return sb.ToString();
    }

    private static void Line(StringBuilder sb, string label, ProfilerRecorder r,
                             string rawUnit, float divisor, string niceUnit)
    {
        long v = Value(r);
        sb.AppendLine(v < 0 ? $"  {label} n/a" : $"  {label} {v / divisor:0.00}{niceUnit}");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  HUD
    // ══════════════════════════════════════════════════════════════════════════

    private GUIStyle style;

    private void OnGUI()
    {
        if (!showHud) return;

        style ??= new GUIStyle(GUI.skin.label)
        {
            fontSize  = 13,
            alignment = TextAnchor.UpperLeft,
            richText  = false,
            normal    = { textColor = Color.white },
        };

        float avg = AverageMs;
        long perFrame = Value(gcPerFrame);

        var sb = new StringBuilder(256);
        sb.AppendLine($"{(avg > 0.01f ? 1000f / avg : 0f):0} fps   {avg:0.0} ms   worst 1% {WorstOnePercentMs:0.0} ms");
        sb.AppendLine($"draw {Value(drawCalls)}   batches {Value(batches)}   SetPass {Value(setPass)}");
        sb.AppendLine($"tris {Value(triangles):n0}   alloc {(perFrame < 0 ? 0 : perFrame / 1024f):0.0} KB/f");
        sb.AppendLine($"constructs {Construct.All.Count}   blocks {CountBlocks()}");
        sb.Append("F3 hide   F4 log full report");

        string text = sb.ToString();

        // Plain dark plate behind the text so it stays readable over sky, grass
        // and water alike.
        var rect = new Rect(10f, 10f, 380f, 92f);
        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;

        GUI.Label(new Rect(rect.x + 8f, rect.y + 5f, rect.width - 16f, rect.height - 10f), text, style);
    }

    private static int CountBlocks()
    {
        int n = 0;
        foreach (Construct c in Construct.All) if (c != null) n += c.BlockCount;
        return n;
    }
}
