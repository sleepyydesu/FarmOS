// Scripts/Blocks/Power/WindTurbineBlock.cs
//
// Free power day and night, but the wind comes and goes: some minutes it gives
// nearly nothing. The same wind blows over the whole world.
//
// It stands on one cell with a tower five cells above it.
using UnityEngine;

public class WindTurbineBlock : PowerBlock, IPowerSource
{
    [Tooltip("Watts in the strongest wind.")]
    [Min(0f)] public float peakWatts = 16f;

    public override int CellsAbove => 5;

    protected override void OnEnable() { base.OnEnable(); Headroom.Add(this); }
    protected override void OnDisable() { base.OnDisable(); Headroom.Remove(this); }

    /// <summary>Strength of the wind now, 0.1 to 1. Server clock; clients see it through PowerLink.level.</summary>
    public static float Wind01
    {
        get
        {
            float slow = Mathf.PerlinNoise(Time.time / 45f, 3.7f);
            float gust = Mathf.PerlinNoise(Time.time / 6f, 11.3f);
            return Mathf.Clamp(Mathf.InverseLerp(0.2f, 0.8f, slow) * 0.85f + (gust - 0.5f) * 0.4f + 0.05f, 0.1f, 1f);
        }
    }

    public float AvailableWatts => peakWatts * Wind01;
    public bool BurnsFuel => false;
    public override bool CanConnectTo(VehiclePart other) => other is BatteryBlock;
    public void Deliver(float watts, float dt) { }
    public float ShownLevel => Wind01;

    protected override float RotorSpeed => Power.level * 0.6f;
}
