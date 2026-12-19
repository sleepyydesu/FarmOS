// FarmOS — function/feature unlock progression.
// Locked functions raise a friendly error in player scripts until unlocked
// from the FarmOS ▸ Upgrades app.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FarmOS
{
    [Serializable]
    public class UnlockDef
    {
        public string Id;
        public string Title;
        public string Signature;
        public string Description;
        public int Tier;
        public bool DefaultUnlocked;
    }

    public static class UnlockManager
    {
        public static readonly List<UnlockDef> Definitions = new List<UnlockDef>
        {
            new UnlockDef
            {
                Id = "move_basic", Title = "Basic Movement", Signature = "move(direction, steps=1)",
                Description = "Move the drone one axis at a time: \"forward\", \"back\", \"left\", \"right\", \"up\", \"down\". Each meter of travel costs energy.",
                Tier = 0, DefaultUnlocked = true
            },
            new UnlockDef
            {
                Id = "move_vector", Title = "Vector Movement", Signature = "move(x, y, z)",
                Description = "Move along all three axes in one command. x = right, y = up, z = forward. One line instead of three!",
                Tier = 1, DefaultUnlocked = false
            },
            new UnlockDef
            {
                Id = "scan", Title = "Ground Scanner", Signature = "scan()",
                Description = "Returns the distance from the drone to whatever is directly below it (-1 if nothing within 100 m). Useful for safe landings.",
                Tier = 1, DefaultUnlocked = false
            },
            new UnlockDef
            {
                Id = "say", Title = "Speaker Module", Signature = "say(text)",
                Description = "The drone displays a message above itself in the world for a few seconds.",
                Tier = 0, DefaultUnlocked = false
            },
            new UnlockDef
            {
                Id = "harvest", Title = "Harvester Arm", Signature = "harvest() · crop() · ripe() · plant() · cargo() · count() · seeds() · unload() · unload_except()",
                Description = "Farm with your drone. harvest() picks a ripe crop on the 2x2 tile under the drone into its cargo hold (returns how many items, 0 if nothing was ripe). crop() names what grows below, ripe() says if it's ready, cargo() counts what's in the hold, count(\"wheat\") and seeds(\"wheat\") check for something particular, unload() empties it into the chest plugged into its pod (inside the pod only), all of it or only what you name, and unload_except(\"seeds\") keeps the seeds aboard. Farm tiles are 2 m wide, so move 2 to reach the next one.",
                Tier = 1, DefaultUnlocked = false
            },
        };

        public static event Action Changed;

        private static readonly object gate = new object();
        private static HashSet<string> unlocked;

        private static string SavePath =>
            Path.Combine(Application.persistentDataPath, "FarmOS", "default", "unlocks.json");

        [Serializable]
        private class SaveBlob { public List<string> ids = new List<string>(); }

        private static void EnsureLoaded()
        {
            if (unlocked != null) return;
            lock (gate)
            {
                if (unlocked != null) return;
                var set = new HashSet<string>();
                foreach (UnlockDef d in Definitions)
                    if (d.DefaultUnlocked) set.Add(d.Id);
                try
                {
                    if (File.Exists(SavePath))
                    {
                        var blob = JsonUtility.FromJson<SaveBlob>(File.ReadAllText(SavePath));
                        if (blob?.ids != null)
                            foreach (string id in blob.ids) set.Add(id);
                    }
                }
                catch (Exception e) { Debug.LogWarning("FarmOS: couldn't read unlocks: " + e.Message); }
                unlocked = set;
            }
        }

        /// <summary>Thread-safe — called from the script thread too.</summary>
        public static bool IsUnlocked(string id)
        {
            EnsureLoaded();
            lock (gate) return unlocked.Contains(id);
        }

        public static void Unlock(string id)
        {
            EnsureLoaded();
            lock (gate)
            {
                if (!unlocked.Add(id)) return;
            }
            Save();
            Changed?.Invoke();
        }

        public static void ResetAll()
        {
            lock (gate)
            {
                unlocked = new HashSet<string>();
                foreach (UnlockDef d in Definitions)
                    if (d.DefaultUnlocked) unlocked.Add(d.Id);
            }
            Save();
            Changed?.Invoke();
        }

        private static void Save()
        {
            try
            {
                var blob = new SaveBlob();
                lock (gate) blob.ids.AddRange(unlocked);
                Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
                File.WriteAllText(SavePath, JsonUtility.ToJson(blob, true));
            }
            catch (Exception e) { Debug.LogWarning("FarmOS: couldn't save unlocks: " + e.Message); }
        }
    }
}
