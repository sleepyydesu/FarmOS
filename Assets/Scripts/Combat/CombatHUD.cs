// Scripts/Combat/CombatHUD.cs
//
// Health bar, potato count, raid banner, hit marker, hurt flash and the
// knocked-out screen.
//
// The look lives in Resources/UI/CombatHUD.prefab, built by
// FarmOS ▸ Combat ▸ Build Combat HUD and editable in the editor. Like the
// crosshair, it is put on the gameplay HUD canvas by InventoryUI.Create.
using UnityEngine;
using UnityEngine.UI;

public class CombatHUD : MonoBehaviour
{
    public static CombatHUD Instance { get; private set; }

    [Header("Health")]
    public CanvasGroup healthGroup;
    public RectTransform healthFill;      // stretched by anchorMax.x
    public Image healthFillImage;
    public Text healthText;
    public Color healthy = new(0.42f, 0.80f, 0.36f);
    public Color hurtColor = new(0.90f, 0.25f, 0.18f);

    [Header("Ammo")]
    public GameObject ammoGroup;
    public Text ammoText;

    [Header("Raid")]
    public CanvasGroup bannerGroup;
    public Text bannerTitle;
    public Text bannerText;
    public GameObject raidGroup;
    public Text raidText;

    [Header("Centre")]
    public CanvasGroup hitMarker;
    public Graphic[] hitMarkerLines;
    public CanvasGroup toastGroup;
    public Text toastText;

    [Header("Full screen")]
    public CanvasGroup hurtFlash;
    public CanvasGroup knockedOut;

    private static readonly Color HeadshotColor = new(1f, 0.74f, 0.10f);
    private static readonly Color KillColor = new(1f, 0.28f, 0.20f);

    private PlayerHealth watching;
    private float shownHealth = 1f, bannerUntil, markerUntil, toastUntil, flash;

    public static CombatHUD Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<CombatHUD>("UI/CombatHUD");
        if (prefab == null) { Debug.LogWarning("[CombatHUD] Resources/UI/CombatHUD.prefab is missing (FarmOS ▸ Combat ▸ Build Combat HUD)."); return null; }
        CombatHUD h = Instantiate(prefab, hudCanvas, false);
        h.name = "CombatHUD";
        h.transform.SetAsFirstSibling();          // under the inventory window
        return h;
    }

    private void Awake()
    {
        Instance = this;
        foreach (CanvasGroup g in new[] { bannerGroup, hitMarker, toastGroup, hurtFlash, knockedOut }) g.alpha = 0f;
        raidGroup.SetActive(false);
        ammoGroup.SetActive(false);
    }

    private void OnDestroy()
    {
        if (watching != null) watching.Hurt -= OnHurt;
        if (Instance == this) Instance = null;
    }

    // ── Called from anywhere ──────────────────────────────────────────────────

    public static void Banner(string title, string text, float seconds)
    {
        if (Instance == null) return;
        Instance.bannerTitle.text = title;
        Instance.bannerText.text = text;
        Instance.bannerUntil = Time.time + seconds;
    }

    public static void Toast(string text)
    {
        if (Instance == null) return;
        Instance.toastText.text = text;
        Instance.toastUntil = Time.time + 1.6f;
    }

    public static void ShowHit(bool headshot, bool killed)
    {
        if (Instance == null) return;
        // The crosshair itself: gold for a headshot, red for a kill, and a
        // headshot that kills is red over gold.
        Color c = killed ? KillColor : headshot ? HeadshotColor : Color.white;
        if (headshot || killed) Crosshair.Flash(c, headshot ? HeadshotColor : c, 0.45f);
        foreach (Graphic g in Instance.hitMarkerLines) g.color = c;
        Instance.markerUntil = Time.time + (headshot || killed ? 0.45f : 0.22f);
        Instance.hitMarker.transform.localScale = Vector3.one * 1.35f;
    }

    private void OnHurt(float amount) => flash = Mathf.Clamp01(flash + 0.35f + amount / 60f);

    // ── Every frame ───────────────────────────────────────────────────────────

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;

        if (watching != PlayerHealth.Local)
        {
            if (watching != null) watching.Hurt -= OnHurt;
            watching = PlayerHealth.Local;
            if (watching != null) { watching.Hurt += OnHurt; shownHealth = watching.Health01; }
        }

        bool show = watching != null && !CreativeMode.IsActiveLocally && !WallpaperWorld.IsActive;
        healthGroup.alpha = Mathf.MoveTowards(healthGroup.alpha, show ? 1f : 0f, dt * 5f);
        if (watching != null)
        {
            float h = watching.Health01;
            shownHealth = Mathf.MoveTowards(shownHealth, h, dt * 1.2f);
            healthFill.anchorMax = new Vector2(shownHealth, 1f);
            healthFillImage.color = Color.Lerp(hurtColor, healthy, Mathf.InverseLerp(0.15f, 0.6f, h));
            healthText.text = Mathf.CeilToInt(watching.Health).ToString();
        }

        int ammo = CombatToolController.Instance != null ? CombatToolController.Instance.AmmoShown : -1;
        if (ammoGroup.activeSelf != ammo >= 0) ammoGroup.SetActive(ammo >= 0);
        if (ammo >= 0) ammoText.text = CreativeMode.IsActiveLocally ? "∞" : ammo.ToString();

        int bots = RaidManager.Instance != null ? RaidManager.Instance.Remaining : 0;
        bool bannerUp = Time.time < bannerUntil;
        bannerGroup.alpha = Mathf.MoveTowards(bannerGroup.alpha, bannerUp ? 1f : 0f, dt * 3f);
        bool counter = bots > 0 && bannerGroup.alpha < 0.05f;
        if (raidGroup.activeSelf != counter) raidGroup.SetActive(counter);
        if (counter) raidText.text = bots == 1 ? "RAID  ·  1 bot left" : $"RAID  ·  {bots} bots left";

        hitMarker.alpha = Mathf.MoveTowards(hitMarker.alpha, Time.time < markerUntil ? 1f : 0f, dt * 9f);
        hitMarker.transform.localScale = Vector3.Lerp(hitMarker.transform.localScale, Vector3.one, dt * 16f);
        toastGroup.alpha = Mathf.MoveTowards(toastGroup.alpha, Time.time < toastUntil ? 1f : 0f, dt * 6f);

        flash = Mathf.MoveTowards(flash, 0f, dt * 1.8f);
        hurtFlash.alpha = flash * 0.55f;
        knockedOut.alpha = Mathf.MoveTowards(knockedOut.alpha, PlayerHealth.LocalKnockedOut ? 1f : 0f, dt * 2.5f);
    }
}
