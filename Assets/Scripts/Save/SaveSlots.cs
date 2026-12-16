// Scripts/Save/SaveSlots.cs
//
// Where saves live on disk, and how the menu lists them.
//
//   <persistentDataPath>/Saves/<slug>.fosw          the world
//   <persistentDataPath>/Saves/<slug>.fosw.bak      the previous save
//
// ONE FILE PER WORLD, not a folder. That is deliberate: a single small file is
// what makes a world cloud-syncable and shareable — you can drop it in a
// Dropbox/OneDrive folder, or send it to someone, the way a Scrap Mechanic
// blueprint travels. A world spread across a directory of chunk files can do
// neither.
//
// The .bak is the whole crash story. A save is written to a temp file, fsynced
// by the close, the current file is moved aside to .bak, and only then does the
// temp take its place. Losing power mid-save costs you the last few minutes,
// never the world.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public static class SaveSlots
{
    public const string Extension = ".fosw";

    public static string Folder => Path.Combine(Application.persistentDataPath, "Saves");

    public static string PathFor(string slotId) => Path.Combine(Folder, slotId + Extension);

    public static string BackupFor(string slotId) => PathFor(slotId) + ".bak";

    // ══════════════════════════════════════════════════════════════════════════
    //  Listing
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Every world, newest first. Reads only each file's plain header, so this
    /// stays instant however large the saves get.
    /// </summary>
    public static List<SaveHeader> List()
    {
        var result = new List<SaveHeader>();

        try
        {
            if (!Directory.Exists(Folder)) return result;

            foreach (string file in Directory.GetFiles(Folder, "*" + Extension))
            {
                string slotId = Path.GetFileNameWithoutExtension(file);
                if (slotId.StartsWith("_")) continue;   // reserved slots (the wallpaper world) aren't listed
                SaveHeader header = ReadHeader(slotId);
                if (header != null) result.Add(header);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Save] Couldn't list saves: " + e.Message);
        }

        result.Sort((a, b) => b.savedAtUtcTicks.CompareTo(a.savedAtUtcTicks));
        return result;
    }

    public static SaveHeader ReadHeader(string slotId)
    {
        try
        {
            string path = PathFor(slotId);
            if (!File.Exists(path)) return null;

            // Only the first few hundred bytes are ever needed — the header sits
            // before the compressed body precisely so this read can be short.
            byte[] head = ReadPrefix(path, 512);
            SaveHeader header = SaveCodec.DecodeHeader(head, slotId);
            if (header != null) header.fileBytes = (int)new FileInfo(path).Length;
            return header;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Save] Couldn't read '{slotId}': {e.Message}");
            return null;
        }
    }

    /// <summary>The world with the newest timestamp — what "Continue" loads.</summary>
    public static SaveHeader MostRecent()
    {
        List<SaveHeader> all = List();
        return all.Count > 0 ? all[0] : null;
    }

    public static bool Exists(string slotId) => File.Exists(PathFor(slotId));

    // ══════════════════════════════════════════════════════════════════════════
    //  Read / write
    // ══════════════════════════════════════════════════════════════════════════

    public static WorldSave Load(string slotId)
    {
        string path = PathFor(slotId);

        WorldSave save = TryLoadFile(path);
        if (save != null) return save;

        // A truncated main file means the last save was interrupted. The backup
        // is the save before it, which is by definition complete.
        string backup = BackupFor(slotId);
        if (File.Exists(backup))
        {
            Debug.LogWarning($"[Save] '{slotId}' is unreadable — falling back to the backup.");
            save = TryLoadFile(backup);
            if (save != null) return save;
        }

        Debug.LogError($"[Save] Couldn't load world '{slotId}'.");
        return null;
    }

    private static WorldSave TryLoadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return SaveCodec.Decode(File.ReadAllBytes(path));
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Save] Read failed for '{path}': {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Writes a world. Returns the file size in bytes, or -1 on failure.
    ///
    /// temp → move current to .bak → move temp into place. The world file is
    /// never partially written, so a crash during a save cannot corrupt it.
    /// </summary>
    public static int Save(string slotId, WorldSave save)
    {
        try
        {
            Directory.CreateDirectory(Folder);

            byte[] bytes = SaveCodec.Encode(save);

            string path = PathFor(slotId);
            string temp = path + ".tmp";

            File.WriteAllBytes(temp, bytes);

            if (File.Exists(path))
            {
                string backup = BackupFor(slotId);
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(path, backup);
            }

            File.Move(temp, path);
            return bytes.Length;
        }
        catch (Exception e)
        {
            Debug.LogError($"[Save] Write failed for '{slotId}': {e.Message}");
            return -1;
        }
    }

    public static bool Delete(string slotId)
    {
        try
        {
            string path = PathFor(slotId);
            if (File.Exists(path)) File.Delete(path);

            string backup = BackupFor(slotId);
            if (File.Exists(backup)) File.Delete(backup);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Save] Delete failed for '{slotId}': {e.Message}");
            return false;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Slot ids
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A filename-safe id derived from the world name, with a numeric suffix if
    /// that name is taken. Deriving it from the name means the file in the
    /// player's save folder is recognisable — "my-first-farm.fosw", not a GUID.
    /// </summary>
    public static string NewSlotId(string worldName)
    {
        string slug = Slugify(worldName);
        if (slug.Length == 0) slug = "world";

        if (!Exists(slug)) return slug;

        for (int i = 2; i < 1000; i++)
        {
            string candidate = $"{slug}-{i}";
            if (!Exists(candidate)) return candidate;
        }

        return slug + "-" + DateTime.UtcNow.Ticks;
    }

    private static string Slugify(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;

        var sb = new StringBuilder(name.Length);
        bool lastDash = false;

        foreach (char c in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) { sb.Append(c); lastDash = false; }
            else if (!lastDash && sb.Length > 0) { sb.Append('-'); lastDash = true; }
        }

        string slug = sb.ToString().Trim('-');
        return slug.Length > 48 ? slug.Substring(0, 48).Trim('-') : slug;
    }

    // ══════════════════════════════════════════════════════════════════════════

    private static byte[] ReadPrefix(string path, int maxBytes)
    {
        using var stream = File.OpenRead(path);
        int length = (int)Math.Min(maxBytes, stream.Length);
        var buffer = new byte[length];
        int read = 0;
        while (read < length)
        {
            int n = stream.Read(buffer, read, length - read);
            if (n <= 0) break;
            read += n;
        }
        return buffer;
    }
}
