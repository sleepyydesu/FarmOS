// Scripts/Combat/CombatToolController.cs
//
// The local player's axe, potato cannon and fuel canister: input, the model in
// hand and its animation. Lives on the BuildingSystem object next to FarmToolController;
// everything that matters goes through CombatManager.
//
//   Axe            LMB (hold to keep swinging)  hit the bot, tree or stump in front
//   Potato cannon  LMB (hold to keep firing)    shoot a potato from the backpack
//                  RMB (hold)                   look down the sights: zoomed in, and the shot
//                                               allows for the drop, so it lands on the crosshair
//   Fuel canister  LMB on a fluid tank (any block of it) or an engine: pour it in
//
// The cannon's hopper shows the potatoes you carry: one, two, or three for more.
using UnityEngine;

public class CombatToolController : MonoBehaviour
{
    public static CombatToolController Instance { get; private set; }

    [Header("In the hand, first person (metres from the camera)")]
    public Vector3 axePosition = new(0.34f, -0.42f, 0.62f);
    public Vector3 axeRotation = new(8f, -14f, -6f);
    public float axeScale = 0.85f;
    public Vector3 cannonPosition = new(0.30f, -0.31f, 0.62f);
    public Vector3 cannonRotation = new(0f, -3f, 0f);
    [Tooltip("First person only: full size, the cannon's body fills the corner of the screen.")]
    public float cannonScale = 0.62f;

    [Header("Aiming down the cannon's sights")]
    [Tooltip("Height of the sight line above the model's origin, in the model's own metres.")]
    public float cannonSightHeight = 0.33f;
    [Tooltip("How far ahead of the eye the cannon's grip is held while aiming.")]
    public float cannonAimDistance = 0.45f;
    [Tooltip("The front sight sits this far (m) under the crosshair, so it doesn't cover the target.")]
    public float cannonAimDrop = 0.004f;

    [Header("Fuel canister, first person")]
    public Vector3 canisterPosition = new(0.30f, -0.36f, 0.58f);
    public Vector3 canisterRotation = new(4f, -24f, 0f);
    public float canisterScale = 0.9f;
    [Tooltip("How far away a tank or engine can be poured into (m).")]
    public float pourReach = 4f;

    [Header("In the hand, third person (metres from the player's middle)")]
    public Vector3 thirdPersonPosition = new(0.52f, 0.05f, 0.35f);

    /// <summary>Potatoes the player is carrying, or -1 when the cannon isn't out. For the HUD.</summary>
    public int AmmoShown { get; private set; } = -1;

    /// <summary>The local player has the potato cannon in hand: right-click is for aiming.</summary>
    public static bool CannonSelected
    {
        get
        {
            ItemDefinition item = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedItem : null;
            return item != null && item.toolBehaviour == ToolBehaviour.PotatoCannon;
        }
    }

    private ItemDefinition shownItem;
    private Transform view;
    private float nextUse;
    private float swingStart = -10f;
    private bool swingPending;
    private float recoil;
    private float pourStart = -10f;
    private readonly Transform[] spuds = new Transform[3];

    private const float HitDelay = 0.17f;     // from click to the axe landing

    private void Awake() => Instance = this;
    private void OnDisable() => Clear();

    private void Update()
    {
        AmmoShown = -1;
        InventorySystem inv = InventorySystem.Instance;
        Transform cam = PlayerCamera.Instance != null ? PlayerCamera.Instance.ActiveCameraTransform : null;
        PlayerController player = PlayerController.Instance;

        ItemDefinition item = inv != null ? inv.SelectedItem : null;
        bool combat = item != null && (item.toolBehaviour == ToolBehaviour.Axe || item.toolBehaviour == ToolBehaviour.PotatoCannon ||
                                       item.toolBehaviour == ToolBehaviour.FuelCanister);
        if (!combat || cam == null || player == null || player.IsSeated || PlayerHealth.LocalKnockedOut) { Clear(); return; }

        Show(item);
        if (item.toolBehaviour == ToolBehaviour.PotatoCannon)
        {
            AmmoShown = CountAmmo(item.ammoItem);
            int loaded = CreativeMode.IsActiveLocally ? 3 : Mathf.Min(3, AmmoShown);
            for (int i = 0; i < spuds.Length; i++)
                if (spuds[i] != null && spuds[i].gameObject.activeSelf != i < loaded) spuds[i].gameObject.SetActive(i < loaded);
        }
        if (swingPending && Time.time >= swingStart + HitDelay) { swingPending = false; LandSwing(item, cam, inv.SelectedHotbarIndex); }

        bool free = !UICursorState.WantsPointer && InputManager.Instance != null;
        PlayerCamera.Instance.SetAiming(free && item.toolBehaviour == ToolBehaviour.PotatoCannon && InputManager.Instance.RemoveHeld);
        if (!free) return;
        if (!InputManager.Instance.PlaceHeld || Time.time < nextUse) return;

        if (item.toolBehaviour == ToolBehaviour.FuelCanister)
        {
            if (InputManager.Instance.PlacePressed) Pour(cam, player, inv.SelectedHotbarIndex);
            return;
        }
        if (item.toolBehaviour == ToolBehaviour.Axe) StartSwing(item);
        else if (InputManager.Instance.PlacePressed || AmmoShown > 0 || CreativeMode.IsActiveLocally)
            Fire(item, cam, player, inv.SelectedHotbarIndex);
    }

    // ── Axe ───────────────────────────────────────────────────────────────────

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private void StartSwing(ItemDefinition axe)
    {
        nextUse = Time.time + axe.attackInterval;
        swingStart = Time.time;
        swingPending = true;
    }

    private static void LandSwing(ItemDefinition axe, Transform cam, int hotbar)
    {
        CombatManager cm = CombatManager.Instance;
        if (cm == null) return;

        // The third-person camera stands behind the player: reach that much further.
        float behind = Vector3.Distance(cam.position, Eye(PlayerController.Instance));
        float reach = axe.attackRange + behind;

        // Bots first, with a fat ray, so a swing at a moving bot doesn't need pixel aim.
        int n = Physics.SphereCastNonAlloc(cam.position, 0.35f, cam.forward, hits, reach,
                                           CombatLayers.BotMask, QueryTriggerInteraction.Ignore);
        RaidBot bot = null;
        float best = float.MaxValue;
        Vector3 at = default;
        for (int i = 0; i < n; i++)
        {
            RaidBot b = hits[i].collider.GetComponentInParent<RaidBot>();
            if (b == null || hits[i].distance >= best) continue;
            best = hits[i].distance;
            bot = b;
            at = hits[i].distance <= 0f ? b.transform.position + Vector3.up : hits[i].point;
        }
        if (bot != null) { cm.RequestMelee(bot, at, hotbar); return; }

        if (Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, reach + 0.8f, CombatLayers.ResourceMask))
        {
            HarvestableResource res = hit.collider.GetComponentInParent<HarvestableResource>();
            if (res == null) return;
            CombatManager.LocalBurst(hit.point, CombatManager.Debris.Wood, 3);
            cm.RequestHarvest(res, hotbar, swing: true);
        }
    }

    // ── Fuel canister ─────────────────────────────────────────────────────────

    private void Pour(Transform cam, PlayerController player, int hotbar)
    {
        nextUse = Time.time + 0.6f;
        float behind = Vector3.Distance(cam.position, Eye(player));
        BaseBlock block = Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, pourReach + behind,
                                          LayerMask.GetMask("Block"), QueryTriggerInteraction.Collide)
            ? GridSnap.FindBlock(hit) : null;
        if (block is FluidTankBlock || block is EngineBlock || block is DieselGeneratorBlock)
        {
            FluidManager.Instance?.RequestPourCanister((VehiclePart)block, hotbar);
            pourStart = Time.time;
        }
        else CombatHUD.Toast("Aim at a fluid tank, an engine or a generator to pour");
    }

    // ── Cannon ────────────────────────────────────────────────────────────────

    private void Fire(ItemDefinition gun, Transform cam, PlayerController player, int hotbar)
    {
        nextUse = Time.time + gun.attackInterval;
        if (AmmoShown <= 0 && !CreativeMode.IsActiveLocally) { CombatHUD.Toast("Out of potatoes"); return; }

        Vector3 eye = Eye(player);
        bool aimed = PlayerCamera.Instance.Aim01 > 0.5f;
        Vector3 dir = (aimed ? SightedPoint(cam, player.transform) : AimPoint(cam, player.transform)) - eye;
        if (dir.sqrMagnitude < 0.25f) dir = cam.forward;
        dir = aimed ? Lob(dir, gun.projectileSpeed) : dir.normalized;

        Vector3 muzzle = view != null ? view.TransformPoint(new Vector3(0f, 0.10f, 0.9f)) : eye + dir;
        PotatoProjectile.Launch(eye, dir * gun.projectileSpeed, player.transform, gun, null,
                                authoritative: false, visible: true, muzzle);
        CombatManager.Instance?.RequestFire(eye, dir, hotbar);
        recoil = 1f;
    }

    /// <summary>
    /// The point to land on when aiming down the sights. A bot close to the
    /// crosshair gives the range, so a shot just past its ear isn't lobbed at
    /// the hill behind it; with nothing there the range is capped.
    /// </summary>
    private static Vector3 SightedPoint(Transform cam, Transform self)
    {
        float seen = Vector3.Distance(cam.position, AimPoint(cam, self));
        float range = Mathf.Min(30f, seen);
        if (Physics.SphereCast(cam.position, 0.6f, cam.forward, out RaycastHit near, 60f, CombatLayers.BotMask, QueryTriggerInteraction.Ignore))
        {
            float bot = Vector3.Dot(near.point - cam.position, cam.forward);
            if (seen > bot - 0.8f) range = Mathf.Min(seen, bot + 0.6f);      // unless something stands in front of it
        }
        return cam.position + cam.forward * range;
    }

    /// <summary>Direction to launch in so the potato drops onto a point this far away.</summary>
    private static Vector3 Lob(Vector3 to, float speed)
    {
        Vector3 flat = new(to.x, 0f, to.z);
        float x = flat.magnitude, y = to.y, g = PotatoProjectile.Gravity, v2 = speed * speed;
        if (x < 0.5f) return to.normalized;
        float root = v2 * v2 - g * (g * x * x + 2f * y * v2);
        if (root <= 0f) return to.normalized;                       // out of reach
        float tan = (v2 - Mathf.Sqrt(root)) / (g * x);
        return (flat / x + Vector3.up * tan).normalized;
    }

    /// <summary>What the crosshair is on. In third person the camera looks past the player's own body.</summary>
    private static Vector3 AimPoint(Transform cam, Transform self)
    {
        float best = 120f;
        int n = Physics.RaycastNonAlloc(cam.position, cam.forward, hits, best, CombatLayers.SolidMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].distance < best && !hits[i].collider.transform.IsChildOf(self)) best = hits[i].distance;
        return cam.position + cam.forward * best;
    }

    private static Vector3 Eye(PlayerController player)
    {
        if (PlayerCamera.Instance != null && PlayerCamera.Instance.IsFirstPerson)
            return PlayerCamera.Instance.ActiveCameraTransform.position;
        return player.transform.position + Vector3.up * 0.62f;
    }

    private static int CountAmmo(ItemDefinition ammo)
    {
        PlayerInventory inv = InventorySystem.Local;
        if (inv == null || ammo == null) return 0;
        int n = 0;
        for (int i = 0; i < inv.UnlockedSlotCount; i++)
        {
            ItemStack s = inv.GetSlot(i);
            if (s?.item == ammo) n += s.amount;
        }
        return n;
    }

    // ── The model in hand ─────────────────────────────────────────────────────

    private void Show(ItemDefinition item)
    {
        if (item == shownItem && view != null) return;
        Clear();
        shownItem = item;
        if (item.heldPrefab == null) return;

        GameObject g = Instantiate(item.heldPrefab);
        g.name = $"[Held] {item.itemName}";
        foreach (Collider c in g.GetComponentsInChildren<Collider>()) Destroy(c);
        foreach (Renderer r in g.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        FarmArt.SetLayer(g, LayerMask.NameToLayer("Ignore Raycast"));
        view = g.transform;
        for (int i = 0; i < spuds.Length; i++) spuds[i] = null;
        foreach (Transform t in g.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Spud") && int.TryParse(t.name.Substring(4), out int n) && n >= 1 && n <= 3) spuds[n - 1] = t;
        nextUse = Mathf.Max(nextUse, Time.time + 0.15f);
    }

    private void Clear()
    {
        if (view != null) Destroy(view.gameObject);
        view = null;
        shownItem = null;
        swingPending = false;
        if (PlayerCamera.Instance != null) PlayerCamera.Instance.SetAiming(false);
    }

    private void LateUpdate()
    {
        if (view == null || shownItem == null || PlayerCamera.Instance == null) return;
        Transform cam = PlayerCamera.Instance.ActiveCameraTransform;
        PlayerController player = PlayerController.Instance;
        if (cam == null || player == null) return;

        bool axe = shownItem.toolBehaviour == ToolBehaviour.Axe;
        bool can = shownItem.toolBehaviour == ToolBehaviour.FuelCanister;
        Vector3 pos = axe ? axePosition : can ? canisterPosition : cannonPosition;
        Quaternion rot = Quaternion.Euler(axe ? axeRotation : can ? canisterRotation : cannonRotation);

        if (can)
        {
            // Tip it forward and back.
            float t = (Time.time - pourStart) / 0.7f;
            if (t < 1f)
            {
                float a = Mathf.Sin(t * Mathf.PI) * 55f;
                rot = Quaternion.Euler(a, 0f, -a * 0.3f) * rot;
                pos += new Vector3(-0.08f, 0.05f, 0.05f) * Mathf.Sin(t * Mathf.PI);
            }
        }
        else if (axe)
        {
            float t = (Time.time - swingStart) / Mathf.Max(0.1f, shownItem.attackInterval * 0.9f);
            if (t < 1f)
            {
                // Back, through the target at about HitDelay, and home.
                float a = t < 0.18f ? Mathf.SmoothStep(0f, -38f, t / 0.18f)
                        : t < 0.36f ? Mathf.Lerp(-38f, 78f, (t - 0.18f) / 0.18f)
                                    : Mathf.SmoothStep(78f, 0f, (t - 0.36f) / 0.64f);
                rot = Quaternion.Euler(a, 0f, a * 0.28f) * rot;
                pos += new Vector3(-a * 0.0022f, 0f, Mathf.Max(0f, a) * 0.0022f);
            }
        }
        else
        {
            recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 4f);
            float k = recoil * recoil;
            float aim = Mathf.SmoothStep(0f, 1f, PlayerCamera.Instance.Aim01);
            Vector3 sighted = new(0f, -cannonSightHeight * cannonScale - cannonAimDrop, cannonAimDistance);
            pos = Vector3.Lerp(pos, sighted, aim);
            rot = Quaternion.Slerp(rot, Quaternion.identity, aim);
            k *= Mathf.Lerp(1f, 0.45f, aim);
            pos += new Vector3(0f, 0.02f, -0.16f) * k;
            rot = Quaternion.Euler(-9f * k, 0f, 0f) * rot;
        }

        bool first = PlayerCamera.Instance.IsFirstPerson;
        view.localScale = Vector3.one * (!first ? 1f : axe ? axeScale : can ? canisterScale : cannonScale);
        if (first)
            view.SetPositionAndRotation(cam.TransformPoint(pos), cam.rotation * rot);
        else
        {
            Quaternion yaw = Quaternion.Euler(0f, cam.eulerAngles.y, 0f);
            Quaternion face = axe || can ? yaw : Quaternion.Euler(cam.eulerAngles.x, cam.eulerAngles.y, 0f);
            view.SetPositionAndRotation(player.transform.position + yaw * thirdPersonPosition, face * rot);
        }
    }
}
