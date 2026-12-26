// Scripts/UI/PowerChips.cs
//
// The power network a block is on, as pictures: arrow up = watts the sources can make,
// arrow down = watts the machines need. Shared by the battery, drone pod and part menus.
public static class PowerChips
{
    public static void AddNetwork(StatChips row, IPowerNode node)
    {
        var user = node as IPowerUser;
        if (user != null && !GameRules.Bool(GameRules.MachinesNeedPower))
        {
            row.Add(Stat.Bolt, "Free", "Machines need no power in this world", Tone.Good);
            return;
        }

        bool wired = node is VehiclePart v && v.connections.Exists(c => c is IPowerNode);
        if (!wired)
        {
            row.Add(Stat.Unplugged, "", "Not wired to anything. Use the Connector Tool.", Tone.Warn, StatIcons.Of(Stat.Connector));
            return;
        }

        PowerLink p = node.Power;
        row.Add(Stat.Up, $"{p.netSupply:0} W", "Power this network can make right now", Tone.Good);
        row.Add(Stat.Down, $"{p.netDemand:0} W", "Power its machines need right now", Tone.Warn);
        if (user == null) return;

        float speed = user.Speed();
        if (speed <= 0.01f) row.Add(Stat.Warning, "0%", "No power, so it has stopped", Tone.Bad);
        else if (speed < 0.99f) row.Add(Stat.Warning, $"{speed * 100f:0}%", $"Low power: running at {speed * 100f:0}% speed", Tone.Warn);
    }
}
