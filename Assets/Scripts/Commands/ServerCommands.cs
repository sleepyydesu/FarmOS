// Scripts/Commands/ServerCommands.cs
//
// Every command the laptop Terminal and the server console understand. Runs on
// the server only; CommandContext says who asked and where the output goes.
//
// Adding a command: one Add(...) call in the static constructor. Name, usage,
// a one-line description, whether it needs cheats, and the body.
//
// Permission, checked in Run before the body:
//   • Public commands (help, list, whoami) — anyone.
//   • Everything else — operators only (the host, players made op, the console).
//   • NeedsCheats commands — also need cheats on in this world (the console is exempt).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FishNet.Connection;
using UnityEngine;

public static class ServerCommands
{
    public sealed class Command
    {
        public string Name;
        public string[] Aliases = Array.Empty<string>();
        public string Usage;
        public string Description;
        public bool NeedsCheats;
        public bool Public;
        public Action<CommandContext, string[]> Body;
    }

    private static readonly List<Command> commands = new();
    public static IReadOnlyList<Command> All => commands;

    private const int MaxBotsPerCommand = 50;

    static ServerCommands()
    {
        // ── Info ──────────────────────────────────────────────────────────────
        Add("help", "help [command]", "List the commands, or explain one.", false, Help, isPublic: true, "?");
        Add("list", "list", "Who is online, and who is op.", false, List, isPublic: true, "players");
        Add("whoami", "whoami", "Your name, and whether you can run commands.", false, WhoAmI, isPublic: true);
        Add("seed", "seed", "The world seed.", false, (c, a) =>
            c.Reply($"Seed: {(WorldGenerator.Instance != null ? WorldGenerator.Instance.ActiveSeed : 0)}"));
        Add("pos", "pos [player]", "Where you (or a player) are, for tp.", false, Pos);

        // ── Admin ─────────────────────────────────────────────────────────────
        Add("op", "op <player>", "Let a player use the Terminal.", false, Op);
        Add("deop", "deop <player>", "Take operator away from a player.", false, Deop);
        Add("ops", "ops", "The operator list.", false, (c, a) =>
            c.Reply(GameRules.Ops.Count == 0 ? "No operators besides the host." : "Operators: " + string.Join(", ", GameRules.Ops.OrderBy(n => n))));
        Add("cheats", "cheats [on|off]", "Turn cheats on or off for this world (host or server console only).", false, Cheats);
        Add("save", "save", "Save the world now (host only).", false, Save);

        // ── World ─────────────────────────────────────────────────────────────
        Add("time", "time [set|add] <day|noon|sunset|night|midnight|sunrise|HH:MM|hours>",
            "Show or change the time of day. time day, time 14:30, time set 6, time add 2.", true, Time);
        Add("gamerule", "gamerule [rule] [value]", "List the game rules, show one, or change one.", true, GameRule);
        Add("spawn", "spawn bot|shooter [count] [player]", "Spawn raiders or shooter bots in front of you (or a player).", true, Spawn);
        Add("kill", "kill bots | kill <player>", "Remove every bot, or knock out a player.", true, Kill);
        Add("raid", "raid [bots] | raid stop", "Start a raid on the nearest farm now, or end the current one.", true, Raid);
        Add("say", "say <message>", "Show a message on everyone's screen.", false, Say);

        // ── Players ───────────────────────────────────────────────────────────
        Add("give", "give [player] <item> [amount]", "Give items. Names as in the backpack: give wheat seeds 20.", true, Give);
        Add("tp", "tp <x> <y> <z> | tp <player> | tp <player> <player|x y z>",
            "Teleport. ~ means \"where they are now\": tp ~ ~10 ~.", true, Tp, false, "teleport");
        Add("heal", "heal [player]", "Full health.", true, Heal);
        Add("gamemode", "gamemode <survival|creative> [player]", "Switch game mode.", true, GameMode, false, "gm");
        Add("unlock", "unlock all", "Unlock every drone function on your laptop.", true, Unlock);
        Add("charge", "charge", "Fill your laptop battery.", true, (c, a) =>
        {
            if (c.IsConsole) { c.Error("The server has no laptop."); return; }
            c.Manager.TargetCharge(c.Conn);
            c.Ok("Laptop battery full.");
        });
    }

    private static void Add(string name, string usage, string description, bool cheats,
                            Action<CommandContext, string[]> body, bool isPublic = false, params string[] aliases)
        => commands.Add(new Command
        {
            Name = name, Usage = usage, Description = description, NeedsCheats = cheats,
            Public = isPublic, Body = body, Aliases = aliases ?? Array.Empty<string>(),
        });

    public static Command Find(string name)
    {
        foreach (Command c in commands)
            if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) ||
                c.Aliases.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)))
                return c;
        return null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Running
    // ══════════════════════════════════════════════════════════════════════════

    public static void Run(CommandContext ctx, string line)
    {
        line = line.Trim();
        if (line.StartsWith("/")) line = line.Substring(1);
        string[] parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        Command cmd = Find(parts[0]);
        if (cmd == null)
        {
            ctx.Error($"Unknown command \"{parts[0]}\". Type help to see the commands.");
            return;
        }
        if (!cmd.Public && !ctx.IsOp)
        {
            ctx.Error("You need to be an operator to run commands.");
            ctx.Muted($"Ask the host to type: op {ctx.Name}");
            return;
        }
        if (cmd.NeedsCheats && !GameRules.AllowCheats && !ctx.IsConsole)
        {
            ctx.Error("Cheats are off in this world.");
            ctx.Muted("The host can turn them on with: cheats on");
            return;
        }

        string[] args = parts.Skip(1).ToArray();
        try { cmd.Body(ctx, args); }
        catch (Exception e)
        {
            ctx.Error($"{cmd.Name} failed: {e.Message}");
            Debug.LogException(e);
        }
    }

    private static void Usage(CommandContext c, string name) => c.Error("Usage: " + Find(name).Usage);

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>The player a command acts on: the named one, or the caller.</summary>
    private static bool Target(CommandContext c, string name, out NetworkConnection conn, out PlayerHealth player)
    {
        player = null;
        conn = null;
        if (!string.IsNullOrEmpty(name))
        {
            conn = c.Manager.FindPlayer(name);
            if (conn == null) { c.Error($"No player called \"{name}\" is online. Type list to see who is."); return false; }
        }
        else if (c.IsConsole)
        {
            c.Error("The server console has to name a player.");
            return false;
        }
        else conn = c.Conn;

        player = CombatLayers.PlayerComponent<PlayerHealth>(conn);
        if (player == null) { c.Error($"{c.Manager.NameOf(conn)} hasn't spawned yet."); return false; }
        return true;
    }

    private static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    private static bool Float(string s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);

    private static string Clock(float t01)
    {
        int minutes = Mathf.RoundToInt(Mathf.Repeat(t01, 1f) * 24f * 60f) % (24 * 60);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private static string Vec(Vector3 v) => $"{v.x:0.#} {v.y:0.#} {v.z:0.#}";

    // ══════════════════════════════════════════════════════════════════════════
    //  Commands
    // ══════════════════════════════════════════════════════════════════════════

    private static void Help(CommandContext c, string[] a)
    {
        if (a.Length > 0)
        {
            Command one = Find(a[0]);
            if (one == null) { c.Error($"There's no command called \"{a[0]}\"."); return; }
            c.Reply(one.Usage);
            c.Muted(one.Description + (one.NeedsCheats ? "  (needs cheats)" : ""));
            if (one.Aliases.Length > 0) c.Muted("Also: " + string.Join(", ", one.Aliases));
            if (one.Name == "gamerule")
                foreach (RuleDef d in GameRules.All) c.Muted($"  {d.Name} — {d.Description}");
            return;
        }

        bool op = c.IsOp;
        c.Reply(op ? "Commands (type help <command> for more):" : "You can run these:");
        foreach (Command cmd in commands)
        {
            if (!op && !cmd.Public) continue;
            c.Reply($"  {cmd.Name,-9} {cmd.Description}");
        }
        if (!op) c.Muted($"Everything else needs operator. Ask the host to type: op {c.Name}");
        else if (!GameRules.AllowCheats && !c.IsConsole) c.Muted("Cheats are off: time, gamerule, spawn, give, tp, … won't run.");
    }

    private static void List(CommandContext c, string[] a)
    {
        var lines = new List<string>();
        foreach (var kv in c.Manager.Players)
        {
            string tag = c.Manager.IsHost(kv.Key) ? " (host)" : c.Manager.IsOp(kv.Key) ? " (op)" : "";
            lines.Add(kv.Value + tag);
        }
        c.Reply(lines.Count == 0 ? "Nobody is online." : $"{lines.Count} online: {string.Join(", ", lines)}");
    }

    private static void WhoAmI(CommandContext c, string[] a)
    {
        if (c.IsConsole) { c.Reply("You are the server console: every command, cheats or not."); return; }
        string role = c.IsHostOrConsole ? "the host" : c.IsOp ? "an operator" : "a player (not op)";
        c.Reply($"You are {c.Name}, {role}. Cheats are {(GameRules.AllowCheats ? "on" : "off")}.");
    }

    private static void Pos(CommandContext c, string[] a)
    {
        if (!Target(c, a.Length > 0 ? a[0] : null, out NetworkConnection conn, out PlayerHealth p)) return;
        c.Reply($"{c.Manager.NameOf(conn)} is at {Vec(p.transform.position)}");
    }

    private static void Op(CommandContext c, string[] a)
    {
        if (a.Length != 1) { Usage(c, "op"); return; }
        NetworkConnection online = c.Manager.FindPlayer(a[0]);
        string name = online != null ? c.Manager.NameOf(online) : a[0];
        if (online != null && c.Manager.IsHost(online)) { c.Reply($"{name} is the host and is always op."); return; }
        if (!GameRules.AddOp(name)) { c.Reply($"{name} is already op."); return; }
        c.Manager.ServerRefresh(online);
        c.Ok(online != null ? $"{name} is now op." : $"{name} isn't online, but will be op when they join.");
    }

    private static void Deop(CommandContext c, string[] a)
    {
        if (a.Length != 1) { Usage(c, "deop"); return; }
        NetworkConnection online = c.Manager.FindPlayer(a[0]);
        string name = online != null ? c.Manager.NameOf(online) : a[0];
        if (online != null && c.Manager.IsHost(online)) { c.Error("The host is always op."); return; }
        if (!GameRules.RemoveOp(name)) { c.Reply($"{name} isn't op."); return; }
        c.Manager.ServerRefresh(online);
        c.Ok($"{name} is no longer op.");
    }

    private static void Cheats(CommandContext c, string[] a)
    {
        if (a.Length == 0) { c.Reply($"Cheats are {(GameRules.AllowCheats ? "on" : "off")}."); return; }
        if (!c.IsHostOrConsole) { c.Error("Only the host or the server console can switch cheats."); return; }
        bool on;
        switch (a[0].ToLowerInvariant())
        {
            case "on": case "true": on = true; break;
            case "off": case "false": on = false; break;
            default: Usage(c, "cheats"); return;
        }
        GameRules.SetCheats(on);
        c.Ok(on ? "Cheats are on." : "Cheats are off. Only help, list, op and friends will run.");
    }

    private static void Save(CommandContext c, string[] a)
    {
        if (!c.IsHostOrConsole || SaveManager.Instance == null) { c.Error("Only the host can save."); return; }
        if (c.IsConsole && PlayerInventory.LocalInstance == null) { c.Error("A dedicated server doesn't keep a world save yet."); return; }
        if (SaveManager.Instance.SaveNow("Saved")) c.Ok("Saving the world…");
        else c.Error("Couldn't save right now.");
    }

    // ── time ─────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, float> NamedTimes = new(StringComparer.OrdinalIgnoreCase)
    {
        { "sunrise", 0.25f }, { "dawn", 0.25f }, { "day", 0.3f }, { "morning", 0.35f }, { "noon", 0.5f },
        { "afternoon", 0.6f }, { "sunset", 0.75f }, { "dusk", 0.75f }, { "night", 0.85f }, { "midnight", 0f },
    };

    private static void Time(CommandContext c, string[] a)
    {
        DayNightCycle day = DayNightCycle.Instance;
        if (day == null) { c.Error("This world has no clock."); return; }

        if (a.Length == 0 || (a.Length == 1 && (a[0].Equals("query", StringComparison.OrdinalIgnoreCase) || a[0].Equals("get", StringComparison.OrdinalIgnoreCase))))
        {
            c.Reply($"It's {Clock(day.timeOfDay)}. The clock is {(GameRules.Bool(GameRules.DoDaylightCycle) ? "running" : "stopped")}.");
            return;
        }

        bool add = false;
        int i = 0;
        if (a[0].Equals("set", StringComparison.OrdinalIgnoreCase)) i = 1;
        else if (a[0].Equals("add", StringComparison.OrdinalIgnoreCase)) { add = true; i = 1; }
        if (i >= a.Length) { Usage(c, "time"); return; }

        if (!ParseTime(a[i], add, out float t01))
        {
            c.Error($"\"{a[i]}\" isn't a time. Try day, night, noon, 14:30 or 6.");
            return;
        }
        if (add) t01 += day.timeOfDay;
        c.Manager.ServerSetTime(t01);
        c.Ok($"Time set to {Clock(t01)}.");
    }

    /// <summary>A named time, HH:MM, or hours (0–24, decimals allowed). For add, hours may be negative.</summary>
    private static bool ParseTime(string s, bool relative, out float t01)
    {
        t01 = 0f;
        if (!relative && NamedTimes.TryGetValue(s, out t01)) return true;
        int colon = s.IndexOf(':');
        if (colon > 0)
        {
            if (!Int(s.Substring(0, colon), out int h) || !Int(s.Substring(colon + 1), out int m)) return false;
            if (h < 0 || h > 24 || m < 0 || m > 59) return false;
            t01 = (h + m / 60f) / 24f;
            return true;
        }
        if (s.EndsWith("h", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 1);
        if (!Float(s, out float hours)) return false;
        if (!relative && (hours < 0f || hours > 24f)) return false;
        t01 = hours / 24f;
        return true;
    }

    // ── gamerule ─────────────────────────────────────────────────────────────

    private static void GameRule(CommandContext c, string[] a)
    {
        if (a.Length == 0)
        {
            c.Reply("Game rules:");
            foreach (RuleDef d in GameRules.All)
                c.Reply($"  {d.Name,-20} {d.Format(GameRules.Get(d.Name)),-6} {d.Description}");
            return;
        }
        RuleDef def = GameRules.Find(a[0]);
        if (def == null) { c.Error($"There's no game rule called \"{a[0]}\". Type gamerule to list them."); return; }
        if (a.Length == 1) { c.Reply($"{def.Name} is {def.Format(GameRules.Get(def.Name))}. {def.Description}"); return; }

        if (!GameRules.TrySet(def.Name, a[1], out def, out string error)) { c.Error(error); return; }
        c.Ok($"{def.Name} is now {def.Format(GameRules.Get(def.Name))}.");
        if (def.Name == GameRules.DoDaylightCycle) c.Manager.ServerSendClock();
    }

    // ── bots and raids ───────────────────────────────────────────────────────

    private static void Spawn(CommandContext c, string[] a)
    {
        bool shooter = a.Length > 0 && (a[0].Equals("shooter", StringComparison.OrdinalIgnoreCase) || a[0].Equals("shooters", StringComparison.OrdinalIgnoreCase));
        if (a.Length == 0 || !(shooter || a[0].Equals("bot", StringComparison.OrdinalIgnoreCase) || a[0].Equals("bots", StringComparison.OrdinalIgnoreCase)))
        {
            c.Error("Only bots can be spawned for now. Usage: " + Find("spawn").Usage);
            return;
        }
        int count = 1;
        string who = null;
        if (a.Length > 1)
        {
            if (Int(a[1], out int n)) { count = n; if (a.Length > 2) who = a[2]; }
            else who = a[1];
        }
        if (count < 1) { c.Error("Spawn at least one bot."); return; }
        if (count > MaxBotsPerCommand) { c.Error($"At most {MaxBotsPerCommand} bots at once."); return; }

        RaidManager rm = RaidManager.Instance;
        if (rm == null || rm.botPrefab == null) { c.Error("This world has no bots set up."); return; }
        if (!Target(c, who, out NetworkConnection conn, out PlayerHealth p)) return;

        Transform t = p.transform;
        Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        fwd.Normalize();

        int made = 0;
        for (int i = 0; i < count; i++)
        {
            // A loose arc 8–14 m in front, so they're seen arriving and don't spawn inside the player.
            float spread = Mathf.Lerp(-50f, 50f, count == 1 ? 0.5f : i / (count - 1f)) + UnityEngine.Random.Range(-8f, 8f);
            Vector3 dir = Quaternion.Euler(0f, spread, 0f) * fwd;
            Vector3 pos = t.position + dir * (shooter ? UnityEngine.Random.Range(18f, 26f) : UnityEngine.Random.Range(8f, 14f));
            pos.y = FarmGrid.GroundHeight(pos.x, pos.z) + 0.1f;
            if (rm.ServerSpawnBot(pos, t.position, shooter: shooter) != null) made++;
        }
        c.Ok(made == 1 ? "Spawned 1 bot." : $"Spawned {made} bots.");
    }

    private static void Kill(CommandContext c, string[] a)
    {
        if (a.Length != 1) { Usage(c, "kill"); return; }
        if (a[0].Equals("bots", StringComparison.OrdinalIgnoreCase) || a[0].Equals("bot", StringComparison.OrdinalIgnoreCase) ||
            a[0].Equals("@e", StringComparison.OrdinalIgnoreCase))
        {
            int n = 0;
            foreach (RaidBot b in RaidBot.All.ToArray())
                if (b != null && !b.IsDead && b.IsSpawned) { b.ServerKill(); n++; }
            c.Ok(n == 1 ? "Removed 1 bot." : $"Removed {n} bots.");
            return;
        }
        if (!Target(c, a[0], out NetworkConnection conn, out PlayerHealth p)) return;
        p.ServerKnockOut();
        c.Ok($"Knocked out {c.Manager.NameOf(conn)}.");
    }

    private static void Raid(CommandContext c, string[] a)
    {
        RaidManager rm = RaidManager.Instance;
        if (rm == null) { c.Error("This world has no raids set up."); return; }
        if (a.Length > 0 && a[0].Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            int n = rm.ServerStopRaid();
            c.Ok(n < 0 ? "There's no raid going on." : $"Raid ended ({n} bots removed).");
            if (n < 0) return;
            return;
        }
        if (rm.IsRaidRunning) { c.Error("A raid is already going. raid stop ends it."); return; }
        int bots = 0;
        if (a.Length > 0 && (!Int(a[0], out bots) || bots < 1 || bots > MaxBotsPerCommand))
        {
            c.Error($"raid takes a number of bots from 1 to {MaxBotsPerCommand}, or stop.");
            return;
        }
        Vector3? near = null;
        if (!c.IsConsole && Target(c, null, out _, out PlayerHealth p)) near = p.transform.position;
        int started = rm.ServerForceRaid(bots, near);
        if (started > 0) c.Ok($"Raid started: {started} bots.");
        else c.Error("Couldn't start a raid (nobody online?).");
    }

    private static void Say(CommandContext c, string[] a)
    {
        if (a.Length == 0) { Usage(c, "say"); return; }
        string msg = string.Join(" ", a);
        if (msg.Length > 120) msg = msg.Substring(0, 120);
        CombatManager.Instance?.ServerBanner(c.Name, msg);
        c.Ok("Sent.");
    }

    // ── players ──────────────────────────────────────────────────────────────

    private static void Give(CommandContext c, string[] a)
    {
        if (a.Length == 0) { Usage(c, "give"); return; }
        int start = 0, end = a.Length;
        string who = null;
        if (a.Length > 1 && c.Manager.FindPlayer(a[0]) != null && FindItem(string.Join(" ", a), out _) == null)
        { who = a[0]; start = 1; }

        int amount = 1;
        if (end - start > 1 && Int(a[end - 1], out int n)) { amount = n; end--; }
        if (amount < 1 || amount > 9999) { c.Error("Give between 1 and 9999."); return; }
        if (end <= start) { Usage(c, "give"); return; }

        string itemName = string.Join(" ", a, start, end - start);
        ItemDefinition item = FindItem(itemName, out string suggestion);
        if (item == null)
        {
            c.Error($"There's no item called \"{itemName}\".{(suggestion != null ? $" Did you mean \"{suggestion}\"?" : "")}");
            return;
        }
        if (!Target(c, who, out NetworkConnection conn, out PlayerHealth p)) return;
        PlayerInventory inv = p.GetComponent<PlayerInventory>();
        if (inv == null) { c.Error("That player has no inventory."); return; }

        int left = inv.ServerAdd(item, amount);
        int given = amount - left;
        if (given == 0) { c.Error($"{c.Manager.NameOf(conn)}'s backpack is full."); return; }
        c.Ok($"Gave {given} {item.itemName} to {c.Manager.NameOf(conn)}{(left > 0 ? $" ({left} didn't fit)" : "")}.");
    }

    private static string Key(string s) =>
        new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>By item name or id, ignoring case, spaces, underscores and a plural s.</summary>
    private static ItemDefinition FindItem(string name, out string suggestion)
    {
        suggestion = null;
        ItemRegistry reg = ItemRegistry.Instance;
        if (reg == null) return null;
        string want = Key(name);
        if (want.Length == 0) return null;
        ItemDefinition contains = null;
        foreach (ItemDefinition item in reg.items)
        {
            if (item == null) continue;
            string k = Key(item.itemName), id = Key(reg.GetId(item));
            if (k == want || id == want || k + "s" == want || k == want + "s" || k + "es" == want) return item;
            if (contains == null && (k.Contains(want) || (want.Length >= 4 && want.Contains(k)))) contains = item;
        }
        if (contains != null) suggestion = contains.itemName;
        return null;
    }

    private static void Tp(CommandContext c, string[] a)
    {
        NetworkConnection mover;
        PlayerHealth moverP;
        Vector3 dest;

        if (a.Length == 1 || a.Length == 3)
        {
            if (!Target(c, null, out mover, out moverP)) return;
        }
        else if (a.Length == 2 || a.Length == 4)
        {
            if (!Target(c, a[0], out mover, out moverP)) return;
        }
        else { Usage(c, "tp"); return; }

        if (a.Length == 1 || a.Length == 2)
        {
            if (!Target(c, a[a.Length - 1], out NetworkConnection to, out PlayerHealth toP)) return;
            if (to == mover) { c.Error("They're already there."); return; }
            dest = toP.transform.position + toP.transform.right * 1.2f + Vector3.up * 0.2f;
        }
        else
        {
            int o = a.Length - 3;
            Vector3 here = moverP.transform.position;
            if (!Coord(a[o], here.x, out dest.x) || !Coord(a[o + 1], here.y, out dest.y) || !Coord(a[o + 2], here.z, out dest.z))
            {
                c.Error("Coordinates are numbers, or ~ / ~5 for \"where they are now\".");
                return;
            }
            if (Mathf.Abs(dest.x) > 100000f || Mathf.Abs(dest.z) > 100000f || dest.y < -500f || dest.y > 5000f)
            { c.Error("That's off the edge of the world."); return; }
        }

        c.Manager.TargetTeleport(mover, dest);
        c.Ok($"Teleported {c.Manager.NameOf(mover)} to {Vec(dest)}.");
    }

    private static bool Coord(string s, float current, out float v)
    {
        if (s.StartsWith("~"))
        {
            if (s.Length == 1) { v = current; return true; }
            bool ok = Float(s.Substring(1), out float d);
            v = current + d;
            return ok;
        }
        return Float(s, out v);
    }

    private static void Heal(CommandContext c, string[] a)
    {
        if (!Target(c, a.Length > 0 ? a[0] : null, out NetworkConnection conn, out PlayerHealth p)) return;
        p.ServerHealFull();
        c.Ok($"Healed {c.Manager.NameOf(conn)}.");
    }

    private static void GameMode(CommandContext c, string[] a)
    {
        if (a.Length == 0) { Usage(c, "gamemode"); return; }
        bool creative;
        switch (a[0].ToLowerInvariant())
        {
            case "creative": case "c": case "1": creative = true; break;
            case "survival": case "s": case "0": creative = false; break;
            default: Usage(c, "gamemode"); return;
        }
        if (CreativeMode.Instance == null) { c.Error("Creative mode isn't available here."); return; }
        if (!Target(c, a.Length > 1 ? a[1] : null, out NetworkConnection conn, out _)) return;
        CreativeMode.Instance.ServerSetCreative(conn, creative);
        c.Ok($"{c.Manager.NameOf(conn)} is now in {(creative ? "creative" : "survival")}.");
    }

    private static void Unlock(CommandContext c, string[] a)
    {
        if (a.Length != 1 || !a[0].Equals("all", StringComparison.OrdinalIgnoreCase)) { Usage(c, "unlock"); return; }
        if (c.IsConsole) { c.Error("Unlocks belong to each player's laptop; run this from the Terminal."); return; }
        c.Manager.TargetUnlockAll(c.Conn);
        c.Ok("Every drone function is unlocked on your laptop.");
    }
}
