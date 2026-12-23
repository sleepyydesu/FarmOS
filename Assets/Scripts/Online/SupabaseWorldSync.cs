// Scripts/Online/SupabaseWorldSync.cs
//
// Cloud saves, in the game. A port of the launcher's sync engine onto the same
// backend: worlds table + private `saves` bucket + commit_world_revision.
//
// ── THE RULE ───────────────────────────────────────────────────────────────
//
// Each PC keeps CloudSync/<user id>.json linking a cloud world to a local slot,
// with the cloud revision it last agreed on (baseRevision) and the file's hash
// at that moment (syncedSha).
//
//     local changed? = sha256(file) != syncedSha
//     cloud moved?   = worlds.revision != baseRevision
//
//     neither → in sync      local only → push      cloud only → pull
//     both    → CONFLICT: keep both. This PC's copy becomes a separate world
//               ("<name> (this PC)") and is uploaded as one; the cloud copy is
//               pulled into the original slot. Nothing is ever thrown away.
//
// Timestamps never decide anything. The commit RPC refuses a revision that
// moved underneath it, so two PCs can't silently overwrite each other.
//
// A world is one small file, so a sync is always "upload the whole file" or
// "download the whole file": no chunks, deltas or merges. Bytes go up FIRST and
// the row is pointed at them SECOND, so a failure in between leaves the cloud
// exactly as it was.
//
// ── DELETES ────────────────────────────────────────────────────────────────
//
//   Deleted on this PC (linked, file gone)   → soft-deleted in the cloud too.
//   Deleted elsewhere (linked, cloud row gone) → this PC's file is moved into
//   Saves/Deleted/, not destroyed, and the link dropped.
//
// ── THE WALLPAPER WORLD ────────────────────────────────────────────────────
//
// Syncs like the others, with three differences, because there is only ever one
// of it and it can't be opened as a normal world:
//
//   • In the cloud it is the world NAMED "_wallpaper".
//   • Changed on two PCs → the one saved last wins. The other one goes to
//     Saves/Deleted/ (or stays in the cloud's revision history).
//   • The desktop picture travels with it: a .jpg next to the save in the
//     bucket. Otherwise the other PC would show the old background until the
//     player opened the wallpaper world there and saved it.
//
// The file belongs to the account that last synced it. When somebody else signs
// in on this PC it is put aside, so accounts never get each other's wallpaper.
//
// Other slots starting with "_" are reserved and never sync.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using FarmOS.Shell;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FarmOS.Online
{
    public sealed class SupabaseWorldSync : IWorldSyncService
    {
        private readonly SupabaseClient client;

        /// <summary>One operation at a time: a push after a save never races the boot sync.</summary>
        private Task tail = Task.CompletedTask;

        public SupabaseWorldSync(SupabaseClient client) => this.client = client;

        // ══════════════════════════════════════════════════════════════════
        //  IWorldSyncService
        // ══════════════════════════════════════════════════════════════════

        public Task<SyncResult> SyncAllAsync(AuthSession session, Action<float, string> progress) =>
            Serial(() => Run(session, null, allowPull: true, progress));

        public Task<SyncResult> SyncWorldAsync(AuthSession session, string slotId, bool allowPull) =>
            Serial(() => Run(session, slotId, allowPull, null));

        public void WorldSaved(string slotId)
        {
            AuthSession s = AccountServices.Auth.Current;
            if (!CanSync(s) || (IsReserved(slotId) && !IsWallpaper(slotId))) return;

            // Fire and forget: a save must never wait on the network. If it
            // fails, the next save (or the next launch) pushes the change.
            _ = SyncWorldAsync(s, slotId, allowPull: false).ContinueWith(t =>
            {
                if (t.IsFaulted) Debug.LogWarning($"[CloudSync] Upload after save failed: {t.Exception?.GetBaseException().Message}");
                else if (t.Result.Ok && t.Result.Pushed > 0) Debug.Log($"[CloudSync] Backed up '{slotId}'.");
                else if (!t.Result.Ok) Debug.LogWarning($"[CloudSync] Upload after save failed: {t.Result.Error}");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ══════════════════════════════════════════════════════════════════
        //  The engine
        // ══════════════════════════════════════════════════════════════════

        private bool CanSync(AuthSession s) =>
            s != null && !s.IsGuest && !s.IsOffline && client.SignedIn && client.Session.UserId == s.UserId;

        private static bool IsReserved(string slotId) =>
            string.IsNullOrEmpty(slotId) || slotId.StartsWith("_");

        private static bool IsWallpaper(string slotId) => slotId == WallpaperWorld.SlotId;

        private async Task<SyncResult> Run(AuthSession session, string onlySlot, bool allowPull,
                                           Action<float, string> progress)
        {
            if (!CanSync(session))
                return session != null && session.IsOffline
                    ? new SyncResult(false, 0, 0, 0, "Offline — worlds stay on this PC for now.")
                    : new SyncResult(true, 0, 0, 0);

            int pushed = 0, pulled = 0, conflicts = 0;
            string firstError = null;

            try
            {
                progress?.Invoke(0.1f, "Contacting cloud…");
                SyncState state = SyncState.Load(session.UserId);
                List<Entry> entries = await Reconcile(state, session.UserId, allowPull);

                if (onlySlot != null)
                    entries = entries.Where(e => e.SlotId == onlySlot).ToList();

                int i = 0;
                foreach (Entry e in entries)
                {
                    i++;
                    progress?.Invoke(0.15f + 0.85f * (i - 1) / Mathf.Max(1, entries.Count),
                                     entries.Count == 1 ? $"Syncing \"{e.Name}\"…" : $"Syncing worlds ({i}/{entries.Count})…");
                    try
                    {
                        switch (e.Status)
                        {
                            case Status.Synced:
                                break;

                            case Status.Push:
                            case Status.LocalOnly:
                                await Push(state, e);
                                pushed++;
                                break;

                            case Status.Pull:
                            case Status.CloudOnly:
                                if (!allowPull) break;
                                await Pull(state, e, e.SlotId ?? SaveSlots.NewSlotId(e.Name));
                                pulled++;
                                break;

                            case Status.Conflict:
                                if (!allowPull) break;   // mid-game: leave it for the next launch
                                if (IsWallpaper(e.SlotId))
                                {
                                    if (await KeepNewest(state, e)) pushed++; else pulled++;
                                    break;
                                }
                                conflicts++;
                                await KeepBoth(state, e);
                                pushed++;
                                pulled++;
                                break;

                            case Status.DeletedHere:
                                await client.Rpc("delete_world", new JObject { ["p_world_id"] = e.WorldId });
                                state.Links.Remove(e.WorldId);
                                Debug.Log($"[CloudSync] \"{e.Name}\" was deleted on this PC — removed from the cloud too.");
                                break;

                            case Status.DeletedElsewhere:
                                ArchiveLocal(e.SlotId);
                                state.Links.Remove(e.WorldId);
                                Debug.Log($"[CloudSync] '{e.SlotId}' was deleted on another PC — moved to Saves/Deleted.");
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        string msg = ex is SupabaseException se ? se.Message : ex.Message;
                        Debug.LogWarning($"[CloudSync] {e.Status} \"{e.Name}\" failed: {msg}");
                        firstError ??= msg.Contains("do not own") ? "This account doesn't own FarmOS, so worlds can't be backed up." : msg;
                    }
                    state.Save();
                }

                string summary = pushed + pulled == 0 ? "Worlds up to date"
                               : $"Worlds synced ({pushed} up, {pulled} down)";
                progress?.Invoke(1f, firstError == null ? summary : "Some worlds couldn't sync");
                return new SyncResult(firstError == null, pushed, pulled, conflicts, firstError);
            }
            catch (SupabaseException e)
            {
                Debug.LogWarning($"[CloudSync] Sync failed: {e.Message}");
                return new SyncResult(false, pushed, pulled, conflicts,
                                      e.IsNetwork ? "Couldn't reach the server." : e.Message);
            }
        }

        // ── Reconcile: what is where ────────────────────────────────────────

        private enum Status { Synced, Push, Pull, Conflict, LocalOnly, CloudOnly, DeletedHere, DeletedElsewhere }

        private sealed class Entry
        {
            public Status Status;
            public string WorldId, SlotId, Name;
            public JObject Cloud;
            public LocalFile Local;
        }

        private sealed class LocalFile
        {
            public string SlotId, Path, Sha;
            public byte[] Bytes;
            public SaveHeader Header;
        }

        private async Task<List<Entry>> Reconcile(SyncState state, string userId, bool allowPull)
        {
            string game = client.Config.gameId;
            JArray rows = await client.Select("worlds",
                $"game_id=eq.{Uri.EscapeDataString(game)}&deleted_at=is.null&select=*&order=updated_at.desc");
            var all = rows.OfType<JObject>().ToList();
            var clouds = all.Where(c => c.Value<string>("name") != WallpaperWorld.SlotId).ToList();

            var locals = new Dictionary<string, LocalFile>();
            if (Directory.Exists(SaveSlots.Folder))
                foreach (string path in Directory.GetFiles(SaveSlots.Folder, "*" + SaveSlots.Extension))
                {
                    string slot = Path.GetFileNameWithoutExtension(path);
                    if (IsReserved(slot)) continue;
                    byte[] bytes = File.ReadAllBytes(path);
                    locals[slot] = new LocalFile
                    {
                        SlotId = slot, Path = path, Bytes = bytes, Sha = Sha256(bytes),
                        Header = SaveSlots.ReadHeader(slot),
                    };
                }

            var entries = new List<Entry>();
            var claimed = new HashSet<string>();

            foreach (JObject cloud in clouds)
            {
                string id = cloud.Value<string>("id");
                string name = cloud.Value<string>("name");
                int rev = cloud.Value<int?>("revision") ?? 0;
                string cloudSha = cloud.Value<string>("sha256");

                state.Links.TryGetValue(id, out Link link);
                LocalFile local = link != null && locals.TryGetValue(link.SlotId, out var l) ? l : null;

                // Same bytes already on disk but never linked (e.g. synced by the
                // launcher before): adopt rather than downloading a duplicate.
                if (link == null && cloudSha != null)
                {
                    local = locals.Values.FirstOrDefault(f => !claimed.Contains(f.SlotId) && f.Sha == cloudSha);
                    if (local != null)
                    {
                        link = new Link { SlotId = local.SlotId, BaseRevision = rev, SyncedSha = local.Sha };
                        state.Links[id] = link;
                    }
                }

                if (local != null) claimed.Add(local.SlotId);

                Status status;
                if (link != null && local == null)
                    status = Status.DeletedHere;
                else if (link == null)
                    status = string.IsNullOrEmpty(cloud.Value<string>("storage_path")) ? Status.Synced : Status.CloudOnly;
                else
                {
                    bool localChanged = local.Sha != link.SyncedSha;
                    bool cloudMoved = rev != link.BaseRevision;
                    status = !localChanged && !cloudMoved ? Status.Synced
                           : localChanged && !cloudMoved ? Status.Push
                           : !localChanged ? Status.Pull
                           : Status.Conflict;
                }

                entries.Add(new Entry { Status = status, WorldId = id, SlotId = link?.SlotId, Name = name, Cloud = cloud, Local = local });
            }

            // Links whose cloud world is gone: deleted from another PC.
            var cloudIds = new HashSet<string>(all.Select(c => c.Value<string>("id")));
            foreach (var kv in state.Links.ToList())
            {
                if (cloudIds.Contains(kv.Key)) continue;
                if (locals.TryGetValue(kv.Value.SlotId, out var orphan))
                {
                    claimed.Add(orphan.SlotId);
                    entries.Add(new Entry { Status = Status.DeletedElsewhere, WorldId = kv.Key, SlotId = orphan.SlotId,
                                            Name = orphan.Header?.worldName ?? orphan.SlotId, Local = orphan });
                }
                else state.Links.Remove(kv.Key);
            }

            // Everything else on disk has never been uploaded.
            foreach (LocalFile f in locals.Values)
                if (!claimed.Contains(f.SlotId))
                    entries.Add(new Entry { Status = Status.LocalOnly, SlotId = f.SlotId,
                                            Name = f.Header?.worldName ?? f.SlotId, Local = f });

            Entry wallpaper = ReconcileWallpaper(state, all.Except(clouds), userId, allowPull);
            if (wallpaper != null) entries.Add(wallpaper);
            return entries;
        }

        // ── The wallpaper world (see the top of the file) ───────────────────

        private const string WallpaperOwnerPref = "farmos.wallpaper.owner";

        private static Entry ReconcileWallpaper(SyncState state, IEnumerable<JObject> rows, string userId, bool allowPull)
        {
            const string slot = WallpaperWorld.SlotId;

            string owner = PlayerPrefs.GetString(WallpaperOwnerPref, "");
            if (owner != "" && owner != userId && SaveSlots.Exists(slot))
            {
                if (!allowPull) return null;        // it may be open right now: leave it for the next launch
                ArchiveLocal(slot);
                WallpaperSnapshot.Delete();
            }

            LocalFile local = null;
            if (SaveSlots.Exists(slot))
            {
                byte[] bytes = File.ReadAllBytes(SaveSlots.PathFor(slot));
                local = new LocalFile { SlotId = slot, Path = SaveSlots.PathFor(slot), Bytes = bytes,
                                        Sha = Sha256(bytes), Header = SaveSlots.ReadHeader(slot) };
            }

            // Two PCs uploading their first one at the same moment can leave two rows.
            // Every PC has to settle on the same one, so not simply the newest.
            JObject cloud = rows.OrderBy(HasNoFile).ThenBy(r => r.Value<string>("id"), StringComparer.Ordinal).FirstOrDefault();
            string id = cloud?.Value<string>("id");
            foreach (var kv in state.Links.ToList())
                if (kv.Value.SlotId == slot && kv.Key != id) state.Links.Remove(kv.Key);

            var e = new Entry { SlotId = slot, Name = WallpaperWorld.WorldName, WorldId = id, Cloud = cloud, Local = local };
            if (cloud == null)
            {
                e.Status = Status.LocalOnly;
                return local != null ? e : null;
            }

            int rev = cloud.Value<int?>("revision") ?? 0;
            state.Links.TryGetValue(id, out Link link);

            // An upload that never finished: the row is there, the file isn't.
            if (HasNoFile(cloud))
            {
                if (local == null) return null;
                state.Links[id] = new Link { SlotId = slot, BaseRevision = rev, SyncedSha = "" };
                e.Status = Status.Push;
                return e;
            }

            // Missing here is never a delete: the game has no button for that.
            if (local == null) { e.Status = Status.CloudOnly; return e; }

            if (link == null && local.Sha == cloud.Value<string>("sha256"))
                state.Links[id] = link = new Link { SlotId = slot, BaseRevision = rev, SyncedSha = local.Sha };

            bool localChanged = link == null || local.Sha != link.SyncedSha;
            bool cloudMoved = link == null || rev != link.BaseRevision;
            e.Status = !localChanged && !cloudMoved ? Status.Synced
                     : localChanged && !cloudMoved ? Status.Push
                     : !localChanged ? Status.Pull
                     : Status.Conflict;
            return e;
        }

        private static bool HasNoFile(JObject row) => string.IsNullOrEmpty(row.Value<string>("storage_path"));

        /// <summary>The wallpaper changed on two PCs: the last one saved wins. True if that was this PC's.</summary>
        private async Task<bool> KeepNewest(SyncState state, Entry e)
        {
            DateTime cloudSaved = e.Cloud.Value<DateTime?>("saved_at")?.ToUniversalTime() ?? DateTime.MinValue;
            bool mine = (e.Local.Header?.savedAtUtcTicks ?? 0) > cloudSaved.Ticks;
            if (mine)
            {
                // On top of the cloud's revision, which stays in its history.
                state.Links[e.WorldId] = new Link { SlotId = e.SlotId, BaseRevision = e.Cloud.Value<int>("revision"), SyncedSha = "" };
                await Push(state, e);
            }
            else
            {
                ArchiveLocal(e.SlotId, move: false);
                await Pull(state, e, e.SlotId);
            }
            Debug.Log($"[CloudSync] The wallpaper world changed on two PCs. Kept {(mine ? "this PC's" : "the cloud's")}, which was saved last.");
            return mine;
        }

        /// <summary>The picture for a wallpaper save sits next to it in the bucket.</summary>
        private static string PicturePath(string savePath) => Path.ChangeExtension(savePath, ".jpg");

        private async Task PushPicture(string savePath)
        {
            byte[] jpg = WallpaperSnapshot.ToJpg();
            if (jpg == null) return;
            try { await client.Upload(client.Config.savesBucket, PicturePath(savePath), jpg); }
            catch (Exception ex) { Debug.LogWarning($"[CloudSync] The wallpaper is backed up, but its picture isn't: {ex.Message}"); }
        }

        private async Task PullPicture(string savePath)
        {
            try { WallpaperSnapshot.FromJpg(await client.Download(client.Config.savesBucket, PicturePath(savePath))); }
            catch (Exception ex) { Debug.LogWarning($"[CloudSync] No picture came with the wallpaper ({ex.Message}). It updates when the wallpaper world is saved here."); }
        }

        // ── Push ────────────────────────────────────────────────────────────

        private async Task Push(SyncState state, Entry e)
        {
            LocalFile f = e.Local ?? throw new Exception("nothing to upload — the file is gone");
            SaveHeader h = f.Header;
            bool wallpaper = IsWallpaper(f.SlotId);
            string name = h?.worldName ?? f.SlotId;
            if (wallpaper) name = WallpaperWorld.SlotId;                        // how it's recognised in the cloud
            else if (name == WallpaperWorld.SlotId) name = "wallpaper";         // a player's own world by that name

            string worldId = e.WorldId;
            int baseRev = state.Links.TryGetValue(worldId ?? "", out Link link) ? link.BaseRevision : 0;

            if (worldId == null)
            {
                JToken w = await client.Rpc("create_world", new JObject
                {
                    ["p_game_id"] = client.Config.gameId,
                    ["p_name"] = name,
                });
                worldId = (w is JArray arr ? arr[0] : w).Value<string>("id");
                baseRev = 0;
            }

            string path = $"{client.Session.UserId}/{client.Config.gameId}/{worldId}/{baseRev + 1}-{f.Sha.Substring(0, 8)}{SaveSlots.Extension}";
            await client.Upload(client.Config.savesBucket, path, f.Bytes);

            JToken committed = await client.Rpc("commit_world_revision", new JObject
            {
                ["p_world_id"] = worldId,
                ["p_base_revision"] = baseRev,
                ["p_storage_path"] = path,
                ["p_sha256"] = f.Sha,
                ["p_size_bytes"] = f.Bytes.Length,
                ["p_name"] = name,
                ["p_seed"] = h != null ? (JToken)h.seed : JValue.CreateNull(),
                ["p_difficulty"] = h != null ? (JToken)(int)h.difficulty : JValue.CreateNull(),
                ["p_play_seconds"] = h?.playSeconds ?? 0,
                ["p_block_count"] = h?.blockCount ?? 0,
                ["p_save_format_version"] = WorldSave.Version,
                ["p_saved_at"] = h != null && h.savedAtUtcTicks > 0
                    ? (JToken)new DateTime(h.savedAtUtcTicks, DateTimeKind.Utc).ToString("o")
                    : JValue.CreateNull(),
                ["p_device"] = JValue.CreateNull(),   // worlds belong to the account, not a PC
            });

            int newRev = (committed is JArray ca ? ca[0] : committed).Value<int>("revision");
            state.Links[worldId] = new Link { SlotId = f.SlotId, BaseRevision = newRev, SyncedSha = f.Sha };
            if (wallpaper)
            {
                PlayerPrefs.SetString(WallpaperOwnerPref, client.Session.UserId);
                await PushPicture(path);
            }
            Debug.Log($"[CloudSync] \"{name}\" uploaded — revision {newRev}.");
        }

        // ── Pull ────────────────────────────────────────────────────────────

        private async Task Pull(SyncState state, Entry e, string slotId)
        {
            string path = e.Cloud.Value<string>("storage_path");
            string expect = e.Cloud.Value<string>("sha256");
            int rev = e.Cloud.Value<int>("revision");

            byte[] bytes = await client.Download(client.Config.savesBucket, path);
            string sha = Sha256(bytes);
            if (!string.IsNullOrEmpty(expect) && sha != expect)
                throw new Exception("the downloaded save is corrupt (hash mismatch) — nothing was changed");

            Directory.CreateDirectory(SaveSlots.Folder);
            string target = SaveSlots.PathFor(slotId);
            string tmp = target + ".download";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(target))
            {
                File.Copy(target, SaveSlots.BackupFor(slotId), overwrite: true);   // the old copy stays as .bak
                File.Delete(target);
            }
            File.Move(tmp, target);

            state.Links[e.WorldId] = new Link { SlotId = slotId, BaseRevision = rev, SyncedSha = sha };
            if (IsWallpaper(slotId))
            {
                PlayerPrefs.SetString(WallpaperOwnerPref, client.Session.UserId);
                await PullPicture(path);
            }
            Debug.Log($"[CloudSync] \"{e.Name}\" downloaded into '{slotId}' (revision {rev}).");
        }

        // ── Conflict: keep both ─────────────────────────────────────────────

        private async Task KeepBoth(SyncState state, Entry e)
        {
            // This PC's copy becomes its own world with its own name, so the two
            // are told apart in the Worlds window, then goes up as a new world.
            WorldSave mine = SaveSlots.Load(e.SlotId) ?? throw new Exception("this PC's copy couldn't be read");
            mine.worldName = $"{mine.worldName} (this PC)";
            string copySlot = SaveSlots.NewSlotId(mine.worldName);
            if (SaveSlots.Save(copySlot, mine) < 0) throw new Exception("couldn't write this PC's copy");

            byte[] copyBytes = File.ReadAllBytes(SaveSlots.PathFor(copySlot));
            await Push(state, new Entry
            {
                Status = Status.LocalOnly, SlotId = copySlot, Name = mine.worldName,
                Local = new LocalFile { SlotId = copySlot, Path = SaveSlots.PathFor(copySlot), Bytes = copyBytes,
                                        Sha = Sha256(copyBytes), Header = SaveSlots.ReadHeader(copySlot) },
            });

            // ...and the cloud copy takes the original slot.
            await Pull(state, e, e.SlotId);
            Debug.Log($"[CloudSync] \"{e.Name}\" changed on two PCs — kept both (this PC's copy is '{copySlot}').");
        }

        private static void ArchiveLocal(string slotId, bool move = true)
        {
            string from = SaveSlots.PathFor(slotId);
            if (!File.Exists(from)) return;
            string dir = Path.Combine(SaveSlots.Folder, "Deleted");
            Directory.CreateDirectory(dir);
            string to = Path.Combine(dir, $"{slotId}-{DateTime.Now:yyyyMMdd-HHmmss}{SaveSlots.Extension}");
            if (!move) { File.Copy(from, to, overwrite: true); return; }
            File.Move(from, to);
            string bak = SaveSlots.BackupFor(slotId);
            if (File.Exists(bak)) File.Move(bak, to + ".bak");
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static string Sha256(byte[] bytes)
        {
            using var sha = SHA256.Create();
            byte[] h = sha.ComputeHash(bytes);
            var sb = new System.Text.StringBuilder(h.Length * 2);
            foreach (byte b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private Task<SyncResult> Serial(Func<Task<SyncResult>> work)
        {
            var tcs = new TaskCompletionSource<SyncResult>();
            Task previous = tail;
            tail = tcs.Task;
            _ = RunAfter(previous, work, tcs);
            return tcs.Task;
        }

        private static async Task RunAfter(Task previous, Func<Task<SyncResult>> work, TaskCompletionSource<SyncResult> tcs)
        {
            try { await previous; } catch { /* an earlier failure doesn't block the next sync */ }
            try { tcs.TrySetResult(await work()); }
            catch (Exception e) { tcs.TrySetResult(new SyncResult(false, 0, 0, 0, e.Message)); }
        }

        // ── Per-account link file ───────────────────────────────────────────

        private sealed class Link
        {
            public string SlotId;
            public int BaseRevision;
            public string SyncedSha;
        }

        private sealed class SyncState
        {
            public Dictionary<string, Link> Links = new Dictionary<string, Link>();

            [JsonIgnore] private string file;

            public static SyncState Load(string userId)
            {
                string dir = Path.Combine(Application.persistentDataPath, "CloudSync");
                string file = Path.Combine(dir, userId + ".json");
                SyncState s = null;
                try { if (File.Exists(file)) s = JsonConvert.DeserializeObject<SyncState>(File.ReadAllText(file)); }
                catch (Exception e) { Debug.LogWarning($"[CloudSync] Link file unreadable ({e.Message}) — starting fresh; identical files are re-adopted."); }
                s ??= new SyncState();
                s.Links ??= new Dictionary<string, Link>();
                s.file = file;
                return s;
            }

            public void Save()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, JsonConvert.SerializeObject(this, Formatting.Indented));
            }
        }
    }
}
