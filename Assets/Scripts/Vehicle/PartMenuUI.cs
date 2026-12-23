// Scripts/Vehicle/PartMenuUI.cs
//
// F-menu for vehicle parts (opened by PlayerInteraction):
//   • Engine, Suspension → PartSettingsPanel (a real UI prefab with a level slider)
//   • Fluid tank  → contents, size of the merged box, glass toggle, fill/drain
//   • Fluid port  → flow mode, what it is bolted to, dock status
//   • Fluid pump  → on/off and what it is currently drawing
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
    private bool usesPanel;

    void Awake() => Instance = this;

    public void Open(VehiclePart part)
    {
        if (part == null) return;
        target = part;
        openedFrame = Time.frameCount;
        usesPanel = PartSettingsPanel.Instance != null && PartSettingsPanel.Instance.Show(part);
    }

    /// <summary>Frame the menu last closed (see ContainerUI.LastClosedFrame).</summary>
    public static int LastClosedFrame { get; private set; } = -1;

    public void Close()
    {
        if (target != null) LastClosedFrame = Time.frameCount;
        if (usesPanel) PartSettingsPanel.Instance?.Hide();
        usesPanel = false;
        target = null;
    }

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
        bool escape = Time.frameCount != openedFrame && UIEscape.TryConsume();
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
        if (target == null || usesPanel) return;

        int w = 340;
        int h = target switch
        {
            EngineBlock => 210,
            FluidPortBlock => 300,
            FluidTankBlock => 250,
            FluidPumpBlock => 200,
            DieselGeneratorBlock => 230,
            PowerBlock => 180,
            _ => 140,
        };
        Rect rect = new((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.Box(rect, GUIContent.none);

        GUILayout.BeginArea(new Rect(rect.x + 12, rect.y + 10, w - 24, h - 20));

        switch (target)
        {
            // FluidPortBlock derives from FluidTankBlock, so it has to be
            // matched FIRST — a type switch takes the first arm that fits, and
            // the tank arm fits a port perfectly well.
            case EngineBlock engine: DrawEngine(engine); break;
            case FluidPortBlock port: DrawPort(port); break;
            case FluidTankBlock tank: DrawTank(tank); break;
            case FluidPumpBlock pump: DrawPump(pump); break;
            case PowerBlock power: DrawPower(power); break;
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
        GUILayout.Label("<b>Engine</b>  —  power level  (0 = off)", RichLabel());
        GUILayout.Space(4);

        GUILayout.BeginHorizontal();
        for (int lvl = EngineBlock.MinPowerLevel; lvl <= EngineBlock.MaxPowerLevel; lvl++)
        {
            bool current = engine.powerLevel == lvl;
            string label = lvl == 0 ? "OFF" : lvl.ToString();
            GUI.enabled = !current;
            if (GUILayout.Button(current ? $"[{label}]" : label, GUILayout.Height(28)))
                VehicleManager.Instance?.RequestSetEnginePower(engine, lvl);
            GUI.enabled = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(4);
        GUILayout.Label(engine.IsOff
            ? "<b>OFF</b>"
            : $"Power x{engine.PowerMultiplier:0.00}" +
              (engine.HasDriverSeat ? "   —   driven by seat" : "   —   free-running (bearings)") +
              (engine.HasFuel ? "" : "   —   NO FUEL"), RichLabel());

        GUILayout.Space(6);
        GUILayout.Label($"Burning: {engine.CurrentFuelName}");
        GUILayout.Label($"Onboard reserve: {engine.internalFuel:0.0} / {engine.internalFuelCapacity:0}");
        DrawBar(engine.InternalFuel01);

        GUILayout.Space(4);
        if (GUILayout.Button("Refill engine (free for now)", GUILayout.Height(24)))
            VehicleManager.Instance?.RequestRefillEngine(engine);
    }

    /// <summary>Crude red-to-green fill bar.</summary>
    static void DrawBar(float fill01)
    {
        Rect bar = GUILayoutUtility.GetRect(0, 14, GUILayout.ExpandWidth(true));
        GUI.Box(bar, GUIContent.none);
        Rect fill = new(bar.x + 1, bar.y + 1, (bar.width - 2) * Mathf.Clamp01(fill01), bar.height - 2);
        GUI.color = Color.Lerp(Color.red, Color.green, Mathf.Clamp01(fill01));
        GUI.DrawTexture(fill, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    // ── Fluid tank ────────────────────────────────────────────────────────────

    void DrawTank(FluidTankBlock block)
    {
        FluidTankGroup g = block.Tank;
        if (g == null) { GUILayout.Label("Tank (not resolved yet)"); return; }

        GUILayout.Label($"<b>Fluid Tank</b>  —  {g.size.x}x{g.size.y}x{g.size.z}" +
                        (g.IsMerged ? $"  ({g.members.Count} blocks merged)" : ""), RichLabel());
        GUILayout.Space(4);

        FluidDefinition f = g.Fluid;
        GUILayout.Label(f != null
            ? $"{f.fluidName}: {g.Amount:0} / {g.Capacity:0}"
            : $"Empty  —  capacity {g.Capacity:0}");
        DrawBar(g.Fill01());

        GUILayout.Space(6);
        GUILayout.Label(g.GlassCovered
            ? "Panels <b>closed</b>  —  crouch + F on the tank to open"
            : "Panels <b>open</b>  —  crouch + F on the tank to close", RichLabel());

        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Fill (free for now)", GUILayout.Height(26)))
            FluidManager.Instance?.RequestFill(block, f != null ? f : FluidManager.Instance.debugFillFluid);
        if (GUILayout.Button("Drain", GUILayout.Height(26)))
            FluidManager.Instance?.RequestDrain(block);
        GUILayout.EndHorizontal();
    }

    // ── Fluid port ────────────────────────────────────────────────────────────

    void DrawPort(FluidPortBlock port)
    {
        GUILayout.Label("<b>Fluid Valve</b>", RichLabel());
        GUILayout.Space(4);

        // A port IS a tank block, so it always has a tank: the merged box it is
        // part of. There is no "which tank does this serve" to get wrong.
        FluidTankGroup g = port.ServedTank;
        if (g != null)
        {
            FluidDefinition f = g.Fluid;
            GUILayout.Label($"Tank {g.size.x}x{g.size.y}x{g.size.z}  —  " +
                            (f != null ? $"{f.fluidName} {g.Amount:0} / {g.Capacity:0}"
                                       : $"empty, capacity {g.Capacity:0}"));
            DrawBar(g.Fill01());
        }

        GUILayout.Space(6);
        GUILayout.Label("Flow");
        GUILayout.BeginHorizontal();
        foreach (FluidPortBlock.PortMode m in System.Enum.GetValues(typeof(FluidPortBlock.PortMode)))
        {
            bool current = port.mode == m;
            GUI.enabled = !current;
            if (GUILayout.Button(current ? $"[{m}]" : m.ToString(), GUILayout.Height(24)))
                FluidManager.Instance?.RequestSetPortMode(port, m);
            GUI.enabled = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(4);
        FluidPortBlock partner = port.Partner;
        if (partner == null)
        {
            GUILayout.Label("Not linked. Wire it to another valve with the Connector tool " +
                            "and the vehicle will dock itself.");
        }
        else
        {
            FluidDock.Phase? phase = FluidDock.StatusOf(port);
            GUILayout.Label(phase switch
            {
                FluidDock.Phase.Docked => "<b>Docked</b> — transferring",
                FluidDock.Phase.Approaching => "Lining up…",
                FluidDock.Phase.Blocked => "<b>Blocked</b> — park closer or clear the way",
                _ => "Linked, out of range",
            }, RichLabel());
        }
    }

    // ── Fluid pump ────────────────────────────────────────────────────────────

    void DrawPump(FluidPumpBlock pump)
    {
        GUILayout.Label("<b>Vacuum Pump</b>", RichLabel());
        GUILayout.Space(4);
        GUILayout.Label($"Status: {pump.Status}");
        GUILayout.Label($"Rate: {pump.pumpRate:0}/s   Reach: {pump.reach:0}m");
        DrawNetwork(pump);

        GUILayout.Space(6);
        if (GUILayout.Button(pump.running ? "Turn off" : "Turn on", GUILayout.Height(26)))
            FluidManager.Instance?.RequestSetPumpRunning(pump, !pump.running);
    }

    // ── Power blocks ──────────────────────────────────────────────────────────

    void DrawPower(PowerBlock block)
    {
        string name = block.definition != null ? block.definition.itemName : block.name.Replace("(Clone)", "");
        GUILayout.Label($"<b>{name}</b>", RichLabel());
        GUILayout.Space(4);
        PowerLink p = block.Power;

        switch (block)
        {
            case SolarPanelBlock sun:
                GUILayout.Label(p.level <= 0f ? "Night: no sun" : $"Sun: {p.level * 100f:0}%   can give {sun.peakWatts * p.level:0.#} W");
                break;
            case WindTurbineBlock wind:
                GUILayout.Label($"Wind: {p.level * 100f:0}%   can give {wind.peakWatts * p.level:0.#} W");
                break;
            case DieselGeneratorBlock gen:
                GUILayout.Label(!p.on ? "Switched off" : p.level <= 0f ? "Out of diesel: pour in a Fuel Canister or wire a tank"
                              : p.watts > 0.5f ? $"Running, giving {p.watts:0} of {gen.peakWatts:0} W" : "Ready, nothing needs it");
                GUILayout.Label($"Diesel: {p.level * gen.fuelCapacity:0.#} / {gen.fuelCapacity:0} L");
                DrawBar(p.level);
                GUILayout.Space(4);
                if (GUILayout.Button(p.on ? "Turn off" : "Turn on", GUILayout.Height(26)))
                    PowerManager.Instance?.RequestSetRunning(gen, !p.on);
                break;
            case LaptopChargerBlock charger:
                GUILayout.Label(p.level <= 0.01f ? "No power" : $"Stand within {charger.range:0} m to charge your laptop");
                GUILayout.Label($"Your laptop: {FarmOS.LaptopBattery.Percent}%" + (FarmOS.LaptopBattery.IsCharging && FarmOS.LaptopBattery.Percent < 100 ? "  (charging)" : ""));
                break;
        }
        DrawNetwork(block);
    }

    static void DrawNetwork(IPowerNode node) => GUILayout.Label(NetworkLine(node));

    /// <summary>One line about the network a block is on.</summary>
    public static string NetworkLine(IPowerNode node)
    {
        PowerLink p = node.Power;
        bool wired = node is VehiclePart v && v.connections.Exists(c => c is IPowerNode);
        if (!wired) return "Not wired to anything (use the Connector tool)";
        string s = $"Network: making up to {p.netSupply:0} W, machines need {p.netDemand:0} W";
        if (node is IPowerUser user && user.Speed() < 0.99f)
            s += user.Speed() <= 0.01f ? "\nNO POWER" : $"\nLow power: running at {user.Speed() * 100f:0}%";
        return s;
    }

    static GUIStyle RichLabel()
    {
        var style = new GUIStyle(GUI.skin.label) { richText = true };
        return style;
    }
}
