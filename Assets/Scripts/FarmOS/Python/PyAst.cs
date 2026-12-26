// FarmOS — mini-Python AST nodes
using System.Collections.Generic;

namespace FarmOS.Scripting
{
    public abstract class Node
    {
        public int Line;

        /// <summary>
        /// Numbered in the order the parser makes them, so the same source always
        /// gives the same numbers: that is how a saved script finds its place again.
        /// </summary>
        public readonly int Id = NextId++;
        [System.ThreadStatic] internal static int NextId;
    }

    // ── Expressions ─────────────────────────────────────────────────────
    public abstract class Expr : Node { }

    public class LiteralExpr : Expr { public object Value; }          // double | string | bool | null
    public class NameExpr : Expr { public string Name; }
    public class ListExpr : Expr { public List<Expr> Items = new List<Expr>(); }

    public class UnaryExpr : Expr { public string Op; public Expr Operand; }        // - not
    public class BinaryExpr : Expr { public string Op; public Expr Left, Right; }   // + - * / // % **
    public class BoolExpr : Expr { public string Op; public Expr Left, Right; }     // and or (short-circuit)
    public class CompareExpr : Expr                                                  // a < b <= c ...
    {
        public Expr First;
        public List<string> Ops = new List<string>();
        public List<Expr> Rest = new List<Expr>();
    }

    public class CallExpr : Expr { public Expr Callee; public List<Expr> Args = new List<Expr>(); }
    public class IndexExpr : Expr { public Expr Target, Index; }
    public class AttrExpr : Expr { public Expr Target; public string Name; }

    // ── Statements ──────────────────────────────────────────────────────
    public abstract class Stmt : Node { }

    public class ExprStmt : Stmt { public Expr Value; }
    public class AssignStmt : Stmt { public Expr Target; public Expr Value; }        // name / index target
    public class AugAssignStmt : Stmt { public Expr Target; public string Op; public Expr Value; }

    public class IfStmt : Stmt
    {
        public List<(Expr cond, List<Stmt> body)> Branches = new List<(Expr, List<Stmt>)>();
        public List<Stmt> ElseBody;                                                   // may be null
    }

    public class WhileStmt : Stmt { public Expr Cond; public List<Stmt> Body; }
    public class ForStmt : Stmt { public string Var; public Expr Iterable; public List<Stmt> Body; }

    public class FuncDefStmt : Stmt
    {
        public string Name;
        public List<string> Params = new List<string>();
        public List<Stmt> Body;
    }

    public class ReturnStmt : Stmt { public Expr Value; }                             // may be null
    public class BreakStmt : Stmt { }
    public class ContinueStmt : Stmt { }
    public class PassStmt : Stmt { }
}
