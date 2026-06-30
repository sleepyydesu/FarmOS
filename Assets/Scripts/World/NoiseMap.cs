// Scripts/World/NoiseMap.cs
using UnityEngine;

public static class NoiseMap
{
    public static float[,] Generate(int width, int height, NoiseSettings settings)
    {
        float[,] map = new float[width, height];

        // random offset per seed so each world looks different
        System.Random rng = new System.Random(settings.seed);
        Vector2[] octaveOffsets = new Vector2[settings.octaves];

        for (int i = 0; i < settings.octaves; i++)
        {
            float offsetX = rng.Next(-100000, 100000) + settings.offset.x;
            float offsetY = rng.Next(-100000, 100000) + settings.offset.y;
            octaveOffsets[i] = new Vector2(offsetX, offsetY);
        }

        float maxValue = float.MinValue;
        float minValue = float.MaxValue;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float amplitude = 1f;
                float frequency = 1f;
                float noiseValue = 0f;

                for (int o = 0; o < settings.octaves; o++)
                {
                    float sampleX = (x + octaveOffsets[o].x) / settings.scale * frequency;
                    float sampleY = (y + octaveOffsets[o].y) / settings.scale * frequency;

                    float perlin = Mathf.PerlinNoise(sampleX, sampleY) * 2 - 1;
                    noiseValue += perlin * amplitude;

                    amplitude *= settings.persistence;
                    frequency *= settings.lacunarity;
                }

                map[x, y] = noiseValue;
                if (noiseValue > maxValue) maxValue = noiseValue;
                if (noiseValue < minValue) minValue = noiseValue;
            }
        }

        // normalize to 0-1
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                map[x, y] = Mathf.InverseLerp(minValue, maxValue, map[x, y]);

        return map;
    }
}

[System.Serializable]
public class NoiseSettings
{
    public int seed = 42;
    [Tooltip("Period in world units = scale × vertexSpacing. 350 → 700m hills, ~3 per island.")]
    public float scale = 350f;
    [Tooltip("2 = smooth broad hills only. Add octaves for surface texture (max 4).")]
    public int octaves = 2;
    [Range(0f, 1f)] public float persistence = 0.35f;
    public float lacunarity = 2f;
    public Vector2 offset;
}