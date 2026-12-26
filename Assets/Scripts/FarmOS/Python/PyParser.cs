// FarmOS — mini-Python recursive-descent parser
using System.Collections.Generic;

namespace FarmOS.Scripting
{
    public class PyParser
    {
        private readonly List<Token> toks;
        private int pos;

        public PyParser(List<Token> tokens) { toks = tokens; }

        public static List<Stmt> Parse(string source) => Parse(source, out _);

        /// <param name="defs">Every def in the source, by its node id.</param>
        public static List<Stmt> Parse(string source, out Dictionary<int, FuncDefStmt> defs)
        {
            Node.NextId = 0;
            var lexer = new PyLexer(source);
            var parser = new PyParser(lexer.Tokenize());
            List<Stmt> program = parser.ParseProgram();
            defs = parser.defs;
            return program;
        }

        private readonly Dictionary<int, FuncDefStmt> defs = new Dictionary<int, FuncDefStmt>();

        // ────────────────────────────────────────────────────────────────
        private Token Cur => toks[pos];
        private Token Next => toks[pos + 1 < toks.Count ? pos + 1 : pos];

        private bool IsOp(string text) => Cur.Type == TokType.Op && Cur.Text == text;
        private bool IsKw(string text) => Cur.Type == TokType.Keyword && Cur.Text == text;

        private Token Eat()
        {
            Token t = Cur;
            if (t.Type != TokType.EOF) pos++;
            return t;
        }

        private Token Expect(TokType type, string what)
        {
            if (Cur.Type != type)
                throw new PyError($"Expected {what}, got '{Cur.Text}'", Cur.Line);
            return Eat();
        }

        private void ExpectOp(string op)
        {
            if (!IsOp(op))
                throw new PyError($"Expected '{op}', got '{Cur.Text}'", Cur.Line);
            Eat();
        }

        private void ExpectKw(string kw)
        {
            if (!IsKw(kw))
                throw new PyError($"Expected '{kw}', got '{Cur.Text}'", Cur.Line);
            Eat();
        }

        // ── Program / blocks ────────────────────────────────────────────
        public List<Stmt> ParseProgram()
        {
            var stmts = new List<Stmt>();
            while (Cur.Type != TokType.EOF)
            {
                if (Cur.Type == TokType.Newline) { Eat(); continue; }
                stmts.Add(ParseStatement());
            }
            return stmts;
        }

        private List<Stmt> ParseBlock()
        {
            ExpectOp(":");
            Expect(TokType.Newline, "newline after ':'");
            Expect(TokType.Indent, "an indented block");
            var body = new List<Stmt>();
            while (Cur.Type != TokType.Dedent && Cur.Type != TokType.EOF)
            {
                if (Cur.Type == TokType.Newline) { Eat(); continue; }
                body.Add(ParseStatement());
            }
            if (Cur.Type == TokType.Dedent) Eat();
            if (body.Count == 0)
                throw new PyError("Empty block", Cur.Line);
            return body;
        }

        // ── Statements ──────────────────────────────────────────────────
        private Stmt ParseStatement()
        {
            int ln = Cur.Line;

            if (Cur.Type == TokType.Keyword)
            {
                switch (Cur.Text)
                {
                    case "if": return ParseIf();
                    case "while": return ParseWhile();
                    case "for": return ParseFor();
                    case "def": return ParseDef();
                    case "return":
                        {
                            Eat();
                            Expr v = null;
                            if (Cur.Type != TokType.Newline) v = ParseExpr();
                            EndStatement();
                            return new ReturnStmt { Value = v, Line = ln };
                        }
                    case "break": Eat(); EndStatement(); return new BreakStmt { Line = ln };
                    case "continue": Eat(); EndStatement(); return new ContinueStmt { Line = ln };
                    case "pass": Eat(); EndStatement(); return new PassStmt { Line = ln };
                }
            }

            // expression / assignment
            Expr expr = ParseExpr();

            if (IsOp("="))
            {
                Eat();
                Expr value = ParseExpr();
                EndStatement();
                ValidateTarget(expr);
                return new AssignStmt { Target = expr, Value = value, Line = ln };
            }

            foreach (string aug in AugOps)
            {
                if (IsOp(aug))
                {
                    Eat();
                    Expr value = ParseExpr();
                    EndStatement();
                    ValidateTarget(expr);
                    return new AugAssignStmt { Target = expr, Op = aug.Substring(0, aug.Length - 1), Value = value, Line = ln };
                }
            }

            EndStatement();
            return new ExprStmt { Value = expr, Line = ln };
        }

        private static readonly string[] AugOps = { "+=", "-=", "*=", "/=", "%=", "//=", "**=" };

        private void ValidateTarget(Expr e)
        {
            if (!(e is NameExpr) && !(e is IndexExpr))
                throw new PyError("Can't assign to this expression", e.Line);
        }

        private void EndStatement()
        {
            if (Cur.Type == TokType.Newline) { Eat(); return; }
            if (Cur.Type == TokType.EOF || Cur.Type == TokType.Dedent) return;
            throw new PyError($"Unexpected '{Cur.Text}'", Cur.Line);
        }

        private Stmt ParseIf()
        {
            int ln = Cur.Line;
            var node = new IfStmt { Line = ln };
            ExpectKw("if");
            Expr cond = ParseExpr();
            node.Branches.Add((cond, ParseBlock()));

            while (IsKw("elif"))
            {
                Eat();
                Expr c = ParseExpr();
                node.Branches.Add((c, ParseBlock()));
            }
            if (IsKw("else"))
            {
                Eat();
                node.ElseBody = ParseBlock();
            }
            return node;
        }

        private Stmt ParseWhile()
        {
            int ln = Cur.Line;
            ExpectKw("while");
            Expr cond = ParseExpr();
            return new WhileStmt { Cond = cond, Body = ParseBlock(), Line = ln };
        }

        private Stmt ParseFor()
        {
            int ln = Cur.Line;
            ExpectKw("for");
            Token name = Expect(TokType.Name, "a loop variable name");
            ExpectKw("in");
            Expr iterable = ParseExpr();
            return new ForStmt { Var = name.Text, Iterable = iterable, Body = ParseBlock(), Line = ln };
        }

        private Stmt ParseDef()
        {
            int ln = Cur.Line;
            ExpectKw("def");
            Token name = Expect(TokType.Name, "a function name");
            var node = new FuncDefStmt { Name = name.Text, Line = ln };
            ExpectOp("(");
            if (!IsOp(")"))
            {
                while (true)
                {
                    Token p = Expect(TokType.Name, "a parameter name");
                    node.Params.Add(p.Text);
                    if (IsOp(",")) { Eat(); continue; }
                    break;
                }
            }
            ExpectOp(")");
            node.Body = ParseBlock();
            defs[node.Id] = node;
            return node;
        }

        // ── Expressions (precedence climbing) ───────────────────────────
        private Expr ParseExpr() => ParseOr();

        private Expr ParseOr()
        {
            Expr left = ParseAnd();
            while (IsKw("or"))
            {
                int ln = Cur.Line; Eat();
                left = new BoolExpr { Op = "or", Left = left, Right = ParseAnd(), Line = ln };
            }
            return left;
        }

        private Expr ParseAnd()
        {
            Expr left = ParseNot();
            while (IsKw("and"))
            {
                int ln = Cur.Line; Eat();
                left = new BoolExpr { Op = "and", Left = left, Right = ParseNot(), Line = ln };
            }
            return left;
        }

        private Expr ParseNot()
        {
            if (IsKw("not"))
            {
                int ln = Cur.Line; Eat();
                return new UnaryExpr { Op = "not", Operand = ParseNot(), Line = ln };
            }
            return ParseComparison();
        }

        private static readonly string[] CmpOps = { "==", "!=", "<", ">", "<=", ">=" };

        private Expr ParseComparison()
        {
            Expr first = ParseAddSub();
            CompareExpr cmp = null;
            while (true)
            {
                string found = null;
                foreach (string op in CmpOps)
                    if (IsOp(op)) { found = op; break; }
                bool isIn = IsKw("in");
                if (found == null && !isIn) break;

                int ln = Cur.Line;
                Eat();
                if (cmp == null) cmp = new CompareExpr { First = first, Line = ln };
                cmp.Ops.Add(isIn ? "in" : found);
                cmp.Rest.Add(ParseAddSub());
            }
            return (Expr)cmp ?? first;
        }

        private Expr ParseAddSub()
        {
            Expr left = ParseMulDiv();
            while (IsOp("+") || IsOp("-"))
            {
                string op = Cur.Text; int ln = Cur.Line; Eat();
                left = new BinaryExpr { Op = op, Left = left, Right = ParseMulDiv(), Line = ln };
            }
            return left;
        }

        private Expr ParseMulDiv()
        {
            Expr left = ParseUnary();
            while (IsOp("*") || IsOp("/") || IsOp("//") || IsOp("%"))
            {
                string op = Cur.Text; int ln = Cur.Line; Eat();
                left = new BinaryExpr { Op = op, Left = left, Right = ParseUnary(), Line = ln };
            }
            return left;
        }

        private Expr ParseUnary()
        {
            if (IsOp("-") || IsOp("+"))
            {
                string op = Cur.Text; int ln = Cur.Line; Eat();
                return new UnaryExpr { Op = op, Operand = ParseUnary(), Line = ln };
            }
            return ParsePower();
        }

        private Expr ParsePower()
        {
            Expr left = ParsePostfix();
            if (IsOp("**"))
            {
                int ln = Cur.Line; Eat();
                // right-associative
                return new BinaryExpr { Op = "**", Left = left, Right = ParseUnary(), Line = ln };
            }
            return left;
        }

        private Expr ParsePostfix()
        {
            Expr e = ParseAtom();
            while (true)
            {
                if (IsOp("("))
                {
                    int ln = Cur.Line; Eat();
                    var call = new CallExpr { Callee = e, Line = ln };
                    if (!IsOp(")"))
                    {
                        while (true)
                        {
                            call.Args.Add(ParseExpr());
                            if (IsOp(",")) { Eat(); continue; }
                            break;
                        }
                    }
                    ExpectOp(")");
                    e = call;
                }
                else if (IsOp("["))
                {
                    int ln = Cur.Line; Eat();
                    Expr idx = ParseExpr();
                    ExpectOp("]");
                    e = new IndexExpr { Target = e, Index = idx, Line = ln };
                }
                else if (IsOp("."))
                {
                    int ln = Cur.Line; Eat();
                    Token name = Expect(TokType.Name, "a name after '.'");
                    e = new AttrExpr { Target = e, Name = name.Text, Line = ln };
                }
                else break;
            }
            return e;
        }

        private Expr ParseAtom()
        {
            int ln = Cur.Line;

            if (Cur.Type == TokType.Number)
            {
                Token t = Eat();
                return new LiteralExpr { Value = t.Num, Line = ln };
            }
            if (Cur.Type == TokType.Str)
            {
                Token t = Eat();
                return new LiteralExpr { Value = t.Text, Line = ln };
            }
            if (Cur.Type == TokType.Name)
            {
                Token t = Eat();
                return new NameExpr { Name = t.Text, Line = ln };
            }
            if (Cur.Type == TokType.Keyword)
            {
                switch (Cur.Text)
                {
                    case "True": Eat(); return new LiteralExpr { Value = true, Line = ln };
                    case "False": Eat(); return new LiteralExpr { Value = false, Line = ln };
                    case "None": Eat(); return new LiteralExpr { Value = null, Line = ln };
                }
            }
            if (IsOp("("))
            {
                Eat();
                Expr inner = ParseExpr();
                ExpectOp(")");
                return inner;
            }
            if (IsOp("["))
            {
                Eat();
                var list = new ListExpr { Line = ln };
                if (!IsOp("]"))
                {
                    while (true)
                    {
                        list.Items.Add(ParseExpr());
                        if (IsOp(",")) { Eat(); if (IsOp("]")) break; continue; }
                        break;
                    }
                }
                ExpectOp("]");
                return list;
            }

            throw new PyError($"Unexpected '{(Cur.Type == TokType.Newline ? "end of line" : Cur.Text)}'", ln);
        }
    }
}
