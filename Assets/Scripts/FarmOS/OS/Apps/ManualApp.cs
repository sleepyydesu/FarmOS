// FarmOS — the Manual app: chapters on the left, the page on the right.
// Pages cover the game, Python basics and every drone command. Each is a short
// list of blocks, shown by copying the templates in Resources/UI/Laptop/Manual.prefab.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class ManualApp : MonoBehaviour
    {
        [Serializable]
        public class Chapter
        {
            public string page;
            public Button button;
            public Image image;
        }

        public Chapter[] chapters;
        public Sprite chapterSprite, chapterOpenSprite;
        public ScrollRect scroll;
        public RectTransform content;

        [Header("Templates")]
        public ManualBlock heading;
        public ManualBlock subheading, paragraph, note, code, link;
        public int codeSize = 19, smallestCodeSize = 12;

        private string currentPage;

        // ── Page model ──────────────────────────────────────────────────
        private abstract class Block { public string Text; }
        private class H1 : Block { }
        private class H2 : Block { }
        private class P : Block { }
        private class CodeBlock : Block { }
        private class Note : Block { }
        private class LinkRow : Block { public string Label, Target; }

        private void Start()
        {
            foreach (Chapter c in chapters)
            {
                string page = c.page;
                c.button.onClick.AddListener(() => Show(page));
            }
            UnlockManager.Changed += Refresh;   // pages say what's still locked
            Show("home");
        }

        private void OnDestroy() => UnlockManager.Changed -= Refresh;

        private void Refresh()
        {
            float at = scroll.verticalNormalizedPosition;
            Show(currentPage);
            scroll.verticalNormalizedPosition = at;
        }

        public void Show(string page)
        {
            currentPage = page;
            foreach (Chapter c in chapters) c.image.sprite = c.page == page ? chapterOpenSprite : chapterSprite;

            foreach (Transform old in content)
            {
                old.gameObject.SetActive(false);   // out of the layout now; destroyed at the end of the frame
                Destroy(old.gameObject);
            }
            foreach (Block b in GetPage(page))
            {
                ManualBlock template = b switch
                {
                    H1 _ => heading, H2 _ => subheading, Note _ => note, CodeBlock _ => code, LinkRow _ => link, _ => paragraph,
                };
                ManualBlock block = Instantiate(template, content, false);
                block.gameObject.SetActive(true);
                block.text.text = b is LinkRow l ? l.Label : b.Text;
                if (b is LinkRow row) block.button.onClick.AddListener(() => Show(row.Target));
                if (b is CodeBlock) FitCode(block.text);
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            scroll.verticalNormalizedPosition = 1f;
        }

        /// <summary>Code never wraps, so a wide block is drawn smaller to fit the page.</summary>
        private void FitCode(Text t)
        {
            float room = scroll.viewport.rect.width - 90f;
            int widest = t.text.Split('\n').Max(line => line.Length);
            t.fontSize = Mathf.Clamp(Mathf.FloorToInt(room / (Mathf.Max(1, widest) * 0.6f)), smallestCodeSize, codeSize);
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
                case "shortcuts": return PageShortcuts();
                case "power": return PagePower();
                case "farming": return PageFarming();
                case "drone-window": return PageDroneWindow();
                case "defence": return PageDefence();
                default: return PageHome();
            }
        }

        private List<Block> PageHome() => new List<Block>
        {
            new H1 { Text = "Welcome, farmer" },
            new P { Text = "Your laptop can program every smart tool on the farm. Pick a chapter on the left, or start with your first drone flight." },
            new LinkRow { Label = "Your first drone flight", Target = "getting-started" },
            new LinkRow { Label = "Bots, raids and defending the farm", Target = "defence" },
            new Note { Text = "Press ` or Esc any time to go back to the game and watch your drone fly." },
        };

        private List<Block> PageGettingStarted() => new List<Block>
        {
            new H1 { Text = "Getting started" },
            new H2 { Text = "1. Open Code" },
            new P { Text = "Press ` (above Tab) to open your laptop, then click Code at the bottom. On the left are your files; scripts live in the scripts folder. Click hello.py to open it." },
            new H2 { Text = "2. Read the script" },
            new P { Text = "A script is just a list of instructions, run from top to bottom. This one prints a greeting, flies the drone up and forward, then brings it back." },
            new CodeBlock { Text = "print(\"Hello, farm!\")\nmove(\"up\", 2)\nmove(\"forward\", 3)\nmove(\"back\", 3)\nmove(\"down\", 2)" },
            new H2 { Text = "3. Run it" },
            new P { Text = "Press the Run button. It saves your file, sends it to the drone, and everything the script prints appears in the console at the bottom. Press Esc to go back to the game and watch — the drone keeps following the script." },
            new H2 { Text = "4. Break it (really)" },
            new P { Text = "Errors are normal. Try misspelling a direction — the console will tell you the line number and what went wrong. Fixing errors is 90% of programming." },
            new LinkRow { Label = "Next: Python basics", Target = "python-basics" },
            new LinkRow { Label = "Keyboard shortcuts in Code", Target = "shortcuts" },
        };

        private List<Block> PageShortcuts() => new List<Block>
        {
            new H1 { Text = "Code shortcuts" },
            new P { Text = "These work while you are typing in Code. The ones for lines work on every line you have selected." },
            new H2 { Text = "Lines" },
            new CodeBlock { Text =
                "Tab                  indent by 4 spaces\n" +
                "Shift + Tab          unindent\n" +
                "Ctrl + /             comment or uncomment\n" +
                "Alt + Up / Down      move the line up or down\n" +
                "Shift + Alt + Down   copy the line below (or Ctrl + D)\n" +
                "Shift + Alt + Up     copy the line above\n" +
                "Ctrl + Shift + K     delete the line\n" +
                "Ctrl + L             select the line\n" +
                "Ctrl + Enter         new line below" },
            new H2 { Text = "Editing" },
            new CodeBlock { Text =
                "Ctrl + Z             undo\n" +
                "Ctrl + Y             redo (or Ctrl + Shift + Z)\n" +
                "Ctrl + C / X / V     copy, cut, paste\n" +
                "Ctrl + A             select everything\n" +
                "Ctrl + Backspace     delete the word before the caret\n" +
                "Ctrl + Left / Right  jump a word\n" +
                "Home / End           start or end of the line" },
            new P { Text = "Copy or cut with nothing selected takes the whole line." },
            new H2 { Text = "Running" },
            new CodeBlock { Text =
                "F5                   run the script\n" +
                "Shift + F5           stop it\n" +
                "Ctrl + S             save" },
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
            new LinkRow { Label = "Next: Drone commands", Target = "drone-api" },
        };

        // ── Drone reference ──────────────────────────────────────────────────
        // EVERY function is documented, locked or not: knowing what an upgrade
        // will give you is how you decide to unlock it. Locked ones say so.

        /// <summary>One function entry. lockId null = always available.</summary>
        private static void Fn(List<Block> b, string signature, string what, string example = null,
                               string lockId = null, string lockTitle = null)
        {
            bool locked = lockId != null && !UnlockManager.IsUnlocked(lockId);
            b.Add(new H2 { Text = locked ? signature + "   [locked]" : signature });
            b.Add(new P { Text = what });
            if (example != null) b.Add(new CodeBlock { Text = example });
            if (locked) b.Add(new Note { Text = $"Unlock \"{lockTitle}\" in Upgrades to use this." });
        }

        private List<Block> PageDroneApi()
        {
            var b = new List<Block>
            {
                new H1 { Text = "Drone commands" },
                new P { Text = "Everything a drone can do from a script. Functions marked [locked] are part of an upgrade you haven't unlocked yet — calling one stops the script with an error that tells you which upgrade it needs." },
                new H2 { Text = "Quick reference" },
                new CodeBlock { Text =
                    "MOVEMENT   move(dir, steps)   move(x, y, z)   home()\n" +
                    "SENSING    position()  scan()  block()  docked()\n" +
                    "FARMING    crop()  ripe()  harvest()  plant(crop)\n" +
                    "POD        home()  charge()  unload(what, amount)  unload_except(what, keep)\n" +
                    "CARGO      cargo()  count(what)  seeds(crop)\n" +
                    "STATUS     energy()  say(text)  print(...)  sleep(s)" },
                new LinkRow { Label = "The drone pod & the drone window", Target = "drone-window" },
            };

            b.Add(new H1 { Text = "Movement" });
            Fn(b, "move(direction, steps=1)",
               "Fly along one axis: \"forward\", \"back\", \"left\", \"right\", \"up\", \"down\" (or f/b/l/r/u/d). Steps are metres and may be decimals. Costs 1 energy per metre. A single move can't be longer than 50 m, and stops with an error if something is in the way.",
               "move(\"forward\")       # 1 m\nmove(\"up\", 3)         # 3 m\nmove(\"left\", 0.5)", "move_basic", "Basic Movement");
            Fn(b, "move(x, y, z)",
               "Fly along all three axes in one straight line: x = right, y = up, z = forward. A diagonal is shorter than three separate moves, so it costs less energy.",
               "move(2, 1, 4)    # right 2, up 1, forward 4", "move_vector", "Vector Movement");
            Fn(b, "home()",
               "Fly back into the drone's pod: straight to a spot above it, the roof folds open, the drone drops in and the roof closes. Costs energy like any other flight. Stops with an error if another drone is already inside the pod. The first move() from inside the pod opens the roof and climbs out by itself.",
               "home()\ncharge()\nunload()");

            b.Add(new H1 { Text = "Sensing" });
            Fn(b, "position()",
               "Your offset from the pod's seat as a list [x, y, z], in metres.",
               "pos = position()\nprint(\"height:\", pos[1])");
            Fn(b, "block()",
               "What is directly below the drone, as a short name: \"soil\" (tilled), \"wheat\", \"potato\", ... (a crop), \"ground\" (can be tilled), \"water\", \"tree\", \"rock\", \"ore\", \"dock\", \"drone\", the name of a placed block in lower case (e.g. \"chest\", \"sprinkler\"), or \"none\" if there's nothing within 100 m. Free — costs no energy.",
               "below = block()\nif below == \"ground\":\n    say(\"needs tilling\")\nelif below == \"soil\":\n    plant(\"wheat\")");
            Fn(b, "scan()",
               "Distance in metres to whatever is straight below, or -1 if nothing within 100 m. Costs 0.5 energy. Use it for safe landings.",
               "while scan() > 1.5:\n    move(\"down\", 0.5)", "scan", "Ground Scanner");
            Fn(b, "docked()",
               "True while the drone is inside its pod.");

            b.Add(new H1 { Text = "Farming" });
            b.Add(new Note { Text = "Farm tiles are 2 m x 2 m and line up with the world grid, so move 2 to go to the next tile. The drone works on the tile directly beneath it and must be within 5 m of the ground." });
            Fn(b, "crop()",
               "Name of what grows on the tile below: \"wheat\", \"carrot\", ... — \"soil\" for an empty tilled tile, \"none\" if it isn't farmland.",
               null, "harvest", "Harvester Arm");
            Fn(b, "ripe()",
               "True if the crop below is ready to harvest.",
               "if ripe():\n    harvest()", "harvest", "Harvester Arm");
            Fn(b, "harvest()",
               "Picks the ripe crop below into the cargo hold and returns how many items it got (the crop plus a seed or two). Returns 0 if nothing was ripe — not an error, so you can sweep a whole field. Stops with an error if the hold is full. Costs 1 energy.",
               "got = harvest()\nprint(\"picked\", got)", "harvest", "Harvester Arm");
            Fn(b, "plant(crop)",
               "Plants seeds from the cargo hold on the empty tilled tile below. plant() uses whatever seeds come first; plant(\"wheat\") picks wheat seeds (plant(\"potato\") plants a potato, which is its own seed). Returns True if it planted, False if the tile isn't empty soil. Stops with an error if the hold has no matching seeds, so check with seeds() first when you aren't sure. Costs 0.5 energy.",
               "if crop() == \"soil\" and seeds(\"wheat\") > 0:\n    plant(\"wheat\")", "harvest", "Harvester Arm");

            b.Add(new H1 { Text = "Cargo" });
            Fn(b, "cargo()",
               "How many items are in the cargo hold right now (it asks the server, so items you put in by hand count too). The hold has 10 slots.",
               "if cargo() > 50:\n    home()\n    unload()", "harvest", "Harvester Arm");
            b.Add(new H2 { Text = "Naming items" });
            b.Add(new P { Text = "count(), unload() and unload_except() take an item's name, written the way it shows in your backpack, in any case: \"wheat\", \"wheat seeds\", \"tomato\", \"potato\". Two group names work too: \"seeds\" is anything that plants a crop (potatoes included) and \"crops\" is everything else. Give a list to name several at once: [\"wheat\", \"carrot\"]. A name that no item has stops the script with an error, so a typo doesn't quietly unload nothing." });
            Fn(b, "count(what)",
               "How many of one thing are in the cargo hold. count() with nothing in the brackets counts everything, like cargo(). Free.",
               "print(\"wheat aboard:\", count(\"wheat\"))\nif count(\"seeds\") == 0:\n    say(\"out of seeds!\")", "harvest", "Harvester Arm");
            Fn(b, "seeds(crop)",
               "How many seeds for a crop are in the hold: seeds(\"wheat\") counts Wheat Seeds, seeds(\"potato\") counts potatoes. seeds() with nothing in the brackets counts every kind of seed. Use it before plant() so a script that runs out of seeds carries on instead of stopping. Free.",
               "for i in range(5):\n    if crop() == \"soil\" and seeds(\"wheat\") > 0:\n        plant(\"wheat\")\n    move(\"forward\", 2)", "harvest", "Harvester Arm");
            Fn(b, "unload(what, amount)",
               "Only inside the pod. Moves items through the pod's orange port into the chest or storage vault built against it, or into the item pipe joined to it. Both arguments are optional:\n  unload()  everything\n  unload(\"wheat\")  only wheat\n  unload(\"wheat\", 10)  at most 10 wheat\n  unload([\"wheat\", \"carrot\"])  wheat and carrots\n  unload(\"crops\")  everything except seeds\nReturns how many items it moved (into a pipe: how many it sent on their way). Returns 0 if nothing in the hold matches. Stops with an error outside the pod, if nothing is plugged into the port, or if the name isn't an item.",
               "home()\nunload(\"wheat\")      # the wheat goes, the seeds stay for next time", "harvest", "Harvester Arm");
            Fn(b, "unload_except(what, keep)",
               "Only inside the pod. Unloads everything EXCEPT what you name. With a number, it keeps that many of them aboard and unloads the rest:\n  unload_except(\"seeds\")  everything but the seeds\n  unload_except(\"seeds\", 10)  everything, but keep 10 seeds\n  unload_except([\"wheat seeds\", \"potato\"], 8)  keep 8 of those, unload the rest\nReturns how many items it moved.",
               "home()\nunload_except(\"seeds\", 12)   # keep enough to replant the field\ncharge()", "harvest", "Harvester Arm");

            b.Add(new H1 { Text = "Pod" });
            Fn(b, "charge()",
               "Only inside the pod. Fills the battery and waits until it is full, then returns the energy (100). Drones never charge any other way.",
               "if energy() < 40:\n    home()\n    charge()");

            b.Add(new H1 { Text = "Status & output" });
            Fn(b, "energy()",
               "Battery left (0–100). Drones only recharge with charge() inside their pod.");
            Fn(b, "sleep(seconds)",
               "Pause the script (0–60 s per call). Handy while charging or waiting for crops.",
               "while not ripe():\n    sleep(5)");
            Fn(b, "say(text)",
               "Shows a speech bubble above the drone for a few seconds — every player can see it.",
               "say(\"field done!\")", "say", "Speaker Module");
            Fn(b, "print(...)",
               "Writes to the console in Code. Print early, print often — it's how you see what your code is doing.");

            b.Add(new H1 { Text = "Energy costs" });
            b.Add(new CodeBlock { Text =
                "flying     1 per metre\n" +
                "scan()     0.5\n" +
                "harvest()  1\n" +
                "plant()    0.5\n" +
                "everything else is free" });

            b.Add(new H1 { Text = "Python on the drone" });
            b.Add(new P { Text = "Supported: if/elif/else, while, for ... in range(...) or a list, def/return, break/continue/pass, lists and their methods (append, pop, ...), string methods, and print range len str int float abs round min max type. Not supported yet: dictionaries, tuples, classes, import, try/except, lambda, slicing, f-strings, keyword arguments, global." });

            b.Add(new H1 { Text = "Example: tend a 4 x 3 field" });
            b.Add(new CodeBlock { Text =
                "# start above the corner tile, facing along the rows\n" +
                "def tend():\n" +
                "    if ripe():\n" +
                "        harvest()\n" +
                "    if crop() == \"soil\":\n" +
                "        if seeds(\"wheat\") > 0:\n" +
                "            plant(\"wheat\")\n\n" +
                "for row in range(3):\n" +
                "    for i in range(4):\n" +
                "        tend()\n" +
                "        if i < 3:\n" +
                "            move(\"forward\", 2)\n" +
                "    move(\"right\", 2)\n" +
                "    move(\"back\", 6)\n" +
                "home()\n" +
                "unload_except(\"seeds\", 12)   # keep seeds for the next round\n" +
                "charge()" });

            b.Add(new LinkRow { Label = "The drone window & cargo hold", Target = "drone-window" });
            b.Add(new LinkRow { Label = "Farming & irrigation", Target = "farming" });
            b.Add(new LinkRow { Label = "Energy & batteries", Target = "energy" });
            return b;
        }

        private List<Block> PageDroneWindow() => new List<Block>
        {
            new H1 { Text = "The drone pod" },
            new P { Text = "Drones live in a Drone Pod. Place the pod from your hotbar; its orange port turns toward a chest beside it. Then right-click the pod while holding a drone to put the drone in. That pod is now the drone's home. Several drones can call one pod home, but only one fits inside at a time." },
            new P { Text = "Right-click (or F) the pod to open its window: the drone slot (click it to take the drone out — its hold must be empty — or drop a drone from your cursor onto it), the drone's name (click and type to rename), whether a chest is plugged into the port, and below that the drone's read-out and cargo hold. An empty pod can be picked up from its window." },
            new P { Text = "The roof folds back like a convertible's whenever the drone leaves or comes home. A script's first move() opens it and climbs out; home() flies back in. charge() and unload() only work inside." },
            new Note { Text = "Leaving the world doesn't stop a script. A drone that was working when the world was saved carries on from the same spot when you load it. In multiplayer this is only for the host's drones." },
            new H1 { Text = "The drone window" },
            new P { Text = "Press F on a drone out in the field (from up to about 6 m away), or open its pod, to see what it is doing. Hold right-click on a drone to pick it up: it goes into your backpack with everything in its cargo hold, which is how you rescue one that ran flat. Put it back in a pod to use it again." },
            new P { Text = "The window shows:" },
            new CodeBlock { Text =
                "BATTERY    charge, and whether it's in its pod / charging\n" +
                "STATUS     idle, running <file>, finished, or stopped with an error\n" +
                "BELOW      what's under it — the same thing block() sees,\n" +
                "           with crop stage and wet/dry for farmland\n" +
                "POSITION   offset from its pod (what position() returns)\n" +
                "FARM TILE  the 2x2 tile it's over\n" +
                "CARGO      items and slots used" },
            new P { Text = "Battery and status are only shown for your own drones." },
            new H2 { Text = "The cargo hold" },
            new P { Text = "Under the read-out is the drone's cargo hold: 10 slots, and your backpack below it. It works exactly like a chest — click to pick up and place, right-click to split, Shift+click to move a whole stack across. Load seeds in here before running a script that calls plant(); harvest() fills it, and unload() (inside the pod) empties it into the chest on the pod's port." },
            new P { Text = "Press F, Tab or Esc to close. Pods, drones, their names and everything in their holds are saved with the world." },
            new LinkRow { Label = "Every drone command", Target = "drone-api" },
        };

        private List<Block> PageFarming() => new List<Block>
        {
            new H1 { Text = "Farming" },
            new H2 { Text = "By hand" },
            new P { Text = "Hold a Hoe and aim at grass: a soil outline shows where the 2x2 m bed will go (green = OK, red = blocked, too steep or underwater). Click to till — hold the button and sweep to till a whole row. Neighbouring beds join into one field. Right-click soil with the hoe to turn it back into grass." },
            new P { Text = "Hold seeds and click a bare bed to plant. Then water it: click the bed with a Watering Can. Wet soil is dark, and crops ONLY grow while the soil is wet. One watering lasts about two minutes. When the can runs dry, aim it at a pond or the sea and click to refill." },
            new P { Text = "When a crop is ripe its heads turn golden. Press F on it to harvest — you get the crop and some seeds back." },
            new H2 { Text = "Crops" },
            new CodeBlock { Text = "CROP      PLANT WITH       RIPE AFTER (wet soil)   GIVES\nWheat     Wheat Seeds      3 min                   2-4 wheat + seeds\nCarrot    Carrot Seeds     2 min                   1-3 carrots + seeds\nPotato    a Potato         2.5 min                 3-5 potatoes\nTomato    Tomato Seeds     3.5 min                 3-6 tomatoes + seeds" },
            new P { Text = "Potatoes have no seeds: you plant a potato to grow potatoes. They are also what the Potato Cannon shoots, so decide how many to fire and how many to put back in the ground." },
            new H2 { Text = "Irrigation" },
            new P { Text = "Three items. Irrigation Pipe: a glass water pipe that lies on the ground. Irrigation Valve: a pipe piece with an outlet on top. Sprinkler: place it ON TOP of a valve. Water always flows along the line; the valve feeds the sprinkler sitting on it. Press F on a valve to switch that sprinkler on or off (red knob along the pipe = on, across = off). Feed the line from a water tank: run Fluid Vacuum Pipe from the tank's Fluid Port (or a pump) and join irrigation pipe onto the end of it, or point irrigation pipe straight into the port. Where it meets vacuum pipe or a port it bends up to meet it." },
            new CodeBlock { Text = "                       [S]            [S]        <- sprinklers on top\n[Tank][Port]-----= = [Valve] = = = = [Valve] = =\n         vacuum   irrigation pipe along the seams between beds" },
            new P { Text = "How often: a sprinkler with water sprays every 3 seconds and keeps the tilled tiles within about 3 m (up to 12 tiles where four beds meet) fully wet. Each spray uses 0.5 L, plus 1 L for each tile it tops up, so a running sprinkler keeps drawing from the line and you can see the water moving in the pipe. Close its valve (F) to stop it." },
            new P { Text = "Irrigation pipe and Fluid Vacuum Pipe join into one line, but sprinklers only work on an Irrigation Valve. You can walk over irrigation pipe and till right up to it." },
            new H2 { Text = "Laying pipe" },
            new P { Text = "Every fluid pipe (vacuum and irrigation) runs along ONE axis. Press R to switch between X, Z and vertical — the ghost shows the pipe exactly where and how it will sit. Click once for one piece — placed next to an existing pipe, it turns itself to join it. Click and drag to lay a straight line — the pieces turn to run along it. Pipes only join end-to-end, or where one pipe's end points into another's side (corners and T-junctions), so two runs laid side by side stay separate." },
            new H2 { Text = "With a drone" },
            new P { Text = "Unlock the Harvester Arm in Upgrades. Farm tiles are 2 m wide, so a drone moves 2 to reach the next tile. Right-click the drone to load seeds into its cargo hold." },
            new CodeBlock { Text = "# harvest and replant a row of 5 tiles, then come back and unload\nfor i in range(5):\n    if ripe():\n        harvest()\n    if crop() == \"soil\":\n        plant(\"wheat\")\n    move(\"forward\", 2)\nmove(\"back\", 10)\nhome()\nunload()" },
            new LinkRow { Label = "Every drone command", Target = "drone-api" },
            new LinkRow { Label = "The drone window & cargo hold", Target = "drone-window" },
        };

        private List<Block> PageDefence() => new List<Block>
        {
            new H1 { Text = "Bots & raids" },
            new P { Text = "Every third night, if at least four beds near you are planted, bots pick up your farm and come for it at sunset. You get a warning shortly before. They all walk in from one side, and a bigger farm draws more of them." },
            new P { Text = "Bots go for the crops and rip them out bed by bed. If one sees you, hears you right behind it, or gets hit, a few of them turn on you while the rest keep raiding. They find their way around trees, water and walls, and smash through a wall only when going around takes longer: leave a gap and they will use it, which is a good place for a saw. At zero health you're knocked out and wake up at the spawn point with everything you were carrying." },
            new P { Text = "There are two kinds. The orange RAIDERS eat the crops; up close they lunge at you, hop back and come again, so step aside when one winds up. The tall purple SHOOTERS leave the crops alone and snipe you from far away. They aim at where you are going to be, so running in a straight line gets you hit: change direction when the gun comes up and starts to glow, or put a tree or a wall between you. A headshot spoils their shot. Badly damaged bots run for cover and repair themselves once, so finish them off." },
            new H1 { Text = "Fighting back" },
            new H2 { Text = "Wood Axe" },
            new P { Text = "Click to swing, hold to keep swinging. Three hits wreck a bot and each one knocks it back. It also chops wood: ten swings for a tree and five for its stump, which nothing else in your hands can clear. That gets the job done, but for a lot of wood you want a sawblade." },
            new H2 { Text = "Potato Cannon" },
            new P { Text = "Shoots the potatoes in your backpack, one per shot. A potato that lands on an empty tilled bed is planted there, so you can sow a field from a distance. A body shot does 20 damage, a HEADSHOT does double. A bot has 100 health: three to the head or five to the body. Shooters have 70. Potatoes drop a little over distance, so aim slightly high at far bots. Or hold right-click to look down the sights: it zooms in and allows for the drop, so the potato lands on the crosshair. The crosshair turns gold for a headshot and red for a kill." },
            new H2 { Text = "Sawblade" },
            new P { Text = "Goes on a Bearing. Wire an Engine to the bearing with the Connector and it spins up, cutting any bot that touches it. An engine with no driver seat wired runs by itself, which is what you want for a defence. Its own small tank runs dry in about half a minute: wire a Fluid Tank of diesel to it, or pour a Fuel Canister into the engine. It also holds 20 spare canisters: press F on it, then Fuel cans. An Electric Engine does the same job on cells. The blade is solid, so things bump into it, but it goes straight through the trees it cuts." },
            new H2 { Text = "Switches & buttons" },
            new P { Text = "Wire a Switch or a Button to an engine and the engine only runs while it is on. Press F on it to work it by hand (hold F on a button). Wire it to a Driver Seat as well and, sitting in the seat, your hotbar turns into the seat's controls: keys 1 to 0, in the order you wired them. A switch flips on each press; a button is on while you hold its key. That is how a saw on a car gets its own on/off key." },
            new CodeBlock { Text = "[Seat]--(wire)--[Switch]--(wire)--[Engine]--(wire)--[Bearing][Sawblade]\n\nkey 1 = saw on / off" },
            new H2 { Text = "Fuel" },
            new P { Text = "A Fuel Canister holds 20 L of diesel. Hold it and click a Fluid Tank (any block of it) or an Engine to pour it in. A tank holds one fluid at a time, so it has to be empty or already hold diesel." },
            new H2 { Text = "Engine & suspension settings" },
            new P { Text = "Press F on an engine or a suspension and drag the slider: engine power from OFF to MAX, suspension stiffness from 1 (soft) to MAX (stiff, 5 is the default). The engine window also shows its own fuel and whether it is waiting for a switch." },
            new CodeBlock { Text = "[Fluid Tank]--[Engine]--(wire)--[Bearing][Sawblade]   always on\n\n[Driver Seat]--[Engine]--(wire)--[Bearing][Sawblade]  spins with W / S" },
            new P { Text = "On the front of a car it fells trees: drive into one and it comes down in about a second, stump and all, and the log doesn't block you. The wood goes to the nearest player. The blade doesn't hurt players or blocks. It is a big one, as wide as two blocks and a bit, so give it room." },
            new LinkRow { Label = "Farming: growing potatoes", Target = "farming" },
        };

        private List<Block> PagePower() => new List<Block>
        {
            new H1 { Text = "Power" },
            new P { Text = "Vacuum pumps, drone pods and laptop chargers need power. At the middle of it all is the BATTERY: wire your power sources to it with the Connector tool, then wire the machines to it. Machines can also be wired to each other, one after the next. Like every wire, power wires only work between parts of the same build. If the build comes apart, the wires between the two pieces come out." },
            new H2 { Text = "Making power" },
            new P { Text = "SOLAR PANEL: up to 20 W at noon, less in the morning and evening, nothing at night. WIND TURBINE: up to 16 W, day and night, but the wind comes and goes. It is 6 blocks tall, so leave 5 free blocks above its base. DIESEL GENERATOR: 60 W whenever you want it. Pour a Fuel Canister in or wire a Fluid Tank to it. Press F on it to switch it off. All three can only be wired to a Battery." },
            new H2 { Text = "Using power" },
            new P { Text = "A pump needs 10 W, a drone pod 30 W while it charges a drone, a laptop charger 10 W for each laptop near it. A machine with nothing to do needs none. When there isn't enough for everyone, all the machines slow down by the same amount. Press F on any of them: the green arrow up is the power the network can make, the orange arrow down is what its machines need. Point at any picture in a window to see what it means." },
            new H2 { Text = "Battery" },
            new P { Text = "Machines get their power first. Everything they leave over charges the cells in the Battery. When the sources can't keep up, the charged cells make up the rest. That is how a farm on solar panels gets through the night." },
            new P { Text = "Press F to open it. Put Empty Cells in the slot on the left (or shift-click them). The five bars all charge at the same time, two cells for every box that lights up. A cell stays in the slot on the left until it is full; then it turns into a Charged Cell in the slot under its bar. The Battery holds 100 cells in all, so the slot on the left has less room the more cells are charged." },
            new P { Text = "Charged Cells are items: take them out and carry the power wherever you need it. If you pick the Battery up, its cells go into your inventory. What doesn't fit falls on the ground: walk over it to pick it up. If a bot smashes the Battery, everything in it falls out." },
            new H2 { Text = "Electric Engine" },
            new P { Text = "Works like the diesel engine: seat, bearings, switches and power levels are the same. It holds 20 cells, about a minute each at full throttle. Press F, then Cells, to put Charged Cells in and take the empty ones out. A cell turns empty as soon as the engine opens it; the engine keeps its energy and uses it up. Or wire it to a Battery in the same build and it uses that first." },
            new H2 { Text = "Laptop Charger" },
            new P { Text = "Stand within 5 m of one that has power and your laptop charges by itself." },
            new CodeBlock { Text = "[Solar Panel]--(wire)--[Battery]--(wire)--[Drone Pod]\n[Wind Turbine]--(wire)----^   |\n                              +--(wire)--[Pump]--(wire)--[Laptop Charger]" },
            new LinkRow { Label = "Energy & batteries of a drone", Target = "energy" },
            new LinkRow { Label = "Back to the manual home", Target = "home" },
        };

        private List<Block> PageEnergy()
        {
            string tip = "Code shows your drone's energy at the bottom.";
            if (UnlockManager.IsUnlocked("move_vector"))
                tip += " Diagonal moves with move(x, y, z) cover more ground per unit of energy than axis-by-axis flying.";

            return new List<Block>
            {
                new H1 { Text = "Energy & batteries" },
                new P { Text = "Every drone action draws from its battery: flying costs energy per meter, scanning costs a little per scan. If a command needs more energy than you have, the script stops with an error." },
                new P { Text = "Drones do NOT recharge on their own — not even while idle. A drone charges only inside its Drone Pod, and only when its script calls charge(). The pad in the pod glows green while it charges. docked() tells your script whether it's inside." },
                new P { Text = "The pod itself needs power: 30 W while a drone charges, nothing when idle. Wire it to a Battery. If the power goes out, charge() waits for it to come back." },
                new LinkRow { Label = "Power: panels, generators and batteries", Target = "power" },
                new H2 { Text = "A safe work loop" },
                new CodeBlock { Text = "# work until low, then go home and refill\nwhile energy() > 30:\n    move(\"forward\", 2)\n    move(\"back\", 2)\n\nhome()      # back into the pod\ncharge()    # waits until full\nprint(\"fully charged!\", energy())" },
                new Note { Text = tip },
                new LinkRow { Label = "Back to the manual home", Target = "home" },
            };
        }
    }
}
