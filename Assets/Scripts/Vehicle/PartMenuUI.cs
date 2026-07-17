// Scripts/Vehicle/PartMenuUI.cs
//
// Placeholder F-menu for vehicle parts (opened by PlayerInteraction):
//   • Engine        → power level 1–5
//   • Fuel container → fuel bar + Refill button
//
// Uses OnGUI as a stand-in until real UI exists. All changes go through
// VehicleManager ServerRpcs. Lives on the BuildingSystem GameObject (added by
// the FarmOS ▸ Vehicles ▸ Setup Vehicle System menu).
using UnityEngine;

public class PartMenuUI : MonoBehaviour
{
    public static PartMenuUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.target != null;

    private VehiclePart target;
    private int openedFrame;

    void Awake() => Instance = this;

    public void Open(VehiclePart part)
    {
        if (part == null) return;
        target = part;
        openedFrame = Time.frameCount;
    }

    public void Close() => target = null;

    void Update()
    {
        if (target == null) return;

        // part destroyed or player walked away
        if (target == null || Vector3.Distance(
                target.transform.position, CameraPos()) > 8f)
        {
            Close();
            return;
        }

        // F or Esc closes (skip the frame it was opened on — same F press)
        bool interact = InputManager.Instance != null && InputManager.Instance.InteractPressed;
        bool escape = UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame == true;
        if (Time.frameCount != openedFrame && (interact || escape))
            Close();
    }

    static Vector3 CameraPos()
    {
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    // ── Placeholder IMGUI window ──────────────────────────────────────────────

    void OnGUI()
    {
        if (target == null) return;

        const int w = 280, h = 150;
        Rect rect = new((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.Box(rect, GUIContent.none);

        GUILayout.BeginArea(new Rect(rect.x + 12, rect.y + 10, w - 24, h - 20));

        switch (target)
        {
            case EngineBlock engine: DrawEngine(engine); break;
            case FuelContainerBlock fc: DrawFuel(fc); break;
            default:
                GUILayout.Label(target.name);
                break;
        }

        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Close (F)")) Close();
        GUILayout.EndArea();
    }

    void DrawEngine(EngineBlock engine)
    {
        GUILayout.Label("<b>Engine</b>  —  power level", RichLabel());
        GUILayout.Space(4);

        GUILayout.BeginHorizontal();
        for (int lvl = EngineBlock.MinPowerLevel; lvl <= EngineBlock.MaxPowerLevel; lvl++)
        {
            bool current = engine.powerLevel == lvl;
            GUI.enabled = !current;
            if (GUILayout.Button(current ? $"[{lvl}]" : lvl.ToString(), GUILayout.Height(28)))
                VehicleManager.Instance?.RequestSetEnginePower(engine, lvl);
            GUI.enabled = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(4);
        GUILayout.Label($"Power ×{engine.PowerMultiplier:0.00}" +
                        (engine.HasFuel ? "" : "   —   NO FUEL"));
    }

    void DrawFuel(FuelContainerBlock fc)
    {
        GUILayout.Label("<b>Fuel Container</b>", RichLabel());
        GUILayout.Space(4);
        GUILayout.Label($"Fuel: {fc.fuel:0} / {fc.capacity:0}");

        // crude bar
        Rect bar = GUILayoutUtility.GetRect(0, 14, GUILayout.ExpandWidth(true));
        GUI.Box(bar, GUIContent.none);
        Rect fill = new(bar.x + 1, bar.y + 1, (bar.width - 2) * fc.Fuel01, bar.height - 2);
        GUI.color = Color.Lerp(Color.red, Color.green, fc.Fuel01);
        GUI.DrawTexture(fill, Texture2D.whiteTexture);
        GUI.color = Color.white;

        GUILayout.Space(6);
        if (GUILayout.Button("Refill (free for now)", GUILayout.Height(26)))
            VehicleManager.Instance?.RequestRefillFuel(fc);
    }

    static GUIStyle RichLabel()
    {
        var style = new GUIStyle(GUI.skin.label) { richText = true };
        return style;
    }
}
