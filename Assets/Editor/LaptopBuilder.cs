// Assets/Editor/LaptopBuilder.cs
// FarmOS ▸ UI ▸ Build Laptop Apps
//
// Generates the laptop's apps as prefabs in Assets/Resources/UI/Laptop: Code,
// Manual, Upgrades and Terminal. Edit them in prefab mode afterwards; running this
// again REPLACES them, so it asks first.
//
// The rows, cards and page blocks the apps copy while running are the inactive
// objects under "Templates" in each prefab.
//
// The screen around the apps (frame, clock, battery, app buttons) is part of the OS
// shell: FarmOS ▸ UI ▸ Build OS Shell.
using System.IO;
using FarmOS.OS;
using FarmOS.OS.Apps;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static OSShellBuilder;

public static class LaptopBuilder
{
    private const string Dir = "Assets/Resources/UI/Laptop/";

    private static readonly Vector2 Mid = new(0.5f, 0.5f), TL = new(0f, 1f), TR = new(1f, 1f), BL = new(0f, 0f), BR = new(1f, 0f),
                                    Left = new(0f, 0.5f), Right = new(1f, 0.5f), Top = new(0.5f, 1f);
    private static readonly Color Dark = FarmUI.Hex("#3A1E0C");
    private const float Side = 28f, HeadH = 88f, FootH = 36f, BarW = 14f;

    private static Font mono;
    private static Sprite chalk, chalkField, tag;

    [MenuItem("FarmOS/UI/Build Laptop Apps")]
    private static void FromMenu()
    {
        if (EditorUtility.DisplayDialog("Rebuild the laptop apps?",
                "This replaces the Code, Manual, Upgrades and Terminal prefabs in Resources/UI/Laptop. Any edits you made to them will be lost.",
                "Rebuild", "Cancel")) BuildAll();
    }

    public static void BuildAll()
    {
        LoadArt();
        mono = AssetDatabase.LoadAssetAtPath<Font>("Assets/Art/UI/Farm/JetBrainsMono-Bold.ttf");
        chalk = Farm("Chalk", 44); chalkField = Farm("ChalkField", 40);
        tag = Farm("Tag", 32);
        Directory.CreateDirectory(Dir);
        BuildCode();
        BuildManual();
        BuildUpgrades();
        BuildTerminal();
        AssetDatabase.SaveAssets();
        Debug.Log("[LaptopBuilder] Built the laptop apps in " + Dir);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Code
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildCode()
    {
        const float FilesW = 290f, Gap = 16f, ToolsH = 58f, ConsoleH = 196f, StatusH = 30f;
        FarmWindow win = Window("Code", new Vector2(1400f, 810f), out RectTransform c);
        var app = win.gameObject.AddComponent<CodeIDEApp>();

        // Files
        ScrollRect files = Scroll(c, "Files", paper, 14f, out app.fileList, out _);
        Edge((RectTransform)files.transform, 0f, 0f, StatusH + Gap / 2f + 112f, 0f, right: FilesW);
        Stack(app.fileList, 2f);
        app.rowTemplate = FileRowTemplate(Templates(win));
        string[] names = { "+ File", "+ Folder", "Rename", "Delete" };
        var made = new Button[4];
        for (int i = 0; i < 4; i++)
        {
            made[i] = Chunky(c, names[i], names[i], "Cream", 23, small: true);
            Place((RectTransform)made[i].transform, BL, new Vector2(i % 2 * 149f, StatusH + Gap / 2f + (i < 2 ? 54f : 0f)), new Vector2(141f, 48f));
        }
        (app.newFileButton, app.newFolderButton, app.renameButton, app.deleteButton) = (made[0], made[1], made[2], made[3]);

        // Tools
        float x = FilesW + Gap;
        Button Tool(string name, string colour, float w, string icon = null)
        {
            Button b = Chunky(c, name, name, colour, 28, small: true, inset: icon != null ? 52f : -1f);
            Place((RectTransform)b.transform, TL, new Vector2(x, 0f), new Vector2(w, ToolsH - 4f));
            if (icon != null) ButtonIcon(b, icon, 18f, 26f, 3f);
            x += w + 10f;
            return b;
        }
        app.runButton = Tool("Run", "Green", 124f, "Play");
        app.stopButton = Tool("Stop", "Red", 132f, "Stop");
        app.saveButton = Tool("Save", "Orange", 104f);
        app.droneButton = Tool("Drone", "Cream", 270f);
        app.droneLabel = app.droneButton.GetComponentInChildren<Text>();
        app.droneLabel.text = "No drone"; app.droneLabel.fontSize = 24;
        FitText(app.droneLabel, 16);
        app.droneLabel.rectTransform.offsetMin = new Vector2(14f, 6f); app.droneLabel.rectTransform.offsetMax = new Vector2(-14f, 0f);
        app.fileLabel = Body(c, "Open File", "/scripts/hello.py", 21, Dark, TextAnchor.MiddleRight);
        Place(app.fileLabel.rectTransform, TR, new Vector2(-4f, 0f), new Vector2(360f, ToolsH - 6f));
        FitText(app.fileLabel, 14);

        // Editor
        app.editor = ChalkInput<CodeField>(c, "Editor", "Pick a file on the left, or make a new one", 20, multiline: true);
        Edge((RectTransform)app.editor.transform, FilesW + Gap, 0f, StatusH + Gap / 2f + ConsoleH + 12f, ToolsH + 6f);

        // Console
        app.console = Log(c, "Console", 18);
        RectTransform con = (RectTransform)app.console.transform;
        con.anchorMin = BL; con.anchorMax = BR; con.pivot = new Vector2(0.5f, 0f);
        con.offsetMin = new Vector2(FilesW + Gap, StatusH + Gap / 2f); con.offsetMax = new Vector2(0f, StatusH + Gap / 2f + ConsoleH);
        app.clearButton = ClearButton(con);

        // Status, on the wood
        app.statusLeft = Body(c, "Caret", "Line 1, column 1", 20, Dark);
        Place(app.statusLeft.rectTransform, BL, new Vector2(6f, -4f), new Vector2(FilesW, StatusH));
        app.statusMiddle = Body(c, "State", "", 20, Dark);
        Place(app.statusMiddle.rectTransform, BL, new Vector2(FilesW + Gap + 6f, -4f), new Vector2(500f, StatusH));
        app.statusRight = Body(c, "Energy", "No drone in this world", 20, Dark, TextAnchor.MiddleRight);
        Place(app.statusRight.rectTransform, BR, new Vector2(-6f, -4f), new Vector2(500f, StatusH));

        // Question
        RectTransform ask = Stretch(R("Question", win.transform));
        ask.offsetMin = new Vector2(8f, 16f); ask.offsetMax = new Vector2(-8f, -8f);
        Img(ask, new Color(0.15f, 0.086f, 0.04f, 0.55f), r14, raycast: true, onSelf: true);
        app.prompt = ask.gameObject;
        RectTransform box = Place(R("Board", ask), Mid, Vector2.zero, new Vector2(560f, 270f));
        Board(box);
        app.promptTitle = Title(box, "Title", "New file in /scripts", 34, 3.8f, Color.white);
        Place(app.promptTitle.rectTransform, Top, new Vector2(0f, -28f), new Vector2(500f, 48f));
        FitText(app.promptTitle, 18);
        app.promptInput = Input(box, "Name", "Name");
        Place((RectTransform)app.promptInput.transform, Top, new Vector2(0f, -92f), new Vector2(480f, 60f));
        Text warn = Body(box, "Warning", "You can't undo this.", 24, Dark, TextAnchor.MiddleCenter);
        Place(warn.rectTransform, Top, new Vector2(0f, -92f), new Vector2(480f, 50f));
        app.promptWarning = warn.gameObject;
        warn.gameObject.SetActive(false);
        app.okSprite = ButtonSprite("Green", true); app.deleteSprite = ButtonSprite("Red", true);
        app.promptOk = Chunky(box, "OK", "Create", "Green", 30, small: true);
        Place((RectTransform)app.promptOk.transform, BR, new Vector2(-40f, 38f), new Vector2(232f, 60f));
        app.promptOkLabel = app.promptOk.GetComponentInChildren<Text>();
        app.promptCancel = Chunky(box, "Cancel", "Cancel", "Cream", 30, small: true);
        Place((RectTransform)app.promptCancel.transform, BL, new Vector2(40f, 38f), new Vector2(232f, 60f));
        ask.gameObject.SetActive(false);

        Save(win, "Code");
    }

    private static FileRow FileRowTemplate(Transform templates)
    {
        RectTransform rt = R("File", templates);
        var row = rt.gameObject.AddComponent<FileRow>();
        rt.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        row.background = Img(rt, Color.white, tag, raycast: true, onSelf: true);
        row.selectedColor = FarmUI.Hex("#FFD23F");
        row.button = Tint(rt.gameObject.AddComponent<Button>(), row.background);
        row.inner = Stretch(R("Inner", rt));
        row.openArrow = Icon("Down"); row.closedArrow = Icon("Next"); row.folderIcon = Icon("Folder"); row.fileIcon = Icon("File");
        row.arrow = Img(Place(R("Arrow", row.inner), Left, new Vector2(8f, 0f), new Vector2(18f, 18f)), Color.white, row.openArrow, onSelf: true);
        row.icon = Img(Place(R("Icon", row.inner), Left, new Vector2(30f, 0f), new Vector2(26f, 26f)), Color.white, row.folderIcon, onSelf: true);
        row.icon.preserveAspect = true;
        row.label = Body(row.inner, "Name", "hello.py", 21, Ink);
        Stretch(row.label.rectTransform);
        row.label.rectTransform.offsetMin = new Vector2(64f, 2f); row.label.rectTransform.offsetMax = new Vector2(-6f, 0f);
        FitText(row.label, 13);
        return row;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Manual
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildManual()
    {
        const float ChaptersW = 256f;
        FarmWindow win = Window("Manual", new Vector2(1230f, 800f), out RectTransform c);
        var app = win.gameObject.AddComponent<ManualApp>();

        (string page, string label)[] chapters =
        {
            ("home", "Welcome"), ("getting-started", "First flight"), ("python-basics", "Python basics"), ("shortcuts", "Code shortcuts"),
            ("drone-api", "Drone commands"), ("drone-window", "Drones and pods"), ("energy", "Drone energy"),
            ("power", "Power"), ("farming", "Farming"), ("defence", "Bots and raids"),
        };
        app.chapterSprite = ButtonSprite("Cream", true);
        app.chapterOpenSprite = ButtonSprite("Orange", true);
        app.chapters = new ManualApp.Chapter[chapters.Length];
        for (int i = 0; i < chapters.Length; i++)
        {
            Button b = Chunky(c, chapters[i].label, chapters[i].label, "Cream", 25, small: true, inset: 20f);
            Place((RectTransform)b.transform, TL, new Vector2(0f, -i * 66f), new Vector2(ChaptersW, 56f));
            app.chapters[i] = new ManualApp.Chapter { page = chapters[i].page, button = b, image = b.GetComponent<Image>() };
        }

        app.scroll = Scroll(c, "Page", paper, 16f, out app.content, out _);
        Edge((RectTransform)app.scroll.transform, ChaptersW + 16f, 0f, 0f, 0f);
        Stack(app.content, 12f, new RectOffset(18, 18, 12, 24));

        Transform t = Templates(win);
        app.heading = Block(t, "Heading", Title(t, "Text", "Getting started", 40, 0f, Ink, TextAnchor.MiddleLeft), new RectOffset(0, 0, 8, 10));
        RectTransform rule = R("Rule", app.heading.transform);
        rule.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        rule.anchorMin = Vector2.zero; rule.anchorMax = BR; rule.pivot = new Vector2(0.5f, 0f);
        rule.offsetMin = Vector2.zero; rule.offsetMax = new Vector2(0f, 4f);
        Img(rule, FarmUI.Hex("#E2C48C"), null, onSelf: true);
        app.subheading = Block(t, "Subheading", Title(t, "Text", "Loops", 28, 0f, Good, TextAnchor.MiddleLeft), new RectOffset(0, 0, 10, 0));
        app.paragraph = Block(t, "Paragraph", Plain(Body(t, "Text", "Text", 21, Ink, TextAnchor.UpperLeft)), new RectOffset());
        app.note = Block(t, "Tip", Plain(Body(t, "Text", "Tip", 21, Dark, TextAnchor.UpperLeft)), new RectOffset(20, 20, 14, 16));
        Img(app.note.transform, FarmUI.Hex("#FFE08A"), tag, onSelf: true);
        Text code = Plain(Mono(t, "Text", "move(\"up\", 2)", 19, FarmUI.Chalk));
        app.code = Block(t, "Code", code, new RectOffset(24, 20, 20, 20));
        code.horizontalOverflow = HorizontalWrapMode.Overflow;   // code never wraps
        Img(app.code.transform, Color.white, chalk, onSelf: true);

        Button link = Chunky(t, "Link", "Next: Python basics", "Blue", 24, small: true, inset: 22f);
        link.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
        RectTransform arrow = Place(R("Arrow", link.transform), Right, new Vector2(-18f, 3f), new Vector2(26f, 26f));
        Img(arrow, Color.white, Icon("Right"), onSelf: true).preserveAspect = true;
        app.link = link.gameObject.AddComponent<ManualBlock>();
        app.link.button = link;
        app.link.text = link.GetComponentInChildren<Text>();
        Save(win, "Manual");
    }

    /// <summary>Text in a box that takes its height from the text.</summary>
    private static ManualBlock Block(Transform templates, string name, Text text, RectOffset padding)
    {
        RectTransform rt = R(name, templates);
        text.transform.SetParent(rt, false);
        Stack(rt, 0f, padding, fit: false);
        var b = rt.gameObject.AddComponent<ManualBlock>();
        b.text = text;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        return b;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Upgrades
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildUpgrades()
    {
        FarmWindow win = Window("Upgrades", new Vector2(980f, 800f), out RectTransform c);
        var app = win.gameObject.AddComponent<UpgradesApp>();
        Text sub = Body(c, "Hint", "Teach your drones new tricks. You can use them in your scripts right away.", 21, Dark);
        Place(sub.rectTransform, TL, new Vector2(6f, 4f), new Vector2(860f, 34f));
        ScrollRect list = Scroll(c, "List", paper, 16f, out app.list, out _);
        Edge((RectTransform)list.transform, 0f, 0f, 0f, 42f);
        Stack(app.list, 12f, new RectOffset(8, 8, 6, 14));

        Transform t = Templates(win);
        app.tierTemplate = Title(t, "Tier", "Tier 1", 30, 0f, InkSoft, TextAnchor.LowerLeft);
        app.tierTemplate.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;

        RectTransform rt = R("Card", t);
        Img(rt, Color.white, paperRow, onSelf: true);
        VerticalLayoutGroup v = Stack(rt, 8f, new RectOffset(22, 214, 16, 20), fit: false);
        v.childForceExpandWidth = false;
        var card = rt.gameObject.AddComponent<UpgradeCard>();
        card.title = Title(rt, "Title", "Ground Scanner", 28, 0f, Ink, TextAnchor.MiddleLeft);
        RectTransform pillBox = R("Command", rt);
        Img(pillBox, Color.white, chalkField, onSelf: true);
        Stack(pillBox, 0f, new RectOffset(16, 16, 9, 9), fit: false);
        card.signature = Mono(pillBox, "Text", "scan()", 18, FarmUI.ChalkYellow);
        card.signature.horizontalOverflow = HorizontalWrapMode.Wrap;
        card.description = Plain(Body(rt, "Description", "What it does", 20, Ink, TextAnchor.UpperLeft));
        card.unlockButton = Chunky(rt, "Unlock", "Unlock", "Green", 28, small: true);
        card.unlockButton.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Place((RectTransform)card.unlockButton.transform, Right, new Vector2(-22f, 2f), new Vector2(170f, 62f));
        RectTransform got = R("Unlocked", rt);
        got.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Place(got, Right, new Vector2(-22f, 2f), new Vector2(170f, 46f));
        Img(got, FarmUI.Hex("#CDE8B4"), tag, onSelf: true);
        Stretch(Title(got, "Text", "Unlocked", 25, 0f, Good).rectTransform);
        card.unlockedTag = got.gameObject;
        app.cardTemplate = card;
        Save(win, "Upgrades");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Terminal
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildTerminal()
    {
        FarmWindow win = Window("Terminal", new Vector2(1040f, 640f), out RectTransform c);
        var app = win.gameObject.AddComponent<TerminalApp>();
        app.statusText = Body(c, "Status", "Host, operator. Cheats on", 21, Dark);
        Place(app.statusText.rectTransform, TL, new Vector2(6f, 4f), new Vector2(860f, 34f));
        app.output = Log(c, "Output", 19);
        app.output.maxLines = 400;
        Edge((RectTransform)app.output.transform, 0f, 0f, 70f, 42f);
        app.input = ChalkInput<InputField>(c, "Input", "Type a command. help lists them", 20, multiline: false);
        var irt = (RectTransform)app.input.transform;
        irt.anchorMin = BL; irt.anchorMax = BR; irt.pivot = new Vector2(0.5f, 0f);
        irt.offsetMin = Vector2.zero; irt.offsetMax = new Vector2(-134f, 58f);
        ((RectTransform)app.input.textComponent.transform.parent).offsetMin = new Vector2(48f, 6f);
        Text sign = Mono(irt, "Prompt", ">", 24, FarmUI.ChalkGreen);
        Place(sign.rectTransform, Left, new Vector2(20f, 0f), new Vector2(24f, 40f));
        sign.alignment = TextAnchor.MiddleLeft;
        app.clearButton = Chunky(c, "Clear", "Clear", "Cream", 26, small: true);
        Place((RectTransform)app.clearButton.transform, BR, new Vector2(0f, 1f), new Vector2(120f, 56f));
        Save(win, "Terminal");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Pieces
    // ══════════════════════════════════════════════════════════════════════

    private static FarmWindow Window(string title, Vector2 size, out RectTransform content)
    {
        RectTransform rt = Place(R(title, null), Mid, Vector2.zero, size);
        Board(rt);
        var win = rt.gameObject.AddComponent<FarmWindow>();   // adds the CanvasGroup
        win.group = rt.GetComponent<CanvasGroup>();
        win.gripHeight = HeadH;
        Text t = Title(rt, "Title", title, 44, 4.5f, Color.white, TextAnchor.MiddleLeft);
        Place(t.rectTransform, TL, new Vector2(Side + 8f, -18f), new Vector2(500f, 56f));

        content = Stretch(R("Content", rt));
        content.offsetMin = new Vector2(Side, FootH); content.offsetMax = new Vector2(-Side, -HeadH);

        // Out of battery: covers the app but not its title, so it can still be moved and closed.
        RectTransform cover = Stretch(R("Out of Battery", rt));
        cover.offsetMin = new Vector2(Side - 8f, FootH - 8f); cover.offsetMax = new Vector2(-Side + 8f, -HeadH + 8f);
        Img(cover, Color.white, paper, raycast: true, onSelf: true);
        Img(Place(R("Icon", cover), Mid, new Vector2(0f, 70f), new Vector2(170f, 117f)), Color.white, Icon("NoBattery"), onSelf: true);
        Place(Title(cover, "Title", "Out of battery", 42, 0f, Ink).rectTransform, Mid, new Vector2(0f, -36f), new Vector2(800f, 56f));
        Place(Body(cover, "Hint", "Stand near a Laptop Charger that has power.", 23, InkSoft, TextAnchor.MiddleCenter).rectTransform,
              Mid, new Vector2(0f, -84f), new Vector2(800f, 36f));
        win.batteryCover = cover.gameObject;
        cover.gameObject.SetActive(false);

        win.closeButton = IconButton(rt, "Close", "Cross", "Red", 32f);
        Corner(win.closeButton, -20f, 66f);
        win.minimizeButton = IconButton(rt, "Minimise", "Minus", "Cream", 28f);
        Corner(win.minimizeButton, -92f, 58f);
        return win;
    }

    private static void Corner(Button b, float x, float size)
    {
        var rt = (RectTransform)b.transform;
        rt.anchorMin = rt.anchorMax = TR; rt.pivot = Mid;
        rt.anchoredPosition = new Vector2(x, -20f - (66f - size) * 0.25f); rt.sizeDelta = new Vector2(size, size);
    }

    private static Transform Templates(FarmWindow win)
    {
        RectTransform t = R("Templates", win.transform);
        t.sizeDelta = new Vector2(800f, 100f);
        t.gameObject.SetActive(false);
        return t;
    }

    private static void Save(FarmWindow win, string name)
    {
        // Templates are copied, then switched on.
        Transform t = win.transform.Find("Templates");
        if (t != null) foreach (Transform child in t) child.gameObject.SetActive(false);
        win.batteryCover.transform.SetAsLastSibling();
        win.minimizeButton.transform.SetAsLastSibling();
        win.closeButton.transform.SetAsLastSibling();
        PrefabUtility.SaveAsPrefabAsset(win.gameObject, Dir + name + ".prefab");
        Object.DestroyImmediate(win.gameObject);
    }

    /// <summary>Stretched, with a gap on each side. right &gt; 0 sets a fixed width from the left instead.</summary>
    private static void Edge(RectTransform rt, float left, float rightGap, float bottom, float top, float right = 0f)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = right > 0f ? TL : TR;
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(right > 0f ? right : -rightGap, -top);
    }

    private static VerticalLayoutGroup Stack(RectTransform rt, float spacing, RectOffset padding = null, bool fit = true)
    {
        var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = padding ?? new RectOffset();
        v.spacing = spacing;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        if (fit) rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return v;
    }

    private static ScrollRect Scroll(Transform parent, string name, Sprite sheet, float pad, out RectTransform content, out Image handle)
    {
        RectTransform rt = R(name, parent);
        Img(rt, Color.white, sheet, raycast: true, onSelf: true);
        var s = rt.gameObject.AddComponent<ScrollRect>();
        s.horizontal = false;
        s.movementType = ScrollRect.MovementType.Clamped;
        s.scrollSensitivity = 40f;

        s.viewport = Stretch(R("Viewport", rt));
        s.viewport.offsetMin = new Vector2(pad, pad); s.viewport.offsetMax = new Vector2(-pad - BarW - 4f, -pad);
        s.viewport.gameObject.AddComponent<RectMask2D>();
        content = R("Content", s.viewport);
        content.anchorMin = TL; content.anchorMax = Vector2.one; content.pivot = Top;
        content.offsetMin = content.offsetMax = Vector2.zero;
        s.content = content;

        RectTransform bar = R("Scrollbar", rt);
        bar.anchorMin = BR; bar.anchorMax = Vector2.one; bar.pivot = Right;
        bar.offsetMin = new Vector2(-pad - BarW + 2f, pad); bar.offsetMax = new Vector2(-pad + 2f, -pad);
        bool dark = sheet == chalk;
        Img(bar, dark ? FarmUI.Hex("#223026") : FarmUI.Hex("#E2C48C"), r6, raycast: true, onSelf: true);
        s.verticalScrollbar = bar.gameObject.AddComponent<Scrollbar>();
        s.verticalScrollbar.direction = Scrollbar.Direction.BottomToTop;
        RectTransform h = Stretch(R("Handle", Stretch(R("Sliding Area", bar))));
        handle = Img(h, dark ? FarmUI.Hex("#6E8573") : FarmUI.Hex("#C98645"), r6, raycast: true, onSelf: true);
        s.verticalScrollbar.handleRect = h;
        s.verticalScrollbar.targetGraphic = handle;
        s.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return s;
    }

    private static ChalkLog Log(Transform parent, string name, int size)
    {
        ScrollRect s = Scroll(parent, name, chalk, 14f, out RectTransform content, out _);
        Stack(content, 0f, new RectOffset(8, 8, 2, 4));
        var log = s.gameObject.AddComponent<ChalkLog>();
        log.scroll = s;
        log.text = Mono(content, "Lines", "", size, FarmUI.Chalk);
        log.text.horizontalOverflow = HorizontalWrapMode.Wrap;
        return log;
    }

    private static Button ClearButton(RectTransform log)
    {
        Button b = Chunky(log, "Clear", "Clear", "Cream", 20, small: true);
        Place((RectTransform)b.transform, TR, new Vector2(-38f, -12f), new Vector2(88f, 42f));
        return b;
    }

    private static T ChalkInput<T>(Transform parent, string name, string placeholder, int size, bool multiline) where T : InputField
    {
        T f = Input<T>(parent, name, placeholder);
        ((Image)f.targetGraphic).sprite = multiline ? chalk : chalkField;
        var area = (RectTransform)f.textComponent.transform.parent;
        area.offsetMin = new Vector2(20f, multiline ? 16f : 6f); area.offsetMax = new Vector2(-18f, multiline ? -18f : -6f);
        foreach (Text t in new[] { f.textComponent, (Text)f.placeholder })
        {
            t.font = mono; t.fontSize = size;
            t.alignment = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            t.color = t == f.placeholder ? FarmUI.ChalkMuted : FarmUI.Chalk;
        }
        f.caretColor = FarmUI.ChalkYellow;
        f.selectionColor = new Color(0.66f, 0.89f, 0.49f, 0.35f);
        f.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
        return f;
    }

    private static Text Mono(Transform parent, string name, string text, int size, Color color)
    {
        Text t = Txt(parent, name, text, size, color, TextAnchor.UpperLeft);
        t.font = mono;
        return t;
    }

    /// <summary>Wraps, and shows &lt;angle brackets&gt; as they are.</summary>
    private static Text Plain(Text t)
    {
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.supportRichText = false;
        return t;
    }
}
