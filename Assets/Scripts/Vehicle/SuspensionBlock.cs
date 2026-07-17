// Scripts/Vehicle/SuspensionBlock.cs
//
// Scrap-Mechanic-style suspension PART (distinct from the wheels' built-in
// raycast suspension): a spring piston between two block groups.
//
//   • Mounts on the face you place it against; the piston points away from it.
//   • The block on the piston side (local +Y) becomes a separate rigidbody
//     joined by a ConfigurableJoint that can only slide along the piston axis,
//     with a spring pushing it back to rest — build sprung wheel mounts,
//     bumpers, crushers, etc.
//   • Stiffness/damping/travel are tunable per part in the Inspector.
//   • Wheels placed directly on it stay rigid (they have their own physics);
//     put a block or bearing on the suspension and the wheel on that.
//
// Collider is a TRIGGER so grid logic works without physical collision.
using UnityEngine;

public class SuspensionBlock : MountJointBlock
{
    [Header("Spring")]
    [Tooltip("Spring strength pushing back to rest length.")]
    public float stiffness = 2500f;
    [Tooltip("Spring damping.")]
    public float damping = 250f;
    [Tooltip("How far (m) the piston can compress/extend from rest.")]
    [Min(0.05f)] public float travel = 0.35f;

    [Header("Visual (auto-found: child named 'Piston')")]
    public Transform piston;

    private Vector3 pistonInitialPos;

    void Awake()
    {
        if (piston == null) piston = transform.Find("Piston");
        if (piston != null) pistonInitialPos = piston.localPosition;
    }

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) && !(other is FuelContainerBlock);

    protected override Joint CreateJoint(Rigidbody child, Rigidbody parent)
    {
        var cj = child.gameObject.AddComponent<ConfigurableJoint>();
        cj.anchor = child.transform.InverseTransformPoint(transform.position);
        cj.axis = child.transform.InverseTransformDirection(MountAxis);       // slide axis (joint X)
        cj.secondaryAxis = child.transform.InverseTransformDirection(transform.forward);
        cj.connectedBody = parent;    // null = sprung against the world (static base)
        cj.autoConfigureConnectedAnchor = true;

        // Only sliding along the piston axis; everything else locked.
        cj.xMotion = ConfigurableJointMotion.Limited;
        cj.yMotion = ConfigurableJointMotion.Locked;
        cj.zMotion = ConfigurableJointMotion.Locked;
        cj.angularXMotion = ConfigurableJointMotion.Locked;
        cj.angularYMotion = ConfigurableJointMotion.Locked;
        cj.angularZMotion = ConfigurableJointMotion.Locked;

        cj.linearLimit = new SoftJointLimit { limit = travel };
        cj.linearLimitSpring = new SoftJointLimitSpring { spring = stiffness, damper = damping };

        // Centering spring — pulls the piston back to its rest position.
        cj.xDrive = new JointDrive
        {
            positionSpring = stiffness,
            positionDamper = damping,
            maximumForce = float.MaxValue
        };
        cj.targetPosition = Vector3.zero;

        return cj;
    }

    // ── Visual: piston follows the child body along the mount axis ────────────
    void Update()
    {
        if (piston == null) return;

        if (childBlock == null)
        {
            piston.localPosition = pistonInitialPos;
            return;
        }

        // offset of the child block from its rest cell, projected on the axis
        float offset = Vector3.Dot(
            childBlock.transform.position - ChildCellCenter, MountAxis);
        if (float.IsNaN(offset) || float.IsInfinity(offset)) return;

        piston.localPosition = pistonInitialPos +
            Vector3.up * Mathf.Clamp(offset, -travel, travel) * 0.5f;
    }
}
