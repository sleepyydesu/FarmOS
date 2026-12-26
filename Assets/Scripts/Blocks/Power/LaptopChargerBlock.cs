// Scripts/Blocks/Power/LaptopChargerBlock.cs
//
// Charges the laptop of anyone standing near it, as long as its network has
// power. The laptop's charge lives on the player's own machine, so the client
// says "I'm charging here" every second and the server adds the watts.
using System.Collections.Generic;
using FishNet.Connection;
using UnityEngine;

public class LaptopChargerBlock : PowerBlock, IPowerUser
{
    [Tooltip("Metres from the charger a laptop still charges.")]
    [Min(1f)] public float range = 5f;
    [Tooltip("Watts per laptop.")]
    [Min(1f)] public float wattsPerLaptop = 10f;

    private readonly Dictionary<int, float> laptops = new();   // server: client id → until when
    private static readonly List<int> gone = new();
    private float nextAsk;

    public float WantedWatts
    {
        get
        {
            gone.Clear();
            foreach (var kv in laptops) if (Time.time > kv.Value) gone.Add(kv.Key);
            foreach (int id in gone) laptops.Remove(id);
            return laptops.Count * wattsPerLaptop;
        }
    }

    /// <summary>Server: a player near this charger has a laptop that isn't full.</summary>
    public void NoteLaptop(NetworkConnection conn, Vector3 playerPos)
    {
        if (Vector3.Distance(playerPos, transform.position) > range + 2f) return;
        laptops[conn != null ? conn.ClientId : -1] = Time.time + 2.5f;
    }

    protected override void Update()
    {
        base.Update();

        PlayerController me = PlayerController.Instance;
        if (construct == null && transform.parent == null) return;   // a build preview
        if (me == null || (me.transform.position - transform.position).sqrMagnitude > range * range) return;

        if (this.Speed() > 0.01f) FarmOS.LaptopBattery.OfferCharge(this.Speed());
        if (FarmOS.LaptopBattery.Level01 < 1f && Time.unscaledTime >= nextAsk)
        {
            nextAsk = Time.unscaledTime + 1f;
            PowerManager.Instance?.RequestLaptopCharge(this);
        }
    }

    protected override Color LampColor => Power.level <= 0.01f ? Red : Power.watts > 0.5f ? Green : new Color(0.2f, 0.6f, 1f);
}
