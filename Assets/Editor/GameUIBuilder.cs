// Assets/Editor/GameUIBuilder.cs
// FarmOS ▸ UI ▸ Build In-Game UI
//
// Generates everything on screen while playing, in the cartoon farm look, as prefabs
// in Assets/Resources/UI: Slot, InventoryUI (backpack, hotbar, item card),
// ContainerWindow, BatteryPanel, StatChip and HoverTip (the pictures that
// stand in for words), GameHUD (clock, prompt, key hints), CombatHUD,
// SeatControls, PartSettingsPanel and PartMenuPanel. Edit them in prefab mode
// afterwards; running this again REPLACES them, so it asks first.
//
// The building blocks (boards, buttons, text) are shared with the main menu and live
// in OSShellBuilder.
using System.IO;
using FarmOS.OS;
using FarmOS.Shell;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static OSShellBuilder;

public static class GameUIBuilder
{
    private const string Dir = "Assets/Resources/UI/";

    private static readonly Vector2 Mid = new(0.5f, 0.5f), Top = new(0.5f, 1f), Bottom = new(0.5f, 0f),
                                    TL = new(0f, 1f), TR = new(1f, 1f), Left = new(0f, 0.5f), Right = new(1f, 0.5f);
    private static readonly Color Dark = FarmUI.Hex("#3A1E0C");

    private static Sprite slot, slotHover, slotSelected, card, tab, tabActive, fillRed, fillOrange, tag;

    [MenuItem("FarmOS/UI/Build In-Game UI")]
    private static void FromMenu()
    {
        if (EditorUtility.DisplayDialog("Rebuild the in-game UI?",
                "This replaces the slot, backpack, chest window, HUD and part menu prefabs in Resources/UI. Any edits you made to them will be lost.",
                "Rebuild", "Cancel")) BuildAll();
    }

    public static void BuildAll()
    {
        Load();
        BuildStats();
        BuildSlot();
        BuildInventory();
        BuildContainer();
        BuildBatteryPanel();
        BuildGameHud();
        BuildCombatHud();
        BuildSeatBar();
        BuildPartSettings();
        BuildPartMenu();
        AssetDatabase.SaveAssets();
        Debug.Log("[GameUIBuilder] Built the in-game UI prefabs in " + Dir);
    }

    private static void Load()
    {
        LoadArt();
        slot = Farm("Slot", 40); slotHover = Farm("SlotHover", 40); slotSelected = Farm("SlotSelected", 40);
        card = Farm("Card", 52);
        tab = Farm("Tab", 48); tabActive = Farm("TabActive", 48);
        fillRed = Farm("FillRed", 28); fillOrange = Farm("FillOrange", 28);
        tag = Farm("Tag", 32);
    }

    private static void Save(GameObject root, string name)
    {
        PrefabUtility.SaveAsPrefabAsset(root, Dir + name + ".prefab");
        Object.DestroyImmediate(root);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Pictures instead of words
    // ══════════════════════════════════════════════════════════════════════

    private static StatChip chip;

    private static Sprite ItemPicture(string name) => AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Resources/ItemIcons/Item_{name}.png");

    private static Sprite StatPicture(Stat s) => s switch
    {
        Stat.Sun => Icon("Sun"),
        Stat.Moon => Icon("Moon"),
        Stat.Cell => ItemPicture("BatteryCharged"),
        Stat.EmptyCell => ItemPicture("BatteryEmpty"),
        Stat.Canister => ItemPicture("FuelCanister"),
        Stat.Chest => ItemPicture("Chest"),
        Stat.Pipe => ItemPicture("ItemPipe"),
        Stat.Tank => ItemPicture("FluidTank"),
        Stat.Connector => ItemPicture("ConnectorTool"),
        Stat.Seat => ItemPicture("DriverSeat"),
        Stat.Switch => ItemPicture("Switch"),
        Stat.BatteryBox => ItemPicture("BatteryBox"),
        Stat.Drone => ItemPicture("Drone"),
        Stat.Axe => ItemPicture("WoodAxe"),
        Stat.Backpack => ItemPicture("BackpackIron"),
        _ => Farm("Stat" + s, 0),
    };

    private static void BuildStats()
    {
        var all = (Stat[])System.Enum.GetValues(typeof(Stat));
        const string path = Dir + "StatIcons.asset";
        var icons = AssetDatabase.LoadAssetAtPath<StatIcons>(path);
        if (icons == null) AssetDatabase.CreateAsset(icons = ScriptableObject.CreateInstance<StatIcons>(), path);
        icons.sprites = new Sprite[all.Length];
        foreach (Stat s in all)
        {
            icons.sprites[(int)s] = StatPicture(s);
            if (icons.sprites[(int)s] == null) Debug.LogWarning($"[GameUIBuilder] No picture for {s}.");
        }
        EditorUtility.SetDirty(icons);

        RectTransform rt = Place(R("StatChip", null), TL, Vector2.zero, new Vector2(120f, 40f));
        var c = rt.gameObject.AddComponent<StatChip>();
        c.back = Img(rt, FarmUI.Hex("#F2D9A4"), r14, raycast: true, onSelf: true);
        c.icon = StatImage(rt, "Icon", Left, c.iconSize);
        c.label = Title(rt, "Value", "120 W", 22, 0f, Ink, TextAnchor.MiddleLeft);
        Place(c.label.rectTransform, Left, Vector2.zero, new Vector2(60f, 40f));
        c.icon2 = StatImage(rt, "Second Icon", Left, c.iconSize);
        c.tip = rt.gameObject.AddComponent<HoverTip>();
        Save(rt.gameObject, "StatChip");
        chip = AssetDatabase.LoadAssetAtPath<StatChip>(Dir + "StatChip.prefab");

        GameObject root = HudCanvas("HoverTip", 60);
        Object.DestroyImmediate(root.GetComponent<GraphicRaycaster>());
        var b = root.AddComponent<HoverTipBubble>();
        b.bubble = Place(R("Bubble", root.transform), Bottom, Vector2.zero, new Vector2(300f, 44f));
        Img(b.bubble, Ink, r14, onSelf: true);
        b.label = Wrapped(Body(b.bubble, "Text", "", 19, FarmUI.Hex("#FFF1D0"), TextAnchor.MiddleCenter));
        Place(b.label.rectTransform, Mid, Vector2.zero, new Vector2(268f, 24f));
        Save(root, "HoverTip");
    }

    private static Image StatImage(Transform parent, string name, Vector2 anchor, float size, Stat? stat = null)
    {
        Image i = Img(Place(R(name, parent), anchor, Vector2.zero, new Vector2(size, size)), Color.white, stat is Stat s ? StatPicture(s) : null, onSelf: true);
        i.preserveAspect = true;
        return i;
    }

    private static StatChips Chips(RectTransform r, float width, float scale = 1f, bool centred = false)
    {
        var s = r.gameObject.AddComponent<StatChips>();
        s.chipPrefab = chip != null ? chip : AssetDatabase.LoadAssetAtPath<StatChip>(Dir + "StatChip.prefab");
        s.maxWidth = width; s.scale = scale; s.centred = centred;
        return s;
    }

    private static HoverTip Tip(Component on, string text = "")
    {
        var t = on.gameObject.AddComponent<HoverTip>();
        t.text = text;
        return t;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Slot
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildSlot()
    {
        RectTransform rt = Place(R("Slot", null), Mid, Vector2.zero, new Vector2(80f, 80f));
        var s = rt.gameObject.AddComponent<InventorySlotUI>();
        s.normalSprite = slot; s.hoverSprite = slotHover; s.selectedSprite = slotSelected;
        s.background = Img(rt, Color.white, slot, raycast: true, onSelf: true);

        RectTransform icon = R("Icon", rt);
        icon.anchorMin = new Vector2(0.12f, 0.12f); icon.anchorMax = new Vector2(0.88f, 0.88f);
        icon.offsetMin = icon.offsetMax = Vector2.zero;
        s.icon = Img(icon, Color.white, null, onSelf: true);
        s.icon.preserveAspect = true;
        s.icon.enabled = false;

        s.labelText = Title(rt, "Initials", "", 26, 3f, Color.white);
        Stretch(s.labelText.rectTransform);
        s.amountText = Title(rt, "Amount", "", 24, 3f, Color.white, TextAnchor.LowerRight);
        Stretch(s.amountText.rectTransform).offsetMax = new Vector2(-7f, 0f);
        s.amountText.rectTransform.offsetMin = new Vector2(0f, 3f);
        s.numberText = Body(rt, "Key", "", 17, FarmUI.Hex("#6B4320"), TextAnchor.UpperLeft);
        Stretch(s.numberText.rectTransform).offsetMin = new Vector2(9f, 0f);
        s.numberText.rectTransform.offsetMax = new Vector2(0f, -4f);

        s.lockIcon = Picture(rt, "Lock", "Lock", Mid, Vector2.zero, 28f, 30f).gameObject;
        s.lockIcon.SetActive(false);
        s.plusIcon = Picture(rt, "Plus", "Plus", Mid, Vector2.zero, 36f, 36f).gameObject;
        s.plusIcon.SetActive(false);
        Save(rt.gameObject, "Slot");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Backpack, hotbar, cursor
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildInventory()
    {
        GameObject root = HudCanvas("InventoryUI", 50);
        var ui = root.AddComponent<InventoryUI>();
        const float Cell = 80f, Gap = 8f, SheetTop = 152f, SheetBottom = 38f, PadTop = 22f, PadBottom = 20f, Side = 34f, Aside = 336f;
        float gridW = 10 * Cell + 9 * Gap, areaW = gridW + BarSpace, sheetW = areaW + 36f;
        ui.cell = Cell; ui.gap = Gap;
        ui.chrome = SheetTop + SheetBottom + PadTop + PadBottom;

        RectTransform shade = Stretch(R("Shade", root.transform));
        Img(shade, new Color(0.15f, 0.086f, 0.04f, 0.45f), null, raycast: true, onSelf: true);
        ui.shade = shade.gameObject;

        RectTransform board = Place(R("Backpack", root.transform), Top, new Vector2(0f, -140f),
                                    new Vector2(Side + sheetW + 26f + Aside + Side, ui.chrome + 432f));
        Board(board);
        ui.board = board;
        ui.titleText = Title(board, "Title", "Backpack", 50, 5f, Color.white, TextAnchor.MiddleLeft);
        Place(ui.titleText.rectTransform, TL, new Vector2(Side + 6f, -22f), new Vector2(500f, 60f));

        ui.sortButton = Chunky(board, "Sort", "Sort", "Orange", 26, small: true);
        Place((RectTransform)ui.sortButton.transform, TR, new Vector2(-78f, -24f), new Vector2(150f, 60f));
        ui.sortLabel = ui.sortButton.GetComponentInChildren<Text>();
        ui.searchInput = Input(board, "Search", "Search");
        Place((RectTransform)ui.searchInput.transform, TR, new Vector2(-246f, -24f), new Vector2(320f, 58f));
        ((RectTransform)ui.searchInput.textComponent.transform.parent).offsetMin = new Vector2(52f, 6f);
        Picture(ui.searchInput.transform, "Icon", "Search", Left, new Vector2(16f, 0f), 28f, 28f);

        // Tabs, tucked behind the sheet's top edge.
        string[] names = { "All", "Tools", "Blocks", "Gadgets", "Parts", "Supplies" };
        float[] widths = { 90f, 114f, 122f, 142f, 110f, 146f };
        ui.tabs = new Button[names.Length];
        ui.tabImages = new Image[names.Length];
        ui.tabSprite = tab; ui.tabActiveSprite = tabActive;
        float x = Side + 22f;
        for (int i = 0; i < names.Length; i++)
        {
            RectTransform t = Place(R("Tab " + names[i], board), TL, new Vector2(x, -SheetTop + 56f), new Vector2(widths[i], 80f));
            ui.tabImages[i] = Img(t, Color.white, i == 0 ? tabActive : tab, raycast: true, onSelf: true);
            ui.tabs[i] = Tint(t.gameObject.AddComponent<Button>(), ui.tabImages[i]);
            Text l = Title(t, "Label", names[i], 25, 0f, Ink);
            Stretch(l.rectTransform).offsetMin = new Vector2(0f, 24f);
            x += widths[i] + 8f;
        }

        RectTransform sheet = R("Sheet", board);
        sheet.anchorMin = Vector2.zero; sheet.anchorMax = new Vector2(0f, 1f); sheet.pivot = new Vector2(0f, 0.5f);
        sheet.offsetMin = new Vector2(Side, SheetBottom); sheet.offsetMax = new Vector2(Side + sheetW, -SheetTop);
        Img(sheet, Color.white, paper, raycast: true, onSelf: true);
        ui.backpackGrid = Grid(sheet, "Backpack Slots", 22f, PadTop, PadBottom, areaW, Cell, Gap);
        ui.creativeGrid = Grid(sheet, "Creative Slots", 22f, PadTop, PadBottom, areaW, Cell, Gap);
        ui.creativeGrid.area.gameObject.SetActive(false);

        // Right column: the item card, then the upgrade socket.
        RectTransform aside = R("Aside", board);
        aside.anchorMin = new Vector2(1f, 0f); aside.anchorMax = Vector2.one; aside.pivot = Right;
        aside.offsetMin = new Vector2(-Side - Aside, SheetBottom); aside.offsetMax = new Vector2(-Side, -SheetTop);
        var v = aside.gameObject.AddComponent<VerticalLayoutGroup>();
        v.spacing = 18f; v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        RectTransform holder = R("Item Card Holder", aside);
        holder.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        ui.infoHolder = holder;
        BuildItemCard(root, holder);

        RectTransform up = R("Upgrade", aside);
        up.gameObject.AddComponent<LayoutElement>().preferredHeight = 118f;
        Img(up, Color.white, paper, onSelf: true);
        ui.upgradeBox = up.gameObject;
        ui.upgradeHolder = Place(R("Socket", up), Left, new Vector2(18f, 0f), new Vector2(Cell, Cell));
        Text ut = Title(up, "Title", "Upgrade", 25, 0f, Ink, TextAnchor.MiddleLeft);
        Place(ut.rectTransform, TL, new Vector2(114f, -20f), new Vector2(200f, 30f));
        ui.upgradeHint = Body(up, "Hint", "Drop an Iron Upgrade here for 2 more rows", 17, InkSoft, TextAnchor.UpperLeft);
        ui.upgradeHint.horizontalOverflow = HorizontalWrapMode.Wrap;
        Place(ui.upgradeHint.rectTransform, TL, new Vector2(114f, -50f), new Vector2(208f, 60f));

        ui.closeButton = CloseButton(board);
        board.gameObject.SetActive(false);
        shade.gameObject.SetActive(false);

        // Hotbar
        const float HotCell = 84f;
        ui.hotbarCell = HotCell;
        RectTransform hot = Place(R("Hotbar", root.transform), Bottom, new Vector2(0f, 24f), new Vector2(10 * HotCell + 9 * Gap + 30f, HotCell + 30f));
        Board(hot);
        ui.hotbarRoot = hot;
        RectTransform slots = Stretch(R("Slots", hot));
        slots.offsetMin = new Vector2(15f, 18f); slots.offsetMax = new Vector2(-15f, -12f);
        var h = slots.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = Gap; h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = h.childControlHeight = false; h.childForceExpandWidth = h.childForceExpandHeight = false;
        ui.hotbarSlots = slots;

        // On the cursor
        RectTransform cur = Place(R("Cursor Item", root.transform), Mid, Vector2.zero, new Vector2(66f, 66f));
        cur.pivot = new Vector2(0.15f, 0.85f);
        ui.cursorItem = cur;
        ui.cursorIcon = Img(Stretch(R("Icon", cur)), Color.white, null, onSelf: true);
        ui.cursorIcon.preserveAspect = true;
        ui.cursorLabel = Title(cur, "Initials", "", 22, 3f, Color.white);
        Stretch(ui.cursorLabel.rectTransform);
        ui.cursorAmount = Title(cur, "Amount", "", 24, 3f, Color.white, TextAnchor.LowerRight);
        Stretch(ui.cursorAmount.rectTransform);
        cur.gameObject.SetActive(false);
        Save(root, "InventoryUI");
    }

    private static void BuildItemCard(GameObject root, RectTransform holder)
    {
        var info = root.AddComponent<ItemInfoPanel>();
        RectTransform c = Stretch(R("Item Card", holder));
        Img(c, Color.white, paper, onSelf: true);
        info.card = c;

        Text hint = Body(c, "Empty", "Point at an item to see what it does.", 20, InkSoft, TextAnchor.MiddleCenter);
        hint.horizontalOverflow = HorizontalWrapMode.Wrap;
        Stretch(hint.rectTransform, 34f);
        info.emptyHint = hint.gameObject;

        RectTransform box = Stretch(R("Content", c));
        info.content = box.gameObject;
        RectTransform ring = Place(R("Ring", box), TL, new Vector2(20f, -22f), new Vector2(96f, 96f));
        Img(ring, Ink, circle, onSelf: true);
        RectTransform sky = Stretch(R("Sky", ring), 5f);
        Img(sky, FarmUI.Hex("#BFE6F5"), circle, onSelf: true);
        info.iconImage = Img(Stretch(R("Icon", ring), 14f), Color.white, null, onSelf: true);
        info.iconImage.preserveAspect = true;
        info.iconFallback = Title(ring, "Initials", "", 26, 3f, Color.white);
        Stretch(info.iconFallback.rectTransform);

        info.nameText = Title(box, "Name", "Solar Panel", 28, 0f, Ink, TextAnchor.MiddleLeft);
        Place(info.nameText.rectTransform, TL, new Vector2(128f, -20f), new Vector2(192f, 62f));
        FitText(info.nameText, 17);
        RectTransform tg = Place(R("Kind", box), TL, new Vector2(128f, -88f), new Vector2(124f, 30f));
        info.categoryTag = Img(tg, Ink, tag, onSelf: true);
        info.categoryText = Body(tg, "Text", "Block", 17, Color.white, TextAnchor.MiddleCenter);
        Stretch(info.categoryText.rectTransform);

        info.bodyText = Body(box, "Description", "", 18, Ink, TextAnchor.UpperLeft);
        info.bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
        info.bodyText.verticalOverflow = VerticalWrapMode.Truncate;
        info.bodyText.resizeTextForBestFit = true;
        info.bodyText.resizeTextMinSize = 13; info.bodyText.resizeTextMaxSize = 18;
        Stretch(info.bodyText.rectTransform);
        info.bodyText.rectTransform.offsetMin = new Vector2(22f, 98f);
        info.bodyText.rectTransform.offsetMax = new Vector2(-20f, -132f);
        RectTransform st = Place(R("Stats", box), Vector2.zero, new Vector2(22f, 16f), new Vector2(292f, 72f));
        info.stats = Chips(st, 292f, 0.8f);
        info.stats.gap = 6f;
        box.gameObject.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Chests, vaults, pods, drones, batteries, engines
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildContainer()
    {
        // Under InventoryUI's 50, so the cursor item draws on top of these slots.
        GameObject root = HudCanvas("ContainerWindow", 45);
        var w = root.AddComponent<ContainerView>();
        float gridW = 10 * w.cell + 9 * w.gap, areaW = gridW + BarSpace, sheetW = areaW + 36f, boardW = sheetW + 60f;
        const float SheetTop = 74f, SheetBottom = 32f;
        w.chrome = SheetTop + SheetBottom + w.sheetPad * 2f;

        Img(Stretch(R("Shade", root.transform)), new Color(0.15f, 0.086f, 0.04f, 0.45f), null, raycast: true, onSelf: true);

        RectTransform NewBoard(string name, string label, int size, out Text t, out RectTransform sheet)
        {
            RectTransform b = Place(R(name, root.transform), Top, new Vector2(0f, -40f), new Vector2(boardW, 400f));
            Board(b);
            t = Title(b, "Title", label, size, size * 0.1f, Color.white, TextAnchor.MiddleLeft);
            Place(t.rectTransform, TL, new Vector2(36f, -14f), new Vector2(460f, 52f));
            FitText(t, 20);
            sheet = Stretch(R("Sheet", b));
            sheet.offsetMin = new Vector2(30f, SheetBottom); sheet.offsetMax = new Vector2(-30f, -SheetTop);
            Img(sheet, Color.white, paper, raycast: true, onSelf: true);
            return b;
        }

        w.playerBoard = NewBoard("Backpack", "Backpack", 36, out _, out RectTransform mine);
        w.playerGrid = Grid(mine, "Backpack Slots", 22f, w.sheetPad, w.sheetPad, areaW, w.cell, w.gap);
        Text hint = Body(w.playerBoard, "Hint", "Shift-click moves a whole stack", 20, Dark, TextAnchor.MiddleRight);
        Place(hint.rectTransform, TR, new Vector2(-40f, -26f), new Vector2(460f, 30f));

        w.board = NewBoard("Opened", "Chest", 40, out w.title, out RectTransform sheet2);
        w.grid = Grid(sheet2, "Slots", 22f, w.sheetPad, w.sheetPad, areaW, w.cell, w.gap);

        // Read-out
        w.info = Place(R("Read-out", sheet2), TL, new Vector2(24f, -w.sheetPad), new Vector2(areaW, 86f));
        w.infoChips = Chips(w.info, areaW);

        // Drone pod
        w.podRow = Place(R("Pod", sheet2), TL, new Vector2(22f, -w.sheetPad), new Vector2(areaW, 122f));
        RectTransform ds = Place(R("Drone Slot", w.podRow), TL, new Vector2(0f, -6f), new Vector2(104f, 104f));
        w.podSlot = Tint(ds.gameObject.AddComponent<Button>(), Img(ds, Color.white, slot, raycast: true, onSelf: true));
        w.podSlotIcon = Img(Stretch(R("Icon", ds), 12f), Color.white, null, onSelf: true);
        w.podSlotIcon.preserveAspect = true;
        Tip(ds, "The drone's place. Click it with a drone to put it in, or with an empty hand to take it out.");
        w.nameField = Input(w.podRow, "Name", "Name this drone");
        w.nameField.characterLimit = 24;
        Place((RectTransform)w.nameField.transform, TL, new Vector2(122f, -4f), new Vector2(400f, 54f));
        w.pickUpButton = Chunky(w.podRow, "Pick Up", "Pick up pod", "Orange", 24, small: true);
        Place((RectTransform)w.pickUpButton.transform, TR, new Vector2(-BarSpace, -4f), new Vector2(190f, 54f));
        w.podStatus = Body(w.podRow, "Status", "", 18, Ink, TextAnchor.UpperLeft);
        Place(w.podStatus.rectTransform, TL, new Vector2(124f, -68f), new Vector2(720f, 52f));
        w.podStatus.color = FarmUI.Hex("#A82A17");
        w.podChips = Chips(Place(R("Read-outs", w.podRow), TL, new Vector2(122f, -68f), new Vector2(720f, 40f)), 720f);

        // Pipe access
        RectTransform acc = Place(R("Pipe Access", w.board), TR, new Vector2(-76f, -12f), new Vector2(500f, 54f));
        w.accessRow = acc.gameObject;
        string[] modes = System.Enum.GetNames(typeof(ChestAccessBlock.AccessMode));
        w.accessOn = ButtonSprite("Orange", true); w.accessOff = ButtonSprite("Cream", true);
        w.accessButtons = new Button[modes.Length];
        w.accessImages = new Image[modes.Length];
        const float BW = 70f;
        Stat[] modeIcons = { Stat.Auto, Stat.Out, Stat.In, Stat.Closed };
        string[] modeTips = { "Auto: takes items in", "Push: sends its items out to the pipes", "Pull: takes items in", "Closed: cut off from the pipes" };
        for (int i = 0; i < modes.Length; i++)
        {
            w.accessButtons[i] = Chunky(acc, "Mode " + modes[i], null, "Cream", 0, small: true);
            StatImage(w.accessButtons[i].transform, "Icon", Mid, 32f, modeIcons[i]).rectTransform.anchoredPosition = new Vector2(0f, 3f);
            Tip(w.accessButtons[i], modeTips[i]);
            Place((RectTransform)w.accessButtons[i].transform, Right, new Vector2(-(modes.Length - 1 - i) * (BW + 6f), 0f), new Vector2(BW, 50f));
            w.accessImages[i] = w.accessButtons[i].GetComponent<Image>();
        }
        StatImage(acc, "Pipes", Right, 46f, Stat.Pipe).rectTransform.anchoredPosition = new Vector2(-modes.Length * (BW + 6f) - 6f, 0f);

        w.closeButton = CloseButton(w.board);

        // Item card, beside the boards
        RectTransform ib = Place(R("Item Board", root.transform), Top, new Vector2(boardW * 0.5f + 16f + 185f, -60f), new Vector2(370f, 420f));
        Board(ib);
        w.infoBoard = ib.gameObject;
        w.infoHolder = Stretch(R("Holder", ib));
        w.infoHolder.offsetMin = new Vector2(20f, 28f); w.infoHolder.offsetMax = new Vector2(-20f, -22f);
        ib.gameObject.SetActive(false);
        Save(root, "ContainerWindow");
    }

    public static void BuildBatteryPanel()
    {
        Load();
        const float W = 854f, H = 300f, Slot = 76f, BoxH = 13f, BoxGap = 4f, BarW = 104f, Step = 126f, First = 284f;
        RectTransform rt = Place(R("BatteryPanel", null), TL, Vector2.zero, new Vector2(W, H));
        rt.pivot = rt.anchorMin = rt.anchorMax = Top;
        var p = rt.gameObject.AddComponent<BatteryPanel>();
        var corner = Vector2.zero;

        RectTransform At(string name, float x, float y, float w, float h)
        {
            RectTransform r = Place(R(name, rt), corner, new Vector2(x, y), new Vector2(w, h));
            r.pivot = new Vector2(0.5f, 0f);
            return r;
        }
        Text Label(Text t, float x, float y, float w)
        {
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = corner;
            t.rectTransform.pivot = new Vector2(0.5f, 0f);
            t.rectTransform.anchoredPosition = new Vector2(x, y);
            t.rectTransform.sizeDelta = new Vector2(w, 26f);
            return t;
        }

        const float EX = 88f;
        p.emptyHolder = At("Empty Slot", EX, 0f, 96f, 96f);
        p.emptyCount = Label(Body(rt, "Empty Count", "0 / 100", 20, InkSoft, TextAnchor.MiddleCenter), EX, 102f, 180f);
        Image emptyPic = StatImage(rt, "Empty Picture", corner, 52f, Stat.EmptyCell);
        emptyPic.rectTransform.pivot = new Vector2(0.5f, 0f);
        emptyPic.rectTransform.anchoredPosition = new Vector2(EX, 132f);
        emptyPic.raycastTarget = true;
        Tip(emptyPic, "Empty cells go here to be charged");
        RectTransform arrow = Picture(rt, "Arrow", "Arrow", corner, Vector2.zero, 52f, 45f);
        arrow.pivot = new Vector2(0.5f, 0f);
        arrow.anchoredPosition = new Vector2(186f, 26f);

        int columns = BatteryBlock.Columns, n = BatteryPanel.BoxesPerColumn;
        p.chargedHolders = new RectTransform[columns];
        p.percents = new Text[columns];
        p.boxes = new Image[columns * n];
        float barH = n * BoxH + (n - 1) * BoxGap + 20f;
        for (int c = 0; c < columns; c++)
        {
            float x = First + c * Step;
            p.chargedHolders[c] = At("Charged Slot " + (c + 1), x, 0f, Slot, Slot);
            RectTransform bar = At("Bar " + (c + 1), x, Slot + 7f, BarW, barH);
            Img(bar, Color.white, track, onSelf: true);
            for (int b = 0; b < n; b++)
            {
                RectTransform box = Place(R("Box " + (b + 1), bar), Bottom, new Vector2(0f, 10f + b * (BoxH + BoxGap)), new Vector2(BarW - 22f, BoxH));
                p.boxes[c * n + b] = Img(box, p.off, r6, onSelf: true);
            }
            p.percents[c] = Label(Title(rt, "Percent " + (c + 1), "0%", 23, 0f, Ink), x, Slot + 7f + barH + 2f, BarW);
        }
        Save(rt.gameObject, "BatteryPanel");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  HUD
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildGameHud()
    {
        RectTransform rt = Stretch(R("GameHUD", null));
        var hud = rt.gameObject.AddComponent<GameHUD>();

        RectTransform clock = Place(R("Clock", rt), TR, new Vector2(-36f, -32f), new Vector2(196f, 78f));
        Board(clock);
        clock.GetComponent<Image>().raycastTarget = false;
        hud.sun = Icon("Sun"); hud.moon = Icon("Moon");
        hud.clockIcon = Picture(clock, "Icon", "Sun", Left, new Vector2(20f, 3f), 46f, 46f).GetComponent<Image>();
        hud.clockText = Title(clock, "Time", "14:20", 34, 3.5f, Color.white);
        Stretch(hud.clockText.rectTransform).offsetMin = new Vector2(66f, 6f);

        // Key hints, bottom right
        RectTransform keys = Place(R("Key Hints", rt), new Vector2(1f, 0f), new Vector2(-36f, 36f), new Vector2(300f, 160f));
        hud.keyHints = keys.gameObject;
        string[,] hints = { { "Backpack", "Tab" }, { "Laptop", "`" }, { "Menu", "Esc" } };
        for (int i = 0; i < 3; i++)
        {
            float w = hints[i, 1].Length > 1 ? 62f : 48f;
            RectTransform cap = KeyCap(keys, hints[i, 1], 22);
            Place(cap, new Vector2(1f, 0f), new Vector2(0f, (2 - i) * 54f), new Vector2(w, 46f));
            if (hints[i, 1] == "`")
            {
                // The glyph is a speck at the top of its line: draw it big and bring it down.
                Text tick = cap.GetComponentInChildren<Text>();
                tick.fontSize = 58;
                tick.rectTransform.offsetMin = new Vector2(0f, -25f);
                tick.rectTransform.offsetMax = new Vector2(0f, -5f);
            }
            Text t = Title(keys, hints[i, 0], hints[i, 0], 25, 3f, Color.white, TextAnchor.MiddleRight);
            Place(t.rectTransform, new Vector2(1f, 0f), new Vector2(-w - 12f, (2 - i) * 54f), new Vector2(200f, 46f));
        }

        // Creative badge
        RectTransform badge = Place(R("Creative", rt), Top, new Vector2(0f, -16f), new Vector2(230f, 52f));
        Img(badge, Color.white, ButtonSprite("Green", true), onSelf: true);
        Text bt = Title(badge, "Text", "Creative (G)", 25, 3f, Color.white);
        Stretch(bt.rectTransform).offsetMin = new Vector2(0f, 6f);
        hud.creativeBadge = badge.gameObject;
        badge.gameObject.SetActive(false);

        // Prompt under the crosshair
        RectTransform prompt = R("Prompt", rt);
        prompt.anchorMin = prompt.anchorMax = Mid; prompt.pivot = Top;
        prompt.anchoredPosition = new Vector2(0f, -56f);
        Img(prompt, Color.white, card, onSelf: true);
        Drop(prompt.gameObject, 7f);
        hud.promptGroup = prompt.gameObject.AddComponent<CanvasGroup>();
        hud.promptGroup.blocksRaycasts = hud.promptGroup.interactable = false;
        var v = prompt.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(18, 24, 13, 19); v.spacing = 8f; v.childAlignment = TextAnchor.MiddleLeft;
        v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = v.childForceExpandHeight = false;
        Fit(prompt);
        const int Rows = 5;
        hud.promptRows = new GameObject[Rows]; hud.promptCaps = new GameObject[Rows];
        hud.promptKeys = new Text[Rows]; hud.promptTexts = new Text[Rows];
        for (int i = 0; i < Rows; i++)
        {
            RectTransform row = R("Row " + (i + 1), prompt);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 13f; h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = h.childForceExpandHeight = false;
            RectTransform cap = KeyCap(row, "F", 21);
            var hc = cap.gameObject.AddComponent<HorizontalLayoutGroup>();
            hc.padding = new RectOffset(13, 13, 5, 10); hc.childAlignment = TextAnchor.MiddleCenter;
            hc.childControlWidth = hc.childControlHeight = true; hc.childForceExpandWidth = false; hc.childForceExpandHeight = false;
            var le = cap.gameObject.AddComponent<LayoutElement>();
            le.minWidth = 44f; le.minHeight = 42f;
            hud.promptCaps[i] = cap.gameObject;
            hud.promptKeys[i] = cap.GetComponentInChildren<Text>();
            hud.promptTexts[i] = Title(row, "Text", "Open Battery", 25, 0f, Ink, TextAnchor.MiddleLeft);
            hud.promptRows[i] = row.gameObject;
        }
        Save(rt.gameObject, "GameHUD");
    }

    public static void BuildCombatHud()
    {
        Load();
        RectTransform rt = Stretch(R("CombatHUD", null));
        var hud = rt.gameObject.AddComponent<CombatHUD>();
        hud.healthy = Color.white; hud.hurtColor = FarmUI.Hex("#FFB7A8");

        RectTransform hurt = Stretch(R("HurtFlash", rt));
        Img(hurt, new Color(0.75f, 0.05f, 0.02f, 1f), null, onSelf: true);
        hud.hurtFlash = hurt.gameObject.AddComponent<CanvasGroup>();

        // Health
        RectTransform health = Place(R("Health", rt), Vector2.zero, new Vector2(36f, 40f), new Vector2(350f, 84f));
        hud.healthGroup = health.gameObject.AddComponent<CanvasGroup>();
        RectTransform bar = Place(R("Bar", health), new Vector2(0f, 0.5f), new Vector2(46f, 0f), new Vector2(300f, 50f));
        Img(bar, Color.white, track, onSelf: true);
        RectTransform area = Stretch(R("Area", bar), 7f);
        area.offsetMin = new Vector2(24f, 7f);
        RectTransform f = Stretch(R("Fill", area));
        hud.healthFillImage = Img(f, Color.white, fillRed, onSelf: true);
        hud.healthFill = f;
        hud.healthText = Title(bar, "Value", "100", 27, 3.2f, Color.white);
        Stretch(hud.healthText.rectTransform).offsetMin = new Vector2(20f, 2f);
        Picture(health, "Heart", "Heart", Left, Vector2.zero, 84f, 80f);

        // Potatoes, above the key hints
        RectTransform ammo = Place(R("Ammo", rt), new Vector2(1f, 0f), new Vector2(-36f, 214f), new Vector2(230f, 76f));
        Board(ammo);
        hud.ammoGroup = ammo.gameObject;
        Text an = Title(ammo, "Name", "Potatoes", 25, 3f, Color.white, TextAnchor.MiddleLeft);
        Stretch(an.rectTransform).offsetMin = new Vector2(24f, 6f);
        hud.ammoText = Title(ammo, "Count", "0", 34, 3.5f, Gold, TextAnchor.MiddleRight);
        Stretch(hud.ammoText.rectTransform).offsetMin = new Vector2(0f, 6f);
        hud.ammoText.rectTransform.offsetMax = new Vector2(-24f, 0f);

        // Raid
        RectTransform banner = Place(R("Banner", rt), Top, new Vector2(0f, -84f), new Vector2(640f, 134f));
        Img(banner, Color.white, ButtonSprite("Red", false), onSelf: true);
        Drop(banner.gameObject, 10f);
        hud.bannerGroup = banner.gameObject.AddComponent<CanvasGroup>();
        hud.bannerTitle = Title(banner, "Title", "Raid!", 48, 5f, Color.white);
        Place(hud.bannerTitle.rectTransform, Top, new Vector2(0f, -14f), new Vector2(600f, 56f));
        hud.bannerText = Title(banner, "Text", "Bots are heading for your farm", 25, 3f, Color.white);
        Place(hud.bannerText.rectTransform, Top, new Vector2(0f, -74f), new Vector2(600f, 32f));
        RectTransform raid = Place(R("RaidCounter", rt), Top, new Vector2(0f, -78f), new Vector2(290f, 58f));
        Img(raid, Color.white, ButtonSprite("Red", true), onSelf: true);
        Drop(raid.gameObject, 6f);
        hud.raidGroup = raid.gameObject;
        hud.raidText = Title(raid, "Text", "Raid: 5 bots left", 26, 3f, Color.white);
        Stretch(hud.raidText.rectTransform).offsetMin = new Vector2(0f, 6f);

        // Hit marker
        RectTransform marker = Place(R("HitMarker", rt), Mid, Vector2.zero, new Vector2(60f, 60f));
        hud.hitMarker = marker.gameObject.AddComponent<CanvasGroup>();
        hud.hitMarkerLines = new Graphic[4];
        for (int i = 0; i < 4; i++)
        {
            float a = 45f + 90f * i;
            Vector2 dir = new(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
            RectTransform line = Place(R("Line" + i, marker), Mid, dir * 18f, new Vector2(15f, 4f));
            line.localRotation = Quaternion.Euler(0f, 0f, a);
            hud.hitMarkerLines[i] = Img(line, Color.white, r2, onSelf: true);
        }

        hud.toastText = Title(rt, "Toast", "", 27, 3.2f, Color.white);
        Place(hud.toastText.rectTransform, Mid, new Vector2(0f, 96f), new Vector2(700f, 40f));
        hud.toastGroup = hud.toastText.gameObject.AddComponent<CanvasGroup>();

        RectTransform ko = Stretch(R("KnockedOut", rt));
        Img(ko, new Color(0.12f, 0.04f, 0.02f, 0.82f), null, onSelf: true);
        hud.knockedOut = ko.gameObject.AddComponent<CanvasGroup>();
        Place(Title(ko, "Title", "Knocked out!", 96, 8f, FarmUI.Hex("#FF8A6E")).rectTransform, Mid, new Vector2(0f, 40f), new Vector2(1200f, 120f));
        Place(Title(ko, "Text", "Waking up at the spawn point…", 32, 3.5f, Color.white).rectTransform, Mid, new Vector2(0f, -48f), new Vector2(1200f, 44f));

        foreach (CanvasGroup g in rt.GetComponentsInChildren<CanvasGroup>(true)) { g.blocksRaycasts = false; g.interactable = false; }
        foreach (Graphic g in rt.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
        Save(rt.gameObject, "CombatHUD");
    }

    public static void BuildSeatBar()
    {
        Load();
        RectTransform rt = Stretch(R("SeatControls", null));
        var hud = rt.gameObject.AddComponent<SeatControlsHUD>();
        hud.group = rt.gameObject.AddComponent<CanvasGroup>();
        hud.group.blocksRaycasts = false; hud.group.interactable = false;
        hud.lampOn = FarmUI.Hex("#7BEA4A"); hud.lampOff = FarmUI.Hex("#B5432E");

        const int n = DriverSeatBlock.MaxControls;
        const float Cell = 84f, Gap = 8f;
        RectTransform bar = Place(R("Bar", rt), Bottom, new Vector2(0f, 24f), new Vector2(n * Cell + (n - 1) * Gap + 30f, Cell + 30f));
        Board(bar);
        Text t = Title(bar, "Title", "Seat controls", 27, 3.2f, Color.white);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = Top; t.rectTransform.pivot = Bottom;
        t.rectTransform.anchoredPosition = new Vector2(0f, 8f); t.rectTransform.sizeDelta = new Vector2(400f, 36f);

        hud.slots = new CanvasGroup[n]; hud.icons = new Image[n]; hud.lamps = new Image[n]; hud.names = new Text[n];
        for (int i = 0; i < n; i++)
        {
            RectTransform s = Place(R("Slot" + i, bar), Left, new Vector2(15f + i * (Cell + Gap), 3f), new Vector2(Cell, Cell));
            Img(s, Color.white, slot, onSelf: true);
            hud.slots[i] = s.gameObject.AddComponent<CanvasGroup>();
            hud.icons[i] = Img(Place(R("Icon", s), Mid, new Vector2(0f, 5f), new Vector2(52f, 52f)), Color.white, null, onSelf: true);
            hud.icons[i].preserveAspect = true;
            RectTransform ring = Place(R("Lamp Ring", s), TR, new Vector2(-6f, -6f), new Vector2(22f, 22f));
            Img(ring, Ink, circle, onSelf: true);
            hud.lamps[i] = Img(Stretch(R("Lamp", ring), 4f), hud.lampOff, circle, onSelf: true);
            Text k = Body(s, "Key", ((i + 1) % 10).ToString(), 17, FarmUI.Hex("#6B4320"), TextAnchor.UpperLeft);
            Stretch(k.rectTransform).offsetMin = new Vector2(9f, 0f); k.rectTransform.offsetMax = new Vector2(0f, -4f);
            hud.names[i] = Body(s, "Name", "", 14, Ink, TextAnchor.LowerCenter);
            Stretch(hud.names[i].rectTransform).offsetMin = new Vector2(0f, 6f);
        }
        foreach (Graphic g in rt.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
        Save(rt.gameObject, "SeatControls");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Part menus
    // ══════════════════════════════════════════════════════════════════════

    public static void BuildPartSettings()
    {
        Load();
        RectTransform rt = Place(R("PartSettingsPanel", null), Mid, new Vector2(0f, 40f), new Vector2(640f, 640f));
        Board(rt);
        var p = rt.gameObject.AddComponent<PartSettingsPanel>();
        p.group = rt.gameObject.AddComponent<CanvasGroup>();
        p.title = Title(rt, "Title", "Engine", 46, 4.6f, Color.white, TextAnchor.MiddleLeft);
        Place(p.title.rectTransform, TL, new Vector2(40f, -20f), new Vector2(500f, 58f));
        FitText(p.title, 24);

        RectTransform sheet = Stretch(R("Sheet", rt));
        sheet.offsetMin = new Vector2(30f, 38f); sheet.offsetMax = new Vector2(-30f, -92f);
        Img(sheet, Color.white, paper, onSelf: true);

        RectTransform ring = Place(R("Ring", sheet), TL, new Vector2(54f, -34f), new Vector2(196f, 196f));
        Img(ring, Ink, circle, onSelf: true);
        Img(Stretch(R("Sky", ring), 6f), FarmUI.Hex("#BFE6F5"), circle, onSelf: true);
        p.icon = Img(Stretch(R("Icon", ring), 30f), Color.white, null, onSelf: true);
        p.icon.preserveAspect = true;

        // Fuel: name, bar standing up, percentage, and the button to its slots
        RectTransform fuel = Place(R("Fuel", sheet), TL, new Vector2(34f, -250f), new Vector2(236f, 136f));
        p.fuelBox = fuel.gameObject;
        RectTransform well = Place(R("Bar", fuel), new Vector2(0f, 1f), new Vector2(12f, 0f), new Vector2(46f, 132f));
        Img(well, Color.white, track, onSelf: true);
        RectTransform ff = Stretch(R("Fill", Stretch(R("Area", well), 7f)));
        Img(ff, Color.white, fillOrange, onSelf: true);
        p.fuelFill = ff;
        p.fuelIcon = StatImage(fuel, "Icon", TL, 44f, Stat.Fuel);
        p.fuelIcon.rectTransform.anchoredPosition = new Vector2(72f, -12f);
        p.fuelText = Title(fuel, "Value", "70%", 34, 0f, Ink, TextAnchor.MiddleLeft);
        Place(p.fuelText.rectTransform, TL, new Vector2(124f, -14f), new Vector2(110f, 40f));
        p.batteriesButton = Chunky(fuel, "Slots", "Cans", "Orange", 24, small: true);
        p.batteriesText = p.batteriesButton.GetComponentInChildren<Text>();
        p.batteriesIcon = StatImage(p.batteriesButton.transform, "Icon", Mid, 40f, Stat.Canister);
        Place((RectTransform)p.batteriesButton.transform, TL, new Vector2(72f, -74f), new Vector2(160f, 56f));

        // Level
        p.level = Title(sheet, "Level", "Power 3", 32, 0f, FarmUI.Hex("#8F4A00"));
        Place(p.level.rectTransform, TL, new Vector2(300f, -30f), new Vector2(240f, 38f));
        RectTransform sl = Place(R("Slider", sheet), TL, new Vector2(352f, -80f), new Vector2(56f, 306f));
        Img(sl, Color.white, track, raycast: true, onSelf: true);
        var slider = sl.gameObject.AddComponent<Slider>();
        slider.direction = Slider.Direction.BottomToTop;
        slider.transition = Selectable.Transition.None;
        RectTransform fillArea = Stretch(R("Fill Area", sl), 8f);
        RectTransform sf = Stretch(R("Fill", fillArea));
        Img(sf, Color.white, fill, onSelf: true);
        RectTransform handleArea = Stretch(R("Handle Slide Area", sl));
        handleArea.offsetMin = new Vector2(0f, 26f); handleArea.offsetMax = new Vector2(0f, -26f);
        RectTransform handle = Place(R("Handle", handleArea), Mid, Vector2.zero, new Vector2(30f, 48f));
        Image hi = Img(handle, Color.white, ButtonSprite("Orange", true), raycast: true, onSelf: true);
        slider.fillRect = sf; slider.handleRect = handle; slider.targetGraphic = hi;
        slider.minValue = 0; slider.maxValue = 5; slider.wholeNumbers = true; slider.value = 3;
        p.slider = slider;
        p.sliderTip = Tip(sl);

        // Level marks: a pool of 11, laid out by the panel for the part it shows.
        RectTransform ticks = Place(R("Ticks", sheet), TL, new Vector2(436f, -106f), new Vector2(100f, 254f));
        p.tickArea = ticks;
        p.tickLabels = new Text[11];
        p.tickLines = new RectTransform[11];
        for (int i = 0; i < 11; i++)
        {
            RectTransform line = Place(R("Line" + i, ticks), Left, new Vector2(-6f, 0f), new Vector2(20f, 4f));
            Img(line, RowLine, r2, onSelf: true);
            p.tickLines[i] = line;
            p.tickLabels[i] = Title(ticks, "Label" + i, i.ToString(), 21, 0f, Ink, TextAnchor.MiddleLeft);
            Place(p.tickLabels[i].rectTransform, Left, new Vector2(24f, 0f), new Vector2(70f, 26f));
        }

        p.status = Chips(Place(R("Status", sheet), Bottom, new Vector2(0f, 30f), new Vector2(540f, 48f)), 540f, 1.2f, centred: true);
        p.closeButton = CloseButton(rt);
        Save(rt.gameObject, "PartSettingsPanel");
    }

    private static void BuildPartMenu()
    {
        const float W = 660f;
        RectTransform rt = Place(R("PartMenuPanel", null), Mid, new Vector2(0f, 60f), new Vector2(W, 400f));
        Board(rt);
        var p = rt.gameObject.AddComponent<PartMenuPanel>();
        p.group = rt.gameObject.AddComponent<CanvasGroup>();
        Column(rt, new RectOffset(30, 30, 98, 40), 0f);
        var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        RectTransform sheet = R("Sheet", rt);
        Img(sheet, Color.white, paper, onSelf: true);
        Column(sheet, new RectOffset(26, 26, 26, 24), 16f);

        RectTransform ro = R("Read-outs", sheet);
        Size(ro, 40f);
        p.chips = Chips(ro, W - 60f - 52f);
        p.chips.grows = ro.GetComponent<LayoutElement>();

        RectTransform bar = R("Level", sheet);
        Size(bar, 50f);
        Img(bar, Color.white, track, onSelf: true);
        p.barRow = bar.gameObject;
        p.barFill = Stretch(R("Fill", Stretch(R("Area", bar), 7f)));
        Img(p.barFill, Color.white, fill, onSelf: true);
        p.barText = Title(bar, "Text", "", 24, 3f, Color.white);
        Stretch(p.barText.rectTransform);
        p.barIcon = StatImage(bar, "Icon", Mid, 36f);

        RectTransform ch = R("Choices", sheet);
        Row(ch, 8f); Size(ch, 58f);
        p.choiceRow = ch.gameObject;
        p.choiceOn = ButtonSprite("Orange", true); p.choiceOff = ButtonSprite("Cream", true);
        p.choices = new Button[4]; p.choiceImages = new Image[4]; p.choiceIcons = new Image[4]; p.choiceTips = new HoverTip[4];
        for (int i = 0; i < 4; i++)
        {
            p.choices[i] = Chunky(ch, "Choice " + (i + 1), null, "Cream", 0, small: true);
            p.choices[i].gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            p.choiceImages[i] = p.choices[i].GetComponent<Image>();
            p.choiceIcons[i] = StatImage(p.choices[i].transform, "Icon", Mid, 38f, Stat.Auto);
            p.choiceIcons[i].rectTransform.anchoredPosition = new Vector2(0f, 3f);
            p.choiceTips[i] = Tip(p.choices[i]);
        }

        RectTransform ac = R("Buttons", sheet);
        Row(ac, 14f); Size(ac, 72f);
        p.actionRow = ac.gameObject;
        p.actions = new Button[2]; p.actionTexts = new Text[2];
        p.actionIcons = new Image[2]; p.actionTips = new HoverTip[2];
        for (int i = 0; i < 2; i++)
        {
            p.actions[i] = Chunky(ac, "Button " + (i + 1), "Turn on", i == 0 ? "Green" : "Orange", 28);
            p.actions[i].gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            p.actionTexts[i] = p.actions[i].GetComponentInChildren<Text>();
            p.actionIcons[i] = StatImage(p.actions[i].transform, "Icon", Mid, 38f);
            p.actionTips[i] = Tip(p.actions[i]);
        }

        p.icon = Picture(rt, "Icon", "Sun", TL, new Vector2(34f, -16f), 68f, 68f).GetComponent<Image>();
        p.title = Title(rt, "Title", "Fluid Tank", 44, 4.4f, Color.white, TextAnchor.MiddleLeft);
        Place(p.title.rectTransform, TL, new Vector2(116f, -20f), new Vector2(470f, 58f));
        FitText(p.title, 24);
        p.closeButton = CloseButton(rt);
        foreach (Component c in new Component[] { p.icon, p.title, p.closeButton })
            c.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Save(rt.gameObject, "PartMenuPanel");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Pieces
    // ══════════════════════════════════════════════════════════════════════

    private const float BarWidth = 14f, BarSpace = BarWidth + 8f;

    /// <summary>A screen canvas scaled by height, so the HUD keeps its size on wide screens.</summary>
    private static GameObject HudCanvas(string name, int order)
    {
        GameObject go = NewCanvas(name, order);
        go.GetComponent<CanvasScaler>().matchWidthOrHeight = 1f;
        return go;
    }

    /// <summary>A scrolling grid that fills its sheet from top to bottom.</summary>
    private static UIKit.GridView Grid(RectTransform sheet, string name, float left, float top, float bottom,
                                       float width, float cell, float gap)
    {
        var g = new UIKit.GridView();
        RectTransform area = R(name, sheet);
        area.anchorMin = Vector2.zero; area.anchorMax = new Vector2(0f, 1f); area.pivot = new Vector2(0f, 0.5f);
        area.offsetMin = new Vector2(left, bottom); area.offsetMax = new Vector2(left + width, -top);
        g.area = area;

        // A few px wider than the grid on each side, so nothing is shaved off the edge slots.
        g.viewport = Stretch(R("Viewport", area));
        g.viewport.offsetMin = new Vector2(-4f, -4f); g.viewport.offsetMax = new Vector2(-BarSpace + 4f, 4f);
        g.viewport.gameObject.AddComponent<RectMask2D>();
        Img(g.viewport, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);   // so the wheel works between slots

        RectTransform content = R("Content", g.viewport);
        content.anchorMin = TL; content.anchorMax = Vector2.one; content.pivot = Top;
        content.offsetMin = content.offsetMax = Vector2.zero;
        var layout = content.gameObject.AddComponent<GridLayoutGroup>();
        layout.padding = new RectOffset(4, 0, 4, 4);
        layout.cellSize = new Vector2(cell, cell);
        layout.spacing = new Vector2(gap, gap);
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = BackpackUpgrades.Columns;
        layout.childAlignment = TextAnchor.UpperLeft;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        g.content = content;

        RectTransform bar = R("Scrollbar", area);
        bar.anchorMin = new Vector2(1f, 0f); bar.anchorMax = Vector2.one; bar.pivot = Right;
        bar.offsetMin = new Vector2(-BarWidth, 0f); bar.offsetMax = Vector2.zero;
        Img(bar, FarmUI.Hex("#E2C48C"), r6, raycast: true, onSelf: true);
        g.bar = bar.gameObject.AddComponent<Scrollbar>();
        g.bar.direction = Scrollbar.Direction.BottomToTop;
        RectTransform handle = Stretch(R("Handle", Stretch(R("Sliding Area", bar))));
        Image hi = Img(handle, FarmUI.Hex("#C98645"), r6, raycast: true, onSelf: true);
        g.bar.handleRect = handle;
        g.bar.targetGraphic = hi;

        g.scroll = area.gameObject.AddComponent<ScrollRect>();
        g.scroll.horizontal = false;
        g.scroll.movementType = ScrollRect.MovementType.Clamped;
        g.scroll.scrollSensitivity = 40f;
        g.scroll.viewport = g.viewport;
        g.scroll.content = content;
        g.scroll.verticalScrollbar = g.bar;
        g.scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return g;
    }

    private static Button CloseButton(RectTransform board)
    {
        Button b = IconButton(board, "Close", "Cross", "Red", 34f);
        var x = (RectTransform)b.transform;
        x.anchorMin = x.anchorMax = Vector2.one;
        x.pivot = Mid;
        x.anchoredPosition = new Vector2(-18f, -18f);
        x.sizeDelta = new Vector2(70f, 70f);
        return b;
    }

    private static RectTransform KeyCap(Transform parent, string key, int size)
    {
        RectTransform cap = R("Key " + key, parent);
        Img(cap, Color.white, ButtonSprite("Cream", true), onSelf: true);
        Text t = Title(cap, "Key", key, size, 0f, Ink);
        Stretch(t.rectTransform).offsetMin = new Vector2(0f, 6f);
        return cap;
    }

    private static RectTransform Picture(Transform parent, string name, string icon, Vector2 anchor, Vector2 pos, float w, float h)
    {
        RectTransform r = Place(R(name, parent), anchor, pos, new Vector2(w, h));
        Img(r, Color.white, Icon(icon), onSelf: true).preserveAspect = true;
        return r;
    }

    private static Text Wrapped(Text t)
    {
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        return t;
    }

    private static void Column(RectTransform r, RectOffset padding, float spacing)
    {
        var v = r.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = padding; v.spacing = spacing;
        v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
    }

    private static void Row(RectTransform r, float spacing)
    {
        var h = r.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = spacing; h.childAlignment = TextAnchor.MiddleLeft;
        h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
    }

    private static void Size(RectTransform r, float height)
    {
        var e = r.gameObject.AddComponent<LayoutElement>();
        e.minHeight = e.preferredHeight = height;
    }

    private static void Fit(RectTransform r)
    {
        var f = r.gameObject.AddComponent<ContentSizeFitter>();
        f.horizontalFit = f.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }
}
