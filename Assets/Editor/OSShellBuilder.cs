// Assets/Editor/OSShellBuilder.cs
// FarmOS ▸ UI ▸ Build OS Shell
//
// Generates Assets/Resources/UI/OSShell.prefab: boot and sign-in, main menu, its
// boards (Worlds, New world, Play together, Settings), the loading screen, the
// pause board and the laptop. After that, everything is edited in prefab mode like
// any hand-made UI; this builder is only for starting over.
//
// Running it again REPLACES the prefab, so it asks first.
//
// TWO LOOKS. Everything is the cartoon farm look (wood boards, paper, chunky
// buttons; art in Assets/Art/UI/Farm) except the laptop's top bar, dock and
// framed game, which are still the plain dark ones.
using System.IO;
using FarmOS.OS;
using FarmOS.Shell;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class OSShellBuilder
{
    private const string FarmDir         = "Assets/Art/UI/Farm";
    private const string SpriteDir       = "Assets/Art/UI/Shell";
    private const string PrefabDir       = "Assets/Resources/UI";
    private const string ShellPrefabFile = PrefabDir + "/OSShell.prefab";

    // ── Farm look ───────────────────────────────────────────────────────────
    internal static Font title, body;
    internal static Sprite farm, wood, paper, paperRow, field, pill, track, fill, rope, codeBox;

    internal static readonly Color Ink      = FarmUI.Hex("#4A2A14");
    internal static readonly Color InkSoft  = FarmUI.Hex("#7A5230");
    internal static readonly Color Gold     = FarmUI.Hex("#FFD23F");
    internal static readonly Color Good     = FarmUI.Hex("#2F6B14");
    internal static readonly Color Bad      = FarmUI.Hex("#A82A17");
    internal static readonly Color RowLine  = FarmUI.Hex("#A87843");
    internal static readonly Color Sky      = FarmUI.Hex("#7CC8F2");
    internal static readonly Color Shade    = new Color(0.15f, 0.086f, 0.04f, 0.5f);
    internal static readonly Color DropEdge = new Color(0.157f, 0.078f, 0.031f, 0.34f);

    // ── Laptop look ─────────────────────────────────────────────────────────
    internal static Sprite r2, r6, r10, r14, circle, noBatteryIcon;
    internal static readonly Color TopBarBg    = new Color(0f, 0f, 0f, 0.92f);
    internal static readonly Color DockBg      = new Color(0.07f, 0.08f, 0.08f, 0.78f);
    internal static readonly Color WindowBg    = FarmUI.Hex("#242729");
    internal static readonly Color HeaderBg    = FarmUI.Hex("#2B2E30");
    internal static readonly Color TextMain    = FarmUI.Hex("#EDEFF0");

    [MenuItem("FarmOS/UI/Build OS Shell")]
    private static void BuildFromMenu() => Build(confirmReplace: true);

    public static void Build(bool confirmReplace)
    {
        if (confirmReplace && File.Exists(ShellPrefabFile) && !EditorUtility.DisplayDialog("Rebuild OS Shell?",
                "This replaces the OSShell prefab. Any edits you made to it will be lost.", "Rebuild", "Cancel"))
            return;

        LoadArt();
        Directory.CreateDirectory(PrefabDir);

        // OSShell.Ensure() creates the prefab once and keeps it for the whole run.
        GameObject rootGo = NewCanvas("OSShell", 250);   // above the HUD and inventory (50)
        var os = rootGo.AddComponent<OSShell>();
        os.desktop = BuildDesktop(rootGo.transform);
        os.boot = BuildBoot(rootGo.transform);           // after desktop = drawn on top
        os.noBatteryIcon = noBatteryIcon;
        os.boot.gameObject.SetActive(false);             // switched on by BootScreen.RunBoot

        PrefabUtility.SaveAsPrefabAsset(rootGo, ShellPrefabFile);
        Object.DestroyImmediate(rootGo);

        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(ShellPrefabFile);
        Debug.Log("[OSShellBuilder] Built " + ShellPrefabFile);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Boot + sign-in
    // ══════════════════════════════════════════════════════════════════════

    internal static BootScreen BuildBoot(Transform root)
    {
        RectTransform rt = Stretch(R("Boot", root));
        Img(rt, Sky, null, raycast: true, onSelf: true);
        FarmPicture(rt, out _);
        var boot = rt.gameObject.AddComponent<BootScreen>();
        boot.group = rt.gameObject.AddComponent<CanvasGroup>();
        boot.logoCenterPosition = new Vector2(0f, 90f);
        boot.logoBottomPosition = new Vector2(0f, 340f);   // slides UP, above the sign-in board
        boot.logoBottomScale = 0.82f;

        RectTransform logo = Sign(rt, new Vector2(0.5f, 0.5f), boot.logoCenterPosition, false);
        boot.logo = logo;
        boot.logoGroup = logo.gameObject.AddComponent<CanvasGroup>();

        RectTransform prog = Place(R("Progress", rt), new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), new Vector2(560f, 100f));
        boot.progressGroup = prog.gameObject.AddComponent<CanvasGroup>();
        boot.progressFill = Bar(prog, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(560f, 48f), out _);
        boot.statusText = Title(prog, "Status", "Loading…", 28, 3.5f, Color.white);
        Place(boot.statusText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -62f), new Vector2(900f, 36f));

        boot.loginCard = BuildLoginCard(rt);
        boot.loginCard.gameObject.SetActive(false);

        RectTransform bar = TopStrip(rt, "LoginTopBar", 110f);
        boot.topBarGroup = bar.gameObject.AddComponent<CanvasGroup>();
        boot.topBarGroup.alpha = 0f;
        boot.powerButton = Chunky(bar, "Quit", "Quit", "Cream", 26, small: true);
        Place((RectTransform)boot.powerButton.transform, Vector2.one, new Vector2(-48f, -36f), new Vector2(140f, 62f));
        return boot;
    }

    /// <summary>One field at a time on a small board (see LoginCard for the steps).</summary>
    internal static LoginCard BuildLoginCard(Transform parent)
    {
        RectTransform rt = Place(R("LoginCard", parent), new Vector2(0.5f, 0.5f), new Vector2(0f, -100f), new Vector2(660f, 540f));
        var card = rt.gameObject.AddComponent<LoginCard>();
        card.group = rt.gameObject.AddComponent<CanvasGroup>();
        Board(rt);
        RectTransform sheet = Stretch(R("Paper", rt), 28f);
        sheet.offsetMin = new Vector2(28f, 36f);
        Img(sheet, Color.white, paper, onSelf: true);

        RectTransform avatar = Place(R("Avatar", rt), new Vector2(0.5f, 1f), new Vector2(0f, -52f), new Vector2(104f, 104f));
        Img(avatar, Color.white, Icon("Farmer"), onSelf: true);

        card.usernameLabel = Body(rt, "UsernameLabel", "sleepyy", 22, Ink, TextAnchor.MiddleCenter);
        Place(card.usernameLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -162f), new Vector2(560f, 30f));
        card.usernameLabel.gameObject.SetActive(false);

        RectTransform form = Stretch(R("Form", rt));
        card.formGroup = form.gameObject.AddComponent<CanvasGroup>();

        Vector2 pos = new Vector2(0f, -202f), size = new Vector2(400f, 62f);
        card.usernameFocusRing = FocusRing(form, "UsernameFocus", pos, size);
        card.usernameField = Input(form, "Username", "Email");   // email step; reused for the username
        Place((RectTransform)card.usernameField.transform, new Vector2(0.5f, 1f), pos, size);

        card.passwordFocusRing = FocusRing(form, "PasswordFocus", pos, size);
        card.passwordField = Input(form, "Password", "Password", password: true);
        Place((RectTransform)card.passwordField.transform, new Vector2(0.5f, 1f), pos, size);
        card.passwordField.gameObject.SetActive(false);

        card.backButton = IconButton(form, "Back", "Left", "Cream");
        Place((RectTransform)card.backButton.transform, new Vector2(0.5f, 1f), new Vector2(-244f, -204f), new Vector2(60f, 60f));
        card.backButton.gameObject.SetActive(false);
        card.nextButton = IconButton(form, "Next", "Right", "Green");
        Place((RectTransform)card.nextButton.transform, new Vector2(0.5f, 1f), new Vector2(244f, -204f), new Vector2(60f, 60f));

        card.guestButton = Chunky(form, "ContinueAsGuest", "Continue as guest", "Orange", 28, small: true);
        Place((RectTransform)card.guestButton.transform, new Vector2(0.5f, 1f), new Vector2(0f, -332f), new Vector2(330f, 66f));

        card.modeButton = Link(form, "CreateAccount", "Create an account", new Vector2(0f, -416f), out card.modeLabel);

        card.errorColor = Bad;
        card.infoColor = Good;
        card.errorText = Body(rt, "Error", "", 20, Bad, TextAnchor.MiddleCenter);
        Place(card.errorText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -272f), new Vector2(560f, 50f));
        card.errorText.horizontalOverflow = HorizontalWrapMode.Wrap;
        card.busyText = Body(rt, "Busy", "Signing in…", 22, Ink, TextAnchor.MiddleCenter);
        Place(card.busyText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -272f), new Vector2(560f, 50f));
        card.busyText.gameObject.SetActive(false);

        BuildPasswordReset(card, form, pos);
        return card;
    }

    /// <summary>
    /// "Forgot password?" (password step), the row of 8 code boxes with one invisible
    /// field over them that takes the typing, and "Send a new code". Shares the field
    /// row's position, so only one of field / boxes shows.
    /// </summary>
    internal static void BuildPasswordReset(LoginCard card, Transform form, Vector2 pos)
    {
        const int Digits = 8;
        const float BoxW = 46f, Gap = 6f, BoxH = 60f;

        card.forgotButton = Link(form, "ForgotPassword", "Forgot password?", new Vector2(0f, -416f), out _);
        card.forgotButton.gameObject.SetActive(false);
        card.resendButton = Link(form, "ResendCode", "Send a new code", new Vector2(0f, -416f), out _);
        card.resendButton.gameObject.SetActive(false);

        RectTransform row = Place(R("CodeRow", form), new Vector2(0.5f, 1f), pos, new Vector2(Digits * BoxW + (Digits - 1) * Gap, BoxH));
        card.codeRow = row;
        card.codeBoxes = new Image[Digits];
        card.codeDigits = new Text[Digits];
        card.codeBoxColor = RowLine;
        card.codeBoxActive = FarmUI.Hex("#F08A00");

        for (int i = 0; i < Digits; i++)
        {
            RectTransform box = Place(R($"Box{i + 1}", row), new Vector2(0f, 0.5f), new Vector2(i * (BoxW + Gap), 0f), new Vector2(BoxW, BoxH));
            card.codeBoxes[i] = Img(box, RowLine, codeBox, onSelf: true);
            RectTransform face = Stretch(R("Face", box), 4f);   // the box colour reads as an outline
            Img(face, Color.white, codeBox, onSelf: true);
            card.codeDigits[i] = Title(face, "Digit", "", 32, 0f, Ink);
            Stretch(card.codeDigits[i].rectTransform);
        }

        var none = new Color(0f, 0f, 0f, 0f);
        RectTransform input = Stretch(R("CodeInput", row));
        Image hit = Img(input, none, null, raycast: true, onSelf: true);
        Text hidden = Body(input, "Text", "", 16, none);
        Stretch(hidden.rectTransform);
        hidden.supportRichText = false;
        var f = input.gameObject.AddComponent<InputField>();
        f.targetGraphic = hit;
        f.transition = Selectable.Transition.None;
        f.textComponent = hidden;
        f.contentType = InputField.ContentType.IntegerNumber;
        f.lineType = InputField.LineType.SingleLine;
        f.characterLimit = Digits;
        f.customCaretColor = true;
        f.caretColor = none;
        f.selectionColor = none;
        card.codeInput = f;
        row.gameObject.SetActive(false);
    }

    internal static Graphic FocusRing(Transform parent, string name, Vector2 pos, Vector2 size)
    {
        RectTransform ring = Place(R(name, parent), new Vector2(0.5f, 1f), pos + new Vector2(0f, 5f), size + new Vector2(10f, 10f));
        Image img = Img(ring, FarmUI.Hex("#F6A62B"), codeBox, onSelf: true);
        img.enabled = false;
        return img;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Desktop
    // ══════════════════════════════════════════════════════════════════════

    internal static DesktopShell BuildDesktop(Transform root)
    {
        RectTransform rt = Stretch(R("Desktop", root));
        var desk = rt.gameObject.AddComponent<DesktopShell>();
        desk.group = rt.gameObject.AddComponent<CanvasGroup>();

        BuildMenuScreen(rt, desk);
        desk.gameWindow = BuildGameWindow(rt, desk);

        // Laptop: app windows, dock, top bar.
        RectTransform windows = Stretch(R("Windows", rt));
        windows.offsetMin = new Vector2(0f, 84f);    // above the dock
        windows.offsetMax = new Vector2(0f, -32f);   // below the top bar
        desk.windowLayer = windows;
        desk.windowLayerGroup = windows.gameObject.AddComponent<CanvasGroup>();
        BuildDock(rt, desk);
        BuildTopBar(rt, desk);

        desk.pauseBoard = BuildPauseBoard(rt);
        BuildBoards(rt, desk);                       // over the pause board, for its Settings
        return desk;
    }

    internal static void BuildMenuScreen(Transform parent, DesktopShell desk)
    {
        RectTransform rt = Stretch(R("MainMenu", parent));
        desk.menuScreen = rt.gameObject;
        Img(rt, Sky, null, raycast: true, onSelf: true);
        desk.wallpaperImage = FarmPicture(rt, out desk.wallpaperFitter);

        Sign(rt, new Vector2(0f, 1f), new Vector2(96f, -52f), true);

        // Continue
        Button go = Chunky(rt, "Continue", null, "Green", 0);
        Place((RectTransform)go.transform, new Vector2(0f, 1f), new Vector2(96f, -306f), new Vector2(520f, 148f));
        ButtonIcon(go, "Play", 34f, 66f, 6f);
        var cont = go.gameObject.AddComponent<ContinueWidget>();
        cont.button = go;
        cont.titleText = Title(go.transform, "Title", "Continue", 54, 5f, Color.white, TextAnchor.MiddleLeft);
        Place(cont.titleText.rectTransform, new Vector2(0f, 1f), new Vector2(124f, -20f), new Vector2(370f, 60f));
        cont.detailText = Body(go.transform, "Detail", "Green Valley, 6h 32m played", 23, FarmUI.Hex("#17350A"));
        Place(cont.detailText.rectTransform, new Vector2(0f, 1f), new Vector2(122f, -84f), new Vector2(372f, 32f));
        FitText(cont.detailText, 15);
        desk.continueWidget = cont;

        desk.worldsButton = Chunky(rt, "Worlds", "Worlds", "Orange", 42, inset: 112f);
        Place((RectTransform)desk.worldsButton.transform, new Vector2(0f, 1f), new Vector2(96f, -476f), new Vector2(520f, 98f));
        ButtonIcon(desk.worldsButton, "Globe", 34f, 52f, 5f);
        desk.togetherButton = Chunky(rt, "PlayTogether", "Play together", "Blue", 42, inset: 112f);
        Place((RectTransform)desk.togetherButton.transform, new Vector2(0f, 1f), new Vector2(96f, -596f), new Vector2(520f, 98f));
        ButtonIcon(desk.togetherButton, "People", 34f, 52f, 5f);
        desk.settingsButton = Chunky(rt, "Settings", "Settings", "Cream", 34);
        Place((RectTransform)desk.settingsButton.transform, new Vector2(0f, 1f), new Vector2(96f, -716f), new Vector2(249f, 88f));
        desk.quitGameButton = Chunky(rt, "Quit", "Quit", "Cream", 34);
        Place((RectTransform)desk.quitGameButton.transform, new Vector2(0f, 1f), new Vector2(367f, -716f), new Vector2(249f, 88f));

        // Account
        RectTransform acc = Place(R("Account", rt), Vector2.one, new Vector2(-56f, -48f), new Vector2(350f, 88f));
        Img(acc, Color.white, pill, onSelf: true);
        Drop(acc.gameObject, 8f);
        RectTransform face = Place(R("Avatar", acc), new Vector2(0f, 0.5f), new Vector2(15f, 2f), new Vector2(58f, 58f));
        Img(face, Color.white, Icon("Farmer"), onSelf: true);
        desk.accountName = Title(acc, "Name", "Sleepyy", 30, 0f, Ink, TextAnchor.MiddleLeft);
        Place(desk.accountName.rectTransform, new Vector2(0f, 1f), new Vector2(88f, -13f), new Vector2(236f, 34f));
        FitText(desk.accountName, 18);
        desk.accountStatus = Body(acc, "Status", "Worlds synced", 19, Good);
        Place(desk.accountStatus.rectTransform, new Vector2(0f, 1f), new Vector2(88f, -46f), new Vector2(240f, 24f));
        desk.accountButton = Chunky(rt, "AccountButton", "Log out", "Cream", 24, small: true);
        Place((RectTransform)desk.accountButton.transform, Vector2.one, new Vector2(-56f, -152f), new Vector2(150f, 58f));
        desk.accountButtonLabel = desk.accountButton.GetComponentInChildren<Text>();

        desk.wallpaperButton = Chunky(rt, "EditBackground", "Edit background", "Cream", 26, small: true, inset: 72f);
        Place((RectTransform)desk.wallpaperButton.transform, new Vector2(1f, 0f), new Vector2(-56f, 52f), new Vector2(296f, 68f));
        ButtonIcon(desk.wallpaperButton, "Brush", 20f, 40f, 3f);
    }

    internal static PauseBoard BuildPauseBoard(Transform parent)
    {
        RectTransform rt = Stretch(R("PauseBoard", parent));
        Img(rt, Shade, null, raycast: true, onSelf: true);
        var pb = rt.gameObject.AddComponent<PauseBoard>();
        pb.group = rt.gameObject.AddComponent<CanvasGroup>();

        RectTransform board = Place(R("Board", rt), new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), new Vector2(620f, 800f));
        Board(board);
        pb.board = board;

        RectTransform plate = R("TitlePlate", board);
        plate.anchorMin = plate.anchorMax = new Vector2(0.5f, 1f);
        plate.pivot = new Vector2(0.5f, 0.5f);
        plate.anchoredPosition = new Vector2(0f, -8f);
        plate.sizeDelta = new Vector2(420f, 122f);
        Img(plate, Color.white, ButtonSprite("Red", false), onSelf: true);
        Drop(plate.gameObject, 8f);
        pb.titleText = Title(plate, "Title", "Paused", 66, 6.5f, Color.white);
        Stretch(pb.titleText.rectTransform).offsetMin = new Vector2(0f, 10f);

        float y = -104f;
        Button Row(string name, string label, string colour, float h, int size)
        {
            Button b = Chunky(board, name, label, colour, size);
            Place((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(520f, h));
            y -= h + 22f;
            return b;
        }
        pb.resumeButton      = Row("Resume", "Resume", "Green", 116f, 50);
        pb.saveButton        = Row("Save", "Save world", "Orange", 94f, 40);
        pb.laptopButton      = Row("Laptop", "Open laptop", "Blue", 94f, 40);
        pb.settingsButton    = Row("Settings", "Settings", "Cream", 88f, 36);
        pb.saveAndQuitButton = Row("SaveAndQuit", "Save and quit", "Cream", 88f, 36);
        pb.quitButton        = Link(board, "QuitWithoutSaving", "Quit without saving", new Vector2(0f, y), out pb.quitLabel);

        pb.statusText = Title(rt, "Status", "Green Valley", 28, 3.5f, Color.white);
        Place(pb.statusText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -432f), new Vector2(1200f, 40f));
        rt.gameObject.SetActive(false);
        return pb;
    }

    /// <summary>
    /// The loading screen, and the frame the game shrinks into while the laptop is
    /// open. GameWindow points the game cameras at the viewport, so the world really
    /// is drawn in there.
    /// </summary>
    internal static GameWindow BuildGameWindow(Transform parent, DesktopShell desk)
    {
        RectTransform frame = Stretch(R("GameWindow", parent));
        var gw = frame.gameObject.AddComponent<GameWindow>();
        gw.desktop = desk;
        gw.frame = frame;
        gw.frameGroup = frame.gameObject.AddComponent<CanvasGroup>();
        gw.frameGroup.alpha = 0f;
        gw.frameGroup.blocksRaycasts = false;

        RectTransform header = TopStrip(frame, "HeaderBar", gw.headerHeight);
        Elevate(Img(header, HeaderBg, r14, raycast: true, onSelf: true).gameObject);
        RectTransform square = R("SquareBottom", header);
        square.anchorMin = Vector2.zero; square.anchorMax = new Vector2(1f, 0f); square.pivot = new Vector2(0.5f, 0f);
        square.offsetMin = Vector2.zero; square.offsetMax = new Vector2(0f, 14f);
        Img(square, HeaderBg, null, onSelf: true);
        gw.header = header;
        gw.headerGroup = header.gameObject.AddComponent<CanvasGroup>();
        gw.titleText = Txt(header, "Title", "World", 15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(gw.titleText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 24f));

        RectTransform viewport = Stretch(R("Viewport", frame));
        gw.viewport = viewport;
        gw.viewportDim = Img(viewport, new Color(0f, 0f, 0f, 0f), null, onSelf: true);
        gw.viewportButton = viewport.gameObject.AddComponent<Button>();
        gw.viewportButton.transition = Selectable.Transition.None;

        // Loading screen
        RectTransform loading = Stretch(R("Loading", viewport));
        Img(loading, Sky, null, raycast: true, onSelf: true);   // also keeps clicks off the menu behind it
        gw.loadingGroup = loading.gameObject.AddComponent<CanvasGroup>();
        FarmPicture(loading, out _);
        Sign(loading, new Vector2(0.5f, 1f), new Vector2(0f, -52f), true);

        RectTransform board = Place(R("Board", loading), new Vector2(0.5f, 0f), new Vector2(0f, 96f), new Vector2(900f, 236f));
        Board(board);
        gw.loadingTitle = Title(board, "World", "Green Valley", 46, 4.5f, Color.white);
        Place(gw.loadingTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(820f, 56f));
        FitText(gw.loadingTitle, 24);
        gw.barFill = Bar(board, new Vector2(0.5f, 1f), new Vector2(0f, -96f), new Vector2(820f, 54f), out gw.percentLabel);
        Color dark = FarmUI.Hex("#3A1E0C");
        gw.statusLabel = Body(board, "Status", "Loading world…", 23, dark);
        Place(gw.statusLabel.rectTransform, new Vector2(0f, 1f), new Vector2(46f, -162f), new Vector2(480f, 32f));
        gw.worldLabel = Body(board, "Detail", "1,840 blocks to rebuild", 23, dark, TextAnchor.MiddleRight);
        Place(gw.worldLabel.rectTransform, Vector2.one, new Vector2(-46f, -162f), new Vector2(400f, 32f));
        return gw;
    }

    // ── Laptop: top bar and dock ────────────────────────────────────────────

    internal static void BuildTopBar(Transform parent, DesktopShell desk)
    {
        RectTransform bar = TopStrip(parent, "TopBar", 32f);
        Img(bar, TopBarBg, null, raycast: true, onSelf: true);
        desk.topBarGroup = bar.gameObject.AddComponent<CanvasGroup>();

        Text brand = Txt(bar, "Brand", LogoRichText(), 15, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(brand.rectTransform, new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(160f, 24f));
        desk.clockText = Txt(bar, "Clock", "Dec 7  22:18", 15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(desk.clockText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 24f));
        BuildBattery(bar, desk);
        bar.gameObject.SetActive(false);
    }

    internal static void BuildDock(Transform parent, DesktopShell desk)
    {
        RectTransform dock = NewDock(parent, "Dock");
        desk.gameDockGroup = dock.gameObject.AddComponent<CanvasGroup>();
        desk.ideIcon      = DockIcon(dock, "FarmIDE", "</>", out desk.ideIndicator, 18);
        desk.browserIcon  = DockIcon(dock, "FarmNet Browser", "NET", out desk.browserIndicator, 16);
        desk.upgradesIcon = DockIcon(dock, "Upgrades", "▲", out desk.upgradesIndicator);
        desk.terminalIcon = DockIcon(dock, "Terminal", ">_", out desk.terminalIndicator, 18);
        dock.gameObject.SetActive(false);
    }

    /// <summary>macOS-style battery: "87%" then an outlined cell with a fill and a nub.</summary>
    internal static void BuildBattery(Transform bar, DesktopShell desk)
    {
        RectTransform root = Place(R("Battery", bar), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(160f, 24f));

        RectTransform body = Place(R("Body", root), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(26f, 13f));
        Img(body, TextMain, r2, onSelf: true);
        RectTransform inner = Stretch(R("Inner", body), 1.5f);
        Img(inner, Color.black, r2, onSelf: true);
        RectTransform cell = Stretch(R("Cell", inner), 1.5f);
        RectTransform fill = R("Fill", cell);
        fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(0.8f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        desk.batteryFillImage = Img(fill, TextMain, null, onSelf: true);
        desk.batteryFill = fill;

        RectTransform nub = Place(R("Nub", root), new Vector2(1f, 0.5f), new Vector2(-1f, 0f), new Vector2(2.5f, 5f));
        Img(nub, TextMain, null, onSelf: true);

        desk.batteryText = Txt(root, "Percent", "80%", 13, TextMain, TextAnchor.MiddleRight);
        Place(desk.batteryText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-38f, 0f), new Vector2(120f, 20f));
    }

    internal static RectTransform NewDock(Transform parent, string name)
    {
        RectTransform dock = Place(R(name, parent), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(200f, 72f));
        Img(dock, DockBg, r14, raycast: true, onSelf: true);
        var hlg = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(10, 10, 10, 10);
        hlg.spacing = 10f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = hlg.childControlHeight = false;
        hlg.childForceExpandWidth = hlg.childForceExpandHeight = false;
        dock.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        return dock;
    }

    internal static Button DockIcon(Transform dock, string label, string glyph, out Graphic indicator, int glyphSize = 26)
    {
        Button btn = Ghost(dock, "App_" + label, glyph, glyphSize, TextMain, out Text g);
        g.fontStyle = FontStyle.Bold;
        ((RectTransform)btn.transform).sizeDelta = new Vector2(52f, 52f);
        Img(btn.transform, new Color(1f, 1f, 1f, 0.06f), r10).transform.SetAsFirstSibling();   // resting tile
        Stretch((RectTransform)btn.transform.GetChild(0));
        g.transform.SetAsLastSibling();

        // "Open" dot under the icon, like macOS.
        RectTransform dot = R("Indicator", btn.transform);
        dot.anchorMin = dot.anchorMax = new Vector2(0.5f, 0f);
        dot.pivot = new Vector2(0.5f, 0.5f);
        dot.anchoredPosition = new Vector2(0f, -5f);
        dot.sizeDelta = new Vector2(5f, 5f);
        Image dotImg = Img(dot, FarmUI.Accent, circle, onSelf: true);
        dotImg.enabled = false;
        indicator = dotImg;

        // Name above the icon on hover.
        RectTransform tip = R("Tooltip", btn.transform);
        tip.anchorMin = tip.anchorMax = new Vector2(0.5f, 1f);
        tip.pivot = new Vector2(0.5f, 0f);
        tip.anchoredPosition = new Vector2(0f, 18f);
        tip.sizeDelta = new Vector2(150f, 30f);
        Img(tip, WindowBg, r6, onSelf: true);
        Text t = Txt(tip, "Label", label, 14, TextMain, TextAnchor.MiddleCenter);
        Stretch(t.rectTransform);
        tip.gameObject.SetActive(false);
        btn.gameObject.AddComponent<ShellTooltip>().tooltip = tip.gameObject;
        return btn;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Boards
    // ══════════════════════════════════════════════════════════════════════

    internal static void BuildBoards(Transform parent, DesktopShell desk)
    {
        RectTransform layer = Stretch(R("Boards", parent));
        desk.boardLayer = layer;

        RectTransform shade = Stretch(R("Shade", layer));
        Img(shade, Shade, null, raycast: true, onSelf: true);
        desk.boardShade = shade.gameObject.AddComponent<CanvasGroup>();
        ShellAnim.SetVisible(desk.boardShade, false);
        desk.boardShadeButton = shade.gameObject.AddComponent<Button>();
        desk.boardShadeButton.transition = Selectable.Transition.None;

        desk.worldsWindow      = BuildWorldsWindow(layer);
        desk.newWorldWindow    = BuildNewWorldWindow(layer);
        desk.settingsWindow    = BuildSettingsWindow(layer);
        desk.multiplayerWindow = BuildMultiplayerWindow(layer);
    }

    internal static WorldsWindow BuildWorldsWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "WorldsWindow", "Worlds", new Vector2(1040f, 800f), out RectTransform c, footer: 98f);
        var ww = win.gameObject.AddComponent<WorldsWindow>();
        ww.window = win;

        ww.newWorldButton = Chunky(win.transform, "NewWorld", "New world", "Green", 32);
        Place((RectTransform)ww.newWorldButton.transform, new Vector2(1f, 0f), new Vector2(-36f, 34f), new Vector2(250f, 78f));
        ww.statusText = Body(win.transform, "Status", "", 21, FarmUI.Hex("#3A1E0C"));
        Place(ww.statusText.rectTransform, Vector2.zero, new Vector2(44f, 38f), new Vector2(690f, 66f));
        ww.statusText.horizontalOverflow = HorizontalWrapMode.Wrap;

        RectTransform list = Stretch(R("List", c));
        var none = new Color(0f, 0f, 0f, 0f);
        Img(list, none, null, raycast: true, onSelf: true);
        var scroll = list.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;

        RectTransform viewport = Stretch(R("Viewport", list));
        viewport.gameObject.AddComponent<RectMask2D>();
        Img(viewport, none, null, raycast: true, onSelf: true);

        RectTransform content = R("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one; content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 12f;
        vlg.childControlWidth = vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        ww.listContent = content;

        ww.rowTemplate = BuildWorldRow(content);
        ww.rowTemplate.gameObject.SetActive(false);

        Text empty = Title(list, "EmptyState", "No worlds yet. Make your first one!", 30, 0f, InkSoft);
        Stretch(empty.rectTransform);
        ww.emptyState = empty.gameObject;
        empty.gameObject.SetActive(false);
        return ww;
    }

    internal static WorldRow BuildWorldRow(Transform content)
    {
        RectTransform rt = R("WorldRowTemplate", content);
        rt.gameObject.AddComponent<LayoutElement>().preferredHeight = 112f;
        Image bg = Img(rt, Color.white, paperRow, raycast: true, onSelf: true);
        var row = rt.gameObject.AddComponent<WorldRow>();
        row.openButton = Tint(rt.gameObject.AddComponent<Button>(), bg);

        row.nameText = Title(rt, "Name", "World name", 32, 0f, Ink, TextAnchor.MiddleLeft);
        Place(row.nameText.rectTransform, new Vector2(0f, 1f), new Vector2(26f, -16f), new Vector2(520f, 40f));
        FitText(row.nameText, 20);
        row.detailText = Body(rt, "Details", "7 Dec 2026, 20:40   ·   6h 32m   ·   1840 blocks   ·   12.4 KB", 20, InkSoft);
        Place(row.detailText.rectTransform, new Vector2(0f, 1f), new Vector2(26f, -62f), new Vector2(700f, 28f));
        row.seedText = Body(rt, "Seed", "Seed 12345  ·  Normal", 18, InkSoft, TextAnchor.MiddleRight);
        Place(row.seedText.rectTransform, Vector2.one, new Vector2(-24f, -18f), new Vector2(320f, 26f));

        row.deleteButton = Chunky(rt, "Delete", "Delete", "Red", 22, small: true);
        Place((RectTransform)row.deleteButton.transform, new Vector2(1f, 0f), new Vector2(-20f, 14f), new Vector2(124f, 50f));
        row.deleteLabel = row.deleteButton.GetComponentInChildren<Text>();
        return row;
    }

    internal static NewWorldWindow BuildNewWorldWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "NewWorldWindow", "New world", new Vector2(760f, 730f), out RectTransform c, footer: 98f);
        var nw = win.gameObject.AddComponent<NewWorldWindow>();
        nw.window = win;
        const float W = 640f, Half = 310f;

        FormLabel(c, "World name", 0f, 0f);
        nw.nameField = Input(c, "NameField", "New World");
        Place((RectTransform)nw.nameField.transform, new Vector2(0f, 1f), new Vector2(0f, -34f), new Vector2(W, 60f));

        FormLabel(c, "Seed", 0f, -112f);
        nw.seedField = Input(c, "SeedField", "Random, or type any word");
        Place((RectTransform)nw.seedField.transform, new Vector2(0f, 1f), new Vector2(0f, -146f), new Vector2(W, 60f));

        FormLabel(c, "Difficulty", 0f, -224f);
        nw.difficultyCycler = Cycler(c, "Difficulty", new Vector2(0f, 1f), new Vector2(0f, -258f), W);

        FormLabel(c, "Mode", 0f, -336f);
        nw.modeText = Title(c, "Mode", "Survival", 28, 0f, Ink, TextAnchor.MiddleLeft);
        Place(nw.modeText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -372f), new Vector2(Half, 56f));
        FormLabel(c, "Cheats", W - Half, -336f);
        nw.cheatsCycler = Cycler(c, "Cheats", new Vector2(0f, 1f), new Vector2(W - Half, -370f), Half);

        nw.createButton = Chunky(win.transform, "Create", "Create", "Green", 34);
        Place((RectTransform)nw.createButton.transform, new Vector2(1f, 0f), new Vector2(-36f, 34f), new Vector2(230f, 78f));
        nw.cancelButton = Chunky(win.transform, "Cancel", "Cancel", "Cream", 30);
        Place((RectTransform)nw.cancelButton.transform, new Vector2(1f, 0f), new Vector2(-288f, 34f), new Vector2(190f, 78f));
        return nw;
    }

    internal static SettingsWindow BuildSettingsWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "SettingsWindow", "Settings", new Vector2(860f, 420f), out RectTransform c);
        var sw = win.gameObject.AddComponent<SettingsWindow>();
        sw.window = win;
        sw.heightNormal = 420f;
        sw.heightWallpaper = 628f;

        SettingRow(c, "Foliage quality", 0f, out sw.foliageCycler, out _);
        SettingRow(c, "Autosave", -78f, out sw.autosaveCycler, out sw.autosaveLabel);
        SettingRow(c, "Mouse sensitivity", -156f, out sw.sensitivityCycler, out _);

        // Wallpaper world only: where the (stationary) sun is.
        RectTransform wp = TopStrip(c, "WallpaperSun", 200f);
        wp.anchoredPosition = new Vector2(0f, -244f);
        sw.wallpaperGroup = wp.gameObject;
        FormLabel(wp, "Background world", 0f, 0f);
        SettingRow(wp, "Time of day", -40f, out sw.timeOfDayCycler, out _);
        SettingRow(wp, "Sun direction", -118f, out sw.sunDirectionCycler, out _);
        wp.gameObject.SetActive(false);
        return sw;
    }

    internal static MultiplayerWindow BuildMultiplayerWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "MultiplayerWindow", "Play together", new Vector2(820f, 600f), out RectTransform c);
        var mw = win.gameObject.AddComponent<MultiplayerWindow>();
        mw.window = win;

        Text h1 = Title(c, "HostTitle", "Host a game", 32, 0f, Ink, TextAnchor.MiddleLeft);
        Place(h1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(700f, 38f));
        Text hb = Body(c, "HostBody", "Start a new world. Friends on your network can join on port 7777.", 21, InkSoft, TextAnchor.UpperLeft);
        hb.horizontalOverflow = HorizontalWrapMode.Wrap;
        Place(hb.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -44f), new Vector2(700f, 60f));
        mw.hostButton = Chunky(c, "Host", "Host new world", "Green", 30);
        Place((RectTransform)mw.hostButton.transform, new Vector2(0f, 1f), new Vector2(0f, -88f), new Vector2(300f, 78f));

        RectTransform line = TopStrip(c, "Line", 4f);
        line.anchoredPosition = new Vector2(0f, -194f);
        Img(line, FarmUI.Hex("#E2C48C"), null, onSelf: true);

        Text h2 = Title(c, "JoinTitle", "Join a game", 32, 0f, Ink, TextAnchor.MiddleLeft);
        Place(h2.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -220f), new Vector2(700f, 38f));
        mw.ipField = Input(c, "IpField", "Host IP address (127.0.0.1)");
        Place((RectTransform)mw.ipField.transform, new Vector2(0f, 1f), new Vector2(0f, -270f), new Vector2(500f, 62f));
        mw.joinButton = Chunky(c, "Join", "Join", "Blue", 30, small: true);
        Place((RectTransform)mw.joinButton.transform, new Vector2(0f, 1f), new Vector2(516f, -270f), new Vector2(184f, 64f));
        mw.statusText = Body(c, "Status", "", 21, Bad);
        Place(mw.statusText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -346f), new Vector2(700f, 30f));
        return mw;
    }

    /// <summary>A wooden board with a title, a red close button and a sheet of paper for the content.</summary>
    internal static ShellWindow Window(Transform layer, string name, string titleLabel, Vector2 size,
                                      out RectTransform content, float footer = 0f)
    {
        RectTransform rt = Place(R(name, layer), new Vector2(0.5f, 0.5f), Vector2.zero, size);
        Board(rt);
        var win = rt.gameObject.AddComponent<ShellWindow>();
        win.group = rt.gameObject.AddComponent<CanvasGroup>();

        win.titleText = Title(rt, "Title", titleLabel, 50, 5f, Color.white, TextAnchor.MiddleLeft);
        Place(win.titleText.rectTransform, new Vector2(0f, 1f), new Vector2(42f, -24f), new Vector2(600f, 60f));

        win.closeButton = IconButton(rt, "Close", "Cross", "Red", 38f);
        var x = (RectTransform)win.closeButton.transform;
        x.anchorMin = x.anchorMax = Vector2.one;
        x.pivot = new Vector2(0.5f, 0.5f);
        x.anchoredPosition = new Vector2(-22f, -22f);
        x.sizeDelta = new Vector2(78f, 78f);

        RectTransform sheet = Stretch(R("Paper", rt));
        sheet.offsetMin = new Vector2(30f, 38f + footer);
        sheet.offsetMax = new Vector2(-30f, -98f);
        Img(sheet, Color.white, paper, onSelf: true);
        content = Stretch(R("Content", sheet));
        content.offsetMin = new Vector2(30f, 20f);
        content.offsetMax = new Vector2(-30f, -26f);
        x.SetAsLastSibling();

        win.group.alpha = 0f;
        rt.gameObject.SetActive(false);
        return win;
    }

    internal static void FormLabel(Transform parent, string text, float x, float y)
    {
        Text t = Body(parent, "Label_" + text, text, 21, InkSoft);
        Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(400f, 28f));
    }

    internal static void SettingRow(RectTransform box, string label, float y, out ShellCycler cycler, out Text labelText)
    {
        labelText = Title(box, "Label_" + label, label, 28, 0f, Ink, TextAnchor.MiddleLeft);
        Place(labelText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y - 12f), new Vector2(390f, 40f));
        cycler = Cycler(box, label, Vector2.one, new Vector2(0f, y), 350f);
    }

    internal static ShellCycler Cycler(Transform parent, string name, Vector2 anchor, Vector2 pos, float width)
    {
        RectTransform rt = Place(R("Cycler_" + name, parent), anchor, pos, new Vector2(width, 62f));
        var cy = rt.gameObject.AddComponent<ShellCycler>();
        RectTransform mid = Stretch(R("Back", rt));
        mid.offsetMin = new Vector2(30f, 3f); mid.offsetMax = new Vector2(-30f, -3f);
        Img(mid, Color.white, paperRow, onSelf: true);

        cy.previousButton = IconButton(rt, "Previous", "Left", "Orange");
        Place((RectTransform)cy.previousButton.transform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(60f, 60f));
        cy.nextButton = IconButton(rt, "Next", "Right", "Orange");
        Place((RectTransform)cy.nextButton.transform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(60f, 60f));
        cy.valueText = Title(rt, "Value", "Normal", 26, 0f, Ink);
        Stretch(cy.valueText.rectTransform);
        cy.valueText.rectTransform.offsetMin = new Vector2(64f, 0f);
        cy.valueText.rectTransform.offsetMax = new Vector2(-64f, 0f);
        return cy;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Farm look: pieces
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>The farm picture, always covering its parent whatever the screen shape.</summary>
    internal static Image FarmPicture(Transform parent, out AspectRatioFitter fitter)
    {
        RectTransform rt = Stretch(R("Background", parent));
        Image img = Img(rt, Color.white, farm, onSelf: true);
        fitter = rt.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = 16f / 9f;
        return img;
    }

    /// <summary>The wooden FarmOS sign, on ropes when it hangs from the top of the screen.</summary>
    internal static RectTransform Sign(Transform parent, Vector2 anchor, Vector2 pos, bool hanging)
    {
        RectTransform rt = Place(R("Sign", parent), anchor, pos, new Vector2(520f, 190f));
        if (hanging)
            foreach (float x in new[] { 92f, 414f })
            {
                RectTransform rp = Place(R("Rope", rt), new Vector2(0f, 1f), new Vector2(x, 74f), new Vector2(14f, 86f));
                Img(rp, Color.white, rope, onSelf: true);
            }
        RectTransform plank = Stretch(R("Plank", rt));
        Board(plank);
        Text t = Title(plank, "Text", "FarmOS", 128, 8.5f, Gold);
        t.GetComponent<TextOutline>().drop = 8f;
        Stretch(t.rectTransform).offsetMin = new Vector2(0f, 16f);
        return rt;
    }

    internal static void Board(RectTransform rt)
    {
        Img(rt, Color.white, wood, raycast: true, onSelf: true);
        Drop(rt.gameObject, 12f);
    }

    internal static RectTransform Bar(Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, out Text percent)
    {
        RectTransform rt = Place(R("Bar", parent), anchor, pos, size);
        Img(rt, Color.white, track, onSelf: true);
        RectTransform area = Stretch(R("Area", rt), 8f);
        RectTransform f = R("Fill", area);
        f.anchorMin = Vector2.zero; f.anchorMax = new Vector2(0.35f, 1f);
        f.offsetMin = f.offsetMax = Vector2.zero;
        Img(f, Color.white, fill, onSelf: true);
        percent = Title(rt, "Percent", "", 28, 3.5f, Color.white);
        Stretch(percent.rectTransform);
        return f;
    }

    internal static Sprite ButtonSprite(string colour, bool small) => Farm((small ? "BtnSmall" : "Btn") + colour, small ? 38 : 58);
    internal static Sprite Icon(string name) => Farm("Icon" + name, 0);

    /// <summary>A chunky button. Light ones get dark text, the coloured ones white text with an outline.</summary>
    internal static Button Chunky(Transform parent, string name, string label, string colour, int size,
                                 bool small = false, float inset = -1f)
    {
        RectTransform rt = R(name, parent);
        Image img = Img(rt, Color.white, ButtonSprite(colour, small), raycast: true, onSelf: true);
        Drop(rt.gameObject, small ? 6f : 9f);
        Button b = Tint(rt.gameObject.AddComponent<Button>(), img);
        rt.gameObject.AddComponent<ButtonBounce>();
        if (label == null) return b;

        bool light = colour == "Cream";
        Text t = Title(rt, "Label", label, size, light ? 0f : Mathf.Max(3f, size * 0.1f), light ? Ink : Color.white,
                       inset >= 0f ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
        Stretch(t.rectTransform);
        t.rectTransform.offsetMin = new Vector2(Mathf.Max(0f, inset), small ? 6f : 9f);   // centred on the face, not the lip
        return b;
    }

    internal static Button IconButton(Transform parent, string name, string icon, string colour, float size = 30f)
    {
        Button b = Chunky(parent, name, null, colour, 0, small: true);
        RectTransform i = Place(R("Icon", b.transform), new Vector2(0.5f, 0.5f), new Vector2(0f, 3f), new Vector2(size, size));
        Img(i, Color.white, Icon(icon), onSelf: true);
        return b;
    }

    internal static void ButtonIcon(Button b, string icon, float x, float size, float lift)
    {
        RectTransform i = Place(R("Icon", b.transform), new Vector2(0f, 0.5f), new Vector2(x, lift), new Vector2(size, size));
        Img(i, Color.white, Icon(icon), onSelf: true);
    }

    /// <summary>An underlined text button.</summary>
    internal static Button Link(Transform parent, string name, string label, Vector2 pos, out Text text)
    {
        RectTransform rt = Place(R(name, parent), new Vector2(0.5f, 1f), pos, new Vector2(460f, 46f));
        Img(rt, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);
        text = Body(rt, "Label", label, 24, FarmUI.Hex("#3A1E0C"), TextAnchor.MiddleCenter);
        Stretch(text.rectTransform);
        var b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = text;
        ColorBlock c = b.colors;
        c.highlightedColor = c.pressedColor = new Color(1f, 1f, 1f, 0.65f);
        c.selectedColor = Color.white;
        b.colors = c;
        rt.gameObject.AddComponent<ButtonBounce>();
        return b;
    }

    internal static InputField Input(Transform parent, string name, string placeholder, bool password = false)
    {
        RectTransform rt = R(name, parent);
        Image bg = Img(rt, Color.white, field, raycast: true, onSelf: true);
        RectTransform area = Stretch(R("TextArea", rt));
        area.offsetMin = new Vector2(20f, 6f);
        area.offsetMax = new Vector2(-20f, -8f);
        area.gameObject.AddComponent<RectMask2D>();

        Text ph = Body(area, "Placeholder", placeholder, 24, FarmUI.Hex("#8A6A45"));
        Stretch(ph.rectTransform);
        Text txt = Body(area, "Text", "", 24, Ink);
        Stretch(txt.rectTransform);
        txt.supportRichText = false;

        var f = rt.gameObject.AddComponent<InputField>();
        f.targetGraphic = bg;
        f.transition = Selectable.Transition.None;
        f.textComponent = txt;
        f.placeholder = ph;
        f.customCaretColor = true;
        f.caretColor = Ink;
        f.caretWidth = 3;
        f.selectionColor = new Color(0.96f, 0.65f, 0.17f, 0.45f);
        f.lineType = InputField.LineType.SingleLine;
        if (password)
        {
            f.contentType = InputField.ContentType.Password;
            f.asteriskChar = '•';
        }
        return f;
    }

    internal static Text Title(Transform parent, string name, string text, int size, float outline, Color color,
                              TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        Text t = Txt(parent, name, text, size, color, anchor);
        t.font = title;
        if (outline > 0f)
        {
            var o = t.gameObject.AddComponent<TextOutline>();
            o.color = Ink;
            o.width = outline;
        }
        return t;
    }

    internal static Text Body(Transform parent, string name, string text, int size, Color color,
                             TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        Text t = Txt(parent, name, text, size, color, anchor);
        t.font = body;
        return t;
    }

    /// <summary>For text a player types: shrinks to its box instead of running out of it.</summary>
    internal static void FitText(Text t, int min)
    {
        t.resizeTextForBestFit = true;
        t.resizeTextMinSize = min;
        t.resizeTextMaxSize = t.fontSize;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
    }

    /// <summary>The hard shadow under boards and buttons.</summary>
    internal static void Drop(GameObject go, float distance)
    {
        var s = go.AddComponent<Shadow>();
        s.effectColor = DropEdge;
        s.effectDistance = new Vector2(0f, -distance);
    }

    internal static Button Tint(Button b, Graphic target)
    {
        b.targetGraphic = target;
        ColorBlock c = b.colors;
        c.normalColor = c.selectedColor = Color.white;
        c.highlightedColor = Color.white;
        c.pressedColor = new Color(0.9f, 0.88f, 0.85f, 1f);
        c.disabledColor = new Color(0.75f, 0.72f, 0.68f, 0.8f);
        c.fadeDuration = 0.06f;
        b.colors = c;
        return b;
    }

    internal static void LoadArt()
    {
        title = AssetDatabase.LoadAssetAtPath<Font>(FarmDir + "/LilitaOne-Regular.ttf");
        body  = AssetDatabase.LoadAssetAtPath<Font>(FarmDir + "/Nunito-ExtraBold.ttf");
        farm     = ImportSprite(FarmDir + "/FarmBackground.jpg", 0);
        wood     = Farm("Wood", 72);
        paper    = Farm("Paper", 52);
        paperRow = Farm("PaperRow", 40);
        field    = Farm("Field", 40);
        pill     = Farm("Pill", 84);
        track    = Farm("Track", 42);
        fill     = Farm("Fill", 28);
        rope     = Farm("Rope", 16);
        codeBox  = Farm("CodeBox", 28);

        Directory.CreateDirectory(SpriteDir);
        r2     = RoundedSprite("Rounded2", 2);
        r6     = RoundedSprite("Rounded6", 6);
        r10    = RoundedSprite("Rounded10", 10);
        r14    = RoundedSprite("Rounded14", 14);
        circle = CircleSprite("Circle", 128);
        // No battery: battery outline + nub, struck through.
        noBatteryIcon = IconSprite("NoBatteryIcon", 128, (x, y) =>
        {
            float b = RectStroke(x, y, 14f, 38f, 102f, 90f, 8f);
            float nub = x >= 104f && x <= 114f && y >= 54f && y <= 74f ? 1f : 0f;
            float slash = Segment(x, y, new Vector2(18f, 18f), new Vector2(110f, 110f), 9f);
            return Mathf.Max(Mathf.Max(b, nub), slash);
        });
    }

    /// <summary>Farm art is drawn at twice its on-screen size, so it stays sharp at 1440p and 4K.</summary>
    internal static Sprite Farm(string name, int border) => ImportSprite($"{FarmDir}/{name}.png", border, 200f);

    // ══════════════════════════════════════════════════════════════════════
    //  Element helpers
    // ══════════════════════════════════════════════════════════════════════

    internal static GameObject NewCanvas(string name, int sortingOrder)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas),
                                typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return go;
    }

    internal static string LogoRichText()
    {
        return "Farm<color=#" + ColorUtility.ToHtmlStringRGB(FarmUI.Accent) + ">OS</color>";
    }

    internal static RectTransform R(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    internal static RectTransform Stretch(RectTransform rt, float pad = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(pad, pad);
        rt.offsetMax = new Vector2(-pad, -pad);
        return rt;
    }

    /// <summary>Anchor and pivot at the same point, so <paramref name="pos"/> is an offset from that corner/edge.</summary>
    internal static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    internal static RectTransform TopStrip(Transform parent, string name, float height)
    {
        RectTransform bar = R(name, parent);
        bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = Vector2.one; bar.pivot = new Vector2(0.5f, 1f);
        bar.offsetMin = new Vector2(0f, -height); bar.offsetMax = Vector2.zero;
        return bar;
    }

    internal static Image Img(Transform t, Color color, Sprite sprite, bool raycast = false, bool onSelf = false)
    {
        GameObject go = onSelf ? t.gameObject : R("Image", t).gameObject;
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = raycast;
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
        }
        return img;
    }

    internal static Text Txt(Transform parent, string name, string text, int size, Color color,
                            TextAnchor anchor = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
    {
        var t = R(name, parent).gameObject.AddComponent<Text>();
        t.font = FarmUI.UIFont;
        t.fontSize = size;
        t.fontStyle = style;
        t.text = text;
        t.color = color;
        t.alignment = anchor;
        t.supportRichText = true;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>Transparent button that shows a faint highlight on hover.</summary>
    internal static Button Ghost(Transform parent, string name, string label, int size, Color fg, out Text labelText)
    {
        RectTransform rt = R(name, parent);
        Image img = Img(rt, Color.white, r6, raycast: true, onSelf: true);
        var btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock c = btn.colors;
        c.normalColor = new Color(1f, 1f, 1f, 0f);
        c.highlightedColor = new Color(1f, 1f, 1f, 0.09f);
        c.pressedColor = new Color(1f, 1f, 1f, 0.15f);
        c.selectedColor = new Color(1f, 1f, 1f, 0f);
        c.fadeDuration = 0.08f;
        btn.colors = c;
        img.canvasRenderer.SetColor(c.normalColor);   // no white flash before the first tint
        labelText = Txt(rt, "Label", label, size, fg, TextAnchor.MiddleCenter);
        Stretch(labelText.rectTransform);
        return btn;
    }

    internal static void Elevate(GameObject go)
    {
        var s = go.AddComponent<Shadow>();
        s.effectColor = new Color(0f, 0f, 0f, 0.45f);
        s.effectDistance = new Vector2(0f, -6f);
    }

    /// <summary>Anti-aliased coverage of a rectangle outline (Chebyshev distance, so square corners).</summary>
    internal static float RectStroke(float x, float y, float x0, float y0, float x1, float y1, float w)
    {
        float d = Mathf.Max(Mathf.Max(x0 - x, x - x1), Mathf.Max(y0 - y, y - y1));   // < 0 inside
        return Mathf.Clamp01(Mathf.Min(d + w, -d) + 0.5f);
    }

    internal static float Segment(float x, float y, Vector2 a, Vector2 b, float w)
    {
        Vector2 p = new Vector2(x, y), ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Mathf.Clamp01(w * 0.5f - Vector2.Distance(p, a + ab * t) + 0.5f);
    }

    internal static Sprite IconSprite(string name, int size, System.Func<float, float, float> alpha)
    {
        string path = $"{SpriteDir}/{name}.png";
        if (!File.Exists(path))
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha(x + 0.5f, y + 0.5f)));
            WritePng(tex, path);
        }
        return ImportSprite(path, 0);
    }

    internal static Sprite RoundedSprite(string name, int radius)
    {
        string path = $"{SpriteDir}/{name}.png";
        if (!File.Exists(path))
        {
            int size = radius * 2 + 4;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius)));
                float dy = Mathf.Max(0, Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius)));
                float a = dx > 0 && dy > 0 ? Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f) : 1f;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            WritePng(tex, path);
        }
        return ImportSprite(path, radius + 1);
    }

    internal static Sprite CircleSprite(string name, int size)
    {
        string path = $"{SpriteDir}/{name}.png";
        if (!File.Exists(path))
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(r - d)));
            }
            WritePng(tex, path);
        }
        return ImportSprite(path, 0);
    }

    internal static void WritePng(Texture2D tex, string path)
    {
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }

    internal static Sprite ImportSprite(string path, int border, float pixelsPerUnit = 100f)
    {
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        bool changed = imp.textureType != TextureImporterType.Sprite;

        var settings = new TextureImporterSettings();
        imp.ReadTextureSettings(settings);
        var wanted = new Vector4(border, border, border, border);
        if (settings.spriteBorder != wanted || settings.spriteMeshType != SpriteMeshType.FullRect
            || !Mathf.Approximately(settings.spritePixelsPerUnit, pixelsPerUnit)) changed = true;

        if (changed)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spriteBorder = wanted;
            settings.spritePixelsPerUnit = pixelsPerUnit;
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.mipmapEnabled = false;
            settings.alphaIsTransparency = true;
            settings.filterMode = FilterMode.Bilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            imp.SetTextureSettings(settings);
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}
