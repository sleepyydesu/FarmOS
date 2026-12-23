// FarmOS — UI theme + programmatic uGUI factory helpers.
// Follows the project's existing code-built UI style (see InventoryUI).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace FarmOS.OS
{
    public static class FarmUI
    {
        // ── Palette ─────────────────────────────────────────────────────
        // Neutral greys shared with the OS shell (Editor/OSShellBuilder.cs), so
        // app content sits naturally in the shell's GNOME-style windows.
        public static readonly Color Desktop1 = Hex("#13291F");  // wallpaper top
        public static readonly Color Desktop2 = Hex("#081018");  // wallpaper bottom
        public static readonly Color Taskbar = Hex("#000000EB");
        public static readonly Color WindowBg = Hex("#242729");
        public static readonly Color TitleBar = Hex("#2B2E30");
        public static readonly Color PanelBg = Hex("#1F2224");
        public static readonly Color FieldBg = Hex("#1A1D1E");
        public static readonly Color Border = Hex("#3A3E41");
        public static readonly Color Accent = Hex("#7BD88F");   // FarmOS green
        public static readonly Color AccentDim = Hex("#3D6B49");
        public static readonly Color Blue = Hex("#58A6FF");
        public static readonly Color Red = Hex("#FF6B6B");
        public static readonly Color Amber = Hex("#FFC66D");
        public static readonly Color Text = Hex("#EDEFF0");
        public static readonly Color TextMuted = Hex("#9AA3A8");
        public static readonly Color Hover = new Color(1f, 1f, 1f, 0.07f);

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            return c;
        }

        // ── Fonts ───────────────────────────────────────────────────────
        private static Font uiFont, monoFont;

        public static Font UIFont
        {
            get
            {
                if (uiFont == null)
                    uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return uiFont;
            }
        }

        public static Font MonoFont
        {
            get
            {
                if (monoFont == null)
                {
                    foreach (string name in new[] { "Consolas", "Courier New", "Lucida Console", "Monaco" })
                    {
                        try
                        {
                            monoFont = Font.CreateDynamicFontFromOSFont(name, 16);
                            if (monoFont != null) break;
                        }
                        catch { }
                    }
                    if (monoFont == null) monoFont = UIFont;
                }
                return monoFont;
            }
        }

        // ── Sprites (procedural rounded rects, cached) ──────────────────
        private static readonly Dictionary<int, Sprite> rounded = new Dictionary<int, Sprite>();

        public static Sprite Rounded(int radius)
        {
            if (rounded.TryGetValue(radius, out Sprite s) && s != null) return s;

            int size = radius * 2 + 8;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float a = 1f;
                    float dx = Mathf.Max(0, Mathf.Max(radius - x, x - (size - 1 - radius)));
                    float dy = Mathf.Max(0, Mathf.Max(radius - y, y - (size - 1 - radius)));
                    if (dx > 0 && dy > 0)
                    {
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        a = Mathf.Clamp01(radius - d + 0.5f);
                    }
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;

            s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                              100f, 0, SpriteMeshType.FullRect,
                              new Vector4(radius + 2, radius + 2, radius + 2, radius + 2));
            s.hideFlags = HideFlags.HideAndDontSave;
            rounded[radius] = s;
            return s;
        }

        // ── Element factories ───────────────────────────────────────────
        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static RectTransform Fill(RectTransform rt, float pad = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(pad, pad);
            rt.offsetMax = new Vector2(-pad, -pad);
            return rt;
        }

        public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static Image Panel(Transform parent, string name, Color color, int radius = 0)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            if (radius > 0)
            {
                img.sprite = Rounded(radius);
                img.type = Image.Type.Sliced;
            }
            return img;
        }

        public static UnityEngine.UI.Text Label(Transform parent, string name, string text, int size,
                                 Color color, TextAnchor anchor = TextAnchor.MiddleLeft,
                                 FontStyle style = FontStyle.Normal, bool mono = false)
        {
            var rt = Rect(name, parent);
            var t = rt.gameObject.AddComponent<UnityEngine.UI.Text>();
            t.font = mono ? MonoFont : UIFont;
            t.fontSize = size;
            t.fontStyle = style;
            t.text = text;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        public static Button TextButton(Transform parent, string name, string label, int fontSize,
                                        Color bg, Color fg, UnityAction onClick, int radius = 6)
        {
            Image img = Panel(parent, name, bg, radius);
            img.raycastTarget = true;
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.9f, 0.9f, 0.9f, 1f);
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(onClick);

            UnityEngine.UI.Text t = Label(img.transform, "Label", label, fontSize, fg, TextAnchor.MiddleCenter);
            Fill((RectTransform)t.transform);
            return btn;
        }

        /// <summary>Vertical scroll view. Returns the content RectTransform (top-anchored).</summary>
        public static (ScrollRect scroll, RectTransform content) ScrollView(Transform parent, string name, Color bg, int radius = 0)
        {
            Image viewportBg = Panel(parent, name, bg, radius);
            var scroll = viewportBg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            RectTransform viewport = Rect("Viewport", viewportBg.transform);
            Fill(viewport, 2f);
            var mask = viewport.gameObject.AddComponent<RectMask2D>();
            var vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0, 0, 0, 0.001f);   // raycastable, invisible

            RectTransform content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 10f);

            scroll.viewport = viewport;
            scroll.content = content;
            return (scroll, content);
        }

        public static InputField Input(Transform parent, string name, string placeholder,
                                       int fontSize, bool multiline, bool mono = false)
        {
            Image bg = Panel(parent, name, FieldBg, 6);
            bg.raycastTarget = true;

            RectTransform textArea = Rect("TextArea", bg.transform);
            Fill(textArea, 8f);
            textArea.gameObject.AddComponent<RectMask2D>();

            UnityEngine.UI.Text ph = Label(textArea, "Placeholder", placeholder, fontSize, TextMuted,
                            multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, FontStyle.Italic, mono);
            Fill((RectTransform)ph.transform);
            ph.verticalOverflow = VerticalWrapMode.Truncate;

            UnityEngine.UI.Text txt = Label(textArea, "Text", "", fontSize, Text,
                             multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, FontStyle.Normal, mono);
            Fill((RectTransform)txt.transform);
            txt.supportRichText = false;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;

            var field = bg.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.onValidateInput = SkipLaptopKey;
            field.textComponent = txt;
            field.placeholder = ph;
            field.caretColor = Accent;
            field.customCaretColor = true;
            field.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.25f);
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            return field;
        }

        /// <summary>The key that closes the laptop shouldn't also type itself.</summary>
        public static char SkipLaptopKey(string text, int index, char ch)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb.backquoteKey.isPressed && !kb.shiftKey.isPressed ? '\0' : ch;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursive(child.gameObject, layer);
        }

        /// <summary>Vertical gradient texture sprite for the wallpaper.</summary>
        public static Sprite Gradient(Color top, Color bottom, int height = 128)
        {
            var tex = new Texture2D(1, height, TextureFormat.RGBA32, false);
            for (int y = 0; y < height; y++)
                tex.SetPixel(0, y, Color.Lerp(bottom, top, (float)y / (height - 1)));
            tex.Apply();
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.HideAndDontSave;
            var s = Sprite.Create(tex, new Rect(0, 0, 1, height), new Vector2(0.5f, 0.5f));
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }
    }
}
