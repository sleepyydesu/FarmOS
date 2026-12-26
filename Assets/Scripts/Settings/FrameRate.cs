// Scripts/Settings/FrameRate.cs
// No frame-rate limit: VSync off and no target frame rate.
//
// FishNet sets a 500 fps target every time a server or client starts, and has no
// setting to leave it alone, so the target is put back whenever it changes.
// The dedicated server keeps its own limit (DedicatedServerBootstrap).
using UnityEngine;

public class FrameRate : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        if (Application.isBatchMode) return;
        var go = new GameObject("~FrameRate") { hideFlags = HideFlags.HideInHierarchy };
        DontDestroyOnLoad(go);
        go.AddComponent<FrameRate>();
    }

    private void Awake() => Uncap();
    private void LateUpdate() => Uncap();

    private static void Uncap()
    {
        if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
        if (Application.targetFrameRate != -1) Application.targetFrameRate = -1;
    }
}
