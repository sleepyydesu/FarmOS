// Assets/Editor/ItemIconGenerator.cs
//
// Renders every item's prefab into an icon sprite:
//   FarmOS ▸ Items ▸ Generate Missing Item Icons
//   FarmOS ▸ Items ▸ Regenerate ALL Item Icons
//
// ── WHY THIS EXISTS ───────────────────────────────────────────────────────────
//
// Eighteen of the twenty-one registered items had no icon, because every one of
// them is a procedurally built block rather than hand-drawn art. InventorySlotUI
// falls back to a two-letter abbreviation when an item has no sprite, which at
// slot size is a few grey pixels — so the inventory looked EMPTY while the
// description panel (which shows the name as text) looked fine. That is not a UI
// bug; the items genuinely had nothing to draw.
//
// The fix is to draw them. Every block already has a prefab that is exactly what
// the thing looks like, so the icon is a render of it rather than a new asset
// somebody has to author.
//
// ── THE TWO-BACKGROUND TRICK ──────────────────────────────────────────────────
//
// Getting a transparent cutout out of a camera is unreliable: URP will happily
// write alpha = 1 across the whole target depending on pipeline settings, and
// then every icon is a coloured square. So each item is rendered TWICE, once on
// black and once on white, and the alpha is recovered from the difference:
//
//     alpha  = 1 - (white - black)          per channel, take the max
//     colour = black / alpha                un-premultiply
//
// Where the object is opaque the two renders agree and alpha is 1. Where nothing
// was drawn they differ by the full background and alpha is 0. This needs no
// cooperation from the render pipeline at all, which is the point.
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class ItemIconGenerator
{
    const string IconDir  = "Assets/Resources/ItemIcons";
    const int    IconSize = 128;

    /// <summary>Layer the staging objects are put on so the icon camera sees nothing else.</summary>
    const int StagingLayer = 31;

    [MenuItem("FarmOS/Items/Generate Missing Item Icons")]
    public static void GenerateMissing() => Generate(onlyMissing: true);

    [MenuItem("FarmOS/Items/Regenerate ALL Item Icons")]
    public static void GenerateAll() => Generate(onlyMissing: false);

    static void Generate(bool onlyMissing)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
        if (registry == null)
        {
            Debug.LogError("[ItemIconGenerator] No ItemRegistry at Assets/Resources/ItemRegistry.asset");
            return;
        }

        EnsureFolder();

        var rig = new Rig();
        int made = 0, skipped = 0;

        try
        {
            foreach (ItemDefinition item in registry.items)
            {
                if (item == null) continue;
                if (onlyMissing && item.icon != null) { skipped++; continue; }

                // A stand-in model first: tools with nothing to photograph, and
                // blocks whose real look is built at runtime (chest, vault,
                // pipes, tank) where the prefab only holds placeholder boxes.
                GameObject stand  = IconModels.Build(item);
                GameObject source = stand != null ? stand : SourcePrefabFor(item);
                if (source == null) { skipped++; continue; }

                Texture2D tex;
                try { tex = rig.Render(source); }
                finally { if (stand != null) Object.DestroyImmediate(stand); }
                if (tex == null) { skipped++; continue; }

                // A broken render (the pipeline failing, nothing in frame) comes
                // out fully transparent. Never let that replace a good icon.
                if (IsBlank(tex))
                {
                    Debug.LogWarning($"[ItemIconGenerator] {item.name}: render came out empty — kept the old icon.");
                    Object.DestroyImmediate(tex);
                    skipped++;
                    continue;
                }

                string path = $"{IconDir}/{item.name}.png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);

                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                ApplySpriteSettings(path);

                item.icon = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                EditorUtility.SetDirty(item);
                made++;
            }
        }
        finally
        {
            rig.Dispose();
            IconModels.ReleaseMaterials();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"[ItemIconGenerator] {made} icon(s) generated, {skipped} skipped. " +
                  $"Icons live in {IconDir}.");
    }

    /// <summary>
    /// What to photograph. The placed block first, since that is what the player
    /// is actually going to put in the world; the held model only if there is no
    /// block. An item with neither gets no icon and keeps its letter fallback.
    /// </summary>
    static GameObject SourcePrefabFor(ItemDefinition item)
    {
        // A bot capsule looks like the capsule, not like the bot that comes out.
        if (item.deployablePrefab != null && item.deployablePrefab.GetComponent<RaidBot>() != null && item.heldPrefab != null)
            return item.heldPrefab;

        // Some blocks and held items swap their placeholder for a Blender model
        // at runtime (FarmArt, named after the prefab). The prefab alone would
        // photograph the placeholder box, so use the model when there is one.
        foreach (GameObject p in new[] { item.blockPrefab, item.deployablePrefab, item.heldPrefab })
        {
            if (p == null) continue;
            GameObject art = FarmArt.Get(p.name);
            if (art != null) return art;
        }

        if (item.blockPrefab      != null) return item.blockPrefab;
        if (item.deployablePrefab != null) return item.deployablePrefab;
        if (item.heldPrefab       != null) return item.heldPrefab;
        return null;
    }

    static bool IsBlank(Texture2D tex)
    {
        foreach (Color32 c in tex.GetPixels32()) if (c.a > 8) return false;
        return true;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(IconDir))
            AssetDatabase.CreateFolder("Assets/Resources", "ItemIcons");
    }

    static void ApplySpriteSettings(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;

        importer.textureType         = TextureImporterType.Sprite;
        importer.spriteImportMode    = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled       = false;
        importer.filterMode          = FilterMode.Bilinear;
        importer.textureCompression  = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  The rig
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A camera, two lights and a render target, built once and reused for every
    /// item. Everything is HideAndDontSave so a crash mid-run cannot leave debris
    /// in the user's scene, and nothing is ever marked dirty.
    /// </summary>
    sealed class Rig
    {
        readonly GameObject root;
        readonly Camera cam;
        readonly RenderTexture rt;

        public Rig()
        {
            root = new GameObject("~IconRig") { hideFlags = HideFlags.HideAndDontSave };

            var camGo = new GameObject("Cam") { hideFlags = HideFlags.HideAndDontSave };
            camGo.transform.SetParent(root.transform, false);

            cam = camGo.AddComponent<Camera>();
            cam.orthographic      = true;
            cam.clearFlags        = CameraClearFlags.SolidColor;
            cam.cullingMask       = 1 << StagingLayer;
            cam.allowHDR          = false;
            cam.allowMSAA         = true;
            cam.enabled           = false;   // rendered by hand, never per-frame

            // Three-quarter view, the angle every voxel game uses for item icons
            // because it shows a top, a front and a side in one image.
            camGo.transform.rotation = Quaternion.Euler(30f, 45f, 0f);

            AddLight(new Vector3(40f, -20f, 0f), 1.15f);
            AddLight(new Vector3(-15f, 160f, 0f), 0.45f);
            // Fill from the camera's side so the faces turned away from the key
            // light read as a darker shade of the colour, not as black.
            AddLight(new Vector3(30f, 45f, 0f), 0.55f);

            rt = new RenderTexture(IconSize, IconSize, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                useMipMap = false,
            };
        }

        void AddLight(Vector3 euler, float intensity)
        {
            var go = new GameObject("Light") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(root.transform, false);
            go.transform.rotation = Quaternion.Euler(euler);

            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << StagingLayer;
        }

        public Texture2D Render(GameObject prefab)
        {
            GameObject instance = Object.Instantiate(prefab);
            instance.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                PrepareInstance(instance);

                if (!TryGetBounds(instance, out Bounds bounds)) return null;

                // Frame it by what the camera actually sees. The old version sized
                // the view from the bounds' diagonal, which cut the corners off
                // every block and pushed tall things (hoe, wheat) out of the top.
                // Project the eight corners of the bounds onto the view plane,
                // centre on that rectangle and fit its longer side, plus a margin
                // so nothing touches the edge of the slot.
                Quaternion inv = Quaternion.Inverse(cam.transform.rotation);
                Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
                Vector2 max = new Vector2(float.MinValue, float.MinValue);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                        (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 v = inv * corner;
                    min = Vector2.Min(min, v);
                    max = Vector2.Max(max, v);
                }
                Vector2 mid = (min + max) * 0.5f;
                float half = Mathf.Max(max.x - min.x, max.y - min.y) * 0.5f;

                cam.orthographicSize = Mathf.Max(0.05f, half * 1.12f);
                cam.transform.position = cam.transform.rotation * new Vector3(mid.x, mid.y, 0f)
                                       - cam.transform.forward * 100f
                                       + cam.transform.forward * Vector3.Dot(bounds.center, cam.transform.forward);
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 500f;

                Texture2D onBlack = Shoot(Color.black);
                Texture2D onWhite = Shoot(Color.white);

                Texture2D result = Composite(onBlack, onWhite);

                Object.DestroyImmediate(onBlack);
                Object.DestroyImmediate(onWhite);
                return result;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// Strips everything that would interfere and moves the whole hierarchy
        /// onto the staging layer. Colliders and rigidbodies are irrelevant to a
        /// photograph, and a script running Awake in the editor is a good way to
        /// have a prefab mutate itself while being rendered.
        /// </summary>
        static void PrepareInstance(GameObject instance)
        {
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            foreach (var mb in instance.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null) mb.enabled = false;

            foreach (var c in instance.GetComponentsInChildren<Collider>(true))
                if (c != null) c.enabled = false;

            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = StagingLayer;

            // Some blocks ship with their placeholder mesh switched off because a
            // generated shell replaces it at runtime. There is no runtime here, so
            // a disabled renderer would photograph as nothing at all.
            // A renderer with no material at all (a baked copy of runtime art
            // whose materials weren't saved) would come out bright magenta.
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = HasAnyMaterial(r);
        }

        static bool HasAnyMaterial(Renderer r)
        {
            foreach (Material m in r.sharedMaterials) if (m != null) return true;
            return false;
        }

        static bool TryGetBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            bool any = false;

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        Texture2D Shoot(Color background)
        {
            cam.backgroundColor = background;
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;

            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false, true);
            tex.ReadPixels(new Rect(0, 0, IconSize, IconSize), 0, 0);
            tex.Apply();

            RenderTexture.active = prev;
            cam.targetTexture = null;
            return tex;
        }

        /// <summary>Recovers alpha from the black/white pair. See the header note.</summary>
        static Texture2D Composite(Texture2D onBlack, Texture2D onWhite)
        {
            Color[] b = onBlack.GetPixels();
            Color[] w = onWhite.GetPixels();
            var outPx = new Color[b.Length];

            for (int i = 0; i < b.Length; i++)
            {
                // Where the object covered the pixel the two renders agree, so the
                // difference is zero and alpha is 1. Where it did not, they differ
                // by the full background and alpha is 0. Taking the max across
                // channels keeps thin coloured edges from going semi-transparent.
                float d = Mathf.Max(w[i].r - b[i].r, Mathf.Max(w[i].g - b[i].g, w[i].b - b[i].b));
                float a = Mathf.Clamp01(1f - d);

                if (a <= 0.004f) { outPx[i] = new Color(0f, 0f, 0f, 0f); continue; }

                // The black render is the colour already multiplied by alpha.
                outPx[i] = new Color(
                    Mathf.Clamp01(b[i].r / a),
                    Mathf.Clamp01(b[i].g / a),
                    Mathf.Clamp01(b[i].b / a),
                    a);
            }

            var result = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            result.SetPixels(outPx);
            result.Apply();
            return result;
        }

        public void Dispose()
        {
            if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
            if (root != null) Object.DestroyImmediate(root);
        }
    }
}
