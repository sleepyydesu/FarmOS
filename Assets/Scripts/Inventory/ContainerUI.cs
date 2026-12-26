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
// The look is Resources/UI/ContainerWindow.prefab (see ContainerView), built by
// FarmOS ▸ UI ▸ Build In-Game UI and editable in prefab mode. Only slots are added
// here. The item card (ItemInfoPanel) and the hotbar belong to the InventoryUI
// canvas; the card moves over while this window is open.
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
        Instance != null && Instance.view != null && Instance.view.nameField.isFocused;

    private const int Columns = BackpackUpgrades.Columns;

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
    private ContainerView view;

    public static RectTransform InfoHolder => Instance != null && Instance.view != null ? Instance.view.infoHolder : null;

    /// <summary>The board beside the window that holds the item card.</summary>
    public static void ShowInfoBoard(bool show)
    {
        if (Instance != null && Instance.view != null && Instance.view.infoBoard.activeSelf != show)
            Instance.view.infoBoard.SetActive(show);
    }

    private readonly List<InventorySlotUI> containerSlots = new();
    private readonly List<InventorySlotUI> playerSlots = new();

    // Drone info (only shown when the window is a drone's cargo hold)
    private const float InfoH = 98f;      // two rows of read-outs, for a drone that is out
    private const float InfoRowH = 54f;   // one row
    private FarmOS.DroneController drone;
    /// <summary>The window is a Battery or an engine: the info lines are about its cells or fuel.</summary>
    private VehiclePart supply;

    // Battery (its own layout instead of the grid: Resources/UI/BatteryPanel.prefab)
    private const float BatteryPanelH = 300f;
    private BatteryPanel batteryPanel;
    private readonly List<InventorySlotUI> batterySlots = new();
    private readonly int[] batteryFull = new int[BatteryBlock.Columns];
    private readonly float[] batteryInUse = new float[BatteryBlock.Columns];
    private bool ShowsBattery => supply is BatteryBlock && batteryPanel != null;
    /// <summary>Height used above the grid by the pod row and the read-out.</summary>
    private float extraH;

    // Drone pod (only shown when the window is a pod)
    private const float PodRowH = 132f;
    private FarmOS.ChargingDock pod;
    private string podMessage;
    private float podMessageUntil;

    private int builtSlotCount = -1;
    private int builtPlayerSlots = -1;

    // ══════════════════════════════════════════════════════════════════════════

    private void Awake()
    {
        Instance = this;
        FarmOS.ChargingDock.Message += OnPodMessage;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        FarmOS.ChargingDock.Message -= OnPodMessage;
        if (view != null) Destroy(view.gameObject);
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
        if (view == null) { target = null; return; }
        view.gameObject.SetActive(true);
        view.title.text = title;

        drone = storageTarget != null ? storageTarget.GetComponent<FarmOS.DroneController>() : null;
        supply = nob.GetComponent<VehiclePart>();
        if (supply is not (BatteryBlock or EngineBlock)) supply = null;
        System.Array.Clear(batteryInUse, 0, batteryInUse.Length);
        EnsureBatteryPanel();

        float podH = pod != null ? PodRowH : 0f;
        float infoH = supply != null ? InfoRowH : drone != null ? (pod != null ? InfoRowH : InfoH) : 0f;
        extraH = podH + infoH;
        view.podRow.gameObject.SetActive(pod != null);
        view.info.gameObject.SetActive(infoH > 0f);
        view.info.anchoredPosition = new Vector2(view.info.anchoredPosition.x, -view.sheetPad - podH);
        if (pod != null && !view.nameField.isFocused)
            view.nameField.text = drone != null ? drone.droneName : "";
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
        InventorySlotUI.SetHoveredSlot(null);
        if (view != null)
        {
            view.nameField.DeactivateInputField();
            view.gameObject.SetActive(false);
        }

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
            if (UIEscape.TryConsume()) view.nameField.DeactivateInputField();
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
        if (text.Length == 0 || text == drone.droneName) { view.nameField.text = drone.droneName; return; }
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
        if (pod == null || view == null) return;

        bool has = !pod.IsEmpty;
        ItemDefinition droneItem = FarmOS.ChargingDock.DroneItem();
        view.podSlotIcon.enabled = droneItem != null && droneItem.icon != null;
        if (view.podSlotIcon.enabled) view.podSlotIcon.sprite = droneItem.icon;
        view.podSlotIcon.color = new Color(1f, 1f, 1f, has ? 1f : 0.28f);   // a ghost of what goes in

        view.nameField.interactable = has && drone != null && drone.IsOwnedByLocal;
        if (!view.nameField.isFocused) view.nameField.text = has && drone != null ? drone.droneName : "";
        ((Text)view.nameField.placeholder).text = has ? "Name this drone" : "No drone inside";
        view.pickUpButton.gameObject.SetActive(!has);

        bool message = !string.IsNullOrEmpty(podMessage) && Time.unscaledTime < podMessageUntil;
        view.podStatus.text = message ? podMessage : "";
        StatChips row = view.podChips;
        row.Begin();
        if (!message)
        {
            string port = pod.PortTargetName();
            if (port == null) row.Add(Stat.Unplugged, "", "Nothing on the blue port. Put a chest or an item pipe there.", Tone.Warn, StatIcons.Of(Stat.Chest));
            else row.Add(Stat.Check, "", $"{port} connected to the blue port", Tone.Good, StatIcons.Of(pod.PortContainer() != null ? Stat.Chest : Stat.Pipe));
            if (pod.Block != null) PowerChips.AddNetwork(row, pod.Block);
        }
        row.End();
    }

    /// <summary>The drone read-out above its cargo grid. Battery and script are only known to the owner.</summary>
    private void RefreshDroneInfo()
    {
        if (view == null) return;
        if (supply != null) { RefreshSupplyInfo(); return; }
        if (drone == null) return;

        StatChips row = view.infoChips;
        row.Begin();
        if (!drone.IsOwnedByLocal) row.Add(Stat.Cross, "Not yours", "This drone belongs to another player", Tone.Bad);
        else
        {
            float left = drone.MaxEnergy > 0f ? drone.Energy / drone.MaxEnergy : 0f;
            row.Add(drone.IsCharging ? Stat.Charging : Stat.Battery, $"{drone.Energy:0.#} / {drone.MaxEnergy:0}",
                    drone.IsCharging ? "Battery, charging" : "Battery", drone.IsCharging ? Tone.Good : left <= 0.2f ? Tone.Bad : Tone.Plain);

            if (drone.IsRunning) row.Add(Stat.Run, drone.RunningFileName, "Running this script", Tone.Good);
            else if (drone.State == FarmOS.Scripting.ScriptState.Failed) row.Add(Stat.Warning, drone.RunningFileName, "Its script stopped with an error", Tone.Bad);
            else if (drone.State == FarmOS.Scripting.ScriptState.Finished) row.Add(Stat.Check, drone.RunningFileName, "Finished this script");
            else row.Add(Stat.Sleep, "", "No script running");
        }

        int items = 0, used = 0;
        foreach (var s in contents.Values) if (s?.item != null) { items += s.amount; used++; }
        row.Add(Stat.Box, $"{used} / {DroneCargo.Slots}", $"Cargo slots in use, {items} items in total", used >= DroneCargo.Slots ? Tone.Warn : Tone.Plain);

        if (!drone.IsHome)
        {
            Vector3 p = drone.RelativePosition;
            row.Add(Stat.Pin, $"{p.x:0.#}, {p.y:0.#}, {p.z:0.#}", "Position, counted from its pod");
        }
        Vector2Int at = FarmGrid.WorldToTile(drone.transform.position);
        row.Add(Stat.Tile, $"{at.x}, {at.y}", "Farm tile it is over");

        string below = drone.DescribeBelow(true, out FarmTileNet? tile);
        if (tile is FarmTileNet t)
        {
            CropDefinition crop = FarmManager.CropById(t.crop);
            if (crop != null)
            {
                bool ripe = t.stage >= crop.RipeStage;
                row.Add(Stat.Eye, $"{crop.cropName}  {t.stage + 1} / {crop.stages}", ripe ? "Below it, ripe and ready to harvest" : "Below it, still growing",
                        ripe ? Tone.Good : Tone.Plain, ripe ? StatIcons.Of(Stat.Check) : null);
            }
            else row.Add(Stat.Eye, "Tilled", "Below: tilled soil with nothing planted");
            row.Add(Stat.Drop, t.wet ? "Wet" : "Dry", "Is the soil below watered?", t.wet ? Tone.Good : Tone.Warn);
        }
        else if (drone.IsHome) row.Add(Stat.Eye, "", "In its pod", Tone.Plain, StatIcons.Of(Stat.Drone));
        else row.Add(Stat.Eye, below, "What is right below it");
        row.End();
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
        batteryPanel = Instantiate(prefab, view.grid.area.parent, false);
        batteryPanel.name = "Battery Panel";

        // Slot 0 = empties, 1..5 = the full cells of each column (CellStore).
        for (int i = 0; i <= BatteryBlock.Columns; i++)
        {
            RectTransform holder = i == 0 ? batteryPanel.emptyHolder : batteryPanel.chargedHolders[i - 1];
            InventorySlotUI slot = InventorySlotUI.Build($"B {i}", holder, view.cell, SlotKind.Container, i, ContainerStackAt);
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

    /// <summary>The read-outs under the title. Counts come from the snapshot, the rest from the mirrored state.</summary>
    private void RefreshSupplyInfo()
    {
        StatChips row = view.infoChips;
        row.Begin();
        if (supply is BatteryBlock battery)
        {
            PowerLink p = battery.Power;
            row.Add(Stat.Battery, $"{p.level * 100f:0.#}%", "How full all 100 cells are together", p.level <= 0.1f ? Tone.Bad : Tone.Plain);
            if (p.watts < -0.5f) row.Add(Stat.Charging, $"+{-p.watts:0} W", "Charging with the power nobody else needs", Tone.Good);
            else if (p.watts > 0.5f) row.Add(Stat.Bolt, $"-{p.watts:0} W", "Giving power to the machines", Tone.Warn);
            else if (p.level >= 0.999f) row.Add(Stat.Check, "Full", "Every cell is charged", Tone.Good);
            else row.Add(Stat.Sleep, "", "Not charging and not giving power");
            PowerChips.AddNetwork(row, battery);
        }
        else if (supply is EngineBlock engine)
        {
            bool electric = supply is ElectricEngineBlock;
            if (electric)
            {
                row.Add(Stat.Cell, $"{AmountAt(0)} / {CellStore.CellsPerColumn}", "Charged cells. The engine empties one when it opens it, and keeps the energy.");
                row.Add(Stat.Battery, $"{batteryInUse[0] * 100f:0}%", "Left of the cell in use");
            }
            else
            {
                row.Add(Stat.Canister, $"{AmountAt(0)} / {CanisterStore.Max}", "Fuel Canisters. The engine opens the next one when its own tank is dry.");
                row.Add(Stat.Fuel, $"{engine.InternalFuel01 * 100f:0}%", "The engine's own tank");
            }
            AddSource(row, engine);
        }
        row.End();
    }

    /// <summary>What an engine runs on right now: "tank > engine".</summary>
    public static void AddSource(StatChips row, EngineBlock engine)
    {
        bool electric = engine is ElectricEngineBlock;
        Sprite me = engine.definition != null ? engine.definition.icon : null;
        switch (engine.Source)
        {
            case EngineBlock.FuelSource.Wired:
                row.Add(electric ? Stat.BatteryBox : Stat.Tank, ">", electric ? "Runs on the wired Battery" : $"Runs on {engine.CurrentFuelName} from the wired tank", Tone.Good, me);
                break;
            case EngineBlock.FuelSource.Own:
                row.Add(electric ? Stat.Cell : Stat.Canister, ">", electric ? "Runs on its own cells. Wire it to a Battery to use that first." : "Runs on its own fuel. Wire it to a Fluid Tank to use that first.", Tone.Good, me);
                break;
            default:
                row.Add(Stat.Warning, "", electric ? "Out of charged cells. Put some in or wire it to a Battery." : "Out of fuel. Put Fuel Canisters in or wire it to a Fluid Tank.", Tone.Bad,
                        StatIcons.Of(electric ? Stat.Cell : Stat.Canister));
                break;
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
        if (view != null) return;
        InventoryUI.EnsureEventSystem();

        var prefab = Resources.Load<ContainerView>("UI/ContainerWindow");
        if (prefab == null)
        {
            Debug.LogError("[ContainerUI] Resources/UI/ContainerWindow.prefab is missing. Run FarmOS ▸ UI ▸ Build In-Game UI.");
            return;
        }
        view = Instantiate(prefab);
        view.name = "Container UI";
        DontDestroyOnLoad(view.gameObject);

        view.closeButton.onClick.AddListener(Close);
        view.podSlot.onClick.AddListener(OnPodSlotClicked);
        view.nameField.onEndEdit.AddListener(OnNameSubmitted);
        view.pickUpButton.onClick.AddListener(() => pod?.RequestPickUp());
        for (int i = 0; i < view.accessButtons.Length; i++)
        {
            var mode = (ChestAccessBlock.AccessMode)i;
            view.accessButtons[i].onClick.AddListener(() => StorageManager.Instance?.RequestSetAccessMode(target, mode));
        }
        view.gameObject.SetActive(false);
    }

    /// <summary>The window outlives scene swaps, so leaving the world has to take it down.</summary>
    public void DestroyWindow()
    {
        if (target != null) { target = null; storageTarget = null; pod = null; drone = null; supply = null; }
        if (view != null) Destroy(view.gameObject);
        view = null;
        batteryPanel = null;
        containerSlots.Clear();
        playerSlots.Clear();
        batterySlots.Clear();
        builtSlotCount = builtPlayerSlots = -1;
    }

    /// <summary>
    /// Sizes both boards to their rows and stacks them as one centred pair above the
    /// hotbar. When there isn't room for every row, the opened thing gets up to four
    /// (more if the backpack leaves some) and the rest scrolls.
    /// </summary>
    private void LayoutPanels()
    {
        float step = view.cell + view.gap;
        float battery = ShowsBattery ? BatteryPanelH : 0f;
        float free = view.roomForBoards - view.chrome * 2f - view.betweenBoards - extraH - battery;
        int fits = Mathf.Max(2, Mathf.FloorToInt((free + view.gap * (ShowsBattery ? 1 : 2)) / step));

        int wantOpened = Mathf.CeilToInt(Mathf.Min(slotCount, MaxDrawnSlots) / (float)Columns);
        bool noGrid = ShowsBattery || (pod != null && storageTarget == null);   // an empty pod has no hold to show
        wantOpened = noGrid ? 0 : Mathf.Max(1, wantOpened);
        int wantMine = Mathf.Max(1, Mathf.CeilToInt(InventorySystem.UnlockedBackpackSlots / (float)Columns));

        int openedRows = Mathf.Min(wantOpened, Mathf.Max(4, fits - wantMine));
        if (openedRows > 0) openedRows = Mathf.Clamp(openedRows, 1, fits - 1);
        int myRows = Mathf.Clamp(wantMine, 1, Mathf.Max(1, fits - openedRows));

        float openedH = view.chrome + extraH + battery + UIKit.RowsHeight(openedRows, view.cell, view.gap);
        float myH = view.chrome + UIKit.RowsHeight(myRows, view.cell, view.gap);
        float top = view.topMargin + Mathf.Max(0f, view.roomForBoards - openedH - view.betweenBoards - myH) * 0.5f;

        view.board.sizeDelta = new Vector2(view.board.sizeDelta.x, openedH);
        view.board.anchoredPosition = new Vector2(view.board.anchoredPosition.x, -top);
        view.playerBoard.sizeDelta = new Vector2(view.playerBoard.sizeDelta.x, myH);
        view.playerBoard.anchoredPosition = new Vector2(view.playerBoard.anchoredPosition.x, -top - openedH - view.betweenBoards);

        view.grid.area.gameObject.SetActive(!noGrid);
        view.grid.area.offsetMax = new Vector2(view.grid.area.offsetMax.x, -view.sheetPad - extraH);
        if (batteryPanel != null)
        {
            batteryPanel.gameObject.SetActive(ShowsBattery);
            ((RectTransform)batteryPanel.transform).anchoredPosition = new Vector2(0f, -view.sheetPad - extraH);
        }
    }

    /// <summary>
    /// The pipe-access mode buttons, but only on blocks that HAVE an access
    /// point. A plain chest showing a disabled Push/Auto/Pull row would suggest
    /// it is one wire away from being on the network, and it is not — that is the
    /// whole distinction the hatch variant exists to draw.
    /// </summary>
    private void BuildAccessRow()
    {
        view.accessRow.SetActive(target != null &&
            (target.TryGetComponent(out VaultPortBlock _) || target.TryGetComponent(out ChestAccessBlock _)));
        RefreshAccessRow();
    }

    private void RefreshAccessRow()
    {
        if (target == null || !view.accessRow.activeSelf) return;

        ChestAccessBlock.AccessMode current;
        if (target.TryGetComponent(out VaultPortBlock port)) current = port.mode;
        else if (target.TryGetComponent(out ChestAccessBlock chest)) current = chest.mode;
        else return;

        for (int i = 0; i < view.accessImages.Length; i++)
            view.accessImages[i].sprite = i == (int)current ? view.accessOn : view.accessOff;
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
                containerSlots.Add(InventorySlotUI.Build($"C {index}", view.grid.content, view.cell,
                    SlotKind.Container, index, ContainerStackAt));
            }

            for (int i = 0; i < containerSlots.Count; i++)
                containerSlots[i].gameObject.SetActive(i < want);
        }

        LayoutPanels();
        RefreshAll();
        RefreshDroneInfo();
    }

    /// <summary>
    /// The unlocked backpack slots. The hotbar isn't here: it stays on screen under
    /// this window and works from there (InventoryUI.HotbarSlotAt).
    /// </summary>
    private void EnsurePlayerSlots()
    {
        var inv = InventorySystem.Instance;
        if (inv == null) return;

        int want = InventorySystem.UnlockedSlotCount;
        if (builtPlayerSlots == want) return;
        builtPlayerSlots = want;

        foreach (InventorySlotUI s in playerSlots)
        {
            s.transform.SetParent(null, false);
            Destroy(s.gameObject);
        }
        playerSlots.Clear();

        for (int i = InventorySystem.HotbarSlotCount; i < want; i++)
        {
            int index = i;
            playerSlots.Add(InventorySlotUI.Build($"P {index}", view.playerGrid.content, view.cell,
                SlotKind.Player, index, inv.GetSlot));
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

        InventorySlotUI hovered = (ShowsBattery ? PickAny(batterySlots, mp) : Pick(containerSlots, mp, view.grid))
                               ?? Pick(playerSlots, mp, view.playerGrid)
                               ?? InventoryUI.Instance?.HotbarSlotAt(mp);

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
