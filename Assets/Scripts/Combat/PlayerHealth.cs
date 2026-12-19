// Scripts/Combat/PlayerHealth.cs
//
// Health for one player. Lives on the Player prefab, server-authoritative.
//
//   • Bots call ServerDamage. Creative players can't be hurt.
//   • A few seconds after the last hit, health comes back on its own.
//   • At 0 the player is knocked out, then wakes up at the world's spawn point
//     with full health. Nothing is dropped.
//
// Not saved: loading a world always starts at full health.
using System.Collections;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class PlayerHealth : NetworkBehaviour
{
    public static PlayerHealth Local { get; private set; }

    /// <summary>Every player in the world (the bots look for targets here).</summary>
    public static readonly List<PlayerHealth> All = new();

    /// <summary>True while the local player is knocked out: no moving, no tools.</summary>
    public static bool LocalKnockedOut => Local != null && Local.IsKnockedOut;

    [Min(1f)] public float maxHealth = 100f;
    [Tooltip("Seconds without being hit before health starts coming back.")]
    [Min(0f)] public float regenDelay = 8f;
    [Min(0f)] public float regenPerSecond = 6f;
    [Min(0f)] public float respawnDelay = 3.5f;
    [Tooltip("Seconds bots ignore you after waking up, so a farm at the spawn point isn't a trap.")]
    [Min(0f)] public float wakeUpGrace = 8f;

    private readonly SyncVar<float> health = new(100f);
    private float lastHitTime = -999f;
    private float graceUntil = -1f;
    private Vector3 spawnPoint;

    public float Health => health.Value;
    public float Health01 => Mathf.Clamp01(health.Value / Mathf.Max(1f, maxHealth));
    public bool IsKnockedOut => health.Value <= 0f;

    /// <summary>Raised on the owning client when a hit lands (for the red flash).</summary>
    public event System.Action<float> Hurt;

    private void OnEnable()  { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    public override void OnStartServer() => health.Value = maxHealth;

    public override void OnStartClient()
    {
        if (!IsOwner) return;
        Local = this;
        spawnPoint = transform.position;
    }

    public override void OnStopClient()
    {
        if (Local == this) Local = null;
    }

    private void Update()
    {
        if (!IsServerInitialized || IsKnockedOut || health.Value >= maxHealth) return;
        if (!GameRules.Bool(GameRules.NaturalRegeneration)) return;
        if (Time.time - lastHitTime < regenDelay) return;
        health.Value = Mathf.Min(maxHealth, health.Value + regenPerSecond * Time.deltaTime);
    }

    /// <summary>A bot may go for this player: awake, not just back on their feet, not in creative.</summary>
    public bool IsTargetable => !IsKnockedOut && Time.time >= graceUntil &&
        !(CreativeMode.Instance != null && CreativeMode.Instance.IsCreative(Owner));

    [Server]
    public void ServerDamage(float amount)
    {
        if (amount <= 0f || !IsTargetable) return;

        lastHitTime = Time.time;
        health.Value = Mathf.Max(0f, health.Value - amount);
        TargetHurt(Owner, amount);

        if (health.Value <= 0f) StartCoroutine(KnockOut());
    }

    /// <summary>Server: back to full health (the heal command).</summary>
    [Server]
    public void ServerHealFull()
    {
        if (IsKnockedOut) return;   // already on the way back to full
        health.Value = maxHealth;
    }

    /// <summary>Server: knock the player out regardless of creative (the kill command).</summary>
    [Server]
    public void ServerKnockOut()
    {
        if (IsKnockedOut) return;
        health.Value = 0f;
        StartCoroutine(KnockOut());
    }

    private IEnumerator KnockOut()
    {
        yield return new WaitForSeconds(respawnDelay);

        // Out of any driver seat first: a seated player is glued to the vehicle
        // and the move to the spawn point would be undone the same frame.
        foreach (VehiclePart part in VehiclePart.All.ToArray())
            if (part is DriverSeatBlock seat && seat.Occupant == NetworkObject)
                VehicleManager.Instance?.ServerForceExit(seat);

        graceUntil = Time.time + wakeUpGrace;
        TargetRespawn(Owner);
        yield return new WaitForSeconds(0.3f);   // let the position reach us before bots can see them again
        health.Value = maxHealth;
    }

    [TargetRpc]
    private void TargetHurt(NetworkConnection conn, float amount) => Hurt?.Invoke(amount);

    [TargetRpc]
    private void TargetRespawn(NetworkConnection conn) => StartCoroutine(MoveToSpawn());

    private IEnumerator MoveToSpawn()
    {
        PlayerController pc = GetComponent<PlayerController>();
        float giveUp = Time.time + 2f;
        while (pc.IsSeated && Time.time < giveUp) yield return null;

        float ground = FarmGrid.GroundHeight(spawnPoint.x, spawnPoint.z);
        pc.Teleport(new Vector3(spawnPoint.x, ground + 2f, spawnPoint.z), transform.eulerAngles.y);
    }
}
