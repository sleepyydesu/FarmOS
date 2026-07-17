// Scripts/Building/DynamicBody.cs
using UnityEngine;

public class DynamicBody : MonoBehaviour
{
    public Rigidbody Rb { get; set; }

    /// <summary>
    /// True while a LiftController is holding this body (kinematic, frozen in
    /// place for building). RefreshMassFromChildren respects this so placing
    /// blocks on a lifted creation doesn't wake its physics.
    /// </summary>
    public bool IsHeldByLift { get; set; }

    private BuoyancyBody buoyancy;

    private void Awake()
    {
        Rb       = GetComponent<Rigidbody>();
        buoyancy = GetComponent<BuoyancyBody>();
    }

    /// <summary>
    /// Recalculates Rigidbody mass by summing ItemDefinition.blockWeight for every
    /// child block (falls back to 2 kg if the definition is missing).
    /// Also refreshes buoyancy sample points so floating vehicles stay accurate
    /// after blocks are added or removed.
    /// </summary>
    public void RefreshMassFromChildren()
    {
        if (Rb == null) Rb = GetComponent<Rigidbody>();
        if (Rb == null) return;

        float totalMass = 0f;
        foreach (var block in GetComponentsInChildren<BaseBlock>())
        {
            float w = block.definition != null ? block.definition.blockWeight : 2f;
            totalMass += Mathf.Max(0.1f, w);
        }

        Rb.mass        = Mathf.Max(1f, totalMass);
        Rb.isKinematic = IsHeldByLift;
        if (!IsHeldByLift) Rb.WakeUp();

        // Keep buoyancy in sync
        buoyancy ??= GetComponent<BuoyancyBody>();
        buoyancy?.RefreshBuoyancyPoints();
    }

    /// <summary>
    /// Lazily adds a BuoyancyBody component if any child block has buoyancy > 0.
    /// Safe to call multiple times — only adds the component once.
    /// </summary>
    public void EnsureBuoyancyIfNeeded()
    {
        if (buoyancy != null) return;

        foreach (var block in GetComponentsInChildren<BaseBlock>())
        {
            if (block.definition != null && block.definition.Buoyancy > 0f)
            {
                buoyancy = gameObject.AddComponent<BuoyancyBody>();
                buoyancy.RefreshBuoyancyPoints();
                return;
            }
        }
    }
}
