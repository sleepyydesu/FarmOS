// FarmOS — FarmNet browser: the in-game manual.
// A tiny fake browser with pages covering the game, Python basics and the
// drone API. Pages are simple block lists rendered into a scroll view.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class BrowserApp : MonoBehaviour
    {
        private static BrowserApp instance;

        public static void Open(FarmDesktop desktop)
        {
            if (instance != null) { instance.window.Restore(); return; }
            FarmWindow win = desktop.CreateWindow("NET", "FarmNet Browser", new Vector2(940f, 660f));
            instance = win.Content.gameObject.AddComponent<BrowserApp>();
            instance.window = win;
            win.Closed += () => instance = null;
            instance.Build();
        }

        private FarmWindow window;
        private RectTransform pageContent;
        private ScrollRect pageScroll;
        private Text addressText;
        private readonly Stack<string> history = new Stack<string>();
        private string currentPage;

        // ── Page model ──────────────────────────────────────────────────
        private abstract class Block { }
        private class H1 : Block { public string Text; }
        private class H2 : Block { public string Text; }
        private class P : Block { public string Text; }
        private class CodeBlock : Block { public string Text; }
        private class LinkRow : Block { public string Label, Target; }
        private class Note : Block { public string Text; }
        private class LockedRow : Block { public string Title; }

        // ── Build ───────────────────────────────────────────────────────
        private void Build()
        {
            Transform c = window.Content;

            RectTransform bar = FarmUI.Rect("NavBar", c);
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.offsetMin = new Vector2(0f, -36f);
            bar.offsetMax = Vector2.zero;

            Button back = FarmUI.TextButton(bar, "Back", "◄", 14, new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, GoBack, 6);
            FarmUI.Place((RectTransform)back.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(36f, 28f));
            Button home = FarmUI.TextButton(bar, "Home", "Home", 13, new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, () => Navigate("home"), 6);
            FarmUI.Place((RectTransform)home.transform, new Vector2(0f, 0.5f), new Vector2(42f, 0f), new Vector2(62f, 28f));

            Image addr = FarmUI.Panel(bar, "Address", FarmUI.FieldBg, 6);
            var addrRt = (RectTransform)addr.transform;
            addrRt.anchorMin = new Vector2(0f, 0.5f);
            addrRt.anchorMax = new Vector2(1f, 0.5f);
            addrRt.pivot = new Vector2(0.5f, 0.5f);
            addrRt.offsetMin = new Vector2(112f, -14f);
            addrRt.offsetMax = new Vector2(0f, 14f);
            addressText = FarmUI.Label(addr.transform, "Url", "farmnet://home", 13, FarmUI.TextMuted,
                                       TextAnchor.MiddleLeft, FontStyle.Normal, mono: true);
            FarmUI.Fill((RectTransform)addressText.transform, 8f);

            (pageScroll, pageContent) = FarmUI.ScrollView(c, "Page", FarmUI.PanelBg, 8);
            var pageRt = (RectTransform)pageScroll.transform;
            pageRt.anchorMin = Vector2.zero;
            pageRt.anchorMax = Vector2.one;
            pageRt.offsetMin = Vector2.zero;
            pageRt.offsetMax = new Vector2(0f, -42f);

            // pages describe only what's unlocked — refresh when that changes
            UnlockManager.Changed += OnUnlocksChanged;
            window.Closed += () => UnlockManager.Changed -= OnUnlocksChanged;

            Navigate("home");
        }

        private void OnUnlocksChanged()
        {
            if (this != null && currentPage != null) Render(currentPage);
        }

        private void GoBack()
        {
            if (history.Count == 0) return;
            string prev = history.Pop();
            Render(prev);
        }

        private void Navigate(string page)
        {
            if (currentPage != null && currentPage != page) history.Push(currentPage);
            Render(page);
        }

        // ── Rendering ───────────────────────────────────────────────────
        private void Render(string page)
        {
            currentPage = page;
            addressText.text = "farmnet://" + page;

            foreach (Transform child in pageContent) Destroy(child.gameObject);

            float y = -18f;
            foreach (Block b in GetPage(page))
            {
                switch (b)
                {
                    case H1 h:
                        AddText(h.Text, 26, FarmUI.Text, FontStyle.Bold, ref y, 34f);
                        AddRule(ref y);
                        break;
                    case H2 h:
                        y -= 10f;
                        AddText(h.Text, 18, FarmUI.Accent, FontStyle.Bold, ref y, 26f);
                        break;
                    case P p:
                        AddPara(p.Text, FarmUI.Text, ref y);
                        break;
                    case Note n:
                        AddPara("TIP:  " + n.Text, FarmUI.Amber, ref y);
                        break;
                    case CodeBlock code:
                        AddCode(code.Text, ref y);
                        break;
                    case LinkRow link:
                        AddLink(link, ref y);
                        break;
                    case LockedRow locked:
                        AddLockedRow(locked, ref y);
                        break;
                }
            }
            pageContent.sizeDelta = new Vector2(0f, -y + 24f);
            pageScroll.verticalNormalizedPosition = 1f;
        }

        private void AddText(string text, int size, Color col, FontStyle style, ref float y, float height)
        {
            Text t = FarmUI.Label(pageContent, "T", text, size, col, TextAnchor.UpperLeft, style);
            var rt = (RectTransform)t.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - height);
            rt.offsetMax = new Vector2(-28f, y);
            y -= height + 4f;
        }

        private void AddRule(ref float y)
        {
            Image line = FarmUI.Panel(pageContent, "Rule", FarmUI.Border);
            var rt = (RectTransform)line.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - 1f);
            rt.offsetMax = new Vector2(-28f, y);
            line.raycastTarget = false;
            y -= 14f;
        }

        private void AddPara(string text, Color col, ref float y)
        {
            Text t = FarmUI.Label(pageContent, "P", text, 15, col, TextAnchor.UpperLeft);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var rt = (RectTransform)t.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - 10f);
            rt.offsetMax = new Vector2(-28f, y);

            // measure wrapped height
            var gen = new TextGenerator();
            var settings = t.GetGenerationSettings(new Vector2(830f, 0f));
            float h = gen.GetPreferredHeight(text, settings) / t.pixelsPerUnit + 6f;
            rt.offsetMin = new Vector2(28f, y - h);
            y -= h + 10f;
        }

        private void AddCode(string code, ref float y)
        {
            int lines = code.Split('\n').Length;
            float h = lines * 20f + 20f;

            Image box = FarmUI.Panel(pageContent, "Code", FarmUI.FieldBg, 8);
            var rt = (RectTransform)box.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - h);
            rt.offsetMax = new Vector2(-28f, y);
            box.raycastTarget = false;

            Text t = FarmUI.Label(box.transform, "T", code, 14, FarmUI.Hex("#A5D6A7"),
                                  TextAnchor.UpperLeft, FontStyle.Normal, mono: true);
            FarmUI.Fill((RectTransform)t.transform, 10f);
            y -= h + 12f;
        }

        private void AddLink(LinkRow link, ref float y)
        {
            Button b = FarmUI.TextButton(pageContent, "Link", "", 15,
                new Color(1f, 1f, 1f, 0.04f), FarmUI.Blue, () => Navigate(link.Target), 8);
            var rt = (RectTransform)b.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - 40f);
            rt.offsetMax = new Vector2(-28f, y);

            Text arrow = FarmUI.Label(b.transform, "A", "»", 16, FarmUI.Blue, TextAnchor.MiddleCenter, FontStyle.Bold);
            FarmUI.Place((RectTransform)arrow.transform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(24f, 22f));
            Text label = FarmUI.Label(b.transform, "L", link.Label, 15, FarmUI.Blue);
            FarmUI.Place((RectTransform)label.transform, new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(700f, 22f));
            y -= 46f;
        }

        private void AddLockedRow(LockedRow row, ref float y)
        {
            Image box = FarmUI.Panel(pageContent, "Locked", new Color(1f, 1f, 1f, 0.03f), 8);
            var rt = (RectTransform)box.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(28f, y - 40f);
            rt.offsetMax = new Vector2(-28f, y);
            box.raycastTarget = false;

            Text t = FarmUI.Label(box.transform, "T",
                $"[LOCKED]  {row.Title} — module not installed. Unlock it in the Upgrades app to read its documentation.",
                14, FarmUI.TextMuted, TextAnchor.MiddleLeft, FontStyle.Italic);
            FarmUI.Fill((RectTransform)t.transform, 10f);
            y -= 46f;
        }

        // ── Content ─────────────────────────────────────────────────────
        private List<Block> GetPage(string page)
        {
            switch (page)
            {
                case "getting-started": return PageGettingStarted();
                case "python-basics": return PagePythonBasics();
                case "drone-api": return PageDroneApi();
                case "energy": return PageEnergy();
                default: return PageHome();
            }
        }

        private List<Block> PageHome() => new List<Block>
        {
            new H1 { Text = "FarmNet — Field Manual" },
            new P { Text = "Welcome, farmer. Your laptop can program every smart tool on the farm. Start with the guides below." },
            new LinkRow { Label = "Getting started — your first drone flight", Target = "getting-started" },
            new LinkRow { Label = "Python basics — variables, loops and functions", Target = "python-basics" },
            new LinkRow { Label = "Drone API reference", Target = "drone-api" },
            new LinkRow { Label = "Energy & batteries", Target = "energy" },
            new Note { Text = "Press Tab any time to put the laptop away and watch your drone fly." },
        };

        private List<Block> PageGettingStarted() => new List<Block>
        {
            new H1 { Text = "Getting started" },
            new H2 { Text = "1. Open FarmIDE" },
            new P { Text = "Open the FarmIDE app from the desktop or the FarmOS menu. On the left is your file tree — scripts live in the /scripts folder. Click hello.py to open it." },
            new H2 { Text = "2. Read the script" },
            new P { Text = "A script is just a list of instructions, run from top to bottom. This one prints a greeting, flies the drone up and forward, then brings it back." },
            new CodeBlock { Text = "print(\"Hello, farm!\")\nmove(\"up\", 2)\nmove(\"forward\", 3)\nmove(\"back\", 3)\nmove(\"down\", 2)" },
            new H2 { Text = "3. Run it" },
            new P { Text = "Press the Run button. The IDE saves your file, sends it to the drone, and everything the script prints appears in the console at the bottom. Press Tab to close the laptop and watch — the drone keeps following the script." },
            new H2 { Text = "4. Break it (really)" },
            new P { Text = "Errors are normal. Try misspelling a direction — the console will tell you the line number and what went wrong. Fixing errors is 90% of programming." },
            new LinkRow { Label = "Next: Python basics", Target = "python-basics" },
        };

        private List<Block> PagePythonBasics() => new List<Block>
        {
            new H1 { Text = "Python basics" },
            new H2 { Text = "Variables" },
            new P { Text = "A variable is a named box that stores a value. Make one with =. Numbers, text (strings), True/False and lists all fit." },
            new CodeBlock { Text = "height = 3\nname = \"Sprout\"\nmove(\"up\", height)\nprint(name, \"is flying at\", height)" },
            new H2 { Text = "Loops" },
            new P { Text = "for repeats code a set number of times. range(4) counts 0, 1, 2, 3. Everything indented under the for line is repeated." },
            new CodeBlock { Text = "for i in range(4):\n    move(\"forward\", 2)\n    print(\"step\", i)" },
            new P { Text = "while repeats as long as a condition stays true:" },
            new CodeBlock { Text = "while energy() > 20:\n    move(\"forward\", 1)\nprint(\"low battery, stopping\")" },
            new H2 { Text = "If / else" },
            new P { Text = "Make decisions with if. The drone below only climbs when it is low on altitude:" },
            new CodeBlock { Text = "pos = position()\nif pos[1] < 2:\n    move(\"up\", 2)\nelse:\n    print(\"high enough\")" },
            new H2 { Text = "Lists" },
            new P { Text = "A list holds many values in order. Loop over it directly:" },
            new CodeBlock { Text = "sides = [\"forward\", \"right\", \"back\", \"left\"]\nfor d in sides:\n    move(d, 4)" },
            new H2 { Text = "Functions" },
            new P { Text = "def bundles steps under one name so you can reuse them:" },
            new CodeBlock { Text = "def zigzag():\n    move(\"forward\", 2)\n    move(\"right\", 2)\n\nfor i in range(3):\n    zigzag()" },
            new LinkRow { Label = "Next: Drone API reference", Target = "drone-api" },
        };

        private List<Block> PageDroneApi()
        {
            var b = new List<Block>
            {
                new H1 { Text = "Drone API" },
                new P { Text = "These functions control your drones. This manual only documents modules your drones actually have — locked modules appear here once you unlock them in the Upgrades app." },
            };

            if (UnlockManager.IsUnlocked("move_basic"))
            {
                b.Add(new H2 { Text = "move(direction, steps=1)" });
                b.Add(new P { Text = "Fly in one direction: \"forward\", \"back\", \"left\", \"right\", \"up\", \"down\". Steps default to 1 meter. Costs energy per meter." });
                b.Add(new CodeBlock { Text = "move(\"forward\")      # one meter\nmove(\"up\", 3)        # three meters" });
            }
            else b.Add(new LockedRow { Title = "Basic Movement" });

            if (UnlockManager.IsUnlocked("move_vector"))
            {
                b.Add(new H2 { Text = "move(x, y, z)" });
                b.Add(new P { Text = "Fly along all three axes at once. x = right, y = up, z = forward. Diagonal flight is shorter than three separate moves, so it saves energy." });
                b.Add(new CodeBlock { Text = "move(2, 1, 4)   # right 2, up 1, forward 4 in one line" });
            }
            else b.Add(new LockedRow { Title = "Vector Movement" });

            b.Add(new H2 { Text = "position()" });
            b.Add(new P { Text = "Returns your [x, y, z] offset from the take-off point, as a list." });
            b.Add(new CodeBlock { Text = "pos = position()\nprint(\"height:\", pos[1])" });
            b.Add(new H2 { Text = "energy()" });
            b.Add(new P { Text = "Returns the battery charge left (0–100). The drone slowly recharges while idle." });
            b.Add(new H2 { Text = "sleep(seconds)" });
            b.Add(new P { Text = "Pause the script. Handy for waiting on a recharge." });

            if (UnlockManager.IsUnlocked("scan"))
            {
                b.Add(new H2 { Text = "scan()" });
                b.Add(new P { Text = "Distance to whatever is straight below the drone, or -1 if nothing is found. Costs a little energy." });
            }
            else b.Add(new LockedRow { Title = "Ground Scanner" });

            if (UnlockManager.IsUnlocked("say"))
            {
                b.Add(new H2 { Text = "say(text)" });
                b.Add(new P { Text = "Shows a message above the drone in the world — every player can see it." });
            }
            else b.Add(new LockedRow { Title = "Speaker Module" });

            b.Add(new H2 { Text = "home()" });
            b.Add(new P { Text = "Fly straight back to the take-off point (energy cost applies)." });
            b.Add(new H2 { Text = "docked()" });
            b.Add(new P { Text = "True while the drone is on (or hovering just above) a charging dock." });
            b.Add(new H2 { Text = "print(...)" });
            b.Add(new P { Text = "Writes to the IDE console. Print early, print often — it's how you see what your code is doing." });
            b.Add(new LinkRow { Label = "Energy & batteries", Target = "energy" });
            return b;
        }

        private List<Block> PageEnergy()
        {
            string tip = "The taskbar shows your drone's battery at all times.";
            if (UnlockManager.IsUnlocked("move_vector"))
                tip += " Diagonal moves with move(x, y, z) cover more ground per unit of energy than axis-by-axis flying.";

            return new List<Block>
            {
                new H1 { Text = "Energy & batteries" },
                new P { Text = "Every drone action draws from its battery: flying costs energy per meter, scanning costs a little per scan. If a command needs more energy than you have, the script stops with an error." },
                new P { Text = "Drones do NOT recharge on their own. Place a Charging Dock from your hotbar and land the drone on it (or hover just above) — the pad glows green while charging. docked() tells your script whether it's on a pad." },
                new H2 { Text = "A safe work loop" },
                new CodeBlock { Text = "# work until low, then go home to the dock and refill\nwhile energy() > 30:\n    move(\"forward\", 2)\n    move(\"back\", 2)\n\nhome()                    # fly back over the dock\nwhile energy() < 95:\n    sleep(2)\nprint(\"fully charged!\", docked())" },
                new Note { Text = tip },
                new LinkRow { Label = "Back to the manual home", Target = "home" },
            };
        }
    }
}
