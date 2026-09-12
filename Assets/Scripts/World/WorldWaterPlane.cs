// Scripts/World/WorldWaterPlane.cs
// Manages the world water surface and the swim trigger volume.
//
// Two modes:
//   1. SeaVisual prefab (recommended) — instantiates the Boat Attack Water System
//      prefab at the correct Y and XZ scale. Gives waves, foam, depth fade.
//   2. Fallback flat quad + material — used when no prefab is assigned.
//
// The BoxCollider trigger for swimming is always added regardless of mode.
using UnityEngine;

public class WorldWaterPlane : MonoBehaviour
{
    [Header("Boat Attack Water (recommended)")]
    [Tooltip("Drag the SeaVisual prefab from Packages → Water System here. " +
             "Leave empty to fall back to a flat quad with the material below.")]
    public GameObject seaVisualPrefab;

    [Header("Fallback flat water")]
    [Tooltip("Used only when seaVisualPrefab is not assigned.")]
    public Material waterMaterial;

    [Header("Settings")]
    [Tooltip("Extra world units beyond worldBorderRadius so water always reaches the horizon.")]
    public float edgePadding = 500f;

    private GameObject _seaVisualInstance;
    private bool _built;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Start()
    {
        if (TerrainManager.Instance == null)
        {
            Debug.LogWarning("WorldWaterPlane: TerrainManager not ready — Build() will be called by WorldGenerator.");
            return;
        }
        Build();
    }

    /// <summary>Called by WorldGenerator after terrain is fully generated.</summary>
    public void Build()
    {
        if (_built) return;
        _built = true;
        var tm  = TerrainManager.Instance;
        float y = tm.terrainSettings.waterLevel;
        float r = tm.worldBorderRadius + edgePadding;

        if (seaVisualPrefab != null)
            BuildSeaVisual(y, r);
        else
            BuildFallbackQuad(y, r);

        AddSwimTrigger(y, r);
    }

    // ── Sea Visual (Boat Attack) ───────────────────────────────────────────────

    private void BuildSeaVisual(float waterY, float radius)
    {
        if (_seaVisualInstance != null)
            Destroy(_seaVisualInstance);

        // Parent under this object so the visual + swim trigger stay together and the
        // instance clearly lives in the scene.
        // Instantiate first, parent second. Instantiate(prefab, parent) throws
        // "Cannot instantiate objects with a parent which is persistent" and
        // silently drops the parent whenever this object happens to live in a
        // persistent (DontDestroyOnLoad) scene at generation time — which then
        // reinterprets the localPosition below as a world position.
        _seaVisualInstance = Instantiate(seaVisualPrefab);
        _seaVisualInstance.transform.SetParent(transform, false);
        _seaVisualInstance.name = "SeaVisual";

        // IMPORTANT: Do NOT scale SeaVisual to cover the world radius.
        // The Boat Attack Water component renders an "infinite" ocean that is re-centered
        // on the camera every frame (Water.BeginCameraRendering uses Graphics.DrawMesh at a
        // camera-relative, quantized position). Scaling the transform stretches that mesh —
        // with the prefab's unit-sized block meshes the old auto-scale blew up to thousands
        // of units, spacing the vertices so far apart that the water was effectively invisible
        // near the player. Keeping scale = 1 lets the ocean render correctly everywhere.
        _seaVisualInstance.transform.localPosition = new Vector3(0f, waterY, 0f);
        _seaVisualInstance.transform.localScale    = Vector3.one;

        Debug.Log($"[WorldWaterPlane] SeaVisual spawned at Y={waterY} (infinite camera-relative ocean, scale 1).");
    }

    // ── Fallback flat quad ─────────────────────────────────────────────────────

    private void BuildFallbackQuad(float waterY, float radius)
    {
        transform.position = new Vector3(0f, waterY, 0f);

        var mf = gameObject.GetComponent<MeshFilter>();
        if (mf == null) mf = gameObject.AddComponent<MeshFilter>();
        mf.mesh = BuildQuadMesh(radius * 2f);

        var mr = gameObject.GetComponent<MeshRenderer>();
        if (mr == null) mr = gameObject.AddComponent<MeshRenderer>();
        mr.material         = waterMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        Debug.LogWarning("[WorldWaterPlane] Using fallback flat water — assign SeaVisual prefab for waves and foam.");
    }

    private static Mesh BuildQuadMesh(float size)
    {
        float h = size * 0.5f;
        var m = new Mesh { name = "WaterPlane" };
        m.vertices  = new[] { new Vector3(-h,0,h), new Vector3(h,0,h), new Vector3(h,0,-h), new Vector3(-h,0,-h) };
        m.triangles = new[] { 0,1,2, 0,2,3 };
        m.uv        = new[] { new Vector2(0,1), new Vector2(1,1), new Vector2(1,0), new Vector2(0,0) };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // ── Swim trigger ──────────────────────────────────────────────────────────

    private void AddSwimTrigger(float waterY, float radius)
    {
        // Reuse existing BoxCollider if present, otherwise add one.
        var trigger = GetComponent<BoxCollider>() ?? gameObject.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.size   = new Vector3(radius * 2f, 200f, radius * 2f);
        trigger.center = new Vector3(0f, waterY - 100f, 0f);
    }

    // ── Swim callbacks ────────────────────────────────────────────────────────

    public static bool IsUnderwater { get; private set; }

    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player")) IsUnderwater = true;
    }

    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player")) IsUnderwater = false;
    }
}
