// Scripts/Blocks/Power/SolarPanelBlock.cs
//
// Free power from sunrise to sunset, most at noon, nothing at night.
using UnityEngine;

public class SolarPanelBlock : PowerBlock, IPowerSource
{
    [Tooltip("Watts at noon.")]
    [Min(0f)] public float peakWatts = 20f;

    /// <summary>0 at night, 1 at noon. Climbs quickly after sunrise, so a panel is useful for most of the day.</summary>
    public static float Sun01
    {
        get
        {
            DayNightCycle day = DayNightCycle.Instance;
            if (day == null) return 1f;
            float height = Mathf.Sin((day.timeOfDay - 0.25f) * 2f * Mathf.PI);
            return height <= 0f ? 0f : Mathf.Pow(height, 0.6f);
        }
    }

    public float AvailableWatts => peakWatts * Sun01;
    public bool BurnsFuel => false;
    public override bool CanConnectTo(VehiclePart other) => other is BatteryBlock;
    public void Deliver(float watts, float dt) { }
    public float ShownLevel => Sun01;
}
