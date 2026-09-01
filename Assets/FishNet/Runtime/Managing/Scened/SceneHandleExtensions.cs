using UnityEngine.SceneManagement;

namespace FishNet.Managing.Scened
{
    /// <summary>
    /// Unity 6.5 (6000.5) replaced the 32-bit InstanceID behind Scene.handle with a 64-bit
    /// SceneHandle/EntityId, and made the implicit int conversions compile errors (CS0619).
    ///
    /// FishNet stores, caches and transmits scene handles as int in a lot of places
    /// (SceneLookupData.Handle, UnloadedScene.Handle, SceneLoadData/SceneUnloadData ctors,
    /// RollbackManager.Rollback, the pending-load dictionaries, ...). Rather than widen all of
    /// that public API to ulong, every one of those sites now derives its int from this single
    /// method.
    ///
    /// This is safe because FishNet only ever COMPARES an int handle against another int handle
    /// produced the same way - it never reconstructs a SceneHandle from an int - so the
    /// narrowing is never round-tripped. Handles are process-local identifiers either way.
    ///
    /// If you were calling a FishNet API that takes an int scene handle, pass
    /// someScene.HandleId() instead of someScene.handle.
    /// </summary>
    public static class SceneHandleExtensions
    {
        /// <summary>
        /// Returns a stable 32-bit key for a scene's handle.
        /// Returns 0 for an invalid scene; FishNet treats a 0 handle as "not set".
        /// </summary>
        public static int HandleId(this Scene scene)
        {
            if (!scene.IsValid())
                return 0;

            int id = scene.handle.GetHashCode();

            /* 0 is FishNet's "no handle" sentinel. Unity never produced instance id 0, but a
             * hash of a 64-bit EntityId theoretically can be, so nudge a real handle off it. */
            return id == 0 ? 1 : id;
        }
    }
}
