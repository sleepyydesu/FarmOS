// Scripts/Fluids/FluidDefinition.cs
//
// One asset per fluid. Everything downstream — tanks, ports, pumps, the engine —
// is written against this and never against a hard-coded "water or oil" enum, so
// adding Diesel later is one asset and one registry entry, not a code change.
//
// Create:  right-click in Project → Create → Game → Fluid
// Put the assets in Assets/ScriptableObjects/Data/Fluids and register every one
// of them in Assets/Resources/FluidRegistry.asset (the setup menu does both).
using UnityEngine;

[CreateAssetMenu(fileName = "NewFluid", menuName = "Game/Fluid")]
public class FluidDefinition : ScriptableObject
{
    [Header("Identity")]
    public string fluidName = "Fluid";
    [TextArea(2, 4)] public string description;

    [Header("Appearance")]
    [Tooltip("Body colour of the fluid seen through a tank's glass.")]
    public Color color = new(0.25f, 0.55f, 0.95f);
    [Tooltip("0 = clear like water, 1 = fully opaque like crude oil.")]
    [Range(0f, 1f)] public float opacity = 0.55f;

    [Header("Physics")]
    [Tooltip("Mass in kg of one unit of this fluid. A full tank actually gets heavier — " +
             "the construct's mass is recomputed from it, so a loaded tanker drives like one.")]
    [Min(0f)] public float massPerUnit = 0.001f;

    [Header("Combustion")]
    [Tooltip("Can an engine burn this at all?")]
    public bool isFuel = false;
    [Tooltip("Engine energy units released by one unit of this fluid. The engine's " +
             "fuelPerSecond is in energy units, so a low-energy fuel is simply drunk faster.\n" +
             "Suggested: crude Oil 0.35, Diesel 1.0, refined Fuel 1.25.")]
    [Min(0f)] public float energyPerUnit = 1f;

    [Header("Refining")]
    [Tooltip("What this fluid becomes in a refinery, if anything. Leave null for an end product.")]
    public FluidDefinition refinesInto;
    [Tooltip("Units of refinesInto produced per unit of this fluid.")]
    [Min(0f)] public float refineYield = 0.6f;

    /// <summary>Stable network id. The asset name — never rename a live one.</summary>
    public string Id => name;

    /// <summary>Colour with the fluid's own opacity baked into alpha, for the tank shell.</summary>
    public Color BodyColor => new(color.r, color.g, color.b, Mathf.Clamp01(opacity));

    /// <summary>Energy units in <paramref name="units"/> of this fluid.</summary>
    public float EnergyIn(float units) => isFuel ? units * Mathf.Max(0f, energyPerUnit) : 0f;

    /// <summary>Units of this fluid needed to supply <paramref name="energy"/> energy units.</summary>
    public float UnitsForEnergy(float energy)
        => isFuel && energyPerUnit > 0.0001f ? energy / energyPerUnit : 0f;
}
