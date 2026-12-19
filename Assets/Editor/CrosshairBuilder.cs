// Assets/Editor/CrosshairBuilder.cs
//
// FarmOS ▸ UI ▸ Build Crosshair
//
// Makes Resources/UI/Crosshair.prefab (+ and progress ring) and the ring
// sprite. Rerun to reset it; otherwise edit the prefab directly.
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class CrosshairBuilder
{
    const string PrefabPath = "Assets/Resources/UI/Crosshair.prefab";
    const string RingPath   = "Assets/Art/UI/Shell/Ring.png";

    [MenuItem("FarmOS/UI/Build Crosshair")]
    public static void Build()
    {
        Sprite ring   = RingSprite();

        var root = new GameObject("Crosshair", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(64f, 64f);

        // Shadows first, so neither bar's shadow falls on the other bar.
        var plus = new GameObject("Plus", typeof(RectTransform));
        plus.transform.SetParent(root.transform, false);
        ((RectTransform)plus.transform).sizeDelta = new Vector2(20f, 20f);
        var shade = new Color(0f, 0f, 0f, 0.5f);
        var white = new Color(1f, 1f, 1f, 0.95f);
        Bar(plus.transform, "ShadowH", 20f, 5f, shade);
        Bar(plus.transform, "ShadowV", 5f, 20f, shade);
        Image h = Bar(plus.transform, "Horizontal", 18f, 3f, white);
        Image v = Bar(plus.transform, "Vertical", 3f, 18f, white);

        // The top half again, clipped, so it can take a different colour.
        var top = new GameObject("TopHalf", typeof(RectTransform), typeof(RectMask2D));
        top.transform.SetParent(plus.transform, false);
        var trt = (RectTransform)top.transform;
        trt.anchorMin = new Vector2(0f, 0.5f); trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(-2f, 0f); trt.offsetMax = new Vector2(2f, 2f);
        Image th = Bar(top.transform, "Horizontal", 18f, 3f, white);
        Image tv = Bar(top.transform, "Vertical", 3f, 18f, white);
        foreach (Image b in new[] { th, tv })
        {
            var r = b.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0f);
            r.anchoredPosition = Vector2.zero;
        }
        Image track  = Child(root.transform, "RingTrack", 38f, ring, new Color(0f, 0f, 0f, 0.35f));
        Image fill   = Child(root.transform, "Ring", 38f, ring, new Color(1f, 1f, 1f, 0.95f));
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 0f;

        var c = root.AddComponent<Crosshair>();
        c.plus = plus;
        c.bars = new Graphic[] { h, v };
        c.topBars = new Graphic[] { th, tv };
        c.ringTrack = track;
        c.ring = fill;

        Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("[CrosshairBuilder] Built " + PrefabPath);
    }

    static Image Bar(Transform parent, string name, float width, float height, Color color)
    {
        Image img = Child(parent, name, width, null, color);
        ((RectTransform)img.transform).sizeDelta = new Vector2(width, height);
        return img;
    }

    static Image Child(Transform parent, string name, float size, Sprite sprite, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>An anti-aliased ring, 4/128 of the size thick.</summary>
    static Sprite RingSprite()
    {
        const int size = 128;
        const float thickness = 9f;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float rOuter = size * 0.5f - 1f, rInner = rOuter - thickness;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
            float a = Mathf.Clamp01(rOuter - d + 0.5f) * Mathf.Clamp01(d - rInner + 0.5f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        Directory.CreateDirectory(Path.GetDirectoryName(RingPath));
        File.WriteAllBytes(RingPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(RingPath, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(RingPath);
        imp.textureType = TextureImporterType.Sprite;
        imp.spriteImportMode = SpriteImportMode.Single;
        imp.alphaIsTransparency = true;
        imp.mipmapEnabled = false;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(RingPath);
    }
}
