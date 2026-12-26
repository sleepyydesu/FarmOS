// Scripts/Save/SaveCodec.cs
//
// WorldSave  ⇄  bytes on disk.
//
// FILE LAYOUT
// ───────────
//   "FOSW"                    4 bytes, so a wrong file is rejected not misread
//   version                   varint
//   headerLength              varint   ─┐ uncompressed header: the world list
//   header { name, seed, … }            │ reads this and stops. Listing ten
//                                      ─┘ worlds costs ten ~60-byte reads.
//   gzip( body )              the rest of the file
//
// THE BODY, and where the bytes go
// ────────────────────────────────
// Sections are ordered so the palette is known before anything refers to it:
//
//   1. PALETTE — every distinct item/fluid id, written once as a string.
//      Everything after this refers to ids by varint index. A 5000-block base
//      mentions ~20 item types, so this is a few hundred bytes total and it is
//      the single biggest saving in the format.
//   2. player, clock
//   3. world deltas — harvested ids as ASCENDING DELTAS, so 40 chopped trees
//      spread over a 1000-id space cost ~1 byte each instead of 4.
//   4. constructs — blocks sorted by cell, each cell written as a delta from
//      the previous block's cell. A contiguous wall costs ~1 byte per axis.
//   5. FarmOS files — text, which GZip handles far better than anything a
//      hand-rolled encoder would do, so it is written plainly.
//
// Every optional per-block payload is LENGTH-PREFIXED. That is what lets a
// future version add state to a block type without old saves becoming
// unreadable: an unrecognised payload is skipped by its length.
using System;
using System.Collections.Generic;
using UnityEngine;

public static class SaveCodec
{
    private static readonly byte[] Magic = { (byte)'F', (byte)'O', (byte)'S', (byte)'W' };

    // ══════════════════════════════════════════════════════════════════════════
    //  Write
    // ══════════════════════════════════════════════════════════════════════════

    public static byte[] Encode(WorldSave save)
    {
        if (save == null) throw new ArgumentNullException(nameof(save));

        // ── Body ──────────────────────────────────────────────────────────────
        // Normalise BEFORE the palette is built. The palette numbers ids by
        // first appearance, so it depends on block order — and block order is
        // decided by the sort below. Building the palette first made encoding
        // the same world twice produce two different (equally valid) files,
        // because a decoded save comes back already sorted and therefore
        // numbered its palette differently. For a file that lives in a synced
        // folder, "same world, different bytes" means a pointless re-upload
        // every session, so the order is fixed once, here, for both.
        Normalise(save);

        var palette = SavePalette.Build(save);
        var body    = new SaveWriter();

        palette.Write(body);
        WritePlayer(body, save, palette);
        WriteDeltas(body, save);
        WriteConstructs(body, save, palette);
        WriteConnections(body, save);
        WriteFarmOS(body, save);
        WriteFarm(body, save);
        WriteDeployables(body, save);
        WriteAdmin(body, save);
        WriteDrones(body, save);

        byte[] compressed = body.ToCompressed();

        // ── Header (plain) ────────────────────────────────────────────────────
        var header = new SaveWriter();
        header.String(save.worldName);
        header.Int32(save.seed);
        header.Byte((byte)save.difficulty);
        header.UVar64((ulong)save.savedAtUtcTicks);
        header.UVar((uint)Mathf.Max(0, save.playSeconds));
        header.UVar((uint)save.BlockCount);
        header.UVar((uint)save.constructs.Count);
        byte[] headerBytes = header.ToArray();

        var file = new SaveWriter();
        foreach (byte b in Magic) file.Byte(b);
        file.UVar(WorldSave.Version);
        file.Bytes(headerBytes);
        file.Bytes(compressed);
        return file.ToArray();
    }

    private static void WritePlayer(SaveWriter w, WorldSave s, SavePalette p)
    {
        w.Half(s.timeOfDay);
        w.Vec3(s.playerPosition);
        w.Half(s.playerYaw);
        w.UVar((uint)Mathf.Max(0, s.backpackTier));

        w.UVar((uint)s.inventory.Count);
        foreach (SavedStack stack in s.inventory) WriteStack(w, stack, p);
    }

    private static void WriteStack(SaveWriter w, SavedStack stack, SavePalette p)
    {
        // Index 0 of the palette is always the empty id, so an empty slot is a
        // single zero byte — and a mostly-empty backpack all but vanishes once
        // GZip sees the run.
        if (stack == null || stack.IsEmpty) { w.UVar(0); return; }
        w.UVar((uint)p.ItemIndex(stack.itemId));
        w.UVar((uint)Mathf.Max(0, stack.amount));
    }

    /// <summary>
    /// Puts a save into its canonical order, so one world has exactly one
    /// encoding. Everything downstream — the palette, the cell deltas, the
    /// harvest deltas — assumes this has run.
    /// </summary>
    private static void Normalise(WorldSave save)
    {
        // Ascending, so the harvest ids can be written as small deltas.
        save.harvestedIds.Sort();

        // Sorted so cell deltas are small and monotonic in y/z.
        foreach (SavedConstruct c in save.constructs) c.blocks.Sort(CompareCells);

        // The edge list gets a canonical order for the same reason: one world,
        // one encoding. Capture order is stable, but sorting means a future
        // change to how parts are walked cannot silently alter the bytes.
        save.connections.Sort(CompareConnections);

        // Row by row, so neighbouring tiles are neighbouring bytes.
        save.farmTiles.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
    }

    private static int CompareConnections(SavedConnection x, SavedConnection y)
    {
        int c = ComparePartRefs(x.a, y.a);
        return c != 0 ? c : ComparePartRefs(x.b, y.b);
    }

    private static int ComparePartRefs(SavedPartRef x, SavedPartRef y)
    {
        int c = x.construct.CompareTo(y.construct); if (c != 0) return c;
        c     = x.cell.y.CompareTo(y.cell.y);       if (c != 0) return c;
        c     = x.cell.z.CompareTo(y.cell.z);       if (c != 0) return c;
        c     = x.cell.x.CompareTo(y.cell.x);       if (c != 0) return c;
        return PackDirOrNone(x.face).CompareTo(PackDirOrNone(y.face));
    }

    private static byte PackDirOrNone(Vector3Int d) => d == Vector3Int.zero ? NoDir : PackDir(d);

    private static void WriteDeltas(SaveWriter w, WorldSave s)
    {
        // Ids are naturally clustered (you clear trees around your base), so
        // most of these deltas are a single byte.
        w.UVar((uint)s.harvestedIds.Count);
        int previous = 0;
        foreach (int id in s.harvestedIds)
        {
            w.UVar((uint)Mathf.Max(0, id - previous));
            previous = id;
        }

        w.UVar((uint)s.partialHits.Count);
        foreach (SavedHits h in s.partialHits)
        {
            w.UVar((uint)Mathf.Max(0, h.id));
            w.UVar((uint)Mathf.Max(0, h.hits));
        }

        w.UVar((uint)s.oilLevels.Count);
        foreach (SavedOil o in s.oilLevels)
        {
            w.UVar((uint)Mathf.Max(0, o.id));
            w.Half(o.remaining);
        }
    }

    // ── Per-block payload flags ───────────────────────────────────────────────
    private const byte HasStacksBit = 1 << 0;
    private const byte HasFluidBit  = 1 << 1;
    private const byte HasFlagsBit  = 1 << 2;
    private const byte FlushBit     = 1 << 3;

    private static void WriteConstructs(SaveWriter w, WorldSave s, SavePalette p)
    {
        w.UVar((uint)s.constructs.Count);

        foreach (SavedConstruct c in s.constructs)
        {
            byte kind = (byte)((c.isDynamic ? 1 : 0) | (c.parentConstruct >= 0 ? 2 : 0));
            w.Byte(kind);

            if (c.parentConstruct >= 0)
            {
                // A mount child's pose comes from the mount, so none is stored.
                w.UVar((uint)c.parentConstruct);
                w.SVar(c.parentMountCell.x);
                w.SVar(c.parentMountCell.y);
                w.SVar(c.parentMountCell.z);
                w.Byte(c.parentMountFace == Vector3Int.zero ? NoDir : PackDir(c.parentMountFace));
            }
            else if (c.isDynamic)
            {
                w.Vec3(c.originPosition);
                w.Rotation(c.originRotation);
            }
            else
            {
                // Static: grid-aligned by invariant, so three varints is the
                // whole pose.
                w.SVar(c.originCell.x);
                w.SVar(c.originCell.y);
                w.SVar(c.originCell.z);
            }

            w.UVar((uint)c.blocks.Count);
            Vector3Int previous = Vector3Int.zero;

            foreach (SavedBlock b in c.blocks)
            {
                w.UVar((uint)p.ItemIndex(b.itemId));
                w.CellDelta(b.cell, previous);
                previous = b.cell;
                w.Rotation(b.rotation);

                byte flags = 0;
                if (b.flushMount) flags |= FlushBit;
                if (b.HasStacks)  flags |= HasStacksBit;
                if (b.HasFluid)   flags |= HasFluidBit;
                if (b.flags != 0) flags |= HasFlagsBit;
                w.Byte(flags);

                if (b.flushMount)
                {
                    // One of six unit directions — three bits would do, but a
                    // byte keeps the reader trivial and GZip eats the slack.
                    w.Byte(PackDir(b.faceDir));
                }

                if (flags == 0 || (flags & ~FlushBit) == 0) continue;

                // Length-prefixed so an unknown payload can be skipped whole.
                var payload = new SaveWriter();
                if (b.HasStacks)
                {
                    payload.UVar((uint)b.stacks.Count);
                    foreach (SavedStack st in b.stacks) WriteStack(payload, st, p);
                }
                if (b.HasFluid)
                {
                    payload.UVar((uint)p.FluidIndex(b.fluidId));
                    payload.Half(b.fluidAmount);
                }
                if (b.flags != 0) payload.UVar((uint)b.flags);

                w.Bytes(payload.ToArray());
            }
        }
    }

    /// <summary>
    /// The wiring graph, as an edge list.
    ///
    /// A creation has a handful of wires — an engine, two bearings, a seat — so
    /// there is nothing to gain from interning the endpoints into a table. Each
    /// edge is written once (WorldCapture dedupes by part index), so a wire
    /// costs about ten bytes and a whole vehicle's wiring costs a hundred.
    /// </summary>
    private static void WriteConnections(SaveWriter w, WorldSave s)
    {
        w.UVar((uint)s.connections.Count);

        foreach (SavedConnection c in s.connections)
        {
            WritePartRef(w, c.a);
            WritePartRef(w, c.b);
        }
    }

    private static void WritePartRef(SaveWriter w, SavedPartRef r)
    {
        w.UVar((uint)Mathf.Max(0, r.construct));
        w.SVar(r.cell.x);
        w.SVar(r.cell.y);
        w.SVar(r.cell.z);
        w.Byte(r.face == Vector3Int.zero ? NoDir : PackDir(r.face));
    }

    private static void ReadConnections(SaveReader r, WorldSave s)
    {
        int count = (int)r.UVar();
        s.connections = new List<SavedConnection>(count);

        for (int i = 0; i < count; i++)
            s.connections.Add(new SavedConnection
            {
                a = ReadPartRef(r),
                b = ReadPartRef(r),
            });
    }

    private static SavedPartRef ReadPartRef(SaveReader r)
    {
        var result = new SavedPartRef
        {
            construct = (int)r.UVar(),
            cell      = new Vector3Int(r.SVar(), r.SVar(), r.SVar()),
        };

        byte face = r.Byte();
        result.face = face == NoDir ? Vector3Int.zero : UnpackDir(face);
        return result;
    }

    // ── Farmland (v3) ─────────────────────────────────────────────────────────
    // A small crop-name table, then per tile: x and z as zigzag deltas from the
    // previous tile (a field of adjacent tiles is mostly 1-byte "+1"s), the crop
    // index (0 = bare soil), and growth/wetness as half floats.
    private static void WriteFarm(SaveWriter w, WorldSave s)
    {
        var names = new List<string>();
        var index = new Dictionary<string, int>();
        foreach (SavedFarmTile t in s.farmTiles)
            if (!string.IsNullOrEmpty(t.cropId) && !index.ContainsKey(t.cropId))
            {
                index[t.cropId] = names.Count + 1;
                names.Add(t.cropId);
            }

        w.UVar((uint)names.Count);
        foreach (string n in names) w.String(n);

        w.UVar((uint)s.farmTiles.Count);
        int px = 0, pz = 0;
        foreach (SavedFarmTile t in s.farmTiles)
        {
            w.SVar(t.x - px);
            w.SVar(t.z - pz);
            px = t.x; pz = t.z;

            int ci = string.IsNullOrEmpty(t.cropId) ? 0 : index[t.cropId];
            w.UVar((uint)ci);
            if (ci != 0) w.Half(Mathf.Clamp01(t.growth));
            w.Half(Mathf.Max(0f, t.wetSeconds));
        }
    }

    private static void ReadFarm(SaveReader r, WorldSave s)
    {
        int nameCount = (int)r.UVar();
        var names = new List<string>(nameCount);
        for (int i = 0; i < nameCount; i++) names.Add(r.String());

        int count = (int)r.UVar();
        s.farmTiles = new List<SavedFarmTile>(count);
        int px = 0, pz = 0;
        for (int i = 0; i < count; i++)
        {
            var t = new SavedFarmTile();
            t.x = px + r.SVar();
            t.z = pz + r.SVar();
            px = t.x; pz = t.z;

            int ci = (int)r.UVar();
            t.cropId = ci > 0 && ci <= names.Count ? names[ci - 1] : "";
            t.growth = ci != 0 ? r.Half() : 0f;
            t.wetSeconds = r.Half();
            s.farmTiles.Add(t);
        }
    }

    // ── Deployables (v4) ──────────────────────────────────────────────────────
    private static void WriteDeployables(SaveWriter w, WorldSave s)
    {
        w.UVar((uint)s.deployables.Count);
        foreach (SavedDeployable d in s.deployables)
        {
            w.String(d.itemId ?? "");
            w.Vec3(d.position);
            w.Half(d.yaw);
            w.Half(d.energy);

            int n = d.cargo?.Count ?? 0;
            w.UVar((uint)n);
            for (int i = 0; i < n; i++)
            {
                SavedStack st = d.cargo[i];
                if (st == null || st.IsEmpty) { w.String(""); continue; }
                w.String(st.itemId);
                w.UVar((uint)st.amount);
            }
        }
    }

    private static void ReadDeployables(SaveReader r, WorldSave s)
    {
        int count = (int)r.UVar();
        s.deployables = new List<SavedDeployable>(count);
        for (int i = 0; i < count; i++)
        {
            var d = new SavedDeployable
            {
                itemId = r.String(),
                position = r.Vec3(),
                yaw = r.Half(),
                energy = r.Half(),
            };
            int n = (int)r.UVar();
            if (n > 0) d.cargo = new List<SavedStack>(n);
            for (int k = 0; k < n; k++)
            {
                string id = r.String();
                d.cargo.Add(string.IsNullOrEmpty(id) ? null : new SavedStack(id, (int)r.UVar()));
            }
            s.deployables.Add(d);
        }
    }

    // ── Drones (v6): one entry per deployable, same order ─────────────────────
    private static void WriteDrones(SaveWriter w, WorldSave s)
    {
        foreach (SavedDeployable d in s.deployables)
        {
            w.String(d.name ?? "");
            w.Bool(d.hasPod);
            if (d.hasPod) { w.Vec3(d.podPosition); w.Bool(d.housed); }
            w.Vec3(d.origin ?? d.position);
            w.Bytes(d.script);
        }
    }

    private static void ReadDrones(SaveReader r, WorldSave s, int version)
    {
        foreach (SavedDeployable d in s.deployables)
        {
            d.name = r.String();
            d.hasPod = r.Bool();
            if (d.hasPod) { d.podPosition = r.Vec3(); d.housed = r.Bool(); }
            if (version >= 7) d.origin = r.Vec3();
            byte[] script = r.Bytes();
            d.script = script.Length > 0 ? script : null;
        }
    }

    private static void WriteAdmin(SaveWriter w, WorldSave s)
    {
        w.Bool(s.allowCheats);
        w.UVar((uint)s.ops.Count);
        foreach (string op in s.ops) w.String(op);
        w.String(s.gameRules ?? "");
    }

    private static void ReadAdmin(SaveReader r, WorldSave s)
    {
        s.allowCheats = r.Bool();
        int n = (int)r.UVar();
        s.ops = new List<string>(n);
        for (int i = 0; i < n; i++) s.ops.Add(r.String());
        s.gameRules = r.String();
    }

    private static void WriteFarmOS(SaveWriter w, WorldSave s)
    {
        w.UVar((uint)s.unlockIds.Count);
        foreach (string id in s.unlockIds) w.String(id);

        w.UVar((uint)s.files.Count);
        foreach (SavedFile f in s.files)
        {
            w.String(f.path);
            w.Bool(f.folder);
            if (!f.folder) w.String(f.content);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Read
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Reads only the plain header. This is what the world list calls, so
    /// showing ten saves never decompresses ten bodies.
    /// </summary>
    public static SaveHeader DecodeHeader(byte[] file, string slotId)
    {
        if (file == null || file.Length < 8) return null;
        for (int i = 0; i < Magic.Length; i++)
            if (file[i] != Magic[i]) return null;

        var r = new SaveReader(file);
        r.Skip(Magic.Length);
        int version = (int)r.UVar();
        if (version > WorldSave.Version) return null;

        byte[] headerBytes = r.Bytes();
        var h = new SaveReader(headerBytes);

        return new SaveHeader
        {
            slotId          = slotId,
            worldName       = h.String(),
            seed            = h.Int32(),
            difficulty      = (Difficulty)h.Byte(),
            savedAtUtcTicks = (long)h.UVar64(),
            playSeconds     = (int)h.UVar(),
            blockCount      = (int)h.UVar(),
            fileBytes       = file.Length,
        };
    }

    public static WorldSave Decode(byte[] file)
    {
        if (file == null || file.Length < 8) return null;
        for (int i = 0; i < Magic.Length; i++)
            if (file[i] != Magic[i])
            {
                Debug.LogError("[Save] Not a FarmOS world file.");
                return null;
            }

        var r = new SaveReader(file);
        r.Skip(Magic.Length);
        int version = (int)r.UVar();
        if (version > WorldSave.Version)
        {
            Debug.LogError($"[Save] World was saved by a newer version (v{version}, this build reads v{WorldSave.Version}).");
            return null;
        }

        byte[] headerBytes = r.Bytes();
        byte[] compressed  = r.Bytes();

        var save = new WorldSave();

        var h = new SaveReader(headerBytes);
        save.worldName       = h.String();
        save.seed            = h.Int32();
        save.difficulty      = (Difficulty)h.Byte();
        save.savedAtUtcTicks = (long)h.UVar64();
        save.playSeconds     = (int)h.UVar();

        SaveReader body = SaveReader.FromCompressed(compressed);
        var palette = SavePalette.Read(body);

        ReadPlayer(body, save, palette);
        ReadDeltas(body, save);
        ReadConstructs(body, save, palette);

        // v1 predates the wiring graph. Reading past the end of the stream would
        // quietly yield zero connections, which is the right answer — but being
        // explicit about it is what makes adding the NEXT section safe too.
        if (version >= 2) ReadConnections(body, save);

        ReadFarmOS(body, save);

        // v3: farmland. Appended last so every older section reads unchanged.
        if (version >= 3) ReadFarm(body, save);
        if (version >= 4) ReadDeployables(body, save);
        if (version >= 5) ReadAdmin(body, save);
        if (version >= 6) ReadDrones(body, save, version);
        else foreach (SavedDeployable d in save.deployables) d.podUnknown = true;

        return save;
    }

    private static void ReadPlayer(SaveReader r, WorldSave s, SavePalette p)
    {
        s.timeOfDay      = r.Half();
        s.playerPosition = r.Vec3();
        s.playerYaw      = r.Half();
        s.backpackTier   = (int)r.UVar();

        int count = (int)r.UVar();
        s.inventory = new List<SavedStack>(count);
        for (int i = 0; i < count; i++) s.inventory.Add(ReadStack(r, p));
    }

    private static SavedStack ReadStack(SaveReader r, SavePalette p)
    {
        int index = (int)r.UVar();
        if (index == 0) return null;
        return new SavedStack(p.ItemId(index), (int)r.UVar());
    }

    private static void ReadDeltas(SaveReader r, WorldSave s)
    {
        int count = (int)r.UVar();
        s.harvestedIds = new List<int>(count);
        int previous = 0;
        for (int i = 0; i < count; i++)
        {
            previous += (int)r.UVar();
            s.harvestedIds.Add(previous);
        }

        count = (int)r.UVar();
        s.partialHits = new List<SavedHits>(count);
        for (int i = 0; i < count; i++)
            s.partialHits.Add(new SavedHits { id = (int)r.UVar(), hits = (int)r.UVar() });

        count = (int)r.UVar();
        s.oilLevels = new List<SavedOil>(count);
        for (int i = 0; i < count; i++)
            s.oilLevels.Add(new SavedOil { id = (int)r.UVar(), remaining = r.Half() });
    }

    private static void ReadConstructs(SaveReader r, WorldSave s, SavePalette p)
    {
        int constructCount = (int)r.UVar();
        s.constructs = new List<SavedConstruct>(constructCount);

        for (int i = 0; i < constructCount; i++)
        {
            var c = new SavedConstruct();
            byte kind = r.Byte();
            c.isDynamic = (kind & 1) != 0;
            bool hasParent = (kind & 2) != 0;

            if (hasParent)
            {
                c.parentConstruct = (int)r.UVar();
                c.parentMountCell = new Vector3Int(r.SVar(), r.SVar(), r.SVar());
                byte face = r.Byte();
                c.parentMountFace = face == NoDir ? Vector3Int.zero : UnpackDir(face);
            }
            else if (c.isDynamic)
            {
                c.originPosition = r.Vec3();
                c.originRotation = r.Rotation();
            }
            else
            {
                c.originCell = new Vector3Int(r.SVar(), r.SVar(), r.SVar());
            }

            int blockCount = (int)r.UVar();
            c.blocks = new List<SavedBlock>(blockCount);
            Vector3Int previous = Vector3Int.zero;

            for (int b = 0; b < blockCount; b++)
            {
                var block = new SavedBlock();
                block.itemId   = p.ItemId((int)r.UVar());
                block.cell     = r.CellDelta(previous);
                previous       = block.cell;
                block.rotation = r.Rotation();

                byte flags = r.Byte();
                block.flushMount = (flags & FlushBit) != 0;
                if (block.flushMount) block.faceDir = UnpackDir(r.Byte());

                if ((flags & ~FlushBit) != 0)
                {
                    byte[] payloadBytes = r.Bytes();
                    var payload = new SaveReader(payloadBytes);

                    if ((flags & HasStacksBit) != 0)
                    {
                        int n = (int)payload.UVar();
                        block.stacks = new List<SavedStack>(n);
                        for (int k = 0; k < n; k++) block.stacks.Add(ReadStack(payload, p));
                    }
                    if ((flags & HasFluidBit) != 0)
                    {
                        block.fluidId     = p.FluidId((int)payload.UVar());
                        block.fluidAmount = payload.Half();
                    }
                    if ((flags & HasFlagsBit) != 0) block.flags = (int)payload.UVar();
                }

                c.blocks.Add(block);
            }

            s.constructs.Add(c);
        }
    }

    private static void ReadFarmOS(SaveReader r, WorldSave s)
    {
        int count = (int)r.UVar();
        s.unlockIds = new List<string>(count);
        for (int i = 0; i < count; i++) s.unlockIds.Add(r.String());

        count = (int)r.UVar();
        s.files = new List<SavedFile>(count);
        for (int i = 0; i < count; i++)
        {
            var f = new SavedFile { path = r.String(), folder = r.Bool() };
            if (!f.folder) f.content = r.String();
            s.files.Add(f);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Sorts blocks into a walk that keeps cell deltas tiny: rows along x,
    /// slices along z, layers along y. A wall built left-to-right then comes out
    /// as a run of +1 steps, which is one byte each.
    ///
    /// The tie-breakers past the cell are not decoration. A flush mount SHARES a
    /// cell with the block it is bolted to, so cells are not unique within a
    /// construct — and List.Sort is unstable, so cell-only ordering let two
    /// blocks swap places between two encodes of the same world. That made a
    /// save's bytes non-deterministic, which for a file living in a synced
    /// folder means a re-upload every time the game is opened. Ordering by
    /// (cell, is-mount, face, item) is a total order, so identical worlds
    /// produce identical files.
    /// </summary>
    private static int CompareCells(SavedBlock a, SavedBlock b)
    {
        int c = a.cell.y.CompareTo(b.cell.y); if (c != 0) return c;
        c     = a.cell.z.CompareTo(b.cell.z); if (c != 0) return c;
        c     = a.cell.x.CompareTo(b.cell.x); if (c != 0) return c;

        c = a.flushMount.CompareTo(b.flushMount); if (c != 0) return c;
        c = PackDir(a.faceDir).CompareTo(PackDir(b.faceDir)); if (c != 0) return c;
        return string.CompareOrdinal(a.itemId, b.itemId);
    }

    /// <summary>Written where a direction is absent (a mount that fills a cell).</summary>
    private const byte NoDir = 6;

    private static byte PackDir(Vector3Int d)
    {
        if (d == Vector3Int.right)   return 0;
        if (d == Vector3Int.left)    return 1;
        if (d == Vector3Int.up)      return 2;
        if (d == Vector3Int.down)    return 3;
        if (d == Vector3Int.forward) return 4;
        if (d == Vector3Int.back)    return 5;
        return 2; // a mount with no face is nonsense; "up" is the safe default
    }

    private static Vector3Int UnpackDir(byte b) => b switch
    {
        0 => Vector3Int.right,
        1 => Vector3Int.left,
        2 => Vector3Int.up,
        3 => Vector3Int.down,
        4 => Vector3Int.forward,
        _ => Vector3Int.back,
    };
}

/// <summary>
/// The id palette: every distinct item and fluid id in a save, written once.
///
/// Index 0 in each table is the EMPTY id, so "nothing here" costs a single zero
/// byte — which matters because a save is mostly empty inventory slots.
/// </summary>
public sealed class SavePalette
{
    private readonly List<string> items  = new();
    private readonly List<string> fluids = new();
    private readonly Dictionary<string, int> itemIndex  = new();
    private readonly Dictionary<string, int> fluidIndex = new();

    private SavePalette()
    {
        items.Add(string.Empty);  itemIndex[string.Empty]  = 0;
        fluids.Add(string.Empty); fluidIndex[string.Empty] = 0;
    }

    public static SavePalette Build(WorldSave save)
    {
        var p = new SavePalette();

        foreach (SavedStack s in save.inventory) p.AddItem(s?.itemId);

        foreach (SavedConstruct c in save.constructs)
            foreach (SavedBlock b in c.blocks)
            {
                p.AddItem(b.itemId);
                p.AddFluid(b.fluidId);
                if (b.stacks != null)
                    foreach (SavedStack s in b.stacks) p.AddItem(s?.itemId);
            }

        return p;
    }

    private void AddItem(string id)
    {
        if (string.IsNullOrEmpty(id) || itemIndex.ContainsKey(id)) return;
        itemIndex[id] = items.Count;
        items.Add(id);
    }

    private void AddFluid(string id)
    {
        if (string.IsNullOrEmpty(id) || fluidIndex.ContainsKey(id)) return;
        fluidIndex[id] = fluids.Count;
        fluids.Add(id);
    }

    public int ItemIndex(string id)
        => !string.IsNullOrEmpty(id) && itemIndex.TryGetValue(id, out int i) ? i : 0;

    public int FluidIndex(string id)
        => !string.IsNullOrEmpty(id) && fluidIndex.TryGetValue(id, out int i) ? i : 0;

    public string ItemId(int index)
        => index > 0 && index < items.Count ? items[index] : string.Empty;

    public string FluidId(int index)
        => index > 0 && index < fluids.Count ? fluids[index] : string.Empty;

    public void Write(SaveWriter w)
    {
        // Skip index 0 (the empty id) — the reader re-adds it.
        w.UVar((uint)(items.Count - 1));
        for (int i = 1; i < items.Count; i++) w.String(items[i]);

        w.UVar((uint)(fluids.Count - 1));
        for (int i = 1; i < fluids.Count; i++) w.String(fluids[i]);
    }

    public static SavePalette Read(SaveReader r)
    {
        var p = new SavePalette();

        int n = (int)r.UVar();
        for (int i = 0; i < n; i++) p.AddItem(r.String());

        n = (int)r.UVar();
        for (int i = 0; i < n; i++) p.AddFluid(r.String());

        return p;
    }
}
