// Scripts/Commands/GameRules.cs
//
// World admin state: whether cheats are on, who is an operator, and the game
// rules ("gamerule doDaylightCycle false"). Plain static data, like
// PendingWorldSettings, so the menu can fill it before the world loads and
// WorldCapture can write it without a scene object.
//
// The SERVER's copy is the truth. Clients get cheats + rules through
// CommandManager's SyncVars (the laptop terminal shows them; the day clock and
// the laptop battery read rules locally). The op list never leaves the server.
//
// Where it lives on disk:
//   hosted world      → in the world save (WorldSave v5)
//   dedicated server  → persistentDataPath/FarmOS/server/admin.txt
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

public sealed class RuleDef
{
    public readonly string Name;
    public readonly bool IsBool;
    public readonly int Default, Min, Max;
    public readonly string Description;

    public RuleDef(string name, bool def, string description)
    { Name = name; IsBool = true; Default = def ? 1 : 0; Min = 0; Max = 1; Description = description; }

    public RuleDef(string name, int def, int min, int max, string description)
    { Name = name; IsBool = false; Default = def; Min = min; Max = max; Description = description; }

    public string Format(int v) => IsBool ? (v != 0 ? "true" : "false") : v.ToString(CultureInfo.InvariantCulture);
}

public static class GameRules
{
    public const string DoDaylightCycle     = "doDaylightCycle";
    public const string BotsAggro           = "botsAggro";
    public const string DoRaids             = "doRaids";
    public const string NaturalRegeneration = "naturalRegeneration";
    public const string DoCropGrowth        = "doCropGrowth";
    public const string LaptopBatteryDrain  = "laptopBatteryDrain";
    public const string MachinesNeedPower   = "machinesNeedPower";
    public const string DayLength           = "dayLength";

    public static readonly RuleDef[] All =
    {
        new RuleDef(DoDaylightCycle,     true, "The clock moves. false freezes the time of day."),
        new RuleDef(BotsAggro,           true, "Bots chase and hit players. false: they only go for crops."),
        new RuleDef(DoRaids,             true, "Raids come at night when you have a farm."),
        new RuleDef(NaturalRegeneration, true, "Players slowly heal when they haven't been hit."),
        new RuleDef(DoCropGrowth,        true, "Watered crops grow."),
        new RuleDef(LaptopBatteryDrain,  true, "The laptop battery drains while an app is open."),
        new RuleDef(MachinesNeedPower,   true, "Pumps, drone pods and laptop chargers need power. false: they run for free."),
        new RuleDef(DayLength, 180, 30, 7200, "Real seconds in one full day."),
    };

    private static readonly Dictionary<string, int> values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Server: whether commands that change the world may run.</summary>
    public static bool AllowCheats = true;

    /// <summary>Server: operator names (case-insensitive). The host is always op without being listed.</summary>
    public static readonly HashSet<string> Ops = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised whenever a rule, cheats or the op list changes (on the side that changed it).</summary>
    public static event Action Changed;

    static GameRules() => ResetRules();

    public static RuleDef Find(string name)
    {
        foreach (RuleDef d in All)
            if (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return d;
        return null;
    }

    public static int Get(string name)
    {
        if (values.TryGetValue(name, out int v)) return v;
        RuleDef d = Find(name);
        return d != null ? d.Default : 0;
    }

    public static bool Bool(string name) => Get(name) != 0;

    /// <summary>Parses and sets a rule. true / false / on / off / 1 / 0 for switches.</summary>
    public static bool TrySet(string name, string text, out RuleDef def, out string error)
    {
        def = Find(name);
        error = null;
        if (def == null) { error = $"There's no game rule called \"{name}\". Type gamerule to list them."; return false; }

        int v;
        if (def.IsBool)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "true": case "on": case "1": case "yes": v = 1; break;
                case "false": case "off": case "0": case "no": v = 0; break;
                default: error = $"{def.Name} is true or false, not \"{text}\"."; return false;
            }
        }
        else if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < def.Min || v > def.Max)
        {
            error = $"{def.Name} takes a whole number from {def.Min} to {def.Max}.";
            return false;
        }

        values[def.Name] = v;
        Changed?.Invoke();
        return true;
    }

    public static void ResetRules()
    {
        values.Clear();
        foreach (RuleDef d in All) values[d.Name] = d.Default;
    }

    /// <summary>A brand-new world: default rules, no ops, cheats as chosen in the menu.</summary>
    public static void ResetForNewWorld(bool allowCheats)
    {
        ResetRules();
        Ops.Clear();
        AllowCheats = allowCheats;
        Changed?.Invoke();
    }

    /// <summary>An existing world: everything as it was saved.</summary>
    public static void LoadFrom(WorldSave save)
    {
        ResetRules();
        Deserialize(save.gameRules);
        Ops.Clear();
        foreach (string op in save.ops) if (!string.IsNullOrWhiteSpace(op)) Ops.Add(op.Trim());
        AllowCheats = save.allowCheats;
        Changed?.Invoke();
    }

    public static void WriteTo(WorldSave save)
    {
        save.allowCheats = AllowCheats;
        save.gameRules = Serialize();
        save.ops = new List<string>(Ops);
        save.ops.Sort(StringComparer.OrdinalIgnoreCase);
    }

    public static void SetCheats(bool on) { AllowCheats = on; Changed?.Invoke(); }
    public static bool AddOp(string name)    { bool added = Ops.Add(name); if (added) Changed?.Invoke(); return added; }
    public static bool RemoveOp(string name) { bool gone = Ops.Remove(name); if (gone) Changed?.Invoke(); return gone; }

    /// <summary>"doDaylightCycle=1;dayLength=180" — only the rules that differ from their default.</summary>
    public static string Serialize()
    {
        var sb = new StringBuilder();
        foreach (RuleDef d in All)
        {
            int v = Get(d.Name);
            if (v == d.Default) continue;
            if (sb.Length > 0) sb.Append(';');
            sb.Append(d.Name).Append('=').Append(v.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Applies a blob from Serialize on top of the current values. Unknown names are ignored.</summary>
    public static void Deserialize(string blob)
    {
        if (string.IsNullOrEmpty(blob)) return;
        foreach (string part in blob.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            RuleDef d = Find(part.Substring(0, eq));
            if (d != null && int.TryParse(part.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                values[d.Name] = Mathf.Clamp(v, d.Min, d.Max);
        }
    }

    /// <summary>Client: replace every rule with the server's.</summary>
    public static void ApplyFromServer(string blob)
    {
        ResetRules();
        Deserialize(blob);
        Changed?.Invoke();
    }

    // ── Dedicated server file ────────────────────────────────────────────────

    private static string ServerFile =>
        System.IO.Path.Combine(Application.persistentDataPath, "FarmOS", "server", "admin.txt");

    /// <summary>Dedicated server: cheats, ops and rules from admin.txt (missing file = defaults, cheats on).</summary>
    public static void LoadServerFile()
    {
        ResetRules();
        Ops.Clear();
        AllowCheats = true;
        try
        {
            if (!System.IO.File.Exists(ServerFile)) return;
            foreach (string raw in System.IO.File.ReadAllLines(ServerFile))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                if (key == "cheats") AllowCheats = val == "true";
                else if (key == "ops") { foreach (string n in val.Split(',')) if (n.Trim().Length > 0) Ops.Add(n.Trim()); }
                else if (key == "rules") Deserialize(val);
            }
        }
        catch (Exception e) { Debug.LogWarning($"[Commands] Couldn't read {ServerFile}: {e.Message}"); }
        finally { Changed?.Invoke(); }
    }

    public static void SaveServerFile()
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ServerFile));
            var ops = new List<string>(Ops);
            ops.Sort(StringComparer.OrdinalIgnoreCase);
            System.IO.File.WriteAllText(ServerFile,
                "# FarmOS dedicated server admin settings. Edit while the server is stopped, or use the console.\n" +
                $"cheats={(AllowCheats ? "true" : "false")}\n" +
                $"ops={string.Join(",", ops)}\n" +
                $"rules={Serialize()}\n");
        }
        catch (Exception e) { Debug.LogWarning($"[Commands] Couldn't write {ServerFile}: {e.Message}"); }
    }
}
