// Scripts/World/WallpaperWorld.cs
//
// The wallpaper world: a small creative-mode world the player builds in, whose
// view becomes the desktop background (WallpaperSnapshot; a live version is next).
//
// It is the normal GameWorld scene with this flag on, so building, creative,
// saving and syncing all work exactly as in survival. What changes:
//
//   • a tiny world (a few chunks) instead of the 8 km archipelago,
//   • a flat circle in the middle to build on,
//   • forest all around it, with a river winding through the trees,
//   • no ores, oil or water sources; only trees and a few rocks,
//   • invisible walls so the player can't leave the area,
//   • creative mode switched on automatically.
//
// It's saved like any other world, in a reserved slot ("_wallpaper") that the
// Worlds list hides.
//
// Layout, from above (+z is "north", the river side the default view faces):
//
//        wall ┌───────────────────────────┐
//             │  trees   ~~~river~~~      │
//             │      trees   ~~~   trees  │
//             │   trees  ┌─────┐  trees   │
//             │          │flat │          │
//             │   trees  └─────┘  trees   │
//             │  trees      trees    trees│
//             └───────────────────────────┘
using UnityEngine;

public static class WallpaperWorld
{
    /// <summary>Save slot the wallpaper world lives in. SaveSlots.List() hides "_"-prefixed slots.</summary>
    public const string SlotId = "_wallpaper";
    public const string WorldName = "Wallpaper";
    public const int Seed = 20261208;

    /// <summary>True while the wallpaper world is the one being generated / played.</summary>
    public static bool IsActive;

    // ── Size ──────────────────────────────────────────────────────────────────
    /// <summary>World border (TerrainManager.worldBorderRadius). Four 64 m chunks across.</summary>
    public const float BorderRadius = 128f;
    /// <summary>Invisible walls sit this far from the centre on every side (a square ~128 m across).</summary>
    public const float WallHalfSize = 64f;
    /// <summary>Trees also grow this far past the walls, so the view out is forest, not bare ground.</summary>
    public const float SceneryBeyondWalls = 24f;

    // ── Flat build area ───────────────────────────────────────────────────────
    public const float FlatRadius = 21f;
    public const float FlatBlend = 8f;

    // ── River ─────────────────────────────────────────────────────────────────
    public const float RiverHalfWidth = 4.5f;
    public const float RiverBank = 8f;   // wide enough that the 2 m terrain grid gives a smooth slope, not a sawtooth

    // ── Scenery ───────────────────────────────────────────────────────────────
    public const int TreeCount = 650;
    public const int RockCount = 14;
    /// <summary>Tighter than survival's 7 m, so the forest reads as a forest.</summary>
    public const float TreeSpacing = 4.5f;

    /// <summary>Centre line of the river: it crosses the whole area north of the build circle.</summary>
    public static float RiverZ(float x) => 45f + 4f * Mathf.Sin(x / 15f) + 1.5f * Mathf.Sin(x / 6f + 1.3f);

    public static float DistanceToRiver(float x, float z) => Mathf.Abs(z - RiverZ(x));

    /// <summary>Where trees and rocks may go: in the forest ring, not on the build area, not in or on the river.</summary>
    public static bool AllowsScenery(Vector3 pos)
    {
        float limit = WallHalfSize + SceneryBeyondWalls;
        if (Mathf.Abs(pos.x) > limit || Mathf.Abs(pos.z) > limit) return false;
        if (new Vector2(pos.x, pos.z).magnitude < FlatRadius + FlatBlend + 3f) return false;
        if (DistanceToRiver(pos.x, pos.z) < RiverHalfWidth + RiverBank + 1.5f) return false;
        return true;
    }

    /// <summary>
    /// Final terrain height (normalised 0..1) for a cell, given what the island
    /// generator produced. Flattens the middle, keeps the forest dry and gently
    /// hilly, and carves the river below the water line.
    /// </summary>
    public static float ShapeHeight(float h, float wx, float wz, float waterNorm)
    {
        float flatH = waterNorm + 0.06f;

        // Forest floor: about level with the build area (rises of a few metres
        // at most), so the trees frame the view instead of a bank walling it off.
        h = Mathf.Lerp(waterNorm + 0.065f, waterNorm + 0.1f, Mathf.InverseLerp(waterNorm, waterNorm + 0.35f, h));

        // Flat build circle, blended into the forest floor.
        float d = Mathf.Sqrt(wx * wx + wz * wz);
        h = Mathf.Lerp(flatH, h, Mathf.SmoothStep(0f, 1f, (d - FlatRadius) / FlatBlend));

        // River: below the water line, with sloped banks.
        float dr = DistanceToRiver(wx, wz);
        if (dr < RiverHalfWidth + RiverBank)
        {
            float k = Mathf.SmoothStep(0f, 1f, (dr - RiverHalfWidth) / RiverBank);
            h = Mathf.Lerp(waterNorm - 0.08f, h, k);   // ~6 m deep, so it reads as water, not a ditch
        }

        return Mathf.Clamp01(h);
    }

    /// <summary>Four tall invisible walls around the play area.</summary>
    public static void SpawnWalls()
    {
        var root = new GameObject("Wallpaper Bounds");
        const float height = 1000f, thickness = 4f;
        float span = WallHalfSize * 2f + thickness * 2f;

        void Wall(string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.position = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        float o = WallHalfSize + thickness * 0.5f;
        Wall("North", new Vector3(0f, 0f,  o), new Vector3(span, height, thickness));
        Wall("South", new Vector3(0f, 0f, -o), new Vector3(span, height, thickness));
        Wall("East",  new Vector3( o, 0f, 0f), new Vector3(thickness, height, span));
        Wall("West",  new Vector3(-o, 0f, 0f), new Vector3(thickness, height, span));
    }
}
