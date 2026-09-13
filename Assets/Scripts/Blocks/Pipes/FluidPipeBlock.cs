// Scripts/Blocks/Pipes/FluidPipeBlock.cs
//
// Vacuum pipe for fluids. Joins other fluid pipes into a network and talks to
// any fluid valve or pump it touches.
//
// Deliberately a different block from the item pipe: a fluid line that could
// accidentally feed a chest is a bug you would only find by wondering where your
// diesel went. The looks are deliberately different too — dark steel with copper
// collars at every joint, against the item pipe's glass. Two systems that must
// never be confused should not be told apart by reading a tooltip.
using System.Collections.Generic;
using UnityEngine;

public class FluidPipeBlock : PipeBlock
{
    public const string Key = "FluidPipe";

    [Header("Pipe look")]
    [Tooltip("Copper collars at each joint and at the cell boundary.")]
    public Color collarColor = new(0.72f, 0.44f, 0.24f);

    [Tooltip("Casing around the hub, where several arms meet.")]
    public Color hubColor = new(0.30f, 0.32f, 0.36f);

    public override string PipeKey => Key;

    public override bool IsEndpoint(BaseBlock neighbour) => neighbour is IFluidPipeEndpoint;

    private void Reset()
    {
        pipeColor  = new Color(0.24f, 0.26f, 0.30f);
        throughput = 300f;
        pipeRadius = 0.18f;
    }

    protected override void OnVisualBuilt(List<Vector3Int> dirs, float cellSize, float radius)
    {
        Material collar = FluidMaterials.Opaque(collarColor);
        Material casing = FluidMaterials.Opaque(hubColor);

        float arm = cellSize * 0.5f;

        // A square casing over the hub. A junction where three pipes meet should
        // look like a fitting, not like three tubes intersecting — that is the
        // detail that stops a dense pipe run from reading as a pile of sticks.
        AddPart("HubCasing", Vector3.zero, Vector3.one * (radius * 1.55f), casing);

        foreach (Vector3Int d in dirs)
        {
            Vector3 axis = new(d.x, d.y, d.z);

            // Collar where the arm leaves the fitting…
            AddPart($"Collar{d.x}{d.y}{d.z}A", axis * (radius * 1.5f),
                    RingScale(d, radius * 1.30f, radius * 0.34f), collar);

            // …and one at the cell boundary, so two pipes butted end to end read
            // as a coupled joint rather than as one continuous extrusion.
            AddPart($"Collar{d.x}{d.y}{d.z}B", axis * (arm - radius * 0.22f),
                    RingScale(d, radius * 1.22f, radius * 0.30f), collar);
        }
    }

    /// <summary>A flat ring facing along <paramref name="d"/>: wide on the two axes it is not.</summary>
    private static Vector3 RingScale(Vector3Int d, float wide, float thin) => new(
        d.x != 0 ? thin : wide,
        d.y != 0 ? thin : wide,
        d.z != 0 ? thin : wide);
}
