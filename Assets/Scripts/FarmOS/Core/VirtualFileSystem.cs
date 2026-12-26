// FarmOS — the laptop's virtual file system.
// Player-created folders/files (scripts, notes) persisted to disk per profile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FarmOS
{
    public class VirtualFileSystem
    {
        [Serializable]
        private class Entry { public string path; public bool folder; public string content; }

        [Serializable]
        private class SaveBlob { public List<Entry> entries = new List<Entry>(); }

        private static VirtualFileSystem instance;
        public static VirtualFileSystem Instance => instance ?? (instance = Load());

        /// <summary>Fired after any structural or content change.</summary>
        public event Action Changed;

        // path ("/scripts/hello.py") -> content; folders tracked separately
        private readonly Dictionary<string, string> files = new Dictionary<string, string>();
        private readonly HashSet<string> folders = new HashSet<string>();

        private static string SavePath =>
            Path.Combine(Application.persistentDataPath, "FarmOS", "default", "filesystem.json");

        // ── Queries ─────────────────────────────────────────────────────
        public bool IsFolder(string path) => folders.Contains(Norm(path));
        public bool IsFile(string path) => files.ContainsKey(Norm(path));
        public bool Exists(string path) => IsFolder(path) || IsFile(path);

        public string ReadFile(string path) =>
            files.TryGetValue(Norm(path), out string c) ? c : null;

        /// <summary>Direct children of a folder: (path, isFolder), folders first, alphabetical.</summary>
        public List<(string path, bool folder)> ListChildren(string folderPath)
        {
            string parent = Norm(folderPath);
            string prefix = parent == "/" ? "/" : parent + "/";
            var result = new List<(string, bool)>();

            foreach (string f in folders)
                if (f != "/" && ParentOf(f) == parent) result.Add((f, true));
            foreach (string f in files.Keys)
                if (ParentOf(f) == parent) result.Add((f, false));

            return result
                .OrderByDescending(e => e.Item2)
                .ThenBy(e => e.Item1, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string NameOf(string path)
        {
            path = Norm(path);
            int i = path.LastIndexOf('/');
            return i < 0 ? path : path.Substring(i + 1);
        }

        public static string ParentOf(string path)
        {
            path = Norm(path);
            int i = path.LastIndexOf('/');
            if (i <= 0) return "/";
            return path.Substring(0, i);
        }

        // ── Mutations ───────────────────────────────────────────────────
        public bool CreateFolder(string path)
        {
            path = Norm(path);
            if (path == "/" || Exists(path)) return false;
            EnsureParents(path);
            folders.Add(path);
            SaveAndNotify();
            return true;
        }

        public bool CreateFile(string path, string content = "")
        {
            path = Norm(path);
            if (Exists(path)) return false;
            EnsureParents(path);
            files[path] = content ?? "";
            SaveAndNotify();
            return true;
        }

        public bool WriteFile(string path, string content)
        {
            path = Norm(path);
            if (folders.Contains(path)) return false;
            EnsureParents(path);
            files[path] = content ?? "";
            SaveAndNotify();
            return true;
        }

        public bool Delete(string path)
        {
            path = Norm(path);
            if (path == "/") return false;
            bool removed = false;

            if (files.Remove(path)) removed = true;
            if (folders.Remove(path))
            {
                removed = true;
                string prefix = path + "/";
                foreach (string f in files.Keys.Where(k => k.StartsWith(prefix)).ToList())
                    files.Remove(f);
                foreach (string f in folders.Where(k => k.StartsWith(prefix)).ToList())
                    folders.Remove(f);
            }
            if (removed) SaveAndNotify();
            return removed;
        }

        public bool Rename(string path, string newName)
        {
            path = Norm(path);
            if (string.IsNullOrWhiteSpace(newName) || newName.Contains("/")) return false;
            string target = (ParentOf(path) == "/" ? "" : ParentOf(path)) + "/" + newName.Trim();
            target = Norm(target);
            if (Exists(target) || !Exists(path)) return false;

            if (files.TryGetValue(path, out string content))
            {
                files.Remove(path);
                files[target] = content;
            }
            else if (folders.Contains(path))
            {
                folders.Remove(path);
                folders.Add(target);
                string prefix = path + "/";
                foreach (string f in files.Keys.Where(k => k.StartsWith(prefix)).ToList())
                {
                    string moved = target + "/" + f.Substring(prefix.Length);
                    files[moved] = files[f];
                    files.Remove(f);
                }
                foreach (string f in folders.Where(k => k.StartsWith(prefix)).ToList())
                {
                    folders.Remove(f);
                    folders.Add(target + "/" + f.Substring(prefix.Length));
                }
            }
            SaveAndNotify();
            return true;
        }

        private void EnsureParents(string path)
        {
            string parent = ParentOf(path);
            while (parent != "/")
            {
                folders.Add(parent);
                parent = ParentOf(parent);
            }
        }

        private static string Norm(string path)
        {
            if (string.IsNullOrEmpty(path)) return "/";
            path = path.Replace('\\', '/').Trim();
            if (!path.StartsWith("/")) path = "/" + path;
            while (path.Length > 1 && path.EndsWith("/")) path = path.Substring(0, path.Length - 1);
            return path;
        }

        // ── Persistence ─────────────────────────────────────────────────
        private void SaveAndNotify()
        {
            try
            {
                var blob = new SaveBlob();
                foreach (string f in folders)
                    blob.entries.Add(new Entry { path = f, folder = true });
                foreach (var kv in files)
                    blob.entries.Add(new Entry { path = kv.Key, folder = false, content = kv.Value });
                Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
                File.WriteAllText(SavePath, JsonUtility.ToJson(blob, true));
            }
            catch (Exception e) { Debug.LogWarning("FarmOS: couldn't save filesystem: " + e.Message); }
            Changed?.Invoke();
        }

        private static VirtualFileSystem Load()
        {
            var fs = new VirtualFileSystem();
            fs.folders.Add("/");
            bool loaded = false;
            try
            {
                if (File.Exists(SavePath))
                {
                    var blob = JsonUtility.FromJson<SaveBlob>(File.ReadAllText(SavePath));
                    if (blob?.entries != null && blob.entries.Count > 0)
                    {
                        foreach (Entry e in blob.entries)
                        {
                            if (e.folder) fs.folders.Add(Norm(e.path));
                            else fs.files[Norm(e.path)] = e.content ?? "";
                        }
                        loaded = true;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("FarmOS: couldn't load filesystem: " + e.Message); }

            if (!loaded) fs.SeedDefaults();
            else fs.AddMissingSamples();
            return fs;
        }

        /// <summary>
        /// Adds sample scripts introduced after this profile was first created.
        /// Never touches files the player already has — only fills in gaps.
        /// </summary>
        private void AddMissingSamples()
        {
            bool changed = false;
            foreach (var kv in SampleScripts())
            {
                if (files.ContainsKey(kv.Key)) continue;
                folders.Add(ParentOf(kv.Key));
                files[kv.Key] = kv.Value;
                changed = true;
            }
            if (changed) SaveAndNotify();
        }

        private void SeedDefaults()
        {
            folders.Add("/scripts");
            folders.Add("/notes");

            foreach (var kv in SampleScripts())
                files[kv.Key] = kv.Value;

            SaveAndNotify();
        }

        /// <summary>The stock scripts and notes every new FarmOS profile starts with.</summary>
        private static Dictionary<string, string> SampleScripts() => new Dictionary<string, string>
        {
            ["/scripts/hello.py"] =
                "# Welcome to FarmOS!\n" +
                "# Press  Run \u25ba  to send this script to your drone.\n" +
                "\n" +
                "print(\"Hello, farm!\")\n" +
                "\n" +
                "move(\"up\", 2)\n" +
                "move(\"forward\", 3)\n" +
                "print(\"I am at\", position())\n" +
                "print(\"Energy left:\", energy())\n" +
                "move(\"back\", 3)\n" +
                "move(\"down\", 2)\n",

            ["/scripts/square.py"] =
                "# Fly a square using a loop.\n" +
                "# Loops repeat code so you don't have to copy-paste it!\n" +
                "\n" +
                "move(\"up\", 2)\n" +
                "\n" +
                "sides = [\"forward\", \"right\", \"back\", \"left\"]\n" +
                "for d in sides:\n" +
                "    move(d, 4)\n" +
                "    print(\"finished side:\", d, \"| energy:\", energy())\n" +
                "\n" +
                "move(\"down\", 2)\n" +
                "print(\"done!\")\n",

            ["/scripts/charge.py"] =
                "# Drones only charge inside their Drone Pod,\n" +
                "# and only when the script asks for it.\n" +
                "\n" +
                "print(\"energy:\", energy(), \"| in the pod:\", docked())\n" +
                "\n" +
                "if not docked():\n" +
                "    print(\"flying home to the pod...\")\n" +
                "    home()\n" +
                "\n" +
                "charge()          # waits until the battery is full\n" +
                "print(\"battery full!\", energy())\n",

            ["/notes/readme.txt"] =
                "FarmOS quick notes\n" +
                "------------------\n" +
                "* The ` key opens and closes the laptop.\n" +
                "* Write drone scripts in Code, then press Run.\n" +
                "* Drones live in a Drone Pod: right-click a pod holding a drone\n" +
                "  to put it in. home() flies back in; charge() and unload()\n" +
                "  only work inside. docked() tells you if you're in.\n" +
                "* The Manual has the full guide and every drone command.\n" +
                "* Some functions are locked - check the Upgrades app.\n",
        };
    }
}
