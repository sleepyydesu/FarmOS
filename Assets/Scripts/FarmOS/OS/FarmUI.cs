// FarmOS — colours, fonts and input helpers shared by the laptop apps and the UI
// builders in Assets/Editor. The apps themselves are prefabs in
// Resources/UI/Laptop (FarmOS ▸ UI ▸ Build Laptop Apps).
using UnityEngine;

namespace FarmOS.OS
{
    public static class FarmUI
    {
        // On paper
        public static readonly Color Ink     = Hex("#4A2A14");
        public static readonly Color InkSoft = Hex("#7A5230");
        public static readonly Color Good    = Hex("#2F6B14");
        public static readonly Color Bad     = Hex("#A82A17");
        // On the chalkboard: code, console, terminal
        public static readonly Color Chalk       = Hex("#F6F2E2");
        public static readonly Color ChalkMuted  = Hex("#A9BBAA");
        public static readonly Color ChalkGreen  = Hex("#A9E37C");
        public static readonly Color ChalkBlue   = Hex("#94D8F7");
        public static readonly Color ChalkRed    = Hex("#FFA08C");
        public static readonly Color ChalkYellow = Hex("#FFD96F");

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            return c;
        }

        /// <summary>The key that closes the laptop shouldn't also type itself.</summary>
        public static char SkipLaptopKey(string text, int index, char ch)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb.backquoteKey.isPressed && !kb.shiftKey.isPressed ? '\0' : ch;
        }
    }
}
