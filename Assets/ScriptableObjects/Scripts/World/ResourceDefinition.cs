// ScriptableObjects/Scripts/World/ResourceDefinition.cs
// Defines a harvestable world resource (tree, rock, etc.)
// Create via: Assets → Create → Game → Resource Definition
using UnityEngine;

[CreateAssetMenu(fileName = "ResourceDefinition", menuName = "Game/Resource Definition")]
public class ResourceDefinition : ScriptableObject
{
    [Header("Identity")]
    public string resourceName;
    public Color gizmoColor = Color.green;

    [Header("Drop")]
    public ItemDefinition dropItem;
    [Min(1)] public int dropMinCount = 1;
    [Min(1)] public int dropMaxCount = 3;

    [Header("Durability")]
    [Tooltip("Total hits required to destroy this resource.")]
    [Min(1)] public int hitsToDestroy = 3;
}
