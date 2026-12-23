// Scripts/UI/UIKit.cs
//
// The handful of primitives every procedural uGUI panel in the game is built
// from. They used to be private methods on InventoryUI, which was fine while
// InventoryUI was the only procedural panel — it is not any more, and a chest
// window that draws its slots with a second, slightly different copy of these is
// a window whose slots slowly stop matching the backpack's.
//
// Nothing here knows about items or inventories. It is anchors, rects and text.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public static class UIKit
{
    // Common anchor presets
    public static readonly Vector2 TL = new(0f, 1f);
    public static readonly Vector2 TR = new(1f, 1f);
    public static readonly Vector2 BL = new(0f, 0f);
    public static readonly Vector2 C  = new(0.5f, 0.5f);

    // ── Palette ───────────────────────────────────────────────────────────────
    public static readonly Color Gold      = new(1f, 0.72f, 0.10f);
    public static readonly Color PanelBg   = new(0.075f, 0.078f, 0.082f, 0.985f);
    public static readonly Color SubPanel  = new(0.090f, 0.094f, 0.102f, 1f);
    public static readonly Color Recess    = new(0.058f, 0.062f, 0.070f, 1f);
    public static readonly Color Divider   = new(0.20f, 0.21f, 0.23f, 1f);
    public static readonly Color Muted     = new(0.68f, 0.68f, 0.70f);
    public static readonly Color Dim       = new(0.48f, 0.48f, 0.50f);

    /// <summary>The dark well a slot's contents sit in.</summary>
    public static readonly Color SlotWell  = new(0.105f, 0.100f, 0.096f, 0.98f);
    public static readonly Color SlotHover = new(0.175f, 0.168f, 0.160f, 1f);
    public static readonly Color SlotLock  = new(0.065f, 0.062f, 0.060f, 0.85f);

    // ── Sprites (built once, shared) ──────────────────────────────────────────
    private static Sprite rounded;
    private static Font   font;

    public static Sprite Rounded => rounded ??= CreateRoundedSprite(64, 15);

    public static Font Font =>
        font ??= Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    public static Sprite LoadSprite(string path)
    {
        Texture2D tex = Resources.Load<Texture2D>(path);
        if (tex == null) return null;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), C, 100f);
    }

    // ── Builders ──────────────────────────────────────────────────────────────

    public static RectTransform Rect(string name, RectTransform parent,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var r = go.GetComponent<RectTransform>();
        r.anchorMin = ancMin;
        r.anchorMax = ancMax;
        r.pivot = C;
        r.sizeDelta = size;
        r.anchoredPosition = pos;
        return r;
    }

    public static RectTransform Img(string name, RectTransform parent,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos, Color color, bool round)
    {
        var r = Rect(name, parent, ancMin, ancMax, size, pos);
        var img = r.gameObject.AddComponent<Image>();
        img.color = color;
        if (round) { img.sprite = Rounded; img.type = Image.Type.Sliced; }
        return r;
    }

    /// <summary>A centred, aspect-preserving image that never eats a raycast.</summary>
    public static Image Icon(string name, RectTransform parent, Vector2 size, Vector2 pos)
    {
        var r = Rect(name, parent, C, C, size, pos);
        var img = r.gameObject.AddComponent<Image>();
        img.preserveAspect = true;
        img.raycastTarget = false;
        return img;
    }

    public static Text Txt(string name, RectTransform parent, string value,
        int fontSize, FontStyle style, TextAnchor alignment,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos)
    {
        var r = Rect(name, parent, ancMin, ancMax, size, pos);
        var t = r.gameObject.AddComponent<Text>();
        t.font = Font;
        t.text = value;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.alignment = alignment;
        t.color = Color.white;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        return t;
    }

    public static void AddClick(GameObject go, System.Action action)
    {
        var trigger = go.GetComponent<EventTrigger>() ?? go.AddComponent<EventTrigger>();
        var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    /// <summary>
    /// A scrolling grid: the area, the viewport that clips it, the content the
    /// cells go in, and the bar down the right.
    ///
    /// Callers size and position the AREA. Everything inside is anchored to it,
    /// so one assignment moves the viewport and the bar together — which is the
    /// bug this struct exists to prevent. The first version positioned the bar
    /// from the viewport's rect AT CREATION TIME, and the panel is sized later
    /// from the row count, so the bar stayed parked wherever the placeholder
    /// viewport had been: floating near the top of the window, detached from the
    /// grid it scrolled.
    /// </summary>
    public struct GridView
    {
        public RectTransform area;
        public RectTransform viewport;
        public RectTransform content;
        public ScrollRect    scroll;
        public Scrollbar     bar;

        /// <summary>Sets the grid's visible size. The bar's column is added on top.</summary>
        public void SetGridSize(Vector2 gridSize)
        {
            if (area != null) area.sizeDelta = new Vector2(gridSize.x + BarSpace, gridSize.y);
        }

        public void SetPosition(Vector2 pos)
        {
            if (area != null) area.anchoredPosition = pos;
        }

        public bool Contains(Vector2 screenPoint) =>
            viewport != null &&
            RectTransformUtility.RectangleContainsScreenPoint(viewport, screenPoint);
    }

    /// <summary>Width reserved to the right of a grid for its scrollbar.</summary>
    public const float BarWidth = 6f;
    public const float BarGap   = 8f;
    public const float BarSpace = BarWidth + BarGap;

    public static GridView ScrollGrid(string name, RectTransform parent,
        Vector2 ancMin, Vector2 ancMax, Vector2 gridSize, Vector2 pos,
        Vector2 cellSize, Vector2 spacing, int columns)
    {
        var view = new GridView();

        view.area = Rect(name, parent, ancMin, ancMax,
            new Vector2(gridSize.x + BarSpace, gridSize.y), pos);

        // Viewport fills the area except the bar's column on the right.
        view.viewport = Rect("Viewport", view.area, Vector2.zero, Vector2.one,
            new Vector2(-BarSpace, 0f), new Vector2(-BarSpace * 0.5f, 0f));

        // RectMask2D, NOT Mask.
        //
        // Mask works by writing a near-transparent Image into the stencil buffer,
        // and the masking shader discards with clip(alpha - 0.001). The image this
        // used to add had alpha 0.001 — exactly on the discard boundary — so the
        // whole grid could be clipped away depending on which side of the compare
        // the float landed on. That is why the slots existed, raycast correctly,
        // and drew nothing at all. RectMask2D clips by rectangle instead and needs
        // no graphic, no stencil and no alpha threshold.
        view.viewport.gameObject.AddComponent<RectMask2D>();

        // A fully transparent raycast target so the wheel over the grid reaches
        // the ScrollRect. Safe now that nothing alpha-tests it.
        var catcher = view.viewport.gameObject.AddComponent<Image>();
        catcher.color = new Color(0f, 0f, 0f, 0f);
        catcher.raycastTarget = true;

        view.content = Rect("Content", view.viewport, new Vector2(0f, 1f), new Vector2(1f, 1f),
                            Vector2.zero, Vector2.zero);
        view.content.pivot = new Vector2(0.5f, 1f);
        view.content.anchoredPosition = Vector2.zero;

        var layout = view.content.gameObject.AddComponent<GridLayoutGroup>();
        layout.cellSize = cellSize;
        layout.spacing = spacing;
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = columns;
        layout.childAlignment = TextAnchor.UpperLeft;   // a short row starts at the left
        layout.padding = new RectOffset(0, 0, 0, 0);

        // Content height follows the rows, so the bar appears exactly when the
        // rows outgrow the viewport and not before.
        var fitter = view.content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

        view.scroll = view.area.gameObject.AddComponent<ScrollRect>();
        view.scroll.horizontal = false;
        view.scroll.vertical = true;
        view.scroll.movementType = ScrollRect.MovementType.Clamped;
        view.scroll.scrollSensitivity = 34f;
        view.scroll.viewport = view.viewport;
        view.scroll.content = view.content;

        view.bar = BuildScrollbar(view.area);
        view.scroll.verticalScrollbar = view.bar;
        view.scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

        return view;
    }

    private static Scrollbar BuildScrollbar(RectTransform area)
    {
        // Anchored to the area's right edge and stretched vertically, so it
        // tracks every resize with no code.
        var bar = Rect("Scrollbar", area, new Vector2(1f, 0f), new Vector2(1f, 1f),
                       new Vector2(BarWidth, 0f), Vector2.zero);
        bar.pivot = new Vector2(1f, 0.5f);
        bar.anchoredPosition = Vector2.zero;

        var track = bar.gameObject.AddComponent<Image>();
        track.color = new Color(1f, 1f, 1f, 0.05f);
        track.sprite = Rounded;
        track.type = Image.Type.Sliced;

        var sb = bar.gameObject.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;

        var slidingArea = Rect("Sliding Area", bar, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var handle = Rect("Handle", slidingArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

        var handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.color = new Color(1f, 0.72f, 0.10f, 0.55f);
        handleImg.sprite = Rounded;
        handleImg.type = Image.Type.Sliced;

        sb.targetGraphic = handleImg;
        sb.handleRect = handle;
        sb.transition = Selectable.Transition.ColorTint;
        return sb;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Slots
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>The pieces of one inventory cell, handed straight to InventorySlotUI.</summary>
    public struct SlotParts
    {
        public RectTransform root;
        public Image background;   // the recessed well
        public Image rim;          // hover / selection outline, off by default
        public Image icon;
        public Image categoryDot;
        public Text  label;
        public Text  amount;
        public Text  number;
    }

    /// <summary>
    /// One cell, built the same way everywhere.
    ///
    /// Three stacked images rather than one: a dark WELL, a soft highlight along
    /// its top edge, and a rim that only appears on hover or selection. A single
    /// flat rounded rect reads as a grey square — the thing that makes a slot look
    /// like a slot is that it appears pressed INTO the panel, and that needs a
    /// light edge at the top and a darker body below it.
    ///
    /// The rim is a separate always-present object, hidden rather than created on
    /// demand, because building an outline the first time a cell is hovered costs
    /// an allocation at exactly the moment the player is moving the mouse fast.
    /// </summary>
    public static SlotParts MakeSlot(string name, RectTransform parent, Vector2 size,
                                     Sprite normalSprite = null)
    {
        var parts = new SlotParts();

        parts.root = Rect(name, parent, Vector2.zero, Vector2.zero, size, Vector2.zero);

        // The well.
        var bg = parts.root.gameObject.AddComponent<Image>();
        if (normalSprite != null)
        {
            bg.sprite = normalSprite;
            bg.type = Image.Type.Simple;
            bg.color = Color.white;
        }
        else
        {
            bg.sprite = Rounded;
            bg.type = Image.Type.Sliced;
            bg.color = SlotWell;
        }
        parts.background = bg;

        // Top-edge highlight: the cell reads as recessed because light falls on
        // its upper lip. Non-interactive and purely decorative.
        if (normalSprite == null)
        {
            var lip = Img("Lip", parts.root, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(-10f, 2f), new Vector2(0f, -4f), new Color(1f, 1f, 1f, 0.055f), false);
            lip.GetComponent<Image>().raycastTarget = false;
        }

        // Rim, hidden until hovered or selected.
        var rim = Img("Rim", parts.root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            Gold, true);
        var rimImg = rim.GetComponent<Image>();
        rimImg.raycastTarget = false;
        rimImg.enabled = false;
        parts.rim = rimImg;

        parts.icon = Icon("Icon", parts.root, size * 0.62f, new Vector2(0f, 3f));

        parts.label = Txt("Label", parts.root, string.Empty, Mathf.RoundToInt(size.y * 0.22f),
            FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, 3f));
        parts.label.color = new Color(0.80f, 0.80f, 0.82f);

        parts.amount = Txt("Amount", parts.root, string.Empty, Mathf.RoundToInt(size.y * 0.21f),
            FontStyle.Bold, TextAnchor.LowerRight,
            Vector2.zero, Vector2.one, new Vector2(-6f, -4f), Vector2.zero);

        parts.number = Txt("Number", parts.root, string.Empty, Mathf.RoundToInt(size.y * 0.16f),
            FontStyle.Bold, TextAnchor.LowerCenter,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(26f, 16f), new Vector2(0f, -5f));
        parts.number.color = new Color(0.72f, 0.72f, 0.74f);

        var dot = Icon("Category", parts.root, new Vector2(size.x * 0.13f, size.x * 0.13f),
            new Vector2(-size.x * 0.34f, -size.y * 0.34f));
        dot.sprite = Rounded;
        dot.type = Image.Type.Sliced;
        parts.categoryDot = dot;

        return parts;
    }

    /// <summary>Exact height a grid of <paramref name="count"/> cells needs.</summary>
    public static float GridHeight(int count, int columns, float cellH, float gapY)
    {
        int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)Mathf.Max(1, columns)));
        return rows * cellH + (rows - 1) * gapY;
    }

    public static float GridWidth(int columns, float cellW, float gapX) =>
        columns * cellW + (columns - 1) * gapX;

    // ── Rounded sprite ────────────────────────────────────────────────────────

    public static Sprite CreateRoundedSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        { name = "RoundedUI", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };

        var pixels = new Color[size * size];
        float L = radius - 0.5f, R = size - radius - 0.5f;
        float B = radius - 0.5f, T = size - radius - 0.5f;
        float r2 = radius * radius;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = Mathf.Clamp(x, L, R), ny = Mathf.Clamp(y, B, T);
                float dx = x - nx, dy = y - ny;
                pixels[y * size + x] = new Color(1, 1, 1, dx * dx + dy * dy <= r2 ? 1f : 0f);
            }
        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), C, 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }
}
