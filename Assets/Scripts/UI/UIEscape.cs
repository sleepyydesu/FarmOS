// Scripts/UI/UIEscape.cs
//
// One Escape press closes ONE thing.
//
// Several windows close themselves on Escape (inventory, chest/container,
// part menu), and PauseMenu uses the same key to switch to the desktop. They
// each read the key in their own Update, and Unity doesn't promise any order
// between them. So when the inventory happened to run first it closed itself,
// and then PauseMenu saw "Escape pressed, nothing open" in the SAME frame and
// zoomed out to the desktop as well.
//
// Every Escape reader goes through TryConsume instead. The first one to take
// the press this frame gets it; everyone after that sees nothing.
using UnityEngine;
using UnityEngine.InputSystem;

public static class UIEscape
{
    static int consumedFrame = -1;

    /// <summary>Escape went down this frame, whether or not someone already took it.</summary>
    public static bool PressedThisFrame =>
        Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;

    /// <summary>True for exactly one caller per Escape press.</summary>
    public static bool TryConsume()
    {
        if (!PressedThisFrame) return false;
        if (consumedFrame == Time.frameCount) return false;
        consumedFrame = Time.frameCount;
        return true;
    }
}
