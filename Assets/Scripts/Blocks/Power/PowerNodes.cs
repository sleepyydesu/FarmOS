// Scripts/Blocks/Power/PowerNodes.cs
//
// What a block has to be to sit on the power network. Three jobs:
//
//   SOURCE  makes power          solar panel, wind turbine, diesel generator
//   USER    needs power          pump, drone pod, laptop charger
//   STORE   keeps it for later   battery
//
// Wired with the Connector tool, inside one build like every other wire. A
// source only takes a wire to a BATTERY; machines wire to a battery or to each
// other. Everything joined by wires is one network (PowerManager works it out
// and shares the power): panel → battery → pump → pod.
//
// Power is in watts, energy in watt-seconds. One cell holds
// CellStore.EnergyPerCell of it.
using UnityEngine;

/// <summary>
/// What everyone knows about a block on the network. The server fills it in and
/// PowerManager mirrors it to every client, for the windows and the moving parts.
/// </summary>
public sealed class PowerLink
{
    /// <summary>
    /// User: how much of the power it needs it is getting (0..1).
    /// Solar and wind: how strong the sun or wind is. Generator: how full its tank is.
    /// Battery: how full it is.
    /// </summary>
    public float level;
    /// <summary>Watts it makes or uses right now. A battery: positive giving, negative charging.</summary>
    public float watts;
    /// <summary>The whole network: watts the sources can make and watts the machines want.</summary>
    public float netSupply, netDemand;
    /// <summary>Generator: switched on.</summary>
    public bool on = true;
}

public interface IPowerNode
{
    PowerLink Power { get; }
}

public interface IPowerSource : IPowerNode
{
    /// <summary>Server: watts it could give right now.</summary>
    float AvailableWatts { get; }
    /// <summary>True for sources that burn something: used only for what the free ones can't cover.</summary>
    bool BurnsFuel { get; }
    /// <summary>Server: this many watts were taken for <paramref name="dt"/> seconds.</summary>
    void Deliver(float watts, float dt);
    /// <summary>Server: what to show as PowerLink.level.</summary>
    float ShownLevel { get; }
}

public interface IPowerUser : IPowerNode
{
    /// <summary>Server: watts it needs right now. 0 while it has nothing to do.</summary>
    float WantedWatts { get; }
}

public static class PowerUse
{
    /// <summary>
    /// How fast this machine runs, 0..1. A network that is short slows every
    /// machine on it by the same amount. 1 when the machinesNeedPower rule is off.
    /// </summary>
    public static float Speed(this IPowerUser user) =>
        GameRules.Bool(GameRules.MachinesNeedPower) ? Mathf.Clamp01(user.Power.level) : 1f;
}
