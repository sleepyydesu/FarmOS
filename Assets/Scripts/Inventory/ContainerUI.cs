// Scripts/Inventory/ContainerUI.cs
//
// The window you get when you press F on a chest or a vault.
//
// ── TWO PANELS, NOT ONE ───────────────────────────────────────────────────────
//
// The chest and your backpack are drawn as SEPARATE panels with a gap between
// them, not as one continuous grid. It reads as two containers because it IS two
// containers: every drag across that gap is a transfer between two different
// places, and a layout that hides the boundary makes shift-click look like it
// moved an item three slots to the left.
//
// ── IT DRAWS FROM A SERVER SNAPSHOT ───────────────────────────────────────────
//
// Never from the container object. On a client the chest's own slots are empty —
// contents do not replicate — so anything reading the block directly works on
// the host and shows an empty chest to everyone else, which is exactly the kind
// of bug that only turns up when a second person joins.
//
// The description lives in ItemInfoPanel on the left of the screen, shared with
// the backpack window. This file does not draw one.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class ContainerUI : MonoBehaviour
{
    public static ContainerUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.target != null;

    /// <summary>True while this window shows <paramref name="block"/> (a chest lid uses it to open instantly).</summary>
    public static bool IsViewing(Component block) =>
        Instance != null && Instance.target != null && block != null && Instance.target.gameObject == block.gameObject;

    /// <summary>
    /// Frame the window last closed. The F press that closes a chest is still
    /// "pressed" for PlayerInteraction this frame, and the player is still
    /// looking at the chest, so without this it opened again straight away.
    /// </summary>
    public static int LastClosedFrame { get; private set; } = -1;

    /// <summary>The drone-name box has the keyboard (hotkeys must leave letters alone).</summary>
    public static bool IsTextFocused =>
        Instance != null && Instance.nameField != null && Instance.nameField.isFocused;

    // ── Metrics ───────────────────────────────────────────────────────────────
    private const int   Columns = BackpackUpgrades.Columns;
    private const float CellW   = 74f;
    private const float CellH   = 74f;
    private const float GapX    = 8f;
    private const float GapY    = 8f;

    private const float PadX      = 30f;
    private const float HeaderH   = 62f;   // panel top → grid
    private const float FooterH   = 26f;   // grid bottom → panel bottom
    private const float PanelGap  = 16f;   // between the two panels

    /// <summary>Rows of container grid shown before it scrolls.</summary>
    private const int MaxContainerRows = 6;

    /// <summary>Rows of the player's grid shown before it scrolls. Hotbar + backpack.</summary>
    private const int MaxPlayerRows = 5;

    /// <summary>Widgets built for the container. A vault has thousands of slots.</summary>
    private const int MaxDrawnSlots = 300;

    // ── State ─────────────────────────────────────────────────────────────────
    /// <summary>What was opened (a chest, a drone, a pod). Distance and closing follow this.</summary>
    private NetworkObject target;
    /// <summary>Whose slots the grid shows. The same as target, except for a pod: its drone's hold (or nothing).</summary>
    private NetworkObject storageTarget;
    private string title = "Container";
    private int slotCount;

    private readonly Dictionary<int, ItemStack> contents = new();
    private int openedFrame;

    // ── UI ────────────────────────────────────────────────────────────────────
    private RectTransform root;
    private RectTransform containerPanel;
    private RectTransform playerPanel;
    private UIKit.GridView containerGrid;
    private UIKit.GridView playerGrid;
    private Text           titleText;

    private RectTransform containerContent => containerGrid.content;
    private RectTransform playerContent    => playerGrid.content;

    private GameObject accessLabel;
    private RectTransform accessRow;
    private readonly List<Button> accessButtons = new();
    private readonly List<ChestAccessBlock.AccessMode> accessModes = new();

    private readonly List<InventorySlotUI> containerSlots = new();
    private readonly List<InventorySlotUI> playerSlots = new();

    // Drone info (only shown when the window is a drone's cargo hold)
    private const float DroneInfoH = 96f;
    private RectTransform droneInfo;
    private Text droneInfoLeft, droneInfoRight;
    private FarmOS.DroneController drone;
    /// <summary>The window is a Battery or an engine: the info lines are about its cells or fuel.</summary>
    private VehiclePart supply;

    // Battery (its own layout instead of the grid: Resources/UI/BatteryPanel.prefab)
    private const float BatteryPanelH = 300f;
    private const float BatteryInfoH = 54f;   // two lines instead of three
    private BatteryPanel batteryPanel;
    private readonly List<InventorySlotUI> batterySlots = new();
    private readonly int[] batteryFull = new int[BatteryBlock.Columns];
    private readonly float[] batteryInUse = new float[BatteryBlock.Columns];
    private bool ShowsBattery => supply is BatteryBlock && batteryPanel != null;
    private float containerHeaderH = HeaderH;

    // Drone pod (only shown when the window is a pod)
    private const float PodRowH = 122f;
    private FarmOS.ChargingDock pod;
    private RectTransform podRow;
    private Image podSlotIcon;
    private Text podSlotHint;
    private InputField nameField;
    private Text podStatus;
    private RectTransform pickUpButton;
    private string podMessage;
    private float podMessageUntil;

    private int builtSlotCount = -1;
    private int builtPlayerSlots = -1;

    private Sprite slotNormalSprite;
    private Sprite slotHoverSprite;
    private Sprite slotSelectedSprite;

    private static float GridW => UIKit.GridWidth(Columns, CellW, GapX);
    private static float PanelW => GridW + UIKit.BarSpace + PadX * 2f;

    // ══════════════════════════════════════════════════════════════════════════

    private void Awake()
    {
        Instance = this;

        slotNormalSprite   = UIKit.LoadSprite("UI/SlotNormal");
        slotHoverSprite    = UIKit.LoadSprite("UI/SlotHover");
        slotSelectedSprite = UIKit.LoadSprite("UI/SlotSelected");
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        FarmOS.ChargingDock.Message -= OnPodMessage;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void Open(Component containerBlock)
    {
        if (containerBlock == null) return;

        var nob = containerBlock.GetComponent<NetworkObject>()
               ?? containerBlock.GetComponentInParent<NetworkObject>();
        if (nob == null) return;

        InventoryUI.Instance?.SetInventoryOpen(false);

        bool reopen = target == nob && pod != null;

        target = nob;
        pod = nob.GetComponent<FarmOS.ChargingDock>();
        storageTarget = pod != null ? pod.HousedNob : nob;
        title = pod != null ? "Drone Pod" : StorageManager.ContainerNameOf(nob);
        if (!reopen) openedFrame = Time.frameCount;
        slotCount = 0;
        contents.Clear();

        EnsureUI();
        root.gameObject.SetActive(true);
        titleText.text = title.ToUpperInvariant();

        drone = storageTarget != null ? storageTarget.GetComponent<FarmOS.DroneController>() : null;
        podRow.gameObject.SetActive(pod != null);
        supply = nob.GetComponent<VehiclePart>();
        if (supply is not (BatteryBlock or EngineBlock)) supply = null;
        System.Array.Clear(batteryInUse, 0, batteryInUse.Length);
        EnsureBatteryPanel();
        bool info = drone != null || supply != null;
        droneInfo.gameObject.SetActive(info);
        float podH = pod != null ? PodRowH : 0f;
        droneInfo.anchoredPosition = new Vector2(PadX + GridW * 0.5f, -HeaderH - podH - (DroneInfoH - 12f) * 0.5f + 8f);
        containerHeaderH = HeaderH + podH + (supply is BatteryBlock ? BatteryInfoH : info ? DroneInfoH : 0f);
        if (pod != null && nameField != null && !nameField.isFocused)
            nameField.text = drone != null ? drone.droneName : "";
        RefreshDroneInfo();
        RefreshPodRow();

        BuildAccessRow();
        RebuildSlots();

        UICursorState.Refresh();
        if (storageTarget != null) StorageManager.Instance?.RequestOpen(storageTarget);
        else StorageManager.Instance?.RequestClose();
    }

    public void Close()
    {
        if (target == null) return;

        target = null;
        storageTarget = null;
        pod = null;
        drone = null;
        supply = null;
        contents.Clear();
        LastClosedFrame = Time.frameCount;
        if (nameField != null) nameField.DeactivateInputField();
        InventorySlotUI.SetHoveredSlot(null);

        if (root != null) root.gameObject.SetActive(false);

        // Whatever is on the cursor goes home rather than evaporating with the
        // window — the same rule the backpack follows when it closes.
        PlayerInventory.LocalInstance?.ReturnCursorStack();

        StorageManager.Instance?.RequestClose();
        UICursorState.Refresh();
    }

    /// <summary>Applies a server snapshot. Ignores one for a container we are not looking at.</summary>
    public void ApplySnapshot(NetworkObject nob, int count, int[] slotIndices,
                              NetworkItemStack[] netStacks)
    {
        if (nob == null || nob != storageTarget) return;

        slotCount = count;
        contents.Clear();

        if (slotIndices != null && netStacks != null)
        {
            for (int i = 0; i < slotIndices.Length && i < netStacks.Length; i++)
            {
                ItemStack s = netStacks[i].ToItemStack();
                if (s?.item == null) continue;
                contents[slotIndices[i]] = s;
            }
        }

        RebuildSlots();
        RefreshAll();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Update
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        if (target == null) return;

        if (DistanceToTarget() > 8f) { Close(); return; }

        // Typing a drone name: Esc leaves the box, every other key is just text.
        if (IsTextFocused)
        {
            if (UIEscape.TryConsume()) nameField.DeactivateInputField();
            return;
        }

        bool interact = InputManager.Instance != null && InputManager.Instance.InteractPressed;
        bool escape   = Time.frameCount != openedFrame && UIEscape.TryConsume();
        bool inv      = Keyboard.current?.tabKey.wasPressedThisFrame == true;   // the inventory key

        if (Time.frameCount != openedFrame && (interact || escape || inv)) { Close(); return; }

        // A pod whose drone came home, left, went in or came out: show what's there now.
        if (pod != null && pod.HousedNob != storageTarget) { Open(pod); return; }

        RefreshHoveredSlot();
        HandlePointerActions();
        if ((drone != null || supply != null) && Time.frameCount % 10 == 0) RefreshDroneInfo();
        if (pod != null && Time.frameCount % 10 == 0) RefreshPodRow();
    }

    // ── Drone pod ─────────────────────────────────────────────────────────────

    private void OnPodSlotClicked()
    {
        if (pod == null) return;
        ItemStack held = InventorySystem.Instance?.CursorStack;
        bool holdingDrone = held?.item != null && held.item.deployablePrefab != null &&
                            held.item.deployablePrefab.GetComponent<FarmOS.DroneController>() != null;

        if (pod.IsEmpty)
        {
            if (holdingDrone) pod.RequestInsertFromCursor();
            else ShowPodMessage("Hold a drone on the cursor and click here to put it in.");
        }
        else if (held?.item == null) pod.RequestTakeOut();
        else ShowPodMessage("Put down what you're holding first.");
    }

    private void OnNameSubmitted(string text)
    {
        if (pod == null || drone == null) return;
        text = (text ?? "").Trim();
        if (text.Length == 0 || text == drone.droneName) { nameField.text = drone.droneName; return; }
        pod.RequestRename(text);
    }

    private void ShowPodMessage(string text)
    {
        podMessage = text;
        podMessageUntil = Time.unscaledTime + 4f;
        RefreshPodRow();
    }

    private void OnPodMessage(FarmOS.ChargingDock from, string text)
    {
        if (from == pod) ShowPodMessage(text);
    }

    private void RefreshPodRow()
    {
        if (pod == null || podRow == null) return;

        bool has = !pod.IsEmpty;
        ItemDefinition droneItem = FarmOS.ChargingDock.DroneItem();
        podSlotIcon.enabled = has && droneItem != null && droneItem.icon != null;
        if (podSlotIcon.enabled) podSlotIcon.sprite = droneItem.icon;
        podSlotHint.text = has ? "" : "EMPTY";

        nameField.interactable = has && drone != null && drone.IsOwnedByLocal;
        if (!nameField.isFocused) nameField.text = has && drone != null ? drone.droneName : "";
        ((Text)nameField.placeholder).text = has ? "Name this drone" : "No drone inside";
        pickUpButton.gameObject.SetActive(!has);

        string port = pod.PortTargetName();
        string line;
        if (!string.IsNullOrEmpty(podMessage) && Time.unscaledTime < podMessageUntil)
            line = $"<color=#ff8a7a>{podMessage}</color>";
        else if (has)
            line = (port != null ? $"<color=#9aa0a6>PORT</color>  {port} connected" : "<color=#9aa0a6>PORT</color>  <color=#e8b04a>nothing connected</color> · put a chest or item pipe on the blue port")
                 + $"\n<color=#9aa0a6>POWER</color>  {pod.PowerLine()}";
        else
            line = (port != null ? $"<color=#9aa0a6>PORT</color>  {port} connected" : "<color=#9aa0a6>PORT</color>  nothing connected")
                 + $"\n<color=#9aa0a6>POWER</color>  {pod.PowerLine()}";
        podStatus.text = line;
    }

    private void BuildPodRow()
    {
        podRow = UIKit.Rect("Pod", containerPanel, UIKit.TL, UIKit.TL,
            new Vector2(GridW, PodRowH - 16f), new Vector2(PadX + GridW * 0.5f, -HeaderH - (PodRowH - 16f) * 0.5f + 4f));

        // The drone slot
        var slot = UIKit.Img("Drone Slot", podRow, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(CellW, CellH), new Vector2(CellW * 0.5f, 0f), UIKit.SlotWell, true);
        if (slotNormalSprite != null)
        {
            var bg = slot.GetComponent<Image>();
            bg.sprite = slotNormalSprite; bg.type = Image.Type.Sliced; bg.color = Color.white;
        }
        podSlotIcon = UIKit.Icon("Icon", slot, new Vector2(CellW - 16f, CellH - 16f), Vector2.zero);
        podSlotHint = UIKit.Txt("Hint", slot, "EMPTY", 10, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        podSlotHint.color = UIKit.Dim;
        var btn = slot.gameObject.AddComponent<Button>();
        btn.targetGraphic = slot.GetComponent<Image>();
        btn.onClick.AddListener(OnPodSlotClicked);

        // Name
        float x0 = CellW + 18f;
        UIKit.Txt("Name Label", podRow, "NAME", 10, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(60f, 16f), new Vector2(x0 + 30f, -10f)).color = UIKit.Dim;

        var box = UIKit.Img("Name", podRow, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(300f, 34f), new Vector2(x0 + 150f, -38f), new Color(0.05f, 0.05f, 0.055f, 1f), true);
        var phRect = UIKit.Rect("Placeholder", box, Vector2.zero, Vector2.one, new Vector2(-20f, -6f), Vector2.zero);
        var ph = phRect.gameObject.AddComponent<Text>();
        ph.font = UIKit.Font; ph.fontSize = 15; ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(0.45f, 0.45f, 0.47f); ph.alignment = TextAnchor.MiddleLeft; ph.raycastTarget = false;
        var txtRect = UIKit.Rect("Text", box, Vector2.zero, Vector2.one, new Vector2(-20f, -6f), Vector2.zero);
        var txt = txtRect.gameObject.AddComponent<Text>();
        txt.font = UIKit.Font; txt.fontSize = 15; txt.color = Color.white;
        txt.alignment = TextAnchor.MiddleLeft; txt.supportRichText = false;
        nameField = box.gameObject.AddComponent<InputField>();
        nameField.textComponent = txt;
        nameField.placeholder = ph;
        nameField.characterLimit = 24;
        nameField.targetGraphic = box.GetComponent<Image>();
        nameField.transition = Selectable.Transition.None;
        nameField.onEndEdit.AddListener(OnNameSubmitted);

        // Pick up the empty pod
        pickUpButton = UIKit.Img("Pick Up", podRow, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(150f, 30f), new Vector2(-75f, -38f), new Color(0.13f, 0.13f, 0.14f, 1f), true);
        var pt = UIKit.Txt("T", pickUpButton, "PICK UP POD", 11, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        pt.color = UIKit.Muted;
        var pb = pickUpButton.gameObject.AddComponent<Button>();
        pb.targetGraphic = pickUpButton.GetComponent<Image>();
        pb.onClick.AddListener(() => pod?.RequestPickUp());

        // Status / port / messages
        podStatus = UIKit.Txt("Status", podRow, "", 12, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(-(x0), 40f), new Vector2(x0 * 0.5f, 20f));
        podStatus.supportRichText = true;
        podStatus.lineSpacing = 1.2f;

        podRow.gameObject.SetActive(false);
        FarmOS.ChargingDock.Message += OnPodMessage;
    }

    /// <summary>The drone read-out above its cargo grid. Battery and script are only known to the owner.</summary>
    private void RefreshDroneInfo()
    {
        if (supply != null && droneInfoLeft != null) { RefreshSupplyInfo(); return; }
        if (drone == null || droneInfoLeft == null) return;

        bool mine = drone.IsOwnedByLocal;
        string battery = mine
            ? $"{drone.Energy:0.#} / {drone.MaxEnergy:0}" + (drone.IsCharging ? "  (charging)" : drone.IsHome ? "  (in its pod)" : "")
            : "—";

        string status;
        if (!mine) status = "Belongs to another player";
        else if (drone.IsRunning) status = $"Running {drone.RunningFileName}";
        else if (drone.State == FarmOS.Scripting.ScriptState.Failed) status = "Stopped with an error";
        else if (drone.State == FarmOS.Scripting.ScriptState.Finished) status = $"Finished {drone.RunningFileName}";
        else status = "Idle — program it from FarmIDE on your laptop";

        Vector3 p = drone.RelativePosition;
        Vector2Int tile = FarmGrid.WorldToTile(drone.transform.position);

        int items = 0, used = 0;
        foreach (var s in contents.Values) if (s?.item != null) { items += s.amount; used++; }

        droneInfoLeft.text =
            $"<color=#9aa0a6>BATTERY</color>   {battery}\n" +
            $"<color=#9aa0a6>STATUS</color>    {status}\n" +
            $"<color=#9aa0a6>BELOW</color>     {drone.DescribeBelow(true)}";

        droneInfoRight.text =
            $"<color=#9aa0a6>POSITION</color>  {p.x:0.#}, {p.y:0.#}, {p.z:0.#}  (from its pod)\n" +
            $"<color=#9aa0a6>FARM TILE</color> {tile.x}, {tile.y}\n" +
            $"<color=#9aa0a6>CARGO</color>     {items} items · {used}/{DroneCargo.Slots} slots";
    }

    // ── Battery and engines ───────────────────────────────────────────────────

    /// <summary>The battery's own layout, put in the window the first time one is opened.</summary>
    private void EnsureBatteryPanel()
    {
        if (supply is not BatteryBlock || batteryPanel != null) return;
        var prefab = Resources.Load<BatteryPanel>("UI/BatteryPanel");
        if (prefab == null)
        {
            Debug.LogWarning("[ContainerUI] Resources/UI/BatteryPanel.prefab is missing (FarmOS ▸ UI ▸ Build Battery Panel).");
            return;
        }
        batteryPanel = Instantiate(prefab, containerPanel, false);
        batteryPanel.name = "Battery Panel";

        // Slot 0 = empties, 1..5 = the full cells of each column (CellStore).
        for (int i = 0; i <= BatteryBlock.Columns; i++)
        {
            RectTransform holder = i == 0 ? batteryPanel.emptyHolder : batteryPanel.chargedHolders[i - 1];
            InventorySlotUI slot = InventorySlotUI.Build($"B {i}", holder, new Vector2(CellW, CellH), SlotKind.Container, i,
                ContainerStackAt, slotNormalSprite, slotHoverSprite, slotSelectedSprite);
            RectTransform r = slot.RectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            batterySlots.Add(slot);
        }
    }

    /// <summary>From the server, four times a second: how far the cell in use in each column is.</summary>
    public void ApplyCells(NetworkObject nob, byte[] inUse)
    {
        if (nob == null || nob != storageTarget || inUse == null) return;
        for (int i = 0; i < batteryInUse.Length; i++) batteryInUse[i] = i < inUse.Length ? inUse[i] / 254f : 0f;
        if (ShowsBattery) RefreshBatteryPanel();
    }

    private int AmountAt(int slot) => contents.TryGetValue(slot, out ItemStack s) && s?.item != null ? s.amount : 0;

    private void RefreshBatteryPanel()
    {
        for (int i = 0; i < batteryFull.Length; i++) batteryFull[i] = AmountAt(i + 1);
        batteryPanel.Show(batteryFull, batteryInUse, AmountAt(0));
    }

    /// <summary>The two info columns under the title. Counts come from the snapshot, the rest from the mirrored state.</summary>
    private void RefreshSupplyInfo()
    {
        if (supply is BatteryBlock battery)
        {
            PowerLink p = battery.Power;
            string now = p.watts < -0.5f ? $"<color=#7dff9a>Charging with {-p.watts:0} W</color>"
                       : p.watts > 0.5f ? $"<color=#e8b04a>Giving {p.watts:0} W</color>"
                       : p.level >= 0.999f ? "Full" : "Idle";
            droneInfoLeft.text = $"<color=#9aa0a6>NOW</color>       {now}\n<color=#9aa0a6>CHARGED</color>   {p.level * 100f:0.#}% of 100 cells";
            droneInfoRight.text = PartMenuUI.NetworkLine(battery);
        }
        else if (supply is ElectricEngineBlock electric)
        {
            droneInfoLeft.text = $"<color=#9aa0a6>CHARGED</color>   {AmountAt(0)}\n<color=#9aa0a6>IN ENGINE</color> {batteryInUse[0] * 100f:0}% of a cell\n<color=#9aa0a6>RUNS ON</color>   {electric.CurrentFuelName}";
            droneInfoRight.text = $"Holds {CellStore.CellsPerColumn} cells. A charged cell turns empty when the\nengine opens it, and the engine keeps its energy.\nWired to a Battery, it uses that first.";
        }
        else if (supply is EngineBlock engine)
        {
            droneInfoLeft.text = $"<color=#9aa0a6>CANISTERS</color>  {AmountAt(0)} / {CanisterStore.Max}\n<color=#9aa0a6>OWN TANK</color>   {engine.InternalFuel01 * 100f:0}%\n<color=#9aa0a6>RUNS ON</color>    {engine.CurrentFuelName}";
            droneInfoRight.text = "Put Fuel Canisters in. The engine opens the\nnext one when its own tank runs dry.\nWired to a Fluid Tank, it uses that first.";
        }
    }

    private float DistanceToTarget()
    {
        Camera cam = Camera.main;
        if (cam == null || target == null) return 0f;
        return Vector3.Distance(target.transform.position, cam.transform.position);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Layout
    // ══════════════════════════════════════════════════════════════════════════

    private void EnsureUI()
    {
        if (root != null) return;

        InventoryUI.EnsureEventSystem();
        ItemInfoPanel.Create();

        var go = new GameObject("Container UI",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        DontDestroyOnLoad(go);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Below InventoryUI's 50, so the cursor ghost — which lives on the
        // inventory canvas — always draws on top of these slots.
        canvas.sortingOrder = 45;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        root = go.GetComponent<RectTransform>();

        UIKit.Img("Shade", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(0f, 0f, 0f, 0.42f), false);

        BuildContainerPanel();
        BuildPlayerPanel();

        root.gameObject.SetActive(false);
    }

    private void BuildContainerPanel()
    {
        containerPanel = UIKit.Img("Container Panel", root, UIKit.C, UIKit.C,
            new Vector2(PanelW, 300f), Vector2.zero, UIKit.PanelBg, true);

        UIKit.Img("Accent", containerPanel, UIKit.TL, UIKit.TL, new Vector2(4f, 26f),
            new Vector2(PadX, -30f), UIKit.Gold, false);

        titleText = UIKit.Txt("Title", containerPanel, "CONTAINER", 18, FontStyle.Bold,
            TextAnchor.MiddleLeft, UIKit.TL, UIKit.TL, new Vector2(420f, 28f),
            new Vector2(PadX + 222f, -30f));

        containerGrid = UIKit.ScrollGrid("Container Slots", containerPanel, UIKit.TL, UIKit.TL,
            new Vector2(GridW, CellH), Vector2.zero,
            new Vector2(CellW, CellH), new Vector2(GapX, GapY), Columns);

        // Drone read-out: two columns under the title, hidden for chests.
        droneInfo = UIKit.Rect("Drone Info", containerPanel, UIKit.TL, UIKit.TL,
            new Vector2(GridW, DroneInfoH - 12f), new Vector2(PadX + GridW * 0.5f, -HeaderH - (DroneInfoH - 12f) * 0.5f + 8f));
        droneInfoLeft = UIKit.Txt("Left", droneInfo, "", 13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 0f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
        droneInfoRight = UIKit.Txt("Right", droneInfo, "", 13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0.5f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        droneInfoLeft.supportRichText = droneInfoRight.supportRichText = true;
        droneInfoLeft.lineSpacing = droneInfoRight.lineSpacing = 1.25f;
        droneInfo.gameObject.SetActive(false);

        BuildPodRow();

        accessRow = UIKit.Rect("Access", containerPanel, UIKit.TR, UIKit.TR,
            new Vector2(420f, 26f), new Vector2(-(PadX + 210f), -30f));

        var layout = accessRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 5f;
        layout.childAlignment = TextAnchor.MiddleRight;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }

    private void BuildPlayerPanel()
    {
        playerPanel = UIKit.Img("Player Panel", root, UIKit.C, UIKit.C,
            new Vector2(PanelW, 300f), Vector2.zero, UIKit.PanelBg, true);

        UIKit.Img("Accent", playerPanel, UIKit.TL, UIKit.TL, new Vector2(4f, 26f),
            new Vector2(PadX, -30f), new Color(0.55f, 0.58f, 0.62f), false);

        UIKit.Txt("Title", playerPanel, "BACKPACK", 18, FontStyle.Bold, TextAnchor.MiddleLeft,
            UIKit.TL, UIKit.TL, new Vector2(420f, 28f), new Vector2(PadX + 222f, -30f))
            .color = new Color(0.82f, 0.82f, 0.84f);

        UIKit.Txt("Hint", playerPanel, "SHIFT+CLICK TO MOVE A WHOLE STACK   ·   F OR ESC TO CLOSE",
            10, FontStyle.Bold, TextAnchor.MiddleRight,
            UIKit.TR, UIKit.TR, new Vector2(520f, 20f), new Vector2(-(PadX + 260f), -30f))
            .color = UIKit.Dim;

        playerGrid = UIKit.ScrollGrid("Player Slots", playerPanel, UIKit.TL, UIKit.TL,
            new Vector2(GridW, CellH), Vector2.zero,
            new Vector2(CellW, CellH), new Vector2(GapX, GapY), Columns);
    }

    /// <summary>
    /// Sizes both panels to their own row counts and stacks them with a gap.
    ///
    /// Done together because the pair has to stay centred as a unit: sizing them
    /// independently and anchoring each to the middle would overlap them, and
    /// anchoring to the top would leave the backpack dangling off the bottom when
    /// the container is small.
    /// </summary>
    private void LayoutPanels()
    {
        int containerRows = Mathf.Clamp(
            Mathf.CeilToInt(Mathf.Min(slotCount, MaxDrawnSlots) / (float)Columns),
            1, MaxContainerRows);

        int playerRows = Mathf.Clamp(
            Mathf.CeilToInt(InventorySystem.UnlockedSlotCount / (float)Columns),
            1, ShowsBattery ? MaxPlayerRows - 1 : MaxPlayerRows);   // a battery is tall: leave the hotbar free

        float cH = UIKit.GridHeight(containerRows * Columns, Columns, CellH, GapY);
        if (ShowsBattery) cH = BatteryPanelH;
        if (pod != null && storageTarget == null) cH = 0f;   // an empty pod has no hold to show
        float pH = UIKit.GridHeight(playerRows * Columns, Columns, CellH, GapY);

        float containerH = containerHeaderH + cH + FooterH;
        float playerH    = HeaderH + pH + FooterH;
        float totalH     = containerH + PanelGap + playerH;

        // Top of the stack, measured from the screen centre.
        float top = totalH * 0.5f;

        containerPanel.sizeDelta = new Vector2(PanelW, containerH);
        containerPanel.anchoredPosition = new Vector2(0f, top - containerH * 0.5f);

        playerPanel.sizeDelta = new Vector2(PanelW, playerH);
        playerPanel.anchoredPosition = new Vector2(0f, top - containerH - PanelGap - playerH * 0.5f);

        float gx = PadX + (GridW + UIKit.BarSpace) * 0.5f;

        containerGrid.area.gameObject.SetActive(!ShowsBattery);
        if (batteryPanel != null)
        {
            batteryPanel.gameObject.SetActive(ShowsBattery);
            ((RectTransform)batteryPanel.transform).anchoredPosition = new Vector2(PadX, -containerHeaderH);
        }

        containerGrid.SetGridSize(new Vector2(GridW, cH));
        containerGrid.SetPosition(new Vector2(gx, -containerHeaderH - cH * 0.5f));

        playerGrid.SetGridSize(new Vector2(GridW, pH));
        playerGrid.SetPosition(new Vector2(gx, -HeaderH - pH * 0.5f));
    }

    /// <summary>
    /// The pipe-access mode buttons, but only on blocks that HAVE an access
    /// point. A plain chest showing a disabled Push/Auto/Pull row would suggest
    /// it is one wire away from being on the network, and it is not — that is the
    /// whole distinction the hatch variant exists to draw.
    /// </summary>
    private void BuildAccessRow()
    {
        foreach (var b in accessButtons) if (b != null) Destroy(b.gameObject);
        accessButtons.Clear();
        accessModes.Clear();
        if (accessLabel != null) { Destroy(accessLabel); accessLabel = null; }

        bool hasAccess = target != null &&
            (target.TryGetComponent(out VaultPortBlock _) || target.TryGetComponent(out ChestAccessBlock _));

        accessRow.gameObject.SetActive(hasAccess);
        if (!hasAccess) return;

        var label = UIKit.Txt("Label", accessRow, "PIPES", 10, FontStyle.Bold,
            TextAnchor.MiddleRight, UIKit.C, UIKit.C, new Vector2(52f, 22f), Vector2.zero);
        label.color = UIKit.Dim;
        accessLabel = label.gameObject;

        foreach (ChestAccessBlock.AccessMode m in
                 System.Enum.GetValues(typeof(ChestAccessBlock.AccessMode)))
        {
            var captured = m;
            var rect = UIKit.Img($"Mode {m}", accessRow, UIKit.C, UIKit.C,
                new Vector2(70f, 22f), Vector2.zero, new Color(0.13f, 0.13f, 0.14f, 1f), true);

            var txt = UIKit.Txt("T", rect, m.ToString().ToUpperInvariant(), 10, FontStyle.Bold,
                TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            txt.color = UIKit.Muted;

            var btn = rect.gameObject.AddComponent<Button>();
            btn.targetGraphic = rect.GetComponent<Image>();
            btn.onClick.AddListener(() =>
                StorageManager.Instance?.RequestSetAccessMode(target, captured));

            accessButtons.Add(btn);
            accessModes.Add(captured);
        }

        RefreshAccessRow();
    }

    private void RefreshAccessRow()
    {
        if (target == null || accessButtons.Count == 0) return;

        ChestAccessBlock.AccessMode current;
        if (target.TryGetComponent(out VaultPortBlock port)) current = port.mode;
        else if (target.TryGetComponent(out ChestAccessBlock chest)) current = chest.mode;
        else return;

        for (int i = 0; i < accessButtons.Count; i++)
        {
            bool isCurrent = accessModes[i] == current;

            if (accessButtons[i].targetGraphic is Image img)
                img.color = isCurrent ? UIKit.Gold : new Color(0.13f, 0.13f, 0.14f, 1f);

            var txt = accessButtons[i].GetComponentInChildren<Text>();
            if (txt != null)
                txt.color = isCurrent ? new Color(0.08f, 0.08f, 0.08f) : UIKit.Muted;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Slots
    // ══════════════════════════════════════════════════════════════════════════

    private void RebuildSlots()
    {
        EnsurePlayerSlots();

        int want = Mathf.Clamp(slotCount, 0, MaxDrawnSlots);
        if (builtSlotCount != want)
        {
            builtSlotCount = want;

            while (containerSlots.Count < want)
            {
                int index = containerSlots.Count;
                containerSlots.Add(InventorySlotUI.Build($"C {index}", containerContent,
                    new Vector2(CellW, CellH), SlotKind.Container, index, ContainerStackAt,
                    slotNormalSprite, slotHoverSprite, slotSelectedSprite));
            }

            for (int i = 0; i < containerSlots.Count; i++)
                containerSlots[i].gameObject.SetActive(i < want);
        }

        LayoutPanels();
        RefreshAll();
        RefreshDroneInfo();
    }

    /// <summary>
    /// Only the UNLOCKED player slots get a widget, rebuilt if an upgrade lands
    /// while a chest is open.
    /// </summary>
    private void EnsurePlayerSlots()
    {
        var inv = InventorySystem.Instance;
        if (inv == null) return;

        int want = InventorySystem.UnlockedSlotCount;
        if (builtPlayerSlots == want) return;
        builtPlayerSlots = want;

        for (int i = playerContent.childCount - 1; i >= 0; i--)
            Destroy(playerContent.GetChild(i).gameObject);
        playerSlots.Clear();

        for (int i = 0; i < want; i++)
        {
            int index = i;
            playerSlots.Add(InventorySlotUI.Build($"P {index}", playerContent,
                new Vector2(CellW, CellH), SlotKind.Player, index, inv.GetSlot,
                slotNormalSprite, slotHoverSprite, slotSelectedSprite));
        }
    }

    private ItemStack ContainerStackAt(int index) =>
        contents.TryGetValue(index, out var s) ? s : null;

    // ══════════════════════════════════════════════════════════════════════════
    //  Interaction
    // ══════════════════════════════════════════════════════════════════════════

    private void RefreshHoveredSlot()
    {
        if (Mouse.current == null) return;
        Vector2 mp = Mouse.current.position.ReadValue();

        InventorySlotUI hovered = (ShowsBattery ? PickAny(batterySlots, mp) : Pick(containerSlots, mp, containerGrid))
                               ?? Pick(playerSlots, mp, playerGrid);

        InventorySlotUI.SetHoveredSlot(hovered);
    }

    private static InventorySlotUI Pick(List<InventorySlotUI> slots, Vector2 mp, UIKit.GridView grid)
    {
        // A scrolled-away slot's rect can still contain the pointer even though
        // the mask has clipped it off screen. Test the viewport first or you can
        // click an item you cannot see.
        return grid.Contains(mp) ? PickAny(slots, mp) : null;
    }

    private static InventorySlotUI PickAny(List<InventorySlotUI> slots, Vector2 mp)
    {
        foreach (var s in slots)
        {
            if (s == null || !s.gameObject.activeInHierarchy) continue;
            if (RectTransformUtility.RectangleContainsScreenPoint(s.RectTransform, mp)) return s;
        }
        return null;
    }

    private void HandlePointerActions()
    {
        if (Mouse.current == null || target == null) return;
        if (storageTarget == null && pod == null) return;

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        if (hovered == null || hovered.IsLocked) return;

        bool left  = Mouse.current.leftButton.wasPressedThisFrame;
        bool right = Mouse.current.rightButton.wasPressedThisFrame;
        if (!left && !right) return;

        bool shift = Keyboard.current != null &&
            (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

        var storage = StorageManager.Instance;
        if (storage == null) return;

        if (hovered.IsContainerSlot)
        {
            if (storageTarget == null) return;
            if (left && shift) storage.RequestQuickMoveToPlayer(storageTarget, hovered.SlotIndex);
            else if (left)     storage.RequestContainerClick(storageTarget, hovered.SlotIndex, false);
            else if (right)    storage.RequestContainerClick(storageTarget, hovered.SlotIndex, true);
            return;
        }

        if (hovered.IsPlayerSlot)
        {
            if (left && shift) QuickMoveToContainer(hovered.SlotIndex);
            else if (left)     InventorySystem.Instance?.HandleLeftClick(hovered.SlotIndex);
            else if (right)    InventorySystem.Instance?.HandleRightClick(hovered.SlotIndex);
        }
    }

    /// <summary>
    /// Shift + click on one of the player's slots while a container is open.
    /// Called from InventorySystem too, so the gesture behaves the same whether
    /// the click landed on this window's grid or on the hotbar.
    /// </summary>
    public void QuickMoveToContainer(int playerSlotIndex)
    {
        if (storageTarget == null) return;
        StorageManager.Instance?.RequestQuickMoveToContainer(storageTarget, playerSlotIndex);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Refresh
    // ══════════════════════════════════════════════════════════════════════════

    private void RefreshAll()
    {
        foreach (var s in containerSlots) if (s.gameObject.activeInHierarchy) s.Refresh();
        foreach (var s in playerSlots) s.Refresh();
        if (ShowsBattery)
        {
            foreach (var s in batterySlots) s.Refresh();
            RefreshBatteryPanel();
        }

        RefreshAccessRow();
    }
}
