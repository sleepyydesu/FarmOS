// Scripts/Blocks/BlockDefinition.cs
using UnityEngine;

[CreateAssetMenu(fileName = "BlockDefinition", menuName = "Game/Block Definition")]
public class BlockDefinition : ScriptableObject
{
    [Header("Identity")]
    public string blockName;
    public Sprite icon;
    public int craftingCost = 10;

    [Header("Models")]
    public GameObject prefab;      // placed block 3-D model (world)

    [Header("Physics")]
    [Tooltip("Mass in kg this block contributes to the vehicle body.")]
    [Min(0f)] public float weight = 10f;

    [Tooltip("0 = sinks like a rock.  1 = perfectly buoyant (net zero weight in water).  "
           + ">1 = actively floats upward.  Applies buoyant force when submerged.")]
    [Min(0f)] public float buoyancy = 0f;

    [Header("Durability")]
    [Tooltip("Maximum hit-points when placed.  0 = indestructible.")]
    [Min(0)] public int maxDurability = 100;
}