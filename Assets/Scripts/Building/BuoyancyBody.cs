// Scripts/Building/BuoyancyBody.cs
// Applies upward buoyant force to a DynamicBody vehicle based on the total
// buoyancy of its submerged blocks.
//
// Setup (automatic):
//   CompoundBodyAssembler adds this component when it creates a DynamicBody,
//   OR you can manually add it to any Rigidbody object.
//
// Water level:
//   By default water surface = y 0.  If your scene uses a different water
//   height, either set WaterLevel from code or use a trigger-based approach.
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class BuoyancyBody : MonoBehaviour
{
    [Header("Water")]
    [Tooltip("World-space Y of the water surface. Default 0.")]
    public static float WaterLevel = 0f;

    [Tooltip("How strongly the buoyant force is applied per unit of buoyancy. "
           + "Tune this so 1.0 buoyancy fully counteracts gravity on one block.")]
    public float buoyancyMultiplier = 9.81f;  // ≈ g so buoyancy=1 cancels gravity

    [Tooltip("Drag applied only while the body is (partially) submerged, "
           + "simulating water resistance.")]
    public float waterDrag        = 3f;
    public float waterAngularDrag = 1f;

    // ── Cached references ─────────────────────────────────────────────────────
    private Rigidbody rb;
    private readonly List<BlockBuoyancyPoint> points = new();

    private float normalDrag;
    private float normalAngularDrag;

    private void Awake()
    {
        rb              = GetComponent<Rigidbody>();
        normalDrag       = rb.linearDamping;
        normalAngularDrag = rb.angularDamping;
    }

    /// <summary>
    /// Rebuild the list of buoyancy sample points from child blocks.
    /// Call this whenever blocks are added or removed.
    /// </summary>
    public void RefreshBuoyancyPoints()
    {
        points.Clear();
        foreach (var block in GetComponentsInChildren<BaseBlock>())
        {
            if (block?.definition == null || block.definition.Buoyancy <= 0f) continue;
            points.Add(new BlockBuoyancyPoint
            {
                worldPosition = block.transform.position,
                buoyancy      = block.definition.Buoyancy,
                blockTransform = block.transform
            });
        }
    }

    private void FixedUpdate()
    {
        if (points.Count == 0) return;

        bool anySubmerged = false;
        float blockVolume = GridSnap.GridSize * GridSnap.GridSize * GridSnap.GridSize; // 1 m³ per block

        foreach (var pt in points)
        {
            if (pt.blockTransform == null) continue;

            float blockY       = pt.blockTransform.position.y;
            float halfHeight   = GridSnap.GridSize * 0.5f;
            float submergedFraction = Mathf.Clamp01((WaterLevel - (blockY - halfHeight)) / GridSnap.GridSize);

            if (submergedFraction <= 0f) continue;

            anySubmerged = true;

            // F = buoyancy × submergedFraction × volume × multiplier  (upward)
            float force = pt.buoyancy * submergedFraction * blockVolume * buoyancyMultiplier;
            if (ConstructDebug.NoBuoyancy) continue;

            PhysicsSafety.AddForceAtPosition(rb, Vector3.up * force, pt.blockTransform.position,
                                             this, "BuoyancyBody");
        }

        // Water drag
        rb.linearDamping  = anySubmerged ? waterDrag        : normalDrag;
        rb.angularDamping = anySubmerged ? waterAngularDrag : normalAngularDrag;
    }

    private struct BlockBuoyancyPoint
    {
        public Transform blockTransform;
        public Vector3   worldPosition;
        public float     buoyancy;
    }
}
