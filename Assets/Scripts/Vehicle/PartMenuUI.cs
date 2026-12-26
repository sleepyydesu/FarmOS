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

    // In the order of FluidPortBlock.PortMode.
    private static readonly Stat[] ModeIcons = { Stat.Auto, Stat.Out, Stat.In, Stat.Closed };
    private static readonly string[] ModeTips =
    {
        "Auto: the fuller side fills the other", "Push: only sends fluid out", "Pull: only takes fluid in", "Closed",
    };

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
            default: p.Begin(); break;
        }
        p.End();
    }

    private static void Contents(PartMenuPanel p, FluidTankGroup g)
    {
        FluidDefinition f = g.Fluid;
        p.Bar(g.Fill01(), f != null && f.isFuel ? Stat.Fuel : Stat.Drop, $"{(f != null ? f.fluidName : "Empty")}  {g.Amount:0} / {g.Capacity:0}");
    }

    private static void AddSize(PartMenuPanel p, FluidTankGroup g) =>
        p.chips.Add(Stat.Tank, $"{g.size.x} x {g.size.y} x {g.size.z}", g.IsMerged ? $"Tank size, {g.members.Count} blocks joined" : "Tank size, one block");

    private static void Tank(PartMenuPanel p, FluidTankBlock block)
    {
        FluidTankGroup g = block.Tank;
        p.Begin();
        if (g == null) { p.chips.Add(Stat.Sleep, "", "Getting ready"); return; }

        AddSize(p, g);
        p.chips.Add(g.GlassCovered ? Stat.Shut : Stat.Eye, "Crouch + F",
                    g.GlassCovered ? "The panels are closed. Crouch and press F on the tank to open them."
                                   : "The panels are open. Crouch and press F on the tank to close them.");
        Contents(p, g);
        p.Action(Stat.Fill, "Fill", () => FluidManager.Instance?.RequestFill(block, g.Fluid != null ? g.Fluid : FluidManager.Instance.debugFillFluid), "Free for now");
        p.Action(Stat.Drain, "Drain", () => FluidManager.Instance?.RequestDrain(block));
    }

    private static void Port(PartMenuPanel p, FluidPortBlock port)
    {
        FluidTankGroup g = port.ServedTank;
        p.Begin();
        if (g != null) AddSize(p, g);
        else p.chips.Add(Stat.Warning, "", "Not on a tank", Tone.Bad, StatIcons.Of(Stat.Tank));

        if (port.Partner == null)
            p.chips.Add(Stat.Unplugged, "", "Not linked. Wire it to another valve with the Connector Tool and the vehicle docks by itself.", Tone.Warn, StatIcons.Of(Stat.Connector));
        else
            switch (FluidDock.StatusOf(port))
            {
                case FluidDock.Phase.Docked: p.chips.Add(Stat.Dock, "", "Docked, moving fluid", Tone.Good, StatIcons.Of(Stat.Check)); break;
                case FluidDock.Phase.Approaching: p.chips.Add(Stat.Dock, "...", "Lining up with the other valve"); break;
                case FluidDock.Phase.Blocked: p.chips.Add(Stat.Dock, "", "Blocked: park closer or clear the way", Tone.Bad, StatIcons.Of(Stat.Warning)); break;
                default: p.chips.Add(Stat.Dock, "Too far", "Linked, but the other valve is out of range", Tone.Warn, StatIcons.Of(Stat.Range)); break;
            }
        if (g != null) Contents(p, g);
        p.Choices(ModeIcons, ModeTips, (int)port.mode, i => FluidManager.Instance?.RequestSetPortMode(port, (FluidPortBlock.PortMode)i));
    }

    private static void Pump(PartMenuPanel p, FluidPumpBlock pump)
    {
        p.Begin();
        string says = pump.Status;
        if (!pump.running) p.chips.Add(Stat.Power, "Off", "Switched off");
        else if (says.StartsWith("pumping")) p.chips.Add(Stat.Drop, "", "Now " + says, Tone.Good, StatIcons.Of(Stat.Check));
        else if (says == "tank full") p.chips.Add(Stat.Tank, "", "The tank is full", Tone.Good, StatIcons.Of(Stat.Check));
        else if (says == "no tank") p.chips.Add(Stat.Tank, "", "No tank to pump into", Tone.Bad, StatIcons.Of(Stat.Cross));
        else if (says == "no source") p.chips.Add(Stat.Drop, "", "Nothing to pump within its reach", Tone.Bad, StatIcons.Of(Stat.Cross));
        else if (says != "no power") p.chips.Add(Stat.Sleep, "", "Nothing to do yet");   // no power: the network says so
        PowerChips.AddNetwork(p.chips, pump);
        p.chips.Add(Stat.Speed, $"{pump.pumpRate:0} / s", "How much it moves each second at full power");
        p.chips.Add(Stat.Range, $"{pump.reach:0} m", "How far it reaches for something to pump");
        p.Action(Stat.Power, pump.running ? "Turn off" : "Turn on", () => FluidManager.Instance?.RequestSetPumpRunning(pump, !pump.running));
    }

    private static void Power(PartMenuPanel p, PowerBlock block)
    {
        PowerLink link = block.Power;
        p.Begin();
        switch (block)
        {
            case SolarPanelBlock sun:
                Makes(p, sun.peakWatts * link.level, sun.peakWatts, "Power it can make in this light");
                p.Bar(link.level, link.level <= 0f ? Stat.Moon : Stat.Sun, $"{link.level * 100f:0}%");
                break;
            case WindTurbineBlock wind:
                Makes(p, wind.peakWatts * link.level, wind.peakWatts, "Power it can make in this wind");
                p.Bar(link.level, Stat.Wind, $"{link.level * 100f:0}%");
                break;
            case DieselGeneratorBlock gen:
                if (!link.on) p.chips.Add(Stat.Power, "Off", "Switched off");
                else if (link.level <= 0f) p.chips.Add(Stat.Warning, "", "Out of diesel. Pour in a Fuel Canister or wire a tank.", Tone.Bad, StatIcons.Of(Stat.Canister));
                else if (link.watts > 0.5f) Makes(p, link.watts, gen.peakWatts, "Power it is making now");
                else p.chips.Add(Stat.Sleep, "", "Ready. Nothing needs its power right now.");
                p.Bar(link.level, Stat.Fuel, $"{link.level * gen.fuelCapacity:0.#} / {gen.fuelCapacity:0} L");
                p.Action(Stat.Power, link.on ? "Turn off" : "Turn on", () => PowerManager.Instance?.RequestSetRunning(gen, !gen.Power.on));
                break;
            case LaptopChargerBlock charger:
                p.chips.Add(Stat.Range, $"{charger.range:0} m", "Stand this close to charge your laptop");
                bool charging = FarmOS.LaptopBattery.IsCharging && FarmOS.LaptopBattery.Percent < 100;
                if (charging) p.chips.Add(Stat.Charging, "", "Charging your laptop", Tone.Good, StatIcons.Of(Stat.Laptop));
                p.Bar(FarmOS.LaptopBattery.Level01, Stat.Laptop, $"{FarmOS.LaptopBattery.Percent}%");
                break;
        }
        PowerChips.AddNetwork(p.chips, block);
    }

    private static void Makes(PartMenuPanel p, float now, float most, string tip) =>
        p.chips.Add(Stat.Bolt, $"{now:0.#} / {most:0} W", tip, now > 0.05f ? Tone.Good : Tone.Warn);
}
