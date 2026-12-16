// Scripts/Blocks/Pipes/ItemPipeBlock.cs
//
// Vacuum pipe for items. Since 2026-12-12 it IS the Fluid Vacuum Pipe's body —
// the same open-ended square glass tube, one piece edge to edge, a flange per
// joint (blue: Resources/FarmArt/ItemPipeFlange), a junction box at corners —
// laid the same way (R picks the axis, drag lays a straight run). Only what
// travels inside differs: the actual items, as little parcels with the item's
// picture, moving from the port that sent them to the port that takes them
// (ItemPipeTraffic). A run that isn't moving anything is empty glass.
//
// It joins other item pipes, and Item Ports — the standard port on a Hatch
// Chest, a Vault Hatch or a Drone Pod — but only on the face the port is on.
// A port beside the pipe is joined whichever way the pipe runs (it grows an arm
// toward it), and a pipe placed against a port turns to face it (AutoRotation),
// so laying a pipe next to a chest just connects.
using UnityEngine;

public class ItemPipeBlock : FluidPipeBlock
{
    public new const string Key = "ItemPipe";

    public override string PipeKey => Key;

    protected override string FlangeModel => "ItemPipeFlange";
    protected override bool ShowFluidCore => false;

    // Ports only, and only through the face the port is on.
    public override bool IsEndpoint(BaseBlock neighbour) =>
        neighbour is IItemPipeEndpoint && neighbour is not PipeBlock;

    public override bool IsEndpointToward(BaseBlock neighbour, Vector3Int dirFromPipe)
    {
        if (!IsEndpoint(neighbour)) return false;
        return neighbour is not IItemPortFaces faces || faces.HasItemPortToward(-dirFromPipe);
    }

    /// <summary>
    /// A port on a neighbouring block is joined on any side, not just along
    /// this pipe's axis. Only ports: two pipes side by side still stay apart.
    /// </summary>
    public override bool ConnectsToOverride(Vector3Int dir, out bool result)
    {
        result = false;
        if (construct == null) return false;
        BaseBlock n = construct.BlockAt(cell + dir);
        if (n == null || n is PipeBlock || !IsEndpointToward(n, dir)) return false;
        result = true;
        return true;
    }

    /// <summary>
    /// The rotation a newly placed item pipe should get. If the player's axis
    /// already lines up with a pipe or a port, it is kept; otherwise, if a port
    /// faces this cell, the pipe turns to run straight into it.
    /// </summary>
    public static Quaternion AutoRotation(Construct host, Vector3Int cell, Quaternion requested)
    {
        if (host == null) return requested;

        Vector3 r = requested * Vector3.right;
        Vector3Int axis = new(Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y), Mathf.RoundToInt(r.z));

        bool Joinable(Vector3Int d)
        {
            BaseBlock n = host.BlockAt(cell + d);
            if (n is ItemPipeBlock) return true;
            return n is IItemPipeEndpoint && n is not PipeBlock &&
                   (n is not IItemPortFaces f || f.HasItemPortToward(-d));
        }

        if (Joinable(axis) || Joinable(-axis)) return requested;

        foreach (Vector3Int d in Construct.CellDirs)
        {
            BaseBlock n = host.BlockAt(cell + d);
            if (n is PipeBlock || n is not IItemPipeEndpoint) continue;
            if (n is IItemPortFaces f && !f.HasItemPortToward(-d)) continue;
            return Quaternion.FromToRotation(Vector3.right, (Vector3)d);
        }
        return requested;
    }

    private void Reset()
    {
        throughput = 8f;   // items per second — pipes move goods, not floods
        pipeRadius = 0.18f;
        glassColor = new Color(0.74f, 0.84f, 0.95f, 0.22f);
        collarColor = new Color(0.16f, 0.40f, 0.95f);
    }

    protected override Material BodyMaterial() => FluidMaterials.Glass(new Color(0.74f, 0.84f, 0.95f, 0.22f));
}
