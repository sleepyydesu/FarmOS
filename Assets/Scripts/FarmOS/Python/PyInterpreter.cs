// FarmOS — mini-Python tree-walking interpreter.
// Runs on a background thread owned by ScriptRuntime; all game-world calls
// (move, sleep, …) are marshalled to the main thread as HostCalls.
//
// A running script can be SAVED and carried on later (PyInterpreter.State.cs).
// For that the interpreter keeps its own record of where it is, a Frame per
// function being executed:
//   Path     which statement, in which nested block, and where a for loop is;
//   Results  what the names, items and calls in the current statement gave so
//            far. Carrying on runs that statement again from its start, but
//            everything already in Results is handed back instead of being done
//            twice, up to the call the script was waiting in.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace FarmOS.Scripting
{
    // ── Runtime value helper types ──────────────────────────────────────
    public class PyFunction
    {
        public string Name;
        public List<string> Params;
        public List<Stmt> Body;
        public int DefId;                         // Node.Id of its def statement
        public override string ToString() => $"<function {Name}>";
    }

    public class HostFunction
    {
        public string Name;                       // python-visible name
        public string LockId;                     // null = always available
        public Func<object[], int, object> Fn;    // (args, line) -> result
        public override string ToString() => $"<built-in {Name}>";
    }

    public class BoundMethod
    {
        public object Target;
        public string Name;
        public override string ToString() => $"<method {Name}>";
    }

    public struct PyRange
    {
        public double Start, Stop, Step;
    }

    // control-flow signals
    internal class BreakSignal : Exception { public static readonly BreakSignal I = new BreakSignal(); }
    internal class ContinueSignal : Exception { public static readonly ContinueSignal I = new ContinueSignal(); }
    internal class ReturnSignal : Exception { public object Value; }

    /// <summary>One block being executed: the statement it is at, and the state of an if / while / for there.</summary>
    internal sealed class BlockPos
    {
        public int Index;        // statement in the block
        public int Stage;        // if: the branch taken, -1 = else
        public object Iter;      // for: what is being looped over
        public double IterPos;   // for: the current number (range) or index
    }

    internal struct Done { public int Id; public object Value; }

    /// <summary>One function being executed (the first frame is the script itself).</summary>
    internal sealed class Frame
    {
        public int DefId = -1;
        public Dictionary<string, object> Env;
        public readonly List<BlockPos> Path = new List<BlockPos>();
        public readonly List<Done> Results = new List<Done>();
        /// <summary>Results before this have been used. Behind the end only while carrying on from a save.</summary>
        public int Used;

        public void Clear() { Results.Clear(); Used = 0; }

        /// <summary>This node was already worked out before the save.</summary>
        public bool Take(int id, out object value)
        {
            if (Used < Results.Count && Results[Used].Id == id) { value = Results[Used++].Value; return true; }
            value = null;
            return false;
        }

        /// <summary>Record a node's value; it stands for everything worked out inside it since <paramref name="mark"/>.</summary>
        public object Put(int mark, int id, object value)
        {
            if (mark < Results.Count) Results.RemoveRange(mark, Results.Count - mark);
            Results.Add(new Done { Id = id, Value = value });
            Used = Results.Count;
            return value;
        }
    }

    public partial class PyInterpreter
    {
        public readonly Dictionary<string, object> Globals = new Dictionary<string, object>();

        /// <summary>Called with each print() line.</summary>
        public Action<string> Output = _ => { };
        /// <summary>Returns true when a lockable function may be used.</summary>
        public Func<string, bool> IsUnlocked = _ => true;
        /// <summary>Cancellation checked between statements.</summary>
        public CancellationToken Cancel = CancellationToken.None;

        private long ops;
        private readonly List<Frame> frames = new List<Frame>();
        private int active;                       // frames in use; more than that are waiting to be carried on
        private Dictionary<int, FuncDefStmt> defs = new Dictionary<int, FuncDefStmt>();
        private const int MaxCallDepth = 200;

        public PyInterpreter()
        {
            RegisterCoreBuiltins();
        }

        public void RegisterHost(string name, string lockId, Func<object[], int, object> fn)
        {
            Globals[name] = new HostFunction { Name = name, LockId = lockId, Fn = fn };
        }

        /// <param name="state">From Snapshot(): carry on from there. Null = start at the top.</param>
        public void Run(string source, byte[] state = null)
        {
            List<Stmt> program = PyParser.Parse(source, out defs);
            frames.Clear();
            if (state != null) ReadState(state);
            if (frames.Count == 0) frames.Add(new Frame { Env = Globals });
            active = 1;
            try { ExecBlock(program, frames[0], 0); }
            catch (ReturnSignal) { /* top-level return just ends the script */ }
            catch (BreakSignal) { throw new PyError("'break' outside a loop", 0); }
            catch (ContinueSignal) { throw new PyError("'continue' outside a loop", 0); }
            finally { frames.Clear(); active = 0; }
        }

        // ── Statements ──────────────────────────────────────────────────
        private void ExecBlock(List<Stmt> body, Frame f, int depth)
        {
            // The path is only already this deep when carrying on from a save.
            bool resume = depth < f.Path.Count;
            if (!resume) f.Path.Add(new BlockPos());
            BlockPos pos = f.Path[depth];
            try
            {
                for (int i = pos.Index; i < body.Count; i++)
                {
                    pos.Index = i;
                    bool inside = resume && depth + 1 < f.Path.Count;   // it was in this statement's own block
                    if (!resume) f.Clear();
                    ExecStmt(body[i], f, depth, pos, inside);
                    resume = false;
                }
            }
            finally { f.Path.RemoveRange(depth, f.Path.Count - depth); }
        }

        private void ExecStmt(Stmt s, Frame f, int depth, BlockPos pos, bool inside)
        {
            Tick();
            if (!inside && PauseRequested) Park();

            switch (s)
            {
                case ExprStmt e:
                    Eval(e.Value, f);
                    break;

                case AssignStmt a:
                    AssignTo(a.Target, Eval(a.Value, f), f);
                    break;

                case AugAssignStmt aug:
                    {
                        object cur = Eval(aug.Target, f);
                        object val = BinOp(aug.Op, cur, Eval(aug.Value, f), aug.Line);
                        AssignTo(aug.Target, val, f);
                        break;
                    }

                case IfStmt iff:
                    {
                        if (!inside)
                        {
                            pos.Stage = -1;
                            for (int k = 0; k < iff.Branches.Count; k++)
                                if (Truthy(Eval(iff.Branches[k].cond, f))) { pos.Stage = k; break; }
                        }
                        List<Stmt> body = pos.Stage >= 0 ? iff.Branches[pos.Stage].body : iff.ElseBody;
                        if (body != null) ExecBlock(body, f, depth + 1);
                        break;
                    }

                case WhileStmt w:
                    for (bool first = true; ; first = false)
                    {
                        if (!(first && inside))
                        {
                            if (!first) f.Clear();
                            if (!Truthy(Eval(w.Cond, f))) break;
                            Tick();
                        }
                        try { ExecBlock(w.Body, f, depth + 1); }
                        catch (BreakSignal) { break; }
                        catch (ContinueSignal) { }
                    }
                    break;

                case ForStmt loop:
                    {
                        if (!inside)
                        {
                            pos.Iter = Eval(loop.Iterable, f);
                            pos.IterPos = pos.Iter is PyRange start ? start.Start : 0;
                        }
                        for (bool first = true; ; first = false)
                        {
                            if (!(first && inside))
                            {
                                if (!first) pos.IterPos += pos.Iter is PyRange step ? step.Step : 1;
                                if (!Current(pos, loop.Line, out object item)) break;
                                Tick();
                                f.Env[loop.Var] = item;
                            }
                            try { ExecBlock(loop.Body, f, depth + 1); }
                            catch (BreakSignal) { break; }
                            catch (ContinueSignal) { }
                        }
                        pos.Iter = null;
                        break;
                    }

                case FuncDefStmt d:
                    f.Env[d.Name] = MakeFunction(d);
                    break;

                case ReturnStmt r:
                    throw new ReturnSignal { Value = r.Value != null ? Eval(r.Value, f) : null };

                case BreakStmt _: throw BreakSignal.I;
                case ContinueStmt _: throw ContinueSignal.I;
                case PassStmt _: break;

                default:
                    throw new PyError("Unsupported statement", s.Line);
            }
        }

        private static PyFunction MakeFunction(FuncDefStmt d) =>
            new PyFunction { Name = d.Name, Params = d.Params, Body = d.Body, DefId = d.Id };

        /// <summary>The item a for loop is at. False = past the end.</summary>
        private static bool Current(BlockPos pos, int line, out object item)
        {
            item = null;
            switch (pos.Iter)
            {
                case PyRange r:
                    if (r.Step > 0 ? pos.IterPos >= r.Stop : pos.IterPos <= r.Stop) return false;
                    item = pos.IterPos;
                    return true;
                case List<object> list:
                    if (pos.IterPos >= list.Count) return false;
                    item = list[(int)pos.IterPos];
                    return true;
                case string s:
                    if (pos.IterPos >= s.Length) return false;
                    item = s[(int)pos.IterPos].ToString();
                    return true;
                default:
                    throw new PyError($"Can't loop over {TypeName(pos.Iter)}", line);
            }
        }

        private void AssignTo(Expr target, object value, Frame f)
        {
            switch (target)
            {
                case NameExpr n:
                    f.Env[n.Name] = value;
                    break;
                case IndexExpr ix:
                    {
                        object t = Eval(ix.Target, f);
                        object idx = Eval(ix.Index, f);
                        if (t is List<object> list)
                        {
                            int i = ToIndex(idx, list.Count, ix.Line);
                            list[i] = value;
                        }
                        else throw new PyError("Only list items can be assigned by index", ix.Line);
                        break;
                    }
                default:
                    throw new PyError("Invalid assignment target", target.Line);
            }
        }

        // ── Expressions ─────────────────────────────────────────────────
        private object Eval(Expr e, Frame f)
        {
            Tick();

            switch (e)
            {
                case LiteralExpr lit: return lit.Value;

                case NameExpr n:
                    if (f.Take(n.Id, out object knownName)) return knownName;
                    if (f.Env.TryGetValue(n.Name, out object v)) return f.Put(f.Used, n.Id, v);
                    if (!ReferenceEquals(f.Env, Globals) && Globals.TryGetValue(n.Name, out object g)) return f.Put(f.Used, n.Id, g);
                    throw new PyError($"Name '{n.Name}' is not defined", n.Line);

                case ListExpr le:
                    {
                        var list = new List<object>(le.Items.Count);
                        foreach (Expr item in le.Items) list.Add(Eval(item, f));
                        return list;
                    }

                case UnaryExpr u:
                    {
                        object o = Eval(u.Operand, f);
                        switch (u.Op)
                        {
                            case "-": return -AsNum(o, u.Line);
                            case "+": return AsNum(o, u.Line);
                            case "not": return !Truthy(o);
                        }
                        throw new PyError($"Unknown operator '{u.Op}'", u.Line);
                    }

                case BinaryExpr b:
                    return BinOp(b.Op, Eval(b.Left, f), Eval(b.Right, f), b.Line);

                case BoolExpr bo:
                    {
                        object left = Eval(bo.Left, f);
                        if (bo.Op == "and") return Truthy(left) ? Eval(bo.Right, f) : left;
                        return Truthy(left) ? left : Eval(bo.Right, f);
                    }

                case CompareExpr c:
                    {
                        object left = Eval(c.First, f);
                        for (int i = 0; i < c.Ops.Count; i++)
                        {
                            object right = Eval(c.Rest[i], f);
                            if (!Compare(c.Ops[i], left, right, c.Line)) return false;
                            left = right;
                        }
                        return true;
                    }

                case CallExpr call:
                    return EvalCall(call, f);

                case IndexExpr ix:
                    {
                        if (f.Take(ix.Id, out object known)) return known;
                        int mark = f.Used;
                        object t = Eval(ix.Target, f);
                        object idx = Eval(ix.Index, f);
                        if (t is List<object> list) return f.Put(mark, ix.Id, list[ToIndex(idx, list.Count, ix.Line)]);
                        if (t is string str)
                        {
                            int i = ToIndex(idx, str.Length, ix.Line);
                            return f.Put(mark, ix.Id, str[i].ToString());
                        }
                        throw new PyError("This value can't be indexed", ix.Line);
                    }

                case AttrExpr at:
                    {
                        object t = Eval(at.Target, f);
                        return new BoundMethod { Target = t, Name = at.Name };
                    }

                default:
                    throw new PyError("Unsupported expression", e.Line);
            }
        }

        private object EvalCall(CallExpr call, Frame f)
        {
            if (f.Take(call.Id, out object known)) return known;
            int mark = f.Used;
            object callee = Eval(call.Callee, f);
            var args = new object[call.Args.Count];
            for (int i = 0; i < args.Length; i++) args[i] = Eval(call.Args[i], f);

            switch (callee)
            {
                case HostFunction hf:
                    if (hf.LockId != null && !IsUnlocked(hf.LockId))
                        throw new PyError(
                            $"{hf.Name}() is locked — open FarmOS > Upgrades to unlock it", call.Line);
                    return f.Put(mark, call.Id, hf.Fn(args, call.Line));

                case PyFunction pf:
                    {
                        if (args.Length != pf.Params.Count)
                            throw new PyError(
                                $"{pf.Name}() takes {pf.Params.Count} argument(s) but {args.Length} given", call.Line);
                        return f.Put(mark, call.Id, CallFunction(pf, args, call.Line));
                    }

                case BoundMethod bm:
                    return f.Put(mark, call.Id, CallMethod(bm, args, call.Line));

                default:
                    throw new PyError($"{Repr(callee)} is not callable", call.Line);
            }
        }

        private object CallFunction(PyFunction pf, object[] args, int line)
        {
            if (active >= MaxCallDepth) throw new PyError("Too much recursion", line);

            // Carrying on from a save: the script was inside this very call.
            Frame f = active < frames.Count && frames[active].DefId == pf.DefId ? frames[active] : null;
            if (f == null)
            {
                if (active < frames.Count) frames.RemoveRange(active, frames.Count - active);
                f = new Frame { DefId = pf.DefId, Env = new Dictionary<string, object>() };
                for (int i = 0; i < args.Length; i++) f.Env[pf.Params[i]] = args[i];
                frames.Add(f);
            }

            active++;
            try
            {
                ExecBlock(pf.Body, f, 0);
                return null;
            }
            catch (ReturnSignal r) { return r.Value; }
            finally
            {
                active--;
                frames.RemoveRange(active, frames.Count - active);
            }
        }

        // ── Built-in methods on str / list ──────────────────────────────
        private object CallMethod(BoundMethod bm, object[] args, int line)
        {
            if (bm.Target is List<object> list)
            {
                switch (bm.Name)
                {
                    case "append": Need(args, 1, "append", line); list.Add(args[0]); return null;
                    case "pop":
                        if (list.Count == 0) throw new PyError("pop from empty list", line);
                        if (args.Length == 0) { object last = list[list.Count - 1]; list.RemoveAt(list.Count - 1); return last; }
                        { int i = ToIndex(args[0], list.Count, line); object o = list[i]; list.RemoveAt(i); return o; }
                    case "insert":
                        Need(args, 2, "insert", line);
                        { int i = (int)AsNum(args[0], line); i = Math.Max(0, Math.Min(list.Count, i)); list.Insert(i, args[1]); return null; }
                    case "remove":
                        Need(args, 1, "remove", line);
                        for (int i = 0; i < list.Count; i++)
                            if (ValueEquals(list[i], args[0])) { list.RemoveAt(i); return null; }
                        throw new PyError("value not in list", line);
                    case "reverse": list.Reverse(); return null;
                    case "index":
                        Need(args, 1, "index", line);
                        for (int i = 0; i < list.Count; i++)
                            if (ValueEquals(list[i], args[0])) return (double)i;
                        throw new PyError("value not in list", line);
                }
            }
            if (bm.Target is string s)
            {
                switch (bm.Name)
                {
                    case "upper": return s.ToUpperInvariant();
                    case "lower": return s.ToLowerInvariant();
                    case "strip": return s.Trim();
                    case "replace":
                        Need(args, 2, "replace", line);
                        return s.Replace(AsStr(args[0], line), AsStr(args[1], line));
                    case "split":
                        {
                            string sep = args.Length > 0 ? AsStr(args[0], line) : null;
                            var parts = sep == null
                                ? s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                                : s.Split(new[] { sep }, StringSplitOptions.None);
                            var outList = new List<object>();
                            foreach (string p in parts) outList.Add(p);
                            return outList;
                        }
                    case "join":
                        {
                            Need(args, 1, "join", line);
                            if (!(args[0] is List<object> items))
                                throw new PyError("join() needs a list", line);
                            var sb = new StringBuilder();
                            for (int i = 0; i < items.Count; i++)
                            {
                                if (i > 0) sb.Append(s);
                                sb.Append(Str(items[i]));
                            }
                            return sb.ToString();
                        }
                }
            }
            throw new PyError($"Unknown method '.{bm.Name}()' for {TypeName(bm.Target)}", line);
        }

        private static void Need(object[] args, int n, string name, int line)
        {
            if (args.Length != n) throw new PyError($"{name}() takes {n} argument(s)", line);
        }

        // ── Core builtins ───────────────────────────────────────────────
        private void RegisterCoreBuiltins()
        {
            RegisterHost("print", null, (a, ln) =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < a.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(Str(a[i]));
                }
                Output(sb.ToString());
                return null;
            });

            RegisterHost("range", null, (a, ln) =>
            {
                double start = 0, stop, step = 1;
                if (a.Length == 1) stop = AsNum(a[0], ln);
                else if (a.Length == 2) { start = AsNum(a[0], ln); stop = AsNum(a[1], ln); }
                else if (a.Length == 3) { start = AsNum(a[0], ln); stop = AsNum(a[1], ln); step = AsNum(a[2], ln); }
                else throw new PyError("range() takes 1 to 3 arguments", ln);
                if (step == 0) throw new PyError("range() step can't be 0", ln);
                return new PyRange { Start = start, Stop = stop, Step = step };
            });

            RegisterHost("len", null, (a, ln) =>
            {
                Need(a, 1, "len", ln);
                if (a[0] is string s) return (double)s.Length;
                if (a[0] is List<object> l) return (double)l.Count;
                throw new PyError($"len() not supported for {TypeName(a[0])}", ln);
            });

            RegisterHost("str", null, (a, ln) => { Need(a, 1, "str", ln); return Str(a[0]); });
            RegisterHost("int", null, (a, ln) =>
            {
                Need(a, 1, "int", ln);
                if (a[0] is string si)
                {
                    if (double.TryParse(si.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        return Math.Truncate(d);
                    throw new PyError($"Can't convert '{si}' to int", ln);
                }
                return Math.Truncate(AsNum(a[0], ln));
            });
            RegisterHost("float", null, (a, ln) =>
            {
                Need(a, 1, "float", ln);
                if (a[0] is string sf)
                {
                    if (double.TryParse(sf.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        return d;
                    throw new PyError($"Can't convert '{sf}' to float", ln);
                }
                return AsNum(a[0], ln);
            });
            RegisterHost("abs", null, (a, ln) => { Need(a, 1, "abs", ln); return Math.Abs(AsNum(a[0], ln)); });
            RegisterHost("round", null, (a, ln) =>
            {
                if (a.Length == 1) return Math.Round(AsNum(a[0], ln));
                if (a.Length == 2) return Math.Round(AsNum(a[0], ln), (int)AsNum(a[1], ln));
                throw new PyError("round() takes 1 or 2 arguments", ln);
            });
            RegisterHost("min", null, (a, ln) => MinMax(a, ln, true));
            RegisterHost("max", null, (a, ln) => MinMax(a, ln, false));
            RegisterHost("type", null, (a, ln) => { Need(a, 1, "type", ln); return TypeName(a[0]); });
        }

        private object MinMax(object[] a, int ln, bool min)
        {
            IEnumerable<object> items;
            if (a.Length == 1 && a[0] is List<object> l)
            {
                if (l.Count == 0) throw new PyError("empty list", ln);
                items = l;
            }
            else if (a.Length >= 2) items = a;
            else throw new PyError("min()/max() needs at least 2 values or a list", ln);

            object best = null;
            foreach (object o in items)
            {
                if (best == null) { best = o; continue; }
                bool less = Compare("<", o, best, ln);
                if (less == min) best = o;
            }
            return best;
        }

        // ── Operators & helpers ─────────────────────────────────────────
        private object BinOp(string op, object l, object r, int line)
        {
            if (op == "+")
            {
                if (l is string || r is string)
                {
                    if (l is string ls && r is string rs) return ls + rs;
                    throw new PyError($"Can't add {TypeName(l)} and {TypeName(r)} — use str() to convert", line);
                }
                if (l is List<object> la && r is List<object> lb)
                {
                    var merged = new List<object>(la); merged.AddRange(lb); return merged;
                }
                return AsNum(l, line) + AsNum(r, line);
            }
            if (op == "*")
            {
                if (l is string s && r is double n) return RepeatStr(s, n, line);
                if (r is string s2 && l is double n2) return RepeatStr(s2, n2, line);
                if (l is List<object> list && r is double ln2) return RepeatList(list, ln2, line);
                return AsNum(l, line) * AsNum(r, line);
            }

            double a = AsNum(l, line), b = AsNum(r, line);
            switch (op)
            {
                case "-": return a - b;
                case "/":
                    if (b == 0) throw new PyError("Division by zero", line);
                    return a / b;
                case "//":
                    if (b == 0) throw new PyError("Division by zero", line);
                    return Math.Floor(a / b);
                case "%":
                    if (b == 0) throw new PyError("Division by zero", line);
                    double m = a % b;
                    if (m != 0 && (m < 0) != (b < 0)) m += b;   // python-style modulo
                    return m;
                case "**": return Math.Pow(a, b);
            }
            throw new PyError($"Unknown operator '{op}'", line);
        }

        private static string RepeatStr(string s, double n, int line)
        {
            int k = (int)n;
            if (k < 0) k = 0;
            if ((long)k * s.Length > 100000) throw new PyError("Repeated string too long", line);
            var sb = new StringBuilder();
            for (int i = 0; i < k; i++) sb.Append(s);
            return sb.ToString();
        }

        private static List<object> RepeatList(List<object> l, double n, int line)
        {
            int k = (int)n;
            if (k < 0) k = 0;
            if ((long)k * l.Count > 100000) throw new PyError("Repeated list too long", line);
            var outL = new List<object>();
            for (int i = 0; i < k; i++) outL.AddRange(l);
            return outL;
        }

        private bool Compare(string op, object l, object r, int line)
        {
            switch (op)
            {
                case "==": return ValueEquals(l, r);
                case "!=": return !ValueEquals(l, r);
                case "in":
                    if (r is string rs) return rs.Contains(AsStr(l, line));
                    if (r is List<object> rl)
                    {
                        foreach (object o in rl) if (ValueEquals(o, l)) return true;
                        return false;
                    }
                    throw new PyError($"'in' not supported for {TypeName(r)}", line);
            }

            if (l is string sl && r is string sr)
            {
                int c = string.CompareOrdinal(sl, sr);
                switch (op)
                {
                    case "<": return c < 0;
                    case ">": return c > 0;
                    case "<=": return c <= 0;
                    case ">=": return c >= 0;
                }
            }

            double a = AsNum(l, line), b = AsNum(r, line);
            switch (op)
            {
                case "<": return a < b;
                case ">": return a > b;
                case "<=": return a <= b;
                case ">=": return a >= b;
            }
            throw new PyError($"Unknown comparison '{op}'", line);
        }

        public static bool ValueEquals(object l, object r)
        {
            if (l == null && r == null) return true;
            if (l == null || r == null) return false;
            if (l is double a && r is double b) return a == b;
            if (l is bool ba && r is bool bb) return ba == bb;
            if (l is bool lb2 && r is double rd2) return (lb2 ? 1.0 : 0.0) == rd2;
            if (l is double ld2 && r is bool rb2) return ld2 == (rb2 ? 1.0 : 0.0);
            if (l is string ls && r is string rs) return ls == rs;
            if (l is List<object> la && r is List<object> lb)
            {
                if (la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++)
                    if (!ValueEquals(la[i], lb[i])) return false;
                return true;
            }
            return ReferenceEquals(l, r);
        }

        public static bool Truthy(object o)
        {
            if (o == null) return false;
            if (o is bool b) return b;
            if (o is double d) return d != 0;
            if (o is string s) return s.Length > 0;
            if (o is List<object> l) return l.Count > 0;
            return true;
        }

        public static double AsNum(object o, int line)
        {
            if (o is double d) return d;
            if (o is bool b) return b ? 1 : 0;
            throw new PyError($"Expected a number, got {TypeName(o)}", line);
        }

        public static string AsStr(object o, int line)
        {
            if (o is string s) return s;
            throw new PyError($"Expected a string, got {TypeName(o)}", line);
        }

        private static int ToIndex(object idx, int count, int line)
        {
            int i = (int)AsNum(idx, line);
            if (i < 0) i += count;
            if (i < 0 || i >= count) throw new PyError("Index out of range", line);
            return i;
        }

        public static string TypeName(object o)
        {
            if (o == null) return "None";
            if (o is double) return "number";
            if (o is bool) return "bool";
            if (o is string) return "str";
            if (o is List<object>) return "list";
            if (o is PyFunction || o is HostFunction || o is BoundMethod) return "function";
            if (o is PyRange) return "range";
            return o.GetType().Name;
        }

        public static string Str(object o)
        {
            if (o == null) return "None";
            if (o is bool b) return b ? "True" : "False";
            if (o is double d)
            {
                if (d == Math.Truncate(d) && Math.Abs(d) < 1e15)
                    return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("G10", CultureInfo.InvariantCulture);
            }
            if (o is string s) return s;
            if (o is List<object> list)
            {
                var sb = new StringBuilder("[");
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Repr(list[i]));
                }
                return sb.Append(']').ToString();
            }
            return o.ToString();
        }

        public static string Repr(object o)
        {
            if (o is string s) return "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
            return Str(o);
        }

        private void Tick()
        {
            ops++;
            if ((ops & 0x3FFFF) == 0)          // every ~260k ops
            {
                Cancel.ThrowIfCancellationRequested();
                Thread.Sleep(1);               // keep a runaway loop from pinning a core
            }
            if ((ops & 0xFFF) == 0)
                Cancel.ThrowIfCancellationRequested();
        }
    }
}
