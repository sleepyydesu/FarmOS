// Scripts/Building/PlacementInfo.cs
using UnityEngine;

public struct PlacementInfo
{
    public Vector3 position;    // where new block goes
    public Quaternion rotation; // rotation of the placed block
    public Vector3 faceNormal;  // world normal of the hit face
    public Vector3 faceRight;   // first axis of the selected build plane
    public Vector3 faceUp;      // second axis of the selected build plane

    /// <summary>
    /// True when the position came from a local grid (an existing block, or a
    /// lift platform) rather than the world grid — drag positions are then used
    /// as-is instead of being re-snapped to world coordinates.
    /// </summary>
    public bool onBlock;

    public BaseBlock hitBlock;

    /// <summary>Set when building directly on a lift platform.</summary>
    public LiftController lift;
}
