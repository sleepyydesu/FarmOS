// Scripts/Blocks/Pipes/ItemPipeBlock.cs
//
// Vacuum pipe for items. Joins other item pipes into a network and talks to any
// hatch chest or vault hatch it touches.
//
// ── YOU CAN SEE THE GOODS ─────────────────────────────────────────────────────
//
// Scrap Mechanic's vacuum pipes are glass with the crates visibly rattling
// along inside, and that is not decoration: it is the only feedback the system
// gives. A run that is not moving looks identical to a run that is, right up
// until you open the chest at the far end and find it empty. The moving motes
// are the difference between "is this plumbed correctly?" being a question you
// answer by looking and one you answer by waiting.
//
// The motes are driven purely off state every peer already has — whether this
// run has a Push endpoint on it — rather than off the actual transfers, which
// happen server-side. A client cannot see the items move, but it can see the
// same pipe the server sees, and that is enough to be truthful about whether
// the line is running.
using System.Collections.Generic;
using UnityEngine;

public class ItemPipeBlock : PipeBlock
{
    public const string Key = "ItemPipe";

    [Header("Vacuum tube")]
    [Tooltip("Glass colour of the tube. Alpha is what you see the motes through.")]
    public Color tubeColor = new(0.72f, 0.80f, 0.86f, 0.30f);

    [Tooltip("Metal of the collars at each joint.")]
    public Color collarColor = new(0.78f, 0.62f, 0.32f);

    [Tooltip("The little parcels that travel down the tube.")]
    public Color moteColor = new(0.86f, 0.70f, 0.36f);

    [Tooltip("Parcels visible per arm. Two is enough to read as a stream.")]
    [Range(0, 4)] public int motesPerArm = 2;

    [Tooltip("Metres per second the parcels appear to travel.")]
    [Min(0.1f)] public float moteSpeed = 2.6f;

    public override string PipeKey => Key;

    /// <summary>Item pipes keep joining everything they touch.</summary>
    public override bool Directional => false;

    public override bool IsEndpoint(BaseBlock neighbour) => neighbour is IItemPipeEndpoint;

    private void Reset()
    {
        pipeColor  = new Color(0.72f, 0.80f, 0.86f, 0.30f);
        throughput = 8f;   // items per second — pipes move goods, not floods
        pipeRadius = 0.20f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Look
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>One mote and the arm it is riding.</summary>
    private struct Mote
    {
        public Transform t;
        public Vector3 axis;
        public float offset;   // 0..1 along the arm, staggered per mote
    }

    private readonly List<Mote> motes = new();
    private float armLength;

    /// <summary>Glass, so the parcels inside are the point rather than the tube.</summary>
    protected override Material BodyMaterial() => FluidMaterials.Glass(tubeColor);

    protected override void OnVisualCleared() => motes.Clear();

    protected override void OnVisualBuilt(List<Vector3Int> dirs, float cellSize, float radius)
    {
        armLength = cellSize * 0.5f;

        Material collar = FluidMaterials.Opaque(collarColor);
        Material mote   = FluidMaterials.Opaque(moteColor);

        // A collar where each arm leaves the hub, and another at the cell
        // boundary. Two runs of glass butted together would otherwise be one
        // continuous tube with no joints, and joints are what make a long run
        // read as built rather than extruded.
        foreach (Vector3Int d in dirs)
        {
            Vector3 axis = new(d.x, d.y, d.z);
            Vector3 ring = RingScale(d, radius * 1.28f, radius * 0.32f);

            AddPart($"Collar{d.x}{d.y}{d.z}A", axis * (radius * 1.1f), ring, collar);
            AddPart($"Collar{d.x}{d.y}{d.z}B", axis * (armLength - radius * 0.2f), ring, collar);
        }

        // Motes ride INSIDE the arms. Parented to the visual root, which is
        // already counter-rotated into construct space, so they travel along the
        // run rather than along the block's own local axes.
        if (motesPerArm <= 0) return;

        float m = radius * 0.62f;
        foreach (Vector3Int d in dirs)
        {
            // One direction per axis only. Drawing motes down both the +X and -X
            // arms of the same pipe gives two streams passing through each other
            // in the middle, which reads as a fault rather than as flow.
            if (d.x < 0 || d.y < 0 || d.z < 0) continue;

            Vector3 axis = new(d.x, d.y, d.z);

            for (int i = 0; i < motesPerArm; i++)
            {
                GameObject go = AddPart($"Mote{d.x}{d.y}{d.z}_{i}",
                                        axis * armLength * 0.5f, Vector3.one * m, mote);
                motes.Add(new Mote
                {
                    t = go.transform,
                    axis = axis,
                    offset = (float)i / motesPerArm,
                });
            }
        }
    }

    /// <summary>A flat ring facing along <paramref name="d"/>: wide on the two axes it is not.</summary>
    private static Vector3 RingScale(Vector3Int d, float wide, float thin) => new(
        d.x != 0 ? thin : wide,
        d.y != 0 ? thin : wide,
        d.z != 0 ? thin : wide);

    private void LateUpdate()
    {
        if (motes.Count == 0) return;

        bool flowing = NetworkIsFlowing();

        for (int i = 0; i < motes.Count; i++)
        {
            Mote m = motes[i];
            if (m.t == null) continue;

            if (!flowing)
            {
                // Parked rather than destroyed: a stopped line still shows the
                // parcels sitting in it, which is what a stopped vacuum pipe
                // looks like and reads very differently from an empty one.
                m.t.gameObject.SetActive(false);
                continue;
            }

            m.t.gameObject.SetActive(true);

            // Travel from the hub outward, wrapping. Staggered by offset so the
            // parcels in one arm are evenly spaced instead of stacked.
            float speed = moteSpeed / Mathf.Max(0.01f, armLength * 2f);
            float u = Mathf.Repeat(Time.time * speed + m.offset, 1f);

            // Straight through the hub: the arm runs from -half to +half so the
            // stream is continuous across a junction instead of restarting at it.
            m.t.localPosition = m.axis * Mathf.Lerp(-armLength, armLength, u);
        }
    }

    /// <summary>
    /// True when this run has somewhere to take items FROM. Auto endpoints only
    /// receive (see ItemPipeNetwork), so a network of nothing but Auto chests is
    /// plumbed but idle — and showing it as running would be a lie that costs
    /// someone an hour of wondering why nothing arrived.
    /// </summary>
    private bool NetworkIsFlowing()
    {
        if (network is not ItemPipeNetwork itemNet) return false;

        // The server refreshes this on its own tick, but a CLIENT only ever sees
        // it computed once, when the run formed. Flipping a chest to Push would
        // then start items moving with the pipes still looking idle on every
        // machine but the host. Re-asking a few times a second is a loop over a
        // handful of endpoints, and it is the difference between the visual
        // being feedback and it being decoration.
        if (Time.time >= nextFlowCheck)
        {
            nextFlowCheck = Time.time + 0.25f;
            itemNet.RefreshHasSender();
        }

        return itemNet.HasSender;
    }

    private float nextFlowCheck;
}
