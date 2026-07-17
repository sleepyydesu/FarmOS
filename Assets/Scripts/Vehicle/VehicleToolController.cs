// Scripts/Vehicle/VehicleToolController.cs
//
// Client-side handler for the two held vehicle tools (selected hotbar item's
// ItemDefinition.toolBehaviour decides the mode):
//
//   Connector tool:
//     LMB on part A, then LMB on part B  → connect (LMB again on the pair disconnects)
//     RMB                                → cancel selection / clear aimed part's wiring
//     Existing wiring of the aimed part is shown with lines.
//
//   Lift tool:
//     LMB on a dynamic creation → place a lift under it (server grabs it)
//     LMB on terrain            → place an empty lift there
//     LMB on an existing lift   → pick the lift up
//     R / Shift+R while aiming at a lift → raise / lower it
//
// Lives on the BuildingSystem GameObject (added by the setup menu). All
// mutations go through VehicleManager ServerRpcs — nothing here is trusted.
using System.Collections.Generic;
using UnityEngine;

public class VehicleToolController : MonoBehaviour
{
    [Header("Ranges")]
    public float connectorRange = 10f;
    public float liftRange = 25f;

    [Header("Feedback Colors")]
    public Color selectedColor = new(1f, 0.75f, 0.1f);
    public Color wireColor = new(0.2f, 0.9f, 1f);

    private VehiclePart selectedPart;
    private readonly List<LineRenderer> linePool = new();
    private Material lineMaterial;

    // lift height input (hold-to-repeat)
    private float nextLiftRepeat;
    private int lastLiftDir;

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

    void Update()
    {
        if (LaptopUI.IsOpen || InventorySystem.IsInventoryOpen || PartMenuUI.IsOpen ||
            InventorySystem.Instance == null || InputManager.Instance == null)
        {
            ClearFeedback();
            return;
        }

        // Lift height (Up/Down arrows / LiftOperations action) works no matter
        // which item is held — target the lift you aim at, or the nearest one.
        HandleLiftHeightInput();

        ItemDefinition item = InventorySystem.Instance.SelectedItem;
        ToolBehaviour mode = item != null ? item.toolBehaviour : ToolBehaviour.None;

        switch (mode)
        {
            case ToolBehaviour.Connector: UpdateConnector(); break;
            case ToolBehaviour.Lift: UpdateLift(); ClearLines(); break;
            default: ClearFeedback(); break;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Connector tool
    // ══════════════════════════════════════════════════════════════════════════

    void UpdateConnector()
    {
        VehiclePart aimed = RaycastPart(connectorRange);

        DrawConnectorFeedback(aimed);

        if (InputManager.Instance.PlacePressed && aimed != null)
        {
            if (selectedPart == null)
            {
                selectedPart = aimed;
            }
            else if (aimed != selectedPart)
            {
                VehicleManager.Instance?.RequestToggleConnection(selectedPart, aimed);
                selectedPart = null;
            }
            else
            {
                selectedPart = null;    // clicked the same part again → deselect
            }
        }

        if (InputManager.Instance.RemovePressed)
        {
            if (selectedPart != null) selectedPart = null;
            else if (aimed != null) VehicleManager.Instance?.RequestClearConnections(aimed);
        }

        // drop selection if the part got destroyed or we walked away
        Camera camRef = ActiveCamera;
        if (selectedPart != null && camRef != null &&
            Vector3.Distance(selectedPart.transform.position, camRef.transform.position) >
            VehiclePart.MaxConnectDistance * 2f)
            selectedPart = null;
    }

    void DrawConnectorFeedback(VehiclePart aimed)
    {
        var lines = new List<(Vector3 a, Vector3 b, Color c)>();

        // existing wiring of whichever part we're looking at
        VehiclePart focus = aimed != null ? aimed : selectedPart;
        if (focus != null)
            foreach (var c in focus.connections)
                if (c != null)
                    lines.Add((focus.transform.position, c.transform.position, wireColor));

        // pending connection: selected part → cursor / aimed part
        if (selectedPart != null)
        {
            Camera cam = ActiveCamera;
            Vector3 end = aimed != null
                ? aimed.transform.position
                : (cam != null
                    ? cam.transform.position + cam.transform.forward * 4f
                    : selectedPart.transform.position);
            lines.Add((selectedPart.transform.position, end, selectedColor));
        }

        DrawLines(lines);
    }

    /// <summary>The VehiclePart the camera is aiming at (Block layer), or null.</summary>
    VehiclePart RaycastPart(float range)
    {
        Camera cam = ActiveCamera;
        if (cam == null) return null;

        Ray ray = new(cam.transform.position, cam.transform.forward);
        if (!Physics.Raycast(ray, out RaycastHit hit, range, LayerMask.GetMask("Block")))
            return null;

        return GridSnap.FindBlock(hit.collider.transform) as VehiclePart;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Lift tool
    // ══════════════════════════════════════════════════════════════════════════

    void UpdateLift()
    {
        Camera cam = ActiveCamera;
        if (cam == null) return;

        Ray ray = new(cam.transform.position, cam.transform.forward);
        int mask = LayerMask.GetMask("Block", "Terrain", "Default");
        if (!Physics.Raycast(ray, out RaycastHit hit, liftRange, mask)) return;

        LiftController aimedLift = hit.collider.GetComponentInParent<LiftController>();

        if (!InputManager.Instance.PlacePressed) return;

        // 1) clicked an existing lift → pick it up
        if (aimedLift != null)
        {
            VehicleManager.Instance?.RequestRemoveLift(aimedLift);
            return;
        }

        // 2) clicked a block belonging to a dynamic creation → lift it
        BaseBlock block = GridSnap.FindBlock(hit.collider.transform);
        if (block != null && block.transform.parent != null &&
            block.transform.parent.GetComponent<DynamicBody>() != null)
        {
            Vector3 center = block.transform.parent.position;
            VehicleManager.Instance?.RequestPlaceLift(
                new Vector3(center.x, hit.point.y, center.z), block);
            return;
        }

        // 3) clicked terrain → place an empty lift to build on
        if (block == null)
            VehicleManager.Instance?.RequestPlaceLift(hit.point, null);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Lift height input (always active)
    // ══════════════════════════════════════════════════════════════════════════

    void HandleLiftHeightInput()
    {
        // not while driving — arrow keys shouldn't move lifts from the seat
        if (PlayerController.Instance != null && PlayerController.Instance.IsSeated) return;

        float v = InputManager.Instance.LiftUpDown;
        int dir = v > 0.5f ? 1 : v < -0.5f ? -1 : 0;

        if (dir != 0 && (dir != lastLiftDir || Time.time >= nextLiftRepeat))
        {
            LiftController lift = FindTargetLift();
            if (lift != null)
            {
                VehicleManager.Instance?.RequestAdjustLift(lift, dir);
                nextLiftRepeat = Time.time + 0.2f;   // hold to keep moving
            }
        }

        lastLiftDir = dir;
    }

    /// <summary>The lift being aimed at, or the nearest one within range.</summary>
    LiftController FindTargetLift()
    {
        Camera cam = ActiveCamera;

        if (cam != null)
        {
            Ray ray = new(cam.transform.position, cam.transform.forward);
            int mask = LayerMask.GetMask("Block", "Terrain", "Default");
            if (Physics.Raycast(ray, out RaycastHit hit, liftRange, mask))
            {
                LiftController aimed = hit.collider.GetComponentInParent<LiftController>();
                if (aimed != null) return aimed;
            }
        }

        // fallback: nearest lift within range of the player
        Vector3 origin = cam != null ? cam.transform.position : transform.position;
        LiftController best = null;
        float bestDist = liftRange;

        foreach (var lift in FindObjectsByType<LiftController>(FindObjectsSortMode.None))
        {
            float d = Vector3.Distance(lift.transform.position, origin);
            if (d < bestDist) { bestDist = d; best = lift; }
        }
        return best;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Line feedback helpers
    // ══════════════════════════════════════════════════════════════════════════

    void DrawLines(List<(Vector3 a, Vector3 b, Color c)> lines)
    {
        EnsureLineMaterial();

        while (linePool.Count < lines.Count)
        {
            var go = new GameObject("ConnectorLine");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.material = lineMaterial;
            lr.startWidth = lr.endWidth = 0.05f;
            lr.positionCount = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            linePool.Add(lr);
        }

        for (int i = 0; i < linePool.Count; i++)
        {
            bool active = i < lines.Count;
            linePool[i].gameObject.SetActive(active);
            if (!active) continue;

            linePool[i].SetPosition(0, lines[i].a);
            linePool[i].SetPosition(1, lines[i].b);
            linePool[i].startColor = linePool[i].endColor = lines[i].c;
        }
    }

    void EnsureLineMaterial()
    {
        if (lineMaterial != null) return;
        Shader s = Shader.Find("Sprites/Default");
        lineMaterial = new Material(s != null ? s : Shader.Find("Unlit/Color"));
    }

    void ClearLines()
    {
        foreach (var lr in linePool)
            if (lr != null) lr.gameObject.SetActive(false);
    }

    void ClearFeedback()
    {
        selectedPart = null;
        ClearLines();
    }
}
