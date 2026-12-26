// Scripts/UI/StatIcons.cs
//
// The little pictures the windows use instead of words: green arrow up = power made,
// orange arrow down = power needed, and so on. The sprites are in
// Resources/UI/StatIcons.asset, one per Stat in the same order, so a picture can be
// swapped there without touching code.
using UnityEngine;

/// <summary>Add new ones at the end: the asset stores them by number.</summary>
public enum Stat
{
    Up, Down, Bolt, Warning, Unplugged, Charging, Battery, Check, Cross, Run, Sleep, Pin, Tile, Eye, Shut, Box,
    Drop, Fuel, Wind, Speed, Range, Dock, Power, Fill, Drain, Auto, Out, In, Closed, Weight, Stack, Shield, Float, Laptop,
    Sun, Moon,
    // Pictures of items
    Cell, EmptyCell, Canister, Chest, Pipe, Tank, Connector, Seat, Switch, BatteryBox, Drone, Axe, Backpack,
}

public class StatIcons : ScriptableObject
{
    public Sprite[] sprites;

    private static StatIcons instance;

    public static Sprite Of(Stat stat)
    {
        if (instance == null) instance = Resources.Load<StatIcons>("UI/StatIcons");
        if (instance == null || instance.sprites == null || (int)stat >= instance.sprites.Length) return null;
        return instance.sprites[(int)stat];
    }
}
