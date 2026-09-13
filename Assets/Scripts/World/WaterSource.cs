// Scripts/World/WaterSource.cs
//
// A place a pump can draw water from: a river, a spring, a puddle. It no longer
// knows anything about pumps — it is an IFluidSource, pumps find it, and the
// same block pumps oil from a deposit without a line of extra code.
using UnityEngine;

public class WaterSource : MonoBehaviour, IFluidSource
{
    [Header("Source Settings")]
    [Tooltip("The fluid this source yields. Set to your Water asset.")]
    public FluidDefinition fluid;

    [Tooltip("Rivers and the sea are infinite; puddles and tanks are not.")]
    public bool isInfinite = true;

    [Tooltip("Units left, when not infinite.")]
    public float waterAmount = 1000f;

    [Tooltip("Hard cap on units per second drawn from THIS source, however many pumps are on it.")]
    [Min(1f)] public float maxDrawPerSecond = 60f;

    [Tooltip("How far a pump may be and still reach this source.")]
    [Min(1f)] public float reachRadius = 8f;

    // ── IFluidSource ──────────────────────────────────────────────────────────

    public FluidDefinition SourceFluid => fluid;
    public bool IsDepleted => !isInfinite && waterAmount <= 0.0001f;
    public float ReachRadius => reachRadius;
    public Vector3 SourcePosition => transform.position;

    // Draw budget, refilled on the clock rather than per call, so two pumps on
    // one spring share its output instead of each getting the full rate.
    private float budget;
    private float lastBudgetTime;

    public float DrawFluid(float amount)
    {
        if (amount <= 0f || fluid == null || IsDepleted) return 0f;

        RefillBudget();

        float taken = Mathf.Min(amount, budget);
        if (!isInfinite) taken = Mathf.Min(taken, waterAmount);
        if (taken <= 0.0001f) return 0f;

        budget -= taken;
        if (!isInfinite) waterAmount = Mathf.Max(0f, waterAmount - taken);
        return taken;
    }

    private void RefillBudget()
    {
        float now = Time.time;
        float dt = Mathf.Clamp(now - lastBudgetTime, 0f, 1f);
        lastBudgetTime = now;
        budget = Mathf.Min(maxDrawPerSecond, budget + maxDrawPerSecond * dt);
    }

    private void OnEnable() => FluidSourceRegistry.Register(this);
    private void OnDisable() => FluidSourceRegistry.Unregister(this);

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.5f, 1f, 0.5f);
        Gizmos.DrawSphere(transform.position, 1.5f);
        Gizmos.color = new Color(0.2f, 0.5f, 1f, 0.12f);
        Gizmos.DrawWireSphere(transform.position, reachRadius);
    }
}
