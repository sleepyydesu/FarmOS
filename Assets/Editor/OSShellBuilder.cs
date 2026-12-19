// Assets/Editor/OSShellBuilder.cs
// FarmOS ▸ UI ▸ Build OS Shell
//
// Generates the boot screen, login, desktop and its windows as REAL scene
// objects in MainMenu, wires every reference on the shell scripts and on
// MainMenuManager, builds the world loading screen as a prefab
// (Assets/Resources/UI/LoadingScreen.prefab), and saves the sprites it uses as
// assets under Assets/Art/UI/Shell. After that, everything is edited in the
// Inspector like any hand-made UI; this builder is only for the first build (or
// starting over).
//
// Running it again replaces the "OS Shell" object and the loading-screen prefab
// — manual edits to them are lost, so it asks first.
//
// Look: minimal GNOME/Ubuntu. Neutral dark greys, one accent (FarmOS green) for
// the main action in each place, thin black top bar, floating dock, windows with
// a centred title and a round close button.
using System.IO;
using FarmOS.OS;
using FarmOS.Shell;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public static class OSShellBuilder
{
    private const string SpriteDir       = "Assets/Art/UI/Shell";
    private const string PrefabDir       = "Assets/Resources/UI";
    private const string ShellPrefabFile = PrefabDir + "/OSShell.prefab";
    private const string PrefabFile      = PrefabDir + "/LoadingScreen.prefab";

    private static Sprite r2, r6, r10, r14, circle, wallpaper, personIcon, powerIcon, noBatteryIcon;

    // ── Palette ─────────────────────────────────────────────────────────────
    private static readonly Color Bg          = FarmUI.Hex("#1C1F20");   // boot, login, loading
    private static readonly Color Surface     = FarmUI.Hex("#2C3032");   // avatar, login field, round buttons
    private static readonly Color TopBarBg    = new Color(0f, 0f, 0f, 0.92f);
    private static readonly Color DockBg      = new Color(0.07f, 0.08f, 0.08f, 0.78f);
    private static readonly Color WindowBg    = FarmUI.Hex("#242729");
    private static readonly Color HeaderBg    = FarmUI.Hex("#2B2E30");
    private static readonly Color RowBg       = FarmUI.Hex("#303436");
    private static readonly Color FieldBg     = FarmUI.Hex("#1A1D1E");
    private static readonly Color SecondaryBg = FarmUI.Hex("#3A3E41");
    private static readonly Color Separator   = new Color(1f, 1f, 1f, 0.07f);
    private static readonly Color CardGlass   = new Color(0f, 0f, 0f, 0.45f);
    private static readonly Color TextMain    = FarmUI.Hex("#EDEFF0");
    private static readonly Color TextMuted   = FarmUI.Hex("#9AA3A8");
    private static readonly Color OnAccent    = FarmUI.Hex("#0E1A12");

    [MenuItem("FarmOS/UI/Build OS Shell")]
    private static void BuildFromMenu() => Build(confirmReplace: true);

    public static void Build(bool confirmReplace)
    {
        if (confirmReplace && File.Exists(ShellPrefabFile) && !EditorUtility.DisplayDialog("Rebuild OS Shell?",
                "This replaces the OSShell and LoadingScreen prefabs. Any edits you made to them will be lost.",
                "Rebuild", "Cancel"))
            return;

        LoadSprites();
        Directory.CreateDirectory(PrefabDir);

        // The shell is a prefab that OSShell.Ensure() creates once and keeps for
        // the whole run (menu → world → menu). Edit it in prefab mode.
        GameObject rootGo = NewCanvas("OSShell", 250);   // above the HUD and inventory (50)
        var os = rootGo.AddComponent<OSShell>();
        os.desktop = BuildDesktop(rootGo.transform);
        os.boot = BuildBoot(rootGo.transform);           // after desktop = drawn on top
        os.noBatteryIcon = noBatteryIcon;

        // Prefab layout: desktop visible so it can be worked on; the boot layer
        // is switched on by BootScreen.RunBoot at runtime.
        os.boot.gameObject.SetActive(false);

        PrefabUtility.SaveAsPrefabAsset(rootGo, ShellPrefabFile);
        Object.DestroyImmediate(rootGo);

        RemoveOldSceneShell();

        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(ShellPrefabFile);
        Debug.Log("[OSShellBuilder] Built OSShell and LoadingScreen prefabs in " + PrefabDir);
    }

    /// <summary>The shell used to live in the MainMenu scene; it's a prefab now.</summary>
    private static void RemoveOldSceneShell()
    {
        var scene = EditorSceneManager.GetActiveScene();
        GameObject old = GameObject.Find("OS Shell");
        if (old == null) return;
        Undo.DestroyObjectImmediate(old);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[OSShellBuilder] Removed the old in-scene \"OS Shell\" from " + scene.name + ". Save the scene.");
    }

    private static GameObject NewCanvas(string name, int sortingOrder)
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

    // ══════════════════════════════════════════════════════════════════════
    //  Boot + login
    // ══════════════════════════════════════════════════════════════════════

    private static BootScreen BuildBoot(Transform root)
    {
        RectTransform rt = Stretch(R("Boot", root));
        Img(rt, Bg, null, raycast: true, onSelf: true);
        var boot = rt.gameObject.AddComponent<BootScreen>();
        boot.group = rt.gameObject.AddComponent<CanvasGroup>();

        RectTransform logo = Place(R("Logo", rt), new Vector2(0.5f, 0.5f), boot.logoCenterPosition, new Vector2(900f, 170f));
        boot.logo = logo;
        boot.logoGroup = logo.gameObject.AddComponent<CanvasGroup>();
        Text logoText = Txt(logo, "Text", LogoRichText(), 112, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Stretch(logoText.rectTransform);

        RectTransform prog = Place(R("Progress", rt), new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(440f, 60f));
        boot.progressGroup = prog.gameObject.AddComponent<CanvasGroup>();
        boot.progressFill = ProgressBar(prog, out Text status);
        boot.statusText = status;

        boot.loginCard = BuildLoginCard(rt);
        boot.loginCard.gameObject.SetActive(false);
        BuildLoginTopBar(rt, boot);
        return boot;
    }

    /// <summary>Thin track + fill along the top of <paramref name="parent"/>, status line under it.</summary>
    private static RectTransform ProgressBar(RectTransform parent, out Text status)
    {
        RectTransform track = R("Track", parent);
        track.anchorMin = new Vector2(0f, 1f); track.anchorMax = Vector2.one; track.pivot = new Vector2(0.5f, 1f);
        track.offsetMin = new Vector2(0f, -4f); track.offsetMax = Vector2.zero;
        Img(track, new Color(1f, 1f, 1f, 0.12f), r2, onSelf: true);

        RectTransform fill = R("Fill", track);
        fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(0.35f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        Img(fill, FarmUI.Accent, r2, onSelf: true);

        status = Txt(parent, "Status", "Loading…", 19, TextMuted, TextAnchor.MiddleCenter);
        status.rectTransform.anchorMin = new Vector2(0f, 1f); status.rectTransform.anchorMax = Vector2.one;
        status.rectTransform.pivot = new Vector2(0.5f, 1f);
        status.rectTransform.offsetMin = new Vector2(-100f, -42f); status.rectTransform.offsetMax = new Vector2(100f, -16f);
        return fill;
    }

    /// <summary>Minimal, Ubuntu-style: no card, just the avatar and one field at a time.</summary>
    private static LoginCard BuildLoginCard(Transform parent)
    {
        RectTransform rt = Place(R("LoginCard", parent), new Vector2(0.5f, 0.5f), new Vector2(0f, 90f), new Vector2(520f, 320f));
        var card = rt.gameObject.AddComponent<LoginCard>();
        card.group = rt.gameObject.AddComponent<CanvasGroup>();

        Avatar(rt, "Avatar", new Vector2(0.5f, 1f), Vector2.zero, 100f);

        card.usernameLabel = Txt(rt, "UsernameLabel", "sleepyy", 20, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(card.usernameLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -114f), new Vector2(400f, 28f));
        card.usernameLabel.gameObject.SetActive(false);

        RectTransform form = Stretch(R("Form", rt));
        card.formGroup = form.gameObject.AddComponent<CanvasGroup>();

        Vector2 fieldPos = new Vector2(0f, -156f), fieldSize = new Vector2(300f, 44f);
        card.usernameFocusRing = FocusRing(form, "UsernameFocus", fieldPos, fieldSize);
        card.usernameField = Field(form, "Username", "Email", bg: Surface);   // email step; reused for the username when creating an account
        Place((RectTransform)card.usernameField.transform, new Vector2(0.5f, 1f), fieldPos, fieldSize);

        card.passwordFocusRing = FocusRing(form, "PasswordFocus", fieldPos, fieldSize);
        card.passwordField = Field(form, "Password", "Password", password: true, bg: Surface);
        Place((RectTransform)card.passwordField.transform, new Vector2(0.5f, 1f), fieldPos, fieldSize);
        card.passwordField.gameObject.SetActive(false);

        card.backButton = Btn(form, "Back", "‹", 26, Surface, TextMain, circle, out _);
        Place((RectTransform)card.backButton.transform, new Vector2(0.5f, 1f), new Vector2(-180f, -160f), new Vector2(36f, 36f));
        card.backButton.gameObject.SetActive(false);

        card.nextButton = Btn(form, "Next", "›", 26, Surface, TextMain, circle, out _);
        Place((RectTransform)card.nextButton.transform, new Vector2(0.5f, 1f), new Vector2(180f, -160f), new Vector2(36f, 36f));

        card.guestButton = Ghost(form, "ContinueAsGuest", "Continue as guest", 15, TextMuted, out _);
        Place((RectTransform)card.guestButton.transform, new Vector2(0.5f, 1f), new Vector2(0f, -250f), new Vector2(220f, 32f));

        card.modeButton = Ghost(form, "CreateAccount", "Create an account", 15, FarmUI.Accent, out Text modeLabel);
        card.modeLabel = modeLabel;
        Place((RectTransform)card.modeButton.transform, new Vector2(0.5f, 1f), new Vector2(0f, -284f), new Vector2(260f, 30f));

        card.errorText = Txt(rt, "Error", "", 15, FarmUI.Red, TextAnchor.MiddleCenter);
        Place(card.errorText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -212f), new Vector2(400f, 24f));

        card.busyText = Txt(rt, "Busy", "Signing in…", 16, TextMuted, TextAnchor.MiddleCenter);
        Place(card.busyText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -212f), new Vector2(400f, 24f));
        card.busyText.gameObject.SetActive(false);

        BuildPasswordReset(card, form, fieldPos);
        return card;
    }

    // ── Forgot password: link, code boxes, resend ───────────────────────────

    /// <summary>
    /// "Forgot password?" (password step), the row of 8 code boxes with one
    /// invisible field over them that takes the typing, and "Send a new code".
    /// Shares the field row's position, so only one of field / boxes shows.
    /// </summary>
    private static void BuildPasswordReset(LoginCard card, Transform form, Vector2 fieldPos)
    {
        const int Digits = 8;
        const float BoxW = 34f, Gap = 6f, BoxH = 44f;
        float rowW = Digits * BoxW + (Digits - 1) * Gap;

        card.forgotButton = Ghost(form, "ForgotPassword", "Forgot password?", 15, FarmUI.Accent, out _);
        Place((RectTransform)card.forgotButton.transform, new Vector2(0.5f, 1f), new Vector2(0f, -284f), new Vector2(260f, 30f));
        card.forgotButton.gameObject.SetActive(false);

        card.resendButton = Ghost(form, "ResendCode", "Send a new code", 15, FarmUI.Accent, out _);
        Place((RectTransform)card.resendButton.transform, new Vector2(0.5f, 1f), new Vector2(0f, -284f), new Vector2(260f, 30f));
        card.resendButton.gameObject.SetActive(false);

        RectTransform row = Place(R("CodeRow", form), new Vector2(0.5f, 1f), fieldPos, new Vector2(rowW, BoxH));
        card.codeRow = row;
        card.codeBoxes = new Image[Digits];
        card.codeDigits = new Text[Digits];
        card.codeBoxColor = Surface;
        card.codeBoxActive = FarmUI.Accent;

        for (int i = 0; i < Digits; i++)
        {
            RectTransform box = R($"Box{i + 1}", row);
            box.anchorMin = box.anchorMax = new Vector2(0f, 0.5f);
            box.pivot = new Vector2(0f, 0.5f);
            box.anchoredPosition = new Vector2(i * (BoxW + Gap), 0f);
            box.sizeDelta = new Vector2(BoxW, BoxH);
            card.codeBoxes[i] = Img(box, Surface, r6, onSelf: true);

            // The digit sits on a dark inner face so the box colour reads as an outline.
            RectTransform face = Stretch(R("Face", box), 2f);
            Img(face, FieldBg, r6, onSelf: true);
            Text digit = Txt(face, "Digit", "", 22, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(digit.rectTransform);
            card.codeDigits[i] = digit;
        }

        // One invisible field over the whole row takes the typing.
        RectTransform input = Stretch(R("CodeInput", row));
        Image hit = Img(input, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);
        Text hidden = Txt(input, "Text", "", 16, new Color(0f, 0f, 0f, 0f));
        Stretch(hidden.rectTransform);
        hidden.supportRichText = false;
        var field = input.gameObject.AddComponent<InputField>();
        field.targetGraphic = hit;
        field.textComponent = hidden;
        field.contentType = InputField.ContentType.IntegerNumber;
        field.lineType = InputField.LineType.SingleLine;
        field.characterLimit = Digits;
        field.caretColor = new Color(0f, 0f, 0f, 0f);
        field.selectionColor = new Color(0f, 0f, 0f, 0f);
        ColorBlock c = field.colors;
        c.normalColor = c.highlightedColor = c.pressedColor = c.selectedColor = Color.white;
        field.colors = c;
        card.codeInput = field;

        row.gameObject.SetActive(false);
    }

    /// <summary>
    /// Adds the forgot-password pieces to the EXISTING shell prefab, leaving
    /// everything else in it (and any edits made to it) alone.
    /// </summary>
    [MenuItem("FarmOS/UI/Add Password Reset To Login Card")]
    private static void AddPasswordResetToPrefab()
    {
        LoadSprites();
        GameObject root = PrefabUtility.LoadPrefabContents(ShellPrefabFile);
        try
        {
            LoginCard card = root.GetComponentInChildren<LoginCard>(true);
            if (card == null) { Debug.LogError("[OSShellBuilder] No LoginCard in " + ShellPrefabFile); return; }
            if (card.HasResetUI) { Debug.Log("[OSShellBuilder] The login card already has the password reset UI."); return; }

            Transform form = card.formGroup.transform;
            Vector2 fieldPos = ((RectTransform)card.usernameField.transform).anchoredPosition;
            BuildPasswordReset(card, form, fieldPos);

            // The busy/error lines are siblings of the form, so keep the new
            // pieces under the form (dimmed with it while busy).
            PrefabUtility.SaveAsPrefabAsset(root, ShellPrefabFile);
            Debug.Log("[OSShellBuilder] Added Forgot password, code boxes and Send a new code to the login card.");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static Graphic FocusRing(Transform parent, string name, Vector2 pos, Vector2 size)
    {
        RectTransform ring = Place(R(name, parent), new Vector2(0.5f, 1f), pos + new Vector2(0f, 2f), size + new Vector2(4f, 4f));
        Image img = Img(ring, FarmUI.Accent, r6, onSelf: true);
        img.enabled = false;
        return img;
    }

    private static void BuildLoginTopBar(RectTransform boot, BootScreen bs)
    {
        RectTransform bar = TopStrip(boot, "LoginTopBar", 36f);
        bs.topBarGroup = bar.gameObject.AddComponent<CanvasGroup>();
        bs.topBarGroup.alpha = 0f;

        bs.topBarClock = Txt(bar, "Clock", "Dec 7  21:25", 16, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(bs.topBarClock.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 28f));

        bs.powerButton = IconButton(bar, "Power", powerIcon);
        Place((RectTransform)bs.powerButton.transform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(34f, 28f));
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Desktop
    // ══════════════════════════════════════════════════════════════════════

    private static DesktopShell BuildDesktop(Transform root)
    {
        RectTransform rt = Stretch(R("Desktop", root));
        var desk = rt.gameObject.AddComponent<DesktopShell>();
        desk.group = rt.gameObject.AddComponent<CanvasGroup>();

        // Menu mode background. The player-built wallpaper world renders here
        // later; until then it's the FarmOS gradient.
        RectTransform wall = Stretch(R("Wallpaper", rt));
        desk.wallpaperImage = Img(wall, Color.white, wallpaper, onSelf: true);
        desk.wallpaper = wall.gameObject;

        BuildContinue(rt, desk);
        desk.continueGroup = desk.continueWidget.gameObject.AddComponent<CanvasGroup>();

        // The game as a window: loading + zoom in, Esc zoom out. Under the app
        // windows, the dock and the top bar.
        desk.gameWindow = BuildGameWindow(rt, desk);

        // Shell windows AND the laptop apps' windows (FarmDesktop puts them here).
        RectTransform windows = Stretch(R("Windows", rt));
        windows.offsetMin = new Vector2(0f, 84f);    // above the dock
        windows.offsetMax = new Vector2(0f, -32f);   // below the top bar
        desk.windowLayer = windows;
        desk.worldsWindow      = BuildWorldsWindow(windows);
        desk.newWorldWindow    = BuildNewWorldWindow(windows);
        desk.settingsWindow    = BuildSettingsWindow(windows);
        desk.multiplayerWindow = BuildMultiplayerWindow(windows);

        BuildDocks(rt, desk);     // above windows, like macOS
        BuildTopBar(rt, desk);
        BuildSystemMenu(rt, desk);

        desk.topBarGroup   = rt.Find("TopBar").gameObject.AddComponent<CanvasGroup>();
        desk.menuDockGroup = desk.menuDock.AddComponent<CanvasGroup>();
        desk.gameDockGroup = desk.gameDock.AddComponent<CanvasGroup>();
        return desk;
    }

    /// <summary>
    /// A window frame (header with the world name) around a transparent
    /// viewport. GameWindow points the game cameras at the viewport, so the
    /// world renders inside it; the loading panel covers it while loading.
    /// </summary>
    private static GameWindow BuildGameWindow(Transform parent, DesktopShell desk)
    {
        RectTransform frame = Stretch(R("GameWindow", parent));
        var gw = frame.gameObject.AddComponent<GameWindow>();
        gw.desktop = desk;
        gw.frame = frame;
        gw.frameGroup = frame.gameObject.AddComponent<CanvasGroup>();
        gw.frameGroup.alpha = 0f;
        gw.frameGroup.blocksRaycasts = false;
        frame.offsetMin = new Vector2(gw.loadingInset.x, gw.loadingInset.y);
        frame.offsetMax = new Vector2(-gw.loadingInset.z, -gw.loadingInset.w);

        // Header
        RectTransform header = R("HeaderBar", frame);
        header.anchorMin = new Vector2(0f, 1f); header.anchorMax = Vector2.one; header.pivot = new Vector2(0.5f, 1f);
        header.offsetMin = new Vector2(0f, -gw.headerHeight); header.offsetMax = Vector2.zero;
        Image hb = Img(header, HeaderBg, r14, raycast: true, onSelf: true);
        Elevate(hb.gameObject);
        RectTransform square = R("SquareBottom", header);
        square.anchorMin = Vector2.zero; square.anchorMax = new Vector2(1f, 0f); square.pivot = new Vector2(0.5f, 0f);
        square.offsetMin = Vector2.zero; square.offsetMax = new Vector2(0f, 14f);
        Img(square, HeaderBg, null, onSelf: true);
        gw.header = header;
        gw.headerGroup = header.gameObject.AddComponent<CanvasGroup>();
        gw.titleText = Txt(header, "Title", "Island of Bolts", 15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(gw.titleText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 24f));

        // Viewport: transparent; the game is rendered here.
        RectTransform viewport = Stretch(R("Viewport", frame));
        viewport.offsetMax = new Vector2(0f, -gw.headerHeight);
        gw.viewport = viewport;
        gw.viewportDim = Img(viewport, new Color(0f, 0f, 0f, 0f), null, onSelf: true);
        gw.viewportButton = viewport.gameObject.AddComponent<Button>();
        gw.viewportButton.transition = Selectable.Transition.None;

        // Loading panel over the viewport
        RectTransform loading = Stretch(R("Loading", viewport));
        Img(loading, Bg, null, onSelf: true);
        gw.loadingGroup = loading.gameObject.AddComponent<CanvasGroup>();
        gw.loadingGroup.blocksRaycasts = false;

        RectTransform logo = Place(R("Logo", loading), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(700f, 110f));
        Text logoText = Txt(logo, "Text", LogoRichText(), 76, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Stretch(logoText.rectTransform);

        RectTransform prog = Place(R("Progress", loading), new Vector2(0.5f, 0.5f), new Vector2(0f, -36f), new Vector2(360f, 60f));
        gw.barFill = ProgressBar(prog, out gw.statusLabel);
        gw.statusLabel.text = "Loading world…";
        gw.statusLabel.fontSize = 17;

        gw.percentLabel = Txt(prog, "Percent", "0%", 13, TextMuted, TextAnchor.MiddleLeft);
        gw.percentLabel.rectTransform.anchorMin = gw.percentLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
        gw.percentLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
        gw.percentLabel.rectTransform.anchoredPosition = new Vector2(12f, -2f);
        gw.percentLabel.rectTransform.sizeDelta = new Vector2(60f, 20f);

        gw.worldLabel = Txt(loading, "Subtitle", "1,840 blocks to rebuild", 14, TextMuted, TextAnchor.MiddleCenter);
        Place(gw.worldLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 28f), new Vector2(700f, 22f));

        return gw;
    }

    private static void BuildTopBar(Transform parent, DesktopShell desk)
    {
        RectTransform bar = TopStrip(parent, "TopBar", 32f);
        Img(bar, TopBarBg, null, raycast: true, onSelf: true);

        Text brand = Txt(bar, "Brand", LogoRichText(), 15, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(brand.rectTransform, new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(160f, 24f));

        desk.clockText = Txt(bar, "Clock", "Dec 7  22:18", 15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(desk.clockText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 24f));

        // Menu mode: sync state. Game mode: laptop battery (same spot).
        desk.syncText = Txt(bar, "SyncStatus", "Synced", 13, TextMuted, TextAnchor.MiddleRight);
        Place(desk.syncText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-54f, 0f), new Vector2(200f, 24f));
        BuildBattery(bar, desk);

        desk.systemMenuButton = IconButton(bar, "Power", powerIcon);
        Place((RectTransform)desk.systemMenuButton.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(36f, 26f));
    }

    /// <summary>macOS-style battery: "87%" then an outlined cell with a fill and a nub.</summary>
    private static void BuildBattery(Transform bar, DesktopShell desk)
    {
        RectTransform root = Place(R("Battery", bar), new Vector2(1f, 0.5f), new Vector2(-54f, 0f), new Vector2(160f, 24f));
        desk.batteryRoot = root.gameObject;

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

        root.gameObject.SetActive(false);
    }

    private static void BuildSystemMenu(Transform parent, DesktopShell desk)
    {
        RectTransform blocker = Stretch(R("SystemMenuBlocker", parent));
        Img(blocker, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);
        var b = blocker.gameObject.AddComponent<Button>();
        b.transition = Selectable.Transition.None;
        desk.systemMenuBlocker = b;
        blocker.gameObject.SetActive(false);

        RectTransform menu = Place(R("SystemMenu", parent), Vector2.one, new Vector2(-8f, -38f), new Vector2(300f, desk.systemMenuHeightMenu));
        Image bg = Img(menu, WindowBg, r14, raycast: true, onSelf: true);
        Elevate(bg.gameObject);
        desk.systemMenu = menu;

        Avatar(menu, "Avatar", new Vector2(0f, 1f), new Vector2(16f, -16f), 44f);
        desk.systemMenuName = Txt(menu, "Name", "Guest", 16, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(desk.systemMenuName.rectTransform, new Vector2(0f, 1f), new Vector2(72f, -18f), new Vector2(210f, 22f));
        desk.systemMenuHint = Txt(menu, "Hint", "Worlds stay on this PC", 13, TextMuted);
        Place(desk.systemMenuHint.rectTransform, new Vector2(0f, 1f), new Vector2(72f, -40f), new Vector2(210f, 18f));

        Divider(menu, -76f, 12f);

        // Menu mode
        RectTransform menuRows = Stretch(R("MenuRows", menu));
        desk.menuModeRows = menuRows.gameObject;
        desk.logOutButton = MenuRow(menuRows, "LogOut", "Log out", 0, TextMain, out desk.logOutLabel);
        desk.shutDownButton = MenuRow(menuRows, "ShutDown", "Shut down…", 1, TextMain, out _);

        // Game mode
        RectTransform gameRows = Stretch(R("GameRows", menu));
        desk.gameModeRows = gameRows.gameObject;
        desk.saveButton = MenuRow(gameRows, "Save", "Save world", 0, TextMain, out _);
        desk.saveAndQuitButton = MenuRow(gameRows, "SaveAndQuit", "Save and quit to desktop", 1, TextMain, out _);
        desk.quitButton = MenuRow(gameRows, "QuitWithoutSaving", "Quit without saving", 2, FarmUI.Red, out _);
        desk.systemStatusText = Txt(gameRows, "Status", "", 13, TextMuted);
        Place(desk.systemStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(22f, -228f), new Vector2(260f, 36f));
        desk.systemStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
        gameRows.gameObject.SetActive(false);

        menu.gameObject.SetActive(false);
    }

    private static Button MenuRow(Transform parent, string name, string label, int index, Color color, out Text labelText)
    {
        Button btn = Ghost(parent, name, label, 15, color, out labelText);
        Place((RectTransform)btn.transform, new Vector2(0f, 1f), new Vector2(8f, -86f - index * 46f), new Vector2(284f, 40f));
        LeftAlign(labelText, 14f);
        return btn;
    }

    /// <summary>
    /// Two macOS-style docks along the bottom; DesktopShell shows the one for
    /// the current mode. Pinned apps, a dot under the ones that are open, and a
    /// name above the icon on hover.
    /// </summary>
    private static void BuildDocks(Transform parent, DesktopShell desk)
    {
        RectTransform menuDock = NewDock(parent, "MenuDock");
        desk.menuDock = menuDock.gameObject;
        desk.worldsIcon      = DockIcon(menuDock, "Worlds", "►", out desk.worldsIndicator);
        desk.multiplayerIcon = DockIcon(menuDock, "Multiplayer", "↔", out desk.multiplayerIndicator);
        desk.settingsIcon    = DockIcon(menuDock, "Settings", "≡", out desk.settingsIndicator);
        RectTransform menuSep = R("Separator", menuDock);
        menuSep.sizeDelta = new Vector2(1f, 40f);
        Img(menuSep, new Color(1f, 1f, 1f, 0.14f), null, onSelf: true);
        desk.wallpaperIcon   = DockIcon(menuDock, "Wallpaper", "□", out _);

        RectTransform gameDock = NewDock(parent, "GameDock");
        desk.gameDock = gameDock.gameObject;
        desk.ideIcon      = DockIcon(gameDock, "FarmIDE", "</>", out desk.ideIndicator, 18);
        desk.browserIcon  = DockIcon(gameDock, "FarmNet Browser", "NET", out desk.browserIndicator, 16);
        desk.upgradesIcon = DockIcon(gameDock, "Upgrades", "▲", out desk.upgradesIndicator);
        desk.terminalIcon = DockIcon(gameDock, "Terminal", ">_", out desk.terminalIndicator, 18);
        RectTransform sep = R("Separator", gameDock);
        sep.sizeDelta = new Vector2(1f, 40f);
        Img(sep, new Color(1f, 1f, 1f, 0.14f), null, onSelf: true);
        desk.gameSettingsIcon = DockIcon(gameDock, "Settings", "≡", out desk.gameSettingsIndicator);
        gameDock.gameObject.SetActive(false);
    }

    private static RectTransform NewDock(Transform parent, string name)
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

    private static Button DockIcon(Transform dock, string label, string glyph, out Graphic indicator, int glyphSize = 26)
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

    private static void BuildContinue(Transform parent, DesktopShell desk)
    {
        RectTransform rt = Place(R("ContinueWidget", parent), new Vector2(0.5f, 0.5f), new Vector2(0f, 20f), new Vector2(560f, 210f));
        Img(rt, CardGlass, r14, raycast: true, onSelf: true);
        var w = rt.gameObject.AddComponent<ContinueWidget>();
        desk.continueWidget = w;

        RectTransform resume = Stretch(R("Resume", rt));
        w.resumeRoot = resume.gameObject;
        Text cap = Txt(resume, "Caption", "Continue", 14, TextMuted);
        Place(cap.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -26f), new Vector2(300f, 20f));
        w.worldNameText = Txt(resume, "WorldName", "Island of Bolts", 32, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(w.worldNameText.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -50f), new Vector2(496f, 42f));
        w.detailText = Txt(resume, "Details", "6h 32m played  ·  Normal  ·  last saved 7 Dec, 20:40", 15, TextMuted);
        Place(w.detailText.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -96f), new Vector2(496f, 22f));
        w.resumeButton = Primary(resume, "ResumeButton", "Resume", new Vector2(200f, 46f));
        Place((RectTransform)w.resumeButton.transform, Vector2.zero, new Vector2(32f, 30f), new Vector2(200f, 46f));
        w.allWorldsButton = Secondary(resume, "AllWorldsButton", "All worlds", new Vector2(160f, 46f));
        Place((RectTransform)w.allWorldsButton.transform, Vector2.zero, new Vector2(244f, 30f), new Vector2(160f, 46f));

        RectTransform empty = Stretch(R("Empty", rt));
        w.emptyRoot = empty.gameObject;
        Text t = Txt(empty, "Title", "Start your first world", 28, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -30f), new Vector2(496f, 36f));
        Text body = Txt(empty, "Body", "Build machines, write their code, and keep your farm alive through the raids.",
                        16, TextMuted, TextAnchor.UpperLeft);
        body.horizontalOverflow = HorizontalWrapMode.Wrap;
        Place(body.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -76f), new Vector2(496f, 48f));
        w.firstWorldButton = Primary(empty, "NewWorldButton", "New world", new Vector2(200f, 46f));
        Place((RectTransform)w.firstWorldButton.transform, Vector2.zero, new Vector2(32f, 30f), new Vector2(200f, 46f));
        empty.gameObject.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Windows
    // ══════════════════════════════════════════════════════════════════════

    private static WorldsWindow BuildWorldsWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "WorldsWindow", "Worlds", new Vector2(760f, 580f), out RectTransform c);
        var ww = win.gameObject.AddComponent<WorldsWindow>();
        ww.window = win;

        ww.statusText = Txt(c, "Status", "", 14, FarmUI.Amber);
        Place(ww.statusText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(520f, 38f));

        ww.newWorldButton = Primary(c, "NewWorld", "New world", new Vector2(150f, 38f));
        Place((RectTransform)ww.newWorldButton.transform, Vector2.one, Vector2.zero, new Vector2(150f, 38f));

        RectTransform list = Stretch(R("List", c));
        list.offsetMax = new Vector2(0f, -54f);
        Img(list, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);
        var scroll = list.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;

        RectTransform viewport = Stretch(R("Viewport", list));
        viewport.gameObject.AddComponent<RectMask2D>();
        Img(viewport, new Color(0f, 0f, 0f, 0f), null, raycast: true, onSelf: true);

        RectTransform content = R("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one; content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 6f;
        vlg.childControlWidth = vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        ww.listContent = content;

        ww.rowTemplate = BuildWorldRow(content);
        ww.rowTemplate.gameObject.SetActive(false);

        Text empty = Txt(list, "EmptyState", "No worlds yet. Create one to get started.", 16, TextMuted, TextAnchor.MiddleCenter);
        Stretch(empty.rectTransform);
        ww.emptyState = empty.gameObject;
        empty.gameObject.SetActive(false);
        return ww;
    }

    private static WorldRow BuildWorldRow(Transform content)
    {
        RectTransform rt = R("WorldRowTemplate", content);
        rt.gameObject.AddComponent<LayoutElement>().preferredHeight = 72f;
        Image bg = Img(rt, RowBg, r10, raycast: true, onSelf: true);
        var row = rt.gameObject.AddComponent<WorldRow>();
        row.openButton = AddTint(rt.gameObject.AddComponent<Button>(), bg);

        row.nameText = Txt(rt, "Name", "World name", 17, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(row.nameText.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -14f), new Vector2(440f, 24f));
        row.detailText = Txt(rt, "Details", "7 Dec 2026, 20:40   ·   6h 32m   ·   1840 blocks   ·   12.4 KB", 13, TextMuted);
        Place(row.detailText.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -42f), new Vector2(520f, 18f));
        row.seedText = Txt(rt, "Seed", "Seed 12345  ·  Normal", 12, TextMuted, TextAnchor.MiddleRight);
        Place(row.seedText.rectTransform, Vector2.one, new Vector2(-18f, -14f), new Vector2(220f, 18f));

        row.deleteButton = Btn(rt, "Delete", "Delete", 13, SecondaryBg, FarmUI.Red, r6, out Text del);
        Place((RectTransform)row.deleteButton.transform, new Vector2(1f, 0f), new Vector2(-14f, 12f), new Vector2(84f, 28f));
        row.deleteLabel = del;
        return row;
    }

    private static NewWorldWindow BuildNewWorldWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "NewWorldWindow", "New world", new Vector2(520f, 500f), out RectTransform c);
        var nw = win.gameObject.AddComponent<NewWorldWindow>();
        nw.window = win;

        FormLabel(c, "World name", 0f);
        nw.nameField = Field(c, "NameField", "New World");
        Place((RectTransform)nw.nameField.transform, new Vector2(0f, 1f), new Vector2(0f, -26f), new Vector2(472f, 42f));

        FormLabel(c, "Seed", -86f);
        nw.seedField = Field(c, "SeedField", "Random, or type any word");
        Place((RectTransform)nw.seedField.transform, new Vector2(0f, 1f), new Vector2(0f, -112f), new Vector2(472f, 42f));

        FormLabel(c, "Difficulty", -172f);
        nw.difficultyCycler = Cycler(c, "Difficulty", new Vector2(0f, -198f), 472f);

        FormLabel(c, "Mode", -258f);
        nw.modeText = Txt(c, "Mode", "Survival", 16, TextMain);
        Place(nw.modeText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -284f), new Vector2(220f, 26f));
        AddCheatsRow(c, nw);

        nw.createButton = Primary(c, "Create", "Create", new Vector2(140f, 40f));
        Place((RectTransform)nw.createButton.transform, new Vector2(1f, 0f), Vector2.zero, new Vector2(140f, 40f));
        nw.cancelButton = Secondary(c, "Cancel", "Cancel", new Vector2(110f, 40f));
        Place((RectTransform)nw.cancelButton.transform, new Vector2(1f, 0f), new Vector2(-152f, 0f), new Vector2(110f, 40f));
        return nw;
    }

    /// <summary>"Cheats  ‹ Off ›" beside the Mode row of the New world window.</summary>
    private static void AddCheatsRow(Transform c, NewWorldWindow nw)
    {
        Text label = FormLabel(c, "Cheats", -258f);
        Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(252f, -258f), new Vector2(220f, 20f));
        nw.cheatsCycler = Cycler(c, "Cheats", new Vector2(252f, -278f), 220f);
    }

    /// <summary>
    /// Adds what the Terminal needs to the existing OSShell prefab — the dock
    /// icon and the New world window's Cheats row — without rebuilding the rest.
    /// Safe to run twice.
    /// </summary>
    [MenuItem("FarmOS/UI/Add Terminal To OS Shell")]
    public static void AddTerminalToShellPrefab()
    {
        const string path = ShellPrefabFile;
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var desk = root.GetComponentInChildren<DesktopShell>(true);
            if (desk.terminalIcon == null)
            {
                Transform gameDock = desk.gameDock.transform;
                desk.terminalIcon = DockIcon(gameDock, "Terminal", ">_", out desk.terminalIndicator, 18);
                desk.terminalIcon.transform.SetSiblingIndex(desk.upgradesIcon.transform.GetSiblingIndex() + 1);
            }

            var nw = root.GetComponentInChildren<NewWorldWindow>(true);
            if (nw.cheatsCycler == null)
            {
                Transform c = nw.modeText.transform.parent;
                Place(nw.modeText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -284f), new Vector2(220f, 26f));
                AddCheatsRow(c, nw);
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Debug.Log("[OSShellBuilder] Terminal dock icon and Cheats row are in the OS shell.");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static SettingsWindow BuildSettingsWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "SettingsWindow", "Settings", new Vector2(560f, 300f), out RectTransform c);
        var sw = win.gameObject.AddComponent<SettingsWindow>();
        sw.window = win;

        // GNOME "boxed list": one rounded group, rows split by hairlines.
        RectTransform box = Place(R("Group", c), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(512f, 194f));
        box.anchorMin = new Vector2(0f, 1f); box.anchorMax = Vector2.one; box.pivot = new Vector2(0.5f, 1f);
        box.offsetMin = new Vector2(0f, -194f); box.offsetMax = Vector2.zero;
        Img(box, RowBg, r10, onSelf: true);

        SettingRow(box, "Foliage quality", 0, out sw.foliageCycler, out _);
        SettingRow(box, "Autosave", 1, out sw.autosaveCycler, out sw.autosaveLabel);
        SettingRow(box, "Mouse sensitivity", 2, out sw.sensitivityCycler, out _);
        Divider(box, -64f, 0f);
        Divider(box, -129f, 0f);

        // Wallpaper world only: where the (stationary) sun is.
        RectTransform wp = R("WallpaperSun", c);
        wp.anchorMin = new Vector2(0f, 1f); wp.anchorMax = Vector2.one; wp.pivot = new Vector2(0.5f, 1f);
        wp.offsetMin = new Vector2(0f, -360f); wp.offsetMax = new Vector2(0f, -210f);
        sw.wallpaperGroup = wp.gameObject;
        Text cap = Txt(wp, "Caption", "Wallpaper world", 13, TextMuted);
        Place(cap.rectTransform, new Vector2(0f, 1f), new Vector2(2f, -2f), new Vector2(300f, 20f));
        RectTransform box2 = R("Group", wp);
        box2.anchorMin = new Vector2(0f, 1f); box2.anchorMax = Vector2.one; box2.pivot = new Vector2(0.5f, 1f);
        box2.offsetMin = new Vector2(0f, -158f); box2.offsetMax = new Vector2(0f, -28f);
        Img(box2, RowBg, r10, onSelf: true);
        SettingRow(box2, "Time of day", 0, out sw.timeOfDayCycler, out _);
        SettingRow(box2, "Sun direction", 1, out sw.sunDirectionCycler, out _);
        Divider(box2, -64f, 0f);
        wp.gameObject.SetActive(false);
        return sw;
    }

    private static MultiplayerWindow BuildMultiplayerWindow(Transform layer)
    {
        ShellWindow win = Window(layer, "MultiplayerWindow", "Multiplayer", new Vector2(540f, 400f), out RectTransform c);
        var mw = win.gameObject.AddComponent<MultiplayerWindow>();
        mw.window = win;

        Text h1 = Txt(c, "HostTitle", "Host a game", 17, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(h1.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(490f, 24f));
        Text hb = Txt(c, "HostBody", "Start a new world. Friends on your network can join on port 7777.",
                      14, TextMuted, TextAnchor.UpperLeft);
        hb.horizontalOverflow = HorizontalWrapMode.Wrap;
        Place(hb.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -30f), new Vector2(490f, 40f));
        mw.hostButton = Primary(c, "Host", "Host new world", new Vector2(180f, 40f));
        Place((RectTransform)mw.hostButton.transform, new Vector2(0f, 1f), new Vector2(0f, -76f), new Vector2(180f, 40f));

        Divider(c, -140f, 0f);

        Text h2 = Txt(c, "JoinTitle", "Join a game", 17, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
        Place(h2.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -160f), new Vector2(490f, 24f));
        mw.ipField = Field(c, "IpField", "Host IP address (127.0.0.1)");
        Place((RectTransform)mw.ipField.transform, new Vector2(0f, 1f), new Vector2(0f, -194f), new Vector2(360f, 42f));
        mw.joinButton = Secondary(c, "Join", "Connect", new Vector2(120f, 42f));
        Place((RectTransform)mw.joinButton.transform, new Vector2(0f, 1f), new Vector2(372f, -194f), new Vector2(120f, 42f));

        mw.statusText = Txt(c, "Status", "", 14, FarmUI.Amber);
        Place(mw.statusText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -252f), new Vector2(490f, 22f));
        return mw;
    }

    /// <summary>GNOME-style window: header the same family as the body, centred title, round close button.</summary>
    private static ShellWindow Window(Transform layer, string name, string title, Vector2 size, out RectTransform content)
    {
        RectTransform rt = Place(R(name, layer), new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), size);
        Image bg = Img(rt, WindowBg, r14, raycast: true, onSelf: true);
        Elevate(bg.gameObject);
        var outline = rt.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, 0.06f);
        outline.effectDistance = new Vector2(1f, -1f);

        var win = rt.gameObject.AddComponent<ShellWindow>();
        win.group = rt.gameObject.AddComponent<CanvasGroup>();

        RectTransform bar = R("HeaderBar", rt);
        bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = Vector2.one; bar.pivot = new Vector2(0.5f, 1f);
        bar.offsetMin = new Vector2(0f, -48f); bar.offsetMax = Vector2.zero;
        Img(bar, HeaderBg, r14, raycast: true, onSelf: true);
        RectTransform square = R("SquareBottom", bar);   // hide the header's lower rounded corners
        square.anchorMin = Vector2.zero; square.anchorMax = new Vector2(1f, 0f); square.pivot = new Vector2(0.5f, 0f);
        square.offsetMin = Vector2.zero; square.offsetMax = new Vector2(0f, 14f);
        Img(square, HeaderBg, null, onSelf: true);
        RectTransform line = R("HeaderLine", bar);
        line.anchorMin = Vector2.zero; line.anchorMax = new Vector2(1f, 0f); line.pivot = new Vector2(0.5f, 0f);
        line.offsetMin = Vector2.zero; line.offsetMax = new Vector2(0f, 1f);
        Img(line, new Color(0f, 0f, 0f, 0.35f), null, onSelf: true);
        bar.gameObject.AddComponent<ShellWindowDrag>().window = rt;

        win.titleText = Txt(bar, "Title", title, 15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Place(win.titleText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 24f));

        win.closeButton = Btn(bar, "Close", "×", 18, SecondaryBg, TextMain, circle, out _);
        Place((RectTransform)win.closeButton.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(26f, 26f));

        content = Stretch(R("Content", rt));
        content.offsetMin = new Vector2(24f, 24f);
        content.offsetMax = new Vector2(-24f, -72f);

        win.group.alpha = 0f;
        rt.gameObject.SetActive(false);
        return win;
    }

    private static Text FormLabel(Transform parent, string text, float y)
    {
        Text t = Txt(parent, "Label_" + text, text, 13, TextMuted);
        Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(472f, 20f));
        return t;
    }

    private static void SettingRow(RectTransform box, string label, int index, out ShellCycler cycler, out Text labelText)
    {
        const float rowH = 65f;
        float y = -index * rowH;
        labelText = Txt(box, "Label_" + label, label, 15, TextMain);
        Place(labelText.rectTransform, new Vector2(0f, 1f), new Vector2(18f, y - 20f), new Vector2(220f, 24f));
        cycler = Cycler(box, label, new Vector2(-12f, y - 12f), 240f, rightAligned: true);
    }

    private static ShellCycler Cycler(Transform parent, string name, Vector2 pos, float width, bool rightAligned = false)
    {
        RectTransform rt = Place(R("Cycler_" + name, parent),
                                 rightAligned ? Vector2.one : new Vector2(0f, 1f), pos, new Vector2(width, 40f));
        var cy = rt.gameObject.AddComponent<ShellCycler>();
        Img(rt, FieldBg, r6, onSelf: true);

        cy.previousButton = Ghost(rt, "Previous", "‹", 24, TextMain, out _);
        Place((RectTransform)cy.previousButton.transform, new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(34f, 32f));
        cy.nextButton = Ghost(rt, "Next", "›", 24, TextMain, out _);
        Place((RectTransform)cy.nextButton.transform, new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(34f, 32f));
        cy.valueText = Txt(rt, "Value", "Normal", 15, TextMain, TextAnchor.MiddleCenter);
        Stretch(cy.valueText.rectTransform);
        cy.valueText.rectTransform.offsetMin = new Vector2(42f, 0f);
        cy.valueText.rectTransform.offsetMax = new Vector2(-42f, 0f);
        return cy;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Loading screen prefab
    // ══════════════════════════════════════════════════════════════════════

    private static void BuildLoadingScreenPrefab()
    {
        Directory.CreateDirectory(PrefabDir);

        GameObject go = NewCanvas("LoadingScreen", 300);   // above the OS shell (250)
        var ls = go.AddComponent<LoadingScreenController>();
        ls.group = go.AddComponent<CanvasGroup>();

        RectTransform bg = Stretch(R("Background", go.transform));
        Img(bg, Bg, null, raycast: true, onSelf: true);

        RectTransform logo = Place(R("Logo", go.transform), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(900f, 170f));
        Text logoText = Txt(logo, "Text", LogoRichText(), 112, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
        Stretch(logoText.rectTransform);

        RectTransform prog = Place(R("Progress", go.transform), new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(440f, 60f));
        ls.barFill = ProgressBar(prog, out ls.statusLabel);
        ls.statusLabel.text = "Loading world…";

        ls.percentLabel = Txt(prog, "Percent", "0%", 14, TextMuted, TextAnchor.MiddleLeft);
        ls.percentLabel.rectTransform.anchorMin = ls.percentLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
        ls.percentLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
        ls.percentLabel.rectTransform.anchoredPosition = new Vector2(14f, -2f);
        ls.percentLabel.rectTransform.sizeDelta = new Vector2(60f, 20f);

        ls.worldLabel = Txt(go.transform, "World", "Island of Bolts  ·  1,840 blocks to rebuild", 15, TextMuted, TextAnchor.MiddleCenter);
        Place(ls.worldLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(800f, 24f));

        PrefabUtility.SaveAsPrefabAsset(go, PrefabFile);
        Object.DestroyImmediate(go);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Element helpers
    // ══════════════════════════════════════════════════════════════════════

    private static string LogoRichText()
    {
        return "Farm<color=#" + ColorUtility.ToHtmlStringRGB(FarmUI.Accent) + ">OS</color>";
    }

    private static RectTransform R(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static RectTransform Stretch(RectTransform rt, float pad = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(pad, pad);
        rt.offsetMax = new Vector2(-pad, -pad);
        return rt;
    }

    /// <summary>Anchor and pivot at the same point, so <paramref name="pos"/> is an offset from that corner/edge.</summary>
    private static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    private static RectTransform TopStrip(Transform parent, string name, float height)
    {
        RectTransform bar = R(name, parent);
        bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = Vector2.one; bar.pivot = new Vector2(0.5f, 1f);
        bar.offsetMin = new Vector2(0f, -height); bar.offsetMax = Vector2.zero;
        return bar;
    }

    private static void Divider(Transform parent, float y, float inset)
    {
        RectTransform div = R("Divider", parent);
        div.anchorMin = new Vector2(0f, 1f); div.anchorMax = Vector2.one; div.pivot = new Vector2(0.5f, 1f);
        div.offsetMin = new Vector2(inset, y - 1f); div.offsetMax = new Vector2(-inset, y);
        Img(div, Separator, null, onSelf: true);
    }

    private static void Avatar(Transform parent, string name, Vector2 anchor, Vector2 pos, float size)
    {
        RectTransform avatar = Place(R(name, parent), anchor, pos, new Vector2(size, size));
        Img(avatar, Surface, circle, onSelf: true);
        RectTransform person = Stretch(R("PersonIcon", avatar), size * 0.25f);
        Img(person, TextMain, personIcon, onSelf: true);
    }

    private static Image Img(Transform t, Color color, Sprite sprite, bool raycast = false, bool onSelf = false)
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

    private static Text Txt(Transform parent, string name, string text, int size, Color color,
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

    private static Button AddTint(Button btn, Graphic target)
    {
        btn.targetGraphic = target;
        ColorBlock c = btn.colors;
        c.normalColor = Color.white;
        c.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
        c.pressedColor = new Color(0.88f, 0.88f, 0.88f, 1f);
        c.selectedColor = Color.white;
        c.fadeDuration = 0.08f;
        btn.colors = c;
        return btn;
    }

    private static Button Btn(Transform parent, string name, string label, int size, Color bg, Color fg,
                              Sprite sprite, out Text labelText, FontStyle style = FontStyle.Normal)
    {
        RectTransform rt = R(name, parent);
        Image img = Img(rt, bg, sprite, raycast: true, onSelf: true);
        Button btn = AddTint(rt.gameObject.AddComponent<Button>(), img);
        labelText = Txt(rt, "Label", label, size, fg, TextAnchor.MiddleCenter, style);
        Stretch(labelText.rectTransform);
        return btn;
    }

    /// <summary>The one green button in a place (GNOME's "suggested action").</summary>
    private static Button Primary(Transform parent, string name, string label, Vector2 size)
    {
        Button b = Btn(parent, name, label, 15, FarmUI.Accent, OnAccent, r6, out _, FontStyle.Bold);
        ((RectTransform)b.transform).sizeDelta = size;
        return b;
    }

    private static Button Secondary(Transform parent, string name, string label, Vector2 size)
    {
        Button b = Btn(parent, name, label, 15, SecondaryBg, TextMain, r6, out _);
        ((RectTransform)b.transform).sizeDelta = size;
        return b;
    }

    /// <summary>Transparent button that shows a faint highlight on hover.</summary>
    private static Button Ghost(Transform parent, string name, string label, int size, Color fg, out Text labelText)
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

    private static Button IconButton(Transform parent, string name, Sprite icon)
    {
        Button b = Ghost(parent, name, "", 1, Color.clear, out Text unused);
        Object.DestroyImmediate(unused.gameObject);
        RectTransform iconRt = Stretch(R("Icon", b.transform));
        iconRt.offsetMin = new Vector2(8f, 5f); iconRt.offsetMax = new Vector2(-8f, -5f);
        Image img = Img(iconRt, TextMain, icon, onSelf: true);
        img.preserveAspect = true;
        return b;
    }

    private static InputField Field(Transform parent, string name, string placeholder, bool password = false,
                                    Color? bg = null)
    {
        RectTransform rt = R(name, parent);
        Image bgImg = Img(rt, bg ?? FieldBg, r6, raycast: true, onSelf: true);
        var outline = rt.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, 0.08f);
        outline.effectDistance = new Vector2(1f, -1f);

        RectTransform area = Stretch(R("TextArea", rt));
        area.offsetMin = new Vector2(14f, 6f);
        area.offsetMax = new Vector2(-14f, -6f);
        area.gameObject.AddComponent<RectMask2D>();

        Text ph = Txt(area, "Placeholder", placeholder, 16, TextMuted, TextAnchor.MiddleLeft);
        Stretch(ph.rectTransform);
        Text txt = Txt(area, "Text", "", 16, TextMain);
        Stretch(txt.rectTransform);
        txt.supportRichText = false;

        var field = rt.gameObject.AddComponent<InputField>();
        field.targetGraphic = bgImg;
        field.textComponent = txt;
        field.placeholder = ph;
        field.caretColor = FarmUI.Accent;
        field.customCaretColor = true;
        field.selectionColor = new Color(FarmUI.Accent.r, FarmUI.Accent.g, FarmUI.Accent.b, 0.3f);
        field.lineType = InputField.LineType.SingleLine;
        if (password)
        {
            field.contentType = InputField.ContentType.Password;
            field.asteriskChar = '•';
        }
        return field;
    }

    private static void Elevate(GameObject go)
    {
        var s = go.AddComponent<Shadow>();
        s.effectColor = new Color(0f, 0f, 0f, 0.45f);
        s.effectDistance = new Vector2(0f, -6f);
    }

    private static void LeftAlign(Text label, float inset)
    {
        label.alignment = TextAnchor.MiddleLeft;
        label.rectTransform.offsetMin = new Vector2(inset, 0f);
    }

    private static void EnsureEventSystem()
    {
        if (Object.FindFirstObjectByType<EventSystem>() != null) return;
        var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        Undo.RegisterCreatedObjectUndo(es, "Create EventSystem");
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Sprite assets
    // ══════════════════════════════════════════════════════════════════════

    private static void LoadSprites()
    {
        Directory.CreateDirectory(SpriteDir);
        r2        = RoundedSprite("Rounded2", 2);
        r6        = RoundedSprite("Rounded6", 6);
        r10       = RoundedSprite("Rounded10", 10);
        r14       = RoundedSprite("Rounded14", 14);
        circle    = CircleSprite("Circle", 128);
        wallpaper = GradientSprite("Wallpaper", FarmUI.Hex("#13291F"), FarmUI.Hex("#081018"));

        // Person: head ring + shoulders arc (Ubuntu's avatar glyph).
        personIcon = IconSprite("PersonIcon", 128, (x, y) =>
        {
            float head = Stroke(Vector2.Distance(new Vector2(x, y), new Vector2(64f, 84f)), 22f, 7f);
            float shoulders = y > 20f
                ? Stroke(Vector2.Distance(new Vector2(x, y), new Vector2(64f, 6f)), 44f, 7f)
                : 0f;
            return Mathf.Max(head, shoulders);
        });

        // Power: ring with a gap at the top + a vertical bar through the gap.
        powerIcon = IconSprite("PowerIcon", 128, (x, y) =>
        {
            Vector2 d = new Vector2(x - 64f, y - 58f);
            float angle = Mathf.Abs(Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg);   // 0 = straight up
            float ring = angle > 38f ? Stroke(d.magnitude, 42f, 11f) : 0f;
            float barDist = y < 64f ? Vector2.Distance(new Vector2(x, y), new Vector2(64f, 64f))
                          : y > 116f ? Vector2.Distance(new Vector2(x, y), new Vector2(64f, 116f))
                          : Mathf.Abs(x - 64f);
            float bar = Mathf.Clamp01(5.5f - barDist + 0.5f);
            return Mathf.Max(ring, bar);
        });

        // No battery: battery outline + nub, struck through.
        noBatteryIcon = IconSprite("NoBatteryIcon", 128, (x, y) =>
        {
            float body = RectStroke(x, y, 14f, 38f, 102f, 90f, 8f);
            float nub = x >= 104f && x <= 114f && y >= 54f && y <= 74f ? 1f : 0f;
            float slash = Segment(x, y, new Vector2(18f, 18f), new Vector2(110f, 110f), 9f);
            return Mathf.Max(Mathf.Max(body, nub), slash);
        });
    }

    /// <summary>Anti-aliased coverage of a rectangle outline (Chebyshev distance, so square corners).</summary>
    private static float RectStroke(float x, float y, float x0, float y0, float x1, float y1, float w)
    {
        float d = Mathf.Max(Mathf.Max(x0 - x, x - x1), Mathf.Max(y0 - y, y - y1));   // < 0 inside
        return Mathf.Clamp01(Mathf.Min(d + w, -d) + 0.5f);
    }

    private static float Segment(float x, float y, Vector2 a, Vector2 b, float w)
    {
        Vector2 p = new Vector2(x, y), ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Mathf.Clamp01(w * 0.5f - Vector2.Distance(p, a + ab * t) + 0.5f);
    }

    /// <summary>Anti-aliased coverage of a ring of radius r and thickness w at distance d from its centre.</summary>
    private static float Stroke(float d, float r, float w) => Mathf.Clamp01(w * 0.5f - Mathf.Abs(d - r) + 0.5f);

    private static Sprite IconSprite(string name, int size, System.Func<float, float, float> alpha)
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

    private static Sprite RoundedSprite(string name, int radius)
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

    private static Sprite CircleSprite(string name, int size)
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

    private static Sprite GradientSprite(string name, Color top, Color bottom)
    {
        string path = $"{SpriteDir}/{name}.png";
        if (!File.Exists(path))
        {
            const int h = 256;
            var tex = new Texture2D(4, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                Color c = Color.Lerp(bottom, top, Mathf.SmoothStep(0f, 1f, y / (float)(h - 1)));
                for (int x = 0; x < 4; x++) tex.SetPixel(x, y, c);
            }
            WritePng(tex, path);
        }
        return ImportSprite(path, 0);
    }

    private static void WritePng(Texture2D tex, string path)
    {
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }

    private static Sprite ImportSprite(string path, int border)
    {
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        bool changed = imp.textureType != TextureImporterType.Sprite;

        var settings = new TextureImporterSettings();
        imp.ReadTextureSettings(settings);
        var wanted = new Vector4(border, border, border, border);
        if (settings.spriteBorder != wanted || settings.spriteMeshType != SpriteMeshType.FullRect) changed = true;

        if (changed)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spriteBorder = wanted;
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
