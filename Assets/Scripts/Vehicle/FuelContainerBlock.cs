// Scripts/Vehicle/FuelContainerBlock.cs
//
// Holds fuel that connected engines drain. Server-authoritative: only the
// server mutates fuel (engines only run on the server). Starts full for now —
// refuelling/crafting hookup comes later.
using UnityEngine;

public class FuelContainerBlock : VehiclePart
{
    [Header("Fuel")]
    [Min(1f)]  public float capacity = 100f;
    [Min(0f)]  public float fuel = 100f;

    public float Fuel01 => capacity > 0f ? fuel / capacity : 0f;

    /// <summary>Server-only. Drains up to <paramref name="amount"/>, returns how much was taken.</summary>
    public float TakeFuel(float amount)
    {
        float taken = Mathf.Min(fuel, Mathf.Max(0f, amount));
        fuel -= taken;
        return taken;
    }

    public void AddFuel(float amount) =>
        fuel = Mathf.Clamp(fuel + amount, 0f, capacity);

    /// <summary>Client-side mirror update (via VehicleManager broadcast) for UI display.</summary>
    public void SetFuelClient(float value) => fuel = Mathf.Clamp(value, 0f, capacity);

    // Fuel containers only connect to engines (and engines validate the reverse).
    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) && other is EngineBlock;

    // ── Server → client fuel display sync (occasional, placeholder) ──────────
    private float lastBroadcast = float.MinValue;
    private float nextBroadcastTime;

    void FixedUpdate()
    {
        if (!IsServer || VehicleManager.Instance == null) return;
        if (Time.time < nextBroadcastTime) return;
        if (Mathf.Abs(fuel - lastBroadcast) < capacity * 0.01f) return;

        nextBroadcastTime = Time.time + 1f;
        lastBroadcast = fuel;
        VehicleManager.Instance.ServerBroadcastFuel(this);
    }
}
