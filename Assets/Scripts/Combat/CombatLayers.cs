// Scripts/Combat/CombatLayers.cs
//
// Layer masks and small look-ups the combat scripts share. Bots live on their
// own "Bot" layer (added by FarmOS ▸ Combat ▸ Setup Combat System) so the
// building tools and the interact ray never hit them, and the sawblade and axe
// can ask PhysX for exactly the things they care about.
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public static class CombatLayers
{
    public static int BotMask => LayerMask.GetMask("Bot");
    public static int ResourceMask => LayerMask.GetMask("Resource");

    /// <summary>What stops a bot walking or a potato flying: everything solid.</summary>
    public static int SolidMask => ~LayerMask.GetMask("UI", "Ignore Raycast", "Water", "TransparentFX");

    public static T PlayerComponent<T>(NetworkConnection conn) where T : Component
    {
        if (conn == null) return null;
        foreach (NetworkObject nob in conn.Objects)
            if (nob != null && nob.TryGetComponent(out T c)) return c;
        return null;
    }
}
