using System.Globalization;
using System.Text;

namespace WowUI.Router;

internal enum RouteParamConstraint : byte
{
    None = 0,
    Int32 = 1,
    Int64 = 2,
    Guid = 3,
    Bool = 4,
    Alpha = 5
}

internal enum RouteSegmentKind : byte
{
    Static = 0,
    Parameter = 1,
    OptionalParameter = 2,
    CatchAll = 3
}

internal readonly record struct CompiledRouteSegment(
    RouteSegmentKind Kind,
    string LiteralOrName,
    RouteParamConstraint Constraint);

/// <summary>
/// Pre-compiled, zero-reflection route pattern supporting static segments, named parameters (<c>:id</c>),
/// typed parameter constraints (<c>:id:int</c>, <c>:id:long</c>, <c>:id:guid</c>, <c>:flag:bool</c>, <c>:slug:alpha</c>),
/// optional parameters (<c>:tab?</c>), and catch-all wildcards (<c>*path</c> or <c>*</c>).
/// </summary>
public sealed class RoutePattern
{
    private readonly CompiledRouteSegment[] _segments;
    private readonly StringComparison _comparison;

    private RoutePattern(string template, CompiledRouteSegment[] segments, int specificityScore, bool caseSensitive)
    {
        Template = template;
        _segments = segments;
        SpecificityScore = specificityScore;
        CaseSensitive = caseSensitive;
        _comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    }

    /// <summary>Normalized pattern template string (e.g. <c>"/users/:id:int"</c>).</summary>
    public string Template { get; }

    /// <summary>Deterministic specificity score used to prefer static &gt; constrained param &gt; param &gt; optional &gt; wildcard.</summary>
    public int SpecificityScore { get; }

    /// <summary>Whether static segments are matched case-sensitively.</summary>
    public bool CaseSensitive { get; }

    /// <summary>True when the pattern ends with a catch-all wildcard segment (<c>*</c> or <c>*name</c>).</summary>
    public bool HasCatchAll => _segments.Length > 0 && _segments[^1].Kind == RouteSegmentKind.CatchAll;

    /// <summary>Compiles <paramref name="template"/> into a reusable <see cref="RoutePattern"/>.</summary>
    public static RoutePattern Parse(string template, bool caseSensitive = false)
    {
        var normalized = RouteLocation.NormalizePath(template);
        if (normalized == "/")
        {
            return new RoutePattern("/", Array.Empty<CompiledRouteSegment>(), specificityScore: 1000, caseSensitive);
        }

        var parts = normalized[1..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        var compiled = new CompiledRouteSegment[parts.Length];
        var score = 0;

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part[0] == '*')
            {
                if (i != parts.Length - 1)
                {
                    throw new FormatException($"Catch-all segment '{part}' must be the final segment in route pattern '{template}'.");
                }
                var paramName = part.Length > 1 ? part[1..] : "wildcard";
                compiled[i] = new CompiledRouteSegment(RouteSegmentKind.CatchAll, paramName, RouteParamConstraint.None);
                score += 1;
                continue;
            }

            if (part[0] == ':')
            {
                var body = part[1..];
                var optional = body.EndsWith('?');
                if (optional)
                {
                    body = body[..^1];
                }

                var colonIdx = body.IndexOf(':', StringComparison.Ordinal);
                var name = colonIdx >= 0 ? body[..colonIdx] : body;
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new FormatException($"Route parameter segment '{part}' in '{template}' is missing a parameter name.");
                }

                var constraint = RouteParamConstraint.None;
                if (colonIdx >= 0)
                {
                    var typeSpec = body[(colonIdx + 1)..];
                    constraint = ParseConstraint(typeSpec, template);
                }

                compiled[i] = new CompiledRouteSegment(
                    optional ? RouteSegmentKind.OptionalParameter : RouteSegmentKind.Parameter,
                    name,
                    constraint);
                score += optional ? 10 : (constraint != RouteParamConstraint.None ? 50 : 30);
                continue;
            }

            compiled[i] = new CompiledRouteSegment(RouteSegmentKind.Static, part, RouteParamConstraint.None);
            score += 100;
        }

        return new RoutePattern(normalized, compiled, score, caseSensitive);
    }

    /// <summary>Attempts to match the entire normalized <paramref name="pathSegments"/> array against this pattern.</summary>
    internal bool TryMatchFull(string[] pathSegments, Dictionary<string, string> extractedParams)
        => TryMatchCore(pathSegments, startIndex: 0, requireFullMatch: true, extractedParams, out _);

    /// <summary>Attempts to match a prefix of <paramref name="pathSegments"/> (for nested layout routes).</summary>
    internal bool TryMatchPrefix(string[] pathSegments, int startIndex, Dictionary<string, string> extractedParams, out int consumedSegments)
        => TryMatchCore(pathSegments, startIndex, requireFullMatch: false, extractedParams, out consumedSegments);

    /// <summary>Formats a URL path from this pattern and <paramref name="parameters"/>.</summary>
    public bool TryFormat(IReadOnlyDictionary<string, string>? parameters, out string path)
    {
        if (_segments.Length == 0)
        {
            path = "/";
            return true;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < _segments.Length; i++)
        {
            var seg = _segments[i];
            switch (seg.Kind)
            {
                case RouteSegmentKind.Static:
                    sb.Append('/').Append(seg.LiteralOrName);
                    break;
                case RouteSegmentKind.Parameter:
                    if (parameters is null || !parameters.TryGetValue(seg.LiteralOrName, out var val) || !MatchesConstraint(val, seg.Constraint))
                    {
                        path = string.Empty;
                        return false;
                    }
                    sb.Append('/').Append(Uri.EscapeDataString(val));
                    break;
                case RouteSegmentKind.OptionalParameter:
                    if (parameters is not null && parameters.TryGetValue(seg.LiteralOrName, out var optVal) && !string.IsNullOrEmpty(optVal))
                    {
                        if (!MatchesConstraint(optVal, seg.Constraint))
                        {
                            path = string.Empty;
                            return false;
                        }
                        sb.Append('/').Append(Uri.EscapeDataString(optVal));
                    }
                    break;
                case RouteSegmentKind.CatchAll:
                    if (parameters is not null && parameters.TryGetValue(seg.LiteralOrName, out var rest) && !string.IsNullOrEmpty(rest))
                    {
                        var trimmedRest = rest.TrimStart('/');
                        if (trimmedRest.Length > 0)
                        {
                            sb.Append('/').Append(trimmedRest);
                        }
                    }
                    break;
            }
        }

        path = sb.Length == 0 ? "/" : sb.ToString();
        return true;
    }

    private bool TryMatchCore(
        string[] pathSegments,
        int startIndex,
        bool requireFullMatch,
        Dictionary<string, string> extractedParams,
        out int consumedSegments)
    {
        var pathIdx = startIndex;
        for (var i = 0; i < _segments.Length; i++)
        {
            var seg = _segments[i];
            switch (seg.Kind)
            {
                case RouteSegmentKind.Static:
                    if (pathIdx >= pathSegments.Length
                        || !string.Equals(DecodeSegment(pathSegments[pathIdx]), seg.LiteralOrName, _comparison))
                    {
                        consumedSegments = 0;
                        return false;
                    }
                    pathIdx++;
                    break;

                case RouteSegmentKind.Parameter:
                    if (pathIdx >= pathSegments.Length)
                    {
                        consumedSegments = 0;
                        return false;
                    }
                    var decoded = DecodeSegment(pathSegments[pathIdx]);
                    if (!MatchesConstraint(decoded, seg.Constraint))
                    {
                        consumedSegments = 0;
                        return false;
                    }
                    extractedParams[seg.LiteralOrName] = decoded;
                    pathIdx++;
                    break;

                case RouteSegmentKind.OptionalParameter:
                    if (pathIdx < pathSegments.Length)
                    {
                        var optDecoded = DecodeSegment(pathSegments[pathIdx]);
                        if (!MatchesConstraint(optDecoded, seg.Constraint))
                        {
                            consumedSegments = 0;
                            return false;
                        }
                        extractedParams[seg.LiteralOrName] = optDecoded;
                        pathIdx++;
                    }
                    break;

                case RouteSegmentKind.CatchAll:
                    if (pathIdx < pathSegments.Length)
                    {
                        var sb = new StringBuilder();
                        for (var k = pathIdx; k < pathSegments.Length; k++)
                        {
                            if (k > pathIdx) sb.Append('/');
                            sb.Append(DecodeSegment(pathSegments[k]));
                        }
                        extractedParams[seg.LiteralOrName] = sb.ToString();
                        pathIdx = pathSegments.Length;
                    }
                    else
                    {
                        extractedParams[seg.LiteralOrName] = string.Empty;
                    }
                    break;
            }
        }

        if (requireFullMatch && pathIdx != pathSegments.Length)
        {
            consumedSegments = 0;
            return false;
        }

        consumedSegments = pathIdx - startIndex;
        return true;
    }

    private static RouteParamConstraint ParseConstraint(string spec, string template)
        => spec.ToLowerInvariant() switch
        {
            "int" or "int32" => RouteParamConstraint.Int32,
            "long" or "int64" => RouteParamConstraint.Int64,
            "guid" => RouteParamConstraint.Guid,
            "bool" => RouteParamConstraint.Bool,
            "alpha" => RouteParamConstraint.Alpha,
            _ => throw new FormatException($"Unsupported route parameter constraint ':{spec}' in pattern '{template}'. Supported constraints: int, long, guid, bool, alpha.")
        };

    private static bool MatchesConstraint(string value, RouteParamConstraint constraint)
        => constraint switch
        {
            RouteParamConstraint.None => true,
            RouteParamConstraint.Int32 => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            RouteParamConstraint.Int64 => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            RouteParamConstraint.Guid => Guid.TryParse(value, out _),
            RouteParamConstraint.Bool => bool.TryParse(value, out _),
            RouteParamConstraint.Alpha => value.Length > 0 && IsAllLetters(value),
            _ => false
        };

    private static bool IsAllLetters(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (!char.IsLetter(value[i])) return false;
        }
        return true;
    }

    private static string DecodeSegment(string segment)
    {
        if (segment.IndexOf('%', StringComparison.Ordinal) < 0)
        {
            return segment;
        }

        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            return segment;
        }
    }
}
