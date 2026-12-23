// FarmOS — saving a running script and carrying it on.
//
// WriteState puts down every Frame (see PyInterpreter.cs) and every value the
// script can reach. Lists are written once and referred to after that, so two
// names for the same list are still the same list afterwards. ReadState is the
// reverse; the source has to be the same text, because statements and functions
// are found by their node numbers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace FarmOS.Scripting
{
    public partial class PyInterpreter
    {
        private const byte StateVersion = 1;

        /// <summary>Held by the script thread whenever it is actually running.</summary>
        internal readonly object RunLock = new object();
        /// <summary>Set by the main thread: stop at the next statement and let go of RunLock.</summary>
        internal volatile bool PauseRequested;
        internal bool HasPlace => frames.Count > 0 && frames[0].Path.Count > 0;

        private void Park()
        {
            Monitor.Exit(RunLock);
            try
            {
                while (PauseRequested)
                {
                    Cancel.ThrowIfCancellationRequested();
                    Thread.Sleep(1);
                }
            }
            finally { Monitor.Enter(RunLock); }
        }

        // ── Writing ─────────────────────────────────────────────────────
        internal byte[] WriteState()
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream, Encoding.UTF8);
            var lists = new Dictionary<object, int>(ByReference.I);

            w.Write(StateVersion);
            w.Write(frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                Frame f = frames[i];
                w.Write(f.DefId);

                var vars = new List<KeyValuePair<string, object>>();
                foreach (var kv in f.Env)
                    if (!(i == 0 && kv.Value is HostFunction h && h.Name == kv.Key)) vars.Add(kv);   // built-ins are there anyway
                w.Write(vars.Count);
                foreach (var kv in vars) { w.Write(kv.Key); WriteValue(w, kv.Value, lists); }

                w.Write(f.Path.Count);
                foreach (BlockPos p in f.Path)
                {
                    w.Write(p.Index); w.Write(p.Stage); w.Write(p.IterPos);
                    WriteValue(w, p.Iter, lists);
                }

                w.Write(f.Results.Count);
                foreach (Done d in f.Results) { w.Write(d.Id); WriteValue(w, d.Value, lists); }
            }
            w.Flush();
            return stream.ToArray();
        }

        private static void WriteValue(BinaryWriter w, object o, Dictionary<object, int> lists)
        {
            switch (o)
            {
                case null: w.Write((byte)0); break;
                case bool b: w.Write((byte)(b ? 1 : 2)); break;
                case double d: w.Write((byte)3); w.Write(d); break;
                case string s: w.Write((byte)4); w.Write(s); break;
                case List<object> list:
                    if (lists.TryGetValue(list, out int id)) { w.Write((byte)6); w.Write(id); break; }
                    lists[list] = lists.Count;
                    w.Write((byte)5);
                    w.Write(list.Count);
                    foreach (object item in list) WriteValue(w, item, lists);
                    break;
                case PyRange r: w.Write((byte)7); w.Write(r.Start); w.Write(r.Stop); w.Write(r.Step); break;
                case HostFunction h: w.Write((byte)8); w.Write(h.Name); break;
                case PyFunction f: w.Write((byte)9); w.Write(f.DefId); break;
                case BoundMethod m: w.Write((byte)10); w.Write(m.Name); WriteValue(w, m.Target, lists); break;
                default: throw new InvalidDataException("Can't save a " + o.GetType().Name);
            }
        }

        // ── Reading ─────────────────────────────────────────────────────
        private void ReadState(byte[] state)
        {
            using var r = new BinaryReader(new MemoryStream(state), Encoding.UTF8);
            var lists = new List<List<object>>();
            var host = new Dictionary<string, object>(Globals);
            var made = new Dictionary<int, PyFunction>();

            if (r.ReadByte() != StateVersion) throw new InvalidDataException("saved by another version");
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                var f = new Frame { DefId = r.ReadInt32(), Env = i == 0 ? Globals : new Dictionary<string, object>() };
                for (int n = r.ReadInt32(); n > 0; n--) { string name = r.ReadString(); f.Env[name] = ReadValue(r, lists, host, made); }
                for (int n = r.ReadInt32(); n > 0; n--)
                    f.Path.Add(new BlockPos
                    {
                        Index = r.ReadInt32(), Stage = r.ReadInt32(), IterPos = r.ReadDouble(),
                        Iter = ReadValue(r, lists, host, made),
                    });
                for (int n = r.ReadInt32(); n > 0; n--)
                    f.Results.Add(new Done { Id = r.ReadInt32(), Value = ReadValue(r, lists, host, made) });
                frames.Add(f);
            }
        }

        private object ReadValue(BinaryReader r, List<List<object>> lists, Dictionary<string, object> host, Dictionary<int, PyFunction> made)
        {
            byte tag = r.ReadByte();
            switch (tag)
            {
                case 0: return null;
                case 1: return true;
                case 2: return false;
                case 3: return r.ReadDouble();
                case 4: return r.ReadString();
                case 5:
                    {
                        int n = r.ReadInt32();
                        var list = new List<object>(n);
                        lists.Add(list);   // before its items: a list can hold itself
                        for (int i = 0; i < n; i++) list.Add(ReadValue(r, lists, host, made));
                        return list;
                    }
                case 6: return lists[r.ReadInt32()];
                case 7: return new PyRange { Start = r.ReadDouble(), Stop = r.ReadDouble(), Step = r.ReadDouble() };
                case 8: { string name = r.ReadString(); return host.TryGetValue(name, out object fn) ? fn : null; }
                case 9:
                    {
                        int id = r.ReadInt32();
                        if (made.TryGetValue(id, out PyFunction f)) return f;
                        return made[id] = MakeFunction(defs[id]);
                    }
                case 10: { string name = r.ReadString(); return new BoundMethod { Name = name, Target = ReadValue(r, lists, host, made) }; }
                default: throw new InvalidDataException("unknown value " + tag);
            }
        }

        private sealed class ByReference : IEqualityComparer<object>
        {
            public static readonly ByReference I = new ByReference();
            bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
            int IEqualityComparer<object>.GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }
    }
}
