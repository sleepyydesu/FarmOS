// Scripts/Blocks/Farming/CropDefinition.cs
//
// One asset per crop type (Wheat, Carrot, ...). A seed ItemDefinition points at
// one of these through ItemDefinition.plantsCrop — that link is the only
// registry crops need: FarmManager finds every crop by walking the ItemRegistry,
// so a crop exists in the game exactly when its seed does.
//
// The ASSET NAME is the crop's stable id in saves and network messages, the same
// rule as items. Don't rename a crop asset after worlds have been saved with it.
using UnityEngine;

[CreateAssetMenu(fileName = "Crop_New", menuName = "Game/Crop")]
public class CropDefinition : ScriptableObject
{
    [Header("Identity")]
    public string cropName = "Wheat";

    [Header("Growth")]
    [Tooltip("Visual stages from sprout to ripe. The LAST stage is the harvestable one.")]
    [Range(2, 8)] public int stages = 4;
    [Tooltip("Seconds of WATERED time to go from planted to ripe. A dry tile does not grow.")]
    [Min(1f)] public float secondsToGrow = 180f;

    [Header("Harvest")]
    [Tooltip("What harvesting a ripe tile gives.")]
    public ItemDefinition produce;
    [Min(0)] public int produceMin = 2;
    [Min(0)] public int produceMax = 4;
    [Tooltip("Seeds given back on harvest, so a farm can sustain itself.")]
    public ItemDefinition seedItem;
    [Min(0)] public int seedsMin = 1;
    [Min(0)] public int seedsMax = 2;

    [Header("Visuals (procedural if no prefabs)")]
    [Tooltip("Optional: one prefab per stage (index 0 = sprout). Leave empty and the " +
             "crop is drawn procedurally from the colours below.")]
    public GameObject[] stagePrefabs;
    public Color stemColor = new(0.36f, 0.62f, 0.22f);
    public Color ripeColor = new(0.88f, 0.74f, 0.30f);
    [Tooltip("Height (m) of the plants when ripe.")]
    [Min(0.05f)] public float ripeHeight = 0.75f;
    [Tooltip("Plants per row on one 2x2 tile (3 → 9 plants).")]
    [Range(1, 5)] public int plantsPerRow = 3;

    public int RipeStage => Mathf.Max(1, stages) - 1;

    /// <summary>Visual stage for a growth fraction 0..1.</summary>
    public int StageFor(float growth01)
    {
        if (growth01 >= 1f) return RipeStage;
        return Mathf.Clamp(Mathf.FloorToInt(growth01 * RipeStage), 0, RipeStage - 1);
    }
}
