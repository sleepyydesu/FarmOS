// Scripts/Vehicle/VehicleToolController.cs
//
// Client-side handler for the two held vehicle tools (selected hotbar item's
// ItemDefinition.toolBehaviour decides the mode):
//
//   Connector tool:
//     Holding it shows EVERY connection point in range as an x-ray marker drawn
//     through blocks, plus every existing wire — Scrap Mechanic style. Markers
//     are coloured by part type (seat, engine, bearing, fuel, suspension).
//     Once a part is picked, every part it could be wired to stays lit and the
//     rest dim, so you can see at a glance what is allowed.
//     Any two parts of the SAME creation can be wired, however far apart.
//     Parts are picked by proximity to the crosshair on screen rather than by a
//     raycast, which is what makes a bearing buried in a seam reachable.
//     LMB on part A, then LMB on part B  → connect (LMB again on the pair disconnects)
//     RMB                                → cancel selection / clear aimed part's wiring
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
    [Tooltip("How far away connection points and wires stay VISIBLE. Wiring itself "
           + "has no distance limit inside a creation; this only stops distant clutter.")]
    public float connectorViewDistance = 90f;
    [Tooltip("Safety cap on how many markers/wires are drawn at once.")]
    public int maxVisibleParts = 400;
    public float liftRange = 25f;

    [Header("Feedback Colors")]
    public Color selectedColor = new(1f, 0.75f, 0.1f);
    public Color wireColor = new(0.2f, 0.9f, 1f);
    public Color pointColor = new(0.55f, 0.95f, 1f);
    public Color outOfRangeColor = new(1f, 0.3f, 0.25f);
    [Tooltip("Markers that can't be wired to the part you picked.")]
    public Color unavailableColor = new(0.45f, 0.45f, 0.5f, 0.55f);

    [Header("Part colours")]
    public Color seatColor = new(1f, 0.55f, 0.15f);
    public Color engineColor = new(1f, 0.25f, 0.3f);
    public Color bearingColor = new(0.3f, 0.85f, 1f);
    [Tooltip("Fluid tanks.")]
    public Color fluidColor = new(0.35f, 1f, 0.4f);
    [Tooltip("Fluid access ports — the blocks that dock.")]
    public Color portColor = new(0.2f, 0.95f, 0.85f);
    [Tooltip("Pumps.")]
    public Color pumpColor = new(0.95f, 0.85f, 0.3f);
    public Color suspensionColor = new(0.8f, 0.45f, 1f);
    [Tooltip("Everything on the power network.")]
    public Color powerColor = new(1f, 0.8f, 0.1f);
    [Tooltip("Switches and buttons.")]
    public Color controlColor = new(1f, 0.95f, 0.35f);

    [Header("Connection Points")]
    [Tooltip("Marker size (m) for each connection point.")]
    public float markerSize = 0.16f;
    [Tooltip("How close to the crosshair (px) a marker must be to be selectable.")]
    public float pickRadius = 70f;

    private VehiclePart selectedPart;
    private readonly List<LineRenderer> linePool = new();
    private readonly List<MeshRenderer> markerPool = new();
    private readonly List<VehiclePart> partsInRange = new();
    private readonly HashSet<VehiclePart> partsInRangeSet = new();
    private readonly List<(Vector3 a, Vector3 b, Color c)> lineBuffer = new();
    private readonly Dictionary<Color, Material> lineMaterials = new();

    [Header("Lift")]
    [Tooltip("Seconds of held right-click on a lift before it is picked up.")]
    public float liftRemoveHoldTime = 0.5f;

    // lift height input (hold-to-repeat)
    private float nextLiftRepeat;
    private int lastLiftDir;

    // hold-right-click-to-remove
    private LiftController rmbLift;
    private float rmbHeldSince;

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
            ContainerUI.IsOpen ||
            InventorySystem.Instance == null || InputManager.Instance == null)
        {
            // Hide, don't reset — opening the inventory mid-wiring shouldn't
            // throw away the part you already picked.
            HideFeedback();
            return;
        }

        // Lift height (Up/Down arrows / LiftOperations action) works no matter
        // which item is held — target the lift you aim at, or the nearest one.
        HandleLiftHeightInput();
        HandleLiftRemoveHold();

        ItemDefinition item = InventorySystem.Instance.SelectedItem;
        ToolBehaviour mode = item != null ? item.toolBehaviour : ToolBehaviour.None;

        switch (mode)
        {
            case ToolBehaviour.Connector: UpdateConnector(); break;
            case ToolBehaviour.Lift: UpdateLift(); ClearFeedback(); break;
            default: ClearFeedback(); break;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Connector tool
    // ══════════════════════════════════════════════════════════════════════════

    void UpdateConnector()
    {
        Camera cam = ActiveCamera;
        if (cam == null) { ClearFeedback(); return; }

        CollectPartsInRange(cam);
        VehiclePart aimed = PickPart(cam);

        DrawConnectionPoints(aimed);
        DrawConnectorFeedback(aimed, cam);

        if (InputManager.Instance.PlacePressed && aimed != null)
        {
            if (selectedPart == null)
            {
                selectedPart = aimed;
            }
            else if (aimed != selectedPart)
            {
                // The server refuses anything CanWire refuses — don't pretend it
                // worked (the pending wire already shows red).
                if (CanWire(selectedPart, aimed))
                {
                    VehicleManager.Instance?.RequestToggleConnection(selectedPart, aimed);
                    selectedPart = null;
                }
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

        // drop selection if the part got destroyed or we walked right away
        if (selectedPart != null &&
            Vector3.Distance(selectedPart.ConnectionPoint, cam.transform.position) >
            connectorViewDistance)
            selectedPart = null;
    }

    /// <summary>
    /// Mirrors the server's check in VehicleManager.RpcRequestToggleConnection:
    /// an existing wire can always be cut; a new one needs two compatible parts
    /// of the same creation.
    /// </summary>
    static bool CanWire(VehiclePart a, VehiclePart b)
    {
        if (a == null || b == null || a == b) return false;
        if (a.IsConnectedTo(b)) return true;
        // Same creation is the rule for ordinary wiring. Two FLUID PORTS are the
        // one deliberate exception: a dock link only means anything when it spans
        // two separate creations.
        return (VehiclePart.SameCreation(a, b) || FluidPortBlock.IsDockPair(a, b))
               && a.CanConnectTo(b) && b.CanConnectTo(a);
    }

    /// <summary>
    /// EVERY vehicle part in the world (near ones first), so the connector shows
    /// the complete wiring graph of every machine at once. This used to be an
    /// OverlapSphere around the camera, which meant a machine more than a few
    /// metres away — or a part with no collider hit — simply never showed up.
    /// </summary>
    void CollectPartsInRange(Camera cam)
    {
        partsInRange.Clear();
        partsInRangeSet.Clear();

        Vector3 eye = cam.transform.position;
        float maxSqr = connectorViewDistance * connectorViewDistance;

        foreach (var part in VehiclePart.All)
        {
            if (part == null || !part.HasConnectionPoint) continue;
            if ((part.ConnectionPoint - eye).sqrMagnitude > maxSqr) continue;
            if (partsInRangeSet.Add(part)) partsInRange.Add(part);
        }

        // Nearest first, then trim, so the cap never hides what you're standing next to.
        partsInRange.Sort((a, b) =>
            (a.ConnectionPoint - eye).sqrMagnitude
            .CompareTo((b.ConnectionPoint - eye).sqrMagnitude));

        if (maxVisibleParts > 0 && partsInRange.Count > maxVisibleParts)
        {
            for (int i = partsInRange.Count - 1; i >= maxVisibleParts; i--)
            {
                partsInRangeSet.Remove(partsInRange[i]);
                partsInRange.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// The part nearest the crosshair on screen. Deliberately NOT a raycast: a
    /// flush bearing sits inside the seam between two blocks, so nothing would
    /// ever hit it. Ties near the crosshair go to whichever part is closer.
    /// </summary>
    VehiclePart PickPart(Camera cam)
    {
        // WorldToScreenPoint is in the CAMERA's pixel rect, which is not the
        // screen when the camera doesn't fill it.
        Vector2 center = cam.pixelRect.center;

        VehiclePart best = null;
        float bestScore = float.MaxValue;

        foreach (var part in partsInRange)
        {
            if (part == null) continue;

            Vector3 sp = cam.WorldToScreenPoint(part.ConnectionPoint);
            if (sp.z <= 0.05f) continue;                 // behind the camera

            float pixels = Vector2.Distance(new Vector2(sp.x, sp.y), center);
            if (pixels > pickRadius) continue;

            // Rank by offset RELATIVE TO APPARENT SIZE (pixels × distance).
            // Raw pixel distance would let a part 10 m away that happens to sit
            // dead centre beat the one filling your screen right in front.
            float score = pixels * sp.z;
            if (score >= bestScore) continue;

            best = part;
            bestScore = score;
        }

        return best;
    }

    void DrawConnectionPoints(VehiclePart aimed)
    {
        Camera markerCam = ActiveCamera;
        Vector3 camPos = markerCam != null ? markerCam.transform.position : transform.position;

        while (markerPool.Count < partsInRange.Count)
            markerPool.Add(CreateMarker());

        for (int i = 0; i < markerPool.Count; i++)
        {
            MeshRenderer marker = markerPool[i];
            if (marker == null) continue;

            VehiclePart part = i < partsInRange.Count ? partsInRange[i] : null;
            marker.gameObject.SetActive(part != null);
            if (part == null) continue;

            bool highlight = part == aimed || part == selectedPart;

            // With a part picked, only what it can actually be wired to stays lit.
            bool available = selectedPart == null || part == selectedPart ||
                             CanWire(selectedPart, part);

            // Keep a roughly constant SCREEN size: a fixed world size turns
            // markers on a machine across the field into invisible specks.
            float dist = Vector3.Distance(part.ConnectionPoint, camPos);
            float scale = markerSize * Mathf.Clamp(dist / 6f, 1f, 6f);

            marker.transform.position = part.ConnectionPoint;
            marker.transform.localScale =
                Vector3.one * scale * (highlight ? 1.7f : available ? 1f : 0.7f);

            Color c = part == selectedPart ? selectedColor
                    : part == aimed ? (available ? Color.white : outOfRangeColor)
                    : available ? ColorFor(part)
                    : unavailableColor;
            marker.sharedMaterial = LineMaterialFor(c);
        }
    }

    /// <summary>Marker colour by part type, so a seat reads differently from a bearing through the blocks.</summary>
    Color ColorFor(VehiclePart part) => part switch
    {
        DriverSeatBlock => seatColor,
        EngineBlock => engineColor,
        BearingBlock => bearingColor,
        // Port before tank: FluidPortBlock derives from FluidTankBlock, and a
        // switch takes the first arm that fits.
        FluidPortBlock => portColor,
        FluidTankBlock => fluidColor,
        FluidPumpBlock => pumpColor,
        SuspensionBlock => suspensionColor,
        ControlBlock => controlColor,
        IPowerNode => powerColor,
        _ => pointColor,
    };

    void DrawConnectorFeedback(VehiclePart aimed, Camera cam)
    {
        lineBuffer.Clear();

        // Every existing wire between parts in range, drawn once per pair.
        foreach (var part in partsInRange)
        {
            if (part == null) continue;

            foreach (var other in part.connections)
            {
                if (other == null) continue;

                // Dedupe pairs where BOTH ends are on screen; a wire running off
                // to a part outside the radius is only ever seen from this side.
                if (partsInRangeSet.Contains(other) &&
                    part.GetEntityId() > other.GetEntityId()) continue;

                bool focused = part == aimed || other == aimed ||
                               part == selectedPart || other == selectedPart;

                lineBuffer.Add((part.ConnectionPoint, other.ConnectionPoint,
                                focused ? selectedColor : wireColor));
            }
        }

        // pending connection: selected part → cursor / aimed part
        if (selectedPart != null)
        {
            Vector3 end = aimed != null
                ? aimed.ConnectionPoint
                : cam.transform.position + cam.transform.forward * 4f;

            bool reachable = aimed == null || CanWire(selectedPart, aimed);
            lineBuffer.Add((selectedPart.ConnectionPoint, end,
                            reachable ? selectedColor : outOfRangeColor));
        }

        DrawLines(lineBuffer);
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
        BaseBlock block = GridSnap.FindBlock(hit);
        if (block != null && block.construct != null && !block.construct.IsStatic)
        {
            Vector3 center = block.construct.transform.position;
            VehicleManager.Instance?.RequestPlaceLift(
                new Vector3(center.x, hit.point.y, center.z), block);
            return;
        }

        // 3) clicked terrain → place an empty lift to build on
        if (block == null)
            VehicleManager.Instance?.RequestPlaceLift(hit.point, null);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Hold right-click on a lift to pick it up (always active)
    // ══════════════════════════════════════════════════════════════════════════

    void HandleLiftRemoveHold()
    {
        if (PlayerController.Instance != null && PlayerController.Instance.IsSeated)
        {
            rmbLift = null;
            return;
        }

        if (!InputManager.Instance.RemoveHeld)
        {
            rmbLift = null;
            return;
        }

        LiftController aimed = RaycastLift();

        // Aiming somewhere else (or at a different lift) restarts the hold.
        if (aimed == null || aimed != rmbLift)
        {
            rmbLift = aimed;
            rmbHeldSince = Time.time;
            return;
        }

        float held = Time.time - rmbHeldSince;
        Crosshair.ReportProgress(held / Mathf.Max(0.01f, liftRemoveHoldTime));
        if (held < liftRemoveHoldTime) return;

        VehicleManager.Instance?.RequestRemoveLift(rmbLift);
        rmbLift = null;
    }

    /// <summary>The lift directly under the crosshair, or null.</summary>
    LiftController RaycastLift()
    {
        Camera cam = ActiveCamera;
        if (cam == null) return null;

        Ray ray = new(cam.transform.position, cam.transform.forward);
        int mask = LayerMask.GetMask("Block", "Terrain", "Default");

        return Physics.Raycast(ray, out RaycastHit hit, liftRange, mask)
            ? hit.collider.GetComponentInParent<LiftController>()
            : null;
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
        LiftController aimed = RaycastLift();
        if (aimed != null) return aimed;

        Camera cam = ActiveCamera;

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
        while (linePool.Count < lines.Count)
        {
            var go = new GameObject("ConnectorLine");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.startWidth = lr.endWidth = 0.06f;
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

            // The overlay shader doesn't multiply by vertex colour, so the
            // colour has to come from the material, not startColor/endColor.
            linePool[i].sharedMaterial = LineMaterialFor(lines[i].c);
            linePool[i].startColor = linePool[i].endColor = lines[i].c;
        }
    }

    Material LineMaterialFor(Color color)
    {
        if (!lineMaterials.TryGetValue(color, out Material mat) || mat == null)
        {
            mat = MakeOverlayMaterial(color);
            lineMaterials[color] = mat;
        }
        return mat;
    }

    private static Shader overlayShader;

    /// <summary>
    /// Unlit material that ignores the depth buffer, so connection points and
    /// wires stay visible through blocks — the whole point of the overlay is
    /// finding parts you cannot see, like a bearing inside a seam.
    ///
    /// This used to set "_ZTest" on URP/Unlit, which HAS no such property, so
    /// the markers and wires were quietly depth-tested and hidden by every
    /// block in front of them. The dedicated shader in
    /// Resources/Shaders/ConnectorOverlay does ZTest Always itself.
    /// </summary>
    static Material MakeOverlayMaterial(Color color)
    {
        if (overlayShader == null)
            overlayShader = Resources.Load<Shader>("Shaders/ConnectorOverlay")
                         ?? Shader.Find("FarmOS/ConnectorOverlay");

        Shader shader = overlayShader
                     ?? Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Sprites/Default");

        var mat = new Material(shader);

        // Set whichever colour property this shader actually declares.
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);

        if (mat.HasProperty("_ZTest"))
            mat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
        if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);

        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;

        return mat;
    }

    MeshRenderer CreateMarker()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "ConnectionPoint";
        go.layer = 2;                                   // Ignore Raycast
        go.transform.SetParent(transform, false);

        // Never let the marker take part in placement queries or physics.
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);

        var mr = go.GetComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = LineMaterialFor(pointColor);

        return mr;
    }

    void ClearLines()
    {
        foreach (var lr in linePool)
            if (lr != null) lr.gameObject.SetActive(false);
    }

    void ClearMarkers()
    {
        foreach (var mr in markerPool)
            if (mr != null) mr.gameObject.SetActive(false);
    }

    void HideFeedback()
    {
        partsInRange.Clear();
        partsInRangeSet.Clear();
        ClearLines();
        ClearMarkers();
    }

    void ClearFeedback()
    {
        selectedPart = null;
        HideFeedback();
    }

    void OnDestroy()
    {
        foreach (var mat in lineMaterials.Values)
            if (mat != null) Destroy(mat);
        lineMaterials.Clear();
    }
}
