// Scripts/UI/UIKit.cs
//
// Small things the slot windows share. The windows themselves are prefabs in
// Resources/UI (built by FarmOS ▸ UI ▸ Build In-Game UI, edited in prefab mode).
using UnityEngine;
using UnityEngine.UI;

public static class UIKit
{
    /// <summary>
    /// A scrolling grid of slots: the area, the viewport that clips it, the content
    /// the cells go in, and the bar down the right. Everything inside follows the
    /// area, so a window only ever moves or resizes that.
    /// </summary>
    [System.Serializable]
    public struct GridView
    {
        public RectTransform area;
        public RectTransform viewport;
        public RectTransform content;
        public ScrollRect    scroll;
        public Scrollbar     bar;

        public bool Contains(Vector2 screenPoint) =>
            viewport != null &&
            RectTransformUtility.RectangleContainsScreenPoint(viewport, screenPoint);
    }

    /// <summary>Exact height of this many rows.</summary>
    public static float RowsHeight(int rows, float cell, float gap) =>
        rows <= 0 ? 0f : rows * cell + (rows - 1) * gap;

    private static Sprite rounded;

    /// <summary>Plain white rounded square, for the coloured chip of an item that has no icon.</summary>
    public static Sprite Rounded => rounded != null ? rounded : rounded = CreateRoundedSprite(64, 15);

    private static Sprite CreateRoundedSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        { name = "RoundedUI", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };

        var pixels = new Color[size * size];
        float L = radius - 0.5f, R = size - radius - 0.5f;
        float r2 = radius * radius;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - Mathf.Clamp(x, L, R), dy = y - Mathf.Clamp(y, L, R);
                pixels[y * size + x] = new Color(1, 1, 1, dx * dx + dy * dy <= r2 ? 1f : 0f);
            }
        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }
}
