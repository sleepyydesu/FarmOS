// Scripts/Blocks/Fluid/FluidTankBlock.cs
//
// One cell of a fluid tank. Place them next to each other and they merge into a
// single bigger tank, Create-mod style: 1x1x1 up to 8 on every axis — a tower
// and a long low tank are the same rule, just different directions. The merging
// itself is generic and lives in MultiblockResolver; this file is what a merged
// box of tanks IS.
//
// FluidPortBlock is a SUBCLASS of this, so a port is a tank block with a nozzle:
// it merges into the same box, adds its own capacity, and is simply the wall
// panel that pipes and docking clamps can reach.
//
// THIS REPLACES FuelContainerBlock. An engine now wires to a tank and burns
// whatever fuel-flagged fluid is in it, so there is one storage block for
// water, oil, diesel and everything added later instead of one per purpose.
//
// The shell is drawn procedurally from the group's box size, at every size
// including 1x1x1, so a tank always looks like one object rather than a stack
// of cubes and no art has to exist per size. Swap in real meshes later by
// replacing BuildShell — nothing else knows how it is drawn.
using System.Collections.Generic;
using UnityEngine;

public class FluidTankBlock : MultiblockBlock
{
    public const string Key = "FluidTank";

    [Header("Capacity")]
    [Tooltip("Units this single cell holds. A merged tank's capacity is the sum, " +
             "so a 3x3x8 tank is 72x this.")]
    [Min(1f)] public float capacityPerBlock = 1000f;

    [Header("Merging")]
    [Tooltip("Longest a merged tank may be on any axis, in blocks. The same number " +
             "applies to width, depth and height — a tower and a long tank obey one rule.")]
    [Min(1)] public int maxTankExtent = 8;

    [Header("Shell look")]
    [Tooltip("Thickness of the frame beams, as a fraction of one cell.")]
    [Range(0.02f, 0.3f)] public float frameThickness = 0.09f;

    [Tooltip("The steel the frame and panes are set into.")]
    public Color frameColor = new(0.26f, 0.28f, 0.32f);

    [Tooltip("Rims and banding. The warm metal that reads as copper against the steel.")]
    public Color trimColor = new(0.72f, 0.44f, 0.24f);

    [Tooltip("Colour of the glass when it is NOT covered.")]
    public Color glassColor = new(0.70f, 0.86f, 0.92f, 0.13f);

    [Tooltip("Child object whose renderers survive the merge — a port's nozzle. " +
             "Everything else the prefab draws is replaced by the generated shell.")]
    public Transform alwaysVisible;

    // ── Contents (server-authoritative; clients receive a group snapshot) ──────

    [System.NonSerialized] public FluidDefinition storedFluid;
    [System.NonSerialized] public float storedAmount;

    /// <summary>Panels closed — the tank reads as a solid metal box. Per-block so it survives a rebuild.</summary>
    [System.NonSerialized] public bool glassCovered;

    // ── Multiblock plumbing ───────────────────────────────────────────────────

    public override string MultiblockKey => Key;
    public override int MaxExtent => Mathf.Max(1, maxTankExtent);

    protected override Multiblock CreateGroup() => new FluidTankGroup();

    /// <summary>The merged tank this block belongs to, as a fluid container.</summary>
    public FluidTankGroup Tank => group as FluidTankGroup;

    /// <summary>Fluid mass pulls on the construct — a full tanker must drive like a full one.</summary>
    public override float ExtraMass =>
        storedFluid != null ? storedAmount * storedFluid.massPerUnit : 0f;

    // Only the controller offers a connector dot, so a 72-block tank is one
    // marker on the overlay instead of seventy-two on top of each other.
    public override bool HasConnectionPoint => IsController;

    /// <summary>Wire markers sit at the middle of the merged tank, not at its bottom corner.</summary>
    public override Vector3 ConnectionPoint =>
        group != null ? group.WorldCenter : transform.position;

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is EngineBlock || other is FluidPortBlock || other is FluidPumpBlock || other is DieselGeneratorBlock);

    public override void OnPlaced()
    {
        base.OnPlaced();
        SwapNozzleArt();
        // A port appearing against a run of pipe changes what that run talks to,
        // and the pipes have no way to notice on their own.
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();
    }

    public override void OnGroupChanged()
    {
        // The prefab's own 1x1 look is always replaced by the generated shell —
        // at every size, so a lone tank and a merged one are the same object
        // visually and there is only one code path to keep right.
        foreach (var r in GroupVisuals())
            BlockVisuals.Hide(r, transform);   // not just .enabled — FishNet re-enables those

        if (IsController) RefreshShell();
        else ClearShell();
    }

    protected override Renderer[] GroupVisuals()
    {
        // Everything the prefab itself draws — but never the generated shell
        // (the controller's job, and switching it off with the rest would leave
        // a merged tank invisible) and never whatever `alwaysVisible` covers,
        // which is how a port keeps its nozzle after merging into the wall.
        var list = new List<Renderer>();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            if (shellRoot != null && r.transform.IsChildOf(shellRoot)) continue;
            if (alwaysVisible != null && r.transform.IsChildOf(alwaysVisible)) continue;
            list.Add(r);
        }
        return list.ToArray();
    }

    private void OnDestroy() => ClearShell();

    // ══════════════════════════════════════════════════════════════════════════
    //  Procedural shell
    // ══════════════════════════════════════════════════════════════════════════
    //
    // Built as children of the controller, but counter-rotated into the
    // CONSTRUCT's frame: the group box is axis-aligned in construct space, and
    // the controller block may have been placed rotated. Skip that and a tank
    // built on a rotated face draws its shell at an angle to itself.

    private Transform shellRoot;
    private Transform fluidBox;
    private readonly List<Renderer> glassPanes = new();
    private Material fluidMat;

    public void ClearShell()
    {
        glassPanes.Clear();
        fluidBox = null;
        fluidMat = null;

        if (shellRoot == null) return;
        if (Application.isPlaying) Destroy(shellRoot.gameObject);
        else DestroyImmediate(shellRoot.gameObject);
        shellRoot = null;
    }

    /// <summary>Rebuilds the shell if the box changed, then updates fill and glass.</summary>
    public void RefreshShell()
    {
        FluidTankGroup g = Tank;
        if (g == null || g.Controller != this) { ClearShell(); return; }

        if (shellRoot == null || builtSize != g.size) BuildShell(g);

        UpdateGlass(g);
        UpdateFluid(g);
    }

    private Vector3Int builtSize = Vector3Int.zero;

    private void BuildShell(FluidTankGroup g)
    {
        ClearShell();

        builtSize = g.size;
        float cell = GridSnap.GridSize;
        Vector3 box = (Vector3)g.size * cell;
        float t = Mathf.Clamp(frameThickness, 0.02f, 0.3f) * cell;

        var root = new GameObject("~TankShell");
        shellRoot = root.transform;
        shellRoot.SetParent(transform, false);
        root.layer = gameObject.layer;

        // Put the shell in construct space and centre it on the box.
        Quaternion inv = Quaternion.Inverse(transform.localRotation);
        Vector3 offset = ((Vector3)g.size - Vector3.one) * 0.5f * cell;
        shellRoot.localRotation = inv;
        shellRoot.localPosition = inv * offset;

        Material frame = FluidMaterials.Opaque(frameColor);
        Material trim  = FluidMaterials.Opaque(trimColor);

        // ── Plates ───────────────────────────────────────────────────────────
        // Top and bottom are the only fully solid parts, so a tank reads as a
        // container even with the glass wide open.
        // With the Blender art present (Resources/FarmArt) the plates are riveted
        // 1x1 tiles, one per cell, so they stay crisp at any tank size.
        bool art = FarmArt.Get("TankLidTile") != null;
        if (art)
        {
            float ts = t / ArtThickness;
            for (int x = 0; x < g.size.x; x++)
            for (int z = 0; z < g.size.z; z++)
            {
                Vector3 c = new(-box.x * 0.5f + (x + 0.5f) * cell, 0f, -box.z * 0.5f + (z + 0.5f) * cell);
                ArtPiece("TankLidTile", c + Vector3.up * (-box.y * 0.5f + t * 0.5f), Quaternion.Euler(180f, 0f, 0f), new Vector3(cell, ts, cell));
                ArtPiece("TankLidTile", c + Vector3.up * (box.y * 0.5f - t * 0.5f), Quaternion.identity, new Vector3(cell, ts, cell));
            }
        }
        else
        {
            AddBox("PlateBottom", new Vector3(0f, -box.y * 0.5f + t * 0.5f, 0f),
                   new Vector3(box.x, t, box.z), frame);
            AddBox("PlateTop", new Vector3(0f, box.y * 0.5f - t * 0.5f, 0f),
                   new Vector3(box.x, t, box.z), frame);
        }

        // Rims: proud of the plates, in the warm metal. This is the single
        // strongest cue that separates "a tank" from "a grey box with windows".
        //
        // A FRAME around the edge, not a slab across the box: the old slabs had
        // their top face exactly level with the lid tiles, and the two flickered
        // against each other (the "glitch on the roof"). The beams also sit a
        // hair proud of the plates so no face is ever shared.
        float rim = t * 0.45f;
        float rimW = t * 0.55f;
        const float proud = 0.004f;
        for (int sy = -1; sy <= 1; sy += 2)
        {
            float y = sy * (box.y * 0.5f - rim * 0.5f + proud);
            float wx = box.x + t * 0.30f, wz = box.z + t * 0.30f;
            AddBox($"Rim{sy}N", new Vector3(0f, y, wz * 0.5f - rimW * 0.5f), new Vector3(wx, rim, rimW), trim);
            AddBox($"Rim{sy}S", new Vector3(0f, y, -wz * 0.5f + rimW * 0.5f), new Vector3(wx, rim, rimW), trim);
            AddBox($"Rim{sy}E", new Vector3(wx * 0.5f - rimW * 0.5f, y, 0f), new Vector3(rimW, rim, wz - rimW * 2f), trim);
            AddBox($"Rim{sy}W", new Vector3(-wx * 0.5f + rimW * 0.5f, y, 0f), new Vector3(rimW, rim, wz - rimW * 2f), trim);
        }

        // ── Frame ────────────────────────────────────────────────────────────
        float postH = Mathf.Max(0.01f, box.y - t * 2f);

        // Corner posts (+ bolted brackets at all eight corners with the art).
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 p = new(sx * (box.x * 0.5f - t * 0.5f), 0f, sz * (box.z * 0.5f - t * 0.5f));
                Quaternion faceOut = Quaternion.Euler(0f, sx > 0 ? (sz > 0 ? 180f : 270f) : (sz > 0 ? 90f : 0f), 0f);
                if (!art || ArtPiece("TankPost", p, faceOut, new Vector3(t / ArtThickness, postH, t / ArtThickness)) == null)
                    AddBox($"Post{sx}{sz}", p, new Vector3(t, postH, t), frame);
                if (art)
                    for (int sy = -1; sy <= 1; sy += 2)
                        ArtPiece("TankCorner",
                                 new Vector3(sx * (box.x * 0.5f - 0.06f), sy * (box.y * 0.5f - t * 0.5f), sz * (box.z * 0.5f - 0.06f)),
                                 faceOut, Vector3.one * (t / ArtThickness));
            }

        // Vertical mullions on every internal cell boundary, on both faces of
        // each axis. A 3-wide tank then reads as three windows in a frame rather
        // than one very wide window, which is what makes the SIZE of a merged
        // tank legible at a glance.
        float mull = t * 0.75f;

        for (int x = 1; x < g.size.x; x++)
        {
            float px = -box.x * 0.5f + x * cell;
            AddBox($"MullX{x}N", new Vector3(px, 0f, box.z * 0.5f - mull * 0.4f),
                   new Vector3(mull, postH, mull * 0.8f), frame);
            AddBox($"MullX{x}S", new Vector3(px, 0f, -box.z * 0.5f + mull * 0.4f),
                   new Vector3(mull, postH, mull * 0.8f), frame);
        }

        for (int z = 1; z < g.size.z; z++)
        {
            float pz = -box.z * 0.5f + z * cell;
            AddBox($"MullZ{z}E", new Vector3(box.x * 0.5f - mull * 0.4f, 0f, pz),
                   new Vector3(mull * 0.8f, postH, mull), frame);
            AddBox($"MullZ{z}W", new Vector3(-box.x * 0.5f + mull * 0.4f, 0f, pz),
                   new Vector3(mull * 0.8f, postH, mull), frame);
        }

        // A band on every horizontal cell boundary — but as FOUR BEAMS around the
        // outside, never one slab across the box.
        //
        // The slab version was a solid floor sitting inside the glass at every
        // cell line, so a 3-tall tank looked like a three-storey building with
        // ceilings rather than one tank with banding, and the fluid level was
        // hidden behind whichever floor it was under. The tank is a single volume;
        // nothing may cross its interior.
        float bandT = t * 0.5f;
        float bandOut = t * 0.12f;

        for (int y = 1; y < g.size.y; y++)
        {
            float py = -box.y * 0.5f + y * cell;

            AddBox($"BandN{y}", new Vector3(0f, py, box.z * 0.5f - t * 0.35f),
                   new Vector3(box.x + bandOut, bandT, t * 0.8f), trim);
            AddBox($"BandS{y}", new Vector3(0f, py, -box.z * 0.5f + t * 0.35f),
                   new Vector3(box.x + bandOut, bandT, t * 0.8f), trim);
            AddBox($"BandE{y}", new Vector3(box.x * 0.5f - t * 0.35f, py, 0f),
                   new Vector3(t * 0.8f, bandT, box.z + bandOut), trim);
            AddBox($"BandW{y}", new Vector3(-box.x * 0.5f + t * 0.35f, py, 0f),
                   new Vector3(t * 0.8f, bandT, box.z + bandOut), trim);
        }

        // ── Glass ────────────────────────────────────────────────────────────
        // Inset just inside the posts, so the frame always occludes their edges.
        float paneH = postH;
        float paneT = t * 0.35f;
        Material glass = FluidMaterials.Glass(glassColor);

        AddPane("GlassNorth", new Vector3(0f, 0f, box.z * 0.5f - paneT * 0.5f),
                new Vector3(box.x - t * 1.6f, paneH, paneT), glass);
        AddPane("GlassSouth", new Vector3(0f, 0f, -box.z * 0.5f + paneT * 0.5f),
                new Vector3(box.x - t * 1.6f, paneH, paneT), glass);
        AddPane("GlassEast", new Vector3(box.x * 0.5f - paneT * 0.5f, 0f, 0f),
                new Vector3(paneT, paneH, box.z - t * 1.6f), glass);
        AddPane("GlassWest", new Vector3(-box.x * 0.5f + paneT * 0.5f, 0f, 0f),
                new Vector3(paneT, paneH, box.z - t * 1.6f), glass);

        // ── Fluid ────────────────────────────────────────────────────────────
        // Scaled on Y every frame the level changes; the pivot is left at the
        // centre and the position moved instead, because a scaled parent would
        // drag the panes with it.
        fluidMat = FluidMaterials.NewFluid();
        fluidBox = AddBox("Fluid", Vector3.zero,
                          new Vector3(box.x - t * 2f, 0.001f, box.z - t * 2f), fluidMat).transform;
    }

    /// <summary>
    /// Editor icon helper: draws a lone tank's shell (and a valve's hatch) on a
    /// loose instance, with no construct or group behind it.
    /// </summary>
    public void BuildIconPreview()
    {
        BuildShell(new FluidTankGroup { size = Vector3Int.one });
        if (alwaysVisible != null) SwapNozzleArt();
    }

    /// <summary>Frame thickness the Blender pieces were modelled at (m).</summary>
    private const float ArtThickness = 0.09f;

    /// <summary>A Blender piece under the shell, in shell-local space. Null if the model is missing.</summary>
    private GameObject ArtPiece(string model, Vector3 localPos, Quaternion localRot, Vector3 scale)
    {
        GameObject g = FarmArt.Spawn(model, shellRoot, shellRoot.TransformPoint(localPos),
                                     shellRoot.rotation * localRot, Vector3.one, gameObject.layer);
        if (g == null) return null;
        g.transform.localScale = Vector3.Scale(g.transform.localScale, scale);
        return g;
    }

    /// <summary>A port's nozzle becomes the Blender hatch (flange, spout, valve wheel) when it exists.</summary>
    private void SwapNozzleArt()
    {
        if (alwaysVisible == null || alwaysVisible.Find("~Art") != null) return;
        GameObject prefab = FarmArt.Get("FluidPortHatch");
        if (prefab == null) return;

        foreach (var r in alwaysVisible.GetComponentsInChildren<Renderer>(true)) BlockVisuals.Hide(r, transform);
        GameObject g = FarmArt.Spawn("FluidPortHatch", alwaysVisible, transform.position, transform.rotation,
                                     Vector3.one, gameObject.layer);
        if (g != null) g.name = "~Art";
    }

    private GameObject AddBox(string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        var col = go.GetComponent<Collider>();   // the tank blocks provide collision
        if (col != null)
        {
            if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
        }
        go.transform.SetParent(shellRoot, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.layer = gameObject.layer;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    private void AddPane(string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject go = AddBox(name, localPos, scale, mat);
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        glassPanes.Add(r);
    }

    private void UpdateGlass(FluidTankGroup g)
    {
        bool covered = g.GlassCovered;
        Material mat = covered ? FluidMaterials.Opaque(frameColor) : FluidMaterials.Glass(glassColor);

        foreach (var pane in glassPanes)
        {
            if (pane == null) continue;
            pane.sharedMaterial = mat;
            pane.shadowCastingMode = covered
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    private void UpdateFluid(FluidTankGroup g)
    {
        if (fluidBox == null) return;

        FluidDefinition f = g.Fluid;
        float fill = g.Fill01();

        // Nothing to see: empty, or the panels are shut.
        if (f == null || fill <= 0.002f || g.GlassCovered)
        {
            fluidBox.gameObject.SetActive(false);
            return;
        }

        fluidBox.gameObject.SetActive(true);

        float cell = GridSnap.GridSize;
        Vector3 box = (Vector3)g.size * cell;
        float t = Mathf.Clamp(frameThickness, 0.02f, 0.3f) * cell;

        float inner = Mathf.Max(0.01f, box.y - t * 2f);
        float h = inner * fill;

        Vector3 s = fluidBox.localScale;
        fluidBox.localScale = new Vector3(s.x, h, s.z);
        fluidBox.localPosition = new Vector3(0f, -box.y * 0.5f + t + h * 0.5f, 0f);

        if (fluidMat != null) FluidMaterials.TintFluid(fluidMat, f);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Interaction
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Crouch + interact toggles the panels. Called from PlayerInteraction via FluidManager.</summary>
    public void ToggleGlassLocal()
    {
        FluidTankGroup g = Tank;
        if (g == null) return;
        g.GlassCovered = !g.GlassCovered;
        RefreshShell();
    }
}
