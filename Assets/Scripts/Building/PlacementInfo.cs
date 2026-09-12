// Scripts/Building/PlacementInfo.cs
//
// Where a block is about to go — expressed in the target CONSTRUCT'S grid
// rather than in world space.
//
// This is the piece that makes the rest of the rework possible. The old struct
// carried a world position, so the server had to re-derive "which body is this,
// and which cell" with physics queries on every placement, and a creation that
// moved between the click and the RPC arriving would place the block in the
// wrong spot. A construct plus an integer cell is unambiguous, cheap to
// validate, and cheap to send.
using UnityEngine;

public struct PlacementInfo
{
    /// <summary>The construct being built on. Null means the open world (terrain).</summary>
    public Construct construct;

    /// <summary>Target cell in <see cref="construct"/>'s grid (or the world grid).</summary>
    public Vector3Int cell;

    /// <summary>Rotation for the placed block, in the construct's local frame.</summary>
    public Quaternion localRotation;

    /// <summary>
    /// Set when the target cell is a mount's child cell — the block belongs to
    /// the mount's child construct, not to the construct it is bolted to. This
    /// is what makes things on a bearing actually turn with it.
    /// </summary>
    public MountJointBlock mount;

    // ── World-space view (previews, drag planes, UI) ──────────────────────────

    public Vector3 position;    // world centre of the target cell
    public Quaternion rotation; // world rotation of the placed block
    public Vector3 faceNormal;  // world normal of the hit face
    public Vector3 faceRight;   // first axis of the selected build plane
    public Vector3 faceUp;      // second axis of the selected build plane

    /// <summary>Construct-local direction of the face that was hit.</summary>
    public Vector3Int faceDir;

    /// <summary>
    /// True when the position came from a construct's local grid rather than the
    /// world grid — drag positions are then used as-is instead of being
    /// re-snapped to world coordinates.
    /// </summary>
    public bool onBlock;

    public BaseBlock hitBlock;

    /// <summary>Set when building directly on a lift platform.</summary>
    public LiftController lift;
}
