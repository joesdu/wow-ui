using System.Globalization;

namespace WowUI.Style;

/// <summary>
/// Runtime environment snapshot evaluated against CSS <c>@media</c> queries without heap allocation.
/// </summary>
public readonly record struct MediaEnvironment(
    float ViewportWidth,
    float ViewportHeight,
    bool PrefersDark = false,
    bool PrefersReducedMotion = false,
    float ScaleFactor = 1f);

/// <summary>
/// Immutable, zero-allocation-at-match-time CSS <c>@media</c> query supporting media types (<c>all</c>, <c>screen</c>, <c>print</c>),
/// comma-separated OR lists, <c>and</c>, <c>not</c>, <c>only</c>, classic features (<c>min-width</c>, <c>max-width</c>,
/// <c>width</c>, <c>min-height</c>, <c>max-height</c>, <c>height</c>, <c>orientation</c>, <c>prefers-color-scheme</c>,
/// <c>prefers-reduced-motion</c>, <c>min-device-pixel-ratio</c>), and Media Queries Level 4 range syntax (<c>width &gt;= 768px</c>).
/// </summary>
public sealed class CssMediaQuery
{
    private enum MediaTypeKind : byte
    {
        All = 0,
        Screen = 1,
        Print = 2,
        Unknown = 3
    }

    private enum FeatureKind : byte
    {
        Width = 0,
        Height = 1,
        OrientationPortrait = 2,
        OrientationLandscape = 3,
        PrefersDark = 4,
        PrefersLight = 5,
        PrefersReducedMotion = 6,
        PrefersNoMotionPreference = 7,
        Resolution = 8,
        AlwaysFalse = 9
    }

    private enum CompareOp : byte
    {
        Equal = 0,
        GreaterOrEqual = 1,
        LessOrEqual = 2,
        Greater = 3,
        Less = 4
    }

    private readonly struct MediaFeatureTerm(FeatureKind kind, CompareOp op, float value)
    {
        public readonly FeatureKind Kind = kind;
        public readonly CompareOp Op = op;
        public readonly float Value = value;

        public bool Matches(in MediaEnvironment env)
        {
            return Kind switch
            {
                FeatureKind.Width => Compare(env.ViewportWidth, Op, Value),
                FeatureKind.Height => Compare(env.ViewportHeight, Op, Value),
                FeatureKind.OrientationPortrait => env.ViewportHeight >= env.ViewportWidth,
                FeatureKind.OrientationLandscape => env.ViewportWidth > env.ViewportHeight,
                FeatureKind.PrefersDark => env.PrefersDark,
                FeatureKind.PrefersLight => !env.PrefersDark,
                FeatureKind.PrefersReducedMotion => env.PrefersReducedMotion,
                FeatureKind.PrefersNoMotionPreference => !env.PrefersReducedMotion,
                FeatureKind.Resolution => Compare(env.ScaleFactor, Op, Value),
                _ => false
            };
        }

        private static bool Compare(float actual, CompareOp op, float target) => op switch
        {
            CompareOp.Equal => MathF.Abs(actual - target) <= 0.5f,
            CompareOp.GreaterOrEqual => actual >= target - 0.001f,
            CompareOp.LessOrEqual => actual <= target + 0.001f,
            CompareOp.Greater => actual > target + 0.001f,
            CompareOp.Less => actual < target - 0.001f,
            _ => false
        };
    }

    private readonly struct MediaBranch(bool negated, MediaTypeKind mediaType, MediaFeatureTerm[] features)
    {
        public readonly bool Negated = negated;
        public readonly MediaTypeKind MediaType = mediaType;
        public readonly MediaFeatureTerm[] Features = features;

        public bool Matches(in MediaEnvironment env)
        {
            var matched = MediaType is MediaTypeKind.All or MediaTypeKind.Screen;
            if (matched)
            {
                for (var i = 0; i < Features.Length; i++)
                {
                    if (!Features[i].Matches(in env))
                    {
                        matched = false;
                        break;
                    }
                }
            }
            return Negated ? !matched : matched;
        }
    }

    private readonly MediaBranch[] _branches;

    private CssMediaQuery(string rawText, MediaBranch[] branches)
    {
        RawText = rawText;
        _branches = branches;
    }

    /// <summary>Original CSS media query text (without leading <c>@media</c>).</summary>
    public string RawText { get; }

    /// <summary>Evaluates this media query against <paramref name="env"/> with zero heap allocations.</summary>
    public bool Matches(in MediaEnvironment env)
    {
        for (var i = 0; i < _branches.Length; i++)
        {
            if (_branches[i].Matches(in env)) return true;
        }
        return false;
    }

    /// <summary>Parses a CSS media query string, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static CssMediaQuery Parse(string query)
    {
        if (!TryParse(query, out var parsed) || parsed is null)
        {
            throw new FormatException($"Invalid CSS @media query '{query}'.");
        }
        return parsed;
    }

    /// <summary>Attempts to parse a CSS media query string.</summary>
    public static bool TryParse(string? query, out CssMediaQuery? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(query)) return false;

        var trimmed = query.Trim();
        var branchStrings = SplitTopLevelCommas(trimmed);
        if (branchStrings.Count == 0) return false;

        var branches = new MediaBranch[branchStrings.Count];
        for (var i = 0; i < branchStrings.Count; i++)
        {
            if (!TryParseBranch(branchStrings[i], out branches[i]))
            {
                return false;
            }
        }

        result = new CssMediaQuery(trimmed, branches);
        return true;
    }

    private static bool TryParseBranch(string raw, out MediaBranch branch)
    {
        branch = default;
        var s = raw.Trim();
        if (s.Length == 0) return false;

        var negated = false;
        var mediaType = MediaTypeKind.All;
        var features = new List<MediaFeatureTerm>(4);

        var pos = 0;
        var expectConnector = false;
        while (pos < s.Length)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) break;

            if (s[pos] == '(')
            {
                var close = FindMatchingParen(s, pos);
                if (close < 0) return false;
                var inner = s.Substring(pos + 1, close - pos - 1).Trim();
                pos = close + 1;
                if (!TryParseFeatureGroup(inner, features))
                {
                    return false;
                }
                expectConnector = true;
                continue;
            }

            var wordStart = pos;
            while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '(' && s[pos] != ')') pos++;
            var word = s.Substring(wordStart, pos - wordStart);

            if (expectConnector)
            {
                if (word.Equals("and", StringComparison.OrdinalIgnoreCase))
                {
                    expectConnector = false;
                    continue;
                }
                return false;
            }

            if (word.Equals("not", StringComparison.OrdinalIgnoreCase) && features.Count == 0 && !negated)
            {
                negated = true;
                continue;
            }
            if (word.Equals("only", StringComparison.OrdinalIgnoreCase) && features.Count == 0)
            {
                continue;
            }
            if (word.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                mediaType = MediaTypeKind.All;
                expectConnector = true;
                continue;
            }
            if (word.Equals("screen", StringComparison.OrdinalIgnoreCase))
            {
                mediaType = MediaTypeKind.Screen;
                expectConnector = true;
                continue;
            }
            if (word.Equals("print", StringComparison.OrdinalIgnoreCase))
            {
                mediaType = MediaTypeKind.Print;
                expectConnector = true;
                continue;
            }

            return false;
        }

        branch = new MediaBranch(negated, mediaType, features.ToArray());
        return true;
    }

    private static bool TryParseFeatureGroup(string inner, List<MediaFeatureTerm> output)
    {
        if (inner.Length == 0) return false;

        // Classic colon syntax: (max-width: 768px), (prefers-color-scheme: dark), etc.
        var colon = inner.IndexOf(':');
        if (colon >= 0)
        {
            var name = inner[..colon].Trim().ToLowerInvariant();
            var val = inner[(colon + 1)..].Trim();
            return TryParseColonFeature(name, val, output);
        }

        // Media Queries Level 4 range syntax: (width >= 768px) or (600px <= width <= 1200px)
        return TryParseRangeFeature(inner, output);
    }

    private static bool TryParseColonFeature(string name, string val, List<MediaFeatureTerm> output)
    {
        switch (name)
        {
            case "min-width":
                if (!TryParseMediaLengthPx(val, out var minW)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Width, CompareOp.GreaterOrEqual, minW));
                return true;
            case "max-width":
                if (!TryParseMediaLengthPx(val, out var maxW)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Width, CompareOp.LessOrEqual, maxW));
                return true;
            case "width":
                if (!TryParseMediaLengthPx(val, out var eqW)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Width, CompareOp.Equal, eqW));
                return true;
            case "min-height":
                if (!TryParseMediaLengthPx(val, out var minH)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Height, CompareOp.GreaterOrEqual, minH));
                return true;
            case "max-height":
                if (!TryParseMediaLengthPx(val, out var maxH)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Height, CompareOp.LessOrEqual, maxH));
                return true;
            case "height":
                if (!TryParseMediaLengthPx(val, out var eqH)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Height, CompareOp.Equal, eqH));
                return true;
            case "orientation":
                if (val.Equals("portrait", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.OrientationPortrait, CompareOp.Equal, 0f));
                    return true;
                }
                if (val.Equals("landscape", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.OrientationLandscape, CompareOp.Equal, 0f));
                    return true;
                }
                return false;
            case "prefers-color-scheme":
                if (val.Equals("dark", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.PrefersDark, CompareOp.Equal, 0f));
                    return true;
                }
                if (val.Equals("light", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.PrefersLight, CompareOp.Equal, 0f));
                    return true;
                }
                return false;
            case "prefers-reduced-motion":
                if (val.Equals("reduce", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.PrefersReducedMotion, CompareOp.Equal, 0f));
                    return true;
                }
                if (val.Equals("no-preference", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(new MediaFeatureTerm(FeatureKind.PrefersNoMotionPreference, CompareOp.Equal, 0f));
                    return true;
                }
                return false;
            case "min-resolution":
            case "min-device-pixel-ratio":
            case "-webkit-min-device-pixel-ratio":
                if (!TryParseResolutionScale(val, out var minRes)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Resolution, CompareOp.GreaterOrEqual, minRes));
                return true;
            case "max-resolution":
            case "max-device-pixel-ratio":
                if (!TryParseResolutionScale(val, out var maxRes)) return false;
                output.Add(new MediaFeatureTerm(FeatureKind.Resolution, CompareOp.LessOrEqual, maxRes));
                return true;
            default:
                output.Add(new MediaFeatureTerm(FeatureKind.AlwaysFalse, CompareOp.Equal, 0f));
                return true;
        }
    }

    private static bool TryParseRangeFeature(string expr, List<MediaFeatureTerm> output)
    {
        // Tokenize operands & operators (<=, >=, <, >, =)
        var tokens = new List<string>(5);
        var i = 0;
        while (i < expr.Length)
        {
            while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
            if (i >= expr.Length) break;
            if (expr[i] is '<' or '>' or '=')
            {
                if (i + 1 < expr.Length && expr[i + 1] == '=' && expr[i] != '=')
                {
                    tokens.Add(expr.Substring(i, 2));
                    i += 2;
                }
                else
                {
                    tokens.Add(expr.Substring(i, 1));
                    i++;
                }
                continue;
            }
            var start = i;
            while (i < expr.Length && !char.IsWhiteSpace(expr[i]) && expr[i] is not ('<' or '>' or '=')) i++;
            tokens.Add(expr.Substring(start, i - start));
        }

        // Single comparison: <lhs> <op> <rhs>
        if (tokens.Count == 3)
        {
            return TryAddRangeComparison(tokens[0], tokens[1], tokens[2], output);
        }

        // Chained range: <lo> <op1> <feature> <op2> <hi>
        if (tokens.Count == 5)
        {
            return TryAddRangeComparison(tokens[0], tokens[1], tokens[2], output)
                && TryAddRangeComparison(tokens[2], tokens[3], tokens[4], output);
        }

        return false;
    }

    private static bool TryAddRangeComparison(string lhs, string opStr, string rhs, List<MediaFeatureTerm> output)
    {
        if (!TryParseCompareOp(opStr, out var op)) return false;

        if (TryMapRangeFeatureName(lhs, out var featL) && TryParseMediaLengthPx(rhs, out var valR))
        {
            output.Add(new MediaFeatureTerm(featL, op, valR));
            return true;
        }

        if (TryMapRangeFeatureName(rhs, out var featR) && TryParseMediaLengthPx(lhs, out var valL))
        {
            // Flip operator when value is on left: 600px <= width  ==>  width >= 600px
            var flipped = op switch
            {
                CompareOp.Less => CompareOp.Greater,
                CompareOp.LessOrEqual => CompareOp.GreaterOrEqual,
                CompareOp.Greater => CompareOp.Less,
                CompareOp.GreaterOrEqual => CompareOp.LessOrEqual,
                _ => CompareOp.Equal
            };
            output.Add(new MediaFeatureTerm(featR, flipped, valL));
            return true;
        }

        return false;
    }

    private static bool TryMapRangeFeatureName(string name, out FeatureKind kind)
    {
        if (name.Equals("width", StringComparison.OrdinalIgnoreCase)) { kind = FeatureKind.Width; return true; }
        if (name.Equals("height", StringComparison.OrdinalIgnoreCase)) { kind = FeatureKind.Height; return true; }
        kind = FeatureKind.AlwaysFalse;
        return false;
    }

    private static bool TryParseCompareOp(string op, out CompareOp kind)
    {
        switch (op)
        {
            case "=": kind = CompareOp.Equal; return true;
            case ">=": kind = CompareOp.GreaterOrEqual; return true;
            case "<=": kind = CompareOp.LessOrEqual; return true;
            case ">": kind = CompareOp.Greater; return true;
            case "<": kind = CompareOp.Less; return true;
            default: kind = CompareOp.Equal; return false;
        }
    }

    private static bool TryParseMediaLengthPx(string raw, out float px)
    {
        px = 0f;
        var t = raw.Trim();
        if (t.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            return float.TryParse(t[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out px) && float.IsFinite(px);
        }
        if (t.EndsWith("rem", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(t[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var rem) && float.IsFinite(rem))
            {
                px = rem * 16f;
                return true;
            }
            return false;
        }
        if (t.EndsWith("em", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(t[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var em) && float.IsFinite(em))
            {
                px = em * 16f;
                return true;
            }
            return false;
        }
        if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0f)
        {
            px = 0f;
            return true;
        }
        return false;
    }

    private static bool TryParseResolutionScale(string raw, out float scale)
    {
        scale = 1f;
        var t = raw.Trim();
        if (t.EndsWith("dppx", StringComparison.OrdinalIgnoreCase))
            return float.TryParse(t[..^4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && float.IsFinite(scale) && scale > 0f;
        if (t.EndsWith("x", StringComparison.OrdinalIgnoreCase))
            return float.TryParse(t[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && float.IsFinite(scale) && scale > 0f;
        if (t.EndsWith("dpi", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(t[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi) && float.IsFinite(dpi) && dpi > 0f)
        {
            scale = dpi / 96f;
            return true;
        }
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && float.IsFinite(scale) && scale > 0f;
    }

    private static int FindMatchingParen(string s, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static void SkipWs(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
    }

    private static List<string> SplitTopLevelCommas(string s)
    {
        var list = new List<string>(2);
        var depth = 0;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && depth > 0) depth--;
            else if (s[i] == ',' && depth == 0)
            {
                list.Add(s.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        list.Add(s.Substring(start).Trim());
        return list;
    }
}
