// Scripts/Blocks/BlockVisuals.cs
//
// Hiding a block's prefab placeholder visuals — the RIGHT way.
//
// Several blocks draw their real look at runtime (pipes, tank shells, the pump
// and sprinkler art) and hide the simple meshes their prefab ships with. They
// used to do that with `renderer.enabled = false`. That is not enough on a
// host: FishNet caches every Renderer under a NetworkObject when it spawns and
// later calls NetworkObject.SetRenderersVisible(true), which sets `enabled`
// back on for all of them — so the placeholder came back. That was the "second
// pipe" running alongside every irrigation hose.
//
// FishNet only touches `enabled`, never `activeSelf`, so the placeholder's
// GameObject is deactivated as well. A renderer on the block's ROOT can't be
// deactivated (that would switch the whole block off), so only `enabled` is
// used there.
using UnityEngine;

public static class BlockVisuals
{
    public static void Hide(Renderer r, Transform blockRoot)
    {
        if (r == null) return;
        r.enabled = false;
        if (r.transform != blockRoot) r.gameObject.SetActive(false);
    }

    public static void Show(Renderer r, Transform blockRoot)
    {
        if (r == null) return;
        if (r.transform != blockRoot && !r.gameObject.activeSelf) r.gameObject.SetActive(true);
        r.enabled = true;
    }

    public static void Set(Renderer r, Transform blockRoot, bool visible)
    {
        if (visible) Show(r, blockRoot); else Hide(r, blockRoot);
    }
}
