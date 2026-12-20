using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WowUI.Compiler.Core;

namespace WowUI.PreviewHost;

/// <summary>
/// Design-time recursive-descent C# expression evaluator for <c>.wowui</c> Static AST preview.
/// Evaluates <c>@if</c>, <c>@switch</c>, <c>class:name={expr}</c>, <c>state:name={expr}</c>,
/// <c>data-*={expr}</c>, <c>style:*={expr}</c>, and template <c>{expr}</c> interpolations using
/// <c>@param</c> defaults, inline <c>&lt;script&gt;</c> initializers, and companion <c>.wowui.cs</c> code-behind defaults.
/// </summary>
internal static partial class PreviewExpressionEvaluator
{
    [GeneratedRegex(@"(?:public|private|protected|internal)?\s*(?:readonly\s+)?(?:Signal|Computed|IReadOnlySignal)<[^>]+>\s+([A-Za-z_][A-Za-z0-9_]*)\s*(?:\{\s*get;\s*\}\s*=\s*|=>\s*|=\s*)new(?:\s*<[^>]+>)?\s*\(\s*(""(?:[^""\\]|\\.)*""|[^)\r\n;]+)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex SignalInitRegex();

    [GeneratedRegex(@"(?:public|private|protected|internal)\s+(?:readonly\s+)?([A-Za-z_][A-Za-z0-9_<>?.\[\]]*)\s+([A-Za-z_][A-Za-z0-9_]*)\s*(?:\{\s*get;\s*(?:private\s+|protected\s+|internal\s+)?(?:set|init)?;\s*\}\s*=\s*|=>\s*|=\s*)([^;\r\n]+);", RegexOptions.CultureInvariant)]
    private static partial Regex MemberInitRegex();

    [GeneratedRegex(@"private\s+(?:readonly\s+)?([A-Za-z_][A-Za-z0-9_<>?.\[\]]*)\s+_([a-z][A-Za-z0-9_]*)\s*=\s*([^;\r\n]+);", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateBackingFieldRegex();

    public sealed class EvalResult
    {
        public static readonly EvalResult Unknown = new(false, null);

        public EvalResult(bool known, object? value)
        {
            IsKnown = known;
            Value = value;
        }

        public bool IsKnown { get; }
        public object? Value { get; }

        public static EvalResult Known(object? value) => new(true, value);
    }

    public sealed class EvalScope
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _computedExpressions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _evaluating = new(StringComparer.Ordinal);

        public EvalScope() { }

        public EvalScope(EvalScope parent)
        {
            foreach (var kv in parent._values) _values[kv.Key] = kv.Value;
            foreach (var kv in parent._computedExpressions) _computedExpressions[kv.Key] = kv.Value;
        }

        public void Set(string name, object? value) => _values[name] = value;

        public void SetIfMissing(string name, object? value)
        {
            if (!_values.ContainsKey(name))
            {
                _values[name] = value;
            }
        }

        public void SetComputedIfMissing(string name, string expression)
        {
            if (!_values.ContainsKey(name) && !_computedExpressions.ContainsKey(name))
            {
                _computedExpressions[name] = expression;
            }
        }

        public bool TryGet(string name, out object? value)
        {
            if (_values.TryGetValue(name, out value))
            {
                return true;
            }

            if (_computedExpressions.TryGetValue(name, out var expr) && _evaluating.Add(name))
            {
                try
                {
                    var eval = Evaluate(expr, this);
                    if (eval.IsKnown)
                    {
                        value = eval.Value;
                        return true;
                    }
                }
                finally
                {
                    _evaluating.Remove(name);
                }
            }

            value = null;
            return false;
        }
    }

    public static EvalScope BuildScope(
        WowUiDocument doc,
        OverlayExternalFileResolver? resolver,
        Dictionary<string, object?>? propOverrides)
    {
        var scope = new EvalScope();

        // 1. @param / @component parameter declarations (including implicit default for bool/numeric/string/nullable)
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (!string.IsNullOrWhiteSpace(p.DefaultExpression))
            {
                var evaluated = Evaluate(p.DefaultExpression!, scope);
                scope.Set(p.PropertyName, evaluated.IsKnown ? evaluated.Value : CleanLiteral(p.DefaultExpression!));
            }
            else
            {
                var implicitDefault = InferTypeDefault(p.TypeName);
                if (implicitDefault.IsKnown)
                {
                    scope.SetIfMissing(p.PropertyName, implicitDefault.Value);
                }
            }
        }

        // 2. Inline <script> or @component body initializers
        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            ExtractMembersFromCSharp(doc.ScriptCode, scope);
        }

        // 3. Companion code-behind (<File>.wowui.cs) defaults and expression-bodied properties
        if (resolver is not null && !string.IsNullOrWhiteSpace(doc.FilePath))
        {
            var codeBehindPath = doc.FilePath + ".cs";
            if (resolver.TryGetFileText(OverlayExternalFileResolver.NormalizeKey(codeBehindPath), out var cbSource) &&
                !string.IsNullOrWhiteSpace(cbSource))
            {
                ExtractMembersFromCSharp(cbSource, scope);
            }
        }

        // 4. Explicit parent prop overrides take highest precedence
        if (propOverrides is not null)
        {
            foreach (var kv in propOverrides)
            {
                scope.Set(kv.Key, kv.Value);
            }
        }

        return scope;
    }

    private static void ExtractMembersFromCSharp(string csharp, EvalScope scope)
    {
        foreach (Match m in SignalInitRegex().Matches(csharp))
        {
            var name = m.Groups[1].Value;
            var rawVal = m.Groups[2].Value.Trim();
            var eval = Evaluate(rawVal, scope);
            scope.SetIfMissing(name, eval.IsKnown ? eval.Value : CleanLiteral(rawVal));
        }

        foreach (Match m in MemberInitRegex().Matches(csharp))
        {
            var typeName = m.Groups[1].Value;
            var name = m.Groups[2].Value;
            var rawVal = m.Groups[3].Value.Trim();
            if (string.Equals(typeName, "void", StringComparison.Ordinal) ||
                string.Equals(typeName, "return", StringComparison.Ordinal) ||
                rawVal.StartsWith("new ", StringComparison.Ordinal))
            {
                continue;
            }

            if (m.Value.Contains("=>", StringComparison.Ordinal))
            {
                scope.SetComputedIfMissing(name, rawVal);
            }
            else
            {
                var eval = Evaluate(rawVal, scope);
                if (eval.IsKnown)
                {
                    scope.SetIfMissing(name, eval.Value);
                }
            }
        }

        foreach (Match m in PrivateBackingFieldRegex().Matches(csharp))
        {
            var rawName = m.Groups[2].Value;
            var pascal = char.ToUpperInvariant(rawName[0]) + rawName[1..];
            var rawVal = m.Groups[3].Value.Trim();
            var eval = Evaluate(rawVal, scope);
            if (eval.IsKnown)
            {
                scope.SetIfMissing("_" + rawName, eval.Value);
                scope.SetIfMissing(pascal, eval.Value);
            }
        }
    }

    private static EvalResult InferTypeDefault(string typeName)
    {
        var t = typeName.Trim();
        if (t.EndsWith('?')) return EvalResult.Known(null);
        return t switch
        {
            "bool" or "Boolean" => EvalResult.Known(false),
            "int" or "Int32" or "long" or "short" or "byte" => EvalResult.Known(0),
            "float" or "Single" or "double" or "Double" or "decimal" => EvalResult.Known(0.0),
            "string" or "String" => EvalResult.Known(string.Empty),
            _ => EvalResult.Unknown
        };
    }

    public static bool TryEvaluateBool(string expression, EvalScope scope, out bool result)
    {
        var eval = Evaluate(expression, scope);
        if (!eval.IsKnown)
        {
            result = false;
            return false;
        }

        result = ToBool(eval.Value);
        return true;
    }

    public static string FormatForDisplay(string expression, EvalScope scope)
    {
        var eval = Evaluate(expression, scope);
        if (eval.IsKnown)
        {
            return FormatValue(eval.Value);
        }

        var trimmed = expression.Trim();
        if (trimmed.EndsWith(".Value", StringComparison.Ordinal))
        {
            var head = trimmed[..^6].Trim();
            if (scope.TryGet(head, out var v))
            {
                return FormatValue(v);
            }
        }

        return $"{{{trimmed}}}";
    }

    public static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        double d => Math.Abs(d - Math.Round(d)) < 1e-6
            ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture)
            : d.ToString("0.##", CultureInfo.InvariantCulture),
        float f => MathF.Abs(f - MathF.Round(f)) < 1e-5f
            ? ((long)MathF.Round(f)).ToString(CultureInfo.InvariantCulture)
            : f.ToString("0.##", CultureInfo.InvariantCulture),
        EnumToken et => et.FullName,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    public readonly record struct EnumToken(string TypeName, string MemberName)
    {
        public string FullName => string.IsNullOrEmpty(TypeName) ? MemberName : $"{TypeName}.{MemberName}";
    }

    public static EvalResult Evaluate(string rawExpression, EvalScope scope)
    {
        if (string.IsNullOrWhiteSpace(rawExpression))
        {
            return EvalResult.Unknown;
        }

        var expr = UnwrapBracesAndParens(rawExpression.Trim());
        if (expr.Length == 0) return EvalResult.Unknown;

        // 1. Ternary: cond ? whenTrue : whenFalse
        if (TrySplitTernary(expr, out var condStr, out var trueStr, out var falseStr))
        {
            var cond = Evaluate(condStr, scope);
            if (!cond.IsKnown) return EvalResult.Unknown;
            return ToBool(cond.Value) ? Evaluate(trueStr, scope) : Evaluate(falseStr, scope);
        }

        // 2. Null-coalescing: a ?? b
        if (TrySplitBinaryLeftToRight(expr, ["??"], out var ncLeft, out var ncRight, out _))
        {
            var l = Evaluate(ncLeft, scope);
            if (l.IsKnown && l.Value is not null) return l;
            return Evaluate(ncRight, scope);
        }

        // 3. Logical OR: a || b
        if (TrySplitBinaryLeftToRight(expr, ["||"], out var orLeft, out var orRight, out _))
        {
            var l = Evaluate(orLeft, scope);
            if (l.IsKnown && ToBool(l.Value)) return EvalResult.Known(true);
            var r = Evaluate(orRight, scope);
            if (r.IsKnown && ToBool(r.Value)) return EvalResult.Known(true);
            if (l.IsKnown && r.IsKnown) return EvalResult.Known(false);
            return EvalResult.Unknown;
        }

        // 4. Logical AND: a && b
        if (TrySplitBinaryLeftToRight(expr, ["&&"], out var andLeft, out var andRight, out _))
        {
            var l = Evaluate(andLeft, scope);
            if (l.IsKnown && !ToBool(l.Value)) return EvalResult.Known(false);
            var r = Evaluate(andRight, scope);
            if (r.IsKnown && !ToBool(r.Value)) return EvalResult.Known(false);
            if (l.IsKnown && r.IsKnown) return EvalResult.Known(true);
            return EvalResult.Unknown;
        }

        // 5. Equality: ==, !=
        if (TrySplitBinaryLeftToRight(expr, ["==", "!="], out var eqLeft, out var eqRight, out var eqOp))
        {
            var l = Evaluate(eqLeft, scope);
            var r = Evaluate(eqRight, scope);
            if (!l.IsKnown || !r.IsKnown) return EvalResult.Unknown;
            var equal = AreEqual(l.Value, r.Value);
            return EvalResult.Known(eqOp == "==" ? equal : !equal);
        }

        // 6. Relational: <=, >=, <, >
        if (TrySplitBinaryLeftToRight(expr, ["<=", ">=", "<", ">"], out var relLeft, out var relRight, out var relOp))
        {
            var l = Evaluate(relLeft, scope);
            var r = Evaluate(relRight, scope);
            if (l.IsKnown && r.IsKnown && TryToDouble(l.Value, out var ld) && TryToDouble(r.Value, out var rd))
            {
                return EvalResult.Known(relOp switch
                {
                    "<=" => ld <= rd,
                    ">=" => ld >= rd,
                    "<" => ld < rd,
                    ">" => ld > rd,
                    _ => false
                });
            }
            return EvalResult.Unknown;
        }

        // 7. Additive: +, -
        if (TrySplitBinaryLeftToRight(expr, ["+", "-"], out var addLeft, out var addRight, out var addOp))
        {
            var l = Evaluate(addLeft, scope);
            var r = Evaluate(addRight, scope);
            if (!l.IsKnown || !r.IsKnown) return EvalResult.Unknown;

            if (addOp == "+" && (l.Value is string || r.Value is string))
            {
                return EvalResult.Known(FormatValue(l.Value) + FormatValue(r.Value));
            }
            if (TryToDouble(l.Value, out var ld) && TryToDouble(r.Value, out var rd))
            {
                return EvalResult.Known(addOp == "+" ? ld + rd : ld - rd);
            }
            return EvalResult.Unknown;
        }

        // 8. Multiplicative: *, /, %
        if (TrySplitBinaryLeftToRight(expr, ["*", "/", "%"], out var mulLeft, out var mulRight, out var mulOp))
        {
            var l = Evaluate(mulLeft, scope);
            var r = Evaluate(mulRight, scope);
            if (l.IsKnown && r.IsKnown && TryToDouble(l.Value, out var ld) && TryToDouble(r.Value, out var rd))
            {
                return EvalResult.Known(mulOp switch
                {
                    "*" => ld * rd,
                    "/" => Math.Abs(rd) > 1e-9 ? ld / rd : 0.0,
                    "%" => Math.Abs(rd) > 1e-9 ? ld % rd : 0.0,
                    _ => 0.0
                });
            }
            return EvalResult.Unknown;
        }

        // 9. Unary ! and -
        if (expr[0] == '!' && (expr.Length < 2 || expr[1] != '='))
        {
            var inner = Evaluate(expr[1..], scope);
            return inner.IsKnown ? EvalResult.Known(!ToBool(inner.Value)) : EvalResult.Unknown;
        }

        if (expr[0] == '-' && expr.Length > 1 && !char.IsDigit(expr[1]))
        {
            var inner = Evaluate(expr[1..], scope);
            return inner.IsKnown && TryToDouble(inner.Value, out var d) ? EvalResult.Known(-d) : EvalResult.Unknown;
        }

        // 10. Interpolated strings $"...{expr}..."
        if (expr.Length >= 3 && expr[0] == '$' && expr[1] == '"' && expr[^1] == '"')
        {
            return EvalResult.Known(EvaluateInterpolatedString(expr[2..^1], scope));
        }

        // 11. Verbatim / regular string literals
        if (expr.Length >= 3 && expr[0] == '@' && expr[1] == '"' && expr[^1] == '"')
        {
            return EvalResult.Known(expr[2..^1].Replace("\"\"", "\"", StringComparison.Ordinal));
        }
        if (expr.Length >= 2 && expr[0] == '"' && expr[^1] == '"')
        {
            return EvalResult.Known(UnescapeString(expr[1..^1]));
        }
        if (expr.Length >= 2 && expr[0] == '\'' && expr[^1] == '\'')
        {
            return EvalResult.Known(expr[1..^1]);
        }

        // 12. Keywords & numeric literals
        if (string.Equals(expr, "true", StringComparison.Ordinal)) return EvalResult.Known(true);
        if (string.Equals(expr, "false", StringComparison.Ordinal)) return EvalResult.Known(false);
        if (string.Equals(expr, "null", StringComparison.Ordinal) || string.Equals(expr, "default", StringComparison.Ordinal))
            return EvalResult.Known(null);
        if (string.Equals(expr, "string.Empty", StringComparison.Ordinal) || string.Equals(expr, "String.Empty", StringComparison.Ordinal))
            return EvalResult.Known(string.Empty);

        var numCandidate = expr.EndsWith('f') || expr.EndsWith('F') || expr.EndsWith('d') || expr.EndsWith('D') || expr.EndsWith('m') || expr.EndsWith('M')
            ? expr[..^1]
            : expr;
        if (double.TryParse(numCandidate, NumberStyles.Float, CultureInfo.InvariantCulture, out var numVal))
        {
            return EvalResult.Known(numVal);
        }

        // 13. Common BCL helper calls: string.IsNullOrEmpty(x), string.IsNullOrWhiteSpace(x)
        if (TryMatchCall(expr, "string.IsNullOrEmpty", out var arg1) || TryMatchCall(expr, "String.IsNullOrEmpty", out arg1))
        {
            var v = Evaluate(arg1, scope);
            return v.IsKnown ? EvalResult.Known(string.IsNullOrEmpty(v.Value as string ?? FormatValue(v.Value))) : EvalResult.Unknown;
        }
        if (TryMatchCall(expr, "string.IsNullOrWhiteSpace", out var arg2) || TryMatchCall(expr, "String.IsNullOrWhiteSpace", out arg2))
        {
            var v = Evaluate(arg2, scope);
            return v.IsKnown ? EvalResult.Known(string.IsNullOrWhiteSpace(v.Value as string ?? FormatValue(v.Value))) : EvalResult.Unknown;
        }

        // 14. Postfix .ToString(), .Length, .Count, .Value
        if (expr.EndsWith(".Value", StringComparison.Ordinal))
        {
            var baseExpr = expr[..^6].Trim();
            if (scope.TryGet(baseExpr, out var sigVal))
            {
                return EvalResult.Known(sigVal);
            }
        }
        if (expr.EndsWith(".Length", StringComparison.Ordinal))
        {
            var baseEval = Evaluate(expr[..^7], scope);
            if (baseEval.IsKnown)
            {
                return EvalResult.Known(baseEval.Value is string s ? s.Length : 0);
            }
        }
        if (expr.EndsWith(".ToString()", StringComparison.Ordinal))
        {
            var baseEval = Evaluate(expr[..^11], scope);
            if (baseEval.IsKnown)
            {
                return EvalResult.Known(FormatValue(baseEval.Value));
            }
        }

        // 15. Direct scope variable lookup
        if (scope.TryGet(expr, out var directVal))
        {
            return EvalResult.Known(directVal);
        }

        // 16. Enum literal pattern: EnumType.Member (both sides PascalCase identifiers)
        var dot = expr.LastIndexOf('.');
        if (dot > 0 && dot < expr.Length - 1)
        {
            var leftPart = expr[..dot];
            var rightPart = expr[(dot + 1)..];
            if (IsIdentifierPath(leftPart) && IsSimpleIdentifier(rightPart) && char.IsUpper(leftPart[0]) && char.IsUpper(rightPart[0]))
            {
                return EvalResult.Known(new EnumToken(leftPart, rightPart));
            }
        }

        return EvalResult.Unknown;
    }

    private static string EvaluateInterpolatedString(string body, EvalScope scope)
    {
        var sb = new StringBuilder(body.Length);
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '{')
            {
                if (i + 1 < body.Length && body[i + 1] == '{')
                {
                    sb.Append('{');
                    i++;
                    continue;
                }

                var depth = 1;
                var start = i + 1;
                var j = start;
                while (j < body.Length && depth > 0)
                {
                    if (body[j] == '{') depth++;
                    else if (body[j] == '}') depth--;
                    if (depth > 0) j++;
                }

                var inner = body[start..j];
                var colonIdx = inner.IndexOf(':');
                var exprPart = colonIdx > 0 ? inner[..colonIdx] : inner;
                sb.Append(FormatForDisplay(exprPart, scope));
                i = j;
            }
            else if (body[i] == '}' && i + 1 < body.Length && body[i + 1] == '}')
            {
                sb.Append('}');
                i++;
            }
            else
            {
                sb.Append(body[i]);
            }
        }
        return sb.ToString();
    }

    private static bool AreEqual(object? a, object? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;

        if (a is bool ba && b is bool bb) return ba == bb;
        if (TryToDouble(a, out var da) && TryToDouble(b, out var db)) return Math.Abs(da - db) < 1e-6;

        if (a is EnumToken ea && b is EnumToken eb)
        {
            return string.Equals(ea.MemberName, eb.MemberName, StringComparison.Ordinal) &&
                   (string.IsNullOrEmpty(ea.TypeName) || string.IsNullOrEmpty(eb.TypeName) ||
                    string.Equals(GetSimpleType(ea.TypeName), GetSimpleType(eb.TypeName), StringComparison.Ordinal));
        }

        if (a is EnumToken eta && b is string sb)
        {
            return string.Equals(eta.MemberName, sb, StringComparison.OrdinalIgnoreCase)
                || string.Equals(eta.FullName, sb, StringComparison.OrdinalIgnoreCase);
        }

        if (a is string sa && b is EnumToken etb)
        {
            return string.Equals(sa, etb.MemberName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(sa, etb.FullName, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(FormatValue(a), FormatValue(b), StringComparison.Ordinal);
    }

    private static string GetSimpleType(string name)
    {
        var idx = name.LastIndexOf('.');
        return idx >= 0 ? name[(idx + 1)..] : name;
    }

    private static bool ToBool(object? value) => value switch
    {
        null => false,
        bool b => b,
        int i => i != 0,
        double d => Math.Abs(d) > 1e-9,
        float f => MathF.Abs(f) > 1e-6f,
        string s => !string.IsNullOrEmpty(s) && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) && !string.Equals(s, "0", StringComparison.Ordinal),
        _ => true
    };

    private static bool TryToDouble(object? value, out double result)
    {
        switch (value)
        {
            case double d: result = d; return true;
            case float f: result = f; return true;
            case int i: result = i; return true;
            case long l: result = l; return true;
            case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                result = parsed;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    private static bool TrySplitTernary(string expr, out string cond, out string whenTrue, out string whenFalse)
    {
        cond = whenTrue = whenFalse = string.Empty;
        var paren = 0;
        var bracket = 0;
        var quote = '\0';
        var qIdx = -1;
        var nestedTernary = 0;

        for (var i = 0; i < expr.Length; i++)
        {
            var ch = expr[i];
            if (AdvanceStringOrGroup(expr, ref i, ref paren, ref bracket, ref quote)) continue;
            if (paren != 0 || bracket != 0) continue;

            if (ch == '?')
            {
                // Skip ?? and ?.
                if (i + 1 < expr.Length && (expr[i + 1] == '?' || expr[i + 1] == '.'))
                {
                    i++;
                    continue;
                }
                if (qIdx < 0) qIdx = i;
                else nestedTernary++;
            }
            else if (ch == ':' && qIdx >= 0)
            {
                if (nestedTernary == 0)
                {
                    cond = expr[..qIdx].Trim();
                    whenTrue = expr[(qIdx + 1)..i].Trim();
                    whenFalse = expr[(i + 1)..].Trim();
                    return cond.Length > 0 && whenTrue.Length > 0 && whenFalse.Length > 0;
                }
                nestedTernary--;
            }
        }

        return false;
    }

    private static bool TrySplitBinaryLeftToRight(
        string expr,
        string[] operators,
        out string left,
        out string right,
        out string matchedOp)
    {
        left = right = matchedOp = string.Empty;
        var paren = 0;
        var bracket = 0;
        var quote = '\0';
        var splitPos = -1;
        var splitOp = string.Empty;

        for (var i = 0; i < expr.Length; i++)
        {
            if (AdvanceStringOrGroup(expr, ref i, ref paren, ref bracket, ref quote)) continue;
            if (paren != 0 || bracket != 0) continue;

            for (var o = 0; o < operators.Length; o++)
            {
                var op = operators[o];
                if (i == 0 || i + op.Length >= expr.Length) continue;
                if (!expr.AsSpan(i).StartsWith(op.AsSpan(), StringComparison.Ordinal)) continue;

                // Disambiguate single-char operators from two-char operators (e.g., = vs ==, < vs <=, > vs >= / =>)
                if (op.Length == 1)
                {
                    var prev = expr[i - 1];
                    var next = expr[i + 1];
                    if (op is "<" or ">" && (next == '=' || prev == '=')) continue;
                    if (op == "+" && (prev == '+' || next == '+')) continue;
                    if (op == "-" && (prev is '-' or 'e' or 'E' or '(' or '+' or '*' or '/' or '=' or '!' or '?' or ':' || next == '-')) continue;
                    if (op == ">" && prev == '=') continue;
                }

                splitPos = i;
                splitOp = op;
                i += op.Length - 1;
                break;
            }
        }

        if (splitPos > 0)
        {
            left = expr[..splitPos].Trim();
            right = expr[(splitPos + splitOp.Length)..].Trim();
            matchedOp = splitOp;
            return left.Length > 0 && right.Length > 0;
        }

        return false;
    }

    private static bool AdvanceStringOrGroup(string expr, ref int i, ref int paren, ref int bracket, ref char quote)
    {
        var ch = expr[i];
        if (quote != '\0')
        {
            if (ch == '\\' && i + 1 < expr.Length) { i++; return true; }
            if (ch == quote) quote = '\0';
            return true;
        }
        if (ch is '"' or '\'') { quote = ch; return true; }
        if (ch == '(') { paren++; return true; }
        if (ch == ')' && paren > 0) { paren--; return true; }
        if (ch == '[') { bracket++; return true; }
        if (ch == ']' && bracket > 0) { bracket--; return true; }
        return false;
    }

    private static bool TryMatchCall(string expr, string methodName, out string innerArgs)
    {
        innerArgs = string.Empty;
        if (!expr.StartsWith(methodName + "(", StringComparison.Ordinal) || !expr.EndsWith(')'))
        {
            return false;
        }
        innerArgs = expr[(methodName.Length + 1)..^1].Trim();
        return true;
    }

    private static string UnwrapBracesAndParens(string s)
    {
        while (s.Length >= 2)
        {
            var open = s[0];
            var close = s[^1];
            if (!((open == '(' && close == ')') || (open == '{' && close == '}')))
            {
                break;
            }

            var depth = 0;
            var wrapsAll = true;
            var quote = '\0';
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (quote != '\0')
                {
                    if (ch == '\\' && i + 1 < s.Length) { i++; continue; }
                    if (ch == quote) quote = '\0';
                    continue;
                }
                if (ch is '"' or '\'') { quote = ch; continue; }
                if (ch == open) depth++;
                else if (ch == close)
                {
                    depth--;
                    if (depth == 0 && i < s.Length - 1) { wrapsAll = false; break; }
                }
            }
            if (!wrapsAll || depth != 0) break;
            s = s[1..^1].Trim();
        }
        return s;
    }

    private static string CleanLiteral(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return UnescapeString(trimmed[1..^1]);
        }
        return trimmed;
    }

    private static string UnescapeString(string inner)
        => inner.Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\n", "\n", StringComparison.Ordinal)
                .Replace("\\t", "\t", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);

    private static bool IsSimpleIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (!(char.IsLetter(s[0]) || s[0] == '_')) return false;
        for (var i = 1; i < s.Length; i++)
        {
            if (!(char.IsLetterOrDigit(s[i]) || s[i] == '_')) return false;
        }
        return true;
    }

    private static bool IsIdentifierPath(string s)
    {
        var parts = s.Split('.');
        for (var i = 0; i < parts.Length; i++)
        {
            if (!IsSimpleIdentifier(parts[i])) return false;
        }
        return parts.Length > 0;
    }
}
