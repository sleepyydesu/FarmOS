// Scripts/UI/UICursorState.cs
//
// One place that decides whether the mouse is locked to the middle of the screen
// or free to click things.
//
// It used to be decided in whichever window happened to open: InventoryUI set
// Cursor.lockState itself, ContainerUI and PartMenuUI did not set it at all, and
// so opening a chest left you with an invisible pointer you had to guess the
// position of. Worse, two windows both setting it meant closing EITHER of them
// re-locked the cursor while the other was still open.
//
// So no window touches Cursor directly any more. Each one reports whether it
// wants the pointer, this asks all of them, and the highest-priority answer
// wins. Adding a window later is one line in WantsPointer.
using UnityEngine;

public static class UICursorState
{
    /// <summary>
    /// Extra holders that want the pointer free — set by windows that are not
    /// worth a permanent line below (one-off dialogs, debug panels).
    /// </summary>
    private static int externalHolds;

    /// <summary>
    /// Whether this file is entitled to an opinion about the cursor at all.
    ///
    /// ONLY DURING GAMEPLAY. The main menu, the loading screen and anything else
    /// outside a running world are ordinary pointer-driven UI that nobody locks,
    /// and a global "lock unless a game window is open" rule locks them — which
    /// is exactly what happened: the menu came up, no game window was open, and
    /// the pointer vanished on the first click.
    ///
    /// The local player's inventory is the signal because it is created when the
    /// owning client spawns into a world and cleared when it leaves, which is
    /// precisely the window in which a first-person camera owns the mouse.
    /// </summary>
    private static bool InGameplay => PlayerInventory.LocalInstance != null;

    /// <summary>True when something on screen needs a visible, movable pointer.</summary>
    public static bool WantsPointer =>
        !InGameplay
        || externalHolds > 0
        || PauseMenu.IsOpen
        || LaptopUI.IsOpen
        || InventorySystem.IsInventoryOpen
        || ContainerUI.IsOpen
        || PartMenuUI.IsOpen;

    /// <summary>
    /// Applies the current state. Safe to call every frame and from anywhere —
    /// it only writes to Cursor when the answer actually changed, so it never
    /// fights another system for the lock.
    ///
    /// Outside gameplay this ASSERTS a free pointer rather than merely releasing
    /// one on the way out of a world. Releasing on the edge is not enough: the
    /// lock is global mutable state that survives a scene load and, in the
    /// editor, a domain reload — so a menu that inherits a locked cursor from
    /// anywhere at all (a previous play session, an earlier build of this file)
    /// stays stuck with no code path that ever frees it. Nothing in the project
    /// wants a locked pointer outside a running world, so the safe assertion is
    /// the correct one.
    /// </summary>
    public static void Refresh()
    {
        bool wants = WantsPointer;

        CursorLockMode desired = wants ? CursorLockMode.None : CursorLockMode.Locked;
        if (Cursor.lockState != desired) Cursor.lockState = desired;
        if (Cursor.visible != wants)     Cursor.visible   = wants;
    }

    /// <summary>Claim the pointer for a window that has no entry in WantsPointer.</summary>
    public static void PushHold()
    {
        externalHolds++;
        Refresh();
    }

    public static void PopHold()
    {
        externalHolds = Mathf.Max(0, externalHolds - 1);
        Refresh();
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Spawns the driver below as soon as the game starts.
    ///
    /// Calling Refresh() from each window's open/close is not enough on its own:
    /// the laptop and the part menu decide they are open from their own state
    /// and never announce it, so a window could come up with the pointer still
    /// locked. Asking once a frame is a bool comparison, and it means a window
    /// added later gets correct cursor behaviour from one line in WantsPointer
    /// rather than from remembering to call this in two places.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (Object.FindFirstObjectByType<Driver>() != null) return;

        var go = new GameObject("~UICursorState") { hideFlags = HideFlags.HideInHierarchy };
        go.AddComponent<Driver>();
        Object.DontDestroyOnLoad(go);
    }

    private sealed class Driver : MonoBehaviour
    {
        private void LateUpdate() => Refresh();
    }
}
