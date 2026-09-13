// Scripts/World/OilDeposit.cs
//
// A finite pocket of crude a pump can draw from. Same IFluidSource contract as
// WaterSource — the pump does not know or care which it found.
//
// Crude is the input to refining: FluidDefinition.refinesInto is what turns it
// into diesel later, and nothing here needs to change when that lands.
using UnityEngine;

public class OilDeposit : MonoBehaviour, IFluidSource
{
    [Header("Deposit Settings")]
    [Tooltip("The fluid this deposit yields. Set to your Oil asset.")]
    public FluidDefinition fluid;

    [Tooltip("Total units in this deposit.")]
    public float totalOilAmount = 5000f;
    public float currentOilAmount;

    [Tooltip("Hard cap on units per second drawn from THIS deposit, however many pumps are on it.")]
    [Min(1f)] public float maxDrawPerSecond = 20f;

    [Tooltip("How far a pump may be and still reach this deposit.")]
    [Min(1f)] public float reachRadius = 6f;

    [Header("Danger Zone")]
    [Tooltip("Radius of rough terrain generated around the deposit.")]
    public float badTerrainRadius = 30f;

    private bool announcedEmpty;
    private float budget;
    private float lastBudgetTime;

    void Awake() => currentOilAmount = totalOilAmount;

    // ── IFluidSource ──────────────────────────────────────────────────────────

    public FluidDefinition SourceFluid => fluid;
    public bool IsDepleted => currentOilAmount <= 0.0001f;
    public float ReachRadius => reachRadius;
    public Vector3 SourcePosition => transform.position;

    public float DrawFluid(float amount)
    {
        if (amount <= 0f || fluid == null || IsDepleted) return 0f;

        float now = Time.time;
        float dt = Mathf.Clamp(now - lastBudgetTime, 0f, 1f);
        lastBudgetTime = now;
        budget = Mathf.Min(maxDrawPerSecond, budget + maxDrawPerSecond * dt);

        float taken = Mathf.Min(amount, budget, currentOilAmount);
        if (taken <= 0.0001f) return 0f;

        budget -= taken;
        currentOilAmount -= taken;

        if (IsDepleted && !announcedEmpty)
        {
            announcedEmpty = true;
            currentOilAmount = 0f;
            Debug.Log($"[OilDeposit] {name} depleted.");
        }

        return taken;
    }

    public float GetFillPercent() =>
        totalOilAmount > 0.0001f ? currentOilAmount / totalOilAmount : 0f;

    /// <summary>ResourceSpawner uses this to keep other resources out of the rough ground.</summary>
    public bool IsInBadTerrainZone(Vector3 worldPos)
    {
        return Vector3.Distance(
            new Vector3(transform.position.x, 0f, transform.position.z),
            new Vector3(worldPos.x, 0f, worldPos.z)) < badTerrainRadius;
    }

    private void OnEnable() => FluidSourceRegistry.Register(this);
    private void OnDisable() => FluidSourceRegistry.Unregister(this);

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.1f, 0f, 0.4f);
        Gizmos.DrawSphere(transform.position, 2f);
        Gizmos.color = new Color(1f, 0.3f, 0f, 0.15f);
        Gizmos.DrawSphere(transform.position, badTerrainRadius);
    }
}
