// Scripts/Debug/DebugItemGiver.cs — RETIRED, inert
//
// Replaced by CreativeMode, which takes over the G key.
//
// The old behaviour dumped one stack of every registered item into your
// inventory and had no way back: whatever you were carrying was simply gone.
// CreativeMode snapshots the inventory on the way in and restores it on the way
// out, so G is a mode you visit rather than a decision you reload a save to undo.
//
// The class is kept as an empty MonoBehaviour ON PURPOSE. Deleting the script
// while the scene still references it turns the component into a "missing
// script" warning that survives until someone notices. Instead
// FarmOS ▸ Storage ▸ Setup Storage System finds these and removes them cleanly;
// delete this file once that has run.
using UnityEngine;

[System.Obsolete("Replaced by CreativeMode. Run FarmOS ▸ Storage ▸ Setup Storage System to remove it from the scene.")]
public class DebugItemGiver : MonoBehaviour
{
}
