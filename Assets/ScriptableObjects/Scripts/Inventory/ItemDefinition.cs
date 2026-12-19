// Scripts/Inventory/ItemDefinition.cs
//
// One asset covers everything: tools, blocks, consumables, resources.
// For Block items, fill in the Block Properties section.
// BlockDefinition is no longer needed — delete any existing ones.
using UnityEngine;

public enum ItemCategory { Tool, Block, Interactive, Part, Consumable, Resource }

/// <summary>Special behaviour a held Tool item activates (see VehicleToolController).</summary>
public enum ToolBehaviour { None, Connector, Lift, Hoe, WateringCan, Axe, PotatoCannon, FuelCanister }

[CreateAssetMenu(fileName = "NewItem", menuName = "Game/Item")]
public class ItemDefinition : ScriptableObject
{
    [Header("Identity")]
    public string itemName;
    [TextArea(2, 5)] public string description;
    public Sprite icon;
    public ItemCategory category;

    [Header("Stack & Weight")]
    [Min(1)] public int maxStack = 100;
    [Tooltip("Weight in kg. For blocks, use Block Weight below instead.")]
    [Min(0f)] public float weight = 1f;

    [Header("Held Model")]
    [Tooltip("3D model shown in the player's hand. Leave null = nothing shown.")]
    public GameObject heldPrefab;

    [Header("Block Properties  (fill when category = Block)")]
    [Tooltip("The 3D prefab placed in the world.")]
    public GameObject blockPrefab;
    [Tooltip("Mass in kg this block contributes to a vehicle.")]
    [Min(0f)] public float blockWeight = 10f;
    [Tooltip("0 = sinks  •  1 = perfectly buoyant  •  >1 = floats upward")]
    [Min(0f)] public float buoyancy = 0f;
    [Tooltip("Max HP when placed. 0 = indestructible.")]
    [Min(0)] public int blockDurability = 100;

    [Header("Deployable  (drones, drills — programmable machines placed in the world)")]
    [Tooltip("If set, placing this item spawns this networked prefab in the world, " +
             "owned by the player who placed it (they control it from their laptop).")]
    public GameObject deployablePrefab;
    [Tooltip("How far above the surface the deployable is placed. Drones hover (~0.8), " +
             "pads and docks sit on the ground (~0.05).")]
    [Min(0f)] public float deployHoverHeight = 0.8f;

    [Header("Tool Behaviour")]
    [Tooltip("Special behaviour while this Tool is the selected hotbar item.\n" +
             "Connector = wire vehicle parts together. Lift = place/adjust a vehicle lift.\n" +
             "Hoe = till a 2x2 soil tile. WateringCan = water tilled tiles / refill at water.\n" +
             "Axe = swing at bots, trees and stumps. PotatoCannon = shoot Ammo Item at bots.")]
    public ToolBehaviour toolBehaviour = ToolBehaviour.None;

    [Header("Farming")]
    [Tooltip("Seed items only: the crop this item plants on tilled soil. " +
             "Planting consumes one of these.")]
    public CropDefinition plantsCrop;
    [Tooltip("Watering cans only: how many 2x2 tiles one full can waters before " +
             "it has to be refilled at water.")]
    [Min(1)] public int wateringCanCapacity = 8;

    [Header("Canister")]
    [Tooltip("FuelCanister tools: the fluid one canister holds. Click a fluid tank or an engine to pour it in.")]
    public FluidDefinition containsFluid;
    [Tooltip("Units of that fluid in one canister.")]
    [Min(0f)] public float fluidAmount = 20f;

    [Header("Tool / Weapon Properties")]
    [Tooltip("Durability for tools/weapons. 0 = unbreakable.")]
    [Min(0)] public int toolDurability = 0;
    [Tooltip("Axe tier this tool counts as, for chopping gated resources (e.g. stumps).\n" +
             "0 = not an axe (fists / non-axe tools). 1 = Wood Axe, 2 = Stone Axe, 3 = Iron Axe, etc.\n" +
             "A resource requiring tier N is satisfied by any axe with axeTier >= N.")]
    [Min(0)] public int axeTier = 0;
    [Tooltip("Axes only: how many hits one swing counts as on a tree or stump (fists are 1).")]
    [Min(1)] public int chopPower = 1;
    [Tooltip("Damage one hit does to a bot.")]
    [Min(0f)] public float attackDamage = 0f;
    [Tooltip("Seconds between swings or shots.")]
    [Min(0.05f)] public float attackInterval = 0.6f;
    [Tooltip("Melee only: reach in metres.")]
    [Min(0.1f)] public float attackRange = 2.6f;
    [Tooltip("Guns only: the item one shot uses up.")]
    public ItemDefinition ammoItem;
    [Tooltip("Guns only: muzzle speed (m/s).")]
    [Min(1f)] public float projectileSpeed = 45f;
    [Tooltip("Guns only: damage is multiplied by this on a headshot.")]
    [Min(1f)] public float headshotMultiplier = 2f;

    // ── Helpers ───────────────────────────────────────────────────────────────
    public bool  IsBlock            => category == ItemCategory.Block && blockPrefab != null;
    public bool  IsDeployable       => deployablePrefab != null;
    public bool  IsSeed             => plantsCrop != null;
    public bool  HasHeldModel       => heldPrefab != null;
    public int   MaxStack           => Mathf.Max(1, maxStack);
    public float EffectiveWeight    => IsBlock ? blockWeight : weight;
    public int   EffectiveDurability => IsBlock ? blockDurability : toolDurability;
    public float Buoyancy           => IsBlock ? buoyancy : 0f;
}
