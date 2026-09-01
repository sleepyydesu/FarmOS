// FarmOS — mini-Python lexer (indentation aware)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FarmOS.Scripting
{
    public enum TokType
    {
        Number, Str, Name, Keyword, Op,
        Newline, Indent, Dedent, EOF
    }

    public struct Token
    {
        public TokType Type;
        public string Text;
        public double Num;
        public int Line;

        public override string ToString() => $"{Type}:'{Text}'@{Line}";
    }

    /// <summary>Error thrown while lexing/parsing/running player code.</summary>
    public class PyError : Exception
    {
        public int Line;
        public PyError(string message, int line) : base(message) { Line = line; }
    }

    public class PyLexer
    {
        private static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "if","elif","else","while","for","in","def","return",
            "break","continue","pass","and","or","not","True","False","None"
        };

        private readonly string src;
        private int pos;
        private int line = 1;
        private readonly List<Token> toks = new List<Token>();
        private readonly Stack<int> indents = new Stack<int>();

        public PyLexer(string source)
        {
            src = source ?? "";
            indents.Push(0);
        }

        public List<Token> Tokenize()
        {
            bool atLineStart = true;
            int parenDepth = 0;

            while (pos < src.Length)
            {
                if (atLineStart && parenDepth == 0)
                {
                    atLineStart = false;
                    int indent = ReadIndent();
                    if (pos >= src.Length) break;
                    char look = src[pos];
                    if (look == '\n' || look == '\r' || look == '#')
                    {
                        // blank / comment-only line: consume to newline, emit nothing
                        SkipToEol();
                        ConsumeNewline();
                        atLineStart = true;
                        continue;
                    }
                    HandleIndent(indent);
                }

                char c = src[pos];

                if (c == '#') { SkipToEol(); continue; }

                if (c == '\r') { pos++; continue; }

                if (c == '\n')
                {
                    pos++;
                    if (parenDepth == 0)
                    {
                        AddSimple(TokType.Newline, "\\n");
                        line++;
                        atLineStart = true;
                    }
                    else line++;
                    continue;
                }

                if (c == ' ' || c == '\t') { pos++; continue; }

                if (c == '\\' && pos + 1 < src.Length && (src[pos + 1] == '\n' || src[pos + 1] == '\r'))
                {   // explicit line continuation
                    pos++;
                    if (pos < src.Length && src[pos] == '\r') pos++;
                    if (pos < src.Length && src[pos] == '\n') { pos++; line++; }
                    continue;
                }

                if (char.IsDigit(c) || (c == '.' && pos + 1 < src.Length && char.IsDigit(src[pos + 1])))
                { ReadNumber(); continue; }

                if (c == '"' || c == '\'') { ReadString(c); continue; }

                if (char.IsLetter(c) || c == '_') { ReadName(); continue; }

                if (c == '(' || c == '[') parenDepth++;
                if (c == ')' || c == ']') parenDepth = Math.Max(0, parenDepth - 1);

                ReadOperator();
            }

            // close out remaining indents
            if (toks.Count > 0 && toks[toks.Count - 1].Type != TokType.Newline)
                AddSimple(TokType.Newline, "\\n");
            while (indents.Peek() > 0)
            {
                indents.Pop();
                AddSimple(TokType.Dedent, "");
            }
            AddSimple(TokType.EOF, "");
            return toks;
        }

        // ────────────────────────────────────────────────────────────────
        private int ReadIndent()
        {
            int n = 0;
            while (pos < src.Length)
            {
                char c = src[pos];
                if (c == ' ') { n++; pos++; }
                else if (c == '\t') { n += 4; pos++; }
                else break;
            }
            return n;
        }

        private void HandleIndent(int indent)
        {
            int cur = indents.Peek();
            if (indent > cur)
            {
                indents.Push(indent);
                AddSimple(TokType.Indent, "");
            }
            else
            {
                while (indent < indents.Peek())
                {
                    indents.Pop();
                    AddSimple(TokType.Dedent, "");
                }
                if (indent != indents.Peek())
                    throw new PyError("Indentation doesn't match any outer level", line);
            }
        }

        private void SkipToEol()
        {
            while (pos < src.Length && src[pos] != '\n') pos++;
        }

        private void ConsumeNewline()
        {
            if (pos < src.Length && src[pos] == '\n') { pos++; line++; }
        }

        private void ReadNumber()
        {
            int start = pos;
            bool dot = false;
            while (pos < src.Length)
            {
                char c = src[pos];
                if (char.IsDigit(c)) pos++;
                else if (c == '.' && !dot) { dot = true; pos++; }
                else break;
            }
            string text = src.Substring(start, pos - start);
            double v = double.Parse(text, CultureInfo.InvariantCulture);
            toks.Add(new Token { Type = TokType.Number, Text = text, Num = v, Line = line });
        }

        private void ReadString(char quote)
        {
            pos++; // skip quote
            var sb = new StringBuilder();
            while (true)
            {
                if (pos >= src.Length || src[pos] == '\n')
                    throw new PyError("Unterminated string", line);
                char c = src[pos++];
                if (c == quote) break;
                if (c == '\\' && pos < src.Length)
                {
                    char e = src[pos++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case '\\': sb.Append('\\'); break;
                        case '\'': sb.Append('\''); break;
                        case '"': sb.Append('"'); break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            toks.Add(new Token { Type = TokType.Str, Text = sb.ToString(), Line = line });
        }

        private void ReadName()
        {
            int start = pos;
            while (pos < src.Length && (char.IsLetterOrDigit(src[pos]) || src[pos] == '_')) pos++;
            string text = src.Substring(start, pos - start);
            toks.Add(new Token
            {
                Type = Keywords.Contains(text) ? TokType.Keyword : TokType.Name,
                Text = text,
                Line = line
            });
        }

        private static readonly string[] TwoOrThree =
        {
            "**=","//=", "**","//","==","!=","<=",">=","+=","-=","*=","/=","%="
        };

        private void ReadOperator()
        {
            foreach (string op in TwoOrThree)
            {
                if (pos + op.Length <= src.Length && string.CompareOrdinal(src, pos, op, 0, op.Length) == 0)
                {
                    AddSimple(TokType.Op, op);
                    pos += op.Length;
                    return;
                }
            }
            char c = src[pos];
            if ("+-*/%()[]{},:.<>=".IndexOf(c) >= 0)
            {
                AddSimple(TokType.Op, c.ToString());
                pos++;
                return;
            }
            throw new PyError($"Unexpected character '{c}'", line);
        }

        private void AddSimple(TokType t, string text) =>
            toks.Add(new Token { Type = t, Text = text, Line = line });
    }
}
