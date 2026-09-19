// Scripts/Save/SaveIO.cs
//
// The byte-level layer the whole save format is built on. Everything here
// exists for one reason: a FarmOS world save has to be small enough to sit in
// a cloud-synced folder, the way a Scrap Mechanic blueprint does.
//
// The size does NOT come from compression. It comes from never writing a
// number wider than it needs to be:
//
//   • VARINTS — a block count of 12 costs one byte, not four. Cell coordinates
//     are written as ZIGZAG varints of the DELTA from the previous block, so a
//     solid wall of 400 blocks is ~400 bytes of coordinates instead of 4800.
//   • PALETTES — item ids are strings ("Item_WoodBlock"). Each distinct id is
//     written once into a palette; every block then refers to it by a varint
//     index. A 5000-block base mentions maybe 20 item types.
//   • QUANTISED ROTATIONS — a block on a grid has 24 possible orientations, so
//     one byte covers it. Only genuinely off-axis rotations (wheels, bearings
//     mid-turn) fall back to a packed quaternion.
//   • HALF FLOATS — a fluid level or a player position does not need 32 bits
//     of precision to be indistinguishable on reload.
//
// GZip on top of that is the last ~40%, not the main event. The point of
// building it this way is that the file stays small even when it cannot be
// compressed further.
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

/// <summary>Append-only binary writer with varint and quantised primitives.</summary>
public sealed class SaveWriter
{
    private readonly MemoryStream stream = new();

    public int Length => (int)stream.Length;

    public byte[] ToArray() => stream.ToArray();

    // ── Raw ───────────────────────────────────────────────────────────────────

    public void Byte(byte value) => stream.WriteByte(value);

    public void Bool(bool value) => stream.WriteByte(value ? (byte)1 : (byte)0);

    public void Bytes(byte[] data)
    {
        UVar(data == null ? 0 : (uint)data.Length);
        if (data != null && data.Length > 0) stream.Write(data, 0, data.Length);
    }

    // ── Varints ───────────────────────────────────────────────────────────────

    /// <summary>Unsigned LEB128. 0-127 costs one byte.</summary>
    public void UVar(uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    /// <summary>
    /// Signed varint via zigzag: -1,1,-2,2 map to 1,2,3,4. This is what makes
    /// coordinate DELTAS cheap — a step of -1 costs one byte, same as +1.
    /// </summary>
    public void SVar(int value) => UVar((uint)((value << 1) ^ (value >> 31)));

    public void UVar64(ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    // ── Fixed-width ───────────────────────────────────────────────────────────

    public void Int32(int value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 24));
    }

    public void Float(float value) => Int32(HalfFloat.FloatBits(value));

    /// <summary>16-bit float. Enough for fluid levels and angles.</summary>
    public void Half(float value)
    {
        ushort h = HalfFloat.Pack(value);
        stream.WriteByte((byte)h);
        stream.WriteByte((byte)(h >> 8));
    }

    public void String(string value)
    {
        if (string.IsNullOrEmpty(value)) { UVar(0); return; }
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        UVar((uint)utf8.Length);
        stream.Write(utf8, 0, utf8.Length);
    }

    // ── Composites ────────────────────────────────────────────────────────────

    /// <summary>A grid cell relative to the previous one — the delta trick.</summary>
    public void CellDelta(Vector3Int cell, Vector3Int previous)
    {
        SVar(cell.x - previous.x);
        SVar(cell.y - previous.y);
        SVar(cell.z - previous.z);
    }

    public void Vec3Half(Vector3 v)
    {
        Half(v.x); Half(v.y); Half(v.z);
    }

    /// <summary>
    /// Full precision position. Used only for the handful of world poses in a
    /// save (player, free dynamic constructs) where a half-float's ~0.03m error
    /// at world-edge coordinates would be visible.
    /// </summary>
    public void Vec3(Vector3 v)
    {
        Float(v.x); Float(v.y); Float(v.z);
    }

    /// <summary>
    /// One byte when the rotation is one of the 24 grid orientations — which it
    /// is for virtually every placed block — and 8 bytes when it is not (marker,
    /// which component was dropped, then three signed shorts).
    /// </summary>
    public void Rotation(Quaternion q)
    {
        int index = GridOrientations.IndexOf(q);
        if (index >= 0) { Byte((byte)index); return; }

        Byte(GridOrientations.FreeMarker);
        // Smallest-three: drop the largest component, store the other three as
        // signed shorts scaled by sqrt(2), plus which one was dropped.
        Quaternion n = Normalised(q);
        float[] c = { n.x, n.y, n.z, n.w };
        int largest = 0;
        for (int i = 1; i < 4; i++)
            if (Mathf.Abs(c[i]) > Mathf.Abs(c[largest])) largest = i;

        float sign = c[largest] < 0f ? -1f : 1f;
        Byte((byte)largest);

        const float Scale = 32767f / 0.7071068f;
        for (int i = 0; i < 4; i++)
        {
            if (i == largest) continue;
            short s = (short)Mathf.Clamp(Mathf.RoundToInt(c[i] * sign * Scale), -32767, 32767);
            Byte((byte)s);
            Byte((byte)(s >> 8));
        }
    }

    private static Quaternion Normalised(Quaternion q)
    {
        float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        if (m < 1e-6f) return Quaternion.identity;
        return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
    }

    // ── Compression ───────────────────────────────────────────────────────────

    /// <summary>GZip the payload. The final ~40% on top of the encoding work.</summary>
    public byte[] ToCompressed()
    {
        byte[] raw = ToArray();
        using var output = new MemoryStream();
        // Fully qualified: UnityEngine has a CompressionLevel of its own (for
        // mesh/audio import), so the bare name is ambiguous here.
        using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true))
            gzip.Write(raw, 0, raw.Length);
        return output.ToArray();
    }
}

/// <summary>Mirror of <see cref="SaveWriter"/>. Reads must mirror writes exactly.</summary>
public sealed class SaveReader
{
    private readonly byte[] data;
    private int at;

    public SaveReader(byte[] bytes) => data = bytes ?? Array.Empty<byte>();

    public bool AtEnd => at >= data.Length;
    public int  Position => at;
    public int  Length => data.Length;

    public byte Byte() => at < data.Length ? data[at++] : (byte)0;

    public bool Bool() => Byte() != 0;

    public byte[] Bytes()
    {
        int len = (int)UVar();
        if (len <= 0) return Array.Empty<byte>();
        var buf = new byte[len];
        Buffer.BlockCopy(data, at, buf, 0, Mathf.Min(len, data.Length - at));
        at += len;
        return buf;
    }

    public uint UVar()
    {
        uint result = 0;
        int shift = 0;
        while (at < data.Length)
        {
            byte b = data[at++];
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
            if (shift > 35) break;
        }
        return result;
    }

    public int SVar()
    {
        uint raw = UVar();
        return (int)(raw >> 1) ^ -(int)(raw & 1);
    }

    public ulong UVar64()
    {
        ulong result = 0;
        int shift = 0;
        while (at < data.Length)
        {
            byte b = data[at++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
            if (shift > 70) break;
        }
        return result;
    }

    public int Int32()
    {
        int v = Byte();
        v |= Byte() << 8;
        v |= Byte() << 16;
        v |= Byte() << 24;
        return v;
    }

    public float Float() => HalfFloat.FloatFromBits(Int32());

    public float Half()
    {
        ushort h = Byte();
        h |= (ushort)(Byte() << 8);
        return HalfFloat.Unpack(h);
    }

    public string String()
    {
        int len = (int)UVar();
        if (len <= 0) return string.Empty;
        len = Mathf.Min(len, data.Length - at);
        string s = Encoding.UTF8.GetString(data, at, len);
        at += len;
        return s;
    }

    public Vector3Int CellDelta(Vector3Int previous)
        => new(previous.x + SVar(), previous.y + SVar(), previous.z + SVar());

    public Vector3 Vec3Half() => new(Half(), Half(), Half());

    public Vector3 Vec3() => new(Float(), Float(), Float());

    public Quaternion Rotation()
    {
        byte marker = Byte();
        if (marker != GridOrientations.FreeMarker) return GridOrientations.At(marker);

        int largest = Byte();
        const float Scale = 0.7071068f / 32767f;
        float[] c = new float[4];
        float sumSq = 0f;
        for (int i = 0; i < 4; i++)
        {
            if (i == largest) continue;
            short s = (short)(Byte() | (Byte() << 8));
            c[i] = s * Scale;
            sumSq += c[i] * c[i];
        }
        c[largest] = Mathf.Sqrt(Mathf.Max(0f, 1f - sumSq));
        return new Quaternion(c[0], c[1], c[2], c[3]);
    }

    /// <summary>Skips <paramref name="count"/> bytes — used to walk past a block
    /// payload written by a newer version of the game.</summary>
    public void Skip(int count) => at = Mathf.Min(data.Length, at + Mathf.Max(0, count));

    public static SaveReader FromCompressed(byte[] compressed)
    {
        using var input  = new MemoryStream(compressed);
        using var gzip   = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return new SaveReader(output.ToArray());
    }
}

/// <summary>
/// The 24 rotations that map a cube onto itself.
///
/// A placed block is axis-aligned in its construct's grid, so its rotation is
/// always one of these — which is why a rotation costs ONE BYTE in a save
/// instead of sixteen. The table is built once from 6 facings × 4 spins rather
/// than typed out, so it cannot drift out of sync with itself.
/// </summary>
public static class GridOrientations
{
    /// <summary>Written in place of an index when a rotation is genuinely off-grid.</summary>
    public const byte FreeMarker = 0xFF;

    private static Quaternion[] table;

    /// <summary>Angular tolerance for calling a rotation "on grid", in degrees.</summary>
    private const float Tolerance = 0.75f;

    public static Quaternion[] Table => table ??= Build();

    public static Quaternion At(int index)
    {
        var t = Table;
        return index >= 0 && index < t.Length ? t[index] : Quaternion.identity;
    }

    /// <summary>Index of the matching grid orientation, or -1 when off-grid.</summary>
    public static int IndexOf(Quaternion q)
    {
        var t = Table;
        int best = -1;
        float bestAngle = Tolerance;

        for (int i = 0; i < t.Length; i++)
        {
            float angle = Quaternion.Angle(q, t[i]);
            if (angle < bestAngle) { bestAngle = angle; best = i; }
        }
        return best;
    }

    private static Quaternion[] Build()
    {
        Vector3[] facings =
        {
            Vector3.forward, Vector3.back,
            Vector3.right,   Vector3.left,
            Vector3.up,      Vector3.down,
        };

        var built = new Quaternion[24];
        int n = 0;

        foreach (Vector3 forward in facings)
        {
            // Any perpendicular will do as the starting "up"; the four spins
            // around the facing then cover that facing's whole orbit.
            Vector3 seed = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.9f
                ? Vector3.forward
                : Vector3.up;

            for (int k = 0; k < 4; k++)
            {
                Vector3 up = Quaternion.AngleAxis(90f * k, forward) * seed;
                built[n++] = Quaternion.LookRotation(forward, up);
            }
        }

        // Identity must be index 0: it is by far the most common rotation, and
        // keeping it at 0 means the byte stream is full of zeros, which is
        // exactly what GZip collapses best.
        int identity = 0;
        for (int i = 0; i < built.Length; i++)
            if (Quaternion.Angle(built[i], Quaternion.identity) < Tolerance) { identity = i; break; }

        (built[0], built[identity]) = (built[identity], built[0]);
        return built;
    }
}

/// <summary>
/// Float bit twiddling, written out rather than taken from the runtime.
///
/// BitConverter.SingleToInt32Bits and Mathf.FloatToHalf both exist, and both
/// have moved between .NET profiles and Unity versions. A save format is the
/// last place to depend on an API that might not be there — the arithmetic is
/// twenty lines and cannot change underneath the file format.
/// </summary>
internal static class HalfFloat
{
    // ── 32-bit ────────────────────────────────────────────────────────────────

    public static int FloatBits(float value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24);
    }

    public static float FloatFromBits(int bits)
    {
        var bytes = new byte[4]
        {
            (byte)bits, (byte)(bits >> 8), (byte)(bits >> 16), (byte)(bits >> 24),
        };
        if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return BitConverter.ToSingle(bytes, 0);
    }

    // ── 16-bit (IEEE 754 binary16) ────────────────────────────────────────────

    public static ushort Pack(float value)
    {
        int bits     = FloatBits(value);
        int sign     = (bits >> 16) & 0x8000;
        int exponent = ((bits >> 23) & 0xFF) - 127 + 15;
        int mantissa = bits & 0x007FFFFF;

        if (exponent >= 0x1F)                       // overflow / inf / NaN
            return (ushort)(sign | 0x7BFF);         // clamp to the largest finite half

        if (exponent <= 0)                          // subnormal or zero
        {
            if (exponent < -10) return (ushort)sign;
            mantissa |= 0x00800000;
            int shift = 14 - exponent;
            return (ushort)(sign | (mantissa >> shift));
        }

        return (ushort)(sign | (exponent << 10) | (mantissa >> 13));
    }

    public static float Unpack(ushort half)
    {
        int sign     = (half >> 15) & 0x1;
        int exponent = (half >> 10) & 0x1F;
        int mantissa = half & 0x3FF;

        int bits;
        if (exponent == 0)
        {
            if (mantissa == 0) bits = sign << 31;   // zero
            else
            {
                // Subnormal: renormalise into a 32-bit exponent.
                exponent = 1;
                while ((mantissa & 0x400) == 0) { mantissa <<= 1; exponent--; }
                mantissa &= 0x3FF;
                bits = (sign << 31) | ((exponent - 15 + 127) << 23) | (mantissa << 13);
            }
        }
        else if (exponent == 0x1F)
        {
            bits = (sign << 31) | (0xFF << 23) | (mantissa << 13);   // inf / NaN
        }
        else
        {
            bits = (sign << 31) | ((exponent - 15 + 127) << 23) | (mantissa << 13);
        }

        return FloatFromBits(bits);
    }
}
