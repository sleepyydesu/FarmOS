// FarmOS — mini-Python tree-walking interpreter.
// Runs on a background thread owned by ScriptRuntime; all game-world calls
// (move, sleep, …) are marshalled to the main thread as HostCalls.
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

    public class PyInterpreter
    {
        public readonly Dictionary<string, object> Globals = new Dictionary<string, object>();

        /// <summary>Called with each print() line.</summary>
        public Action<string> Output = _ => { };
        /// <summary>Returns true when a lockable function may be used.</summary>
        public Func<string, bool> IsUnlocked = _ => true;
        /// <summary>Cancellation checked between statements.</summary>
        public CancellationToken Cancel = CancellationToken.None;

        private long ops;
        private int callDepth;
        private const int MaxCallDepth = 200;

        public PyInterpreter()
        {
            RegisterCoreBuiltins();
        }

        public void RegisterHost(string name, string lockId, Func<object[], int, object> fn)
        {
            Globals[name] = new HostFunction { Name = name, LockId = lockId, Fn = fn };
        }

        public void Run(string source)
        {
            List<Stmt> program = PyParser.Parse(source);
            try { ExecBlock(program, Globals); }
            catch (ReturnSignal) { /* top-level return just ends the script */ }
            catch (BreakSignal) { throw new PyError("'break' outside a loop", 0); }
            catch (ContinueSignal) { throw new PyError("'continue' outside a loop", 0); }
        }

        // ── Statements ──────────────────────────────────────────────────
        private void ExecBlock(List<Stmt> body, Dictionary<string, object> env)
        {
            foreach (Stmt s in body) ExecStmt(s, env);
        }

        private void ExecStmt(Stmt s, Dictionary<string, object> env)
        {
            Tick();

            switch (s)
            {
                case ExprStmt e:
                    Eval(e.Value, env);
                    break;

                case AssignStmt a:
                    AssignTo(a.Target, Eval(a.Value, env), env);
                    break;

                case AugAssignStmt aug:
                    {
                        object cur = Eval(aug.Target, env);
                        object val = BinOp(aug.Op, cur, Eval(aug.Value, env), aug.Line);
                        AssignTo(aug.Target, val, env);
                        break;
                    }

                case IfStmt iff:
                    {
                        foreach (var (cond, body) in iff.Branches)
                        {
                            if (Truthy(Eval(cond, env))) { ExecBlock(body, env); return; }
                        }
                        if (iff.ElseBody != null) ExecBlock(iff.ElseBody, env);
                        break;
                    }

                case WhileStmt w:
                    while (Truthy(Eval(w.Cond, env)))
                    {
                        Tick();
                        try { ExecBlock(w.Body, env); }
                        catch (BreakSignal) { break; }
                        catch (ContinueSignal) { }
                    }
                    break;

                case ForStmt f:
                    {
                        object iterable = Eval(f.Iterable, env);
                        foreach (object item in Iterate(iterable, f.Line))
                        {
                            Tick();
                            env[f.Var] = item;
                            try { ExecBlock(f.Body, env); }
                            catch (BreakSignal) { goto doneFor; }
                            catch (ContinueSignal) { }
                        }
                    doneFor: break;
                    }

                case FuncDefStmt d:
                    env[d.Name] = new PyFunction { Name = d.Name, Params = d.Params, Body = d.Body };
                    break;

                case ReturnStmt r:
                    throw new ReturnSignal { Value = r.Value != null ? Eval(r.Value, env) : null };

                case BreakStmt _: throw BreakSignal.I;
                case ContinueStmt _: throw ContinueSignal.I;
                case PassStmt _: break;

                default:
                    throw new PyError("Unsupported statement", s.Line);
            }
        }

        private void AssignTo(Expr target, object value, Dictionary<string, object> env)
        {
            switch (target)
            {
                case NameExpr n:
                    env[n.Name] = value;
                    break;
                case IndexExpr ix:
                    {
                        object t = Eval(ix.Target, env);
                        object idx = Eval(ix.Index, env);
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
        private object Eval(Expr e, Dictionary<string, object> env)
        {
            Tick();

            switch (e)
            {
                case LiteralExpr lit: return lit.Value;

                case NameExpr n:
                    if (env.TryGetValue(n.Name, out object v)) return v;
                    if (!ReferenceEquals(env, Globals) && Globals.TryGetValue(n.Name, out object g)) return g;
                    throw new PyError($"Name '{n.Name}' is not defined", n.Line);

                case ListExpr le:
                    {
                        var list = new List<object>(le.Items.Count);
                        foreach (Expr item in le.Items) list.Add(Eval(item, env));
                        return list;
                    }

                case UnaryExpr u:
                    {
                        object o = Eval(u.Operand, env);
                        switch (u.Op)
                        {
                            case "-": return -AsNum(o, u.Line);
                            case "+": return AsNum(o, u.Line);
                            case "not": return !Truthy(o);
                        }
                        throw new PyError($"Unknown operator '{u.Op}'", u.Line);
                    }

                case BinaryExpr b:
                    return BinOp(b.Op, Eval(b.Left, env), Eval(b.Right, env), b.Line);

                case BoolExpr bo:
                    {
                        object left = Eval(bo.Left, env);
                        if (bo.Op == "and") return Truthy(left) ? Eval(bo.Right, env) : left;
                        return Truthy(left) ? left : Eval(bo.Right, env);
                    }

                case CompareExpr c:
                    {
                        object left = Eval(c.First, env);
                        for (int i = 0; i < c.Ops.Count; i++)
                        {
                            object right = Eval(c.Rest[i], env);
                            if (!Compare(c.Ops[i], left, right, c.Line)) return false;
                            left = right;
                        }
                        return true;
                    }

                case CallExpr call:
                    return EvalCall(call, env);

                case IndexExpr ix:
                    {
                        object t = Eval(ix.Target, env);
                        object idx = Eval(ix.Index, env);
                        if (t is List<object> list) return list[ToIndex(idx, list.Count, ix.Line)];
                        if (t is string str)
                        {
                            int i = ToIndex(idx, str.Length, ix.Line);
                            return str[i].ToString();
                        }
                        throw new PyError("This value can't be indexed", ix.Line);
                    }

                case AttrExpr at:
                    {
                        object t = Eval(at.Target, env);
                        return new BoundMethod { Target = t, Name = at.Name };
                    }

                default:
                    throw new PyError("Unsupported expression", e.Line);
            }
        }

        private object EvalCall(CallExpr call, Dictionary<string, object> env)
        {
            object callee = Eval(call.Callee, env);
            var args = new object[call.Args.Count];
            for (int i = 0; i < args.Length; i++) args[i] = Eval(call.Args[i], env);

            switch (callee)
            {
                case HostFunction hf:
                    if (hf.LockId != null && !IsUnlocked(hf.LockId))
                        throw new PyError(
                            $"{hf.Name}() is locked — open FarmOS > Upgrades to unlock it", call.Line);
                    return hf.Fn(args, call.Line);

                case PyFunction pf:
                    {
                        if (args.Length != pf.Params.Count)
                            throw new PyError(
                                $"{pf.Name}() takes {pf.Params.Count} argument(s) but {args.Length} given", call.Line);
                        if (++callDepth > MaxCallDepth)
                        {
                            callDepth--;
                            throw new PyError("Too much recursion", call.Line);
                        }
                        var local = new Dictionary<string, object>();
                        for (int i = 0; i < args.Length; i++) local[pf.Params[i]] = args[i];
                        try
                        {
                            ExecBlock(pf.Body, local);
                            return null;
                        }
                        catch (ReturnSignal r) { return r.Value; }
                        finally { callDepth--; }
                    }

                case BoundMethod bm:
                    return CallMethod(bm, args, call.Line);

                default:
                    throw new PyError($"{Repr(callee)} is not callable", call.Line);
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

        private IEnumerable<object> Iterate(object o, int line)
        {
            if (o is PyRange r)
            {
                if (r.Step > 0)
                    for (double i = r.Start; i < r.Stop; i += r.Step) yield return i;
                else
                    for (double i = r.Start; i > r.Stop; i += r.Step) yield return i;
                yield break;
            }
            if (o is List<object> list)
            {
                foreach (object item in list) yield return item;
                yield break;
            }
            if (o is string s)
            {
                foreach (char c in s) yield return c.ToString();
                yield break;
            }
            throw new PyError($"Can't loop over {TypeName(o)}", line);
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
