// Scripts/Vehicle/PartMenuUI.cs
//
// F-menu for vehicle parts (opened by PlayerInteraction):
//   • Engine, Suspension → PartSettingsPanel (a level slider)
//   • Fluid tank, valve, pump and the power blocks → PartMenuPanel
//
// Both are prefabs on the gameplay canvas; this decides which one opens, when it
// closes, and what the second one says. Changes go through the managers' requests.
// Lives on the BuildingSystem GameObject.
using UnityEngine;

public class PartMenuUI : MonoBehaviour
{
    public static PartMenuUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.target != null;

    private VehiclePart target;
    private int openedFrame;
    private bool usesSlider;

    private static readonly string[] PortModes = System.Enum.GetNames(typeof(FluidPortBlock.PortMode));

    void Awake() => Instance = this;

    public void Open(VehiclePart part)
    {
        if (part == null) return;
        target = part;
        openedFrame = Time.frameCount;
        usesSlider = PartSettingsPanel.Instance != null && PartSettingsPanel.Instance.Show(part);
        if (usesSlider || PartMenuPanel.Instance == null) return;

        PartMenuPanel.Instance.Show(NameOf(part), part.definition != null ? part.definition.icon : null);
        Fill();
    }

    /// <summary>Frame the menu last closed (see ContainerUI.LastClosedFrame).</summary>
    public static int LastClosedFrame { get; private set; } = -1;

    public void Close()
    {
        if (target != null) LastClosedFrame = Time.frameCount;
        if (usesSlider) PartSettingsPanel.Instance?.Hide();
        else PartMenuPanel.Instance?.Hide();
        usesSlider = false;
        target = null;
    }

    void Update()
    {
        if (target == null)
        {
            // The part was destroyed under an open menu.
            if (!ReferenceEquals(target, null)) Close();
            return;
        }

        if (Vector3.Distance(target.transform.position, CameraPos()) > 8f) { Close(); return; }

        // F or Esc closes (skip the frame it was opened on: same F press)
        bool interact = InputManager.Instance != null && InputManager.Instance.InteractPressed;
        bool escape = Time.frameCount != openedFrame && UIEscape.TryConsume();
        if (Time.frameCount != openedFrame && (interact || escape)) { Close(); return; }

        if (!usesSlider && PartMenuPanel.Instance != null && Time.frameCount % 6 == 0) Fill();
    }

    static Vector3 CameraPos()
    {
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    public static string NameOf(BaseBlock block) =>
        block.definition != null && !string.IsNullOrEmpty(block.definition.itemName)
            ? block.definition.itemName : block.name.Replace("(Clone)", "");

    // ── What the board says ───────────────────────────────────────────────────

    private void Fill()
    {
        PartMenuPanel p = PartMenuPanel.Instance;
        switch (target)
        {
            // A valve IS a tank block, so it has to be matched first.
            case FluidPortBlock port: Port(p, port); break;
            case FluidTankBlock tank: Tank(p, tank); break;
            case FluidPumpBlock pump: Pump(p, pump); break;
            case PowerBlock power: Power(p, power); break;
            default: p.Begin(""); break;
        }
        p.End();
    }

    private static string Size(FluidTankGroup g) => $"{g.size.x} x {g.size.y} x {g.size.z}";

    private static void Contents(PartMenuPanel p, FluidTankGroup g)
    {
        FluidDefinition f = g.Fluid;
        p.Bar(g.Fill01(), f != null ? $"{f.fluidName}  {g.Amount:0} / {g.Capacity:0}" : $"Empty  0 / {g.Capacity:0}");
    }

    private static void Tank(PartMenuPanel p, FluidTankBlock block)
    {
        FluidTankGroup g = block.Tank;
        if (g == null) { p.Begin("Getting ready…"); return; }

        p.Begin(g.IsMerged ? $"{Size(g)}, {g.members.Count} blocks joined" : "One block",
                g.GlassCovered ? "The panels are closed. Crouch and press F on the tank to open them."
                               : "The panels are open. Crouch and press F on the tank to close them.");
        Contents(p, g);
        p.Action("Fill (free for now)", () => FluidManager.Instance?.RequestFill(block, g.Fluid != null ? g.Fluid : FluidManager.Instance.debugFillFluid));
        p.Action("Drain", () => FluidManager.Instance?.RequestDrain(block));
    }

    private static void Port(PartMenuPanel p, FluidPortBlock port)
    {
        FluidTankGroup g = port.ServedTank;
        FluidPortBlock partner = port.Partner;
        string dock = partner == null
            ? "Not linked. Wire it to another valve with the Connector Tool and the vehicle docks by itself."
            : FluidDock.StatusOf(port) switch
            {
                FluidDock.Phase.Docked => "Docked, moving fluid",
                FluidDock.Phase.Approaching => "Lining up…",
                FluidDock.Phase.Blocked => "Blocked: park closer or clear the way",
                _ => "Linked, but out of range",
            };
        p.Begin(g != null ? $"On a {Size(g)} tank" : "Not on a tank", dock);
        if (g != null) Contents(p, g);
        p.Choices("Flow", PortModes, (int)port.mode, i => FluidManager.Instance?.RequestSetPortMode(port, (FluidPortBlock.PortMode)i));
    }

    private static void Pump(PartMenuPanel p, FluidPumpBlock pump)
    {
        p.Begin($"{pump.Status}\nMoves {pump.pumpRate:0} a second, reaches {pump.reach:0} m", NetworkLine(pump));
        p.Action(pump.running ? "Turn off" : "Turn on", () => FluidManager.Instance?.RequestSetPumpRunning(pump, !pump.running));
    }

    private static void Power(PartMenuPanel p, PowerBlock block)
    {
        PowerLink link = block.Power;
        string wires = NetworkLine(block);
        switch (block)
        {
            case SolarPanelBlock sun:
                p.Begin(link.level <= 0f ? "It's night, so there is no sun." : $"Can give {sun.peakWatts * link.level:0.#} of {sun.peakWatts:0} W", wires);
                p.Bar(link.level, $"Sun {link.level * 100f:0}%");
                break;
            case WindTurbineBlock wind:
                p.Begin($"Can give {wind.peakWatts * link.level:0.#} of {wind.peakWatts:0} W", wires);
                p.Bar(link.level, $"Wind {link.level * 100f:0}%");
                break;
            case DieselGeneratorBlock gen:
                p.Begin(!link.on ? "Switched off"
                      : link.level <= 0f ? "Out of diesel. Pour in a Fuel Canister or wire a tank."
                      : link.watts > 0.5f ? $"Running, giving {link.watts:0} of {gen.peakWatts:0} W"
                      : "Ready, nothing needs it", wires);
                p.Bar(link.level, $"Diesel {link.level * gen.fuelCapacity:0.#} / {gen.fuelCapacity:0} L");
                p.Action(link.on ? "Turn off" : "Turn on", () => PowerManager.Instance?.RequestSetRunning(gen, !gen.Power.on));
                break;
            case LaptopChargerBlock charger:
                p.Begin(link.level <= 0.01f ? "No power" : $"Stand within {charger.range:0} m to charge your laptop", wires);
                bool charging = FarmOS.LaptopBattery.IsCharging && FarmOS.LaptopBattery.Percent < 100;
                p.Bar(FarmOS.LaptopBattery.Level01, $"Your laptop {FarmOS.LaptopBattery.Percent}%" + (charging ? ", charging" : ""));
                break;
            default:
                p.Begin("", wires);
                break;
        }
    }

    /// <summary>One line about the network a block is on.</summary>
    public static string NetworkLine(IPowerNode node)
    {
        PowerLink p = node.Power;
        bool wired = node is VehiclePart v && v.connections.Exists(c => c is IPowerNode);
        if (!wired) return "Not wired to anything. Use the Connector Tool.";
        string s = $"Network: up to {p.netSupply:0} W made, {p.netDemand:0} W needed";
        if (node is IPowerUser user && user.Speed() < 0.99f)
            s += user.Speed() <= 0.01f ? "\nNo power" : $"\nLow power: running at {user.Speed() * 100f:0}%";
        return s;
    }
}
