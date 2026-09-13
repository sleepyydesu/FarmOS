// Scripts/Blocks/BlockSystemsRunner.cs
//
// One hidden object that drives the two derived-structure systems: multiblock
// groups (tanks, vaults) and pipe networks. It flushes pending rebuilds at the
// end of the frame, ticks everything, and periodically revalidates against the
// constructs the blocks actually live in.
//
// One runner rather than two because they share the same discipline and the same
// failure mode: both derive their state from a construct's cell map, and both
// are invisibly wrong if a construct merges or splits without them noticing.
// Splitting them would mean two objects, two validation cadences, and two places
// to forget.
//
// It creates itself. A system this central should not be one missing component
// on one prefab away from silently doing nothing.
using UnityEngine;

[DefaultExecutionOrder(100)]
public class BlockSystemsRunner : MonoBehaviour
{
    public static BlockSystemsRunner Instance { get; private set; }

    [Tooltip("Seconds between full validations. This only catches constructs merging " +
             "or splitting behind our back, which is rare — it does not need to be " +
             "fast, it needs to never be skipped.")]
    public float validateInterval = 0.4f;

    private float nextValidate;

    /// <summary>Creates the runner on demand. Safe to call from anywhere, any number of times.</summary>
    public static void Ensure()
    {
        if (Instance != null) return;
        if (!Application.isPlaying) return;

        var go = new GameObject("~BlockSystemsRunner") { hideFlags = HideFlags.DontSave };
        Instance = go.AddComponent<BlockSystemsRunner>();
        DontDestroyOnLoad(go);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap() => Ensure();

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void LateUpdate()
    {
        // Groups before pipes: a pipe's endpoints are resolved from the blocks
        // around it, and a tank that merged this frame must already be one tank
        // before a pipe decides what it is touching.
        MultiblockResolver.Flush();
        PipeResolver.Flush();

        if (Time.time >= nextValidate)
        {
            nextValidate = Time.time + Mathf.Max(0.1f, validateInterval);

            MultiblockResolver.ValidateAll();
            PipeResolver.ValidateAll();

            MultiblockResolver.Flush();
            PipeResolver.Flush();
        }

        float dt = Time.deltaTime;
        for (int i = Multiblock.All.Count - 1; i >= 0; i--)
        {
            Multiblock g = Multiblock.All[i];
            if (g == null) { Multiblock.All.RemoveAt(i); continue; }
            g.Tick(dt);
        }
    }

    private void FixedUpdate()
    {
        if (!FishNet.InstanceFinder.IsServerStarted) return;

        float dt = Time.fixedDeltaTime;

        for (int i = Multiblock.All.Count - 1; i >= 0; i--)
        {
            Multiblock g = Multiblock.All[i];
            if (g == null) { Multiblock.All.RemoveAt(i); continue; }
            g.ServerTick(dt);
        }

        for (int i = PipeNetwork.All.Count - 1; i >= 0; i--)
        {
            PipeNetwork n = PipeNetwork.All[i];
            if (n == null) { PipeNetwork.All.RemoveAt(i); continue; }
            n.ServerTick(dt);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
