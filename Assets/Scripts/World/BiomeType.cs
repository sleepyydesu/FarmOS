// Scripts/World/BiomeType.cs
// 3x3 grid: Temperature (hot→cold) × Humidity (dry→wet)
//
//             DRY          MODERATE       WET
//  HOT     Desert         Savanna        Jungle
//  MILD    Grassland      Forest ★       Wetlands
//  COLD    RockyFlats     Tundra         FrozenLake
//
// ★ = guaranteed starter biome at world center (0,0)
public enum BiomeType
{
    Desert      = 0,
    Savanna     = 1,
    Jungle      = 2,
    Grassland   = 3,
    Forest      = 4,
    Wetlands    = 5,
    RockyFlats  = 6,
    Tundra      = 7,
    FrozenLake  = 8,
    Ocean       = 9,   // ocean floor — below sea level outside all islands
}
