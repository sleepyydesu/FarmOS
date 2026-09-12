// Scripts/Building/ConnectivityChecker.cs
//
// Compatibility shim.
//
// This class used to BE the building system's structural pass: a full-scene
// FindObjectsByType, six OverlapSphere probes per block, a global flood fill
// and a from-scratch rebuild of every rigidbody — all of it re-run after every
// single block placed or removed. That work now lives in ConstructResolver and
// happens incrementally, at the point of the edit.
//
// Everything that used to call ConnectivityChecker.Instance.ResolveAll() —
// LiftController, tools, damage — still can. It is now a cheap joint refresh
// plus a ground re-test of the constructs that actually changed, not a rebuild
// of the world.
using System.Collections.Generic;
using UnityEngine;

public class ConnectivityChecker : MonoBehaviour
{
    public static ConnectivityChecker Instance { get; private set; }

    private bool resolveQueued;
    private static readonly List<Construct> pending = new();

    void Awake() => Instance = this;

    /// <summary>
    /// Queues a structural settle for the end of the physics step. Calling this
    /// many times in one frame costs one settle, not one per call — which is
    /// what a 200-block drag placement used to do.
    /// </summary>
    public void ResolveAll()
    {
        if (resolveQueued) return;
        resolveQueued = true;
        StartCoroutine(ResolveNextFixedUpdate());
    }

    /// <summary>Queues a settle and notes one construct as needing a ground re-test.</summary>
    public void ResolveConstruct(Construct construct)
    {
        if (construct != null && !pending.Contains(construct)) pending.Add(construct);
        ResolveAll();
    }

    System.Collections.IEnumerator ResolveNextFixedUpdate()
    {
        yield return new WaitForFixedUpdate();
        resolveQueued = false;
        Settle();
    }

    private void Settle()
    {
        // Blocks were reparented and re-posed since the last step; PhysX only
        // learns about transform writes when the scene is synced, and the ground
        // tests and joint anchors below all ask PhysX where things are.
        Physics.SyncTransforms();

        ConstructRegistry.Prune();

        for (int i = pending.Count - 1; i >= 0; i--)
        {
            Construct c = pending[i];
            if (c == null) { pending.RemoveAt(i); continue; }
            ConstructResolver.RefreshAnchoring(c);
        }
        pending.Clear();

        // Drop constructs that lost their last block.
        for (int i = Construct.All.Count - 1; i >= 0; i--)
        {
            Construct c = Construct.All[i];
            if (c != null && c.BlockCount == 0 && c.mounts.Count == 0)
                c.ServerDespawn();
        }

        // Drop creation containers whose bodies are all gone.
        for (int i = CreationRoot.All.Count - 1; i >= 0; i--)
        {
            CreationRoot cr = CreationRoot.All[i];
            if (cr != null) cr.Prune();
        }

        // Lifts must see the final held state before joints are decided.
        LiftController.ServerRefreshAllHolds();
        Physics.SyncTransforms();

        MountJointBlock.RefreshAllJoints();
    }
}
