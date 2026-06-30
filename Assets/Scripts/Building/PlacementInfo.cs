// Scripts/Building/PlacementInfo.cs
using UnityEngine;

public struct PlacementInfo
{
    public Vector3 position;    // where new block goes
    public Quaternion rotation; // rotation of the placed block
    public Vector3 faceNormal;  // world normal of the hit face
    public Vector3 faceRight;   // first axis of the selected build plane
    public Vector3 faceUp;      // second axis of the selected build plane
    public bool onBlock;
    public BaseBlock hitBlock;
}
