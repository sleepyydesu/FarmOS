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
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen || PartMenuUI.IsOpen)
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
            else HandlePlacement();
        }

        HandleDeletion();
    }

    void HandleRotationInput()
    {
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

    /// <summary>Dictionary lookup — no physics query.</summary>
    bool IsCellFree(PlacementInfo info, Vector3Int cell)
    {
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

        foreach (var cell in cells)
            if (!IsCellFree(info, cell)) return false;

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
