// Scripts/Blocks/Farming/FarmToolController.cs
//
// Client-side input for farming. Lives on the BuildingSystem object next to
// VehicleToolController; every action goes through FarmManager ServerRpcs.
//
//   Hoe            LMB (hold + sweep)  till 2x2 tiles — a soil ghost shows first,
//                                      green = can till, red = can't
//                  RMB                 turn a tile back to grass (gives the crop back)
//   Seeds          LMB (hold + sweep)  plant on empty soil — a sprout ghost shows first
//   Watering can   LMB on soil         water it (wet soil is darker, crops grow)
//                  LMB on water        refill the can
//   Anything       F on a ripe crop    harvest it
using UnityEngine;

public class FarmToolController : MonoBehaviour
{
    [Tooltip("How far the farming tools reach (m).")]
    public float reach = 7f;

    private Vector2Int lastActed = new(int.MinValue, int.MinValue);
    private string toast;
    private float toastUntil;
    private bool subscribed;

    // what the HUD shows this frame
    private string hudLine;

    private void Update()
    {
        hudLine = null;
        FarmManager fm = FarmManager.Instance;
        FarmVisuals vis = fm != null ? fm.GetComponent<FarmVisuals>() : null;

        if (fm != null && !subscribed) { fm.Feedback += ShowToast; subscribed = true; }

        if (fm == null || vis == null || InputManager.Instance == null || InventorySystem.Instance == null ||
            UICursorState.WantsPointer ||
            (PlayerController.Instance != null && PlayerController.Instance.IsSeated))
        {
            vis?.HideGhost();
            return;
        }

        ItemDefinition item = InventorySystem.Instance.SelectedItem;
        int hotbar = InventorySystem.Instance.SelectedHotbarIndex;
        InputManager input = InputManager.Instance;

        bool aimed = Aim(out RaycastHit hit, out bool aimedAtWater);
        Vector2Int tile = aimed ? FarmGrid.WorldToTile(hit.point) : default;
        FarmTileNet info = default;
        bool tilled = aimed && fm.TryGetTile(tile, out info);

        if (!input.PlaceHeld) lastActed = new Vector2Int(int.MinValue, int.MinValue);

        // LMB acts on press, and again while held each time the crosshair enters a
        // new tile — sweep across a field instead of clicking every square.
        bool act = aimed && (input.PlacePressed || (input.PlaceHeld && tile != lastActed));

        ToolBehaviour tool = item != null ? item.toolBehaviour : ToolBehaviour.None;

        if (tool == ToolBehaviour.Hoe)
        {
            if (!aimed || aimedAtWater) { vis.HideGhost(); }
            else if (tilled)
            {
                // Already soil: red ghost, RMB returns it to grass.
                vis.ShowGhost(tile, FarmVisuals.GhostKind.Highlight, false);
                hudLine = "RMB — remove soil";
                bool droneInWay = PlayerInteraction.Instance != null && PlayerInteraction.Instance.AimedDrone != null;
                if (input.RemovePressed && !droneInWay) fm.RequestUntill(tile, hotbar);
            }
            else
            {
                bool ok = FarmGrid.IsTillableGround(tile, out string why);
                vis.ShowGhost(tile, FarmVisuals.GhostKind.Soil, ok);
                hudLine = ok ? "LMB — till soil" : why;
                if (ok && act) { fm.RequestTill(tile, hotbar); lastActed = tile; }
            }
        }
        else if (item != null && item.IsSeed)
        {
            if (!aimed || aimedAtWater) vis.HideGhost();
            else
            {
                bool ok = tilled && !info.HasCrop;
                vis.ShowGhost(tile, ok ? FarmVisuals.GhostKind.Seed : FarmVisuals.GhostKind.Highlight,
                              ok, item.plantsCrop);
                hudLine = ok ? $"LMB — plant {item.plantsCrop.cropName}"
                        : !tilled ? "Till the ground with a hoe first"
                        : "Something is already growing here";
                if (ok && act) { fm.RequestPlant(tile, hotbar); lastActed = tile; }
            }
        }
        else if (tool == ToolBehaviour.WateringCan)
        {
            if (aimed && aimedAtWater)
            {
                vis.HideGhost();
                hudLine = "LMB — fill the watering can";
                if (input.PlacePressed) fm.RequestRefill(hit.point, hotbar);
            }
            else if (aimed && tilled)
            {
                vis.ShowGhost(tile, FarmVisuals.GhostKind.Highlight, fm.LocalCanCharges != 0);
                hudLine = fm.LocalCanCharges == 0 ? "The can is empty — aim at water to refill"
                                                   : "LMB — water";
                if (act) { fm.RequestWater(tile, hotbar); lastActed = tile; }
            }
            else vis.HideGhost();
        }
        else vis.HideGhost();

        // F harvests a ripe crop whatever you're holding.
        if (aimed && tilled && fm.IsRipe(tile))
        {
            hudLine ??= "F — harvest";
            if (input.InteractPressed &&
                (PlayerInteraction.Instance == null || PlayerInteraction.Instance.HoveredObject == null))
                fm.RequestHarvest(tile);
        }

        if (aimed && tilled) hudLine = Describe(info) + (hudLine != null ? "\n" + hudLine : "");
        if (tool == ToolBehaviour.WateringCan)
        {
            string can = fm.LocalCanCharges < 0 ? $"{item.wateringCanCapacity}/{item.wateringCanCapacity}"
                                                : $"{fm.LocalCanCharges}/{fm.LocalCanCapacity}";
            hudLine = $"Water {can}" + (hudLine != null ? "\n" + hudLine : "");
        }
    }

    private void OnDestroy()
    {
        if (subscribed && FarmManager.Instance != null) FarmManager.Instance.Feedback -= ShowToast;
    }

    private void ShowToast(string text)
    {
        toast = text;
        toastUntil = Time.time + 2.5f;
    }

    private static string Describe(FarmTileNet t)
    {
        string wet = t.wet ? "Wet" : "Dry";
        if (!t.HasCrop) return $"Tilled soil · {wet}";
        CropDefinition c = FarmManager.CropById(t.crop);
        if (c == null) return $"{t.crop} · {wet}";
        if (t.stage >= c.RipeStage) return $"{c.cropName} · Ripe!";
        return $"{c.cropName} · stage {t.stage + 1}/{c.stages} · {wet}" + (t.wet ? "" : " (needs water)");
    }

    /// <summary>
    /// Crosshair ray against the ground and water. Blocks stop it, so you can't
    /// till through a wall.
    /// </summary>
    private bool Aim(out RaycastHit hit, out bool water)
    {
        hit = default;
        water = false;
        Transform cam = PlayerCamera.Instance != null ? PlayerCamera.Instance.ActiveCameraTransform : null;
        if (cam == null && Camera.main != null) cam = Camera.main.transform;
        if (cam == null) return false;

        int mask = LayerMask.GetMask("Terrain", "Water", "Block");
        if (!Physics.Raycast(cam.position, cam.forward, out hit, reach, mask, QueryTriggerInteraction.Collide))
            return false;

        if (hit.collider.gameObject.layer == LayerMask.NameToLayer("Block")) return false;

        water = hit.collider.gameObject.layer == LayerMask.NameToLayer("Water") || FarmGrid.IsWaterAt(hit.point);
        return true;
    }

    // ── HUD ──────────────────────────────────────────────────────────────────
    private GUIStyle style;

    private void OnGUI()
    {
        bool showToast = toast != null && Time.time < toastUntil;
        if (hudLine == null && !showToast) return;

        style ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            wordWrap = true,
        };

        float w = 420f;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.5f + 26f;

        string text = hudLine ?? "";
        if (showToast) text = (text.Length > 0 ? text + "\n" : "") + toast;

        var r = new Rect(x, y, w, 90f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
        GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, style);
        style.normal.textColor = showToast && hudLine == null ? new Color(1f, 0.85f, 0.4f) : Color.white;
        GUI.Label(r, text, style);
    }
}
