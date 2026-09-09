using System;
using System.Collections.Generic;
using System.Globalization;
using LogicMath = Omni.Logical.Math;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalScalarExpression")]
    /// <summary>Inspector用の論理数式解析。保存形式は変えず評価結果だけを返します。</summary>
    internal static class ScalarExpression
    {
        internal const int MaximumLength = 4096, MaximumTokens = 512, MaximumDepth = 64;
        internal const long MaximumExponent = 1000000;

        /// <summary>式を評価します。失敗時は値を0にし、1始まりのエラー位置を返します。</summary>
        internal static bool TryEvaluate(string text, out Omni.Logical.Scalar value, out string error)
        {
            value = Omni.Logical.Scalar.Zero; error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "1文字目: 数値または式を入力してください。"; return false; }
            if (text.Length > MaximumLength) { error = "入力は4096文字以内にしてください。"; return false; }
            try
            {
                var parser = new Parser(text);
                // 符号付きMinValueも従来の数値入力として保持します。式全体は別途解析します。
                if (Omni.Logical.Scalar.TryParse(text, out value)) return true;
                value = parser.Parse(); return true;
            }
            catch (ExpressionError ex) { error = ex.Message; }
            catch (OverflowException) { error = "数値が現在のLogical精度の範囲を超えています。"; }
            value = Omni.Logical.Scalar.Zero; return false;
        }

        private readonly struct Token
        {
            internal readonly string Text;
            internal readonly int Position;
            internal Token(string text, int position) { Text = text; Position = position; }
        }
        private sealed class ExpressionError : Exception
        {
            internal ExpressionError(int position, string message) : base($"{position + 1}文字目: {message}") { }
        }
        private sealed class Parser
        {
            private readonly List<Token> tokens = new List<Token>();
            private int cursor, depth;
            private Token Current => tokens[cursor];
            internal Parser(string text)
            {
                int i = 0;
                while (i < text.Length)
                {
                    if (char.IsWhiteSpace(text[i])) { i++; continue; }
                    int start = i;
                    char c = text[i++];
                    if (Digit(c) || c == '.')
                    {
                        while (i < text.Length && Digit(text[i])) i++;
                        if (c != '.' && i < text.Length && text[i] == '.')
                        { i++; while (i < text.Length && Digit(text[i])) i++; }
                        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
                        {
                            i++;
                            if (i < text.Length && (text[i] == '+' || text[i] == '-')) i++;
                            int exponentStart = i;
                            while (i < text.Length && Digit(text[i])) i++;
                            if (i == exponentStart) throw new ExpressionError(i, "指数の数値がありません。");
                        }
                    }
                    else if (char.IsLetter(c))
                        while (i < text.Length && char.IsLetterOrDigit(text[i])) i++;
                    else if ("+-*/^(),".IndexOf(c) < 0)
                        throw new ExpressionError(start, "使用できない文字です。");
                    tokens.Add(new Token(text.Substring(start, i - start), start));
                    if (tokens.Count > MaximumTokens) throw new ExpressionError(start, "式の要素が512個を超えています。");
                }
                tokens.Add(new Token("", text.Length));
            }
            private static bool Digit(char c) => c >= '0' && c <= '9';
            private bool Take(string text)
            {
                if (Current.Text != text) return false;
                cursor++; return true;
            }
            private void Require(string text)
            { if (!Take(text)) throw new ExpressionError(Current.Position, $"'{text}' が必要です。"); }
            internal Omni.Logical.Scalar Parse()
            {
                var value = Sum();
                if (Current.Text != "") throw new ExpressionError(Current.Position, "演算子または式の終わりが必要です。");
                return value;
            }
            private Omni.Logical.Scalar Sum()
            {
                var a = Product();
                while (Current.Text == "+" || Current.Text == "-")
                {
                    var op = Current; cursor++; var b = Product();
                    bool ok = op.Text == "+" ? Omni.Logical.Scalar.TryAdd(a, b, out a) : Omni.Logical.Scalar.TrySubtract(a, b, out a);
                    if (!ok) throw new ExpressionError(op.Position, "加減算の結果が表現範囲を超えています。");
                }
                return a;
            }
            private Omni.Logical.Scalar Product()
            {
                var a = Unary();
                while (Current.Text == "*" || Current.Text == "/")
                {
                    var op = Current; cursor++; var b = Unary();
                    if (op.Text == "/" && b.IsZero) throw new ExpressionError(op.Position, "ゼロでは除算できません。");
                    bool ok = op.Text == "*" ? Omni.Logical.Scalar.TryMultiply(a, b, out a) : LogicMath.TryDivideRounded(a, b, out a);
                    if (!ok) throw new ExpressionError(op.Position, "乗除算の結果が表現範囲を超えています。");
                }
                return a;
            }
            private Omni.Logical.Scalar Unary()
            {
                if (++depth > MaximumDepth) throw new ExpressionError(Current.Position, "式の入れ子は64段以内にしてください。");
                try
                {
                    if (Take("+")) return Unary();
                    if (Take("-"))
                    {
                        if (!Omni.Logical.Scalar.TryNegate(Unary(), out var negative))
                            throw new ExpressionError(Current.Position, "符号反転の結果が表現範囲を超えています。");
                        return negative;
                    }
                    var a = Primary();
                    if (Take("^"))
                    {
                        int position = Current.Position;
                        var exponent = Unary(); // 右結合・負数指数。単項符号よりべき乗を優先します。
                        if (!long.TryParse(exponent.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n))
                            throw new ExpressionError(position, "べき乗の指数は整数で指定してください。");
                        if (n < -MaximumExponent || n > MaximumExponent)
                            throw new ExpressionError(position, "指数の絶対値は100万以下にしてください。");
                        if (!LogicMath.TryPowInteger(a, n, out a))
                            throw new ExpressionError(position, "べき乗の定義域外または表現範囲超過です。");
                    }
                    return a;
                }
                finally { depth--; }
            }
            private Omni.Logical.Scalar Primary()
            {
                var token = Current;
                if (Take("(")) { var value = Sum(); Require(")"); return value; }
                if (token.Text.Length == 0) throw new ExpressionError(token.Position, "数値が必要です。");
                cursor++;
                if (Digit(token.Text[0]) || token.Text[0] == '.')
                {
                    if (Omni.Logical.Scalar.TryParse(token.Text, out var value)) return value;
                    throw new ExpressionError(token.Position, "数値の形式が不正、または表現範囲超過です。");
                }
                string name = token.Text.ToLowerInvariant();
                if (!Take("("))
                {
                    switch (name)
                    {
                        case "pi": return LogicMath.Pi;
                        case "tau": return LogicMath.Tau;
                        case "e": return LogicMath.E;
                        case "phi": return LogicMath.Phi;
                        case "sqrt2": return LogicMath.Sqrt2;
                        default: throw new ExpressionError(token.Position, "未知の定数または不正な数値です。");
                    }
                }
                var args = new List<Omni.Logical.Scalar>(3);
                if (!Take(")"))
                {
                    do
                    {
                        if (args.Count == 3) throw new ExpressionError(Current.Position, "引数が多すぎます。");
                        args.Add(Sum());
                    } while (Take(","));
                    Require(")");
                }
                int count = name == "min" || name == "max" ? 2 : name == "clamp" || name == "lerp" ? 3 : 1;
                if (args.Count != count) throw new ExpressionError(token.Position, $"引数は{count}個必要です。");
                Omni.Logical.Scalar result;
                bool ok;
                switch (name)
                {
                    case "abs": ok = LogicMath.TryAbs(args[0], out result); break;
                    case "sqrt": ok = LogicMath.TrySqrt(args[0], out result); break;
                    case "floor": ok = LogicMath.TryFloor(args[0], out result); break;
                    case "ceil": case "ceiling": ok = LogicMath.TryCeiling(args[0], out result); break;
                    case "round": ok = LogicMath.TryRound(args[0], out result); break;
                    case "min": return LogicMath.Min(args[0], args[1]);
                    case "max": return LogicMath.Max(args[0], args[1]);
                    case "clamp": ok = LogicMath.TryClamp(args[0], args[1], args[2], out result); break;
                    case "lerp": ok = LogicMath.TryLerp(args[0], args[1], args[2], out result); break;
                    default: throw new ExpressionError(token.Position, "未知の関数です。");
                }
                if (!ok) throw new ExpressionError(token.Position, "関数の定義域外、上下限の逆転、または表現範囲超過です。");
                return result;
            }
        }
    }
}
