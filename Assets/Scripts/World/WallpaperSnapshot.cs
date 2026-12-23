// Scripts/World/WallpaperSnapshot.cs
//
// Turns the wallpaper world into the desktop background.
//
// When the player saves the wallpaper world (Save, or Save and quit), a camera
// at a fixed spot on the edge of the flat area renders the view across the
// build area towards the river. The picture is written to
// <persistentDataPath>/wallpaper.png, and the desktop shows it instead of the
// default wallpaper from then on.
//
// This is the static version. A live background (the world actually running
// behind the desktop) can replace it later; this file stays as the fallback
// and as the frozen frame after a minute without cursor movement.
using System.IO;
using UnityEngine;

public static class WallpaperSnapshot
{
    // The view: from the south edge of the flat circle, looking north over the
    // build area to the river and the forest behind it. Trees start at about
    // FlatRadius + FlatBlend + 3 = 32 m from the centre, so z = -24 is clear.
    static readonly Vector3 CamPosition = new Vector3(0f, 66f, -24f);
    static readonly Vector3 CamTarget   = new Vector3(0f, 41f, 48f);
    const float FieldOfView = 60f;

    public static string FilePath => Path.Combine(Application.persistentDataPath, "wallpaper.png");

    static Sprite cachedSprite;
    static long cachedStamp;

    /// <summary>Render the fixed wallpaper view and save it. Call from inside the wallpaper world.</summary>
    public static bool Capture()
    {
        if (!WallpaperWorld.IsActive) return false;

        int w = Mathf.Max(640, Screen.width);
        int h = Mathf.Max(360, Screen.height);

        var go = new GameObject("WallpaperSnapshotCam");
        var hidden = HidePlayers();
        RenderTexture rt = null;
        Texture2D tex = null;
        try
        {
            Camera cam = go.AddComponent<Camera>();
            Camera main = Camera.main;
            if (main != null) cam.CopyFrom(main);   // same sky, fog, clip planes, culling
            cam.rect = new Rect(0f, 0f, 1f, 1f);   // the game window may have shrunk the main camera's rect
            cam.fieldOfView = FieldOfView;
            cam.transform.SetPositionAndRotation(CamPosition,
                Quaternion.LookRotation(CamTarget - CamPosition, Vector3.up));
            if (cam.farClipPlane < 600f) cam.farClipPlane = 600f;

            rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 1;
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;

            File.WriteAllBytes(FilePath, tex.EncodeToPNG());
            Debug.Log($"[Wallpaper] Saved desktop background ({w}x{h}) to {FilePath}");
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Wallpaper] Couldn't save the desktop background: {e.Message}");
            return false;
        }
        finally
        {
            if (rt != null) RenderTexture.ReleaseTemporary(rt);
            if (tex != null) Object.Destroy(tex);
            Object.Destroy(go);
            foreach (Renderer r in hidden) if (r != null) r.enabled = true;
        }
    }

    // The player standing on the flat area would be in every wallpaper.
    static System.Collections.Generic.List<Renderer> HidePlayers()
    {
        var list = new System.Collections.Generic.List<Renderer>();
        foreach (PlayerController p in Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>())
                if (r.enabled) { r.enabled = false; list.Add(r); }
        return list;
    }

    // ── Cloud sync: the picture travels with the wallpaper world ─────────────

    /// <summary>The background as a small JPG for upload, or null if there isn't one.</summary>
    public static byte[] ToJpg()
    {
        if (!File.Exists(FilePath)) return null;
        var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        try { return tex.LoadImage(File.ReadAllBytes(FilePath)) ? tex.EncodeToJPG(85) : null; }
        finally { Object.Destroy(tex); }
    }

    /// <summary>Replace the background with a downloaded one. Anything that isn't a picture is ignored.</summary>
    public static void FromJpg(byte[] jpg)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        try { if (jpg != null && tex.LoadImage(jpg)) File.WriteAllBytes(FilePath, tex.EncodeToPNG()); }
        finally { Object.Destroy(tex); }
    }

    /// <summary>Back to the built-in background (the wallpaper on this PC belongs to another account).</summary>
    public static void Delete()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }

    /// <summary>The saved background, or null if there isn't one yet. Reloads only when the file changed.</summary>
    public static Sprite Load()
    {
        string path = FilePath;
        if (!File.Exists(path)) return null;

        long stamp = File.GetLastWriteTimeUtc(path).Ticks;
        if (cachedSprite != null && stamp == cachedStamp) return cachedSprite;

        try
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!tex.LoadImage(File.ReadAllBytes(path))) { Object.Destroy(tex); return null; }
            tex.wrapMode = TextureWrapMode.Clamp;

            if (cachedSprite != null)
            {
                Object.Destroy(cachedSprite.texture);
                Object.Destroy(cachedSprite);
            }
            cachedSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            cachedSprite.name = "WallpaperWorldSnapshot";
            cachedStamp = stamp;
            return cachedSprite;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Wallpaper] Couldn't load the desktop background: {e.Message}");
            return null;
        }
    }
}
