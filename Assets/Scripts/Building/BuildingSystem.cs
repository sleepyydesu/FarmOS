// Scripts/Building/BuildingSystem.cs
//
// Client-side build tool: aiming, previews, drag volumes, rotation, deletion.
//
// Reworked to speak in CONSTRUCTS AND CELLS. Everything the player is aiming at
// now resolves to "this construct, this integer cell", which is what gets sent
// to the server. Validity checks are dictionary lookups against the target
// construct instead of an OverlapSphere per previewed block per frame — a
// 200-block drag preview used to fire 200 physics queries every single frame.
using System.Collections.Generic;
using UnityEngine;

public class BuildingSystem : MonoBehaviour
{
    public static BuildingSystem Instance { get; private set; }

    [Header("References")]
    public GhostPreview ghostPreview;
    public BlockPlacer blockPlacer;

    [Header("Placement")]
    public LayerMask placementMask;
    public float placeRange = 20f;
    public int maxDragBlocks = 256;

    [Header("TEST ONLY")]
    public GameObject testBlockPrefab;

    private GameObject selectedPrefab = null;
    private GameObject fallbackSelectedPrefab = null;
    public bool HasBlockSelected => selectedPrefab != null;

    private int buildPlaneStep = 0;
    private int rotationStep = 0;      // yaw step for vehicle-part placement

    /// <summary>0 = X, 1 = Z, 2 = vertical. R / Shift+R cycles it while a pipe is selected.</summary>
    private int pipeAxis = 0;

    /// <summary>The selected pipe, when it's a directional one (fluid / irrigation).</summary>
    private PipeBlock PipePrefab
    {
        get
        {
            if (selectedPrefab == null) return null;
            var p = selectedPrefab.GetComponent<PipeBlock>();
            return p != null && p.Directional ? p : null;
        }
    }

    /// <summary>Vehicle parts place one at a time with rotation (no drag volumes).</summary>
    private bool PartSelected =>
        selectedPrefab != null && selectedPrefab.GetComponent<VehiclePart>() != null;

    private PlacementInfo currentInfo;
    private bool hasTarget = false;
    private RaycastHit lastHit;

    private RaycastHit lockedHit;
    private PlacementInfo dragInfo;
    private bool isDragging = false;
    private bool hasLockedHit = false;

    private bool isDeleteDragging = false;
    private Vector3 deleteStartPos;
    private Vector3 deleteAxisA;
    private Vector3 deleteAxisB;

    void Awake() => Instance = this;

    void Start()
    {
        if (testBlockPrefab != null)
            SelectBlock(testBlockPrefab);
    }

    void Update()
    {
        if (UICursorState.WantsPointer)
        {
            ghostPreview.ClearGhosts();
            return;
        }

        SyncSelectedBlockFromInventory();
        HandleRotationInput();
        hasTarget = UpdateCurrentTarget();

        if (HasBlockSelected)
        {
            if (PartSelected) HandlePartPlacement();
            else if (PipePrefab != null) HandlePipePlacement();
            else HandlePlacement();
        }

        HandleDeletion();
    }

    void HandleRotationInput()
    {
        if (PipePrefab != null)
        {
            if (InputManager.Instance.RotateForward) pipeAxis = (pipeAxis + 1) % 3;
            if (InputManager.Instance.RotateBack) pipeAxis = (pipeAxis + 2) % 3;
            return;
        }

        if (PartSelected)
        {
            if (InputManager.Instance.RotateForward)
                rotationStep = GridSnap.NormalizeRotationStep(rotationStep + 1);

            if (InputManager.Instance.RotateBack)
                rotationStep = GridSnap.NormalizeRotationStep(rotationStep - 1);
            return;
        }

        if (InputManager.Instance.RotateForward)
            buildPlaneStep = GridSnap.NormalizePlaneStep(buildPlaneStep + 1);

        if (InputManager.Instance.RotateBack)
            buildPlaneStep = GridSnap.NormalizePlaneStep(buildPlaneStep - 1);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Sending placements
    // ══════════════════════════════════════════════════════════════════════════

    static FishNet.Object.NetworkObject Nob(Component c)
        => c != null ? c.GetComponent<FishNet.Object.NetworkObject>() : null;

    /// <summary>The frame a placed block's rotation is expressed in.</summary>
    static Quaternion FrameOf(PlacementInfo info)
    {
        if (info.mount != null)
            return info.mount.construct != null
                ? info.mount.construct.transform.rotation
                : info.mount.transform.rotation;

        return info.construct != null ? info.construct.transform.rotation : Quaternion.identity;
    }

    void SendPlace(PlacementInfo info, Vector3Int[] cells, Quaternion worldRotation)
    {
        int hotbar = InventorySystem.Instance != null
            ? InventorySystem.Instance.SelectedHotbarIndex : 0;

        Quaternion localRot = Quaternion.Inverse(FrameOf(info)) * worldRotation;

        blockPlacer.RpcRequestPlace(
            Nob(info.construct),
            Nob(info.mount),
            cells,
            info.faceDir,
            localRot,
            hotbar,
            Nob(info.lift));
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Vehicle-part placement: single block per click, with rotation
    // ══════════════════════════════════════════════════════════════════════════

    void HandlePartPlacement()
    {
        if (!hasTarget)
        {
            ghostPreview.ClearGhosts();
            return;
        }

        Quaternion rot = GetPartRotation(currentInfo);
        Vector3 pos = GetPartPosition(currentInfo);
        bool valid = IsPartPlacementValid(currentInfo, pos);

        ghostPreview.UpdateSinglePreview(selectedPrefab, pos, rot, valid);

        if (InputManager.Instance.PlacePressed && valid)
        {
            PlacementInfo info = currentInfo;

            // A flush mount is bolted to the HOST cell rather than filling the
            // cell in front of it, so that is what the server needs to be told.
            if (FlushMountPrefab != null && info.hitBlock != null)
                info.cell = info.hitBlock.cell;

            SendPlace(info, new[] { info.cell }, rot);
        }
    }

    /// <summary>Prefab's flush-mount component, or null if it isn't one.</summary>
    MountJointBlock FlushMountPrefab
    {
        get
        {
            if (selectedPrefab == null) return null;
            var mount = selectedPrefab.GetComponent<MountJointBlock>();
            return mount != null && mount.IsFlushMount ? mount : null;
        }
    }

    /// <summary>
    /// Flush mounts (bearings) go ON the face rather than in the next cell, so
    /// nothing is wasted between the host block and whatever gets mounted.
    /// </summary>
    Vector3 GetPartPosition(PlacementInfo info)
    {
        if (FlushMountPrefab == null) return info.position;
        return info.position - info.faceNormal * (GridSnap.GridSize * 0.5f);
    }

    bool IsPartPlacementValid(PlacementInfo info, Vector3 pos)
    {
        if (FlushMountPrefab == null) return IsCellFree(info, info.cell);

        // A bearing needs a block to bolt onto, and one face takes one bearing.
        if (info.hitBlock == null || !info.hitBlock.OccupiesGridCell) return false;
        if (info.construct == null) return false;

        return info.construct.MountOnFace(info.hitBlock.cell, info.faceDir) == null;
    }

    Quaternion GetPartRotation(PlacementInfo info)
    {
        // Bearings/suspensions mount onto the face you aim at (local +Y points
        // out of it), then R spins them around that axis, solved in the
        // construct's frame so a part on a tilted body stays square with it.
        if (selectedPrefab.GetComponent<MountJointBlock>() != null)
            return GridSnap.GetMountRotation(info, Vector3.up, rotationStep);

        // Sawblades lie flat on the bearing: axle (local +Y) straight out of the face.
        // Switches and buttons too: their plate on the face, lever or cap sticking out.
        if (selectedPrefab.GetComponent<SawbladeBlock>() != null || selectedPrefab.GetComponent<ControlBlock>() != null)
            return GridSnap.GetMountRotation(info, Vector3.up, rotationStep);

        // Wheels: on a vertical face the AXLE (local X) points out of it; on a
        // top/bottom face the wheel stays upright. R spins it either way.
        if (selectedPrefab.GetComponent<WheelBlock>() != null)
            return GridSnap.GetWheelRotation(info, rotationStep);

        // Other parts (seat, engine, fuel, ...) keep the construct/world
        // orientation, with R applying 90° yaw steps.
        return info.onBlock
            ? GridSnap.GetConstructRotation(FrameOf(info), rotationStep)
            : GridSnap.GetWorldBuildRotation(rotationStep);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Pipe placement: one axis per piece, straight lines
    // ══════════════════════════════════════════════════════════════════════════
    //
    // A pipe runs along its local X. Click places one piece along the axis R has
    // chosen (X → Z → vertical). Click-and-drag lays a straight LINE, and the
    // pieces in it are turned to run along the line — a line of pipes that don't
    // connect to each other is never what anyone wants. In vertical mode the drag
    // goes up/down instead. The ghost is drawn by the pipe itself, at the height
    // it will really sit (irrigation pipe hugs the ground).

    static Vector3 AxisVector(int axis) => axis == 0 ? Vector3.right : axis == 1 ? Vector3.forward : Vector3.up;

    static Quaternion AxisRotation(int axis) =>
        axis == 0 ? Quaternion.identity
      : axis == 1 ? Quaternion.Euler(0f, -90f, 0f)    // local X → +Z
      :             Quaternion.Euler(0f, 0f, 90f);    // local X → +Y

    void HandlePipePlacement()
    {
        PipeBlock pipe = PipePrefab;

        if (InputManager.Instance.PlacePressed && hasTarget)
        {
            lockedHit = lastHit;
            hasLockedHit = true;
            isDragging = true;
            // Where the cursor is NOW is the drag's zero: a click that doesn't
            // move places exactly one piece. (Measuring from the clicked CELL
            // used a plane at cell-centre height, which the crosshair crosses
            // a metre or more short of the target — so one click laid a row
            // of pipe from the target back toward the player.)
            pipePressCell = PipeCursorCell(GridSnap.GetPlacementInfo(lockedHit, buildPlaneStep), lockedHit, out pipePressValid);
        }

        PlacementInfo info;
        Vector3Int[] cells;
        int axis;

        if (isDragging && hasLockedHit)
        {
            info = AdjustIrrigationTarget(GridSnap.GetPlacementInfo(lockedHit, buildPlaneStep), lockedHit);
            cells = PipeLine(info, out axis);
        }
        else if (hasTarget)
        {
            info = AdjustIrrigationTarget(currentInfo, lastHit);
            cells = new[] { info.cell };
            axis = AutoPipeAxis(info, pipeAxis);
        }
        else
        {
            ghostPreview.ClearGhosts();
            return;
        }

        Quaternion frame = FrameOf(info);
        bool valid = AreCellsValid(info, cells);
        ghostPreview.UpdatePipePreview(pipe, PreviewPositions(info, cells), frame * AxisVector(axis), valid);

        if (isDragging && InputManager.Instance.PlaceReleased)
        {
            isDragging = false;
            hasLockedHit = false;
            if (valid) SendPlace(info, cells, frame * AxisRotation(axis));
            ghostPreview.ClearGhosts();
        }
    }

    private Vector3Int pipePressCell;
    private bool pipePressValid;

    /// <summary>The cell under the cursor on the drag plane (level with the clicked SURFACE).</summary>
    Vector3Int PipeCursorCell(PlacementInfo info, RaycastHit surface, out bool ok)
    {
        ok = false;
        Camera c = ActiveCamera ?? Camera.main;
        if (c == null) return default;
        Ray ray = new Ray(c.transform.position, c.transform.forward);

        Vector3 fwd = c.transform.forward; fwd.y = 0f;
        Plane plane = pipeAxis == 2 && fwd.sqrMagnitude > 0.001f
            ? new Plane(-fwd.normalized, info.position)
            : new Plane(Vector3.up, surface.point);
        if (!plane.Raycast(ray, out float dist)) return default;

        Vector3 cursor = ray.GetPoint(dist);
        ok = true;
        return info.construct != null ? info.construct.WorldToCell(cursor) : GridSnap.WorldToGrid(cursor);
    }

    /// <summary>Cells from the clicked cell, as far as the cursor has moved since the press, along one axis.</summary>
    Vector3Int[] PipeLine(PlacementInfo info, out int axis)
    {
        // One piece (a plain click) joins whatever pipe it's placed against;
        // a dragged line is oriented along the line below.
        axis = AutoPipeAxis(info, pipeAxis);
        if (info.mount != null || !pipePressValid) return new[] { info.cell };

        Vector3Int now = PipeCursorCell(GridSnap.GetPlacementInfo(lockedHit, buildPlaneStep), lockedHit, out bool ok);
        if (!ok) return new[] { info.cell };
        Vector3Int d = now - pipePressCell;

        Vector3Int step;
        int n;
        if (pipeAxis == 2) { step = new Vector3Int(0, d.y >= 0 ? 1 : -1, 0); n = Mathf.Abs(d.y); }
        else if (Mathf.Abs(d.x) >= Mathf.Abs(d.z) && d.x != 0) { axis = 0; step = new Vector3Int(d.x > 0 ? 1 : -1, 0, 0); n = Mathf.Abs(d.x); }
        else if (d.z != 0) { axis = 1; step = new Vector3Int(0, 0, d.z > 0 ? 1 : -1); n = Mathf.Abs(d.z); }
        else return new[] { info.cell };

        n = Mathf.Min(n, Mathf.Max(1, maxDragBlocks) - 1, 63);
        var cells = new Vector3Int[n + 1];
        for (int i = 0; i <= n; i++) cells[i] = info.cell + step * i;
        return cells;
    }

    /// <summary>
    /// Irrigation hose lies on the ground, so the building grid's idea of "the
    /// cell in front of the face you aimed at" needs two corrections:
    ///   • Aiming at the TOP of a hose means "next to it", not "on top of it".
    ///   • On open ground, a new piece next to an existing run takes the run's
    ///     height, so it joins it even where the slope would put it a cell
    ///     higher or lower. (The hose is drawn on the ground either way.)
    /// </summary>
    PlacementInfo AdjustIrrigationTarget(PlacementInfo info, RaycastHit hit)
    {
        if (!(PipePrefab is FarmPipeBlock)) return info;

        if (info.construct != null && info.hitBlock is FarmPipeBlock && info.faceDir.y != 0)
        {
            Vector3 off = info.construct.transform.InverseTransformDirection(
                hit.point - info.construct.CellToWorld(info.hitBlock.cell));
            Vector3Int dir = Mathf.Abs(off.x) >= Mathf.Abs(off.z)
                ? new Vector3Int(off.x >= 0f ? 1 : -1, 0, 0)
                : new Vector3Int(0, 0, off.z >= 0f ? 1 : -1);
            info.cell = info.hitBlock.cell + dir;
            info.faceDir = dir;
            info.position = info.construct.CellToWorld(info.cell);
            return info;
        }

        if (info.construct == null && info.mount == null && info.lift == null)
        {
            Vector3Int[] sides = { Vector3Int.right, Vector3Int.left, new(0, 0, 1), new(0, 0, -1) };
            foreach (int dy in new[] { 0, 1, -1, 2, -2, 3, -3, 4, -4 })
            {
                Vector3Int c = info.cell + new Vector3Int(0, dy, 0);
                if (ConstructRegistry.IsOccupied(c)) continue;
                foreach (Vector3Int sd in sides)
                    if (ConstructRegistry.BlockAt(c + sd) is FarmPipeBlock)
                    {
                        info.cell = c;
                        info.position = GridSnap.GridToWorld(c);
                        return info;
                    }
            }
        }
        return info;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Normal block placement (with drag volumes)
    // ══════════════════════════════════════════════════════════════════════════

    private static Camera ActiveCamera
    {
        get
        {
            if (PlayerCamera.Instance != null)
            {
                var t = PlayerCamera.Instance.ActiveCameraTransform;
                if (t != null) return t.GetComponent<Camera>();
            }
            return Camera.main;
        }
    }

    bool UpdateCurrentTarget()
    {
        Camera cam = ActiveCamera;
        if (cam == null) return false;

        Ray ray = new Ray(cam.transform.position, cam.transform.forward);

        if (!Physics.Raycast(ray, out RaycastHit hit, placeRange, placementMask))
        {
            if (!isDragging && !isDeleteDragging) ghostPreview.ClearGhosts();
            return false;
        }

        lastHit = hit;
        currentInfo = GridSnap.GetPlacementInfo(hit, buildPlaneStep);
        return true;
    }

    void HandlePlacement()
    {
        if (InputManager.Instance.PlacePressed && hasTarget)
        {
            lockedHit = lastHit;
            hasLockedHit = true;
            isDragging = true;
        }

        if (isDragging && hasLockedHit)
        {
            dragInfo = GridSnap.GetPlacementInfo(lockedHit, buildPlaneStep);

            Vector3 cursor = GetCursorWorldPos();
            Vector3Int[] cells = GridSnap.GetDragCells(
                dragInfo, cursor, placeRange * GridSnap.GridSize);

            bool valid = AreCellsValid(dragInfo, cells);
            ghostPreview.UpdatePreview(
                selectedPrefab, PreviewPositions(dragInfo, cells), dragInfo.rotation, valid);

            if (InputManager.Instance.PlaceReleased)
            {
                isDragging = false;
                hasLockedHit = false;

                if (valid) SendPlace(dragInfo, cells, dragInfo.rotation);

                ghostPreview.ClearGhosts();
            }
        }
        else if (hasTarget)
        {
            bool valid = IsCellFree(currentInfo, currentInfo.cell);
            ghostPreview.UpdateSinglePreview(
                selectedPrefab, currentInfo.position, currentInfo.rotation, valid);
        }
        else
        {
            ghostPreview.ClearGhosts();
        }
    }

    Vector3 GetCursorWorldPos()
    {
        Camera c = ActiveCamera ?? Camera.main;
        Ray ray = new Ray(c.transform.position, c.transform.forward);
        Plane plane = GridSnap.GetPlacementPlane(dragInfo);

        if (plane.Raycast(ray, out float dist))
            return ray.GetPoint(dist);

        return dragInfo.position;
    }

    BaseBlock BlockBelow(PlacementInfo info, Vector3Int cell)
    {
        if (info.construct != null) return info.construct.BlockAt(cell + Vector3Int.down);
        if (info.mount != null || info.lift != null) return null;
        return ConstructRegistry.BlockAt(cell + Vector3Int.down);
    }

    /// <summary>Block at a cell in the target's grid (construct, or world for open ground).</summary>
    BaseBlock BlockAtTarget(PlacementInfo info, Vector3Int cell)
    {
        if (info.construct != null) return info.construct.BlockAt(cell);
        if (info.mount != null || info.lift != null) return null;
        return ConstructRegistry.BlockAt(cell);
    }

    /// <summary>
    /// A single pipe placed next to an existing pipe (or a port) turns to join
    /// it: first a pipe whose end points at this cell (continuing a run), then
    /// any pipe or endpoint beside it. If the axis R chose already joins
    /// something, it is kept.
    /// </summary>
    int AutoPipeAxis(PlacementInfo info, int chosen)
    {
        PipeBlock proto = PipePrefab;
        if (proto == null) return chosen;
        Vector3Int[] dirs = { Vector3Int.right, Vector3Int.left, new(0, 0, 1), new(0, 0, -1), Vector3Int.up, Vector3Int.down };
        int AxisOf(Vector3Int d) => d.x != 0 ? 0 : d.z != 0 ? 1 : 2;

        bool Joinable(BaseBlock n) =>
            n != null && ((n is PipeBlock p && p.PipeKey == proto.PipeKey) || (!(n is PipeBlock) && proto.IsEndpoint(n)));

        // Chosen axis already touches something joinable at either end → keep it.
        foreach (Vector3Int d in dirs)
            if (AxisOf(d) == chosen && Joinable(BlockAtTarget(info, info.cell + d))) return chosen;

        // A pipe whose own axis points into this cell: continue its run.
        foreach (Vector3Int d in dirs)
            if (BlockAtTarget(info, info.cell + d) is PipeBlock p && p.PipeKey == proto.PipeKey &&
                (!p.Directional || p.AlongAxis(-d)))
                return AxisOf(d);

        // Anything joinable beside it.
        foreach (Vector3Int d in dirs)
            if (Joinable(BlockAtTarget(info, info.cell + d))) return AxisOf(d);

        return chosen;
    }

    /// <summary>Lookups only — no physics query.</summary>
    bool IsCellFree(PlacementInfo info, Vector3Int cell)
    {
        Vector3 world = info.mount != null ? info.position : GridSnap.CellToWorld(info, cell);
        Quaternion rotation = PartSelected ? GetPartRotation(info) : info.rotation;
        if (!Headroom.Fits(selectedPrefab, world, rotation)) return false;

        if (info.mount != null)
        {
            Construct child = info.mount.childConstruct;
            return child == null || child.IsCellFree(cell);
        }

        if (info.construct != null) return info.construct.IsCellFree(cell);

        return !ConstructRegistry.IsOccupied(cell);
    }

    bool AreCellsValid(PlacementInfo info, Vector3Int[] cells)
    {
        if (cells == null || cells.Length == 0) return false;
        if (maxDragBlocks > 0 && cells.Length > maxDragBlocks) return false;

        bool sprinkler = selectedPrefab != null && selectedPrefab.GetComponent<SprinklerBlock>() != null;

        foreach (var cell in cells)
        {
            if (!IsCellFree(info, cell)) return false;
            // A sprinkler only works on top of an Irrigation Valve.
            if (sprinkler && !(BlockBelow(info, cell) is IrrigationValveBlock)) return false;
        }

        return true;
    }

    Vector3[] PreviewPositions(PlacementInfo info, Vector3Int[] cells)
    {
        int count = maxDragBlocks > 0 ? Mathf.Min(cells.Length, maxDragBlocks) : cells.Length;
        var pts = new Vector3[count];

        for (int i = 0; i < count; i++)
            pts[i] = info.mount != null ? info.position : GridSnap.CellToWorld(info, cells[i]);

        return pts;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Deletion
    // ══════════════════════════════════════════════════════════════════════════

    void HandleDeletion()
    {
        // With the potato cannon out, right-click aims. (Also drops a delete drag
        // that was still going when the player switched to it.)
        if (CombatToolController.CannonSelected)
        {
            if (isDeleteDragging) { isDeleteDragging = false; ghostPreview.ClearGhosts(); }
            return;
        }

        RaycastHit? blockHit = GetBlockHit();
        BaseBlock hitBlock = blockHit.HasValue ? GridSnap.FindBlock(blockHit.Value) : null;

        if (InputManager.Instance.RemovePressed && hitBlock != null)
        {
            // Flush mounts live between cells — a drag volume makes no sense for
            // them, so a click just removes the one you're aiming at.
            if (!hitBlock.OccupiesGridCell)
            {
                blockPlacer.RpcRequestRemove(hitBlock.transform.position);
                ghostPreview.ClearGhosts();
                return;
            }

            isDeleteDragging = true;
            deleteStartPos = hitBlock.transform.position;
            GridSnap.GetHitFaceAxes(blockHit.Value, buildPlaneStep,
                                    out deleteAxisA, out deleteAxisB);
        }

        if (!isDeleteDragging) return;

        if (blockHit.HasValue)
            GridSnap.GetHitFaceAxes(blockHit.Value, buildPlaneStep,
                                    out deleteAxisA, out deleteAxisB);

        Vector3 endPos = hitBlock != null ? hitBlock.transform.position : deleteStartPos;

        List<BaseBlock> targets = CollectDeleteTargets(
            deleteStartPos, endPos, deleteAxisA, deleteAxisB);

        ghostPreview.UpdateDeletePreview(targets);

        if (InputManager.Instance.RemoveReleased)
        {
            isDeleteDragging = false;
            ghostPreview.ClearGhosts();

            foreach (var b in targets)
                blockPlacer.RpcRequestRemove(b.transform.position);
        }
    }

    List<BaseBlock> CollectDeleteTargets(Vector3 startPos, Vector3 endPos,
                                          Vector3 axisA, Vector3 axisB)
    {
        Vector3 diff = endPos - startPos;
        float extent = placeRange * GridSnap.GridSize;

        int stepsA = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, axisA), -extent, extent) / GridSnap.GridSize);
        int stepsB = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, axisB), -extent, extent) / GridSnap.GridSize);

        int minA = Mathf.Min(0, stepsA), maxA = Mathf.Max(0, stepsA);
        int minB = Mathf.Min(0, stepsB), maxB = Mathf.Max(0, stepsB);

        var found = new List<BaseBlock>();

        for (int i = minA; i <= maxA; i++)
            for (int j = minB; j <= maxB; j++)
            {
                Vector3 pos = startPos
                            + axisA * (i * GridSnap.GridSize)
                            + axisB * (j * GridSnap.GridSize);

                BaseBlock b = blockPlacer.GetBlockAt(pos);
                if (b != null && !found.Contains(b)) found.Add(b);
            }

        return found;
    }

    RaycastHit? GetBlockHit()
    {
        Camera c = ActiveCamera ?? Camera.main;
        if (c == null) return null;

        Ray ray = new Ray(c.transform.position, c.transform.forward);

        return Physics.Raycast(ray, out RaycastHit hit, placeRange, LayerMask.GetMask("Block"))
            ? hit : (RaycastHit?)null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Selection
    // ══════════════════════════════════════════════════════════════════════════

    public void SelectBlock(GameObject prefab)
    {
        fallbackSelectedPrefab = prefab;
        selectedPrefab = prefab;
        buildPlaneStep = 0;
        rotationStep = 0;
        ghostPreview.ClearGhosts();
    }

    public void DeselectBlock()
    {
        fallbackSelectedPrefab = null;
        selectedPrefab = null;
        ghostPreview.ClearGhosts();
    }

    private void SyncSelectedBlockFromInventory()
    {
        if (InventorySystem.Instance == null)
        {
            selectedPrefab = fallbackSelectedPrefab;
            return;
        }

        GameObject inventoryBlockPrefab = InventorySystem.Instance.SelectedBlockPrefab;
        if (selectedPrefab == inventoryBlockPrefab) return;

        selectedPrefab = inventoryBlockPrefab;
        buildPlaneStep = 0;
        rotationStep = 0;

        if (selectedPrefab == null)
            ghostPreview.ClearGhosts();
    }
}
